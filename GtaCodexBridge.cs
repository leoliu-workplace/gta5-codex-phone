using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using GTA;
using GTA.Math;
using GTA.Native;
using iFruitJailbreak;

public sealed partial class GtaCodexBridge : Script
{
    private readonly string Home;
    private readonly string runtime;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private readonly int pid = Process.GetCurrentProcess().Id;
    private string call;
    private string phoneError;
    private int slot = -1;
    private bool phoneAttempted;
    private const string Avatar = "CODXICON";
    private bool avatarRequested;
    private DateTime avatarDeadline;
    private bool avatarLoaded;
    private Process microphone;
    private DateTime voiceReadyDeadline;
    private bool callConnected;
    private DateTime nextHeartbeat;
    private DateTime nextPoll;
    private Vehicle lastSpawned;
    private PendingSpawn spawning;

    public GtaCodexBridge()
    {
        using (var current = Process.GetCurrentProcess())
        {
            string game = Path.GetDirectoryName(current.MainModule.FileName);
            Home = File.ReadAllText(Path.Combine(game, "scripts", "GtaCodexBridge.home")).Trim();
            string media = Path.Combine(game, "scripts", "GtaPhoneMedia.features");
            dashboardWakeEnabled = File.Exists(media) && File.ReadLines(media).Contains("model3") &&
                !File.Exists(Path.Combine(game, "scripts", "GtaModel3Voice.disabled"));
        }
        if (!Path.IsPathRooted(Home) || !File.Exists(Path.Combine(Home, "paths.json")))
            throw new InvalidOperationException("GTA Codex Phone moved. Run setup again from the new folder.");
        runtime = Path.Combine(Home, "runtime");
        Directory.CreateDirectory(Path.Combine(runtime, "requests"));
        Directory.CreateDirectory(Path.Combine(runtime, "results"));
        Tick += OnTick;
        Aborted += Shutdown;
        RestoreReloadReceipt();
    }

    private static double Now()
    {
        return (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
    }

    private void OnTick(object sender, EventArgs args)
    {
        if (Function.Call<bool>(Hash.NETWORK_IS_GAME_IN_PROGRESS))
        {
            if (driftAssistEnabled) SetDriftAssist(false);
            ClearDashboardVoice();
            StopCall();
            return;
        }
        Ped player = Game.Player.Character;
        if (!Function.Call<bool>(Hash.IS_PLAYER_PLAYING, Game.Player.Handle) || player == null || !player.Exists())
        {
            if (driftAssistEnabled) ResetDriftSteering();
            ClearDashboardVoice();
            StopCall();
            return;
        }
        GuardPhoneDuringTrainerInput();
        UpdateContact();
        UpdateDashboardVoice(player);
        UpdateAutopilot(player);
        UpdateDriftAssist(player);
        ApplyTrainerEffects(player);
        ApplyBackgroundEffects(player);
        UpdateMoreTrainerOptions();
        UpdateNpcSeatTask();
        UpdateDanceConfirmation();
        UpdateAutopilotWait();
        UpdateGuardArmory(player);
        DrawTrainerOverlay(player);
        UpdateSceneRestore();
        UpdateDoomEncounter(player);
        UpdateHomelander(player);
        DateTime time = DateTime.UtcNow;
        if (time >= nextHeartbeat)
        {
            nextHeartbeat = time.AddMilliseconds(650);
            Heartbeat();
        }
        if (spawning != null)
            FinishSpawn(player);
        if (pendingTrainerAction != null)
            FinishTrainerAction(player);
        if (time < nextPoll || spawning != null || pendingTrainerAction != null || sceneRestore != null)
            return;
        nextPoll = time.AddMilliseconds(150);
        ReadCommand(player);
    }

    private void UpdateContact()
    {
        if (!phoneAttempted)
        {
            try
            {
                if (!avatarRequested)
                {
                    Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, Avatar, false);
                    avatarRequested = true;
                    avatarDeadline = DateTime.UtcNow.AddSeconds(4);
                }
                if (!Function.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, Avatar))
                {
                    if (DateTime.UtcNow < avatarDeadline)
                        return;
                }
                else
                {
                    var dimension = Function.Call<Vector3>(Hash.GET_TEXTURE_RESOLUTION, Avatar, Avatar);
                    avatarLoaded = Math.Abs(dimension.X - 128) < 0.01 &&
                                   Math.Abs(dimension.Y - 128) < 0.01;
                }
                phoneAttempted = true;
                slot = appContacts.AddContact("Codex", avatarLoaded ? Avatar : ContactIcon.SocialClub);
                if (slot >= 0)
                {
                    appContacts.SetPickupGate(slot, () => VoiceReadyToConnect(null));
                    appIncomingCall.SetAnswerGate(slot, CallbackVoiceReady);
                }
                phoneError = null;
            }
            catch (Exception e)
            {
                phoneAttempted = true;
                phoneError = e.GetType().Name + ": " + e.Message;
            }
        }
        if (slot < 0)
            return;

