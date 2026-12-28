using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

public sealed class MatchDetails {
    public string Host {get;set;}
    public string Mode {get;set;}
    public string Evidence {get;set;}
    public List<string> Players {get;set;}
    public List<string> Bots {get;set;}
    public string Coverage {get;set;}
    public int Samples {get;set;}
    public long Duration {get;set;}
    public string LocalStamp {get;set;}
    public int? MaxShockCombos {get;set;}
    public int StatsVersion {get;set;}
    public MatchDetails() {
        Players=new List<string>(); Bots=new List<string>();
        Host=""; Mode=""; Evidence=""; Coverage="Opening";
    }
    public bool Contains(string text) {
        return Host.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0 ||
            Mode.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0 ||
            Players.Any(s=>s.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0) ||
            Bots.Any(s=>s.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0);
    }
    // Build 3525360 replicates fields at bit offsets, not necessarily on byte boundaries.
    // Validate the packed bit count, FString length and terminator before using a value.
    static string ReadText(byte[] a,ref int p,int limit) {
        int bits=0;
        for(int shift=0;shift<=14;shift+=7) {
            if(p>=a.Length) return null;
            int part=a[p++];
            bits|=(part>>1)<<shift;
            if((part&1)==0) break;
            if(shift==14) return null;
        }
        if(p+4>a.Length) return null;
        int len=BitConverter.ToInt32(a,p); p+=4;
        if(len==0 || len>limit || len< -limit) return null;
        int bytes=len<0 ? -2*len : len;
        if(bits!=32+bytes*8 || p+bytes>a.Length || a[p+bytes-1]!=0 || (len<0 && a[p+bytes-2]!=0)) return null;
        string s=len<0 ? Encoding.Unicode.GetString(a,p,bytes-2) : Encoding.GetEncoding(1252).GetString(a,p,bytes-1);
        p+=bytes;
        return s.IndexOf('\0')>=0 ? null : s.Trim();
    }
    static string Clean(string text) {
        return Regex.Replace(Regex.Replace(text,@"<[^>]{0,120}>",""),@"[\p{C}\s]+"," ").Trim();
    }
    void Server(string label,string message) {
        string title=Clean(label);
        int at=title.IndexOf(" on ",StringComparison.OrdinalIgnoreCase);
        if(at>0 && at<52) Mode=title.Substring(0,at);
        var lines=Regex.Split(message,@"\\n|\r?\n").Select(Clean).Where(x=>x.Length>0).ToList();
        if(title.StartsWith("UTPugs_",StringComparison.OrdinalIgnoreCase)) {
            var location=Regex.Match(title,@"(?i)_on_([A-Za-z0-9 _-]{1,32})$");
            Host="UTPugs"+(location.Success?" · "+location.Groups[1].Value:"");
            Evidence="Server name";
            return;
        }
        if(lines.Count==0) return;
        string first=lines[0];
        if(Regex.IsMatch(first,@"\bBeer for Breakfast\b",RegexOptions.IgnoreCase)) Host="Beer for Breakfast";
        else if(Regex.IsMatch(first,@"\bUnreal Carnage\b",RegexOptions.IgnoreCase)) Host="Unreal Carnage";
        else if(Regex.IsMatch(first,@"\b(PHOENIX Clan|PHX|Phoenix Germany)\b",RegexOptions.IgnoreCase)) Host="Phoenix";
        else if(first.Length<=55 && !Regex.IsMatch(first,@"(?i)https?:|discord|[0-9a-f]{24}|\d+\.\d+\.\d+\.\d+|@"))
            Host=Regex.Replace(first,@"(?i)^Welcome to\s+","").TrimEnd('!');
        else return;
        Evidence="Server greeting";
    }
    public void Inspect(byte[] data) {
        Inspect(data,null,0);
    }
    void Inspect(byte[] data,ShockCombos combos,long offset) {
        Samples++;
        byte[] a=new byte[data.Length];
        for(int shift=0;shift<8;shift++) {
            for(int j=0;j<data.Length-1;j++) a[j]=(byte)((data[j]>>shift)|(data[j+1]<<(8-shift)));
            if(a.Length>0) a[a.Length-1]=(byte)(data[data.Length-1]>>shift);
            if(Mode=="" && Encoding.ASCII.GetString(a,0,Math.Min(a.Length,65536)).Contains("ElimPlus_C\0"))
                Mode="ElimPlus";
            for(int j=0;j<a.Length-10;j++) {
                if(combos!=null) {
                    if(a[j]==2 && (a[j+1]&15)==0) combos.Hit(a,j,offset);
                    else if(a[j]==0x1e && (a[j+1]&15)==0) combos.Spawn(a,j);
                    else if(a[j]==5 && a[j+1]==0 && a[j+6]=='/') combos.Export(a,j);
                }
                if(a[j]!=0x24 && a[j]!=0x2c) continue;
                int p=j+1;
                bool isPlayer=a[j]==0x24;
                string text=ReadText(a,ref p,isPlayer?65:256);
                if(String.IsNullOrEmpty(text) || p+2>=a.Length) continue;
                if(!isPlayer) {
                    if(a[p++]!=0x2e) continue;
                    var motd=ReadText(a,ref p,8192);
                    if(motd!=null && (text.IndexOf(" on ",StringComparison.OrdinalIgnoreCase)>0 ||
                        text.StartsWith("UTPugs_",StringComparison.OrdinalIgnoreCase))) Server(text,motd);
                    continue;
                }
                // UTPlayerState.PlayerName followed by PlayerId, bIsABot or bOnlySpectator.
                bool player=a[p]==0x26 && a[p+1]==0x40 && p+8<a.Length;
                if(player) p+=6;
                bool bot=a[p]==0x2a && a[p+1]==2 && (a[p+2]&1)!=0;
                if(!player && !bot) continue;
                if(a[p]==0x30 && a[p+1]==2 && (a[p+2]&1)!=0) continue;
                if(player && !bot && a[p]!=0x34 && a[p]!=0x32 && a[p]!=0x2c && a[p]!=0x2e && a[p]!=0x36 && a[p]!=0) continue;
                text=Regex.Replace(text,@"\p{C}","").Trim();
                if(text.Length==0 || Replay.ValidID(text) || text=="DemoRecSpectator") continue;
                var group=bot?Bots:Players;
                if(group.Count<256 && !group.Contains(text,StringComparer.OrdinalIgnoreCase)) group.Add(text);
            }
        }
        Players.Sort(StringComparer.OrdinalIgnoreCase);
        Bots.Sort(StringComparer.OrdinalIgnoreCase);
    }
    public static MatchDetails FromArchive(string path,Replay r,CancellationToken token) {
        var d=new MatchDetails { Duration=r.demoTimeInMs, Coverage="Full recording" };
        var combos=new ShockCombos();
        using(var input=new FileStream(Path.Combine(path,r.sessionName+".demo"),FileMode.Open,FileAccess.Read,FileShare.Read,65536)) {
            // A small overlap preserves unaligned fields that straddle a block boundary.
            byte[] buf=new byte[1024*1024]; int carry=0;
            while(true) {
                token.ThrowIfCancellationRequested();
                int n=input.Read(buf,carry,buf.Length-carry);
                if(n==0) break;
                int length=carry+n;
                byte[] block=buf;
                if(length<buf.Length) {block=new byte[length];Buffer.BlockCopy(buf,0,block,0,length);}
                d.Inspect(block,combos,input.Position-length);
                carry=Math.Min(20000,length);
                Buffer.BlockCopy(buf,length-carry,buf,0,carry);
            }
            if(!r.bIsLive) d.MaxShockCombos=combos.Maximum(input,token);
            d.StatsVersion=ShockCombos.Version;
        }
        string checkpoints=Path.Combine(path,"checkpoints");
        if(Directory.Exists(checkpoints)) foreach(string file in Directory.EnumerateFiles(checkpoints,"checkpoint*")) {
            token.ThrowIfCancellationRequested();
            if(new FileInfo(file).Length<=32*1024*1024) d.Inspect(File.ReadAllBytes(file));
        }
        return d;
    }
}

