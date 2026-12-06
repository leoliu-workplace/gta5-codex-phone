using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using iFruitJailbreak;

public sealed partial class GtaDouyinPhone
{
    private static readonly int Model3Highland = new Model("24model3").Hash;
    // The screen face spans x +/- .171 and z .104-.320 in 24model3_hi.yft (material 112).
    private static readonly Vector3 DashTopLeft = new Vector3(-.1725f, .6456f, .3205f);
    private static readonly Vector3 DashTopRight = new Vector3(.1725f, .6456f, .3205f);
    private static readonly Vector3 DashBottomLeft = new Vector3(-.1725f, .5832f, .1030f);
    private static readonly Vector3 DashBottomRight = new Vector3(.1725f, .5832f, .1030f);
    private static readonly float DashboardAspect = (DashTopRight - DashTopLeft).Length() /
                                                   (DashBottomLeft - DashTopLeft).Length();
    private enum DashboardPage { Off, CarPlay, Driving }

    private Vehicle dashboardCar;
    private int dashboardAutoCar;
    private DashboardPage dashboardPage;
    private Keys dashboardShortcutHeld;
    private bool seatShortcutHeld, pendingSeatCycle;
    private static readonly VehicleSeat[] Model3PassengerSeats =
        { VehicleSeat.Passenger, VehicleSeat.LeftRear, VehicleSeat.RightRear };
    private DashboardPage pendingDashboardPage;
    private DashboardDrivingView drivingView;
    private NativePhoneTexture dashboardTexture;
    private bool dashboardTextureReady;
    private DateTime nextDrivingFrame, nextDrivingLog;
    private int drivingSequence;
    private DashboardLiveScene liveScene;
    private bool pendingLiveScene, liveSceneEnabled;
    private DateTime nextLiveSceneAttempt, liveSceneRequestedAt, liveSceneStartedAt;
    private bool liveScenePrimed;
    private int liveSceneFirstSequence;
    private DateTime startupAttachUntil;
    private long previousPresentCount;
    private int previousLiveFrames;
    private DateTime previousDrivingLog;

    private static Vehicle Model3DashboardVehicle()
    {
        Ped player = Game.Player.Character;
        if (player == null || !player.Exists() || !player.IsAlive) return null;
        Vehicle car = player.CurrentVehicle;
        return car != null && car.Exists() && car.Model.Hash == Model3Highland ? car : null;
    }

