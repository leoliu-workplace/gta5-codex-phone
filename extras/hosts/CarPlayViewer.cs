using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal sealed class CarPlayViewer : Form
{
    private const string Origin = "http://localhost:8080";
    private readonly int displayWidth, displayHeight, interfaceScale;
    private static readonly string Profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GtaCarPlayPhone");
    private readonly string session, receiver;
    private readonly Process game;
    private readonly WebView2 viewer = new WebView2();
    private readonly Timer poll = new Timer { Interval = 72 };
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 1600000 };
    private readonly HttpClient http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(1) };
    private CoreWebView2 page;
    private bool busy, navigating, captureFailed;
    private int sequence;
    private string status;

    [STAThread]
    private static void Main(string[] args)
    {
        bool dashboard = args.Length == 4 && args[3] == "dashboard";
        if ((args.Length != 3 && !dashboard) || !int.TryParse(args[0], out int pid) || !Guid.TryParseExact(args[1], "N", out _)) return;
        try
        {
            using (var game = Process.GetProcessById(pid))
            using (var window = new CarPlayViewer(game, args[1], args[2], dashboard))
                Application.Run(window);
        }
        catch (ArgumentException) { }
    }

    protected override bool ShowWithoutActivation => true;
    private bool Finished => IsDisposed || game.HasExited || File.Exists(Path.Combine(session, "stop"));

    private CarPlayViewer(Process game, string id, string receiver, bool dashboard)
    {
        this.game = game;
        this.receiver = receiver;
        displayWidth = dashboard ? 736 : 480;
        displayHeight = dashboard ? 480 : 708;
        interfaceScale = 115;
        session = Path.Combine(Profile, id);
        Directory.CreateDirectory(session);
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(SystemInformation.VirtualScreen.Right + 100, 100, displayWidth, displayHeight);
        Controls.Add(viewer);
        viewer.Dock = DockStyle.Fill;
        Shown += async (s, e) => { poll.Start(); await StartViewer(); };
        poll.Tick += async (s, e) => await ReadFrame();
        FormClosed += (s, e) =>
        {
            poll.Dispose();
            http.Dispose();
            try { Directory.Delete(session, true); } catch (IOException) { }
        };
    }

    private async Task StartViewer()
    {
        try
        {
            Publish("starting");
            var address = await FindReceiver();
            if (Finished) return;
            if (address == null) { Publish("receiver-error"); return; }
            var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling");
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Profile, "WebView2"), options);
            if (Finished) return;
            await viewer.EnsureCoreWebView2Async(environment);
            if (Finished) return;
            navigating = true;
            page = viewer.CoreWebView2;
            page.Settings.AreDevToolsEnabled = false;
            page.Settings.IsStatusBarEnabled = false;
            page.Settings.IsGeneralAutofillEnabled = false;
            page.Settings.IsPasswordAutosaveEnabled = false;
            page.NavigationStarting += (s, e) => e.Cancel = !IsViewerUrl(e.Uri);
            page.NewWindowRequested += (s, e) => e.Handled = true;
            page.NavigationCompleted += (s, e) =>
            {
                captureFailed = !e.IsSuccess;
                navigating = false;
                Publish(e.IsSuccess ? "waiting" : "viewer-error");
            };
            string script = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CarPlayCapture.js"));
            await page.AddScriptToExecuteOnDocumentCreatedAsync(script);
            if (Finished) return;
            page.Navigate(address.AbsoluteUri);
        }
        catch (Exception error)
        {
            if (Finished) return;
            captureFailed = true;
            Log("viewer startup " + error.GetType().Name);
            Publish("viewer-error");
        }
    }

    private async Task<Uri> FindReceiver()
    {
        var info = await ReadStatus();
        if (info == null)
        {
            string launcher = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CarPlayReceiver.ps1");
            if (!File.Exists(launcher) || !File.Exists(Path.Combine(receiver, "windows", "start-playport.ps1"))) return null;
            string shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            string arguments = "-NoProfile -NonInteractive -File \"" + launcher + "\" -Receiver \"" + receiver + "\"";
            var start = new ProcessStartInfo(shell, arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = receiver
            };
            // The receiver stays alive after GTA exits. Steam must not track it as part of GTA.
            start.EnvironmentVariables.Remove("SteamAppId");
            start.EnvironmentVariables.Remove("SteamGameId");
            start.EnvironmentVariables.Remove("SteamOverlayGameId");
            using (var receiverProcess = Process.Start(start))
            {
                for (int attempt = 0; attempt < 120 && !Finished; attempt++)
                {
                    await Task.Delay(250);
                    info = await ReadStatus();
                    if (info != null || (receiverProcess.HasExited && receiverProcess.ExitCode != 78)) break;
                }
            }
        }

        string link = Path.Combine(receiver, "local-state", "browser-url.txt");
        if (info == null || !File.Exists(link)) return null;
        string address = File.ReadAllText(link).Trim();
        if (!IsViewerUrl(address)) return null;
        var uri = new Uri(address);
        bool fitsDisplay = info.display.height > 0 &&
            Math.Abs((double)info.display.width / info.display.height - (double)displayWidth / displayHeight) < .015;
        if (!fitsDisplay && info.viewers == 0)
        {
            var request = json.Serialize(new { width = displayWidth, height = displayHeight, fps = 30, uiScale = interfaceScale, hevc = info.display.hevc });
            try
            {
                using (var content = new StringContent(request, Encoding.UTF8, "application/json"))
                using (var response = await http.PostAsync(Origin + "/api/display" + uri.Query, content))
                    Log(response.IsSuccessStatusCode ? $"receiver display {displayWidth}x{displayHeight} scale={interfaceScale}" : $"receiver kept display (HTTP {(int)response.StatusCode})");
            }
            catch (HttpRequestException) { Log("receiver retained its display"); }
            catch (TaskCanceledException) { Log("display request timed out"); }
        }
        else Log("receiver projection reused");
        return uri;
    }

    private async Task<Status> ReadStatus()
    {
        try
        {
            var result = json.Deserialize<Status>(await http.GetStringAsync(Origin + "/api/status"));
            return result?.display != null && !string.IsNullOrEmpty(result.deviceName) ? result : null;
        }
        catch (HttpRequestException) { return null; }
        catch (TaskCanceledException) { return null; }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static bool IsViewerUrl(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == "http" && uri.Host == "localhost" &&
        uri.Port == 8080 && uri.AbsolutePath == "/" && uri.UserInfo.Length == 0 &&
        uri.Query.StartsWith("?token=", StringComparison.Ordinal);

    private async Task ReadFrame()
    {
        if (Finished) { Close(); return; }
        if (busy || navigating || captureFailed || page == null) return;
        busy = true;
        try
        {
            if (status == "live") await SendInputs();
            if (!File.Exists(Path.Combine(session, "texture-ready"))) return;
            string result = await page.ExecuteScriptAsync("window.gtaCarPlayFrame?.()");
            if (Finished || result == "null" || result == "\"\"") return;
            if (result == "\"waiting\"") { Publish("waiting"); return; }
            var frame = json.Deserialize<Frame>(result);
            if (frame == null || frame.width < 1 || frame.height < 1 || frame.width > 8192 || frame.height > 8192) return;
            byte[] pixels = Convert.FromBase64String(frame.pixels);
            if (pixels.Length != 512 * 512 * 4) return;
            string path = Path.Combine(session, "texture.bin");
            using (var writer = new BinaryWriter(File.Create(path + ".stage")))
            {
                writer.Write(0x58545644u);
                writer.Write(++sequence);
                writer.Write((ushort)frame.width);
                writer.Write((ushort)frame.height);
                writer.Write(pixels);
            }
            Replace(path);
            if (status != "live") Log("live canvas " + frame.width + "x" + frame.height);
            Publish("live");
        }
        catch (IOException) { }
        catch (Exception error)
        {
            if (Finished) return;
            captureFailed = true;
            Log("viewer capture " + error.GetType().Name);
            Publish("viewer-error");
        }
        finally { busy = false; }
    }

    private async Task SendInputs()
    {
        var files = Directory.GetFiles(session, "input-*.txt");
        Array.Sort(files, StringComparer.Ordinal);
        foreach (string input in files)
        {
            if (Finished) return;
            var key = File.ReadAllText(input).Trim();
            File.Delete(input);
            switch (key)
            {
                case "ArrowUp":
                case "ArrowDown":
                case "ArrowLeft":
                case "ArrowRight":
                case "Enter":
                case "Escape":
                case "Home":
                    string sent = await page.ExecuteScriptAsync("window.gtaCarPlayKey?.(" + json.Serialize(key) + ")");
                    Log("input " + key + (sent == "true" ? " handled by PlayPort" : " ignored while disconnected"));
                    break;
            }
        }
    }

    private void Publish(string value)
    {
        if (status == value || Finished) return;
        string path = Path.Combine(session, "status.txt");
        File.WriteAllText(path + ".stage", value);
        Replace(path);
        status = value;
        Log(value);
    }

    private static void Replace(string path)
    {
        if (File.Exists(path)) File.Replace(path + ".stage", path, null);
        else File.Move(path + ".stage", path);
    }

    private static void Log(string message)
    {
        try { File.AppendAllText(Path.Combine(Profile, "viewer.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine); }
        catch (IOException) { }
    }

    public sealed class Status
    {
        public string deviceName { get; set; }
        public bool sessionActive { get; set; }
        public int viewers { get; set; }
        public Display display { get; set; }
    }

    public sealed class Display { public int width { get; set; } public int height { get; set; } public int uiScale { get; set; } public bool hevc { get; set; } }
    public sealed class Frame { public int width { get; set; } public int height { get; set; } public string pixels { get; set; } }
}