public static class MatchReader {
    const string Host=ReplayArchive.Host;
    internal static string Cache=Path.Combine(Platform.Data,".replay-details");
    static readonly HttpClient Client=NetworkActivity.Client(20,32);
    static readonly object cacheLock=new object();
    static string FileName(Replay r) {
        if(!Replay.ValidID(r.sessionName)) throw new InvalidDataException("Invalid replay ID");
        return Path.Combine(Cache,r.sessionName+".json");
    }
    public static MatchDetails Cached(Replay r) {
        try {
            var file=FileName(r);
            if(!File.Exists(file) || new FileInfo(file).Length>256000) return null;
            var d=new JavaScriptSerializer().Deserialize<MatchDetails>(File.ReadAllText(file));
            if(d==null || d.Duration!=r.demoTimeInMs || d.Players==null || d.Bots==null || d.Host==null || d.Mode==null ||
                d.Players.Concat(d.Bots).Any(String.IsNullOrWhiteSpace) ||
                d.Coverage=="Opening" || (d.Coverage!="Full recording" && d.Host=="" && d.Mode=="")) return null;
            return d;
        } catch(Exception) {return null;}
    }
    public static void Store(Replay r,MatchDetails d) {
        if(r.bIsLive) return;
        try {
            Directory.CreateDirectory(Cache);
            lock(cacheLock) {
                var old=Cached(r);
                if(old!=null && d.Coverage!="Full recording" && (old.Coverage=="Full recording" || old.Samples>d.Samples)) return;
                ReplayArchive.Atomic(FileName(r), Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(d)));
            }
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    internal static async Task<byte[]> Sample(ReplayRequests requests,HttpClient client,string url,CancellationToken token,bool binary) {
        using(var res=await requests.Get(client,url,token,true).ConfigureAwait(false)) {
            if(binary) {
                if(res.StatusCode!=HttpStatusCode.OK) throw new IOException("HTTP "+(int)res.StatusCode);
                return await ReplayArchive.Binary(res).ConfigureAwait(false);
            }
            res.EnsureSuccessStatusCode();
            var bytes=await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if(bytes.Length==0) throw new InvalidDataException("No replay data");
            return bytes;
        }
    }
    // Only the transfers overlap. Decode in the requested order on a single
    // owner of the roster, including the early exit for a decisive filter.
    internal static async Task<int> Checkpoints(ReplayRequests requests,HttpClient client,ReplayArchive.Point[] points,
        MatchDetails d,CancellationToken token,BackupFilters filters=null) {
        int seen=0;
        while(seen<points.Length) {
            token.ThrowIfCancellationRequested();
            int count=Math.Min(2,points.Length-seen);
            var reads=new Task<byte[]>[count];
            for(int i=0;i<count;i++) {
                string id=points[seen+i].id;
                if(!Replay.ValidID(id)) throw new InvalidDataException("Invalid checkpoint ID");
            }
            for(int i=0;i<count;i++)
                reads[i]=Sample(requests,client,Host+"event/"+points[seen+i].id,token,filters!=null);
            try {await Task.WhenAll(reads).ConfigureAwait(false);}
            catch(ReplayArchive.SlowDown) {throw;}
            catch(Exception) {
                // Observe both results, then propagate errors in replay order.
                // A failed lookahead is irrelevant if the first sample settles the filter.
                token.ThrowIfCancellationRequested();
            }
            foreach(var read in reads) {
                token.ThrowIfCancellationRequested();
                d.Inspect(await read.ConfigureAwait(false));
                seen++;
                if(filters!=null && (filters.Matches(d) || filters.Mismatch(d))) return seen;
            }
        }
        return seen;
    }
    public static string Stamp(string path, Replay r) {
        if(!Replay.ValidID(r.sessionName)) throw new InvalidDataException("Invalid ID");
        var demo=new FileInfo(Path.Combine(path,r.sessionName+".demo"));
        string stamp="2-"+demo.Length+"-"+demo.LastWriteTimeUtc.Ticks+"-"+File.GetLastWriteTimeUtc(Path.Combine(path,"SHA256SUMS.txt")).Ticks;
        var checkpoints=new DirectoryInfo(Path.Combine(path,"checkpoints"));
        if(!checkpoints.Exists) return stamp;
        var files=checkpoints.GetFiles("checkpoint*");
        return stamp+"-"+checkpoints.LastWriteTimeUtc.Ticks+"-"+files.Length+"-"+files.Sum(f=>f.Length)+"-"+
            files.Aggregate(0L,(value,file)=>value^file.LastWriteTimeUtc.Ticks);
    }
    public static MatchDetails Local(string path,Replay r,CancellationToken token,MatchDetails old) {
        string stamp=Stamp(path,r);
        if(old!=null && old.Coverage=="Full recording" && old.LocalStamp==stamp && old.Duration==r.demoTimeInMs &&
           old.StatsVersion==ShockCombos.Version) return old;
        var result=MatchDetails.FromArchive(path,r,token);
        token.ThrowIfCancellationRequested();
        if(Stamp(path,r)!=stamp) throw new IOException("Replay changed during indexing.");
        result.LocalStamp=stamp;
        Store(r,result);
        return result;
    }
    public static Task<MatchDetails> Read(Replay r,string archive,bool savedOnly,bool deep,CancellationToken token) {
        return Read(r,archive,savedOnly,deep,token,ReplayRequests.Shared,Client);
    }
    internal static async Task<MatchDetails> Read(Replay r,string archive,bool savedOnly,bool deep,CancellationToken token,
        ReplayRequests requests,HttpClient client) {
        token.ThrowIfCancellationRequested();
        if(!Replay.ValidID(r.sessionName)) throw new InvalidDataException("Invalid ID");
        var local=Path.Combine(archive,"Matches",r.sessionName);
        var previous=Cached(r);
        if(File.Exists(Path.Combine(local,r.sessionName+".demo"))) {
            return Local(local,r,token,previous);
        }
        if(savedOnly) throw new IOException("Saved replay unavailable.");
        if(previous!=null && previous.Coverage=="Full recording") return previous;
        if(previous!=null && !deep && previous.Coverage!="Opening" && previous.Coverage!="Opening sample") return previous;
        string url=Host+"replay/"+r.sessionName+"/";
        var d=previous??new MatchDetails {Duration=r.demoTimeInMs};
        if(previous==null) {
            d.Inspect(await Sample(requests,client,url+"file/stream.0",token,false).ConfigureAwait(false));
            d.Coverage="Opening sample";
            Store(r,d);
        }
        try {
            var text=Encoding.UTF8.GetString(await Sample(requests,client,url+"event?group=checkpoint",token,false).ConfigureAwait(false));
            var checkpoints=new JavaScriptSerializer().Deserialize<ReplayArchive.Points>(text);
            var sorted=checkpoints.events.Where(p=>Replay.ValidID(p.id)).OrderBy(p=>p.time1).ToArray();
            if(sorted.Length>0) {
                var selected=deep ? sorted : new[]{sorted[sorted.Length-1]};
                await Checkpoints(requests,client,selected,d,token).ConfigureAwait(false);
            }
            d.Coverage=sorted.Length==0?"Opening only":deep?"All checkpoints":"Opening + last checkpoint";
            Store(r,d);
        } catch(ReplayArchive.SlowDown) {throw;}
          catch(OperationCanceledException) {throw;}
          catch(Exception) {if(deep) throw;}
        return d;
    }
}
