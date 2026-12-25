using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

public enum Verdict { Keep, Unknown, Exclude }

public sealed class MatchRule {
    public string[] Servers {get;set;}
    public string[] Players {get;set;}
    public bool RequireBoth {get;set;}
    public int GraceHours {get;set;}
    public string Revision {get;set;}
    public MatchRule() { Servers=new string[0];Players=new string[0];GraceHours=24; }
    [ScriptIgnore] public bool Empty {get{return Servers.Length+Players.Length==0;}}
    public Verdict Evaluate(MatchDetails d) {
        if(Empty) return Verdict.Keep;
        if(d==null) return Verdict.Unknown;
        var eq=StringComparer.OrdinalIgnoreCase;
        bool server=Servers.Contains(d.Host,eq);
        bool player=Players.Length>0 && d.Players.Any(p=>Players.Contains(p,eq));
        if(RequireBoth && Servers.Length>0 && Players.Length>0 ? server && player : server || player)
            return Verdict.Keep;
        if((Servers.Length>0 && String.IsNullOrWhiteSpace(d.Host)) || (Players.Length>0 && d.Players.Count==0))
            return Verdict.Unknown;
        return Verdict.Exclude;
    }
    public string Summary() {
        var groups=new List<string>();
        if(Servers.Length>0) groups.Add("Servers ("+String.Join(", ",Servers)+")");
        if(Players.Length>0) groups.Add("Players ("+String.Join(", ",Players)+")");
        return String.Join(RequireBoth?" AND ":" OR ",groups);
    }
    public bool Valid() {
        return Servers!=null && Players!=null && !Empty && (GraceHours==24 || GraceHours==168 || GraceHours==0)
            && Servers.Concat(Players).All(x=>!String.IsNullOrWhiteSpace(x) && x==x.Trim() && x.Length<=128)
            && Replay.ValidID(Revision);
    }
}