        try
        {
            appContacts.Update();
            UpdateJobCallback();
            UpdateVoiceCall();
        }
        catch (Exception e)
        {
            phoneError = e.GetType().Name + ": " + e.Message;
            slot = -1;
            StopCall();
        }
    }

    private bool VoiceReadyToConnect(CallbackReport report)
    {
        StopDashboardWake();
        StopDashboardWarm();
        if (dashboardCall) StopCall();
        if (call == null)
            StartCall(report);
        return call != null && incomingCall == (report != null) && microphone != null &&
               !microphone.HasExited && DateTime.UtcNow < voiceReadyDeadline &&
               File.Exists(Path.Combine(runtime, call + ".mic-ready"));
    }

    private void UpdateVoiceCall()
    {
        if (call == null)
            return;
        if (dashboardCall)
        {
            UpdateDashboardCall();
            return;
        }
        bool pickedUp = IsCodexCallConnected();
        bool waiting = incomingCall ? appIncomingCall.IsRinging(slot) : appContacts.IsDialing(slot);
        if (!pickedUp && !waiting)
        {
            StopCall();
            return;
        }
        if (microphone == null || microphone.HasExited || (!callConnected && DateTime.UtcNow >= voiceReadyDeadline))
        {
            bool wasConnected = callConnected;
            EndCodexPhoneCall();
            StopCall();
            GTA.UI.Screen.ShowSubtitle(wasConnected ? "Codex voice ended." : "Codex voice could not connect.");
            return;
        }
        if (pickedUp && !callConnected)
        {
            callConnected = true;
            Heartbeat();
        }
    }

    private void StartCall(CallbackReport report)
    {
        incomingCall = report != null;
        currentCallback = report;
        string warmToken = TakeWarmDashboardVoice(out Process warmWorker);
        call = warmToken ?? Guid.NewGuid().ToString("N");
        callConnected = false;
        voiceReadyDeadline = DateTime.UtcNow.AddSeconds(40);
        microphone = warmWorker;
        Heartbeat();
        if (microphone == null) microphone = LaunchVoiceWorker(call);
    }

    private Process LaunchVoiceWorker(string token)
    {
        try
        {
            var start = new ProcessStartInfo {
                FileName = Path.Combine(Home, "GtaCodexVoice.exe"),
                Arguments = token, WorkingDirectory = Home,
                UseShellExecute = false, CreateNoWindow = true
            };
            start.EnvironmentVariables.Remove("SteamAppId");
            start.EnvironmentVariables.Remove("SteamGameId");
            start.EnvironmentVariables.Remove("SteamOverlayGameId");
            return Process.Start(start);
        }
        catch (Exception e)
        {
            phoneError = e.GetType().Name + ": " + e.Message;
            return null;
        }
    }

    private void StopCall()
    {
        if (call == null)
            return;
        if (dashboardCall)
        {
            dashboardWakeAt = DateTime.UtcNow.AddSeconds(1);
            StopDashboardWake();
        }
        dashboardCall = false;
        string ended = call;
        call = null;
        callConnected = false;
        incomingCall = false;
        currentCallback = null;
        Process finishedWorker = microphone;
        microphone = null;
        EndVoiceWorker(ended, finishedWorker);
        Heartbeat();
    }

    private void EndVoiceWorker(string ended, Process finishedWorker)
    {
        string signal = Path.Combine(runtime, ended + ".ended");
        try { File.WriteAllText(signal, ""); }
        catch (IOException) { }
        if (finishedWorker != null)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (!finishedWorker.WaitForExit(2500))
                        finishedWorker.Kill();
                }
                catch (InvalidOperationException) { }
                finally
                {
                    finishedWorker.Dispose();
                    RemoveCallSignals(ended);
                }
            });
        }
        else
        {
            RemoveCallSignals(ended);
        }
    }

    private void RemoveCallSignals(string token)
    {
        foreach (string suffix in new[] { ".ended", ".mic-ready", ".warm-ready", ".tmp" })
        {
            try { File.Delete(Path.Combine(runtime, token + suffix)); }
            catch (IOException) { }
        }
    }

    private void Heartbeat()
    {
        WriteJson(Path.Combine(runtime, "state.json"), new {
            pid = pid, at = Now(), call = call, call_connected = callConnected,
            voice_pickup_gate = true, phone = slot >= 0, avatar = avatarLoaded,
            phone_error = phoneError, trainer_api = 3,
            trainer_ready = !Game.IsPaused && !Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE),
            autopilot_release_fix = true, background_callback = true, backend_actions = 13,
            bridge_instance = bridgeInstance,
            dashboard_trip = DashboardTripState(),
            dashboard_voice = DashboardVoiceState(),
            dashboard_warm = dashboardWarmToken,
            dashboard_audio = dashboardCall ? dashboardWakeName : null,
            call_source = call == null ? null : dashboardCall ? "dashboard" : "phone",
            drift_assist = new {
                enabled = driftAssistEnabled, active = driftAssistActive, car = driftCarName,
                frames = driftAssistFrames, slip = Math.Round(driftSlip, 1), steering = Math.Round(driftApplied, 3)
            },
            callback_summary = currentCallback == null ? null : currentCallback.summary,
            callback_job = currentCallback == null ? null : currentCallback.id
        });
    }

    private void GuardPhoneDuringTrainerInput()
    {
        if (call == null) return;
        string gate = Path.Combine(runtime, call + ".menu");
        if (!File.Exists(gate) || (DateTime.UtcNow - File.GetLastWriteTimeUtc(gate)).TotalMilliseconds > 750)
            return;
        Game.DisableControlThisFrame(Control.PhoneUp);
        Game.DisableControlThisFrame(Control.PhoneDown);
        Game.DisableControlThisFrame(Control.PhoneLeft);
        Game.DisableControlThisFrame(Control.PhoneRight);
        Game.DisableControlThisFrame(Control.PhoneSelect);
        Game.DisableControlThisFrame(Control.PhoneCancel);
    }

    private bool WriteJson(string path, object value)
    {
        string temporary = path + ".new";
        try
        {
            File.WriteAllText(temporary, json.Serialize(value));
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private void ReadCommand(Ped player)
    {
        string path = Directory.EnumerateFiles(Path.Combine(runtime, "requests"), "*.json")
            .Where(file => Regex.IsMatch(Path.GetFileNameWithoutExtension(file), "^[a-f0-9]{32}$"))
            .OrderBy(File.GetLastWriteTimeUtc).FirstOrDefault();
        if (path == null)
            return;
        string id = Path.GetFileNameWithoutExtension(path);
        try
        {
            string body = File.ReadAllText(path);
            File.Delete(path);
            if (body.Length > 4096)
                return;
            Command req = json.Deserialize<Command>(body);
            if (req == null || req.pid != pid || Math.Abs(Now() - req.at) > 5)
                return;
            if (req.call != null && req.call != call)
            {
                Respond(id, false, "通话已结束。");
                return;
            }
            if (req.call != null && !callConnected)
            {
                Respond(id, false, "语音通话尚未接通。");
                return;
            }
            Dispatch(id, req, player);
        }
        catch (ArgumentException e)
        {
            Respond(id, false, e.Message);
        }
        catch (Exception e)
        {
            Respond(id, false, "游戏没有完成操作：" + e.GetType().Name);
        }
    }

    private void Dispatch(string id, Command req, Ped player)
    {
        switch (req.action)
        {
            case "status":
                Respond(id, true, TrainerStatus(player));
                return;
            case "end":
                Respond(id, true, "通话已结束。");
                if (call != null && slot >= 0)
                {
                    EndCodexPhoneCall();
                    StopCall();
                }
                return;
            case "script_reload":
                ScheduleScriptReload(id);
                return;
            case "script_reload_status":
                Respond(id, true, DescribeReload());
                return;
            case "time":
                if (!req.hour.HasValue || req.hour.Value < 0 || req.hour.Value > 23 ||
                    !req.minute.HasValue || req.minute.Value < 0 || req.minute.Value > 59)
                {
                    Respond(id, false, "时间无效。");
                    return;
                }
                StopBackgroundClock();
                Function.Call(Hash.SET_CLOCK_TIME, req.hour.Value, req.minute.Value, 0);
                Respond(id, true, string.Format("时间已调到 {0:00}:{1:00}。", req.hour.Value, req.minute.Value));
                return;
            case "color":
                Color desired;
                Vehicle car = TrainerCar(player, req);
                if (!GetColor(req.color, out desired))
                    Respond(id, false, "颜色无效。");
                else if (car == null || !car.Exists())
                    Respond(id, false, "请先上车，或让我叫一辆车。");
                else
                {
                    if (req.text == "secondary")
                        car.Mods.CustomSecondaryColor = desired;
                    else
                        car.Mods.CustomPrimaryColor = desired;
                    Respond(id, true, req.text == "secondary" ? "车身副色已更换。" : "车身主色已更换。");
                }
                return;
            case "spawn":
                BeginSpawn(id, req);
                return;
            case "spawn_random":
                req.model = RandomRoadVehicle();
                BeginSpawn(id, req);
                return;
            default:
                TrainerCommand(id, req, player);
                return;
        }
    }

    private static bool GetColor(string hex, out Color color)
    {
        int code;
        if (hex == null || hex.Length != 6 ||
            !int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
        {
            color = Color.Empty;
            return false;
        }
        color = Color.FromArgb(255, code >> 16, (code >> 8) & 255, code & 255);
        return true;
    }

    private void BeginSpawn(string id, Command req)
    {
        Color color = Color.Empty;
        if (req.model == null || !Regex.IsMatch(req.model, "^[a-zA-Z0-9_]{1,48}$") ||
            (req.color != null && !GetColor(req.color, out color)) ||
            (req.plate_text != null && !ValidPlate(req.plate_text)))
        {
            Respond(id, false, "车辆代码、车身颜色或车牌格式无效。");
            return;
        }
        var model = new Model(req.model);
        if (!model.IsInCdImage || !model.IsVehicle)
        {
            Respond(id, false, "没有找到这辆车：" + req.model);
            return;
        }
        PrepareSpawn(id, req, model, color);
    }

    private void PrepareSpawn(string id, Command req, Model model, Color color)
    {
        Function.Call(Hash.REQUEST_MODEL, model.Hash);
        spawning = new PendingSpawn {
            Id = id, Model = model, Color = color, Session = req.call, Request = req,
            Deadline = DateTime.UtcNow.AddSeconds(4)
        };
    }

    private void FinishSpawn(Ped player)
    {
        PendingSpawn task = spawning;
        if (!task.Model.IsLoaded && DateTime.UtcNow < task.Deadline &&
            (task.Session == null || task.Session == call))
            return;

        spawning = null;
        Vehicle car = null;
        try
        {
            if (task.Session != null && task.Session != call)
            {
                Respond(task.Id, false, "通话已结束。");
                return;
            }
            if (!task.Model.IsLoaded || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
            {
                Respond(task.Id, false, "模型暂未加载，或游戏正在播放过场。");
                return;
            }
            Vector3 position = task.StoredPosition ?? (player.Position + player.ForwardVector * 6f + new Vector3(0f, 0f, 0.25f));
            car = Vehicle.Create(task.Model, position, task.StoredHeading ?? player.Heading);
            if (car == null || !car.Exists())
            {
                Respond(task.Id, false, "车辆生成失败。");
                return;
            }
            Function.Call(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, car.Handle, 5f);
            if (task.StoredVehicle != null) RestoreVehiclePreset(car, task.StoredVehicle);
            string customization = ApplySpawnOptions(car, task.Request, task.Color);
            if (task.Request.enabled == true)
                player.SetIntoVehicle(car, VehicleSeat.Driver);
            car.IsPersistent = true;
            if (lastSpawned != null && lastSpawned.Exists())
                lastSpawned.MarkAsNoLongerNeeded();
            lastSpawned = car;
            string message = task.Request.enabled == true ? "已生成 " + car.DisplayName + " 并切换到驾驶座。" : "已把 " + car.DisplayName + " 叫到你前面。";
            Respond(task.Id, true, message + customization, RememberSequenceEntity(car), "car");
        }
        catch (Exception e)
        {
            if (car != null && car.Exists() && car != lastSpawned) car.Delete();
            Respond(task.Id, false, "车辆生成失败：" + e.GetType().Name);
        }
        finally
        {
            task.Model.MarkAsNoLongerNeeded();
        }
    }

    private void Respond(string id, bool ok, string message, string reference = null,
        string referenceKind = null, string phase = null)
    {
        WriteJson(Path.Combine(runtime, "results", id + ".json"), new {
            ok, message, reference, reference_kind = referenceKind, phase
        });
    }

    private void Shutdown(object sender, EventArgs args)
    {
        ClearDashboardVoice();
        if (incomingCall || ringingCallback != null) appIncomingCall.EndCall();
        StopCall();
        if (spawning != null)
            spawning.Model.MarkAsNoLongerNeeded();
        StopAutopilot(false);
        FinishAutopilotWait(false, "脚本已卸载，行程等待已结束。");
        FinishDance(false, "脚本已卸载，跳舞等待已结束。");
        ReleaseTrainerAction();
        ResetTrainerEffects();
        ResetGuardArmory();
        ResetSmallTrainerOptions();
        ResetMoreTrainerOptions();
        ResetBackgroundEffects();
        StopDoomEncounter();
        if (slot >= 0)
        {
            appIncomingCall.SetAnswerGate(slot, null);
            appContacts.SetPickupGate(slot, null);
            appContacts.RemoveContact(slot);
        }
    }

    public sealed class Command
    {
        public string action { get; set; }
        public string target { get; set; }
        public string npc_ref { get; set; }
        public string car_ref { get; set; }
        public string trip_ref { get; set; }
        public string model { get; set; }
        public string color { get; set; }
        public int? hour { get; set; }
        public int? minute { get; set; }
        public string text { get; set; }
        public int? value { get; set; }
        public int? index { get; set; }
        public bool? enabled { get; set; }
        public float? x { get; set; }
        public float? y { get; set; }
        public float? z { get; set; }
        public string plate_text { get; set; }
        public bool? vehicle_god { get; set; }
        public bool? engine_max { get; set; }
        public bool? suspension_max { get; set; }
        public bool? performance_max { get; set; }
        public string call { get; set; }
        public int pid { get; set; }
        public double at { get; set; }
    }

    private sealed class PendingSpawn
    {
        public string Id;
        public Model Model;
        public Color Color;
        public string Session;
        public Command Request;
        public DateTime Deadline;
        public VehiclePreset StoredVehicle;
        public Vector3? StoredPosition;
        public float? StoredHeading;
    }
}
