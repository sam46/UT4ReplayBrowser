using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// The normal Saved folder is exclusively a source of installed packages.
// A dedicated user directory keeps the local replay URL out of online games.
internal sealed class PlaybackProfile : IDisposable {
    const string Suffix="UT4ReplayBrowser";
    internal static string GameRoot {
        get {
            string documents=Environment.GetFolderPath(Platform.Windows?Environment.SpecialFolder.MyDocuments:Environment.SpecialFolder.ApplicationData);
            if(String.IsNullOrEmpty(documents))throw new IOException("Your user folder is unavailable.");
            return Path.Combine(documents,Platform.Windows?"":"Epic","UnrealTournament");
        }
    }
    internal static string GameFile {get{return Platform.Windows?"UE4-Win64-Shipping.exe":"UE4-Linux-Shipping";}}
    internal static string SettingsFile {get{return Path.Combine(Platform.Data,"local-player.path");}}
    internal readonly string Folder,Log,Packages;
    internal readonly List<string> Missing=new List<string>();
    readonly Dictionary<string,string> copies=new Dictionary<string,string>();
    readonly string ini;
    FileStream sessionLock;
    byte[] original;
    bool changed;
    internal string CleanupError;
    static readonly Regex PackageName=new Regex(@"^[a-zA-Z0-9_+.-]+\.pak\z",RegexOptions.IgnoreCase);
    // UT4 encodes each redirect as a URL, a space and newline, then the
    // expected MD5. Some older recordings use separate serialized strings.
    static readonly Regex PakRedirect=new Regex(@"(?i)([a-z0-9_+.-]+\.pak)(?:[ \t\r\n]+|\x00.{0,8}?)([0-9a-f]{32})\x00",RegexOptions.Singleline);
    static string FileHash(string file) {
        using(var stream=File.OpenRead(file))
        using(var md5=MD5.Create())return BitConverter.ToString(md5.ComputeHash(stream)).Replace("-","");
    }
    internal static void CheckPath(string path) {
        if((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) {
            // OneDrive directories may carry a cloud reparse tag. Only reject
            // actual links in the browser's profile via the Windows tag check.
            if(!Platform.Windows || IsLink(path))throw new IOException("Unexpected link in browser data at "+path);
        }
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr FindFirstFileW(string name,IntPtr data);
    [DllImport("kernel32.dll")]
    static extern bool FindClose(IntPtr handle);
    static bool IsLink(string path) {
        IntPtr data=Marshal.AllocHGlobal(600);
        try {
            var handle=FindFirstFileW(path,data);
            if(handle==new IntPtr(-1))return true;
            try { return (Marshal.ReadInt32(data,36)&0x20000000)!=0; }
            finally { FindClose(handle); }
        } finally { Marshal.FreeHGlobal(data); }
    }
    internal PlaybackProfile(string root,LocalReplayServer server) {
        Folder=Path.Combine(root,"Saved_"+Suffix);
        Log=Path.Combine(Folder,"Logs","UnrealTournament.log");
        string config=Path.Combine(Folder,"Config",Platform.Windows?"WindowsNoEditor":"LinuxNoEditor");
        ini=Path.Combine(config,"Engine.ini");
        Packages=Path.Combine(Folder,"Paks","DownloadedPaks");
        try {
            foreach(string path in new[]{Folder,Path.Combine(Folder,"Config"),config,Path.Combine(Folder,"Paks"),Packages}) {
                CheckPath(path);Directory.CreateDirectory(path);
            }
            string lockFile=Path.Combine(Folder,"browser.lock");
            CheckPath(lockFile);
            sessionLock=File.Open(lockFile,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            StagePackages(root,server.Header);
            CheckPath(ini);
            original=File.Exists(ini)?File.ReadAllBytes(ini):null;
            changed=true;
            File.WriteAllText(ini,"[NetworkReplayStreaming]\r\nDefaultFactoryName=HttpNetworkReplayStreaming\r\n\r\n"+
                "[HttpNetworkReplayStreaming]\r\nServerURL=\""+server.Url+"\"\r\n",new UTF8Encoding(false));
        } catch {Dispose();throw;}
    }
    void StagePackages(string root,byte[] header) {
        var requested=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string text=Encoding.ASCII.GetString(header);
        foreach(Match m in PakRedirect.Matches(text)) requested[m.Groups[1].Value]=m.Groups[2].Value;
        foreach(Match m in Regex.Matches(text,@"[a-zA-Z0-9_+.-]+\.pak\b",RegexOptions.IgnoreCase))
            if(!requested.ContainsKey(m.Value))requested.Add(m.Value,null);
        var sources=new[]{"DownloadedPaks","MyContent"}.Select(p=>Path.Combine(root,"Saved","Paks",p)).ToArray();
        var installed=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var source in sources)if(Directory.Exists(source))
            foreach(string file in Directory.EnumerateFiles(source,"*.pak"))installed[Path.GetFileName(file)]=file;
        // Some recordings omit the netcode dependency from their redirects.
        // UT's aim trainer also loads its animation during startup.
        // Some servers record no redirects. Prefer packs containing both the
        // LiandriRobotNew character and the NCP weapon classes in that case.
        string[] netcode={"WipeoutMutator","MutInstagibNCP","NCWepMut","UTPlus","NCStockWeapons","ElimPlusMutator"};
        var alternatives=netcode.Select(n=>n+"-WindowsNoEditor.pak").ToArray();
        if(Platform.Windows && !alternatives.Any(requested.ContainsKey)) {
            const string common="NCWepMut-WindowsNoEditor.pak";
            string fallback=requested.Count>0 && installed.ContainsKey(common)?common:alternatives.FirstOrDefault(installed.ContainsKey);
            if(fallback!=null)requested[fallback]=null;
        }
        foreach(var entry in requested) {
            if(!PackageName.IsMatch(entry.Key))throw new InvalidDataException("Invalid package name.");
            string target=Path.Combine(Packages,entry.Key);
            CheckPath(target);
            if(File.Exists(target)) {
                if(entry.Value!=null && !String.Equals(entry.Value,FileHash(target),StringComparison.OrdinalIgnoreCase))
                    Missing.Add(entry.Key+" (different version in playback folder)");
                continue;
            }
            string file;
            if(!installed.TryGetValue(entry.Key,out file)) {Missing.Add(entry.Key);continue;}
            var hash=FileHash(file);
            if(entry.Value!=null && !String.Equals(entry.Value,hash,StringComparison.OrdinalIgnoreCase)) {
                Missing.Add(entry.Key+" (different version)");continue;
            }
            File.Copy(file,target,false);
            copies[target]=hash;
        }
    }
    internal static bool Running() {
        bool running=false;
        foreach(var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameFile)))
            using(process)running=true;
        return running;
    }
    internal Process Launch(string exe) {
        if(Running())throw new InvalidOperationException("Close UT4 first, then select Play locally again.");
        if(!String.Equals(Path.GetFileName(exe),GameFile,StringComparison.OrdinalIgnoreCase) || !File.Exists(exe))
            throw new IOException("Select the UT4 shipping executable.");
        return Process.Start(new ProcessStartInfo {
            FileName=exe,WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false,
            Arguments="UnrealTournament -epicapp=UnrealTournament -epicenv=Prod -EpicPortal -saveddirsuffix="+Suffix+
                " -NoAutoLogin -skiplastid -nomovie -nosplash -windowed -ResX=1280 -ResY=720"
        });
    }
    internal bool Ready(DateTime launched) {
        try {
            if(!File.Exists(Log) || File.GetLastWriteTimeUtc(Log)<launched.AddSeconds(-2))return false;
            using(var file=new FileStream(Log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(file)) {
                string line;
                while((line=reader.ReadLine())!=null)
                    // Some builds buffer the final initialization message until exit.
                    if(line.Contains("LogLoad: (Engine Initialization)") || line.Contains("LogLoad: Game class is 'UTMenuGameMode'"))return true;
            }
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
        return false;
    }
    // Only try the console shortcut with this launch's own viewport in front.
    // Address all command text and Enter directly to that window.
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr window,uint message,IntPtr key,IntPtr flags);
    static bool GameWindow(Process game,IntPtr window) {
        uint pid;
        return window!=IntPtr.Zero && !game.HasExited && GetWindowThreadProcessId(window,out pid)!=0 &&
            pid==game.Id && game.MainWindowTitle.Trim().Equals("UnrealTournament",StringComparison.OrdinalIgnoreCase);
    }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    internal static bool Foreground(Process game) {
        try {
            game.Refresh();
            return GameWindow(game,game.MainWindowHandle) && GetForegroundWindow()==game.MainWindowHandle;
        } catch(InvalidOperationException) {return false;}
    }
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint key,uint mode);
    static bool Key(IntPtr window,int key) {
        int flags=((int)MapVirtualKey((uint)key,0)<<16)|1;
        return PostMessage(window,0x100,(IntPtr)key,(IntPtr)flags) &&
            PostMessage(window,0x101,(IntPtr)key,(IntPtr)(flags|unchecked((int)0xc0000000)));
    }
    internal static async Task<bool> StartCommand(Process game,LocalReplayServer server,CancellationToken token) {
        if(!Platform.Windows || server.Started || game.HasExited)return false;
        game.Refresh();
        var window=game.MainWindowHandle;
        if(new[]{16,17,18,91,92,0xc0}.Any(k=>GetAsyncKeyState(k)<0) || token.IsCancellationRequested ||
            !Foreground(game) || game.MainWindowHandle!=window)return false;
        if(!Key(window,0xc0))return false;
        await Task.Delay(900);
        if(token.IsCancellationRequested || server.Started || !Foreground(game) || game.MainWindowHandle!=window)return false;
        // This build of UT4 ignores bare WM_CHAR. Its message loop translates
        // key pairs for ASCII letters, digits and the space in demoplay.
        foreach(char ch in server.Command.ToUpperInvariant())if(!Key(window,ch))return false;
        await Task.Delay(650);
        return !token.IsCancellationRequested && Foreground(game) && game.MainWindowHandle==window && !server.Started && Key(window,13);
    }
    public void Dispose() {
        if(sessionLock==null)return;
        try {
            if(changed){
                CheckPath(ini);
                if(original==null)File.Delete(ini);
                else File.WriteAllBytes(ini,original);
            }
            foreach(var entry in copies) {
                CheckPath(entry.Key);
                if(File.Exists(entry.Key) && FileHash(entry.Key)==entry.Value)File.Delete(entry.Key);
            }
        } catch(Exception ex) {CleanupError=ex.Message;}
        finally {sessionLock.Dispose();sessionLock=null;}
    }
}
