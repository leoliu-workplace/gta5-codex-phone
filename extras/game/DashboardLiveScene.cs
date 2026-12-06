using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Threading;
using GTA;
using GTA.Math;
using GTA.Native;

internal sealed class DashboardLiveScene : IDisposable
{
    private const int SourceBytes = Model3SceneProtocol.StateBytes - 4;
    private readonly MemoryMappedFile stateMap, frameMap;
    private readonly MemoryMappedViewAccessor stateView, frameView;
    private readonly byte[] state = new byte[SourceBytes];
    private readonly byte[] header = new byte[Model3SceneProtocol.FrameHeader - 4];
    private readonly BinaryWriter writer;
    private readonly Process worker;
    private readonly bool ownsWorker;
    private int stateSequence, frameSequence;
    private long lastFrameTicks;
    private DateTime nextState;
    private DateTime previousCamera;
    private Vector3 filteredEye, filteredTarget;
    private float filteredFov;
    private float mainFps;
    private bool wasStandby;
    private DateTime nextLightCheck, pendingLightSince;
    private int lightFlags, pendingLightFlags;
    private int cameraVehicle;
    private int displayedVehicle;
    private Model3SceneProtocol.ViewMode cameraView, displayedView;
    private float previousHeading;
    internal Model3SceneProtocol.Turn Turn { get; private set; }
    internal bool NoseAligned { get; private set; }

    internal int Received { get; private set; }
    internal int Traffic { get; private set; }
    internal int Models { get; private set; }
    internal int RoutePoints { get; private set; }
    internal double AgeMs => lastFrameTicks == 0 ? -1d : (DateTime.UtcNow.Ticks - lastFrameTicks) / (double)TimeSpan.TicksPerMillisecond;
    internal bool HasExited => worker.HasExited;
    internal bool IsFresh => displayedVehicle == cameraVehicle && displayedView == cameraView && AgeMs >= 0d && AgeMs <= 650d;
    internal bool HasFreshFrame(DateTime now, int vehicleHandle)
    {
        int sequence = frameView.ReadInt32(0);
        if (sequence == 0 || (sequence & 1) != 0) return false;
        Thread.MemoryBarrier();
        long ticks = frameView.ReadInt64(8);
        int frameVehicle = frameView.ReadInt32(Model3SceneProtocol.FrameOwnerOffset);
        Thread.MemoryBarrier();
        return sequence == frameView.ReadInt32(0) && ticks > 0 && frameVehicle == vehicleHandle &&
            now.Ticks - ticks <= TimeSpan.FromMilliseconds(650).Ticks;
    }

