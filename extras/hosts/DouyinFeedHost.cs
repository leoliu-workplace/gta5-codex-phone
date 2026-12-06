
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal sealed class FeedHost : Form
{
    private const int TextureSize = 512;
    private readonly Process game;
    private readonly string session;
    private readonly string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GtaDouyinPhone");
    private readonly WebView2 browser = new WebView2();
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private readonly Timer poll = new Timer { Interval = 125 };
    private CoreWebView2 page;
    private string currentRoute, lastStatus, lastClip;
    private bool polling, fallback, observedMedia;
    private DateTime start, lastProduced, nextDiagnostic, nextPlayAttempt, nextCanvasAttempt;
    private bool wholeFrames, loggedTexture;
    private int frame;

    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        if (args.Length == 1 && args[0] == "--login")
        {
            RunLogin();
            return;
        }
        if (args.Length != 2 || !int.TryParse(args[0], out var pid) || !Guid.TryParseExact(args[1], "N", out _)) return;
        using (var game = Process.GetProcessById(pid))
        using (var host = new FeedHost(game, args[1]))
            Application.Run(host);
    }

    private static void RunLogin()
    {
        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GtaDouyinPhone", "Browser");
        using (var window = new Form { Text = "抖音 · GTA V 登录", Width = 1160, Height = 820 })
        using (var web = new WebView2 { Dock = DockStyle.Fill })
        {
            window.Controls.Add(web);
            window.Shown += async (sender, args) =>
            {
                try
                {
                    await web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, data));
                    if (window.IsDisposed) return;
                    web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                    web.CoreWebView2.Settings.IsPasswordAutosaveEnabled = false;
                    web.CoreWebView2.Settings.IsGeneralAutofillEnabled = false;
                    web.CoreWebView2.NavigationStarting += (s, e) => e.Cancel = !Allowed(e.Uri);
                    web.CoreWebView2.NewWindowRequested += (s, e) => e.Handled = true;
                    web.CoreWebView2.Navigate("https://www.douyin.com/?recommend=1&from_nav=1");
                }
                catch (Exception error)
                {
                    if (!window.IsDisposed) MessageBox.Show(window, "无法启动 WebView2。 " + error.GetType().Name);
                }
            };
            Application.Run(window);
        }
    }

    protected override bool ShowWithoutActivation => true;

    private FeedHost(Process owner, string id)
    {
        game = owner;
        session = Path.Combine(profile, "feed-" + id);
        Directory.CreateDirectory(session);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(SystemInformation.VirtualScreen.Right + 120, 120, 1300, 1050);
        browser.Dock = DockStyle.Fill;
        Controls.Add(browser);
        Shown += async (sender, args) => await StartBrowser();
        poll.Tick += async (sender, args) => await UpdateFeed();
        FormClosed += (sender, args) => { poll.Dispose(); ClearFrames(); };
    }

    private void ClearFrames()
    {
        foreach (string name in new[] { "frame.bin", "frame.bin.stage", "texture.bin", "texture.bin.stage", "texture-ready", "control.txt", "control.txt.stage", "status.txt", "status.txt.stage", "stop" })
        {
            try { File.Delete(Path.Combine(session, name)); }
            catch (IOException) { }
        }
        try { Directory.Delete(session); }
        catch (IOException) { }
    }

    private async Task StartBrowser()
    {
        try
        {
            Publish("loading");
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(profile, "Browser"));
            if (IsDisposed) return;
            await browser.EnsureCoreWebView2Async(env);
            if (IsDisposed) return;
            page = browser.CoreWebView2;
            page.Settings.IsStatusBarEnabled = false;
            page.Settings.AreDevToolsEnabled = false;
            page.Settings.IsGeneralAutofillEnabled = false;
            page.Settings.IsPasswordAutosaveEnabled = false;
            page.NavigationStarting += (s, e) =>
            {
                if (!Allowed(e.Uri)) e.Cancel = true;
                else currentRoute = new Uri(e.Uri).AbsolutePath;
            };
            page.NewWindowRequested += (s, e) => e.Handled = true;
            page.NavigationCompleted += (s, e) =>
            {
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    Log("navigation " + e.WebErrorStatus);
                else if(e.IsSuccess) Log("navigation success");
            };
            browser.ZoomFactor = .85;
            await page.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{\"enabled\":true}");
            start = DateTime.UtcNow;
            poll.Start();
            page.Navigate("https://www.douyin.com/?recommend=1&from_nav=1");
        }
        catch (Exception error) { Log("startup " + error.GetType().Name); Publish("error"); poll.Start(); }
    }

    private static bool Allowed(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme == "https" &&
            (address.Host == "douyin.com" || address.Host.EndsWith(".douyin.com", StringComparison.OrdinalIgnoreCase));
    }

    private void Publish(string status)
    {
        if (status == lastStatus) return;
        lastStatus = status;
        Write("status.txt", System.Text.Encoding.ASCII.GetBytes(status));
        Log("status " + status);
    }

    private void Log(string message)
    {
        try { File.AppendAllText(Path.Combine(profile, "feed.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine); }
        catch (IOException) { }
    }

    private void Write(string name, byte[] bytes)
    {
        string path = Path.Combine(session, name), tmp = path + ".stage";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        catch (IOException) { }
    }

    private async Task Key(string key, int code)
    {
        foreach (string type in new[] {"rawKeyDown", "keyUp"})
            await page.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                json.Serialize(new { type, key, code = key, windowsVirtualKeyCode = code }));
    }

    private async Task ApplyControl(string control)
    {
        if (control == "next" || control == "previous")
        {
            string key = control == "next" ? "ArrowDown" : "ArrowUp";
            await Key(key, control == "next" ? 40 : 38);
            lastProduced = DateTime.MinValue;
            Log("requested " + control);
        }
        else if (control == "refresh")
        {
            observedMedia = fallback = false;
            start = DateTime.UtcNow;
            Publish("loading");
            page.Navigate("https://www.douyin.com/?recommend=1&from_nav=1");
        }
    }

    private string TakeControl()
    {
        var path = Path.Combine(session, "control.txt");
        try
        {
            if (!File.Exists(path)) return "";
            string value = File.ReadAllText(path).Trim();
            File.Delete(path);
            return value;
        }
        catch (IOException) { return ""; }
    }


    private async Task UpdateFeed()
    {
        if (game.HasExited || File.Exists(Path.Combine(session, "stop"))) { Close(); return; }
        if (polling || page == null) return;
        polling = true;
        try
        {
            string control = TakeControl();
            await ApplyControl(control);
            if (control == "refresh") return;
            string result = await page.ExecuteScriptAsync(@"(() => {
                const candidates = [...document.querySelectorAll('video')].map(v=>{
                    const r=v.getBoundingClientRect();
                    const x=Math.max(0,r.left),y=Math.max(0,r.top);
                    return {v,x,y,w:Math.min(innerWidth,r.right)-x,h:Math.min(innerHeight,r.bottom)-y};
                }).filter(p=>p.w>70&&p.h>90).sort((a,b)=>b.w*b.h-a.w*a.h);
                const p=candidates[0]; if(!p) return null;
                const {v,x,y,w,h}=p;
                const source=v.currentSrc||'';
                let hash=0;
                for(let i=0;i<source.length;i++) hash=(Math.imul(31,hash)+source.charCodeAt(i))|0;
                if(v.readyState>=2 && (v.muted||v.paused)){
                    v.muted=false; if(!v.volume)v.volume=.6; v.play().catch(()=>{});
                }
                return {x,y,w,h,ready:v.readyState,t:v.currentTime,clip:String(hash),
                        muted:v.muted,paused:v.paused,vw:v.videoWidth,vh:v.videoHeight};
            })()");
            var video = json.Deserialize<Video>(result);
            if (video != null && (video.paused || video.muted) && DateTime.UtcNow >= nextPlayAttempt)
            {
                nextPlayAttempt = DateTime.UtcNow.AddSeconds(3);
                var gesture = await page.CallDevToolsProtocolMethodAsync("Runtime.evaluate", json.Serialize(new {
                    userGesture = true, returnByValue = true, awaitPromise = false,
                    expression = @"(() => {
                        const videos=[...document.querySelectorAll('video')];
                        const selected=videos.map(v=>[v,v.getBoundingClientRect()])
                          .filter(p=>Math.min(p[1].bottom,innerHeight)-Math.max(0,p[1].top)>90 &&
                                     Math.min(p[1].right,innerWidth)-Math.max(0,p[1].left)>70)
                          .sort((a,b)=>b[1].width*b[1].height-a[1].width*a[1].height)[0];
                        if(!selected)return;
                        const v=selected[0];v.muted=false;if(!v.volume)v.volume=.6;v.play().catch(()=>{});
                    })()"
                }));
            }
            if (video == null || video.ready < 2)
            {
                if (DateTime.UtcNow >= nextDiagnostic)
                {
                    nextDiagnostic = DateTime.UtcNow.AddSeconds(6);
                    string stats = await page.ExecuteScriptAsync(@"(() => ({
                      ready:document.readyState, visible:document.visibilityState,
                      videos:document.querySelectorAll('video').length,
                      loaded:[...document.querySelectorAll('video')].filter(v=>v.readyState>=2).length,
                      viewport:innerWidth+'x'+innerHeight, home:location.pathname==='/' || location.pathname==='/recommend', route:/^\/[a-z]+\/?$/i.test(location.pathname)?location.pathname:'other',
                      challenge:/captcha|验证码|验证后继续|安全验证/i.test(document.body?.innerText?.slice(0,1500)||''),
                      error:/ERR_|无法访问|网络错误|无法连接/i.test(document.title+' '+(document.body?.innerText?.slice(0,300)||''))
                    }))()");
                    Log("page status " + stats);
                }
                if (!observedMedia && DateTime.UtcNow - start > TimeSpan.FromSeconds(30) && !fallback)
                {
                    fallback = true;
                    if (currentRoute != "/") page.Reload();
                    Log("retrying official recommendation page");
                }
                if (!observedMedia && DateTime.UtcNow - start > TimeSpan.FromSeconds(55)) Publish("no-video");
                return;
            }
            observedMedia = true;
            Publish("ready");
            if (lastClip != video.clip)
            {
                lastClip = video.clip;
                Log("visible clip changed; playing=" + !video.paused + " unmuted=" + !video.muted);
            }
            if (DateTime.UtcNow - lastProduced > TimeSpan.FromSeconds(3))
            {
                Log("media time=" + video.t.ToString("F2",System.Globalization.CultureInfo.InvariantCulture) +
                    " ready=" + video.ready + " audible=" + page.IsDocumentPlayingAudio);
                lastProduced = DateTime.UtcNow;
            }
            await RecordFrame(video);
        }
        catch (Exception error)
        {
            if (DateTime.UtcNow - lastProduced > TimeSpan.FromSeconds(3)) Log("feed update " + error.GetType().Name);
        }
        finally { polling = false; }
    }

    private async Task RecordFrame(Video v)
    {
        bool textureRequested = File.Exists(Path.Combine(session,"texture-ready"));
        if (textureRequested != wholeFrames)
        {
            wholeFrames = textureRequested;
            poll.Interval = wholeFrames ? 67 : 125;
        }
        if (wholeFrames && await TryReadVideoPixels(v)) return;

        if (v.vw > 0 && v.vh > 0)
        {
            double a = v.vw / v.vh;
            double w = Math.Min(v.w, v.h * a), h = Math.Min(v.h, v.w / a);
            v.x += (v.w-w)/2; v.y += (v.h-h)/2; v.w = w; v.h = h;
        }
        var capture = await page.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", json.Serialize(new {
            format = "jpeg", quality = wholeFrames ? 92 : 78, fromSurface = true, captureBeyondViewport = false,
            clip = new { x = v.x, y = v.y, width = v.w, height = v.h, scale = 1 }
        }));
        var encoded = json.Deserialize<Screenshot>(capture);
        if (string.IsNullOrEmpty(encoded?.data)) return;
        using (var jpeg = new MemoryStream(Convert.FromBase64String(encoded.data)))
        using (var image = Image.FromStream(jpeg))
        {
            if (wholeFrames) PublishTexture(image,image.Width,image.Height,"browser compositor");
            else Write("frame.bin", EncodeFrame(image));
        }
        frame++;
    }

    private async Task<bool> TryReadVideoPixels(Video video)
    {
        if (DateTime.UtcNow < nextCanvasAttempt) return false;
        string result = await page.ExecuteScriptAsync(@"(() => {
            const videos=[...document.querySelectorAll('video')].map(v=>{
                const r=v.getBoundingClientRect();
                return {v,w:Math.min(innerWidth,r.right)-Math.max(0,r.left),h:Math.min(innerHeight,r.bottom)-Math.max(0,r.top)};
            }).filter(p=>p.w>70&&p.h>90).sort((a,b)=>b.w*b.h-a.w*a.h);
            const v=videos[0]?.v;
            if (!v || v.readyState < 2 || !v.videoWidth || !v.videoHeight) return null;
            const canvas=document.createElement('canvas');
            canvas.width=canvas.height=512;
            const context=canvas.getContext('2d');
            context.imageSmoothingQuality='high';
            try {
                context.drawImage(v,0,0,512,512);
                return canvas.toDataURL('image/jpeg',.94).slice(23);
            } catch { return null; }
        })()");
        string encoded = json.Deserialize<string>(result);
        if (string.IsNullOrEmpty(encoded))
        {
            nextCanvasAttempt = DateTime.UtcNow.AddSeconds(5);
            return false;
        }
        using (var jpeg = new MemoryStream(Convert.FromBase64String(encoded)))
        using (var image = Image.FromStream(jpeg))
            PublishTexture(image,(int)video.vw,(int)video.vh,"HTML video frame");
        frame++;
        return true;
    }

    private void PublishTexture(Image image,int width,int height,string source)
    {
        if (width < 1 || height < 1 || width > 8192 || height > 8192) return;
        const int stride = TextureSize * 4;
        var bytes = new byte[12 + stride * TextureSize];
        using (var header = new BinaryWriter(new MemoryStream(bytes)))
        {
            header.Write(0x58545644u);
            header.Write(frame);
            header.Write((ushort)width);
            header.Write((ushort)height);
        }
        using (var bitmap = new Bitmap(TextureSize,TextureSize,PixelFormat.Format32bppArgb))
        {
            using (var canvas = Graphics.FromImage(bitmap))
            {
                canvas.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                canvas.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                canvas.DrawImage(image,0,0,TextureSize,TextureSize);
            }
            var pixels = bitmap.LockBits(new Rectangle(0,0,TextureSize,TextureSize),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try
            {
                for (int y=0;y<TextureSize;y++)
                    Marshal.Copy(IntPtr.Add(pixels.Scan0,y*pixels.Stride),bytes,12+y*stride,stride);
            }
            finally { bitmap.UnlockBits(pixels); }
        }
        Write("texture.bin",bytes);
        if (!loggedTexture)
        {
            Log("whole video texture from " + source + " (512x512), original aspect " + width + "x" + height);
            loggedTexture = true;
        }
    }


    private byte[] EncodeFrame(Image image)
    {
        // DRAW_RECT shares a bounded queue with other game scripts.
        const int maxWidth = 152, maxHeight = 216, budget = 360;
        double scale = Math.Min((double)maxWidth / image.Width, (double)maxHeight / image.Height);
        int width = Math.Max(1, (int)Math.Round(image.Width * scale));
        int height = Math.Max(1, (int)Math.Round(image.Height * scale));
        IntegralPixels pixels;
        using (var preview = new Bitmap(width,height,PixelFormat.Format24bppRgb))
        {
            using (var canvas = Graphics.FromImage(preview))
            {
                canvas.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                canvas.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                canvas.DrawImage(image,0,0,width,height);
            }
            pixels = new IntegralPixels(preview);
        }
        var queue = new SortedSet<Tile>(Comparer<Tile>.Create((left, right) =>
        {
            int order = left.Score.CompareTo(right.Score);
            if (order != 0) return order;
            order = left.Y.CompareTo(right.Y);
            return order != 0 ? order : left.X.CompareTo(right.X);
        })) { new Tile(pixels,0,0,width,height) };
        bool wide = width >= height;
        while (queue.Count < budget && queue.Max.Score > 0)
        {
            Tile tile = queue.Max;
            queue.Remove(tile);
            bool across = tile.W > 1 && (tile.H == 1 || tile.W > tile.H || (tile.W == tile.H && wide));
            int half = across ? tile.W/2 : tile.H/2;
            if (across)
            {
                queue.Add(new Tile(pixels,tile.X,tile.Y,half,tile.H));
                queue.Add(new Tile(pixels,tile.X+half,tile.Y,tile.W-half,tile.H));
            }
            else
            {
                queue.Add(new Tile(pixels,tile.X,tile.Y,tile.W,half));
                queue.Add(new Tile(pixels,tile.X,tile.Y+half,tile.W,tile.H-half));
            }
        }
        using (var data=new MemoryStream())
        using (var writer=new BinaryWriter(data))
        {
            writer.Write(0x31465644u);
            writer.Write(frame); writer.Write((byte)width); writer.Write((byte)height);
            writer.Write((ushort)queue.Count);
            foreach (var t in queue.Reverse())
            {
                writer.Write((byte)t.X); writer.Write((byte)t.Y); writer.Write((byte)t.W); writer.Write((byte)t.H);
                writer.Write((byte)t.R); writer.Write((byte)t.G); writer.Write((byte)t.B);
            }
            return data.ToArray();
        }
    }

    private sealed class IntegralPixels
    {
        private readonly int pitch;
        internal readonly int[] Red, Green, Blue;
        internal readonly long[] Energy;

        internal IntegralPixels(Bitmap image)
        {
            pitch = image.Width + 1;
            int length = pitch * (image.Height + 1);
            Red = new int[length]; Green = new int[length]; Blue = new int[length]; Energy = new long[length];
            var area = image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
            try
            {
                var row = new byte[image.Width * 3];
                for (int y=1; y<=image.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(area.Scan0,(y-1)*area.Stride),row,0,row.Length);
                    int red=0, green=0, blue=0, energy=0;
                    for (int x=1; x<=image.Width; x++)
                    {
                        int offset=(x-1)*3, current=y*pitch+x, previous=current-pitch;
                        int r=row[offset+2], g=row[offset+1], b=row[offset];
                        red+=r; green+=g; blue+=b; energy+=r*r+g*g+b*b;
                        Red[current]=Red[previous]+red; Green[current]=Green[previous]+green;
                        Blue[current]=Blue[previous]+blue; Energy[current]=Energy[previous]+energy;
                    }
                }
            }
            finally { image.UnlockBits(area); }
        }

        internal int Sum(int[] values,int x,int y,int width,int height)
        {
            int top=y*pitch+x, bottom=top+height*pitch;
            return values[bottom+width]-values[bottom]-values[top+width]+values[top];
        }

        internal long SumEnergy(int x,int y,int width,int height)
        {
            int top=y*pitch+x, bottom=top+height*pitch;
            return Energy[bottom+width]-Energy[bottom]-Energy[top+width]+Energy[top];
        }
    }

    private sealed class Tile
    {
        internal readonly int X,Y,W,H,R,G,B;
        internal readonly double Score;

        internal Tile(IntegralPixels pixels,int x,int y,int w,int h)
        {
            X=x;Y=y;W=w;H=h;
            int r=pixels.Sum(pixels.Red,x,y,w,h), g=pixels.Sum(pixels.Green,x,y,w,h), b=pixels.Sum(pixels.Blue,x,y,w,h);
            long energy=pixels.SumEnergy(x,y,w,h);
            int area=w*h;
            R=(r+area/2)/area;G=(g+area/2)/area;B=(b+area/2)/area;
            Score=area==1?0:Math.Max(0,energy-((double)r*r+(double)g*g+(double)b*b)/area);
        }
    }

    public sealed class Screenshot { public string data { get; set; } }
    public sealed class Video
    {
        public double x { get; set; }
        public double y { get; set; }
        public double w { get; set; }
        public double h { get; set; }
        public double t { get; set; }
        public int ready { get; set; }
        public double vw { get; set; }
        public double vh { get; set; }
        public string clip { get; set; }
        public bool paused { get; set; }
        public bool muted { get; set; }
    }
}
