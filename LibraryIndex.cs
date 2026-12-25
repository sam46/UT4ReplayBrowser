using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

// One local consumer per browser. Network requests and the selected UI tab have no bearing on it.
public sealed class LibraryIndex : IDisposable {
    public sealed class Update {
        public List<Replay> Catalog;
        public readonly List<Replay> Added=new List<Replay>();
        public readonly Dictionary<string,MatchDetails> Indexed=new Dictionary<string,MatchDetails>();
        public readonly List<string> Removed=new List<string>();
        public readonly Dictionary<string,string> Notes=new Dictionary<string,string>();
        public int Failed;
        public bool Unavailable;
    }
    readonly string root;
    readonly Retention policy;
    readonly Dictionary<string,string> notes=new Dictionary<string,string>();
    int refresh;
    readonly Action<Update> post;
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly BlockingCollection<Replay> inbox=new BlockingCollection<Replay>();
    readonly Dictionary<string,MatchDetails> ready=new Dictionary<string,MatchDetails>();
    readonly HashSet<string> failed=new HashSet<string>();
    readonly Dictionary<string,Replay> known=new Dictionary<string,Replay>();
    public Task Completion {get;private set;}
    public LibraryIndex(string archive,Action<Update> report,Retention retention=null) {
        root=archive; post=report;policy=retention;
        Completion=Task.Factory.StartNew(Run,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    public void Enqueue(Replay row) {
        if(!stop.IsCancellationRequested && row!=null && Replay.ValidID(row.sessionName) && !row.bIsLive) inbox.TryAdd(row);
    }
    public void Dispose() {stop.Cancel();}
    public void Refresh() {Interlocked.Exchange(ref refresh,1); inbox.Add(new Replay());}
    void Run() {
        var token=stop.Token;
        Thread.CurrentThread.Priority=ThreadPriority.BelowNormal;
        try {
            while(!token.IsCancellationRequested) {
                Interlocked.Exchange(ref refresh,0);
                var next=DateTime.UtcNow.AddMinutes(5);
                try { Reconcile(token); }
                catch (IOException) {post(new Update {Unavailable=true});}
                catch (UnauthorizedAccessException) {post(new Update {Unavailable=true});}
                while(!token.IsCancellationRequested && Volatile.Read(ref refresh)==0) {
                    int wait=(int)Math.Min(300000,(next-DateTime.UtcNow).TotalMilliseconds);
                    Replay row;
                    if(wait<=0 || !inbox.TryTake(out row,wait,token)) break;
                    if(row.sessionName==null) continue;
                    var batch=new Update();
                    Inspect(row,batch,token);
                    Publish(batch);
                }
            }
        } catch(OperationCanceledException) {if(!token.IsCancellationRequested) throw;}
    }
    void Publish(Update batch) {
        batch.Failed=failed.Count;
        if(!stop.IsCancellationRequested) post(batch);
    }
    void Reconcile(CancellationToken token) {
        var rows=ReplayArchive.ReadMatches(root);
        token.ThrowIfCancellationRequested();
        var ids=new HashSet<string>(rows.Select(r=>r.sessionName));
        bool changed=ids.Count!=known.Count || !ids.SetEquals(known.Keys);
        foreach(var id in known.Keys.Where(id=>!ids.Contains(id)).ToList()) {
            ready.Remove(id);failed.Remove(id);known.Remove(id);notes.Remove(id);
        }
        foreach(var r in rows) known[r.sessionName]=r;
        if(changed || rows.Count==0) Publish(new Update {Catalog=new List<Replay>(rows)});
        var batch=new Update();
        var clock=Stopwatch.StartNew();
        foreach(var row in rows) {
            token.ThrowIfCancellationRequested();
            Replay urgent;
            if(Volatile.Read(ref refresh)!=0) break;
            while(inbox.TryTake(out urgent)) if(urgent.sessionName!=null && !known.ContainsKey(urgent.sessionName)) Inspect(urgent,batch,token);
            Inspect(row,batch,token);
            if(clock.ElapsedMilliseconds>=450 && (batch.Indexed.Count+batch.Added.Count+batch.Notes.Count+batch.Removed.Count>0)) {
                Publish(batch);batch=new Update();clock.Restart();
            }
        }
        Publish(batch);
    }
    void Inspect(Replay row,Update batch,CancellationToken token) {
        string id=row.sessionName;
        string path=Path.Combine(root,"Matches",id);
        try {
            token.ThrowIfCancellationRequested();
            if(!known.ContainsKey(id)) { known[id]=row;batch.Added.Add(row); }
            MatchDetails current;
            ready.TryGetValue(id,out current);
            var result=MatchReader.Local(path,row,token,current??MatchReader.Cached(row));
            if(policy!=null) {
                string note=null,previous;
                try {
                    if(policy.Inspect(row,result,token,out note)) {
                        ready.Remove(id);known.Remove(id);failed.Remove(id);notes.Remove(id);
                        batch.Removed.Add(id);return;
                    }
                } catch(Exception ex) {
                    if(!(ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)) throw;
                    note="Protected · file error";
                }
                notes.TryGetValue(id,out previous);
                if(note!=previous) {notes[id]=note;batch.Notes[id]=note;}
            }
            if(result!=current) {
                ready[id]=result;
                batch.Indexed[id]=result;
            }
            failed.Remove(id);
        } catch (OperationCanceledException) {throw;}
          catch (Exception e) {
            if(!(e is IOException || e is UnauthorizedAccessException || e is InvalidDataException ||
                 e is ArgumentException || e is InvalidOperationException)) throw;
            failed.Add(id);
        }
    }
}

public sealed partial class Browser {
    LibraryIndex library;
    List<Replay> localRows=new List<Replay>();
    readonly Dictionary<string,MatchDetails> localDetails=new Dictionary<string,MatchDetails>();
    readonly System.Windows.Forms.ComboBox playerFilter=new System.Windows.Forms.ComboBox {
        DropDownStyle=System.Windows.Forms.ComboBoxStyle.DropDownList,
        AutoCompleteSource=System.Windows.Forms.AutoCompleteSource.ListItems,
        AutoCompleteMode=System.Windows.Forms.AutoCompleteMode.SuggestAppend,
        DropDownWidth=265, MaxDropDownItems=18
    };
    bool libraryLoaded, libraryUnavailable;
    int unreadable;
    int refreshRequest;
    void StartLibrary() {
        RefreshSize();
        if(library!=null) library.Dispose();
        LoadRetention();
        libraryLoaded=libraryUnavailable=false;unreadable=0;
        localRows=new List<Replay>();localDetails.Clear();savedIDs.Clear();
        if(cloudScan!=null)cloudScan.Cancel();
        saved.Text="Saved matches";
        if(showingSaved) ReadArchive();else RefreshAvailability();
        LibraryIndex job=null;
        IProgress<LibraryIndex.Update> dispatcher=new Progress<LibraryIndex.Update>(batch=>{
            if(!exiting && !IsDisposed && !Disposing && library==job) ApplyLibrary(batch);
        });
        job=new LibraryIndex(archive,dispatcher.Report,offlineTest?null:policy);
        library=job;
    }
    void ApplyLibrary(LibraryIndex.Update batch) {
        bool availabilityChanged=!libraryLoaded || libraryUnavailable!=batch.Unavailable || batch.Catalog!=null ||
            batch.Added.Count>0 || batch.Removed.Count>0;
        libraryLoaded=true; libraryUnavailable=batch.Unavailable; unreadable=batch.Failed;
        if(batch.Catalog!=null) {
            localRows=batch.Catalog;
            savedIDs.Clear();savedIDs.UnionWith(localRows.Select(r=>r.sessionName));
            foreach(string id in localDetails.Keys.Where(id=>!savedIDs.Contains(id)).ToArray()) localDetails.Remove(id);
        }
        foreach(var row in batch.Added) {
            savedIDs.Add(row.sessionName);
            int i=localRows.FindIndex(r=>r.LocalTime<row.LocalTime);
            localRows.Insert(i<0?localRows.Count:i,row);
        }
        foreach(var item in batch.Indexed) localDetails[item.Key]=item.Value;
        if(batch.Catalog!=null || batch.Added.Count>0)FinishFavorites(localRows);
        foreach(var change in batch.Notes) retentionNotes[change.Key]=change.Value;
        foreach(string id in batch.Removed) {
            savedIDs.Remove(id);
            localRows.RemoveAll(r=>r.sessionName==id);localDetails.Remove(id);retentionNotes.Remove(id);
            if(showingSaved) detailRows=null;
        }
        saved.Text=localRows.Count<1000?"Saved matches ("+localRows.Count+")":"Saved ("+localRows.Count+")";
        UpdateBackupAction();
        if(!showingSaved && availabilityChanged) RefreshAvailability();
        if(tabs.SelectedTab==backupPage) {
            if(batch.Removed.Count>0 || batch.Catalog!=null) LoadBackupPreview();
            else DrawBackupPreview();
        }
        if(batch.Added.Count+batch.Removed.Count>0 && tabs.SelectedTab==backupPage) RefreshSize();
        if(tabs.SelectedTab==retentionPage) RefreshPreview();
        tips.SetToolTip(saved,LibraryStatus());
        if(showingSaved) {
            if(batch.Catalog!=null || batch.Added.Count!=0 || batch.Indexed.Count!=0 || batch.Removed.Count!=0) {
                string previousHost=hostFilter.Text;
                rows=localRows;
                drawing=true;
                try {
                    if(detailRows!=rows) {ResetIndex();hostFilter.SelectedItem=previousHost;}
                    foreach(var item in batch.Indexed) {
                        details[item.Key]=item.Value;
                        var host=item.Value.Host;
                        if(host.Length>0 && !hostFilter.Items.Contains(host)) hostFilter.Items.Add(host);
                    }
                    PopulatePlayers();
                } finally {drawing=false;}
                RenderRows();
                if(selectedID!=null && batch.Indexed.ContainsKey(selectedID) && list.SelectedItems.Count==1)
                    ShowMatch((Replay)list.SelectedItems[0].Tag,batch.Indexed[selectedID]);
            }
            IndexLabel();
        } else if(batch.Indexed.Count>0) {
            foreach(var row in rows) {
                MatchDetails d;
                if(batch.Indexed.TryGetValue(row.sessionName,out d)) RememberDetails(row,d);
            }
        }
    }
    string LibraryStatus() {
        if(libraryUnavailable) return "Archive unavailable. Retrying in the background.";
        if(!libraryLoaded) return "Checking saved matches…";
        string text=localDetails.Count+" of "+localRows.Count+" indexed";
        if(unreadable>0) text+="   ·   "+unreadable+" unavailable, retrying later";
        else if(localDetails.Count<localRows.Count) text+="   ·   Indexing in the background…";
        else text+="   ·   Local search ready";
        return text;
    }
    void PopulatePlayers() {
        string selected=playerFilter.SelectedIndex>0?playerFilter.Text:null;
        playerFilter.BeginUpdate();
        try {
            playerFilter.Items.Clear();playerFilter.Items.Add("All players");
            playerFilter.Items.AddRange(localDetails.Values.SelectMany(d=>d.Players)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n=>n,StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
            playerFilter.SelectedIndex=selected==null?0:Math.Max(0,playerFilter.Items.IndexOf(selected));
        } finally {playerFilter.EndUpdate();}
    }
    void ReadArchive() {
        if(showingFavorites)LeaveFavorites();
        refreshRequest++; recent.Enabled=mine.Enabled=true;
        CancelReads();
        showingSaved=true;rows=localRows;source="Saved matches";
        selectedID=null;
        copy.Text="Open match folder";
        hint.Text="Double-click a saved match to play it locally.";
        drawing=true;
        try {
            filter.SelectedIndex=0;filter.Visible=false;playerFilter.Visible=true;
            indexButton.Visible=false;
            PopulatePlayers();
            ResetIndex();
        } finally {drawing=false;}
        RenderRows();
        status.Text=archive;
    }
}
