
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using GTA;
using GTA.Native;

public sealed partial class GtaDouyinPhone
{
    private Process feedProcess;
    private string feedSession, feedMessage;
    private bool liveFeed;
    private DateTime nextFeedRead, nextFeedRenderReport;
    private int lastFeedFrame = -1;
    private InputArgument[][] feedFrame;
    private NativePhoneTexture videoTexture;
    private readonly List<NativePhoneTexture> retiredTextures = new List<NativePhoneTexture>();
    private readonly List<NativePhoneTexture> retiredDashboardTextures = new List<NativePhoneTexture>();
    private DateTime textureDeadline;
    private bool textureReady, textureProbe;
    private int lastTextureFrame = -1;
    private DateTime loadingStartedAt, videoRevealAt, videoFadeAt;
    // The game's phone Scaleform renders at layer 4; use the next layer on the same native target.
    private const int PhoneMediaDrawOrder = 5;
    private const float PhoneAspect = .70f;
    private const int SplashSequence = -1;
    private const double LoadingFadeMs = 140;
    private const double PlaybackFadeMs = 210;

    private void OpenFeed()
    {
        GetSurface();
        using (var game = Process.GetCurrentProcess())
        {
            string root = Path.GetDirectoryName(game.MainModule.FileName);
            string helper = Path.Combine(root,"scripts","DouyinPhone","DouyinFeedHost.exe");
            if (!File.Exists(helper))
            {
                app.Menu.Header = "推荐页组件未安装";
                app.Menu.Refresh();
                return;
            }

            textureProbe = File.Exists(Path.Combine(folder,"texture-probe"));
            videoTexture = NativePhoneTexture.Open(Log,textureProbe);
            textureDeadline = DateTime.UtcNow.AddSeconds(8);

            string id = Guid.NewGuid().ToString("N");
            feedSession = Path.Combine(folder,"feed-"+id);
            try
            {
                Directory.CreateDirectory(feedSession);
                feedProcess = Process.Start(new ProcessStartInfo(helper,game.Id+" "+id)
                {
                    UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(helper)
                });
            }
            catch (Exception error)
            {
                Log("feed startup failed " + error.GetType().Name);
                app.Menu.Header = "推荐页启动失败";
                app.Menu.Refresh();
                videoTexture?.Dispose();
                videoTexture = null;
                return;
            }
        }

        liveFeed = true;
        app.Menu.Clear();
        app.Menu.Header = "";
        app.Menu.AddItem("");
        feedMessage = "loading";
        nextFeedRead = DateTime.MinValue;
        nextFeedRenderReport = DateTime.MinValue;
        ResetFeedTransition();
        Log("native recommendation opened directly from phone app");
    }

    private void CloseFeed()
    {
        if (!liveFeed) return;
        try { File.WriteAllText(Path.Combine(feedSession,"stop"),"stop"); }
        catch (IOException) { }
        feedProcess?.Dispose();
        feedProcess = null;
        RetireVideoTexture();
        textureProbe = false;
        lastTextureFrame = -1;
        feedFrame = null;
        lastFeedFrame = -1;
        liveFeed = false;
        InitializeMenu();
        Log("native recommendation closed");
    }

    private void RetireVideoTexture()
    {
        if (videoTexture == null) return;
        RetireTexture(videoTexture, retiredTextures);
        videoTexture = null;
        textureReady = false;
    }

    private static void RetireTexture(NativePhoneTexture texture, List<NativePhoneTexture> retired)
    {
        if (texture == null) return;
        texture.BeginClose();
        retired.Add(texture);
    }

    private void ReleaseRetiredTextures()
    {
        retiredTextures.RemoveAll(texture => texture.CloseAfterPresent());
        retiredDashboardTextures.RemoveAll(texture => texture.CloseAfterPresent());
    }

    private void AbortVideoTexture()
    {
        foreach (var texture in retiredTextures) texture.Dispose();
        retiredTextures.Clear();
        foreach (var texture in retiredDashboardTextures) texture.Dispose();
        retiredDashboardTextures.Clear();
    }

    private void FeedCommand(string action)
    {
        string targetPath = Path.Combine(feedSession,"control.txt");
        string staged = targetPath + ".stage";
        try
        {
            File.WriteAllText(staged,action);
            if (File.Exists(targetPath)) File.Replace(staged,targetPath,null);
            else File.Move(staged,targetPath);
        }
        catch (IOException) { }
    }

