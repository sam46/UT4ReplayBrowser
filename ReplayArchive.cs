using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// The list, selected replay and backup filters share two metadata requests.
// Space starts rather than waiting after every completed transfer.
internal sealed class ReplayRequests {
    internal static readonly ReplayRequests Shared=new ReplayRequests();
    readonly SemaphoreSlim slots=new SemaphoreSlim(2,2);
    readonly object gate=new object();
    DateTime nextStart, retryAfter;

    internal async Task<HttpResponseMessage> Get(HttpClient client,string url,CancellationToken token,bool indexing) {
        if(indexing) await slots.WaitAsync(token).ConfigureAwait(false);
        try {
            while(true) {
                int wait;
                lock(gate) {
                    var now=DateTime.UtcNow;
                    if(retryAfter>now) throw new ReplayArchive.SlowDown(retryAfter-now);
                    if(!indexing) break;
                    if(nextStart<=now) {nextStart=now.AddMilliseconds(125);break;}
                    wait=(int)Math.Ceiling((nextStart-now).TotalMilliseconds);
                }
                await Task.Delay(wait,token).ConfigureAwait(false);
            }
            var response=await client.GetAsync(url,token).ConfigureAwait(false);
            if((int)response.StatusCode==429 || (int)response.StatusCode==503) {
                var retry=response.Headers.RetryAfter;
                response.Dispose();
                lock(gate) {
                    var now=DateTime.UtcNow;
                    var until=now.AddMinutes(5);
                    if(retry!=null) {
                        var requested=retry.Date.HasValue?retry.Date.Value.UtcDateTime:now.Add(retry.Delta??TimeSpan.Zero);
                        if(requested>until) until=requested;
                    }
                    if(until>retryAfter) retryAfter=until;
                    throw new ReplayArchive.SlowDown(retryAfter-now);
                }
            }
            return response;
        } finally {if(indexing) slots.Release();}
    }
}

