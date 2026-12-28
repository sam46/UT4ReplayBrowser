using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed partial class Browser {
    Form playbackWindow;
    LocalReplayServer consoleStream;
    bool preparingCommand,sourcePlugin;
    readonly System.Windows.Forms.Timer streamTimer=new System.Windows.Forms.Timer {Interval=3000};
    static string FindPlayer() {
        string name=PlaybackProfile.GameFile;
        string savedPath=File.Exists(PlaybackProfile.SettingsFile)?File.ReadAllText(PlaybackProfile.SettingsFile).Trim():"";
        if(Platform.LocalFolder(savedPath) && File.Exists(savedPath) && Path.GetFileName(savedPath)==name)return savedPath;
        if(Platform.Windows) {
            foreach(var drive in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed)) {
                string candidate=Path.Combine(drive.Name,@"UnrealTournament\Engine\Binaries\Win64",name);
                if(File.Exists(candidate))return candidate;
            }
        }
        return null;
    }
    static bool HasSourcePlugin(string exe) {
        if(!Platform.Windows || String.IsNullOrEmpty(exe))return false;
        string plugin=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe),@"..\..\..\UnrealTournament\Plugins\ReplaySource"));
        return File.Exists(Path.Combine(plugin,"ReplaySource.uplugin")) &&
            File.Exists(Path.Combine(plugin,@"Binaries\Win64\UE4-ReplaySource-Win64-Shipping.dll"));
    }
    string PlayerPath(bool choose) {
        string name=PlaybackProfile.GameFile;
        if(!choose) {
            string found=FindPlayer();
            if(found!=null)return found;
        }
        using(var dialog=new OpenFileDialog {Title="Locate UT4 in Engine / Binaries",FileName=name,Filter="UT4 game|"+name}) {
            if(dialog.ShowDialog(this)!=DialogResult.OK)return null;
            if(!String.Equals(Path.GetFileName(dialog.FileName),name,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choose "+name+" from your UT4 installation.");
            File.WriteAllText(PlaybackProfile.SettingsFile,dialog.FileName);
            sourcePlugin=HasSourcePlugin(dialog.FileName);
            return dialog.FileName;
        }
    }
    bool IsSaved(Replay row) {
        return row!=null && (showingSaved || savedIDs.Contains(row.sessionName));
    }
    bool UseSourceCommand(Replay row) {
        return sourcePlugin && (showingSaved || (showingFavorites && IsSaved(row)));
    }
    void SetupConsolePlayback() {
        if(Platform.Windows) {
            try {sourcePlugin=HasSourcePlugin(FindPlayer());}
            catch(Exception) {sourcePlugin=false;} // The separate launcher still has a file picker.
        }
        streamTimer.Tick+=delegate {
            var server=consoleStream;
            if(server==null)return;
            if(server.Failure!=null || server.Finished || server.Expired)
                EndConsoleStream(server.Failure ?? (server.Finished?"Local replay ended.":"Local command expired. Copy it again to play."));
        };
        Disposed+=delegate {
            streamTimer.Dispose();
            if(consoleStream!=null)consoleStream.Dispose();
        };
    }
    void EndConsoleStream(string message) {
        streamTimer.Stop();
        if(consoleStream!=null)consoleStream.Dispose();
        consoleStream=null;
        status.Text=message;
        UpdateBackupAction();
    }
    async void CopyLocalCommand(Replay row) {
        if(offlineTest || preparingCommand || restarting || !IsSaved(row))return;
        if(playbackWindow!=null) {ShowPlayback();return;}
        string path=archive,id=row.sessionName;
        LocalReplayServer next=null;
        preparingCommand=true;
        UpdateBackupAction();
        try {
            if(consoleStream!=null && (consoleStream.Finished || consoleStream.Expired || consoleStream.Failure!=null))
                EndConsoleStream("Previous local stream closed.");
            var server=consoleStream;
            if(server==null || !server.Matches(path,id)) {
                if(server!=null && server.Started && !server.Finished && MessageBox.Show(this,
                    "This will stop the current local replay stream. Switch matches?",
                    "Local playback",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                status.Text="Verifying the saved match…";
                next=await Task.Run(()=>new LocalReplayServer(path,id));
                var current=CurrentReplay();
                if(exiting || IsDisposed || restarting)return;
                if(current==null || current.sessionName!=id || archive!=path || !UseSourceCommand(current)) {
                    status.Text="Selection changed. No command copied.";
                    return;
                }
                server=next;
            }
            Clipboard.SetText(server.SourceCommand);
            if(next!=null) {
                if(consoleStream!=null)consoleStream.Dispose();
                consoleStream=next;
                next=null;
            }
            server.Touch();
            streamTimer.Start();
            status.Text="Copied. Paste in UT4 with ~ and Ctrl+V. Keep this browser running.";
        } catch(System.Runtime.InteropServices.ExternalException) {
            if(!IsDisposed)status.Text="Clipboard busy. Try copying again.";
        } catch(Exception ex) {
            if(!IsDisposed && !exiting)MessageBox.Show(this,ex.Message,"Local replay",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        } finally {
            if(next!=null)next.Dispose();
            preparingCommand=false;
            if(!IsDisposed && !exiting)UpdateBackupAction();
        }
    }
    async void PlayLocal() {
        var row=CurrentReplay();
        if(offlineTest || preparingCommand || !IsSaved(row))return;
        if(playbackWindow!=null) {ShowPlayback();return;}
        if(consoleStream!=null) {EndConsoleStream("Local replay stream stopped.");return;}
        string path=archive,exe;
        try {
            if(PlaybackProfile.Running())throw new InvalidOperationException("Close the running UT4 game first. Local playback uses a separate UT4 session.");
            exe=PlayerPath((ModifierKeys&Keys.Shift)!=0);
            if(exe==null)return;
        } catch(Exception ex) {MessageBox.Show(this,ex.Message,"Local playback");return;}
        var window=playbackWindow=new Form {Text="Local replay",Font=Font,BackColor=BackColor,ForeColor=ForeColor,
            StartPosition=FormStartPosition.Manual,FormBorderStyle=FormBorderStyle.FixedDialog,
            ClientSize=new Size(508,239),MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false};
        var title=new Label {Text=row.friendlyName,UseMnemonic=false,AutoEllipsis=true,Font=new Font(Font,FontStyle.Bold)};
        var message=new Label {Text="Verifying the backup and checking installed map packs…",UseMnemonic=false};
        var help=new Label {Text="Your regular UT4 profile stays separate. Closing UT4 ends local playback.",ForeColor=LauncherTheme.Muted};
        var command=new ActionButton {Text="Copy play command",Enabled=false};
        var close=new ActionButton {Text="Cancel"};
        title.SetBounds(20,18,468,28);message.SetBounds(20,54,468,62);help.SetBounds(20,121,468,60);
        command.SetBounds(20,187,200,36);close.SetBounds(327,187,161,36);
        window.Controls.AddRange(new Control[]{title,message,help,command,close});
        var stop=new CancellationTokenSource();
        LocalReplayServer server=null;
        PlaybackProfile profile=null;
        Process game=null;
        window.FormClosing+=delegate(object sender,FormClosingEventArgs e) {
            if(e.CloseReason==CloseReason.UserClosing) {
                e.Cancel=true;
                if(game==null)stop.Cancel();
                window.Hide();
            }
        };
        command.Click+=delegate {
            try {Clipboard.SetText(server.Command);stop.Cancel();message.Text="Command copied. In the UT4 console, paste it and press Enter.";}
            catch(System.Runtime.InteropServices.ExternalException){message.Text="Clipboard busy. Try again.";}
        };
        close.Click+=delegate {
            if(game==null) {stop.Cancel();close.Enabled=false;return;}
            stop.Cancel();
            try {
                if(!game.HasExited && !game.CloseMainWindow())message.Text="Close the UT4 window to stop playback.";
            } catch(InvalidOperationException) {message.Text="Waiting for UT4 to close…";}
        };
        window.Location=new Point(Left+(Width-window.Width)/2,Top+(Height-window.Height)/2);
        LauncherTheme.Apply(window);window.Show(this);UpdateBackupAction();
        string error=null;
        bool played=false;
        try {
            server=await Task.Run(()=>new LocalReplayServer(path,row.sessionName));
            stop.Token.ThrowIfCancellationRequested();
            profile=await Task.Run(()=>new PlaybackProfile(PlaybackProfile.GameRoot,server));
            stop.Token.ThrowIfCancellationRequested();
            if(profile.Missing.Count!=0 && MessageBox.Show(window,
                "Some required packages are missing or have different versions.\r\n\r\n"+
                String.Join("\r\n",profile.Missing.Take(8))+
                "\r\n\r\nTo use a matching copy, cancel and put it in the playback folder, then try again.\r\n"+profile.Packages+
                "\r\n\r\nContinuing may make UT4 request downloads or fail to play this match. Continue?",
                "Check installed content",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)throw new OperationCanceledException();
            stop.Token.ThrowIfCancellationRequested();
            var launched=DateTime.UtcNow;
            game=profile.Launch(exe);
            close.Text="Close UT4";command.Enabled=true;
            message.Text=Platform.Windows?"Starting UT4. Leave the game in front and its console closed until playback starts.":"Starting UT4. Use Copy play command to begin.";
            help.Text="If playback doesn’t start, copy the command, press ~ in UT4, paste and press Enter. No sign-in is needed.";
            bool attempted=false,sent=false;
            DateTime? ready=null;
            while(!game.HasExited) {
                await Task.Delay(500);
                if(game.HasExited)break;
                if(server.Failure!=null){message.Text=server.Failure;continue;}
                if(server.Streaming) {
                    played=true;
                    message.Text="Streaming from your backup on this computer.\r\nReplay chunk "+(server.LastChunk+1)+" of "+server.Count+" loaded.";
                    help.Text="Use the replay controls in UT4. At the final scoreboard, enter disconnect in the console or close UT4 to finish.";
                } else if(server.Started)message.Text="UT4 connected. Loading the map and replay data…";
                else if(stop.IsCancellationRequested)continue;
                else if(!attempted && Platform.Windows && (DateTime.UtcNow-launched).TotalSeconds<60) {
                    if(!ready.HasValue && !profile.Ready(launched)) {
                        if((DateTime.UtcNow-launched).TotalSeconds>24)message.Text="Still waiting for UT4. Copy play command to switch to manual start.";
                        continue;
                    }
                    if(!ready.HasValue)ready=DateTime.UtcNow;
                    if((DateTime.UtcNow-ready.Value).TotalSeconds<4)continue;
                    if(!PlaybackProfile.Foreground(game)) {
                        message.Text="Switch to the UT4 window to start your replay.";
                        continue;
                    }
                    attempted=true;
                    message.Text="Starting playback in UT4…";
                    await Task.Delay(650);
                    try {sent=await PlaybackProfile.StartCommand(game,server,stop.Token);}
                    catch(InvalidOperationException) {sent=false;}
                    if(stop.IsCancellationRequested)continue;
                    message.Text=sent?"Play command sent. Waiting for UT4 to connect…":"Couldn’t reach the UT4 console. Use Copy play command.";
                } else if((DateTime.UtcNow-launched).TotalSeconds>24)
                    message.Text=sent?"UT4 hasn’t connected since the command was sent. Try Copy play command.":
                        "Use Copy play command to start the replay manually.";
            }
        } catch(OperationCanceledException) {}
          catch(Exception ex) {error=ex.Message;}
        if(game!=null)game.Dispose();
        if(server!=null)server.Dispose();
        if(profile!=null) {
            close.Enabled=command.Enabled=false;message.Text="Closing local playback…";
            await Task.Run(()=>profile.Dispose());
            if(profile.CleanupError!=null)error="Check the separate playback folder. "+profile.CleanupError;
        }
        stop.Dispose();
        window.Dispose();playbackWindow=null;
        if(!IsDisposed && !exiting) {
            UpdateBackupAction();
            status.Text=played?"Local playback ended.":"Local playback closed.";
            if(error!=null)MessageBox.Show(this,error,"Local playback",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
    void ShowPlayback() {
        RestoreWindow();playbackWindow.Show();playbackWindow.Activate();
    }
}