    private static bool PhonePressed(Control control)
    {
        return !Game.IsKeyPressed(System.Windows.Forms.Keys.ControlKey) &&
            (Game.IsControlJustPressed(control) ||
             Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED,0,(int)control));
    }

    private void UpdateFeed()
    {
        if (PhonePressed(Control.PhoneDown)) FeedCommand("next");
        if (PhonePressed(Control.PhoneUp)) FeedCommand("previous");
        if (app.Menu.JustSelected()) FeedCommand("refresh");

        var now = DateTime.UtcNow;
        if (now >= nextFeedRead)
        {
            nextFeedRead = now.AddMilliseconds(textureReady ? 40 : 100);
            try
            {
                CheckVideoTexture(now);
                if (videoTexture?.UploadFailed == true)
                {
                    Log("video texture slot changed before first upload; switched to compatible renderer");
                    File.Delete(Path.Combine(feedSession,"texture-ready"));
                    RetireVideoTexture();
                }
                string status = Path.Combine(feedSession,"status.txt");
                string current = feedProcess.HasExited ? "error" :
                    File.Exists(status) ? File.ReadAllText(status).Trim() : "loading";
                if (current != feedMessage)
                {
                    feedMessage = current;
                    app.Menu.Items[0].Text = current == "no-video" ? "视频未载入 · 确认重试" :
                        current == "error" ? "推荐页启动失败" : "";
                    app.Menu.Refresh();
                    if (current == "loading" && textureReady)
                    {
                        feedFrame = null;
                        ResetFeedTransition();
                        SubmitLoadingArtwork();
                    }
                }
                if (current == "ready")
                {
                    if (textureReady) ReadTextureFrame();
                    if (videoTexture?.Displayed == null) ReadFeedFrame();
                }
            }
            catch (IOException) { }
        }

        var currentTexture = videoTexture?.Displayed;
        bool testingTexture = textureProbe && videoTexture != null && videoTexture.IsLoaded();
        bool validVideo = currentTexture != null && currentTexture.Sequence != SplashSequence;
        bool loadingArtwork = currentTexture?.Sequence == SplashSequence && feedMessage != "no-video" && feedMessage != "error";
        if (Game.IsPaused || (!testingTexture && (feedMessage == "no-video" || feedMessage == "error"))) return;
        int main = Function.Call<int>(Hash.GET_DEFAULT_SCRIPT_RENDERTARGET_RENDER_ID);
        if (target < 0 || target == main) return;
        long startedAt = Stopwatch.GetTimestamp();
        Function.Call(Hash.SET_TEXT_RENDER_ID,target);
        try
        {
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER,PhoneMediaDrawOrder);
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_BEHIND_PAUSEMENU,false);
            if (testingTexture)
                DrawLoadingArtwork(512,390,255);
            else if (validVideo)
            {
                if (videoFadeAt == DateTime.MinValue) videoFadeAt = now;
                double progress = Math.Min(1,(now-videoFadeAt).TotalMilliseconds/PlaybackFadeMs);
                int alpha = (int)Math.Round(255*(1-(1-progress)*(1-progress)));
                DrawLoadingBackground();
                DrawPhoneTexture(currentTexture.Width,currentTexture.Height,alpha);
            }
            else if (loadingArtwork)
                DrawLoadingScreen(currentTexture,now);
            else if (feedFrame != null)
            {
                DrawLoadingBackground();
                foreach (var arguments in feedFrame) Function.Call(Hash.DRAW_RECT,arguments);
            }
            else
            {
                DrawLoadingBackground();
                PhoneText("Douyin", .48f, .6f, 248, 243, 249);
                DrawLoadingDots(now, 1);
            }
        }
        finally { Function.Call(Hash.SET_TEXT_RENDER_ID,main); }
        if (DateTime.UtcNow >= nextFeedRenderReport)
        {
            double elapsed = (Stopwatch.GetTimestamp() - startedAt) * 1000.0 / Stopwatch.Frequency;
            string source = testingTexture ? "texture-chart" : validVideo ? "texture=" + currentTexture.Sequence :
                loadingArtwork ? "loading artwork" : feedFrame != null ? "tiles=" + feedFrame.Length + " sequence=" + lastFeedFrame : "loading background";
            Log("recommendation original-aspect draw target=" + target + " " + source +
                " script ms=" + elapsed.ToString("F2",System.Globalization.CultureInfo.InvariantCulture));
            nextFeedRenderReport = DateTime.UtcNow.AddSeconds(10);
        }
    }

    private void ResetFeedTransition()
    {
        loadingStartedAt = DateTime.UtcNow;
        videoRevealAt = videoFadeAt = DateTime.MinValue;
    }

    private void CheckVideoTexture(DateTime now)
    {
        if (videoTexture == null || textureReady || textureProbe || retiredTextures.Count != 0) return;
        try
        {
            if (videoTexture.Attach())
            {
                SubmitLoadingArtwork();
                File.WriteAllText(Path.Combine(feedSession,"texture-ready"),"512");
                textureReady = true;
                return;
            }
            if (now < textureDeadline) return;
            Log("video texture timed out and retained the compatible renderer");
        }
        catch (InvalidOperationException error) { Log(error.Message); }
        videoTexture.Dispose();
        videoTexture = null;
    }

    private void SubmitLoadingArtwork()
    {
        var artwork = LoadPhoneArtwork("DouyinPhone.LoadingArtwork");
        if (artwork != null) videoTexture.Submit(artwork);
    }

    private NativePhoneTexture.Frame LoadPhoneArtwork(string resource)
    {
        try
        {
            string path = Path.Combine(mediaArtwork, resource + ".png");
            using (var asset = File.Exists(path) ? File.OpenRead(path) :
                   typeof(GtaDouyinPhone).Assembly.GetManifestResourceStream(resource))
            {
                if (asset == null) return null;
                using (var image = Image.FromStream(asset))
                using (var bitmap = new Bitmap(NativePhoneTexture.Size,NativePhoneTexture.Size,PixelFormat.Format32bppArgb))
                {
                    using (var painter = Graphics.FromImage(bitmap)) painter.DrawImage(image,0,0,bitmap.Width,bitmap.Height);
                    var pixels = bitmap.LockBits(new Rectangle(0,0,bitmap.Width,bitmap.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                    var bytes = new byte[NativePhoneTexture.ByteCount];
                    int stride = bitmap.Width * 4;
                    try
                    {
                        for (int y=0;y<bitmap.Height;y++)
                            Marshal.Copy(IntPtr.Add(pixels.Scan0,y*pixels.Stride),bytes,y*stride,stride);
                    }
                    finally { bitmap.UnlockBits(pixels); }
                    return new NativePhoneTexture.Frame(bytes,SplashSequence,image.Width,image.Height);
                }
            }
        }
        catch (ArgumentException error) { Log("invalid loading artwork: " + error.GetType().Name); }
        catch (IOException error) { Log("loading artwork unavailable: " + error.GetType().Name); }
        return null;
    }

    private void ReadTextureFrame()
    {
        string path = Path.Combine(feedSession,"texture.bin");
        if (!File.Exists(path)) return;
        using (var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
        using (var reader = new BinaryReader(file))
        {
            if (file.Length != 12 + NativePhoneTexture.ByteCount || reader.ReadUInt32() != NativePhoneTexture.FrameMagic) return;
            int sequence = reader.ReadInt32(), width = reader.ReadUInt16(), height = reader.ReadUInt16();
            if (sequence == lastTextureFrame || width < 1 || height < 1 || width > 8192 || height > 8192) return;
            if (videoTexture.Displayed?.Sequence == SplashSequence)
            {
                var now = DateTime.UtcNow;
                if (videoRevealAt == DateTime.MinValue) videoRevealAt = now.AddMilliseconds(LoadingFadeMs);
                if (now < videoRevealAt) return;
            }
            byte[] pixels = reader.ReadBytes(NativePhoneTexture.ByteCount);
            if (pixels.Length != NativePhoneTexture.ByteCount) return;
            videoTexture.Submit(new NativePhoneTexture.Frame(pixels,sequence,width,height));
            if (lastTextureFrame < 0) Log("first whole video frame submitted " + width + "x" + height);
            lastTextureFrame = sequence;
        }
    }

    private static void DrawLoadingBackground()
    {
        Function.Call(Hash.DRAW_RECT,.5f,.5f,1f,1f,21,16,25,255,false);
    }

    private static void DrawPhoneTexture(int width,int height,int alpha)
    {
        FitPhoneVideo(width,height,out float screenWidth,out float screenHeight);
        Function.Call(Hash.DRAW_SPRITE,NativePhoneTexture.Dictionary,NativePhoneTexture.Sprite,.5f,.5f,
            screenWidth,screenHeight,0f,255,255,255,alpha,false);
    }

    private static void FitPhoneVideo(int width,int height,out float screenWidth,out float screenHeight)
    {
        float relativeAspect = (float)width / height / PhoneAspect;
        screenWidth = Math.Min(1f,relativeAspect);
        screenHeight = Math.Min(1f,1f/relativeAspect);
    }

    private static void DrawLoadingArtwork(int width,int height,int alpha)
    {
        float relativeAspect = (float)width / height / PhoneAspect;
        float cropX = (1f - Math.Min(1f,1f/relativeAspect)) * .5f;
        float cropY = (1f - Math.Min(1f,relativeAspect)) * .5f;
        Function.Call((Hash)0x95812F9B26074726UL,NativePhoneTexture.Dictionary,NativePhoneTexture.Sprite,.5f,.5f,
            1f,1f,cropX,cropY,1f-cropX,1f-cropY,0f,255,255,255,alpha,false);
    }

    private void DrawLoadingScreen(NativePhoneTexture.Frame artwork,DateTime now)
    {
        double strength = videoRevealAt == DateTime.MinValue ? 1 :
            Math.Max(0,Math.Min(1,(videoRevealAt-now).TotalMilliseconds/LoadingFadeMs));
        if (strength < 1) DrawLoadingBackground();
        DrawLoadingArtwork(artwork.Width,artwork.Height,(int)Math.Round(255*strength));

        DrawLoadingDots(now, strength);
    }

    private void DrawLoadingDots(DateTime now, double strength)
    {
        const float centerY = 200f/288;
        const float stepX = 12f/(288*PhoneAspect);
        Function.Call(Hash.DRAW_RECT,.5f,centerY,.18f,.038f,21,16,25,255,false);
        double time = (now-loadingStartedAt).TotalSeconds;
        for (int dot=0;dot<3;dot++)
        {
            double pulse = .5+.5*Math.Sin(time*5-dot*1.12);
            float size = (float)(.010+.005*pulse);
            int alpha = (int)Math.Round((62+156*pulse)*strength);
            float x = .5f+(dot-1)*stepX;
            Function.Call(Hash.DRAW_RECT,x,centerY,size/PhoneAspect,size*.55f,229,219,239,alpha,false);
            Function.Call(Hash.DRAW_RECT,x,centerY,size*.55f/PhoneAspect,size,229,219,239,alpha,false);
        }
    }

    private void ReadFeedFrame()
    {
        string path=Path.Combine(feedSession,"frame.bin");
        if (!File.Exists(path)) return;
        using (var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
        using (var reader=new BinaryReader(file))
        {
            if (file.Length<12 || reader.ReadUInt32()!=0x31465644u) return;
            int sequence=reader.ReadInt32(), width=reader.ReadByte(), height=reader.ReadByte(), count=reader.ReadUInt16();
            if (sequence==lastFeedFrame || width<1||height<1||count<1||count>1536||file.Length!=12+count*7) return;
            FitPhoneVideo(width,height,out float screenWidth,out float screenHeight);
            float sx=screenWidth/width, sy=screenHeight/height;
            var rectangles = new List<InputArgument[]>(count);
            for (int i=0;i<count;i++)
            {
                int x=reader.ReadByte(), y=reader.ReadByte(), w=reader.ReadByte(), h=reader.ReadByte();
                int red=reader.ReadByte(), green=reader.ReadByte(), blue=reader.ReadByte();
                if (w == 0 || h == 0 || x+w > width || y+h > height) return;
                float left = Math.Max(0,(1f-screenWidth)*.5f+x*sx), right = Math.Min(1,(1f-screenWidth)*.5f+(x+w)*sx);
                float top = Math.Max(0,(1f-screenHeight)*.5f+y*sy), bottom = Math.Min(1,(1f-screenHeight)*.5f+(y+h)*sy);
                if (left >= right || top >= bottom) continue;
                rectangles.Add(new InputArgument[] { (left+right)*.5f,(top+bottom)*.5f,
                    right-left,bottom-top,red,green,blue,255,false });
            }
            if (lastFeedFrame<0) Log("first recommendation frame received " + width + "x" + height + " tiles=" + count);
            lastFeedFrame=sequence;
            feedFrame=rectangles.ToArray();
        }
    }
}
