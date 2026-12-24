using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

public sealed class BackupFilters {
    public bool Mine {get;set;}
    public string Account {get;set;}
    public string[] Players {get;set;}
    public string[] Modes {get;set;}
    public string[] Servers {get;set;}
    public bool AllPlayers {get;set;}
    public bool PickPlayers {get;set;}
    public bool PickModes {get;set;}
    public bool PickServers {get;set;}
    public BackupFilters() {Players=Modes=Servers=new string[0];}
    [ScriptIgnore] public bool NeedsDetails {get{return Players.Length+Modes.Length+Servers.Length>0;}}
    public void Validate(bool allowIncomplete=false) {
        if(Players==null || Modes==null || Servers==null || (Mine && (PickPlayers || Players.Length>0 || String.IsNullOrEmpty(Account))) ||
           (!allowIncomplete && ((PickPlayers && Players.Length==0) || (PickModes && Modes.Length==0) || (PickServers && Servers.Length==0))) ||
           Players.Concat(Modes).Concat(Servers).Any(s=>String.IsNullOrWhiteSpace(s) || s!=s.Trim() || s.Length>128))
            throw new InvalidDataException("Check backup filters before starting.");
    }
    public static string AccountKey(string id) {
        using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(id.ToLowerInvariant())));
    }
    public bool Matches(MatchDetails d) {
        var cmp=StringComparer.OrdinalIgnoreCase;
        if(!NeedsDetails) return true;
        if(d==null || (Servers.Length>0 && !Servers.Contains(d.Host,cmp)) ||
           (Modes.Length>0 && !Modes.Contains(d.Mode,cmp))) return false;
        return Players.Length==0 || (AllPlayers ? Players.All(n=>d.Players.Contains(n,cmp)) : Players.Any(n=>d.Players.Contains(n,cmp)));
    }
    public bool Mismatch(MatchDetails d) {
        var cmp=StringComparer.OrdinalIgnoreCase;
        return (Servers.Length>0 && d.Host.Length>0 && !Servers.Contains(d.Host,cmp)) ||
               (Modes.Length>0 && d.Mode.Length>0 && !Modes.Contains(d.Mode,cmp));
    }
    public string MissingSelection() {
        if(PickPlayers && Players.Length==0) return "players";
        if(PickModes && Modes.Length==0) return "game modes";
        if(PickServers && Servers.Length==0) return "servers";
        return null;
    }
    public string Summary() {
        string missing=MissingSelection();
        if(missing!=null) return "Choose "+missing+" or uncheck that filter before starting a backup.";
        var terms=new List<string>();
        if(Players.Length>0) terms.Add((Players.Length==1?"Player":"Players")+" ("+String.Join(AllPlayers?" and ":" or ",Players)+")");
        if(Modes.Length>0) terms.Add("Mode ("+String.Join(" or ",Modes)+")");
        if(Servers.Length>0) terms.Add("Server ("+String.Join(" or ",Servers)+")");
        string scope=Mine?"My finished games":"Finished public games";
        return terms.Count==0?(Mine?"All my finished games":"All finished public games")+" that aren’t already saved":
            scope+"   ·   "+String.Join("   AND   ",terms);
    }
    public bool NeedsCheck(MatchDetails d) {
        if(!NeedsDetails || Matches(d)) return false;
        return d==null || (!Mismatch(d) && d.Coverage!="Full recording" &&
            d.Coverage!="All checkpoints" && d.Coverage!="Opening only");
    }
    public string Exclusion(MatchDetails d) {
        var cmp=StringComparer.OrdinalIgnoreCase;
        if(Servers.Length>0 && !Servers.Contains(d.Host,cmp)) return d.Host==""?"Server unknown":"Different server";
        if(Modes.Length>0 && !Modes.Contains(d.Mode,cmp)) return d.Mode==""?"Mode unknown":"Different mode";
        return AllPlayers && Players.Length>1?"Some selected players missing":"No selected player found";
    }
    public static long Size(string path) {
        long bytes=0;
        var stack=new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(path));
        while(stack.Count>0) {
            var dir=stack.Pop();
            try {
                if((dir.Attributes&FileAttributes.ReparsePoint)!=0) continue;
                foreach(var entry in dir.EnumerateFileSystemInfos()) {
                    if((entry.Attributes&FileAttributes.ReparsePoint)!=0) continue;
                    if(entry is DirectoryInfo) stack.Push((DirectoryInfo)entry);
                    else bytes+=((FileInfo)entry).Length;
                }
            } catch(DirectoryNotFoundException) {} catch(FileNotFoundException) {}
        }
        return bytes;
    }
}