// The policy belongs to this app and archive. Never load instructions from downloaded match folders.
public sealed class Retention {
    readonly string root,folder,settings;
    readonly object gate=new object();
    public MatchRule Active {get;private set;}
    public bool LoadError {get;private set;}
    internal Func<DateTime> UtcNow=()=>DateTime.UtcNow;
    public Retention(string archive,string storage=null) {
        root=Path.GetFullPath(archive).TrimEnd(Path.DirectorySeparatorChar);
        string key;
        using(var hash=SHA256.Create()) key=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Platform.Windows?root.ToUpperInvariant():root))).Replace("-","");
        // Keep paths short enough for classic .NET Framework on Windows.
        folder=Path.Combine(storage??Path.Combine(Platform.Data,".replay-retention"),key.Substring(0,24));
        settings=Path.Combine(folder,"policy.json");
        try {
            if(File.Exists(settings)) {
                var saved=new JavaScriptSerializer().Deserialize<MatchRule>(File.ReadAllText(settings));
                if(saved!=null && saved.Valid()) Active=saved;
                else LoadError=true;
            }
        } catch(Exception) {LoadError=true;}
    }
    public void Set(MatchRule rule) {
        lock(gate) {
            if(rule==null) File.Delete(settings);
            else {
                rule.Revision=Guid.NewGuid().ToString("N");
                if(!rule.Valid()) throw new InvalidDataException("Select a server or player first.");
                Directory.CreateDirectory(folder);
                ReplayArchive.Atomic(settings,Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(rule)));
            }
            Active=rule;LoadError=false;
        }
    }
    string Marker(MatchRule rule,string id) {
        if(!Replay.ValidID(id)) throw new InvalidDataException("Invalid replay ID.");
        return Path.Combine(folder,rule.Revision,id+".txt");
    }
    public bool Skipped(string id) {
        lock(gate) {
            if(Active==null) return false;
            string file=Marker(Active,id);
            return File.Exists(file) && File.ReadAllText(file)=="removed";
        }
    }
    public bool Inspect(Replay row,MatchDetails d,CancellationToken token,out string note) {
        note=null;
        string id=row.sessionName;
        MatchRule rule;
        string marker;
        lock(gate) {
            rule=Active;
            if(rule==null || row.bIsLive || d==null || d.Coverage!="Full recording" || String.IsNullOrEmpty(d.LocalStamp)) return false;
            marker=Marker(rule,id);
            if(rule.Evaluate(d)!=Verdict.Exclude) {
                if(File.Exists(marker)) File.Delete(marker);
                return false;
            }
            if(rule.GraceHours>0) {
                string[] fields=File.Exists(marker)?File.ReadAllLines(marker):new string[0];
                long ticks;
                if(fields.Length!=2 || fields[0]!=d.LocalStamp || !Int64.TryParse(fields[1],out ticks) || ticks<=0 || ticks>DateTime.MaxValue.Ticks) {
                    ticks=UtcNow().AddHours(rule.GraceHours).Ticks;
                    Directory.CreateDirectory(Path.GetDirectoryName(marker));
                    ReplayArchive.Atomic(marker,Encoding.UTF8.GetBytes(d.LocalStamp+"\n"+ticks));
                }
                var due=new DateTime(ticks,DateTimeKind.Utc);
                if(due>UtcNow()) {note="Due "+due.ToLocalTime().ToString("g");return false;}
            }
        }
        string path=Path.Combine(root,"Matches",id);
        // Confirm both the recorded checksums and the rule against the actual recording before removal.
        List<string> files=VerifiedFiles(path,id,token);
        if(files==null || MatchReader.Stamp(path,row)!=d.LocalStamp ||
            rule.Evaluate(MatchDetails.FromArchive(path,row,token))!=Verdict.Exclude) {
            note="Protected · check files";return false;
        }
        lock(gate) {
            token.ThrowIfCancellationRequested();
            if(Active!=rule || !File.Exists(settings) || File.ReadAllText(settings)!=new JavaScriptSerializer().Serialize(rule)) return false;
            if(MatchReader.Stamp(path,row)!=d.LocalStamp) {note="Protected · changed";return false;}
            Directory.CreateDirectory(Path.GetDirectoryName(marker));
            // Rename first so the catalog never exposes a partially removed replay.
            string staged=Path.Combine(Path.GetDirectoryName(path),".removing-"+Guid.NewGuid().ToString("N"));
            lock(LocalReplayServer.Playing) {
                if(LocalReplayServer.Playing.Contains(path)) {note="Protected · playing locally";return false;}
                ReplayArchive.Atomic(marker,Encoding.UTF8.GetBytes("removed"));
                try { Directory.Move(path,staged); }
                catch {File.Delete(marker);throw;}
            }
            try {
                foreach(string relative in files) File.Delete(Path.Combine(staged,relative));
                foreach(string sub in new[]{"events","checkpoints"}) Directory.Delete(Path.Combine(staged,sub),false);
                File.Delete(Path.Combine(staged,"SHA256SUMS.txt"));
                Directory.Delete(staged,false);
                Log("Retention removed "+id);
            } catch(Exception e) {Log("Review incomplete cleanup at "+staged+"  "+e.Message);}
            return true;
        }
    }
    void Log(string text) {
        try {File.AppendAllText(Path.Combine(root,"backup.log"),DateTime.Now.ToString("s")+"  "+text+Environment.NewLine);}
        catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    static bool Linked(string path) {return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;}
    static List<string> VerifiedFiles(string path,string id,CancellationToken token) {
        string sums=Path.Combine(path,"SHA256SUMS.txt");
        for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent) if(Linked(dir.FullName)) return null;
        if(Linked(sums) || new FileInfo(sums).Length>4194304) return null;
        var allowed=new Regex(@"\A(?:"+id+@"\.(?:demo|header|final|replayinfo)|(?:match|checkpoints|stream)\.json|events/event[0-9]+|checkpoints/checkpoint[0-9]+)\z");
        var hashes=new Dictionary<string,string>();
        foreach(string line in File.ReadAllLines(sums)) {
            if(line.Length<=66 || line.Substring(64,2)!="  ") return null;
            string name=line.Substring(66).Replace('\\','/');
            if(!allowed.IsMatch(name)) return null;
            string relative=name.Replace('/',Path.DirectorySeparatorChar);
            if(hashes.ContainsKey(relative)) return null;
            hashes.Add(relative,line.Substring(0,64));
        }
        foreach(string name in new[]{id+".demo",id+".header",id+".final",id+".replayinfo","match.json","stream.json","checkpoints.json"})
            if(!hashes.ContainsKey(name)) return null;
        if(!new HashSet<string>(Directory.GetDirectories(path).Select(Path.GetFileName)).SetEquals(new[]{"checkpoints","events"})) return null;
        var disk=new List<string>();
        foreach(string sub in new[]{"","checkpoints","events"}) {
            string dir=Path.Combine(path,sub);
            if(Linked(dir) || (sub!="" && Directory.GetDirectories(dir).Length>0)) return null;
            foreach(string file in Directory.GetFiles(dir)) {
                if(Linked(file)) return null;
                if(file!=sums) disk.Add(file.Substring(path.Length+1));
            }
        }
        if(!new HashSet<string>(disk).SetEquals(hashes.Keys)) return null;
        foreach(string name in disk) {
            token.ThrowIfCancellationRequested();
            using(var sha=SHA256.Create())
            using(var stream=File.OpenRead(Path.Combine(path,name)))
                if(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!=hashes[name]) return null;
        }
        return disk;
    }
}
