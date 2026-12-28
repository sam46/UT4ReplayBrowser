using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Text;

sealed class ArchiveTests : HttpMessageHandler {
    static readonly string A = new string('a',32), B = new string('b',32);
    public int polls, files,personalPolls;
    public bool later;
    public string failed;
    public bool busy;
    public bool twoPoints;
    public Func<HttpRequestMessage,CancellationToken,Task> beforeResponse;
    public HttpStatusCode headerStatus=HttpStatusCode.OK;
    public bool invalidHeader;
    Replay Row(string id, bool live) {
        return new Replay { app="UnrealTournament",changelist=3525360,sessionName=id,
            friendlyName="Map",timestamp="2026-12-20T00:00:00Z",demoTimeInMs=2000,bIsLive=live };
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if(beforeResponse!=null) await beforeResponse(req,token);
        var r=new HttpResponseMessage(HttpStatusCode.OK);
        string path=req.RequestUri.AbsolutePath;
        if (req.Method!=HttpMethod.Get) throw new Exception("Expected GET");
        if (req.RequestUri.AbsoluteUri==ReplayArchive.Listing+"&user="+A) {
            personalPolls++;
            r.Content=new StringContent(new JavaScriptSerializer().Serialize(new {replays=new[]{Row(A,false)}}));
        } else if (req.RequestUri.AbsoluteUri==ReplayArchive.Listing) {
            polls++;
            if (busy) r.StatusCode=(HttpStatusCode)429;
            r.Content=new StringContent(new JavaScriptSerializer().Serialize(new { replays = new[]{
                Row(A,false),Row(A,false),Row(B,!later || polls==1),Row("../invalid",false)
            }}));
        } else {
            Interlocked.Increment(ref files);
            if (path.EndsWith("/event")) {
                var extra=twoPoints?",{\"id\":\""+B+"\",\"time1\":500}":"";
                r.Content=new StringContent("{\"events\":[{\"id\":\""+A+"\",\"meta\":\"1\",\"time1\":1000,\"time2\":1000}"+extra+"]}");
            } else {
                byte[] data;
                if (path.EndsWith("/replay.header")) {
                    r.StatusCode=headerStatus;
                    var redirect=Encoding.ASCII.GetBytes("TestMap.pak \n900150983cd24fb0d6963f7d28e17f72\0");
                    data=new byte[24+redirect.Length]; if(!invalidHeader) BitConverter.GetBytes(0x2CF5A13D).CopyTo(data,0);data[12]=2;
                    redirect.CopyTo(data,24);
                } else if (path.Contains("/file/stream.")) {
                    int n=Int32.Parse(path.Substring(path.Length-1));
                    r.Headers.Add("NumChunks","2");r.Headers.Add("Time","2000");
                    r.Headers.Add("MTime1",(1000*n).ToString());r.Headers.Add("MTime2",(1000*n+1000).ToString());
                    data=new byte[]{(byte)n,2,3};
                } else if (path=="/event/"+A || path=="/event/"+B) {
                    using(var memory=new MemoryStream())
                    using(var w=new BinaryWriter(memory)) {
                        w.Write((byte)0x2c);AddString(w,"Deathmatch on DM-Test");
                        w.Write((byte)0x2e);AddString(w,"Unreal Carnage");
                        w.Write((byte)0x24);AddString(w,path=="/event/"+A?"Pilot Ω":"Early",true);
                        w.Write(new byte[]{0x26,0x40,1,1,0,0,0x34,0x91,4});
                        data=memory.ToArray();
                    }
                }
                else throw new Exception("Unexpected URL");
                r.Content=new ByteArrayContent(data);
                r.Content.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
            }
            if(failed!=null && path.EndsWith(failed)) r.StatusCode=HttpStatusCode.NotFound;
        }
        return r;
    }
    static void Check(bool ok,string msg) { if(!ok) throw new Exception(msg); }
    static void AddString(BinaryWriter writer,string text,bool wide=false) {
        var bytes=(wide?Encoding.Unicode:Encoding.ASCII).GetBytes(text+"\0");
        int bits=32+bytes.Length*8;
        while(bits>=128){writer.Write((byte)((bits<<1)|1));bits>>=7;}
        writer.Write((byte)(bits<<1));
        writer.Write((wide?-1:1)*(text.Length+1));
        writer.Write(bytes);
    }
    static void TestRoster() {
        using(var memory=new MemoryStream())
        using(var w=new BinaryWriter(memory)) {
            w.Write((byte)0x2c);AddString(w,"Deathmatch on DM-Test");
            w.Write((byte)0x2e);AddString(w,"<UT.Font>Beer for Breakfast</>\\n(Phoenix, Arizona)");
            w.Write((byte)0x24);AddString(w,"Example Ω",true);
            w.Write(new byte[]{0x26,0x40,1,1,0,0,0x34,0x91,4});
            w.Write((byte)0x24);AddString(w,"BotOne");
            w.Write(new byte[]{0x2a,2,1});
            w.Write((byte)0x24);AddString(w,"Spectator");
            w.Write(new byte[]{0x30,2,1});
            w.Write((byte)0x24);AddString(w,"Unrelated map label");
            w.Write(new byte[]{0x2e,0x41,6,2,3,4,5});
            var data=memory.ToArray();
            for(int shift=0;shift<8;shift++) {
                var bits=new byte[data.Length+1];
                for(int i=0;i<data.Length;i++) {
                    bits[i]|=(byte)(data[i]<<shift);
                    bits[i+1]|=(byte)(data[i]>>(8-shift));
                }
                var d=new MatchDetails();
                d.Inspect(bits);d.Inspect(bits);
                Check(d.Players.Count==1 && d.Players[0]=="Example Ω" && d.Bots.Count==1 && d.Bots[0]=="BotOne","roster alignment "+shift);
                Check(d.Host=="Beer for Breakfast" && d.Mode=="Deathmatch" && d.Contains("example"),"server or search");
            }
            Console.WriteLine("Roster tests passed at eight bit offsets, including Unicode, bots, spectators, duplicates and host disambiguation.");
        }
    }
    static void TestShockCombos(string root) {
        string folder=Directory.CreateDirectory(Path.Combine(root,"shock-test")).FullName;
        var row=new Replay {sessionName=new string('e',32),demoTimeInMs=2000};
        string file=Path.Combine(folder,row.sessionName+".demo");
        Func<int?> read=()=>MatchDetails.FromArchive(folder,row,CancellationToken.None).MaxShockCombos;
        using(var stream=new MemoryStream())
        using(var w=new BinaryWriter(stream)) {
            Action<float> frame=t=>{w.Write(0);w.Write(t);w.Write((short)0);};
            Action<byte[]> packet=bytes=>{
                var shifted=new byte[bytes.Length+1];
                for(int i=0;i<bytes.Length;i++) {
                    shifted[i]|=(byte)(bytes[i]<<5);
                    shifted[i+1]|=(byte)(bytes[i]>>3);
                }
                w.Write(shifted.Length);w.Write(shifted);
            };
            byte[] hit={2,16,0xa4,4,16,0x78,6,16,7,8,192,0,0,0,0,0,0,0,0,0,0,0,0,10,32,0x4b,10,0};
            frame(0);
            packet(new byte[]{30,16,0xa4,32,16,20,36,16,24,38,0,0});
            packet(hit); // beam only
            w.Write(0);
            File.WriteAllBytes(file,stream.ToArray());
            Check(read()==0,"Beam damage counted as a combo");
            frame(1);
            var path=Encoding.ASCII.GetBytes("/Game/Test/UTDmg_ShockCombo\0");
            packet(new byte[]{0,0x77,10,5,0x7b,10,5,0}.Concat(BitConverter.GetBytes(path.Length)).Concat(path)
                .Concat(new byte[]{0,0,0,0,19,0,0,0}).Concat(Encoding.ASCII.GetBytes("UTDmg_ShockCombo_C\0")).ToArray());
            hit[25]=0x77;
            packet(hit);
            hit[5]=0x80;packet(hit); // another victim in a separate packet, same blast
            packet(new byte[]{30,16,0xb0,32,16,28,36,16,32,38,0,0});
            hit[2]=0xb0;packet(hit); // second player
            w.Write(0);
            frame(2);
            packet(new byte[]{30,32,0x21,16,32,16,20,36,16,24,38,0,0}); // first player respawned
            packet(new byte[]{2,32,0x21,16,4,16,0x88,6,16,4,10,32,0x77,10,12,2,1});
            w.Write(0);
            frame(3);
            hit[2]=hit[5]=0xa4;packet(hit); // self only
            hit[5]=0x80;hit[8]=0;packet(hit);
            w.Write(0);
            File.WriteAllBytes(file,stream.ToArray());
            var old=new MatchDetails {LocalStamp=MatchReader.Stamp(folder,row),Duration=2000,Coverage="Full recording"};
            Check(MatchReader.Local(folder,row,CancellationToken.None,old).MaxShockCombos==2 &&
                  MatchReader.Cached(row).MaxShockCombos==2,"Combo maximum after respawn and cache upgrade");
            File.WriteAllBytes(file,stream.ToArray().Take((int)stream.Length-1).ToArray());
            Check(!read().HasValue,"Truncated demo should have unknown combo count");
            frame(4);
            hit[2]=0x90;hit[8]=1;packet(hit);w.Write(0);
            File.WriteAllBytes(file,stream.ToArray());
            Check(!read().HasValue,"Unattributed combo should have unknown count");
        }
    }
    sealed class PausedBody : MemoryStream {
        public readonly TaskCompletionSource<bool> Reading=new TaskCompletionSource<bool>();
        public readonly TaskCompletionSource<bool> Resume=new TaskCompletionSource<bool>();
        public PausedBody():base(new byte[65536]) {}
        public override async Task<int> ReadAsync(byte[] data,int offset,int length,CancellationToken token) {
            if(Position==32768) {
                Reading.TrySetResult(true);
                await Resume.Task;
                token.ThrowIfCancellationRequested();
            }
            return Read(data,offset,length);
        }
    }
    sealed class TestDownload : HttpMessageHandler {
        public readonly PausedBody Stream=new PausedBody();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            var response=new HttpResponseMessage(HttpStatusCode.OK);
            response.Content=new StreamContent(Stream);
            response.Content.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
            return Task.FromResult(response);
        }
    }
    static async Task TestNetwork() {
        var meter=new NetworkActivity();
        long rate;
        Check(!meter.Read(out rate) && rate==0,"meter must start idle");
        var first=new TestDownload();var second=new TestDownload();
        using(var client=new HttpClient(new NetworkActivity.MeteredHandler(first,meter,65536)))
        using(var other=new HttpClient(new NetworkActivity.MeteredHandler(second,meter,65536)))
        using(var cancel=new CancellationTokenSource()) {
            var download=client.GetAsync(ReplayArchive.Listing);
            var interrupted=other.GetAsync(ReplayArchive.Listing,cancel.Token);
            var started=Task.WhenAll(first.Stream.Reading.Task,second.Stream.Reading.Task);
            Check(await Task.WhenAny(started,Task.Delay(3000))==started,"meter did not read in chunks");
            Check(meter.Read(out rate) && rate==65536,"overlapping transfers must report progress before completion");
            first.Stream.Resume.SetResult(true);
            using(var response=await download) {
                Check(response.Content.Headers.ContentType.MediaType=="application/octet-stream" &&
                    (await response.Content.ReadAsByteArrayAsync()).Length==65536,"HTTP body and headers");
            }
            Check(meter.Read(out rate) && rate==98304,"response counted more than once");
            await Task.Delay(1100);
            Check(meter.Read(out rate) && rate==0,"stalled request must remain active");
            cancel.Cancel();second.Stream.Resume.SetResult(true);
            try {await interrupted;throw new Exception("Request did not cancel");} catch(OperationCanceledException){}
            await Task.Delay(450);
            Check(!meter.Read(out rate) && rate==0,"activity stuck after cancellation");
        }
        Console.WriteLine("Network indicator tests passed for streaming, concurrency, cancellation and idle state.");
    }
    static ReplayArchive Worker(string dir,ArchiveTests server,CancellationToken token) {
        return new ReplayArchive(dir,null,token) {
            Requests=new ReplayRequests(),
            Transport=new HttpClient(new NetworkActivity.MeteredHandler(server,NetworkActivity.Shared,32*1024*1024),false),
            FreeSpace=()=>long.MaxValue};
    }
    static async Task TestIndexing(string root) {
        MatchReader.Cache=Path.Combine(root,"index-details");
        var server=new ArchiveTests {twoPoints=true};
        var requests=new ReplayRequests();
        var both=new TaskCompletionSource<bool>();
        var resume=new TaskCompletionSource<bool>();
        int started=0;
        server.beforeResponse=(req,t)=>{
            if(Interlocked.Increment(ref started)==2) both.TrySetResult(true);
            return resume.Task;
        };
        using(var client=new HttpClient(server))
        using(var stop=new CancellationTokenSource()) {
            var token=CancellationToken.None;
            var a=server.Row(A,false);var b=server.Row(B,false);
            var one=MatchReader.Read(a,root,false,false,token,requests,client);
            var two=MatchReader.Read(b,root,false,false,token,requests,client);
            Check(await Task.WhenAny(both.Task,Task.Delay(3000))==both.Task,"list reads must overlap");
            var waiting=requests.Get(client,ReplayArchive.Listing,stop.Token,true);
            stop.Cancel();
            try {await waiting;throw new Exception("queued read ignored cancellation");} catch(OperationCanceledException) {}
            Check(started==2,"third request escaped the limit");
            resume.SetResult(true);
            foreach(var d in await Task.WhenAll(one,two))
                Check(d.Players.SequenceEqual(new[]{"Pilot Ω"}) && d.Coverage=="Opening + last checkpoint","list roster");
            int count=started;
            await MatchReader.Read(a,root,false,false,token,requests,client);
            Check(started==count,"cached list must not download again");
            var deep=await MatchReader.Read(a,root,false,true,token,requests,client);
            Check(deep.Players.SequenceEqual(new[]{"Early","Pilot Ω"}) && deep.Coverage=="All checkpoints","deep roster");
            var worker=Worker(root,server,token);
            worker.Filters=new BackupFilters {Players=new[]{"Early"}};
            Check(await worker.Eligible(b) && MatchReader.Cached(b).Players.Contains("Early"),"backup must check earlier players");
            server.busy=true;
            try {await requests.Get(client,ReplayArchive.Listing,token,true);throw new Exception("missed throttle");}
            catch(ReplayArchive.SlowDown) {}
            count=started;
            try {await requests.Get(client,ReplayArchive.Listing,token,false);throw new Exception("missed cooldown");}
            catch(ReplayArchive.SlowDown) {}
            Check(started==count,"backup must respect index cooldown");
        }
        Console.WriteLine("Parallel list reads, queued cancellation, checkpoint coverage, cache and shared throttling passed.");
    }
    static async Task TestCloud() {
        var server=new ArchiveTests();
        using(var client=new HttpClient(server)) {
            var token=CancellationToken.None;
            Check((await CloudCheck.Probe(client,A,token)).Label=="Online","valid replay header");
            server.invalidHeader=true;
            Check((await CloudCheck.Probe(client,A,token)).Label=="Unknown","invalid response must not imply online");
            foreach(int code in new[]{404,410,403,429,503}) {
                server.headerStatus=(HttpStatusCode)code;
                string expected=code==404 || code==410?"Not found":"Unknown";
                Check((await CloudCheck.Probe(client,B,token)).Label==expected,"cloud status "+code);
            }
            Check(server.files==7 && server.polls==0,"one header per cloud check");
        }
        Console.WriteLine("Cloud header checks passed for available, missing, malformed, denied and busy responses.");
    }
    static void TestFavorites(string root) {
        string file=Path.Combine(root,"favorites.json");
        var fixture=new ArchiveTests();
        var first=new Favorites(file);
        first.Load();
        Check(first.Count==0,"favorites should start empty");
        first.Set(fixture.Row(A,true),true);
        first.Set(fixture.Row(A,true),true);
        var second=new Favorites(file);
        second.Load();
        Check(second.Count==1 && second.Contains(A.ToUpperInvariant()) && second.Rows()[0].bIsLive,"favorite after restart");
        second.Set(fixture.Row(B,false),true);
        Check(first.Finish(new[]{fixture.Row(A,false)}) && first.Count==2,"live favorite completion or lost concurrent change");
        Check(!first.Finish(new[]{fixture.Row(A,true)}),"stale live snapshot");
        first.Set(fixture.Row(B,false),false);
        second.Load();
        Check(second.Count==1 && !second.Rows()[0].bIsLive && second.Rows()[0].Command()=="demoplay "+A,"removal or replay metadata");
        second.Set(fixture.Row(A,false),false);
        second.Load();
        Check(second.Count==0,"remove final favorite");
        const string damaged="{\"replays\":[{}]}";
        File.WriteAllText(file,damaged);
        try {second.Set(fixture.Row(A,false),true);throw new Exception("overwrote broken favorites");}
        catch(InvalidDataException) {}
        Check(File.ReadAllText(file)==damaged && second.Count==0,"failed edit must preserve favorites");
        Console.WriteLine("Favorites persistence, live completion, deduplication, removal and corrupt file protection passed.");
    }
    static async Task TestPlayback(string root) {
        string url;
        var profileRoot=Path.Combine(root,"game");
        var config=Path.Combine("Config",Platform.Windows?"WindowsNoEditor":"LinuxNoEditor","Engine.ini");
        string normal=Path.Combine(profileRoot,"Saved",config);
        string isolated=Path.Combine(profileRoot,"Saved_UT4ReplayBrowser",config);
        Directory.CreateDirectory(Path.GetDirectoryName(normal));
        File.WriteAllText(normal,"original");
        using(var server=new LocalReplayServer(root,A))
        using(var client=new HttpClient(new HttpClientHandler{UseProxy=false})) {
            url=server.Url;
            var pak=Path.Combine("Paks","DownloadedPaks","NCStockWeapons-WindowsNoEditor.pak");
            var source=Path.Combine(profileRoot,"Saved",pak);
            var staged=Path.Combine(profileRoot,"Saved_UT4ReplayBrowser",pak);
            Directory.CreateDirectory(Path.GetDirectoryName(source));
            File.WriteAllText(source,"installed");
            string map=Path.Combine(Path.GetDirectoryName(source),"TestMap.pak");
            string overrideMap=Path.Combine(Path.GetDirectoryName(staged),"TestMap.pak");
            File.WriteAllText(map,"wrong version");
            using(var profile=new PlaybackProfile(profileRoot,server)) {
                Check(File.ReadAllText(isolated).Contains(url) && File.ReadAllText(normal)=="original","isolated game settings");
                if(Platform.Windows)Check(File.ReadAllText(staged)=="installed","staging package");
                Check(profile.Missing.Single().Contains("different version") && !File.Exists(overrideMap),"wrong map version staged");
            }
            Check(!File.Exists(isolated) && !File.Exists(staged) && File.ReadAllText(source)=="installed","temporary files left behind");
            File.WriteAllText(isolated,"previous");
            File.Copy(source,staged);
            File.WriteAllBytes(overrideMap,Encoding.ASCII.GetBytes("abc"));
            using(var profile=new PlaybackProfile(profileRoot,server))Check(profile.Missing.Count==0,"matching map override");
            Check(File.ReadAllText(isolated)=="previous" && File.ReadAllText(normal)=="original" &&
                File.ReadAllText(staged)=="installed" && File.ReadAllText(overrideMap)=="abc" && File.ReadAllText(map)=="wrong version",
                "restore settings and preserve existing packages");
            var listed=Replay.Parse(await client.GetStringAsync(url+"replay?app=UnrealTournament")).Single();
            Check(server.Alias!=A && listed.sessionName==server.Alias && server.Command=="demoplay "+server.Alias,"local alias");
            Check(server.SourceCommand=="demofrom "+url.Substring("http://".Length)+" "+server.Alias &&
                !server.SourceCommand.Contains("//") && !server.SourceCommand.Contains(A) &&
                new Uri(url).Host=="127.0.0.1","server-specific command must address only this loopback recording");
            Check(server.Matches(root,A) && !server.Matches(profileRoot,A) && !server.Matches(root,"../"+A) &&
                !server.Expired && !server.Finished,"local command belongs to one backup");
            string route=url+"replay/"+server.Alias+"/";
            string viewerUrl;
            using(var start=await client.PostAsync(route+"startDownloading?user=",new ByteArrayContent(new byte[0]))) {
                var data=new JavaScriptSerializer().DeserializeObject(await start.Content.ReadAsStringAsync()) as System.Collections.Generic.Dictionary<string,object>;
                Check(server.Started && (int)data["numChunks"]==2 && (int)data["time"]==2000,"local session");
                viewerUrl=route+"viewer/"+data["viewerId"];
                using(var viewer=await client.PostAsync(viewerUrl+"?final=false",new ByteArrayContent(new byte[0])))
                    Check(viewer.StatusCode==HttpStatusCode.NoContent && !server.Finished,"UE4 viewer heartbeat must return 204");
            }
            Check((await client.GetByteArrayAsync(route+"file/replay.header")).SequenceEqual(server.Header),"local header");
            using(var chunk=await client.GetAsync(route+"file/stream.1")) {
                Check(chunk.Headers.GetValues("MTime1").Single()=="1000" && chunk.Headers.GetValues("MTime2").Single()=="2000" &&
                    (await chunk.Content.ReadAsByteArrayAsync()).SequenceEqual(new byte[]{1,2,3}),"local stream offsets");
            }
            Check((await client.GetByteArrayAsync(route+"file/stream.0"))[0]==0 && server.Streaming,"rewind");
            Check((await client.GetStringAsync(route+"event?group=checkpoint")).Contains(A) &&
                (await client.GetByteArrayAsync(url+"event/"+A))[0]==0x2c,"local checkpoint");
            foreach(string bad in new[]{new Uri(url).GetLeftPart(UriPartial.Authority)+"/replay",url+"replay/"+A+"/file/replay.header",
                route+"file/stream.2",route+"file/stream.-1",url+"match.json"})
                using(var denied=await client.GetAsync(bad))Check(denied.StatusCode==HttpStatusCode.NotFound,"unexpected access");
            using(var denied=await client.DeleteAsync(route))Check(denied.StatusCode==HttpStatusCode.NotFound,"read-only server");
            using(var done=await client.PostAsync(viewerUrl+"?final=true",new ByteArrayContent(new byte[0])))
                Check(done.StatusCode==HttpStatusCode.NoContent,"final viewer update");
            Check(SpinWait.SpinUntil(()=>server.Finished,2000),"UT4 disconnect releases the copied stream");
        }
        using(var socket=new System.Net.Sockets.TcpClient()) {
            try {socket.Connect(IPAddress.Loopback,new Uri(url).Port);throw new Exception("playback listener left running");}
            catch(System.Net.Sockets.SocketException) {}
        }
        Console.WriteLine("Local playback, seeking, isolation, request limits and cleanup passed.");
    }
    static void TestUpdates(string root) {
        byte[] bytes=Encoding.ASCII.GetBytes("new app");
        string hash;
        using(var sha=System.Security.Cryptography.SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
        string json=new JavaScriptSerializer().Serialize(new {tag_name="v99.12.0",
            assets=new[]{new {name=AppRelease.Package,digest="sha256:"+hash,size=bytes.Length}}});
        var release=AppRelease.Parse(json);
        Check(release.Newer && !AppRelease.Parse(json.Replace("99.12.0",AppRelease.Current.ToString())).Newer,"version comparison");
        Check(!AppRelease.Trusted(new Uri("http://github.com/")) && !AppRelease.Trusted(new Uri("https://github.com.example.com/"))
            && AppRelease.Trusted(new Uri("https://release-assets.githubusercontent.com/")),"release redirect hosts");
        release.Verify(bytes);
        bytes[0]++;
        try {release.Verify(bytes);throw new Exception("accepted changed bytes");}catch(InvalidDataException){}
        try {AppRelease.Parse(json.Replace("v99.12.0","v99.12.0-beta"));throw new Exception("accepted unstable version");}catch(InvalidDataException){}
        var target=Path.Combine(root,"current");var stage=Path.Combine(root,"stage");var backup=Path.Combine(root,"previous");
        File.WriteAllText(target,"installed");File.WriteAllText(stage,"update");
        try {AppRelease.Swap(target,stage,backup,delegate{throw new IOException("launch error");});}
        catch(IOException){}
        Check(File.ReadAllText(target)=="installed" && File.ReadAllText(stage)=="update" && !File.Exists(backup),"update rollback");
        AppRelease.Swap(target,stage,backup,delegate{Check(File.ReadAllText(target)=="update","launch replacement");});
        Check(File.ReadAllText(backup)=="installed" && !File.Exists(stage),"update completed");
        Console.WriteLine("Update selection, checksum, redirect hosts, installation and launch failure recovery passed.");
    }
    static void TestPlugin(string root) {
        if(!Platform.Windows)return;
        string install=Path.Combine(root,"UT4 test game");
        string bin=Directory.CreateDirectory(Path.Combine(install,@"Engine\Binaries\Win64")).FullName;
        string game=Path.Combine(install,"UnrealTournament");
        string client=Directory.CreateDirectory(Path.Combine(game,@"Binaries\Win64")).FullName;
        string plugins=Directory.CreateDirectory(Path.Combine(game,"Plugins")).FullName;
        string exe=Path.Combine(bin,PlaybackProfile.GameFile);
        File.WriteAllText(exe,"game");
        File.WriteAllText(Path.Combine(client,"UE4-UnrealTournament-Win64-Shipping.dll"),"module");
        string manifest=Path.Combine(bin,"UE4-Win64-Shipping.modules");
        File.WriteAllText(manifest,"{\"Changelist\":1,\"CompatibleChangelist\":3525109}");
        try {ReplaySourceInstaller.Install(exe);throw new Exception("accepted a different engine build");}
        catch(IOException) {}
        Check(!Directory.EnumerateFileSystemEntries(plugins).Any(),"incompatible game modified");
        File.WriteAllText(manifest,"{\"Changelist\":3525360,\"CompatibleChangelist\":3525109}");
        Check(!ReplaySourceInstaller.Installed(exe) && ReplaySourceInstaller.Install(exe),"new plugin installation");
        string folder=Path.Combine(plugins,"ReplaySource");
        var descriptor=Path.Combine(folder,ReplaySourceInstaller.Descriptor);
        var dll=Path.Combine(folder,"Binaries","Win64",ReplaySourceInstaller.Library);
        Check(ReplaySourceInstaller.Installed(exe) && File.ReadAllText(descriptor).Contains("ReplaySource") &&
            Encoding.ASCII.GetString(File.ReadAllBytes(dll),0,2)=="MZ" &&
            Directory.GetFiles(plugins,"*",SearchOption.AllDirectories).Length==2,"bundled plugin contents");
        File.AppendAllText(descriptor," ");
        Check(!ReplaySourceInstaller.Install(exe) && File.ReadAllText(descriptor).EndsWith(" "),"existing plugin overwritten");
        File.Delete(dll);
        try {ReplaySourceInstaller.Install(exe);throw new Exception("incomplete plugin overwritten");}
        catch(IOException) {}
        Check(!File.Exists(dll) && File.ReadAllText(exe)=="game","partial installation or game modified");
        Console.WriteLine("Bundled ReplaySource install, build checks and existing plugin protection passed.");
    }
    static void TestMigration(string root) {
        var source=Path.Combine(root,"old");
        var dest=Path.Combine(root,"new");
        string policy=Path.Combine(".replay-retention",A.Substring(0,24));
        string[] names={"favorites.json","local-player.path","replay-list.cache.archive-settings","replay-list.cache.json",
            Path.Combine(".replay-details",A+".json"),Path.Combine(policy,"policy.json"),Path.Combine(policy,B,A+".txt")};
        foreach(string name in names) {
            var file=Path.Combine(source,name);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file,name);
        }
        Directory.CreateDirectory(Path.Combine(source,"Matches"));
        File.WriteAllText(Path.Combine(source,".replay-details","other.json"),"unrelated");
        Platform.ImportLegacy(source,dest);
        foreach(string name in names)
            Check(File.ReadAllText(Path.Combine(dest,name))==name && File.Exists(Path.Combine(source,name)),"import "+name);
        Check(!Directory.Exists(Path.Combine(dest,"Matches")) && !File.Exists(Path.Combine(dest,".replay-details","other.json")),"import scope");
        File.Delete(Path.Combine(dest,policy,"policy.json"));
        File.WriteAllText(Path.Combine(dest,"favorites.json"),"updated");
        Platform.ImportLegacy(source,dest);
        Check(!File.Exists(Path.Combine(dest,policy,"policy.json")) && File.ReadAllText(Path.Combine(dest,"favorites.json"))=="updated","stale import");
        Console.WriteLine("One-time settings, cache, favorites and retention migration passed.");
    }
    static async Task Test(string root) {
        TestUpdates(root);
        TestPlugin(root);
        TestMigration(root);
        await TestIndexing(root);
        MatchReader.Cache=Path.Combine(root,"details");
        await TestNetwork();
        await TestCloud();
        TestRoster();
        TestShockCombos(root);
        TestFavorites(root);
        var server=new ArchiveTests();
        var worker=Worker(root,server,CancellationToken.None);
        await worker.Run(null,true);
        Check(server.polls==1 && server.files==5 && ReplayArchive.ReadMatches(root).Count==1,File.ReadAllText(Path.Combine(root,"backup.log")));
        var first=Path.Combine(root,"Matches",A);
        await TestPlayback(root);
        Check(File.ReadAllBytes(Path.Combine(first,A+".demo")).Length==6,"stream length");
        using (var input=new BinaryReader(File.OpenRead(Path.Combine(first,"events","event0")))) {
            int count=input.ReadInt32();
            Check(System.Text.Encoding.ASCII.GetString(input.ReadBytes(count)).Contains("\"meta\":\"3\""),"offset");
        }
        await Worker(root,server,CancellationToken.None).Run(null,true);
        Check(server.files==5 && server.polls==2,"duplicate download");
        Console.WriteLine("One-time snapshot, live exclusion, deduplication, local checkpoint and saved view passed.");
        server.polls=0;server.later=true;
        var captured=new System.Collections.Concurrent.ConcurrentDictionary<string,MatchDetails>();
        var index=new LibraryIndex(root,update=>{foreach(var pair in update.Indexed)captured[pair.Key]=pair.Value;});
        Check(SpinWait.SpinUntil(()=>captured.ContainsKey(A),4000),"initial local indexing");
        Check(captured[A].Players.Contains("Pilot Ω") && captured[A].Host=="Unreal Carnage","archive roster");
        var cached=MatchReader.Cached(server.Row(A,false));
        Check(cached!=null && Object.ReferenceEquals(cached,MatchReader.Local(first,server.Row(A,false),CancellationToken.None,cached)),"reuse local cache");
        using(var cts=new CancellationTokenSource(12000)) {
            var auto=Worker(root,server,cts.Token);
            auto.Saved=index.Enqueue;
            auto.Interval=TimeSpan.FromMilliseconds(1200);
            var job=auto.Run(null,false);
            while(!job.IsCompleted && !Directory.Exists(Path.Combine(root,"Matches",B))) await Task.Delay(50);
            cts.Cancel();
            try {await job;} catch(OperationCanceledException){}
            Check(ReplayArchive.ReadMatches(root).Count==2 && server.polls>=2 && server.files==10,"automatic polling");
        }
        Check(SpinWait.SpinUntil(()=>captured.ContainsKey(B),4000),"index callback after automatic backup");
        index.Dispose();await index.Completion;
        Console.WriteLine("Background backfill, saved player and host, persistent cache and immediate indexing after download passed.");
        Console.WriteLine("Automatic discovery after a live match finished, clean cancellation and lock release passed.");
        var low=Worker(root,server,CancellationToken.None);
        low.FreeSpace=()=>ReplayArchive.Reserve;
        try {await low.Run(null,true);throw new Exception("Expected low disk stop");} catch(IOException){}
        server.busy=true;
        try {await Worker(root,server,CancellationToken.None).Run(null,true);throw new Exception("Expected throttle");} catch(IOException){}
        Console.WriteLine("Disk reserve and rate limit checks passed.");
        string partial=Path.Combine(root,"interrupted");
        var broken=new ArchiveTests {failed="stream.1"};
        var previous=Worker(partial,broken,CancellationToken.None);
        try {await previous.Save(broken.Row(A,false));throw new Exception("Expected failure");} catch(IOException){}
        Check(ReplayArchive.ReadMatches(partial).Count==0,"incomplete published");
        broken.failed=null;
        await Worker(partial,broken,CancellationToken.None).Save(broken.Row(A,false));
        Check(broken.files==6 && ReplayArchive.ReadMatches(partial).Count==1,"failed resume");
        Console.WriteLine("Failed chunk stayed pending and resumed from the last committed chunk.");
        await TestPolicy(root,server,captured[A]);
        await TestFilters(root,captured[A]);
    }
    static async Task TestFilters(string root,MatchDetails d) {
        MatchReader.Cache=Path.Combine(root,"filter-details");
        var server=new ArchiveTests();
        var a=server.Row(A,false);var b=server.Row(B,false);
        var f=new BackupFilters {Players=new[]{"Pilot Ω","Other"},Servers=new[]{"Unreal Carnage","Phoenix"},Modes=new[]{"deathmatch"}};
        try {new BackupFilters {PickModes=true}.Validate();throw new Exception("Empty enabled filter allowed all");}
        catch(InvalidDataException){}
        Check(f.Matches(d) && !f.Matches(null),"any player, mode, server");
        Check(f.NeedsCheck(null) && !f.NeedsCheck(d) && f.Summary().Contains("Pilot Ω or Other") &&
            f.Summary().Contains("AND") && f.Summary().Contains("Unreal Carnage or Phoenix"),"preview of combined filters");
        Check(new BackupFilters {PickPlayers=true}.MissingSelection()=="players","incomplete filter preview");
        Check(!new BackupFilters().NeedsCheck(null) && new BackupFilters{Mine=true}.Summary().Contains("my finished games"),"public and personal preview");
        f.AllPlayers=true;Check(!f.Matches(d),"require all selected players");
        Check(f.Summary().Contains("Pilot Ω and Other") && !f.NeedsCheck(d),"require all preview");
        var partial=new MatchDetails {Host=d.Host,Mode=d.Mode,Coverage="Opening + last checkpoint"};
        Check(f.NeedsCheck(partial),"incomplete roster should not be called a mismatch");
        partial.Coverage="All checkpoints";
        Check(!f.NeedsCheck(partial) && !f.Matches(partial),"fully checked roster");
        f.AllPlayers=false;f.Servers=new[]{"Phoenix"};Check(!f.Matches(d),"must also match server");
        Check(!f.NeedsCheck(d) && f.Exclusion(d)=="Different server","preview skip reason");
        f.Servers=new[]{"Unreal Carnage"};f.Modes=new[]{"Elimination"};Check(!f.Matches(d),"must also match mode");
        string dir=Path.Combine(root,"filter");
        var worker=Worker(dir,server,CancellationToken.None);worker.Filters=f;
        int listed=0;worker.Listed=feed=>listed=feed.Count;
        await worker.Run(null,true);
        Check(listed==2,"backup preview feed must include live rows");
        Check(ReplayArchive.ReadMatches(dir).Count==0 && server.files==3 && !Directory.Exists(Path.Combine(dir,"Pending",A)),"exclude without full download");
        f.Modes=new[]{"Deathmatch"};
        var next=Worker(dir,server,CancellationToken.None);next.Filters=f;
        await next.Run(null,true);
        Check(ReplayArchive.ReadMatches(dir).Count==1,"filtered one time");
        var old=BackupFilters.Size(dir);
        File.WriteAllBytes(Path.Combine(dir,"Pending","size-test"),new byte[173]);
        Check(old>0 && BackupFilters.Size(dir)==old+173,"size includes partial files");
        var direct=Worker(dir,server,CancellationToken.None);
        direct.Filters=new BackupFilters {Players=new[]{"Other"}};
        int before=server.polls;
        await direct.Run(null,true,b);
        Check(server.polls==before && ReplayArchive.ReadMatches(dir).Count==2,"direct match should skip listing and filters");
        var live=Worker(dir,server,CancellationToken.None);
        try {await live.Run(null,true,server.Row(B,true));throw new Exception("live saved");}catch(InvalidDataException){}
        var autoDir=Path.Combine(root,"mine");
        var personal=new BackupFilters {Mine=true,Account=BackupFilters.AccountKey(A),Modes=new[]{"Elimination"}};
        var noAccount=Worker(autoDir,server,CancellationToken.None);noAccount.Filters=personal;
        try {await noAccount.Run(null,true);throw new Exception("personal fell back to public");} catch(InvalidOperationException){}
        Worker(autoDir,server,CancellationToken.None).Enqueue(new[]{b});
        using(var cts=new CancellationTokenSource(12000)) {
            var auto=Worker(autoDir,server,cts.Token);
            auto.Filters=personal;auto.PersonalID=A;
            var idle=new TaskCompletionSource<bool>();
            var selected=new TaskCompletionSource<bool>();
            auto.Inspected=(row,details)=>idle.TrySetResult(true);
            auto.SelectionFinished=text=>selected.TrySetResult(text.StartsWith("Saved"));
            var job=auto.Run(null,false);
            Check(await Task.WhenAny(idle.Task,job)==idle.Task,"personal poll did not inspect match");
            Check(server.polls==before && server.personalPolls==1 && ReplayArchive.ReadMatches(autoDir).Count==0,"automatic excludes nonmatching mode");
            Check(auto.RequestSelection(b),"manual priority queue");
            Check(await Task.WhenAny(job,selected.Task)==selected.Task && selected.Task.Result,"priority selection while automatic");
            cts.Cancel();try{await job;}catch(OperationCanceledException){}
            Check(ReplayArchive.ReadMatches(autoDir).Count==1 && ReplayArchive.ReadMatches(autoDir)[0].sessionName==B,"only selected override");
        }
        string autoAccept=Path.Combine(root,"auto-filter");
        Worker(autoAccept,server,CancellationToken.None).Enqueue(new[]{b});
        using(var cts=new CancellationTokenSource(10000)) {
            var auto=Worker(autoAccept,server,cts.Token);
            auto.Filters=new BackupFilters {Mine=true,Account=BackupFilters.AccountKey(A),Servers=f.Servers,Modes=f.Modes};
            auto.PersonalID=A;
            auto.Saved=row=>cts.Cancel();
            try{await auto.Run(null,false);}catch(OperationCanceledException){}
            var found=ReplayArchive.ReadMatches(autoAccept);
            Check(found.Count==1 && found[0].sessionName==A && server.polls==before &&
                File.Exists(Path.Combine(autoAccept,"Pending",B+".json")),"personal backup must leave unrelated tickets alone");
        }
        var roundTrip=new JavaScriptSerializer().Deserialize<BackupFilters>(new JavaScriptSerializer().Serialize(f));
        Check(roundTrip.Matches(d) && roundTrip.Players.Length==2,"backup filter settings");
        Console.WriteLine("Backup filters, account scope, priority selection, live exclusion, single-match backup and folder size passed.");
    }
    static async Task TestPolicy(string root,ArchiveTests server,MatchDetails d) {
        var rule=new MatchRule {Players=new[]{"Someone","PILOT Ω"},Servers=new[]{"Phoenix"}};
        Check(rule.Evaluate(d)==Verdict.Keep,"OR player");
        rule.RequireBoth=true;
        Check(rule.Evaluate(d)==Verdict.Exclude,"AND host");
        rule.Servers=new[]{"unreal carnage","Phoenix"};
        Check(rule.Evaluate(d)==Verdict.Keep,"multiple hosts");
        rule.Players=new[]{"Pilot"};
        Check(rule.Evaluate(d)==Verdict.Exclude,"exact name");
        Check(rule.Evaluate(new MatchDetails{Host="Phoenix"})==Verdict.Unknown && rule.Evaluate(null)==Verdict.Unknown,"missing names");
        var state=Path.Combine(root,"rules");
        var engine=new Retention(root,state);
        var row=server.Row(A,false);string note;
        Check(!engine.Inspect(row,d,CancellationToken.None,out note) && !engine.Skipped(A),"off by default");
        engine.Set(rule);
        engine=new Retention(root,state);
        Check(engine.Active!=null && new Retention(Path.Combine(root,"elsewhere"),state).Active==null,"archive-specific rule");
        Check(!engine.Inspect(row,d,CancellationToken.None,out note) && note.StartsWith("Due "),"grace period");
        var later=DateTime.UtcNow.AddHours(25);engine.UtcNow=()=>later;
        string path=Path.Combine(root,"Matches",A);
        string extra=Path.Combine(path,"notes.txt");
        File.WriteAllText(extra,"personal");
        Check(!engine.Inspect(row,d,CancellationToken.None,out note) && File.Exists(extra) && note.StartsWith("Protected"),"extra file protection");
        File.Delete(extra);
        string header=Path.Combine(path,A+".header");
        var bytes=File.ReadAllBytes(header);File.AppendAllText(header,"change");
        Check(!engine.Inspect(row,d,CancellationToken.None,out note) && note.StartsWith("Protected"),"checksum protection");
        try {
            using(var damaged=new LocalReplayServer(root,A))throw new Exception("playback accepted damaged header");
        } catch(InvalidDataException) {}
        File.WriteAllBytes(header,bytes);
        using(var playing=new LocalReplayServer(root,A)) {
            Check(!engine.Inspect(row,d,CancellationToken.None,out note) && note.Contains("playing locally") &&
                Directory.Exists(path) && !engine.Skipped(A),"retention removed a playing match");
        }
        var removed=new ManualResetEventSlim();
        var job=new LibraryIndex(root,update=>{if(update.Removed.Contains(A)) removed.Set();},engine);
        Check(removed.Wait(6000),"automatic retention after grace");
        job.Dispose();await job.Completion;
        Check(!Directory.Exists(path) && engine.Skipped(A),"removed marker");
        var worker=Worker(root,server,CancellationToken.None);worker.Policy=engine;
        Check(worker.Enqueue(new[]{row})==0,"excluded replay downloaded twice");
        engine.Set(null);
        Check(worker.Enqueue(new[]{row})==1,"disable retention resets suppression");
        Console.WriteLine("OR/AND search, exact names, unknown metadata, grace, archive isolation, checksum safeguards, removal and download suppression passed.");
    }
    public static void Main() {
        var parent=AppDomain.CurrentDomain.BaseDirectory;
        var root=Directory.CreateDirectory(Path.Combine(parent,"UT4-archive-test-"+Guid.NewGuid().ToString("N")));
        try {Test(root.FullName).GetAwaiter().GetResult();}
        catch (Exception ex) {Console.Error.WriteLine(ex);Environment.ExitCode=1;}
        finally {
            if (root.Parent.FullName==new DirectoryInfo(parent).FullName.TrimEnd(Path.DirectorySeparatorChar)
                && root.Name.StartsWith("UT4-archive-test-")) root.Delete(true);
        }
    }
}
