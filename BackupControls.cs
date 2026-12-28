using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed partial class Browser {
    readonly Button saveMatch=new ActionButton {Text="Back up this match",Enabled=false};
    readonly CheckBox onlyMine=new FilterCheck {Text="Only my games"};
    readonly CheckBox[] criteria={new FilterCheck{Text="Players"},new FilterCheck{Text="Game mode"},new FilterCheck{Text="Server"}};
    readonly Button[] pickers={new ActionButton(),new ActionButton(),new ActionButton()};
    readonly CheckBox requireAll=new FilterCheck {Text="Require all selected players"};
    readonly Label sizeLabel=new Label {Text="Calculating size…",TextAlign=ContentAlignment.MiddleLeft};
    readonly Timer sizeTimer=new Timer {Interval=30000};
    readonly string[][] choices=new string[3][];
    BackupFilters preferences=new BackupFilters();
    ReplayArchive runningWorker;
    string manualID,accountKey;
    bool loadingFilters,preferenceError,sizing,measureAgain;

    void BuildBackupFilters(Action<Control,int,int,int,int,AnchorStyles> put) {
        const AnchorStyles L=AnchorStyles.Top|AnchorStyles.Left;
        choices[0]=preferences.Players;choices[1]=preferences.Modes;choices[2]=preferences.Servers;
        bool[] enabled={preferences.PickPlayers,preferences.PickModes,preferences.PickServers};
        accountKey=preferences.Account;
        onlyMine.Checked=preferences.Mine;requireAll.Checked=preferences.AllPlayers;
        put(onlyMine,24,80,150,32,L);
        put(requireAll,188,80,258,32,L);
        tips.SetToolTip(requireAll,"Unchecked matches any selected player. Checked requires every selected player in the same game.");
        for(int i=0;i<3;i++) {
            int n=i;
            var check=criteria[i];
            var button=pickers[i];
            check.Checked=enabled[i] || choices[i].Length>0;
            button.TextAlign=ContentAlignment.MiddleLeft;button.AutoEllipsis=true;
            put(check,24,120,124,32,L);
            put(button,150,119,240,34,L);
            check.CheckedChanged+=delegate {
                if(loadingFilters)return;
                if(n==0 && check.Checked) {
                    loadingFilters=true;onlyMine.Checked=false;loadingFilters=false;
                }
                FilterEdited();
            };
            button.Click+=delegate {PickNames(n);};
        }
        requireAll.CheckedChanged+=delegate {if(!loadingFilters) FilterEdited();};
        onlyMine.CheckedChanged+=delegate {
            if(loadingFilters)return;
            loadingFilters=true;
            try {
                if(onlyMine.Checked) {
                    string id=LocalAccount();
                    if(id==null) {
                        onlyMine.Checked=false;
                        progress.Text="No single UT4 account found in Saved\\Cloud. Select Players to filter by display name.";
                        return;
                    }
                    if(MessageBox.Show(this,"Use your UT4 account ID to request your matches from replayserver.azurewebsites.net for one-time and automatic backups, including after restarts? Uncheck Only my games to stop.",
                        "Only my games",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) {
                        onlyMine.Checked=false;return;
                    }
                    accountKey=BackupFilters.AccountKey(id);criteria[0].Checked=false;
                }
            } finally {loadingFilters=false;}
            FilterEdited();
        };
        Action layout=delegate {
            int width=backupPage.ClientSize.Width,split=width/2+10;
            pickers[0].SetBounds(151,119,split-174,34);
            for(int i=1;i<=2;i++) {
                criteria[i].SetBounds(split,80+(i-1)*40,122,32);
                pickers[i].SetBounds(split+125,79+(i-1)*40,width-split-147,34);
            }
        };
        backupPage.SizeChanged+=delegate {layout();};layout();
        LockFilters(false);
        tabs.SelectedIndexChanged+=delegate {
            if(tabs.SelectedTab==backupPage) {RefreshSize();LoadBackupPreview();}
            else StopPreviewCheck();
        };
        sizeTimer.Tick+=delegate {if(Visible && tabs.SelectedTab==backupPage) RefreshSize();};
        Shown+=delegate {sizeTimer.Start();};
        Disposed+=delegate {sizeTimer.Dispose();};
    }
    void LockFilters(bool locked) {
        tips.SetToolTip(onlyMine,locked?"Stop the current backup to change filters.":"Use your account instead of the Players filter.");
        onlyMine.Enabled=!locked;
        for(int i=0;i<criteria.Length;i++) {
            criteria[i].Enabled=!locked;
            pickers[i].Enabled=!locked && criteria[i].Checked;
            string text=choices[i].Length==0?"Choose "+criteria[i].Text.ToLowerInvariant()+"…":String.Join(", ",choices[i]);
            pickers[i].Text=text.Replace("&","&&");tips.SetToolTip(pickers[i],text);
        }
        requireAll.Enabled=!locked && criteria[0].Checked && choices[0].Length>1;
    }
    BackupFilters DraftFilters() {
        return new BackupFilters {
            Mine=onlyMine.Checked, Account=onlyMine.Checked?accountKey:null,
            PickPlayers=criteria[0].Checked,PickModes=criteria[1].Checked,PickServers=criteria[2].Checked,
            Players=criteria[0].Checked?choices[0]:new string[0],
            Modes=criteria[1].Checked?choices[1]:new string[0],
            Servers=criteria[2].Checked?choices[2]:new string[0],
            AllPlayers=criteria[0].Checked && requireAll.Checked
        };
    }
    void FilterEdited() {
        LockFilters(false);
        bool scopeChanged=preferences.Mine!=onlyMine.Checked || (onlyMine.Checked && accountKey!=preferences.Account);
        preferences=DraftFilters();
        StopPreviewCheck();
        if(scopeChanged) LoadBackupPreview();else DrawBackupPreview();
        for(int i=0;i<criteria.Length;i++) if(criteria[i].Checked && choices[i].Length==0) {
            progress.Text="Choose values for "+criteria[i].Text+" to finish setting up your filters.";
            Remember(false);
            return;
        }
        progress.Text="Filters saved for both backup modes. Click a selection to edit it.";
        Remember(false);
    }
    bool PrepareFilters(out string id) {
        id=null;
        for(int i=0;i<3;i++) if(criteria[i].Checked && choices[i].Length==0) {
            progress.Text="Choose at least one value for "+criteria[i].Text+" or uncheck that filter.";
            tabs.SelectedTab=backupPage;RestoreWindow();pickers[i].Focus();return false;
        }
        preferences=DraftFilters();
        if(preferences.Mine) {
            id=LocalAccount();
            if(id==null || BackupFilters.AccountKey(id)!=preferences.Account) {
                progress.Text="Account missing or changed. Verify Only my games again. No backup started.";
                return false;
            }
        }
        return true;
    }
    void PickNames(int i) {
        var known=localDetails.Values.Concat(details.Values).Concat(backupDetails.Values);
        using(var dialog=new Form {Text="Backup filter · "+criteria[i].Text,StartPosition=FormStartPosition.CenterParent,
            Font=Font,ClientSize=new Size(498,475),FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false}) {
            var picker=new NamePicker(criteria[i].Text);
            picker.SetBounds(18,14,462,352);
            picker.Reset(choices[i]);
            picker.Suggest(i==0?known.SelectMany(d=>d.Players):known.Select(d=>i==1?d.Mode:d.Host));
            var help=new Label {Text="Choose names from indexed matches or type a name and click Add exact.",AutoSize=false};
            help.SetBounds(18,372,460,46);
            var cancel=new ActionButton {Text="Cancel",DialogResult=DialogResult.Cancel};
            var apply=new ActionButton {Text="Apply",DialogResult=DialogResult.OK,Enabled=picker.Names.Length>0};
            cancel.SetBounds(239,424,115,35);apply.SetBounds(365,424,115,35);
            dialog.Controls.AddRange(new Control[]{picker,help,cancel,apply});dialog.CancelButton=cancel;LauncherTheme.Apply(dialog);
            picker.Changed=delegate {apply.Enabled=picker.Names.Length>0;};
            if(dialog.ShowDialog(this)==DialogResult.OK) {choices[i]=picker.Names;FilterEdited();}
        }
    }
    async void RefreshSize() {
        if(sizing) {measureAgain=true;return;}
        sizing=true;
        do {
            measureAgain=false;
            var path=archive;
            try {
                long size=await Task.Run(()=>BackupFilters.Size(path));
                if(IsDisposed || exiting) return;
                if(path==archive) {
                    string[] units={"bytes","KiB","MiB","GiB","TiB"};
                    double value=size;int unit=0;
                    while(value>=1024 && unit<units.Length-1) {value/=1024;unit++;}
                    sizeLabel.Text=value.ToString(unit==0?"N0":"0.##")+" "+units[unit]+" including pending downloads";
                    tips.SetToolTip(sizeLabel,size.ToString("N0")+" bytes including pending downloads");
                }
            } catch(Exception) {if(!IsDisposed && path==archive) sizeLabel.Text="Size unavailable";}
        } while(measureAgain && !exiting && !IsDisposed);
        sizing=false;
    }
    Replay CurrentReplay() {return list.SelectedItems.Count==1?(Replay)list.SelectedItems[0].Tag:null;}
    void UpdateBackupAction() {
        var row=CurrentReplay();
        bool savedHere=IsSaved(row);
        bool local=showingSaved || savedHere;
        bool fromBackup=UseSourceCommand(row);
        bool folderOnly=showingSaved && !fromBackup;
        copy.Enabled=row!=null && !preparingCommand;
        copy.Text=preparingCommand?"Preparing…":folderOnly?"Open match folder":"Copy play command";
        tips.SetToolTip(copy,fromBackup?"Paste in UT4 with ReplaySource installed. Shift-click to open the match folder.":
            folderOnly?"Open the saved match on disk.":"Copy the public replay command for UT4.");
        ((ActionButton)saveMatch).Kind=local && !fromBackup?ActionButton.Style.Primary:ActionButton.Style.Secondary;
        ((ActionButton)copy).Kind=folderOnly?ActionButton.Style.Normal:ActionButton.Style.Primary;
        tips.SetToolTip(saveMatch,local && consoleStream!=null?"End the active local replay stream and invalidate its command.":
            local?"Play the backup in a separate UT4 session. Shift-click to choose the UT4 executable.":
            "Save this finished match regardless of backup filters. Retention still applies.");
        saveMatch.Text=local?(consoleStream!=null?"Stop local stream":playbackWindow==null?"Play locally":"Playback controls…"):row==null?"Back up this match":row.bIsLive?"Waiting for match to finish":
            manualID==row.sessionName?"Saving this match…":"Back up this match";
        saveMatch.Enabled=!preparingCommand && (savedHere || row!=null && !row.bIsLive && manualID==null &&
            (cancellation==null || !cancellation.IsCancellationRequested));
    }
    void BackupSelection() {
        var row=CurrentReplay();
        if(row==null || !saveMatch.Enabled || offlineTest)return;
        if(policy!=null && policy.Active!=null && policy.Active.Evaluate(Find(row.sessionName))!=Verdict.Keep &&
            MessageBox.Show(this,"Your active retention rule may remove this replay after indexing. Back it up anyway?",
                "Retention is enabled",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        manualID=row.sessionName;
        if(runningWorker==null) {
            status.Text="Saving "+row.friendlyName+"…";
            ToggleBackup(true,row);
        } else if(runningWorker.RequestSelection(row)) status.Text="Queued next · "+row.friendlyName;
        else {manualID=null;status.Text="Backup is stopping. Try again in a moment.";}
        UpdateBackupAction();
    }
    void AttachWorker(ReplayArchive worker) {
        IProgress<System.Collections.Generic.List<Replay>> listing=new Progress<System.Collections.Generic.List<Replay>>(feed=>{
            if(!exiting && !IsDisposed && runningWorker==worker) PreviewFeed(feed,worker.PersonalID,DateTime.Now);
        });
        worker.Listed=listing.Report;
        IProgress<string> finished=new Progress<string>(text=>{
            if(exiting || IsDisposed || worker!=runningWorker) return;
            manualID=null;status.Text=text;UpdateBackupAction();RefreshSize();
        });
        worker.SelectionFinished=finished.Report;
        IProgress<Tuple<Replay,MatchDetails>> scanned=new Progress<Tuple<Replay,MatchDetails>>(item=>{
            if(exiting || IsDisposed) return;
            if(!showingSaved && rows.Any(r=>r.sessionName==item.Item1.sessionName))
                RememberDetails(item.Item1,item.Item2);
            else PreviewDetail(item.Item1,item.Item2);
        });
        worker.Inspected=(row,d)=>scanned.Report(Tuple.Create(row,d));
    }
}