// Read-only replay endpoints. Personal listings require an explicit account selection.
public sealed partial class ReplayArchive {
    internal const string Host = "https://replayserver.azurewebsites.net/";
    public const string Listing = Host + "replay?app=UnrealTournament&cl=3525360";
    public const long Reserve = 10L * 1024 * 1024 * 1024;
    static readonly HttpClient Http=NetworkActivity.Client(45,32);
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly string root, queue, matches;
    readonly Action<string> update;
    readonly CancellationToken stop;
    internal HttpClient Transport = Http;
    internal ReplayRequests Requests=ReplayRequests.Shared;
    internal TimeSpan Interval = TimeSpan.FromMinutes(5);
    internal Func<long> FreeSpace;
    bool continuous;
    readonly Dictionary<string,DateTime> retry = new Dictionary<string,DateTime>();
    DateTime nextPoll, nextRequest;
    int saved, pending;
    public Action Started;
    public Action<Replay> Saved;
    public Action<List<Replay>> Listed;
    public Retention Policy;
    public string Result {get;private set;}
    public static List<Replay> ReadMatches(string root) {
        var rows=new List<Replay>();
        string dir=Path.Combine(root,"Matches");
        if (!Directory.Exists(dir)) return rows;
        foreach (string path in Directory.EnumerateDirectories(dir)) {
            string id=Path.GetFileName(path);
            if (!Replay.ValidID(id) || !File.Exists(Path.Combine(path,id+".final")) ||
                !File.Exists(Path.Combine(path,id+".demo")) || !File.Exists(Path.Combine(path,id+".header")) ||
                !File.Exists(Path.Combine(path,"SHA256SUMS.txt"))) continue;
            try {
                var match=Replay.Parse("{\"replays\":["+File.ReadAllText(Path.Combine(path,"match.json"))+"]}").Single();
                if (match.sessionName==id) rows.Add(match);
            } catch (Exception e) {
                // A damaged or temporarily unavailable match must not block the rest of the library.
                if (!(e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                      e is InvalidOperationException || e is InvalidDataException || e is FormatException)) throw;
            }
        }
        return rows.OrderByDescending(x=>x.LocalTime).ToList();
    }
    public class Point {
        public string id {get;set;}
        public int time1 {get;set;}
        public int time2 {get;set;}
        public string meta {get;set;}
    }
    public class Points {public List<Point> events {get;set;}}
    public class Piece {
        public int Start {get;set;}
        public int End {get;set;}
        public int Length {get;set;}
        public string Hash {get;set;}
    }
    public class State {
        public int Count {get;set;}
        public int Duration {get;set;}
        public List<Piece> Parts {get;set;}
        public State() { Parts = new List<Piece>(); }
    }
    class SpaceException : IOException {}
    internal sealed class SlowDown : IOException {
        public TimeSpan Wait;
        public SlowDown(TimeSpan wait):base("Replay service busy. Try later.") { Wait = wait; }
    }
    public ReplayArchive(string folder, Action<string> report, CancellationToken token) {
        root = Path.GetFullPath(folder);
        FreeSpace=()=>Platform.Available(root);
        queue = Path.Combine(root,"Pending");
        matches = Path.Combine(root,"Matches");
        update = report ?? delegate {};
        stop = token;
    }
    void Report(string text) {
        update(String.Format("{0} saved   ·   {1} queued   ·   {2}",saved,pending,text));
    }
    void Log(string text) {
        try { File.AppendAllText(Path.Combine(root,"backup.log"),DateTime.Now.ToString("s")+"  "+text+Environment.NewLine); }
        catch (IOException) {} catch (UnauthorizedAccessException) {}
    }
    public static void Atomic(string path, byte[] bytes) {
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp,bytes);
        if (File.Exists(path)) File.Replace(tmp,path,null);
        else File.Move(tmp,path);
    }
    void WriteJson(string path, object value) {
        Atomic(path,Encoding.UTF8.GetBytes(json.Serialize(value)));
    }
    static void WriteUnrealString(string path, string text) {
        // UE4 FArchive serializes a terminated FString with a signed character count.
        bool wide = text.Any(c => c > 127);
        using (var buffer = new MemoryStream())
        using (var writer = new BinaryWriter(buffer)) {
            writer.Write((wide ? -1 : 1) * (text.Length + 1));
            writer.Write((wide ? Encoding.Unicode : Encoding.ASCII).GetBytes(text + "\0"));
            Atomic(path,buffer.ToArray());
        }
    }
    static string Digest(byte[] data) {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");
    }
    void Space(long bytes) {
        if (FreeSpace() < Reserve + bytes) throw new SpaceException();
    }
    async Task<HttpResponseMessage> Get(string url) {
        var wait = nextRequest - DateTime.UtcNow;
        if (wait.TotalMilliseconds > 1) await Task.Delay(wait,stop);
        stop.ThrowIfCancellationRequested();
        var response = await Requests.Get(Transport,url,stop,false);
        nextRequest = DateTime.UtcNow.AddMilliseconds(350);
        if (response.StatusCode != HttpStatusCode.OK) {
            int code = (int)response.StatusCode;
            response.Dispose();
            throw new IOException("HTTP " + code);
        }
        return response;
    }
    static int Number(HttpResponseMessage r,string name) {
        IEnumerable<string> values;
        int v;
        if (r.Headers.TryGetValues(name,out values) && Int32.TryParse(values.First(),out v) && v >= 0) return v;
        throw new InvalidDataException("Missing or invalid " + name);
    }
    internal static async Task<byte[]> Binary(HttpResponseMessage response) {
        if (response.Content.Headers.ContentType == null || response.Content.Headers.ContentType.MediaType != "application/octet-stream")
            throw new InvalidDataException("Unexpected replay content type");
        var data = await response.Content.ReadAsByteArrayAsync();
        if (data.Length == 0) throw new InvalidDataException("Empty replay data");
        return data;
    }
    bool Done(string id) {
        var path = Path.Combine(matches,id);
        return File.Exists(Path.Combine(path,id+".final")) && File.Exists(Path.Combine(path,"SHA256SUMS.txt"))
            && File.Exists(Path.Combine(path,id+".demo")) && File.Exists(Path.Combine(path,id+".header"));
    }
    public int Enqueue(IEnumerable<Replay> items) {
        Directory.CreateDirectory(queue);
        int added = 0;
        foreach (var r in items) {
            stop.ThrowIfCancellationRequested();
            if (!Replay.ValidID(r.sessionName) || r.bIsLive || r.changelist != 3525360 ||
                r.app != "UnrealTournament" || Done(r.sessionName) || excluded.Contains(r.sessionName) ||
                (PersonalID!=null && !personal.Contains(r.sessionName)) || (Policy!=null && Policy.Skipped(r.sessionName))) continue;
            var ticket = Path.Combine(queue,r.sessionName+".json");
            if (!File.Exists(ticket)) {WriteJson(ticket,r); added++;}
        }
        return added;
    }
    async Task<List<Replay>> Poll() {
        nextPoll = DateTime.UtcNow.Add(Interval);
        try {
            using (var response = await Get(Listing+(PersonalID==null?"":"&user="+PersonalID))) {
                var result = Replay.Parse(await response.Content.ReadAsStringAsync());
                if (PersonalID==null && result.Count==0) throw new InvalidDataException("Empty public list");
                if(Listed!=null) Listed(result);
                if (PersonalID!=null) foreach(var row in result) if(!row.bIsLive) personal.Add(row.sessionName);
                int added = Enqueue(result);
                pending += added;
                if (added != 0) Log("Queued " + added + " finished matches.");
                return result;
            }
        } catch (SlowDown) {throw;}
          catch (Exception ex) {
            stop.ThrowIfCancellationRequested();
            Log("List refresh failed: " + ex.Message);
            Report("List unavailable. Retrying in 5 min.");
            throw;
        }
    }
    public async Task Run(string initialPublicCache, bool once,Replay selected=null) {
        try {await RunLocked(initialPublicCache,once,selected);}
        finally {EndSelections();}
    }
    async Task RunLocked(string initialPublicCache, bool once,Replay selected) {
        if(selected==null) {
            Filters.Validate();
            if(Filters.Mine && (!Replay.ValidID(PersonalID) || Filters.Account!=BackupFilters.AccountKey(PersonalID)))
                throw new InvalidOperationException("Verify Only my games before backing up.");
            if(!Filters.Mine && PersonalID!=null) throw new InvalidOperationException("Account filter is off.");
        }
        continuous=!once;
        Directory.CreateDirectory(root);
        using (var guard = new FileStream(Path.Combine(root,"archive.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None)) {
            Directory.CreateDirectory(matches);
            Directory.CreateDirectory(queue);
            if(selected!=null) {
                if(!once) throw new InvalidOperationException("A selected backup must be a single run.");
                if(selected.bIsLive || !Replay.ValidID(selected.sessionName)) throw new InvalidDataException("Select a finished match.");
                bool exists=Done(selected.sessionName);
                try {await Save(selected);}
                catch(SpaceException) {throw new IOException("Not enough room to keep 10 GiB free.");}
                catch(SlowDown) {throw new IOException("Replay service busy. Try again later.");}
                Result=(exists?"Already saved · ":"Saved · ")+selected.friendlyName;
                Log("Selected replay "+selected.sessionName);
                return;
            }
            if (Started!=null) Started();
            saved = Directory.EnumerateDirectories(matches).Select(Path.GetFileName).Count(id => Replay.ValidID(id) && Done(id));
            if (!once && PersonalID==null && File.Exists(initialPublicCache)) {
                try {Enqueue(Replay.Parse(File.ReadAllText(initialPublicCache)));}
                catch (Exception e) {stop.ThrowIfCancellationRequested(); Log("Cached list: "+e.Message);}
            }
            Log(once ? "One-time backup started." : "Automatic backup started.");
            int original=saved,skipped=0;
            while (true) {
                stop.ThrowIfCancellationRequested();
                TimeSpan pause=TimeSpan.Zero;
                try {
                    await ServeSelection();
                    Space(32*1024*1024);
                    HashSet<string> snapshot=null;
                    if (once) {
                        var feed=await Poll();
                        snapshot=new HashSet<string>(feed.Where(r=>!r.bIsLive).Select(r=>r.sessionName));
                    } else if (DateTime.UtcNow >= nextPoll) await Poll();
                    var jobs = Directory.GetFiles(queue,"*.json")
                        .Where(p => Replay.ValidID(Path.GetFileNameWithoutExtension(p)) &&
                            (snapshot==null || snapshot.Contains(Path.GetFileNameWithoutExtension(p))) &&
                            (PersonalID==null || personal.Contains(Path.GetFileNameWithoutExtension(p)))).ToList();
                    pending = jobs.Count;
                    // Oldest completed matches are closest to expiring on the service.
                    var batch = new List<Replay>();
                    foreach (var ticket in jobs) {
                        var id = Path.GetFileNameWithoutExtension(ticket);
                        if (Done(id) || (Policy!=null && Policy.Skipped(id))) {File.Delete(ticket); pending--; continue;}
                        if (retry.ContainsKey(id) && retry[id] > DateTime.UtcNow) continue;
                        try {
                            var r = Replay.Parse("{\"replays\":["+File.ReadAllText(ticket)+"]}").Single();
                            if (r.sessionName != id || r.bIsLive) throw new InvalidDataException("Invalid queued match");
                            batch.Add(r);
                        } catch (Exception e) { retry[id]=DateTime.UtcNow.AddHours(1); Log(id+" "+e.Message); }
                    }
                    if (batch.Count == 0 && !once) {
                        Report(pending == 0 ? "Up to date. "+skipped+" filtered out. Checking every 5 min." : "Waiting to retry. See backup.log.");
                        await wake.WaitAsync(Math.Max(1,(int)Math.Min(15000,(nextPoll-DateTime.UtcNow).TotalMilliseconds)),stop);
                        continue;
                    }
                    foreach (var r in batch.OrderBy(x => x.LocalTime)) {
                        stop.ThrowIfCancellationRequested();
                        await ServeSelection();
                        int delay=0;
                        if (!once && DateTime.UtcNow >= nextPoll) await Poll();
                        try {
                            if(!Done(r.sessionName) && !await Eligible(r)) {
                                File.Delete(Path.Combine(queue,r.sessionName+".json"));
                                excluded.Add(r.sessionName);retry.Remove(r.sessionName);
                                pending--;skipped++;
                                continue;
                            }
                            await Save(r);
                            File.Delete(Path.Combine(queue,r.sessionName+".json"));
                            retry.Remove(r.sessionName);
                            saved++; pending--;
                            Log("Saved " + r.sessionName);
                        } catch (SpaceException) {throw;}
                          catch (SlowDown) {throw;}
                          catch (Exception e) {
                            stop.ThrowIfCancellationRequested();
                            retry[r.sessionName]=DateTime.UtcNow.AddMinutes(30);
                            Log(r.sessionName + " " + e.Message);
                            Report(once ? "Download interrupted. Progress saved. See backup.log." : "Download interrupted. Saved progress, will retry.");
                            delay=e is HttpRequestException || e is TaskCanceledException ? 60000 : 3000;
                        }
                        if (delay>0) await Task.Delay(delay,stop);
                    }
                    if (once) {
                        await ServeSelection();
                        Result=String.Format("Finished at {0:t}   ·   {1} new   ·   {2} filtered out   ·   {3} incomplete   ·   {4} already saved or excluded by retention",
                            DateTime.Now,saved-original,skipped,pending,snapshot.Count-pending-(saved-original)-skipped);
                        Log(Result);
                        return;
                    }
                } catch (SpaceException) {
                    if (once) throw new IOException("Not enough room to keep 10 GiB free. Progress saved.");
                    Report("Low space. Keeping 10 GiB free. Rechecking in 5 min.");
                    pause=TimeSpan.FromMinutes(5);
                } catch (SlowDown ex) {
                    if (once) throw new IOException("Server busy. Retry in "+Math.Ceiling(ex.Wait.TotalMinutes)+" min.");
                    Report("Server busy. Waiting " + Math.Ceiling(ex.Wait.TotalMinutes) + " min.");
                    pause=ex.Wait;
                } catch (Exception ex) {
                    stop.ThrowIfCancellationRequested();
                    if (once) throw;
                    Log("Paused: "+ex.Message);
                    Report("Retrying in 1 min. " + ex.Message);
                    pause=TimeSpan.FromMinutes(1);
                }
                if (pause>TimeSpan.Zero) await Task.Delay(pause,stop);
            }
        }
    }
    public async Task Save(Replay match) {
        string id=match.sessionName;
        if (!Replay.ValidID(id) || match.bIsLive || match.app!="UnrealTournament" || match.changelist!=3525360)
            throw new InvalidDataException("Expected a finished public UT4 replay");
        if (Done(id)) return;
        stop.ThrowIfCancellationRequested();
        Space(32*1024*1024);
        string work=Path.Combine(queue,id), dest=Path.Combine(matches,id);
        if (Directory.Exists(dest)) throw new IOException("Existing incomplete destination. Review "+dest);
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(matches);
        string url=Host+"replay/"+id+"/";
        string index=Path.Combine(work,"stream.json"), demo=Path.Combine(work,id+".demo"), header=Path.Combine(work,id+".header");
        var state=File.Exists(index) ? json.Deserialize<State>(File.ReadAllText(index)) : new State();
        var offsets=new List<long> {0};
        if (!File.Exists(header)) {
            using (var res=await Get(url+"file/replay.header")) {
                var data=await Binary(res);
                if (data.Length < 24 || BitConverter.ToUInt32(data,0)!=0x2CF5A13D) throw new InvalidDataException("Invalid replay header");
                Atomic(header,data);
            }
        }
        var head=File.ReadAllBytes(header);
        if (head.Length<24 || BitConverter.ToUInt32(head,0)!=0x2CF5A13D) throw new InvalidDataException("Damaged replay header");
        int networkVersion=BitConverter.ToInt32(head,12) | (BitConverter.ToInt32(head,16)<<16);
        using (var stream=new FileStream(demo,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.Read)) {
            // A cancelled write can leave an uncommitted tail. Resume at the last verified boundary.
            foreach (var part in state.Parts) {
                stop.ThrowIfCancellationRequested();
                if (part.Length<=0 || part.Length>32*1024*1024 || part.Length>stream.Length-stream.Position) break;
                byte[] bytes=new byte[part.Length];
                if (stream.Read(bytes,0,bytes.Length)!=bytes.Length || Digest(bytes)!=part.Hash) break;
                offsets.Add(stream.Position);
            }
            if (offsets.Count-1<state.Parts.Count) {
                state.Parts.RemoveRange(offsets.Count-1,state.Parts.Count-offsets.Count+1);
                WriteJson(index,state);
            }
            stream.SetLength(offsets.Last());
            stream.Position=stream.Length;
            while (state.Parts.Count==0 || state.Parts.Count<state.Count) {
                stop.ThrowIfCancellationRequested();
                if (continuous && DateTime.UtcNow>=nextPoll) await Poll();
                Space(32*1024*1024);
                int i=state.Parts.Count;
                Report(match.friendlyName+"   ·   chunk "+(i+1)+(i==0 ? "" : " / "+state.Count));
                using (var res=await Get(url+"file/stream."+i)) {
                    int total=Number(res,"NumChunks"), time=Number(res,"Time");
                    IEnumerable<string> flags;
                    if (res.Headers.TryGetValues("State",out flags) && flags.Any(f => String.Equals(f,"Live",StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("Still live");
                    if (total<=0 || total>20000 || time<=0 || (i>0 && (total!=state.Count || time!=state.Duration)))
                        throw new InvalidDataException("Unexpected chunk count or duration");
                    state.Count=total; state.Duration=time;
                    var bytes=await Binary(res);
                    int start=Number(res,"MTime1"), end=Number(res,"MTime2");
                    if (end<start || (i>0 && state.Parts[i-1].End!=start)) throw new InvalidDataException("Non-contiguous replay");
                    stream.Write(bytes,0,bytes.Length);
                    stream.Flush(true);
                    offsets.Add(stream.Position);
                    state.Parts.Add(new Piece {Start=start,End=end,Length=bytes.Length,Hash=Digest(bytes)});
                    WriteJson(index,state);
                }
            }
            if (state.Parts.Count!=state.Count || state.Parts.Last().End!=state.Duration || stream.Length>Int32.MaxValue)
                throw new InvalidDataException("Incomplete stream");
        }
        string pointsFile=Path.Combine(work,"checkpoints.json");
        if (!File.Exists(pointsFile)) {
            using (var res=await Get(url+"event?group=checkpoint")) {
                var points=json.Deserialize<Points>(await res.Content.ReadAsStringAsync());
                if (points==null || points.events==null) throw new InvalidDataException("Missing checkpoint list");
                WriteJson(pointsFile,points);
            }
        }
        var markers=json.Deserialize<Points>(File.ReadAllText(pointsFile)).events.OrderBy(p=>p.time1).ToList();
        string checkpoints=Path.Combine(work,"checkpoints"), events=Path.Combine(work,"events");
        Directory.CreateDirectory(checkpoints); Directory.CreateDirectory(events);
        for (int i=0;i<markers.Count;i++) {
            stop.ThrowIfCancellationRequested();
            if (continuous && DateTime.UtcNow>=nextPoll) await Poll();
            Space(32*1024*1024);
            var marker=markers[i]; int chunk;
            if (!Replay.ValidID(marker.id) || !Int32.TryParse(marker.meta,out chunk) || chunk<0 || chunk>=offsets.Count)
                throw new InvalidDataException("Invalid checkpoint reference");
            var file=Path.Combine(checkpoints,"checkpoint"+i);
            if (!File.Exists(file)) {
                Report(match.friendlyName+"   ·   checkpoint "+(i+1)+" / "+markers.Count);
                using (var res=await Get(Host+"event/"+marker.id)) Atomic(file,await Binary(res));
            }
            WriteUnrealString(Path.Combine(events,"event"+i),json.Serialize(new {
                group="checkpoint",meta=offsets[chunk].ToString(CultureInfo.InvariantCulture),time1=marker.time1,time2=marker.time2
            }));
        }
        WriteJson(Path.Combine(work,"match.json"),match);
        WriteUnrealString(Path.Combine(work,id+".replayinfo"),json.Serialize(new {
            LengthInMS=state.Duration,NetworkVersion=networkVersion,Changelist=match.changelist,
            FriendlyName=match.friendlyName,DemoFileLastOffset=(int)offsets.Last()
        }));
        Atomic(Path.Combine(work,id+".final"),new byte[0]);
        var sums=new List<string>();
        foreach (var file in Directory.GetFiles(work,"*",SearchOption.AllDirectories)) {
            stop.ThrowIfCancellationRequested();
            if (Path.GetFileName(file)=="SHA256SUMS.txt" || file.EndsWith(".tmp")) continue;
            using (var sha=SHA256.Create())
            using (var input=File.OpenRead(file))
                sums.Add(BitConverter.ToString(sha.ComputeHash(input)).Replace("-","")+"  "+file.Substring(work.Length+1));
        }
        Atomic(Path.Combine(work,"SHA256SUMS.txt"),Encoding.ASCII.GetBytes(String.Join("\r\n",sums)+"\r\n"));
        stop.ThrowIfCancellationRequested();
        Directory.Move(work,dest);
        // The folder is complete and visible before the independent index worker is notified.
        if (Saved!=null) Saved(match);
    }
}
