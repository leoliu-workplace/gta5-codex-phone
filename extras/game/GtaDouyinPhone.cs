
using System;
using System.Diagnostics;
using System.IO;
using GTA;
using GTA.Native;
using iFruitJailbreak;

public sealed partial class GtaDouyinPhone : Script
{
    private readonly bool douyinEnabled, carPlayEnabled, model3Enabled;
    private readonly string mediaArtwork;
    private readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GtaDouyinPhone");
    private PhoneApp app;
    private DateTime retryAt, gridCheckAt;
    private int target = -1;

    public GtaDouyinPhone()
    {
        Directory.CreateDirectory(folder);
        var features = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string gameRoot;
        using (var process = Process.GetCurrentProcess()) gameRoot = Path.GetDirectoryName(process.MainModule.FileName);
        var config = Path.Combine(gameRoot, "scripts", "GtaPhoneMedia.features");
        mediaArtwork = Path.Combine(gameRoot, "scripts", "GtaPhoneMediaArtwork");
        if (File.Exists(config)) features.UnionWith(File.ReadAllLines(config));
        douyinEnabled = features.Contains("douyin");
        carPlayEnabled = features.Contains("carplay");
        model3Enabled = features.Contains("model3");
        Tick += UpdatePhone;
        KeyDown += CarPlayShortcuts;
        KeyDown += DashboardCarPlayInput;
        KeyUp += DashboardShortcutReleased;
        Aborted += (sender, args) =>
        {
            CloseDashboard();
            StopLiveScene();
            CloseCarPlay();
            CloseFeed();
            AbortVideoTexture();
            if (app != null) appHome.Remove(app);
            if (carPlayApp != null) appHome.Remove(carPlayApp);
        };
        Log("GTA phone media loaded");
    }

    private void UpdatePhone(object sender, EventArgs args)
    {
        ReleaseRetiredTextures();
        if (Function.Call<bool>(Hash.NETWORK_IS_SESSION_ACTIVE))
        {
            CloseDashboard();
            StopLiveScene(stopSharedWorker: true);
            CloseCarPlay();
            CloseFeed();
            return;
        }
        if (model3Enabled) KeepLiveSceneWarm();
        bool canRegister = !Game.IsPaused &&
            Game.Player.Character != null && Game.Player.Character.Exists() &&
            !Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) && appHome.Supported;
        if (douyinEnabled && app == null && canRegister && DateTime.UtcNow >= retryAt)
        {
            retryAt = DateTime.UtcNow.AddSeconds(3);
            app = appHome.RegisterApp("抖音", PhoneIcon.SightSeer);
            if (app != null)
            {
                InitializeMenu();
                Log("native video player entry registered slot=" + app.Slot);
            }
        }

        if (app != null && app.Position < 0 && DateTime.UtcNow >= gridCheckAt)
        {
            gridCheckAt = DateTime.UtcNow.AddSeconds(1);
            app.MayReplaceGameApp = appHome.DescribeGrid(1).Contains("=app10");
        }

        if (carPlayEnabled && canRegister) RegisterCarPlay();
        appHome.Update();
        if (model3Enabled)
        {
            UpdateDashboard();
            DrawDashboardVoice();
        }

        if (carPlayApp?.IsOpen == true)
        {
            CloseFeed();
            UpdateCarPlay();
            return;
        }
        CloseCarPlay();

        if (app?.IsOpen != true)
        {
            CloseFeed();
            return;
        }

        if (app.JustOpened())
        {
            OpenFeed();
            return;
        }

        if (liveFeed)
        {
            UpdateFeed();
            return;
        }

        if (app.Menu.JustSelected()) OpenFeed();
    }



    private void InitializeMenu()
    {
        app.Menu.Clear();
        app.Menu.Header = "";
        app.Menu.AddItem("");
    }

    private void GetSurface()
    {
        using (var result = new OutputArgument())
        {
            Function.Call(Hash.GET_MOBILE_PHONE_RENDER_ID, result);
            target = result.GetResult<int>();
        }
        Log("native phone surface=" + target + " default=" + Function.Call<int>(Hash.GET_DEFAULT_SCRIPT_RENDERTARGET_RENDER_ID));
    }

    private void Log(string value)
    {
        try
        {
            File.AppendAllText(Path.Combine(folder, "phone.log"),
                DateTime.Now.ToString("HH:mm:ss.fff") + " " + value + Environment.NewLine);
        }
        catch (IOException) { }
    }

}
