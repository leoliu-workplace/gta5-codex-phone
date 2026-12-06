using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using GTA;
using GTA.Native;
using iFruitJailbreak;

public sealed partial class GtaCodexBridge
{
    private Process dashboardWake, dashboardWarmWorker;
    private string dashboardWarmToken;
    private DateTime nextDashboardWarm;
    private bool dashboardWarmReady;
    private string dashboardWakeName;
    private EventWaitHandle dashboardWakeStop, dashboardWakeTrigger;
    private int dashboardVoiceCar;
    private bool dashboardCall;
    private DateTime dashboardWakeAt, dashboardFaultUntil;
    private string dashboardPython;
    private bool dashboardWakeEnabled;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    private bool OwnsForeground()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint foregroundPid);
        return foregroundPid == (uint)pid;
    }

    private void UpdateDashboardVoice(Ped player)
    {
        if (!dashboardWakeEnabled) return;
        Vehicle car = player.CurrentVehicle;
        int eligibleCar = car != null && car.Exists() && car.Model.Hash == DashboardModel3 &&
            player.IsAlive && !Game.IsPaused && OwnsForeground() &&
            !Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) ? car.Handle : 0;
        if (eligibleCar != dashboardVoiceCar)
        {
            ClearDashboardVoice();
            if (dashboardCall) StopCall();
            dashboardVoiceCar = eligibleCar;
            dashboardFaultUntil = DateTime.MinValue;
        }
        if (eligibleCar == 0 || slot < 0 || call != null ||
            !appIncomingCall.CanStartCall() || appContacts.IsDialing(slot))
        {
            if (!dashboardCall) StopDashboardWake();
            StopDashboardWarm();
            return;
        }

        var now = DateTime.UtcNow;
        UpdateDashboardWarm(now);
        if (dashboardWake != null)
        {
            if (!dashboardWake.HasExited)
            {
                if (dashboardWakeTrigger.WaitOne(0))
                {
                    dashboardCall = true;
                    dashboardFaultUntil = DateTime.MinValue;
                    DashboardVoiceLog("wake-detected");
                    StartCall(null);
                }
                return;
            }
            int code = dashboardWake.ExitCode;
            StopDashboardWake();
            dashboardWakeAt = now.AddSeconds(10);
            DashboardVoiceLog("wake-listener-exit code=" + code.ToString(CultureInfo.InvariantCulture));
        }
        if (now < dashboardWakeAt) return;
        try
        {
            if (dashboardPython == null)
            {
                var setup = json.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Home, "paths.json")));
                dashboardPython = setup["python"];
            }
            string listener = Path.Combine(Home, "dashboard_wake.py");
            if (!File.Exists(listener) || !File.Exists(dashboardPython))
                throw new FileNotFoundException("Dashboard voice listener is unavailable.");
            dashboardWakeName = @"Local\GtaCodexWake." + Guid.NewGuid().ToString("N");
            dashboardWakeStop = new EventWaitHandle(false, EventResetMode.ManualReset, dashboardWakeName);
            dashboardWakeTrigger = new EventWaitHandle(false, EventResetMode.AutoReset, dashboardWakeName + ".triggered");
            var start = new ProcessStartInfo {
                FileName = dashboardPython, WorkingDirectory = Home,
                Arguments = "\"" + listener + "\" " + pid.ToString(CultureInfo.InvariantCulture) + " " + dashboardWakeName,
                UseShellExecute = false, CreateNoWindow = true
            };
            start.EnvironmentVariables.Remove("SteamAppId");
            start.EnvironmentVariables.Remove("SteamGameId");
            start.EnvironmentVariables.Remove("SteamOverlayGameId");
            dashboardWake = Process.Start(start) ?? throw new IOException("Dashboard wake process did not start.");
        }
        catch (Exception error) when (error is IOException || error is InvalidOperationException ||
                                      error is System.ComponentModel.Win32Exception || error is KeyNotFoundException)
        {
            StopDashboardWake();
            dashboardWakeAt = now.AddSeconds(12);
            DashboardVoiceLog("wake-listener-failed " + error.GetType().Name);
        }
    }

    private void UpdateDashboardWarm(DateTime now)
    {
        if (dashboardWarmWorker != null)
        {
            if (!dashboardWarmWorker.HasExited)
            {
                dashboardWarmReady = File.Exists(Path.Combine(runtime, dashboardWarmToken + ".warm-ready"));
                return;
            }
            StopDashboardWarm();
            nextDashboardWarm = now.AddSeconds(15);
        }
        if (now < nextDashboardWarm) return;
        dashboardWarmToken = Guid.NewGuid().ToString("N");
        Heartbeat();
        dashboardWarmWorker = LaunchVoiceWorker(dashboardWarmToken);
        if (dashboardWarmWorker == null)
        {
            StopDashboardWarm();
            nextDashboardWarm = now.AddSeconds(15);
        }
    }

    private string TakeWarmDashboardVoice(out Process worker)
    {
        worker = null;
        if (!dashboardCall || dashboardWarmWorker == null || dashboardWarmWorker.HasExited)
        {
            StopDashboardWarm();
            return null;
        }
        string token = dashboardWarmToken;
        worker = dashboardWarmWorker;
        dashboardWarmToken = null;
        dashboardWarmWorker = null;
        bool ready = dashboardWarmReady;
        dashboardWarmReady = false;
        DashboardVoiceLog(ready ? "preconnected-worker-reused" : "preconnect-in-progress-reused");
        return token;
    }

    private void StopDashboardWarm()
    {
        if (dashboardWarmToken == null) return;
        string oldToken = dashboardWarmToken;
        Process oldWorker = dashboardWarmWorker;
        dashboardWarmToken = null;
        dashboardWarmWorker = null;
        dashboardWarmReady = false;
        EndVoiceWorker(oldToken, oldWorker);
    }

    private void ClearDashboardVoice()
    {
        StopDashboardWake();
        StopDashboardWarm();
        dashboardVoiceCar = 0;
        nextDashboardWarm = DateTime.MinValue;
    }

    private void UpdateDashboardCall()
    {
        if (dashboardWake == null || dashboardWake.HasExited || microphone == null || microphone.HasExited ||
            (!callConnected && DateTime.UtcNow >= voiceReadyDeadline))
        {
            bool normal = microphone != null && microphone.HasExited && microphone.ExitCode == 0 && callConnected;
            if (!normal) dashboardFaultUntil = DateTime.UtcNow.AddSeconds(4);
            DashboardVoiceLog(normal ? "session-ended" : "session-unavailable");
            StopCall();
            return;
        }
        if (!callConnected && File.Exists(Path.Combine(runtime, call + ".mic-ready")))
        {
            callConnected = true;
            DashboardVoiceLog("session-listening");
            Heartbeat();
        }
    }

    private void StopDashboardWake()
    {
        var process = dashboardWake;
        dashboardWake = null;
        dashboardWakeName = null;
        dashboardWakeTrigger?.Dispose();
        dashboardWakeTrigger = null;
        var signal = dashboardWakeStop;
        dashboardWakeStop = null;
        signal?.Set();
        signal?.Dispose();
        if (process == null) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { if (!process.WaitForExit(1500)) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            finally { process.Dispose(); }
        });
    }

    private object DashboardVoiceState()
    {
        if (dashboardVoiceCar == 0) return null;
        return new {
            car = dashboardVoiceCar,
            preconnected = dashboardWarmReady,
            phase = dashboardCall ? (callConnected ? "listening" : "connecting") :
                    dashboardFaultUntil > DateTime.UtcNow ? "failed" :
                    dashboardWake != null ? "armed" : "idle"
        };
    }

    private void DashboardVoiceLog(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(runtime, "voice-events.log"),
                DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) + " dashboard-voice " + message + Environment.NewLine);
        }
        catch (IOException) { }
    }
}