public sealed partial class ReplayArchive {
    public BackupFilters Filters=new BackupFilters();
    public string PersonalID;
    readonly HashSet<string> personal=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> excluded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim wake=new SemaphoreSlim(0,1);
    readonly object selectionLock=new object();
    Replay priority;
    bool closed;
    public Action<string> SelectionFinished;
    public Action<Replay,MatchDetails> Inspected;

    public bool RequestSelection(Replay row) {
        lock(selectionLock) {
            if(closed || stop.IsCancellationRequested || priority!=null || row==null || !Replay.ValidID(row.sessionName) || row.bIsLive) return false;
            priority=row;
            if(wake.CurrentCount==0) wake.Release();
            return true;
        }
    }
    void EndSelections() {
        lock(selectionLock) {
            closed=true;
            if(priority!=null && SelectionFinished!=null) SelectionFinished("Backup stopped before the selected match finished. Try again.");
            priority=null;
        }
    }
    async Task ServeSelection() {
        Replay row;
        lock(selectionLock) {row=priority;}
        if(row==null) return;
        string result;
        bool wasContinuous=continuous;
        try {
            continuous=false;
            await Save(row);
            result="Saved · "+row.friendlyName;
            Log("Selected replay "+row.sessionName);
        } catch(SlowDown) {throw;}
          catch(SpaceException) {throw;}
          catch(Exception e) {stop.ThrowIfCancellationRequested();result="Selected backup failed. "+e.Message;}
        finally {continuous=wasContinuous;}
        lock(selectionLock) {priority=null;}
        if(SelectionFinished!=null) SelectionFinished(result);
    }
    // Check small samples before creating a replay folder. Use the same rate limit as downloads.
    internal async Task<bool> Eligible(Replay row) {
        if(!Filters.NeedsDetails) return true;
        Report("Checking filters · "+row.friendlyName);
        var d=MatchReader.Cached(row);
        if(d==null) {
            d=new MatchDetails {Duration=row.demoTimeInMs};
            using(var response=await Get(Host+"replay/"+row.sessionName+"/file/stream.0"))
                d.Inspect(await Binary(response));
        }
        if(Filters.NeedsCheck(d)) {
            Points list;
            using(var response=await Get(Host+"replay/"+row.sessionName+"/event?group=checkpoint"))
                list=json.Deserialize<Points>(await response.Content.ReadAsStringAsync());
            if(list==null || list.events==null) throw new InvalidDataException("Checkpoint list unavailable");
            int seen=0;
            foreach(var point in list.events.OrderByDescending(p=>p.time1)) {
                if(!Replay.ValidID(point.id)) throw new InvalidDataException("Invalid checkpoint ID");
                using(var response=await Get(Host+"event/"+point.id)) d.Inspect(await Binary(response));
                seen++;
                if(Filters.Matches(d) || Filters.Mismatch(d)) break;
            }
            d.Coverage=seen==0?"Opening only":seen==list.events.Count?"All checkpoints":"Partial checkpoints";
        }
        if(d.Coverage=="Opening") d.Coverage="Opening sample";
        MatchReader.Store(row,d);
        if(Inspected!=null) Inspected(row,d);
        return Filters.Matches(d);
    }
}