    private void ToggleDashboard(DashboardPage page)
    {
        bool phoneMedia = app?.IsOpen == true || carPlayApp?.IsOpen == true;
        if (Game.IsPaused || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) ||
            (!phoneMedia && !appIncomingCall.CanStartCall())) return;
        if (dashboardPage == page)
        {
            CloseDashboard();
            return;
        }
        Vehicle car = Model3DashboardVehicle();
        if (car == null) return;
        CloseDashboard();
        dashboardCar = car;
        dashboardPage = page;
        if (page == DashboardPage.CarPlay)
        {
            OpenCarPlay(dashboard: true);
            Log("Model 3 dashboard CarPlay enabled");
        }
        else
        {
            dashboardTexture = NativePhoneTexture.Open(Log, false, dashboardMaterial: true);
            drivingView = new DashboardDrivingView();
            drivingSequence = 0;
            nextDrivingFrame = nextDrivingLog = DateTime.MinValue;
            previousDrivingLog = DateTime.MinValue;
            Log("Model 3 dashboard driving view enabled");
            EnableLiveScene(DateTime.UtcNow, automatic: true);
        }
    }

    private void CloseDashboard()
    {
        StopDashboardFocus();
        if (overheadCamera != null) StopOverheadCamera();
        else StopRealityControls();
        liveSceneEnabled = pendingLiveScene = false;
        liveSceneRequestedAt = DateTime.MinValue;
        if (dashboardPage == DashboardPage.Off) return;
        if (dashboardPage == DashboardPage.CarPlay) CloseCarPlay(dashboard: true);
        else
        {
            RetireTexture(dashboardTexture, retiredDashboardTextures);
            dashboardTexture = null;
            dashboardTextureReady = false;
            drivingView?.Dispose();
            drivingView = null;
        }
        DisposeModel3Material();
        lastRealityImage = null;
        previewOnDashboard = false;
        Log("Model 3 dashboard closed page=" + dashboardPage);
        dashboardPage = DashboardPage.Off;
        dashboardCar = null;
    }

    private void DashboardCarPlayInput(object sender, KeyEventArgs args)
    {
        if (!model3Enabled) return;
        if (!carPlayEnabled && args.Modifiers == Keys.Control && args.KeyCode == Keys.F7) return;
        if (args.KeyCode == Keys.J && args.Modifiers == (Keys.Control | Keys.Shift))
        {
            if (!seatShortcutHeld)
            {
                seatShortcutHeld = true;
                pendingSeatCycle = Model3DashboardVehicle() != null;
            }
            return;
        }
        if (dashboardPage == DashboardPage.Driving && QueueRealityInput(args)) return;
        if (args.Modifiers == Keys.Control && (args.KeyCode == Keys.F6 || args.KeyCode == Keys.F7 || args.KeyCode == Keys.F8 || args.KeyCode == Keys.F10 || args.KeyCode == Keys.F12))
        {
            if (dashboardShortcutHeld != args.KeyCode)
            {
                dashboardShortcutHeld = args.KeyCode;
                if (args.KeyCode == Keys.F6) pendingLiveScene = true;
                else if (args.KeyCode == Keys.F10) pendingOverheadCamera = true;
                else if (args.KeyCode == Keys.F12) pendingDashboardFocus = true;
                else pendingDashboardPage = args.KeyCode == Keys.F7 ? DashboardPage.CarPlay : DashboardPage.Driving;
            }
            return;
        }
        if (dashboardPage != DashboardPage.CarPlay || dashboardCarPlay.Status != "live" || Game.IsPaused ||
            args.Modifiers != Keys.Control || dashboardCar.Speed > 1f) return;
        switch (args.KeyCode)
        {
            case Keys.Up: CarPlayKey(dashboardCarPlay, "ArrowUp"); break;
            case Keys.Down: CarPlayKey(dashboardCarPlay, "ArrowDown"); break;
            case Keys.Left: CarPlayKey(dashboardCarPlay, "ArrowLeft"); break;
            case Keys.Right: CarPlayKey(dashboardCarPlay, "ArrowRight"); break;
            case Keys.Enter: CarPlayKey(dashboardCarPlay, "Enter"); break;
            case Keys.Back: CarPlayKey(dashboardCarPlay, "Escape"); break;
            case Keys.Home: CarPlayKey(dashboardCarPlay, "Home"); break;
        }
    }

    private void DashboardShortcutReleased(object sender, KeyEventArgs args)
    {
        if (args.KeyCode == Keys.J) seatShortcutHeld = false;
        if (args.KeyCode == dashboardShortcutHeld) dashboardShortcutHeld = Keys.None;
        if (args.KeyCode == realityKeyHeld) realityKeyHeld = Keys.None;
    }

    private void CycleModel3PassengerSeat(Vehicle car)
    {
        if (Game.IsPaused || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) ||
            Function.Call<bool>(Hash.NETWORK_IS_SESSION_ACTIVE)) return;
        if (ParkingOperationActive || parkingHandoff != null)
        {
            GTA.UI.Screen.ShowSubtitle("泊车结束后可以换座", 2200);
            return;
        }

        Ped player = Game.Player.Character;
        Ped driver = car.GetPedOnSeat(VehicleSeat.Driver);
        int driverHandle = driver?.Handle ?? 0;
        int current = Array.FindIndex(Model3PassengerSeats, seat => car.GetPedOnSeat(seat) == player);
        if (current < 0 && (driver != player || car.Speed > .6f))
        {
            GTA.UI.Screen.ShowSubtitle("驾驶时请停车后再换到乘客座", 2500);
            return;
        }

        float speed = car.Speed * 3.6f;
        for (int step = 1; step <= Model3PassengerSeats.Length; step++)
        {
            int index = (current + step) % Model3PassengerSeats.Length;
            if (index == current) break;
            VehicleSeat target = Model3PassengerSeats[index];
            if ((int)target >= car.PassengerCapacity ||
                !Function.Call<bool>(Hash.IS_VEHICLE_SEAT_FREE, car.Handle, (int)target, true)) continue;

            player.SetIntoVehicle(car, target);
            if (car.GetPedOnSeat(target) != player)
            {
                GTA.UI.Screen.ShowSubtitle("换座未完成", 2200);
                return;
            }

            string label = target == VehicleSeat.Passenger ? "副驾" : target == VehicleSeat.LeftRear ? "左后座" : "右后座";
            GTA.UI.Screen.ShowSubtitle("Model 3 · " + label, 1800);
            Log(FormattableString.Invariant($"Model 3 passenger seat from={current} to={(int)target} kmh={speed:F1} driverBefore={driverHandle} driverAfter={car.GetPedOnSeat(VehicleSeat.Driver)?.Handle ?? 0}"));
            return;
        }
        GTA.UI.Screen.ShowSubtitle("其他乘客座已经有人", 2200);
    }

    private bool UpdateDashboard()
    {
        if (parkingHandoff != null) RestoreParkingDriver();
        if (pendingDashboardPage != DashboardPage.Off)
        {
            DashboardPage requested = pendingDashboardPage;
            pendingDashboardPage = DashboardPage.Off;
            ToggleDashboard(requested);
        }
        Vehicle currentCar = Model3DashboardVehicle();
        if (pendingSeatCycle)
        {
            pendingSeatCycle = false;
            if (currentCar != null) CycleModel3PassengerSeat(currentCar);
        }
        if (currentCar == null) dashboardAutoCar = 0;
        else if (currentCar.Handle != dashboardAutoCar)
        {
            if (dashboardPage == DashboardPage.Off) ToggleDashboard(DashboardPage.Driving);
            if (dashboardCar == currentCar) dashboardAutoCar = currentCar.Handle;
        }
        if (pendingOverheadCamera && dashboardPage != DashboardPage.Driving && currentCar != null &&
            app?.IsOpen != true && carPlayApp?.IsOpen != true)
        {
            ToggleDashboard(DashboardPage.Driving);
            pendingOverheadCamera = dashboardPage == DashboardPage.Driving;
        }
        if (dashboardPage == DashboardPage.Off)
        {
            pendingOverheadCamera = pendingDashboardFocus = pendingLiveScene = false;
            return false;
        }
        if (currentCar != dashboardCar ||
            Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
        {
            CloseDashboard();
            return false;
        }
        if (Game.IsPaused) return true;

        var now = DateTime.UtcNow;
        if (pendingLiveScene)
        {
            pendingLiveScene = false;
            if (dashboardPage == DashboardPage.Driving && overheadCamera == null) ToggleLiveScene(now);
        }
        if (pendingOverheadCamera)
        {
            pendingOverheadCamera = false;
            if (dashboardFocus != null) StopDashboardFocus();
            ToggleOverheadCamera(currentCar, now);
        }
        if (pendingDashboardFocus)
        {
            pendingDashboardFocus = false;
            ToggleDashboardFocus(currentCar, now);
        }
        WatchDashboardFocus(currentCar, now);
        if (UpdateOverheadCamera(currentCar, now))
        {
            UpdateLiveScene(now, standby: true);
            return true;
        }
        if (dashboardPage == DashboardPage.Driving)
            UpdateRealityControls(currentCar, now);
        if (dashboardPage == DashboardPage.Driving)
        {
            UpdateLiveScene(now, standby: !WantsDashboardLive);
            UpdateDrivingView(now);
            return true;
        }
        PumpCarPlay(dashboardCarPlay, now);
        return true;
    }

    private bool WantsDashboardLive => realityParking || liveSceneEnabled && !realityChoosing;

    private void UpdateDrivingView(DateTime now)
    {
        if (dashboardTexture == null || now < nextDrivingFrame) return;
        nextDrivingFrame = now.AddMilliseconds(WantsDashboardLive && liveScenePrimed ? 25 : 65);
        try
        {
            if (!dashboardTextureReady && retiredDashboardTextures.Count == 0) dashboardTextureReady = dashboardTexture.Attach();
            if (!dashboardTextureReady || dashboardTexture.UploadFailed) return;
            if (liveSceneRequestedAt != DateTime.MinValue && liveSceneFirstSequence > 0 &&
                (dashboardTexture.Displayed?.Sequence ?? 0) >= liveSceneFirstSequence)
            {
                Log($"Model 3 independent first frame uploaded switchMs={(now - liveSceneRequestedAt).TotalMilliseconds:F0}");
                liveSceneRequestedAt = DateTime.MinValue;
            }
            bool live = WantsDashboardLive && liveScene != null;
            bool preview = !live && ShowRealityPreview(dashboardCar);
            bool submittedLive = false;
            if (live)
            {
                NativePhoneTexture.Frame frame = liveScene.Receive(dashboardTexture, drivingSequence + 1, dashboardCar.Handle);
                if (frame != null)
                {
                    drivingSequence++;
                    dashboardTexture.Submit(frame);
                    submittedLive = true;
                    if (liveSceneRequestedAt != DateTime.MinValue && liveSceneFirstSequence == 0)
                        liveSceneFirstSequence = frame.Sequence;
                }
            }
            if (!submittedLive && !(live && liveScene.IsFresh) && (!preview || !previewOnDashboard))
            {
                drivingSequence++;
                int hour = preview ? Function.Call<int>(Hash.GET_CLOCK_HOURS) : 12;
                dashboardTexture.Submit(realityParking
                    ? drivingView.RenderParkingDashboard(dashboardCar, drivingSequence, now, parkingBay, parkingSelecting,
                          ParkingOperationActive, now < parkingFeedbackUntil ? parkingFeedback : null,
                          ParkingOperationActive ? null : parkingCandidates)
                    : preview ? FitModel3Texture(drivingView.RenderRealityPreview(lastRealityImage, drivingSequence),
                          sourceSize: NativePhoneTexture.DashboardSize, liftShadows: hour < 6 || hour >= 19)
                    : drivingView.Render(dashboardCar, drivingSequence, now, realityZoom,
                                         realityChoosing ? realityAimPoint : null, realityDestination.HasValue,
                                         now < realityMessageUntil ? realityMessage : null));
            }
            previewOnDashboard = preview;
            if (now >= nextDrivingLog)
            {
                double elapsed = (now - previousDrivingLog).TotalSeconds;
                long present = dashboardTexture.PresentCount;
                int liveFrames = liveScene?.Received ?? 0;
                string perf = elapsed > 0 && elapsed < 10 && present >= previousPresentCount
                    ? $" gameFps={(present - previousPresentCount) / elapsed:F1}" : "";
                if (live && liveScene.IsFresh)
                    Log($"Model 3 live screen kmh={dashboardCar.Speed * 3.6f:F0} traffic={liveScene.Traffic} models={liveScene.Models} route={liveScene.RoutePoints} noseAligned={liveScene.NoseAligned} turn={liveScene.Turn} view={(realityParking ? "parking" : "drive")} ageMs={liveScene.AgeMs:F0} sceneFps={Math.Max(0, liveFrames - previousLiveFrames) / Math.Min(10, elapsed):F1}" + perf);
                else Log("Model 3 telemetry " + drivingView.Summary + (live ? " liveScene=waiting" : "") + perf);
                previousPresentCount = present;
                previousLiveFrames = liveFrames;
                previousDrivingLog = now;
                nextDrivingLog = now.AddSeconds(5);
            }
        }
        catch (InvalidOperationException error)
        {
            Log("Model 3 driving view failed " + error.Message);
            CloseDashboard();
        }
    }

    private void UpdateLiveScene(DateTime now, bool standby)
    {
        if (liveScene == null) return;
        if (liveScene.HasExited)
        {
            liveScene.Dispose();
            liveScene = null;
            if (!EnsureLiveScene(now)) return;
        }
        GetOverheadTargets(dashboardCar, out Vector3 eye, out Vector3 target);
        bool parking = realityParking && !standby;
        if (parking) GetParkingCameraTargets(dashboardCar, out eye, out target);
        var stage = ParkingOperationActive ? Model3SceneProtocol.Park.Moving :
            parkingSelecting ? Model3SceneProtocol.Park.Select :
            now < parkingFeedbackUntil ? parkingResult : Model3SceneProtocol.Park.Observe;
        string notice = !parking ? drivingView.LiveDriveNotice(now) :
            now < parkingFeedbackUntil && parkingFeedback != null ? parkingFeedback :
            parkingSelecting && parkingBay?.Available == false ? parkingBay.Issue : null;
        liveScene.Send(dashboardCar, drivingView, eye, target, parking ? 59f : DashboardLiveFov, now,
            standby, liveScenePrimed, parking, parkingBay, stage, parkingManeuver, notice,
            parking && !ParkingOperationActive ? parkingCandidates : null,
            ActiveDashboardVoice(dashboardCar, now));
        MarkLiveSceneReady(now, dashboardCar.Handle);
    }

    private float DashboardLiveFov => RealityZoomFields[realityZoom] - 3f;

    private void KeepLiveSceneWarm()
    {
        var now = DateTime.UtcNow;
        if (liveScene != null && liveScene.HasExited)
        {
            liveScene.Dispose();
            liveScene = null;
            liveScenePrimed = false;
        }
        if (!EnsureLiveScene(now) || dashboardPage == DashboardPage.Driving || Game.IsPaused) return;
        var player = Game.Player.Character;
        if (player == null || !player.Exists() || !player.IsAlive || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE)) return;
        GetOverheadTargets(player.Position, player.Heading, out Vector3 eye, out Vector3 target);
        liveScene.Send(null, null, eye, target, DashboardLiveFov, now, standby: true, primed: liveScenePrimed);
        MarkLiveSceneReady(now, 0);
    }

    private void MarkLiveSceneReady(DateTime now, int vehicleHandle)
    {
        if (!liveScenePrimed && liveScene.HasFreshFrame(now, vehicleHandle))
        {
            liveScenePrimed = true;
            Log($"Model 3 independent prewarm ready vehicle={vehicleHandle} elapsedMs={(now - liveSceneStartedAt).TotalMilliseconds:F0}");
        }
    }

    private void ToggleLiveScene(DateTime now)
    {
        if (liveSceneEnabled)
        {
            liveSceneEnabled = false;
            liveSceneRequestedAt = DateTime.MinValue;
            Log("Model 3 independent scene disabled");
            GTA.UI.Screen.ShowSubtitle("已切回实时导航", 2500);
            return;
        }

        if (Function.Call<bool>(Hash.NETWORK_IS_SESSION_ACTIVE) || realityParking) return;
        EnableLiveScene(now, automatic: false);
    }

    private void EnableLiveScene(DateTime now, bool automatic)
    {
        bool available = EnsureLiveScene(now);
        liveSceneEnabled = true;
        liveSceneRequestedAt = now;
        liveSceneFirstSequence = 0;
        nextDrivingFrame = DateTime.MinValue;
        lastRealityImage = null;
        bool warm = available && liveScene.HasFreshFrame(now, dashboardCar.Handle);
        Log($"Model 3 independent scene enabled automatic={automatic} warm={warm}");
        if (!automatic && !warm) GTA.UI.Screen.ShowSubtitle("高空实景正在预热，先显示实时导航", 3200);
    }

    private bool EnsureLiveScene(DateTime now)
    {
        if (liveScene != null) return true;
        if (now < nextLiveSceneAttempt) return false;
        try
        {
            using (var game = Process.GetCurrentProcess())
            {
                liveScene = DashboardLiveScene.TryAttachStartup(game.Id);
                string root = Path.GetDirectoryName(game.MainModule.FileName);
                if (liveScene == null)
                {
                    if (startupAttachUntil == DateTime.MinValue && File.Exists(Path.Combine(root, "GtaModel3Prewarm.asi")) &&
                        Array.Exists(Environment.GetCommandLineArgs(), arg => string.Equals(arg, "-scofflineonly", StringComparison.OrdinalIgnoreCase)))
                        startupAttachUntil = now.AddSeconds(4);
                    if (now < startupAttachUntil) return false;
                    string path = Path.Combine(root, "scripts", "GtaModel3LiveMap.path");
                    if (!File.Exists(path))
                    {
                        nextLiveSceneAttempt = now.AddSeconds(30);
                        return false;
                    }
                    string executable = File.ReadAllText(path).Trim();
                    string log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GtaDouyinPhone", "live-map.log");
                    liveScene = new DashboardLiveScene(root, executable, log);
                    Log("Model 3 independent prewarm started by story mode");
                }
                else Log("Model 3 attached to launch-time renderer");
            }
            liveSceneStartedAt = now;
            liveScenePrimed = false;
            return true;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException || error is System.ComponentModel.Win32Exception)
        {
            nextLiveSceneAttempt = now.AddSeconds(20);
            Log("Model 3 independent scene could not start: " + error.Message);
            return false;
        }
    }

    private void StopLiveScene(bool stopSharedWorker = false)
    {
        pendingLiveScene = liveSceneEnabled = false;
        liveScenePrimed = false;
        liveSceneRequestedAt = DateTime.MinValue;
        liveScene?.Dispose(stopSharedWorker);
        liveScene = null;
    }


    private static Vector3 DashboardPoint(Vehicle car, float u, float v, bool textured)
    {
        Vector3 top = DashTopLeft + (DashTopRight - DashTopLeft) * u;
        Vector3 bottom = DashBottomLeft + (DashBottomRight - DashBottomLeft) * u;
        Vector3 point = top + (bottom - top) * v;
        if (textured) point.Y -= .0008f;
        return car.GetOffsetPosition(point);
    }

}
