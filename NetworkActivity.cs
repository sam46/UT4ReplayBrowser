using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// All replay clients share one meter. Count response data as it arrives, including
// concurrent requests. Local file reads and application-level throttling stay idle.
internal sealed class NetworkActivity {
    internal static readonly NetworkActivity Shared=new NetworkActivity();
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly object gate=new object();
    readonly long[] bytes=new long[10], times=new long[10];
    int pending;
    long lastEnd=-1000;
    internal void Begin() {lock(gate) pending++;}
    internal void End() {lock(gate) {pending--;lastEnd=clock.ElapsedMilliseconds;}}
    internal void Received(int count) {
        lock(gate) {
            long tick=clock.ElapsedMilliseconds/100;
            int slot=(int)(tick%bytes.Length);
            if(times[slot]!=tick) {bytes[slot]=0;times[slot]=tick;}
            bytes[slot]+=count;
        }
    }
    internal bool Read(out long rate) {
        lock(gate) {
            long now=clock.ElapsedMilliseconds;
            rate=0;
            for(int i=0;i<bytes.Length;i++) if(now/100-times[i]<bytes.Length) rate+=bytes[i];
            return pending>0 || rate>0 || now-lastEnd<400;
        }
    }
    internal static string Format(long rate) {
        if(rate<1000) return rate+" B/s";
        if(rate<1000000) return (rate/1000.0).ToString("0.#")+" KB/s";
        if(rate<1000000000) return (rate/1000000.0).ToString("0.##")+" MB/s";
        return (rate/1000000000.0).ToString("0.##")+" GB/s";
    }
    internal static HttpClient Client(int seconds,int megabytes) {
        var handler=new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false,
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate};
        int limit=megabytes*1024*1024;
        return new HttpClient(new MeteredHandler(handler,Shared,limit)) {
            Timeout=TimeSpan.FromSeconds(seconds),MaxResponseContentBufferSize=limit
        };
    }
    internal sealed class MeteredHandler : DelegatingHandler {
        readonly NetworkActivity meter;
        readonly int limit;
        internal MeteredHandler(HttpMessageHandler inner,NetworkActivity activity,int maxBytes):base(inner) {
            meter=activity;limit=maxBytes;
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            meter.Begin();
            HttpResponseMessage response=null;
            try {
                response=await base.SendAsync(request,token).ConfigureAwait(false);
                if(response.Content!=null) {
                    response.Content=new MeteredContent(response.Content,meter,token);
                    await response.Content.LoadIntoBufferAsync(limit).ConfigureAwait(false);
                }
                return response;
            } catch {
                if(response!=null) response.Dispose();
                throw;
            } finally {meter.End();}
        }
    }
    sealed class MeteredContent : HttpContent {
        readonly HttpContent original;
        readonly NetworkActivity meter;
        readonly CancellationToken token;
        internal MeteredContent(HttpContent content,NetworkActivity activity,CancellationToken cancellation) {
            original=content;meter=activity;token=cancellation;
            foreach(var h in content.Headers) Headers.TryAddWithoutValidation(h.Key,h.Value);
        }
        protected override bool TryComputeLength(out long length) {
            var size=original.Headers.ContentLength;
            length=size.GetValueOrDefault();return size.HasValue;
        }
        protected override async Task SerializeToStreamAsync(Stream destination,TransportContext context) {
            var input=await original.ReadAsStreamAsync().ConfigureAwait(false);
            var buffer=new byte[32768];
            while(true) {
                token.ThrowIfCancellationRequested();
                int n=await input.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false);
                if(n==0) break;
                meter.Received(n);
                await destination.WriteAsync(buffer,0,n,token).ConfigureAwait(false);
            }
        }
        protected override void Dispose(bool disposing) {
            if(disposing) original.Dispose();
            base.Dispose(disposing);
        }
    }
}

public sealed partial class Browser {
    readonly Panel networkBadge=new Panel {TabStop=false,AccessibleRole=AccessibleRole.StatusBar};
    readonly System.Windows.Forms.Timer networkTimer=new System.Windows.Forms.Timer {Interval=200};
    bool networkActive;
    string networkRate;
    void SetupNetwork() {
        // Occupy the unused end of the existing tab strip. No extra row in the window.
        Controls.Add(networkBadge);
        networkBadge.BringToFront();
        networkBadge.BackColor=BackColor;
        Action layout=delegate {
            int width=TextRenderer.MeasureText("Network  999.99 MB/s",Font,Size.Empty,TextFormatFlags.NoPadding).Width+20;
            int height=tabs.DisplayRectangle.Top-2;
            networkBadge.SetBounds(ClientSize.Width-width-10,1,width,Math.Max(1,height));
        };
        layout();
        Shown+=delegate {layout();UpdateNetwork();};
        ClientSizeChanged+=delegate {layout();};
        FontChanged+=delegate {layout();};
        tips.SetToolTip(networkBadge,"Green while the replay browser uses the network. Rate shows response data after decompression over the last second.");
        networkBadge.Paint+=(s,e)=>{
            var box=networkBadge.ClientRectangle;
            int dot=Math.Max(8,Font.Height/2);
            var ink=networkActive?Color.FromArgb(9,114,66):Color.FromArgb(83,99,117);
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var brush=new SolidBrush(networkActive?Color.FromArgb(16,171,88):Color.FromArgb(149,159,172)))
                e.Graphics.FillEllipse(brush,2,(box.Height-dot)/2,dot,dot);
            box.X+=dot+8;box.Width-=dot+8;
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding;
            TextRenderer.DrawText(e.Graphics,"Network",Font,box,ink,flags|TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics,networkRate,Font,box,ink,flags|TextFormatFlags.Right);
        };
        networkTimer.Tick+=delegate {UpdateNetwork();};
        VisibleChanged+=delegate {
            networkTimer.Enabled=Visible;
            if(Visible) UpdateNetwork();
        };
        Disposed+=delegate {networkTimer.Dispose();};
        UpdateNetwork();
    }
    void UpdateNetwork() {
        long rate;
        bool active=NetworkActivity.Shared.Read(out rate);
        string label=NetworkActivity.Format(rate);
        if(networkActive==active && networkRate==label) return;
        networkActive=active;networkRate=label;
        networkBadge.AccessibleName=(active?"Network active, ":"Network idle, ")+label;
        networkBadge.Invalidate();
    }
}