    internal DashboardLiveScene(string gameDirectory, string executable, string logPath)
    {
        string key = @"Local\GtaModel3_" + Guid.NewGuid().ToString("N");
        stateMap = MemoryMappedFile.CreateNew(key + "_state", Model3SceneProtocol.StateBytes);
        try
        {
            frameMap = MemoryMappedFile.CreateNew(key + "_frame", Model3SceneProtocol.FrameMapBytes);
            stateView = stateMap.CreateViewAccessor();
            frameView = frameMap.CreateViewAccessor();
            writer = new BinaryWriter(new MemoryStream(state, writable: true));
            var launch = new ProcessStartInfo(executable, "--dashboard-live \"" + gameDirectory + "\" \"" + key + "\" \"" + logPath + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(executable)
            };
            launch.EnvironmentVariables.Remove("SteamAppId");
            launch.EnvironmentVariables.Remove("SteamGameId");
            launch.EnvironmentVariables.Remove("SteamOverlayGameId");
            worker = Process.Start(launch) ?? throw new IOException("独立渲染器启动失败");
            ownsWorker = true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private DashboardLiveScene(string key)
    {
        try
        {
            stateMap = MemoryMappedFile.OpenExisting(key + "_state");
            frameMap = MemoryMappedFile.OpenExisting(key + "_frame");
            stateView = stateMap.CreateViewAccessor();
            frameView = frameMap.CreateViewAccessor();
            int workerId = frameView.ReadInt32(Model3SceneProtocol.FrameWorkerOffset);
            if (workerId <= 0) throw new IOException("后台渲染器正在启动");
            worker = Process.GetProcessById(workerId);
            stateSequence = stateView.ReadInt32(0) & ~1;
            writer = new BinaryWriter(new MemoryStream(state, writable: true));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static DashboardLiveScene TryAttachStartup(int gamePid)
    {
        try { return new DashboardLiveScene(Model3SceneProtocol.StartupKey(gamePid)); }
        catch (Exception error) when (error is IOException || error is InvalidOperationException || error is ArgumentException)
        { return null; }
    }

    internal void Send(Vehicle car, DashboardDrivingView view, Vector3 eye, Vector3 target, float fov, DateTime now, bool standby, bool primed,
        bool parking = false, DashboardParkingBay bay = null,
        Model3SceneProtocol.Park park = Model3SceneProtocol.Park.Observe,
        Model3SceneProtocol.Maneuver maneuver = Model3SceneProtocol.Maneuver.Forward, string notice = null,
        System.Collections.Generic.IReadOnlyList<DashboardParkingBay> candidates = null,
        Model3SceneProtocol.VoicePhase voicePhase = Model3SceneProtocol.VoicePhase.Idle)
    {
        int vehicleHandle = car?.Handle ?? 0;
        bool changedVehicle = vehicleHandle != cameraVehicle;
        var mode = parking ? Model3SceneProtocol.ViewMode.Parking : Model3SceneProtocol.ViewMode.Road;
        bool changedMode = mode != cameraView;
        if (now < nextState && standby == wasStandby && !changedVehicle && !changedMode) return;
        wasStandby = standby;
        cameraVehicle = vehicleHandle;
        cameraView = mode;
        nextState = now.AddMilliseconds(standby ? (primed ? 250 : 100) : 56);
        Vector3 origin = car?.Position ?? target;
        Vector3 eyeOffset = eye - origin, targetOffset = target - origin;
        float heading = car?.Heading ?? 0f;
        float delta = Math.Abs((heading - previousHeading + 540f) % 360f - 180f);
        var elapsed = now - previousCamera;
        float blend = changedVehicle || changedMode || delta > 48f ? 1f :
            delta > 4f ? (float)(1d - Math.Exp(-Math.Max(0d, elapsed.TotalMilliseconds) / 52d)) :
            GtaDouyinPhone.OverheadCameraBlend(eyeOffset - filteredEye, elapsed);
        previousCamera = now;
        previousHeading = heading;
        filteredEye += (eyeOffset - filteredEye) * blend;
        filteredTarget += (targetOffset - filteredTarget) * blend;
        filteredFov += (fov - filteredFov) * blend;
        float frameTime = Function.Call<float>(Hash.GET_FRAME_TIME);
        if (frameTime > .004f && frameTime < .2f) mainFps += (1f / frameTime - mainFps) * .1f;
        var route = car == null || parking || standby ? null : view.LiveRoute(car, now);
        Vehicle[] nearby = car == null || standby ? Array.Empty<Vehicle>() : view.SampleLiveTraffic(car, now);
        int points = Math.Min(route?.Count ?? 0, Model3SceneProtocol.MaxRoutePoints);
        int count = Math.Min(nearby.Length, Model3SceneProtocol.MaxVehicles - 1);
        writer.BaseStream.Position = 0;
        writer.Write(car == null ? 0 : count + 1);
        writer.Write(points);
        writer.Write(Function.Call<int>(Hash.GET_CLOCK_HOURS) + Function.Call<int>(Hash.GET_CLOCK_MINUTES) / 60f);
        writer.Write(now.Ticks);
        writer.Write(car == null ? 0f : car.Speed * 3.6f);
        writer.Write(car?.Heading ?? 0f);
        Write(origin);
        Write(origin + filteredEye);
        Write(origin + filteredTarget);
        writer.Write(filteredFov);
        writer.Write(car == null ? 0 : car.Mods.IsPrimaryColorCustom ? car.Mods.CustomPrimaryColor.ToArgb() : (int)car.Mods.PrimaryColor);
        writer.Write(Function.Call<uint>(Hash.GET_PREV_WEATHER_TYPE_HASH_NAME));
        writer.Write(mainFps);
        writer.Write(standby ? 1 : 0);
        writer.Write((int)voicePhase);
        writer.BaseStream.Position = Model3SceneProtocol.Vehicles - 4;
        if (car != null) Write(car);
        for (int i = 0; i < count; i++) Write(nearby[i]);
        writer.BaseStream.Position = Model3SceneProtocol.Route - 4;
        for (int i = 0; i < points; i++) { Write(route[i].Start); Write(route[i].End); }
        writer.BaseStream.Position = Model3SceneProtocol.Display - 4;
        writer.Write((int)mode);
        writer.Write((int)park);
        writer.Write((int)maneuver);
        int flags = (bay != null ? 1 : 0) | (bay?.Available == true ? 2 : 0) |
            (points > 0 && view.OverheadLeadAligned ? 4 : 0) | (standby ? 8 : 0);
        UpdateVehicleLights(car, now, changedVehicle);
        writer.Write(flags | lightFlags);
        Write(bay?.Center ?? Vector3.Zero);
        writer.Write(bay?.Heading ?? 0f);
        writer.Write(bay?.HalfWidth ?? 0f);
        writer.Write(bay?.HalfLength ?? 0f);
        if (car != null && !standby) view.WriteLiveInstruments(writer, car, now, parking);
        else DashboardDrivingView.WriteEmptyLiveInstruments(writer);
        WriteLabel(writer, notice);
        writer.BaseStream.Position = Model3SceneProtocol.ParkingCandidates - 4;
        int bayCount = Math.Min(candidates?.Count ?? 0, Model3SceneProtocol.MaxParkingCandidates);
        writer.Write(bayCount);
        int selected = -1;
        for (int i = 0; i < bayCount; i++)
            if (candidates[i] == bay) selected = i;
        writer.Write(selected);
        for (int i = 0; i < bayCount; i++)
        {
            var suggestion = candidates[i];
            Write(suggestion.Center);
            writer.Write(suggestion.Heading);
            writer.Write(suggestion.HalfWidth);
            writer.Write(suggestion.HalfLength);
            writer.Write((int)suggestion.Kind);
        }
        Model3SceneProtocol.Write(stateView, ref stateSequence, 4, state);
    }

    private void UpdateVehicleLights(Vehicle car, DateTime now, bool changedVehicle)
    {
        if (changedVehicle)
        {
            lightFlags = pendingLightFlags = 0;
            pendingLightSince = DateTime.MinValue;
            nextLightCheck = DateTime.MinValue;
        }
        if (car == null || now < nextLightCheck) return;
        nextLightCheck = now.AddMilliseconds(140);
        using (var headlights = new OutputArgument())
        using (var highBeams = new OutputArgument())
        {
            if (!Function.Call<bool>(Hash.GET_VEHICLE_LIGHTS_STATE, car.Handle, headlights, highBeams))
            {
                pendingLightSince = DateTime.MinValue;
                return;
            }
            int observed = (headlights.GetResult<int>() != 0 ? Model3SceneProtocol.HeadLightsOn : 0) |
                           (highBeams.GetResult<int>() != 0 ? Model3SceneProtocol.HighBeamsOn : 0);
            if (changedVehicle) lightFlags = observed;
            if (pendingLightSince == DateTime.MinValue || observed != pendingLightFlags)
            {
                pendingLightFlags = observed;
                pendingLightSince = now;
            }
            // Auto lights and brief beam flashes can change between samples.
            if (now - pendingLightSince >= TimeSpan.FromMilliseconds(900)) lightFlags = pendingLightFlags;
        }
    }

    internal DashboardParkingHint[] ReadParkingHints(int vehicle)
    {
        int sequence = frameView.ReadInt32(0);
        if (sequence == 0 || (sequence & 1) != 0) return null;
        Thread.MemoryBarrier();
        if (frameView.ReadInt32(Model3SceneProtocol.FrameOwnerOffset) != vehicle ||
            frameView.ReadInt32(Model3SceneProtocol.FrameModeOffset) != (int)Model3SceneProtocol.ViewMode.Parking) return null;
        long timestamp = frameView.ReadInt64(8);
        if (DateTime.UtcNow.Ticks - timestamp > TimeSpan.FromMilliseconds(650).Ticks) return null;

        int count = frameView.ReadInt32(Model3SceneProtocol.FrameParkingHints);
        if (count < 0 || count > Model3SceneProtocol.MaxParkingHints) return null;
        var hints = new DashboardParkingHint[count];
        for (int i = 0; i < count; i++)
        {
            int at = Model3SceneProtocol.FrameParkingHints + 4 + i * Model3SceneProtocol.ParkingHintStride;
            hints[i] = new DashboardParkingHint(
                new Vector3(frameView.ReadSingle(at), frameView.ReadSingle(at + 4), frameView.ReadSingle(at + 8)),
                frameView.ReadSingle(at + 12));
        }
        Thread.MemoryBarrier();
        return frameView.ReadInt32(0) == sequence ? hints : null;
    }

    internal static void WriteLabel(BinaryWriter writer, string label)
    {
        string value = label ?? "";
        writer.Write(value.Length > 24 ? value.Substring(0, 24) : value);
    }

    private void Write(Vehicle car)
    {
        writer.Write(car.Handle);
        writer.Write(car.Model.Hash);
        Write(car.Position);
        Quaternion q = car.Quaternion;
        writer.Write(q.X); writer.Write(q.Y); writer.Write(q.Z); writer.Write(q.W);
        writer.Write(car.Heading);
        writer.Write(car.Speed);
    }

    private void Write(Vector3 v)
    {
        writer.Write(v.X); writer.Write(v.Y); writer.Write(v.Z);
    }

    internal NativePhoneTexture.Frame Receive(NativePhoneTexture texture, int displaySequence, int vehicleHandle)
    {
        int sequence = frameView.ReadInt32(0);
        if (sequence == frameSequence || (sequence & 1) != 0) return null;
        Thread.MemoryBarrier();
        frameView.ReadArray(4, header, 0, header.Length);
        long ticks = BitConverter.ToInt64(header, 4);
        if (ticks <= 0 || BitConverter.ToInt32(header, Model3SceneProtocol.FrameOwnerOffset - 4) != vehicleHandle ||
            DateTime.UtcNow.Ticks - ticks > TimeSpan.FromMilliseconds(650).Ticks) return null;
        var mode = (Model3SceneProtocol.ViewMode)frameView.ReadInt32(Model3SceneProtocol.FrameModeOffset);
        if (mode != cameraView) return null;
        var turn = (Model3SceneProtocol.Turn)frameView.ReadInt32(Model3SceneProtocol.FrameTurnOffset);
        int flags = frameView.ReadInt32(Model3SceneProtocol.FrameFlagsOffset);
        if ((flags & 8) != 0) return null;
        bool aligned = (flags & 4) != 0;
        byte[] pixels = texture.AcquireDashboardPixels();
        frameView.ReadArray(Model3SceneProtocol.FrameHeader, pixels, 0, pixels.Length);
        Thread.MemoryBarrier();
        if (frameView.ReadInt32(0) != sequence) return null;
        frameSequence = sequence;
        lastFrameTicks = ticks;
        displayedVehicle = vehicleHandle;
        displayedView = mode;
        Turn = turn;
        NoseAligned = aligned;
        Traffic = BitConverter.ToInt32(header, 12);
        Models = BitConverter.ToInt32(header, 16);
        RoutePoints = BitConverter.ToInt32(header, 20);
        Received++;
        return new NativePhoneTexture.Frame(pixels, displaySequence, Model3SceneProtocol.Width, Model3SceneProtocol.Height);
    }

    public void Dispose() => Dispose(stopSharedWorker: false);

    internal void Dispose(bool stopSharedWorker)
    {
        if (worker != null)
        {
            try { if ((ownsWorker || stopSharedWorker) && !worker.HasExited) worker.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            worker.Dispose();
        }
        writer?.Dispose();
        frameView?.Dispose(); stateView?.Dispose();
        frameMap?.Dispose(); stateMap?.Dispose();
    }
}

internal sealed partial class DashboardDrivingView
{
    internal System.Collections.Generic.List<RouteSegment> LiveRoute(Vehicle car, DateTime now)
    {
        Vector3 position = car.Position;
        UpdateNavigation(car, position, now, maximumRouteDistance: 152);
        return GetOverheadRouteSegments(position, RouteNose(car), RouteForward(car.Heading));
    }

    internal void WriteLiveInstruments(BinaryWriter writer, Vehicle car, DateTime now, bool parking)
    {
        if (parking && now >= nextParkingRanges)
        {
            nextParkingRanges = now.AddMilliseconds(200);
            ScanParkingRanges(car);
        }
        if (!parking && now >= nextRealityHud)
        {
            nextRealityHud = now.AddMilliseconds(350);
            UpdateRealityHud(car, now);
        }

        Model3SceneProtocol.Drive mode = navigationMode == "starting" ? Model3SceneProtocol.Drive.Starting :
            RealityAssistActive ? Model3SceneProtocol.Drive.Assisted :
            navigationMode == "handoff" ? Model3SceneProtocol.Drive.Handoff : Model3SceneProtocol.Drive.Manual;
        writer.Write((int)mode);
        writer.Write(parking || !navigationGoal.HasValue || realityTurnPoint is Vector3 corner &&
            RealityForward(corner, car.Position, RouteForward(car.Heading)) < 0f ? 0 : (int)liveTurn);
        writer.Write(realityTurnMetres);
        writer.Write(!parking && navigationGoal.HasValue ? realityRouteMetres : 0);
        writer.Write(Math.Max(1, (int)Math.Ceiling(realityRouteMetres * .06 / realityEstimateSpeed)));
        writer.Write(parkingFront);
        writer.Write(parkingRear);
        var bounds = car.Model.Dimensions;
        writer.Write(bounds.Item1.Y);
        writer.Write(bounds.Item2.Y);
        writer.Write(bounds.Item1.Z);
        writer.Write(bounds.Item2.X * .78f);
        DashboardLiveScene.WriteLabel(writer, parking ? "" : realityStreet);
        DashboardLiveScene.WriteLabel(writer, parking || !navigationGoal.HasValue ? "" : realityNextStreet);
        DashboardLiveScene.WriteLabel(writer, parking || !navigationGoal.HasValue ? "" : realityDestinationStreet);
    }

    internal static void WriteEmptyLiveInstruments(BinaryWriter writer)
    {
        for (int i = 0; i < 11; i++) writer.Write(0);
        for (int i = 0; i < 3; i++) writer.Write("");
    }

    internal Vehicle[] SampleLiveTraffic(Vehicle car, DateTime now)
    {
        Vector3 center = car.Position;
        if (now >= nextTraffic)
        {
            nextTraffic = now.AddMilliseconds(car.Speed > 4f ? 180 : 290);
            traffic = World.GetNearbyVehicles(center, 80f)
                .Where(vehicle => vehicle.Handle != car.Handle && Math.Abs(vehicle.Position.Z - center.Z) < 8f)
                .OrderBy(vehicle => FlatDistanceSquared(vehicle.Position, center))
                .Take(Model3SceneProtocol.MaxVehicles - 1).ToArray();
        }
        return traffic.Where(vehicle => vehicle.Exists()).ToArray();
    }
}
