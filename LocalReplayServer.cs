using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// A single finished recording. Only the selected match is addressable, even by
// another client on this computer. No request path is used as a filesystem path.
internal sealed class LocalReplayServer : IDisposable {
    // Serialize opening the demo with retention's final rename. A live stream
    // must stay addressable even on systems that allow moving an open file.
    internal static readonly HashSet<string> Playing=new HashSet<string>(
        Platform.Windows?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
    readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
    readonly string prefix="/"+Guid.NewGuid().ToString("N")+"/";
    readonly string viewer=Guid.NewGuid().ToString("N");
    internal readonly string Alias=Guid.NewGuid().ToString("N");
    internal string Command {get{return "demoplay "+Alias;}}
    // UE4 treats "//" as a comment when parsing console input. The plugin
    // reconstructs the loopback scheme after validating the address.
    internal string SourceCommand {get{return "demofrom "+address+prefix+" "+Alias;}}
    internal string Url {get{return "http://"+address+prefix;}}
    long lastUse=DateTime.UtcNow.Ticks;
    internal void Touch() {Interlocked.Exchange(ref lastUse,DateTime.UtcNow.Ticks);}
    internal bool Expired {get{return DateTime.UtcNow.Ticks-Interlocked.Read(ref lastUse)>TimeSpan.FromMinutes(15).Ticks;}}
    internal volatile bool Finished;
    internal bool Matches(string path,string id) {
        return Replay.ValidID(id) && String.Equals(folder,Path.GetFullPath(Path.Combine(path,"Matches",id)),
            Platform.Windows?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
    }
    internal byte[] Header {get; private set;}
    internal volatile bool Started,Streaming;
    internal volatile string Failure;
    internal volatile int LastChunk=-1;
    internal int Count {get{return parts.Count;}}
    readonly Dictionary<string,string> checkpoints=new Dictionary<string,string>();
    readonly Dictionary<string,string> sums=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly List<long> offsets=new List<long>();
    readonly object gate=new object();
    readonly HashSet<TcpClient> connections=new HashSet<TcpClient>();
    readonly string folder;
    readonly JavaScriptSerializer json=new JavaScriptSerializer {MaxJsonLength=8388608};
    readonly List<ReplayArchive.Piece> parts;
    readonly byte[] listing,start,events;
    readonly string streamHeaders,address,route;
    readonly FileStream demo;
    volatile bool disposed;

    static string Hash(byte[] bytes) {
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }
    byte[] Checked(string relative) {
        string expected;
        if(!sums.TryGetValue(relative,out expected))throw new InvalidDataException("Missing checksum for "+relative);
        string file=Path.Combine(folder,relative.Replace('/',Path.DirectorySeparatorChar));
        if(new FileInfo(file).Length>32*1024*1024)throw new InvalidDataException("Oversized replay file: "+relative);
        byte[] bytes=File.ReadAllBytes(file);
        if(Hash(bytes)!=expected)throw new InvalidDataException("Checksum mismatch for "+relative);
        return bytes;
    }
    string ReadText(string file) {return Encoding.UTF8.GetString(Checked(file)).TrimStart('\uFEFF');}
    internal LocalReplayServer(string archive,string id) {
        if(!Replay.ValidID(id))throw new InvalidDataException("Invalid replay ID.");
        folder=Path.GetFullPath(Path.Combine(archive,"Matches",id));
        foreach(var line in File.ReadLines(Path.Combine(folder,"SHA256SUMS.txt"))) {
            if(line.Length>66 && line.Substring(64,2)=="  ")sums.Add(line.Substring(66).Replace('\\','/'),line.Substring(0,64));
        }
        Checked(id+".final");
        var match=Replay.Parse("{\"replays\":["+ReadText("match.json")+"]}").Single();
        if(match.sessionName!=id || match.bIsLive)throw new InvalidDataException("Expected a finished recording.");
        Header=Checked(id+".header");
        if(Header.Length<24 || BitConverter.ToUInt32(Header,0)!=0x2CF5A13D)throw new InvalidDataException("Invalid replay header.");
        var state=json.Deserialize<ReplayArchive.State>(ReadText("stream.json"));
        parts=state==null?null:state.Parts;
        if(parts==null || Count==0 || Count!=state.Count || Count>20000)throw new InvalidDataException("Incomplete replay stream.");
        long length=0;
        int end=0;
        foreach(var piece in parts) {
            if(piece==null || piece.Start!=end || piece.End<piece.Start || piece.Length<=0 || piece.Length>32*1024*1024)
                throw new InvalidDataException("Invalid replay chunk.");
            offsets.Add(length);length+=piece.Length;end=piece.End;
        }
        if(end!=state.Duration || end<=0)throw new InvalidDataException("Inconsistent replay duration.");
        var points=json.Deserialize<ReplayArchive.Points>(ReadText("checkpoints.json")).events.OrderBy(e=>e.time1).ToList();
        for(int i=0;i<points.Count;i++) {
            var p=points[i];int n;
            if(!Replay.ValidID(p.id) || !Int32.TryParse(p.meta,out n) || n<0 || n>Count)
                throw new InvalidDataException("Invalid checkpoint index.");
            string file="checkpoints/checkpoint"+i;
            if(!sums.ContainsKey(file) || !File.Exists(Path.Combine(folder,file)))throw new InvalidDataException("Missing "+file);
            checkpoints.Add(p.id,file);
        }
        events=Json(new {events=points});
        match.sessionName=Alias;match.demoTimeInMs=end;
        listing=Json(new {replays=new[]{match}});
        start=Json(new {state="Final",numChunks=Count,time=end,viewerId=viewer});
        streamHeaders="State: Final\r\nNumChunks: "+Count+"\r\nTime: "+end+"\r\n";
        route="replay/"+Alias+"/";
        lock(Playing) {
            if(Playing.Contains(folder))throw new IOException("This match is already playing.");
            demo=File.OpenRead(Path.Combine(folder,id+".demo"));
            Playing.Add(folder);
        }
        try {
            if(demo.Length!=length)throw new InvalidDataException("Replay stream length mismatch.");
            using(var sha=SHA256.Create()) {
                if(BitConverter.ToString(sha.ComputeHash(demo)).Replace("-","")!=sums[id+".demo"])
                    throw new InvalidDataException("Replay stream checksum mismatch.");
            }
            listener.Start(8);
            address="127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;
            Task.Run((Func<Task>)Accept);
        } catch { Dispose();throw; }
    }
    byte[] Json(object value) {return Encoding.UTF8.GetBytes(json.Serialize(value));}
    async Task Accept() {
        try {
            while(!disposed) {
                var client=await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                lock(gate) {
                    if(disposed || connections.Count>=8) {client.Close();continue;}
                    connections.Add(client);
                }
                ThreadPool.QueueUserWorkItem(Serve,client);
            }
        } catch(Exception ex) {if(!disposed) Failure=ex.Message;}
    }
    // UT4 uses small GET and empty POST requests. Close after each reply to
    // avoid any connection state between the game and a later client.
    void Serve(object state) {
        var client=(TcpClient)state;
        try {
            client.ReceiveTimeout=5000;client.SendTimeout=10000;
            using(var stream=client.GetStream()) {
                var buffer=new byte[16384];
                int used=0,limit=-1;
                while(used<buffer.Length && limit<0) {
                    int n=stream.Read(buffer,used,buffer.Length-used);
                    if(n==0)return;
                    int from=Math.Max(0,used-3);used+=n;
                    for(int i=from;i<=used-4;i++)
                        if(buffer[i]==13 && buffer[i+1]==10 && buffer[i+2]==13 && buffer[i+3]==10){limit=i;break;}
                }
                if(limit<0)return;
                var lines=Encoding.ASCII.GetString(buffer,0,limit).Split(new[]{"\r\n"},StringSplitOptions.None);
                var req=lines[0].Split(' ');
                if(req.Length==3 && req[1].StartsWith(prefix,StringComparison.Ordinal) &&
                    lines.Count(x=>x.StartsWith("Host:",StringComparison.OrdinalIgnoreCase))==1 &&
                    lines.Any(x=>x.StartsWith("Host:",StringComparison.OrdinalIgnoreCase) && x.Substring(5).Trim()==address) &&
                    !lines.Any(x=>x.StartsWith("Origin:",StringComparison.OrdinalIgnoreCase)) &&
                    Respond(stream,req[0],req[1].Substring(prefix.Length)))return;
                Reply(stream,null,404);
            }
        } catch(Exception ex) {
            if(!disposed && !(ex is IOException || ex is SocketException || ex is ObjectDisposedException))Failure=ex.Message;
        } finally {lock(gate)connections.Remove(client);client.Close();}
    }
    static bool Reply(Stream stream,byte[] bytes,int code=200,string extra=null) {
        string status=code==200?"200 OK":code==204?"204 No Content":"404 Not Found";
        string info=bytes==null?"":"Content-Type: "+(extra==null?"application/json":"application/octet-stream")+
            "\r\nContent-Length: "+bytes.Length+"\r\n";
        byte[] head=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nConnection: close\r\nCache-Control: no-store\r\n"+
            info+extra+"\r\n");
        stream.Write(head,0,head.Length);
        if(bytes!=null)stream.Write(bytes,0,bytes.Length);
        return true;
    }
    bool Respond(Stream stream,string verb,string request) {
        Touch();
        var tokens=request.Split(new[]{'?'},2);
        string path=tokens[0];
        if(verb=="POST") {
            if(path==route+"startDownloading") {Finished=false;Started=true;return Reply(stream,start);}
            // A 200 here makes UE4 abort with ServiceUnavailable.
            if(path==route+"viewer/"+viewer) {
                bool sent=Reply(stream,null,204);
                if(tokens.Length==2 && tokens[1].Split('&').Contains("final=true"))Finished=true;
                return sent;
            }
            return false;
        }
        if(verb!="GET")return false;
        if(path=="replay")return Reply(stream,listing);
        if(path==route+"file/replay.header")return Reply(stream,Header,200,streamHeaders);
        if(path==route+"event" || path=="event")
            return Reply(stream,tokens.Length==2 && tokens[1].Split('&').Contains("group=checkpoint")
                ?events:Encoding.ASCII.GetBytes("{\"events\":[]}"));
        // Only load the requested checkpoint. Long matches can have hundreds.
        string point;
        if(path.StartsWith("event/",StringComparison.Ordinal) && checkpoints.TryGetValue(path.Substring(6),out point)) {
            byte[] data;
            try {data=Checked(point);}
            catch(IOException ex) {Failure=ex.Message;return false;}
            return Reply(stream,data,200,"");
        }
        string chunk=route+"file/stream.";
        int index;
        if(!path.StartsWith(chunk,StringComparison.Ordinal) ||
            !Int32.TryParse(path.Substring(chunk.Length),NumberStyles.None,CultureInfo.InvariantCulture,out index) ||
            index<0 || index>=Count)return false;
        var part=parts[index];
        byte[] bytes=new byte[part.Length];
        lock(gate) {
            if(disposed)return false;
            demo.Position=offsets[index];
            for(int i=0;i<bytes.Length;){
                int n=demo.Read(bytes,i,bytes.Length-i);
                if(n==0)throw new EndOfStreamException();
                i+=n;
            }
        }
        if(Hash(bytes)!=part.Hash){Failure="Corrupt replay chunk "+index;return false;}
        Reply(stream,bytes,200,streamHeaders+"MTime1: "+part.Start+"\r\nMTime2: "+part.End+"\r\n");
        LastChunk=index;Streaming=true;return true;
    }
    public void Dispose() {
        lock(gate) {
            if(disposed)return;
            disposed=true;listener.Stop();
            foreach(var c in connections)c.Close();
            demo.Dispose();
            lock(Playing)Playing.Remove(folder);
        }
    }
}
