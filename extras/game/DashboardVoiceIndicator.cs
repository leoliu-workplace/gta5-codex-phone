using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaDouyinPhone
{
    private readonly JavaScriptSerializer dashboardVoiceJson = new JavaScriptSerializer();
    private string dashboardVoiceStatePath;
    private Model3SceneProtocol.VoicePhase dashboardVoicePhase;
    private int dashboardVoiceUiCar;
    private DateTime dashboardVoicePoll, dashboardVoiceObserved;

    private void DrawDashboardVoice()
    {
        Vehicle car = Model3DashboardVehicle();
        if (car == null || Game.IsPaused) return;
        var now = DateTime.UtcNow;
        if (now >= dashboardVoicePoll)
        {
            dashboardVoicePoll = now.AddMilliseconds(175);
            ReadDashboardVoiceState(now);
        }
        // The independent renderer places this in the actual screen texture. A native
        // surface indicator also works on CarPlay and while the map renderer warms up.
        if (dashboardPage == DashboardPage.Driving && WantsDashboardLive && liveScene?.IsFresh == true) return;
        var phase = ActiveDashboardVoice(car, now);
        int red, green, blue;
        switch (phase)
        {
            case Model3SceneProtocol.VoicePhase.Connecting: red = 98; green = 154; blue = 255; break;
            case Model3SceneProtocol.VoicePhase.Listening: red = 108; green = 210; blue = 255; break;
            case Model3SceneProtocol.VoicePhase.Working: red = 146; green = 170; blue = 255; break;
            case Model3SceneProtocol.VoicePhase.Speaking: red = 200; green = 171; blue = 255; break;
            case Model3SceneProtocol.VoicePhase.Error: red = 252; green = 164; blue = 80; break;
            default: return;
        }

        float beat = .5f + .5f * (float)Math.Sin(Game.GameTime /
            (phase == Model3SceneProtocol.VoicePhase.Speaking ? 82f : 205f));
        Vector3 center = DashboardPoint(car, .50f, .904f, true) - car.ForwardVector * .0026f;
        Vector3 right = DashboardPoint(car, 1f, .904f, true) - DashboardPoint(car, 0f, .904f, true);
        Vector3 down = DashboardPoint(car, .50f, 1f, true) - DashboardPoint(car, .50f, 0f, true);
        DrawVoiceDisc(center, right, down, .032f + beat * .005f, red, green, blue, 65);
        DrawVoiceDisc(center - car.ForwardVector * .00025f, right, down, .017f, red, green, blue, 255);
    }

    private Model3SceneProtocol.VoicePhase ActiveDashboardVoice(Vehicle car, DateTime now) =>
        dashboardVoiceUiCar == car.Handle && now - dashboardVoiceObserved < TimeSpan.FromSeconds(1.4)
            ? dashboardVoicePhase : Model3SceneProtocol.VoicePhase.Idle;

    private void ReadDashboardVoiceState(DateTime now)
    {
        try
        {
            if (dashboardVoiceStatePath == null)
                using (var process = Process.GetCurrentProcess())
                {
                    string root = Path.GetDirectoryName(process.MainModule.FileName);
                    string pointer = Path.Combine(root, "scripts", "GtaCodexBridge.home");
                    dashboardVoiceStatePath = Path.Combine(File.ReadAllText(pointer).Trim(), "runtime", "state.json");
                }

            using (var stream = new FileStream(dashboardVoiceStatePath, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                var state = dashboardVoiceJson.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                dashboardVoicePhase = Model3SceneProtocol.VoicePhase.Idle;
                if (state == null || !state.TryGetValue("at", out var heartbeat) ||
                    Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d -
                            Convert.ToDouble(heartbeat, CultureInfo.InvariantCulture)) > 2d ||
                    !state.TryGetValue("dashboard_voice", out var status) ||
                    !(status is Dictionary<string, object> voice)) return;
                string phase = voice["phase"] as string;
                dashboardVoicePhase = phase == "connecting" ? Model3SceneProtocol.VoicePhase.Connecting :
                    phase == "listening" ? Model3SceneProtocol.VoicePhase.Listening :
                    phase == "failed" ? Model3SceneProtocol.VoicePhase.Error : Model3SceneProtocol.VoicePhase.Idle;
                dashboardVoiceUiCar = Convert.ToInt32(voice["car"], CultureInfo.InvariantCulture);
                dashboardVoiceObserved = now;
                if (dashboardVoicePhase == Model3SceneProtocol.VoicePhase.Listening &&
                    state.TryGetValue("call", out object session) && session is string token &&
                    Guid.TryParseExact(token, "N", out _))
                {
                    string statusPath = Path.Combine(Path.GetDirectoryName(dashboardVoiceStatePath), token + ".dashboard-ui");
                    if (File.Exists(statusPath))
                    {
                        using (var statusStream = new FileStream(statusPath, FileMode.Open, FileAccess.Read,
                                   FileShare.ReadWrite | FileShare.Delete))
                        using (var statusReader = new StreamReader(statusStream))
                        {
                            var statusData = dashboardVoiceJson.Deserialize<Dictionary<string, string>>(statusReader.ReadToEnd());
                            if (statusData != null && statusData.TryGetValue("phase", out string stage))
                            {
                                if (stage == "working") dashboardVoicePhase = Model3SceneProtocol.VoicePhase.Working;
                                else if (stage == "speaking") dashboardVoicePhase = Model3SceneProtocol.VoicePhase.Speaking;
                            }
                        }
                    }
                }
            }
        }
        catch (IOException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    private static void DrawVoiceDisc(Vector3 center, Vector3 right, Vector3 down,
                                      float radius, int red, int green, int blue, int alpha)
    {
        const int sides = 12;
        Vector3 old = center + right * radius;
        for (int i = 1; i <= sides; ++i)
        {
            double angle = -i * (2.0 * Math.PI / sides);
            Vector3 point = center + right * (radius * (float)Math.Cos(angle)) +
                            down * (radius * DashboardAspect * (float)Math.Sin(angle));
            Function.Call(Hash.DRAW_POLY, center.X, center.Y, center.Z, old.X, old.Y, old.Z,
                point.X, point.Y, point.Z, red, green, blue, alpha);
            old = point;
        }
    }
}
