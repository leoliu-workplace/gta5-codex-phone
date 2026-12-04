using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

internal static class GtaCodexVoice
{
    private static readonly string Home = AppDomain.CurrentDomain.BaseDirectory;
    private static readonly string State = Path.Combine(Home, "runtime", "state.json");
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private static readonly object LogLock = new object();

    private static void Log(string status)
    {
        try
        {
            lock (LogLock)
                File.AppendAllText(Path.Combine(Home, "runtime", "voice-events.log"),
                    DateTime.UtcNow.ToString("O") + " " + status + Environment.NewLine);
        }
        catch (IOException) { }
    }

    private static bool Active(string id)
    {
        if (File.Exists(Path.Combine(Home, "runtime", id + ".ended")))
            return false;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                using (var stream = new FileStream(State, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                {
                    var state = Json.Deserialize<Snapshot>(reader.ReadToEnd());
                    double now = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
                    return state != null && state.call == id && Math.Abs(now - state.at) < 4.5;
                }
            }
            catch (IOException) { Thread.Sleep(20); }
            catch (ArgumentException) { Thread.Sleep(20); }
            catch (InvalidOperationException) { Thread.Sleep(20); }
        }
        return false;
    }

    private static int RunCodexVoice(string id)
    {
        string script = Path.Combine(Home, "live_voice.py");
        if (!File.Exists(script))
            throw new FileNotFoundException("Codex Voice adapter is missing.", script);
        var settings = Json.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Home, "paths.json")));
        if (!settings.TryGetValue("python", out string python) || !Path.IsPathRooted(python) || !File.Exists(python))
            throw new InvalidOperationException("Python environment missing. Run setup again.");
        Log("starting-codex-live");
        using (var voice = new Process())
        {
            voice.StartInfo = new ProcessStartInfo {
                FileName = python, Arguments = (char)34 + script + (char)34 + " " + id,
                WorkingDirectory = Home, UseShellExecute = false, CreateNoWindow = true
            };
            voice.StartInfo.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            voice.Start();
            var stateLost = Stopwatch.StartNew();
            while (!voice.WaitForExit(90))
            {
                if (Active(id))
                {
                    stateLost.Restart();
                    continue;
                }
                bool ended = File.Exists(Path.Combine(Home, "runtime", id + ".ended"));
                if (!ended && stateLost.ElapsedMilliseconds < 2100)
                    continue;
                Log(ended ? "voice-adapter-hangup" : "voice-adapter-call-state-lost");
                if (!voice.WaitForExit(1350)) voice.Kill();
                return 0;
            }
            Log("voice-adapter-exit code=" + voice.ExitCode);
            return voice.ExitCode;
        }
    }

    private static int Main(string[] args)
    {
        if (args.Length != 1 || !Regex.IsMatch(args[0], "^[a-f0-9]{32}$"))
            return 2;

        string id = args[0];
        Log("worker-start");
        try
        {
            var startup = Stopwatch.StartNew();
            while (!Active(id) && startup.ElapsedMilliseconds < 850)
                Thread.Sleep(50);
            if (!Active(id))
                return 2;
            return RunCodexVoice(id);
        }
        catch (Exception error)
        {
            Log("worker-error " + error.GetType().Name + ": " + error.Message);
            return 1;
        }
        finally
        {
            Log("worker-exit");
        }
    }

    public sealed class Snapshot
    {
        public string call { get; set; }
        public double at { get; set; }
    }
}
