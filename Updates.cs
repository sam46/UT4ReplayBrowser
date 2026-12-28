using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class AppRelease {
    internal const string Releases="https://github.com/sam46/UT4ReplayBrowser/releases";
    const string Latest="https://api.github.com/repos/sam46/UT4ReplayBrowser/releases/latest";
    const int Limit=64*1024*1024;
    static readonly HttpClient Client=NetworkActivity.Client(120,64);
    internal static readonly string Package=Platform.Windows?"UT4ReplayBrowser.exe":"UT4ReplayBrowser-linux-x64.tar.gz";
    static readonly Version Build=typeof(AppRelease).Assembly.GetName().Version;
    internal static readonly bool Development=Build.Major==0 && Build.Minor==0 && Build.Build==0;
    internal static readonly Version Current=Development?new Version(1,7,1):new Version(Build.ToString(3));
    internal Version Version;
    string digest;
    int size;
    internal bool Newer {get{return Version>Current;}}
    internal string Tag {get{return "v"+Version;}}
    internal string DisplaySize {get{return size<1000000?Math.Ceiling(size/1000.0)+" KB":(size/1000000.0).ToString("0.#")+" MB";}}
    public sealed class Asset {
        public string name {get;set;}
        public string digest {get;set;}
        public int size {get;set;}
    }
    public sealed class Release {
        public string tag_name {get;set;}
        public bool draft {get;set;}
        public bool prerelease {get;set;}
        public Asset[] assets {get;set;}
    }
    internal static AppRelease Parse(string json) {
        var info=new JavaScriptSerializer().Deserialize<Release>(json);
        Version version;
        if(info==null || info.draft || info.prerelease || !Regex.IsMatch(info.tag_name??"",@"\Av[0-9]+\.[0-9]+\.[0-9]+\z") ||
           !System.Version.TryParse(info.tag_name.Substring(1),out version) || "v"+version!=info.tag_name)
            throw new InvalidDataException("GitHub did not return a stable release.");
        var release=new AppRelease {Version=version};
        if(!release.Newer) return release;
        var asset=(info.assets??new Asset[0]).SingleOrDefault(a=>a.name==Package);
        if(asset==null || asset.size<=0 || asset.size>Limit || !Regex.IsMatch(asset.digest??"",@"\Asha256:[0-9a-fA-F]{64}\z"))
            throw new InvalidDataException("The release is missing a verified download for this platform.");
        release.digest=asset.digest.Substring(7);
        release.size=asset.size;
        return release;
    }
    internal static bool Trusted(Uri url) {
        return url.IsAbsoluteUri && url.Scheme=="https" && url.IsDefaultPort && url.UserInfo=="" &&
            (url.Host=="github.com" || url.Host=="api.github.com" || url.Host=="release-assets.githubusercontent.com" ||
             url.Host=="objects.githubusercontent.com");
    }
    static async Task<byte[]> Fetch(string address,CancellationToken token) {
        var url=new Uri(address);
        for(int hop=0;hop<5 && Trusted(url);hop++) {
            using(var request=new HttpRequestMessage(HttpMethod.Get,url)) {
                request.Headers.UserAgent.ParseAdd("UT4ReplayBrowser/"+Current);
                using(var response=await Client.SendAsync(request,token).ConfigureAwait(false)) {
                    int code=(int)response.StatusCode;
                    if(code==301 || code==302 || code==303 || code==307 || code==308) {
                        if(response.Headers.Location==null) break;
                        url=new Uri(url,response.Headers.Location);
                        continue;
                    }
                    if(code==403 || code==429)throw new IOException("GitHub limited requests. Try again later.");
                    if(code!=200)throw new IOException("GitHub returned HTTP "+code+". Try again later.");
                    return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                }
            }
        }
        throw new InvalidDataException("GitHub returned an unexpected download location.");
    }
    internal static async Task<AppRelease> Check(CancellationToken token) {
        return Parse(Encoding.UTF8.GetString(await Fetch(Latest,token).ConfigureAwait(false)));
    }
    internal async Task<byte[]> Download(CancellationToken token) {
        if(!Newer) throw new InvalidOperationException("Already up to date.");
        return await Fetch(Releases+"/download/"+Tag+"/"+Package,token).ConfigureAwait(false);
    }
    internal void Verify(byte[] bytes) {
        if(!Newer || bytes.Length!=size)throw new InvalidDataException("Unexpected update version or size.");
        using(var sha=SHA256.Create()) {
            string actual=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
            if(!String.Equals(actual,digest,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update checksum mismatch. The current installation is unchanged.");
        }
    }
    [DllImport("libc",SetLastError=true)]
    static extern int chmod(string path,uint mode);
    // Only extract the expected regular executable to a file we own. Never
    // unpack arbitrary archive paths into the installation directory.
    static void ExtractLinux(byte[] bytes,string stage) {
        string archive=stage+".tar.gz";
        try {
            File.WriteAllBytes(archive,bytes);
            var options=new ProcessStartInfo {
                FileName="/usr/bin/tar",WorkingDirectory=Path.GetDirectoryName(stage),
                Arguments="-xOzf "+Path.GetFileName(archive)+" -- UT4ReplayBrowser",
                UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true
            };
            options.EnvironmentVariables.Remove("TAR_OPTIONS");
            using(var process=Process.Start(options))
            using(var file=new FileStream(stage,FileMode.CreateNew,FileAccess.Write)) {
                var input=process.StandardOutput.BaseStream;
                var buffer=new byte[65536];
                int count;
                while((count=input.Read(buffer,0,buffer.Length))>0) {
                    if(file.Length+count>128*1024*1024)throw new InvalidDataException("Unexpected application size.");
                    file.Write(buffer,0,count);
                }
                process.WaitForExit();
                if(process.ExitCode!=0 || file.Length==0)throw new InvalidDataException("Could not extract the Linux update.");
            }
            using(var input=File.OpenRead(stage))
                if(input.ReadByte()!=127 || input.ReadByte()!=69 || input.ReadByte()!=76 || input.ReadByte()!=70 ||
                   input.ReadByte()!=2 || chmod(stage,493)!=0)throw new InvalidDataException("Invalid Linux executable.");
        } finally {if(File.Exists(archive))File.Delete(archive);}
    }
    internal static string Executable() {
        if(Platform.Windows) return typeof(AppRelease).Assembly.Location;
        using(var current=Process.GetCurrentProcess()) {
            string file=current.MainModule.FileName;
            if(Path.GetFileName(file)!="UT4ReplayBrowser")
                throw new IOException("Use the bundled UT4ReplayBrowser executable for in-app updates on Linux.");
            return file;
        }
    }
    internal string Stage(byte[] bytes,string target) {
        Verify(bytes);
        PlaybackProfile.CheckPath(target);
        string stage=Path.Combine(Path.GetDirectoryName(target),Path.GetRandomFileName());
        try {
            if(Platform.Windows) {
                using(var file=new FileStream(stage,FileMode.CreateNew,FileAccess.Write)) file.Write(bytes,0,bytes.Length);
                var version=AssemblyName.GetAssemblyName(stage).Version;
                if(version.ToString(3)!=Version.ToString())throw new InvalidDataException("The executable version does not match the release.");
            } else ExtractLinux(bytes,stage);
            return stage;
        } catch {
            if(File.Exists(stage)) File.Delete(stage);
            throw;
        }
    }
    // Keep the original in the same directory until the replacement starts.
    internal static void Swap(string target,string stage,string previous,Action launch) {
        File.Move(target,previous);
        try {
            File.Move(stage,target);
            try {launch();}
            catch {File.Move(target,stage);throw;}
        } catch {
            File.Move(previous,target);
            throw;
        }
    }
    internal static void Restart(string target,string stage) {
        string nonce=Guid.NewGuid().ToString("N");
        using(var current=Process.GetCurrentProcess()) {
            string args="--updated "+current.Id+" "+nonce;
            Swap(target,stage,target+".previous-"+nonce,delegate {
                using(var child=Process.Start(new ProcessStartInfo(target,args) {
                    WorkingDirectory=Path.GetDirectoryName(target),UseShellExecute=false
                })) {if(child==null)throw new IOException("Could not restart the browser.");}
            });
        }
    }
    internal static void WaitForRestart(string[] args) {
        int pid;
        if(args.Length!=3 || args[0]!="--updated" || !Int32.TryParse(args[1],out pid) || pid<=0 || !Replay.ValidID(args[2]))return;
        try {
            try {using(var parent=Process.GetProcessById(pid)) if(!parent.WaitForExit(15000))return;}
            catch(ArgumentException) {} // Already exited.
            File.Delete(Executable()+".previous-"+args[2]);
        } catch(Exception) {} // Windows may keep the previous binary locked.
    }
}

public sealed partial class Browser {
    readonly TabPage updatesPage=new TabPage("Updates");
    readonly Label updateMessage=new Label {TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
    readonly Label newestBuild=new Label {Text="Not checked"};
    readonly Button checkUpdates=new ActionButton {Text="Check for updates"};
    readonly Button installUpdate=new ActionButton {Text="Update",Enabled=false};
    readonly ActionButton headerUpdate=new ActionButton {Kind=ActionButton.Style.Primary,Visible=false,Enabled=false};
    readonly CancellationTokenSource updateStop=new CancellationTokenSource();
    readonly System.Windows.Forms.Timer updateTimer=new System.Windows.Forms.Timer {Interval=60000};
    CancellationTokenSource installStop;
    DateTime nextUpdateCheck;
    AppRelease availableRelease;
    bool restarting,checkingRelease;
    void BuildUpdates() {
        updatesPage.Bounds=tabs.DisplayRectangle;
        var blue=LauncherTheme.Link;
        var muted=LauncherTheme.Muted;
        var bold=new Font(Font.FontFamily,12,FontStyle.Bold);
        Action<Control,int,int,int,int> place=(control,x,y,w,h)=>{
            control.SetBounds(x,y,w,h);updatesPage.Controls.Add(control);
        };
        place(new Label {Text="Application updates",Font=new Font(Font.FontFamily,18,FontStyle.Bold)},24,20,600,42);
        place(new Label {Text="The browser checks GitHub at startup and every 24 hours. You choose when to update.",ForeColor=muted},26,66,850,26);
        var panel=new Panel {BackColor=LauncherTheme.Card};
        place(panel,26,112,updatesPage.ClientSize.Width-52,211);
        panel.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        Action<Control,int,int,int,int> add=(control,x,y,w,h)=>{
            control.SetBounds(x,y,w,h);panel.Controls.Add(control);
        };
        add(new Label {Text="Installed version",ForeColor=muted},22,18,280,23);
        add(new Label {Text="v"+AppRelease.Current+(AppRelease.Development?"  ·  Local build":""),Font=bold},22,44,310,34);
        add(new Label {Text="Latest release",ForeColor=muted},353,18,240,23);
        newestBuild.Font=bold;
        add(newestBuild,353,44,350,34);
        checkUpdates.Click+=async delegate {await CheckRelease(false);};
        headerUpdate.Click+=async delegate {await InstallRelease();};
        installUpdate.Click+=async delegate {
            if(installStop!=null)installStop.Cancel();
            else await InstallRelease();
        };
        tips.SetToolTip(headerUpdate,"Install this release and restart the browser. Automatic backups will resume if enabled.");
        ((ActionButton)installUpdate).Kind=ActionButton.Style.Primary;
        add(checkUpdates,22,87,196,42);
        add(installUpdate,230,87,132,42);
        var releases=new LinkLabel {Text="View releases on GitHub",LinkColor=blue,TextAlign=ContentAlignment.MiddleLeft};
        releases.LinkClicked+=delegate {OpenUpdateLink(AppRelease.Releases);};
        add(releases,392,87,255,42);
        updateMessage.Text="Downloads are checked against the SHA-256 checksum published by GitHub.";
        updateMessage.ForeColor=muted;
        add(updateMessage,23,139,panel.Width-46,60);
        updateMessage.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
        if(Platform.Windows)BuildPluginControls(bold);
        int dataTop=Platform.Windows?469:357;
        place(new Label {Text="App data",Font=bold},26,dataTop,480,28);
        place(new Label {Text="Settings, favorites and indexes are stored here. Updates leave your replay archive in place.",ForeColor=muted},26,dataTop+30,900,25);
        var data=new LinkLabel {Text=Platform.Data,LinkColor=blue,AutoEllipsis=true,UseMnemonic=false};
        place(data,26,dataTop+56,updatesPage.ClientSize.Width-52,28);
        data.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        data.LinkClicked+=delegate {OpenUpdateLink(Platform.Data);};
        // A short clock tick catches up after sleep, including while hidden in the tray.
        updateTimer.Tick+=async delegate {await CheckRelease(true);};
        Shown+=async delegate {
            if(offlineTest)return;
            updateTimer.Start();
            await CheckRelease(true);
        };
        Disposed+=delegate {
            if(updateStop.IsCancellationRequested)return;
            updateTimer.Dispose();updateStop.Cancel();updateStop.Dispose();
        };
    }
    void OpenUpdateLink(string path) {
        try {Process.Start(new ProcessStartInfo {FileName=path,UseShellExecute=true});}
        catch(Exception ex) {updateMessage.Text="Could not open the link. "+ex.Message;}
    }
    void UpdateReleaseButtons() {
        bool newer=availableRelease!=null && availableRelease.Newer;
        bool installing=installStop!=null;
        bool canInstall=newer && !checkingRelease && !installing;
        checkUpdates.Enabled=!checkingRelease && !installing;
        headerUpdate.Enabled=canInstall;
        headerUpdate.Text=installing?"Updating…":newer?"↑  Update to "+availableRelease.Tag:"";
        headerUpdate.Visible=newer;
        LayoutHeaderActions();
        installUpdate.Text=installing?"Cancel":"Update";
        installUpdate.Enabled=installing || canInstall;
    }
    async Task CheckRelease(bool scheduled) {
        if(offlineTest || exiting || checkingRelease || installStop!=null || (scheduled && DateTime.UtcNow<nextUpdateCheck))return;
        checkingRelease=true;
        UpdateReleaseButtons();
        if(availableRelease==null)newestBuild.Text="Checking…";
        updateMessage.Text="Checking GitHub for a stable release…";
        try {
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(updateStop.Token)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                var latest=await Task.Run(()=>AppRelease.Check(timeout.Token));
                timeout.Token.ThrowIfCancellationRequested();
                if(exiting || IsDisposed)return;
                availableRelease=latest;
                newestBuild.Text=latest.Tag+(latest.Newer?"  ·  "+latest.DisplaySize:"");
                updateMessage.Text=latest.Newer?"Choose Update to download, verify and install "+latest.Tag+". The browser will restart automatically.":
                    "You’re up to date. Last checked "+DateTime.Now.ToString("g")+".";
            }
        } catch(Exception ex) {
            // Leave the most recent successful offer in place if GitHub is temporarily unreachable.
            if(!exiting && !IsDisposed) {
                if(availableRelease==null)newestBuild.Text="Check failed";
                updateMessage.Text="Could not check for updates. "+(ex is OperationCanceledException?"The connection timed out.":ex.Message);
            }
        } finally {
            checkingRelease=false;
            nextUpdateCheck=DateTime.UtcNow.AddDays(1);
            if(!exiting && !IsDisposed)UpdateReleaseButtons();
        }
    }
    async Task WaitForPlaybackOrBackup(CancellationToken token) {
        while(playbackWindow!=null || preparingCommand || consoleStream!=null || manualID!=null || (single && cancellation!=null)) {
            updateMessage.Text=consoleStream!=null?"Update ready. Finish playback or choose Stop local stream in the tray to restart.":
                "Update ready. The browser will restart when "+(playbackWindow!=null || preparingCommand?"local playback":"your backup")+" finishes.";
            await Task.Delay(500,token);
        }
        token.ThrowIfCancellationRequested();
    }
    async Task InstallRelease() {
        var release=availableRelease;
        if(offlineTest || exiting || checkingRelease || installStop!=null || release==null || !release.Newer)return;
        installStop=CancellationTokenSource.CreateLinkedTokenSource(updateStop.Token);
        var token=installStop.Token;
        tabs.SelectedTab=updatesPage;
        UpdateReleaseButtons();
        string stage=null;
        bool resumeAuto=false;
        try {
            string target=AppRelease.Executable();
            updateMessage.Text="Downloading "+release.Tag+" and verifying the checksum…";
            var bytes=await release.Download(token);
            await WaitForPlaybackOrBackup(token);
            stage=await Task.Run(()=>release.Stage(bytes,target));
            await WaitForPlaybackOrBackup(token);
            restarting=true;
            Enabled=false;tray.Visible=false;
            updateMessage.Text="Finishing pending writes and restarting…";
            CancelReads();StopPreviewCheck();
            if(cancellation!=null) {
                resumeAuto=!cancellation.IsCancellationRequested;
                cancellation.Cancel();
                while(cancellation!=null)await Task.Delay(50,token);
            }
            if(library!=null) {library.Dispose();await library.Completion;}
            token.ThrowIfCancellationRequested();
            AppRelease.Restart(target,stage);
            stage=null;
            exiting=true;
            Close();
        } catch(Exception ex) {
            if(!IsDisposed && !exiting) {
                updateMessage.Text=token.IsCancellationRequested?"Update canceled.":"Update failed. "+
                    (ex is OperationCanceledException?"The connection timed out.":ex.Message);
                if(restarting) {
                    restarting=false;Enabled=true;tray.Visible=Platform.Windows;
                    StartLibrary();
                    if(resumeAuto)ToggleBackup(false);
                }
            }
        } finally {
            if(stage!=null)try {File.Delete(stage);}catch(IOException){}catch(UnauthorizedAccessException){}
            installStop.Dispose();installStop=null;
            if(!IsDisposed && !exiting)UpdateReleaseButtons();
        }
    }
}
