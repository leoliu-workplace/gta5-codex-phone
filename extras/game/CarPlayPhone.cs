using System;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Windows.Forms;
using GTA;
using GTA.Native;
using iFruitJailbreak;

public sealed partial class GtaDouyinPhone
{
    private PhoneApp carPlayApp;
    private readonly CarPlayProjection phoneCarPlay = new CarPlayProjection(dashboard: false);
    private readonly CarPlayProjection dashboardCarPlay = new CarPlayProjection(dashboard: true);

    private sealed class CarPlayProjection
    {
        internal readonly bool Dashboard;
        internal Process Viewer;
        internal string Session, Status;
        internal DateTime Poll, TextureDeadline, LoadingStart;
        internal int Sequence, InputSequence;
        internal NativePhoneTexture Texture;
        internal bool TextureReady;

        internal CarPlayProjection(bool dashboard) { Dashboard = dashboard; }
    }
    private NativePhoneTexture.Frame carPlayArtwork;

    private void RegisterCarPlay()
    {
        if (carPlayApp != null || (douyinEnabled && (app == null || app.Position < 0))) return;
        // The story-mode home menu never uses the reserved SPARE artwork.
        carPlayApp = appHome.RegisterApp("CarPlay", PhoneIcon.Spare, page: 1);
        if (carPlayApp == null) return;
        // Preserve the essential entries and favor an empty cell. The appHome
        // eviction order excludes Contacts, Camera, Messages and custom apps.
        carPlayApp.MayReplaceGameApp = true;
        carPlayApp.Menu.AddItem("");
        Log("CarPlay phone app registered slot=" + carPlayApp.Slot);
    }

    private void OpenCarPlay(bool dashboard = false)
    {
        CloseCarPlay(dashboard);
        if (!dashboard) GetSurface();
        CarPlayProjection projection = dashboard ? dashboardCarPlay : phoneCarPlay;
        projection.Status = "starting";
        projection.Sequence = projection.InputSequence = 0;
        projection.Poll = DateTime.MinValue;
        projection.LoadingStart = DateTime.UtcNow;
        projection.TextureDeadline = projection.LoadingStart.AddSeconds(15);
        using (var game = Process.GetCurrentProcess())
        {
            string root = Path.GetDirectoryName(game.MainModule.FileName);
            string helperFolder = Path.Combine(root, "scripts", "CarPlayPhone");
            string config = Path.Combine(helperFolder, "playport-root.txt");
            string helper = Path.Combine(helperFolder, dashboard ? "CarPlayDashboardHost.exe" : "CarPlayNavigationHost.exe");
            try
            {
                string receiver = File.ReadAllText(config).Trim();
                if (!Directory.Exists(receiver) || !File.Exists(helper) || receiver.Contains("\""))
                {
                    projection.Status = "receiver-error";
                    return;
                }
                string id = Guid.NewGuid().ToString("N");
                projection.Session = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GtaCarPlayPhone", id);
                Directory.CreateDirectory(projection.Session);
                projection.Texture = NativePhoneTexture.Open(Log, false, dashboardMaterial: dashboard);
                if (projection.Texture == null)
                {
                    projection.Status = "texture-error";
                    return;
                }
                projection.Viewer = Process.Start(new ProcessStartInfo(helper, game.Id + " " + id + " \"" + receiver + "\"" + (dashboard ? " dashboard" : ""))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = helperFolder
                });
                Log(dashboard ? "CarPlay viewer opened on dashboard" : "CarPlay viewer opened on phone");
            }
            catch (Exception error)
            {
                Log("CarPlay viewer launch " + error.GetType().Name);
                projection.Status = "receiver-error";
            }
        }
    }

    private void CloseCarPlay(bool dashboard = false)
    {
        CarPlayProjection projection = dashboard ? dashboardCarPlay : phoneCarPlay;
        if (projection.Status == null) return;
        if (projection.Session != null)
        {
            try { File.WriteAllText(Path.Combine(projection.Session, "stop"), "stop"); }
            catch (IOException) { }
        }
        projection.Viewer?.Dispose();
        projection.Viewer = null;
        projection.Session = null;
        projection.Status = null;
        RetireTexture(projection.Texture, projection.Dashboard ? retiredDashboardTextures : retiredTextures);
        projection.Texture = null;
        projection.TextureReady = false;
        if (!dashboard) target = -1;
        Log("CarPlay viewer closed; receiver retained");
    }

    private void UpdateCarPlay()
    {
        CarPlayProjection projection = phoneCarPlay;
        if (carPlayApp.JustOpened() || projection.Status == null) OpenCarPlay();
        if (Game.IsPaused) return;
        var now = DateTime.UtcNow;
        PumpCarPlay(projection, now);
        if (projection.Status == "live")
        {
            if (PhonePressed(GTA.Control.PhoneUp)) CarPlayKey(projection, "ArrowUp");
            else if (PhonePressed(GTA.Control.PhoneDown)) CarPlayKey(projection, "ArrowDown");
            else if (PhonePressed(GTA.Control.PhoneLeft)) CarPlayKey(projection, "ArrowLeft");
            else if (PhonePressed(GTA.Control.PhoneRight)) CarPlayKey(projection, "ArrowRight");
            if (!Game.IsKeyPressed(Keys.ControlKey) && carPlayApp.Menu.JustSelected()) CarPlayKey(projection, "Enter");
        }
        DrawCarPlay(now);
    }

    private void PumpCarPlay(CarPlayProjection projection, DateTime now)
    {
        if (projection.Viewer != null && now >= projection.Poll)
        {
            projection.Poll = now.AddMilliseconds(45);
            try
            {
                if (projection.Viewer.HasExited) projection.Status = "viewer-error";
                else if (projection.Status != "texture-error") UpdateCarPlayTexture(projection, now);
            }
            catch (IOException) { }
            catch (InvalidOperationException error)
            {
                projection.Status = "texture-error";
                Log("CarPlay phone texture " + error.GetType().Name);
            }
        }
    }

    private void CarPlayShortcuts(object sender, KeyEventArgs args)
    {
        CarPlayProjection projection = phoneCarPlay;
        if (carPlayApp?.IsOpen != true || projection.Status != "live" || Game.IsPaused || args.Modifiers != Keys.None) return;
        if (args.KeyCode == Keys.OemOpenBrackets) CarPlayKey(projection, "Escape");
        if (args.KeyCode == Keys.OemCloseBrackets) CarPlayKey(projection, "Home");
    }

    private void UpdateCarPlayTexture(CarPlayProjection projection, DateTime now)
    {
        var retired = projection.Dashboard ? retiredDashboardTextures : retiredTextures;
        if (!projection.TextureReady && retired.Count == 0 && projection.Texture.Attach())
        {
            projection.TextureReady = true;
            ShowCarPlayArtwork(projection);
            File.WriteAllText(Path.Combine(projection.Session, "texture-ready"), "512");
        }
        if ((!projection.TextureReady && now >= projection.TextureDeadline) || projection.Texture.UploadFailed)
        {
            projection.Status = "texture-error";
            Log("CarPlay phone texture unavailable");
            return;
        }
        string statusFile = Path.Combine(projection.Session, "status.txt");
        if (File.Exists(statusFile))
        {
            string next = File.ReadAllText(statusFile).Trim();
            if (projection.Status == "live" && next == "waiting")
            {
                projection.LoadingStart = now;
                if (projection.TextureReady) ShowCarPlayArtwork(projection);
            }
            projection.Status = next;
        }
        if (!projection.TextureReady || projection.Status != "live") return;
        using (var stream = new FileStream(Path.Combine(projection.Session, "texture.bin"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        using (var reader = new BinaryReader(stream))
        {
            if (stream.Length != 12 + NativePhoneTexture.ByteCount || reader.ReadUInt32() != NativePhoneTexture.FrameMagic) return;
            int sequence = reader.ReadInt32();
            if (sequence == projection.Sequence) return;
            int width = reader.ReadUInt16(), height = reader.ReadUInt16();
            if (width < 1 || height < 1 || width > 8192 || height > 8192) return;
            byte[] pixels = reader.ReadBytes(NativePhoneTexture.ByteCount);
            if (pixels.Length != NativePhoneTexture.ByteCount) return;
            var frame = new NativePhoneTexture.Frame(pixels, sequence, width, height);
            projection.Texture.Submit(projection.Dashboard ? FitModel3Texture(frame, letterbox: true) : frame);
            if (projection.Sequence == 0) Log($"CarPlay first frame accepted {width}x{height} surface={(projection.Dashboard ? "dashboard" : "phone")}");
            projection.Sequence = sequence;
        }
    }

    private void ShowCarPlayArtwork(CarPlayProjection projection)
    {
        if (carPlayArtwork == null) carPlayArtwork = LoadPhoneArtwork("CarPlayPhone.LoadingArtwork");
        if (carPlayArtwork != null)
            projection.Texture.Submit(projection.Dashboard ? FitModel3Texture(carPlayArtwork) : carPlayArtwork);
    }

    private void CarPlayKey(CarPlayProjection projection, string key)
    {
        try
        {
            string order = (++projection.InputSequence).ToString("D10", CultureInfo.InvariantCulture);
            string path = Path.Combine(projection.Session, "input-" + order + ".txt");
            string pending = path + ".stage";
            File.WriteAllText(pending, key);
            File.Move(pending, path);
        }
        catch (IOException) { }
    }

    private void DrawCarPlay(DateTime now)
    {
        CarPlayProjection projection = phoneCarPlay;
        int main = Function.Call<int>(Hash.GET_DEFAULT_SCRIPT_RENDERTARGET_RENDER_ID);
        if (target < 0 || target == main) return;
        Function.Call(Hash.SET_TEXT_RENDER_ID, target);
        try
        {
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_ORDER, PhoneMediaDrawOrder);
            Function.Call(Hash.SET_SCRIPT_GFX_DRAW_BEHIND_PAUSEMENU, false);
            Function.Call(Hash.DRAW_RECT, .5f, .5f, 1f, 1f, 13, 20, 19, 255, false);
            var frame = projection.Texture?.Displayed;
            if (projection.Status == "live" && frame?.Sequence > 0)
            {
                float aspect = (float)frame.Width / frame.Height;
                float relative = aspect / .68f;
                float width = Math.Abs(relative - 1) < .025f ? 1f : Math.Min(1f, relative);
                float height = Math.Abs(relative - 1) < .025f ? 1f : Math.Min(1f, 1f / relative);
                Function.Call(Hash.DRAW_SPRITE, NativePhoneTexture.Dictionary, NativePhoneTexture.Sprite,
                    .5f, .5f, width, height, 0f, 255, 255, 255, 255, false);
                return;
            }
            if (frame?.Sequence == SplashSequence)
            {
                const float iconWidth = .27f;
                Function.Call(Hash.DRAW_SPRITE, NativePhoneTexture.Dictionary, NativePhoneTexture.Sprite,
                    .5f, .38f, iconWidth, iconWidth * .68f, 0f, 255, 255, 255, 255, false);
            }
            PhoneText("CarPlay", .50f, .58f, 246, 252, 248);
            string note = projection.Status == "receiver-error" ? "PlayPort unavailable" :
                projection.Status == "viewer-error" ? "Viewer unavailable" :
                projection.Status == "texture-error" ? "Phone display unavailable" : null;
            if (note != null) PhoneText(note, .62f, .30f, 221, 236, 229);
            else
            {
                double elapsed = (now - projection.LoadingStart).TotalSeconds;
                for (int dot = 0; dot < 3; dot++)
                {
                    double pulse = .5 + .5 * Math.Cos(elapsed * 6 - dot * 1.23);
                    int alpha = 65 + (int)(170 * pulse);
                    float size = .010f + (float)pulse * .007f;
                    float x = .5f + (dot - 1) * .046f;
                    Function.Call(Hash.DRAW_RECT, x, .64f, size, size * .68f * .65f, 123, 240, 179, alpha, false);
                    Function.Call(Hash.DRAW_RECT, x, .64f, size * .65f, size * .68f, 123, 240, 179, alpha, false);
                }
            }
        }
        finally { Function.Call(Hash.SET_TEXT_RENDER_ID, main); }
    }

    private static void PhoneText(string text, float y, float scale, int red, int green, int blue)
    {
        Function.Call(Hash.SET_TEXT_FONT, 0);
        Function.Call(Hash.SET_TEXT_SCALE, scale, scale);
        Function.Call(Hash.SET_TEXT_COLOUR, red, green, blue, 255);
        Function.Call(Hash.SET_TEXT_CENTRE, true);
        Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
        Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text);
        Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, .5f, y, 0);
        Function.Call(Hash.SET_TEXT_CENTRE, false);
    }
}
