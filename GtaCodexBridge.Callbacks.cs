using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GTA;
using GTA.Native;
using iFruitJailbreak;

public sealed partial class GtaCodexBridge
{
    private bool incomingCall;
    private CallbackReport ringingCallback;
    private CallbackReport currentCallback;
    private DateTime nextCallbackCheck;

    private bool IsCodexCallConnected()
    {
        return incomingCall ? appIncomingCall.IsInCall(slot) : appContacts.IsInCall(slot);
    }

    private void EndCodexPhoneCall()
    {
        if (incomingCall) appIncomingCall.EndCall();
        else appContacts.EndCall();
    }

    private bool CallbackVoiceReady()
    {
        return ringingCallback != null && VoiceReadyToConnect(ringingCallback);
    }

    private void UpdateJobCallback()
    {
        appIncomingCall.Update();
        if (ringingCallback != null)
        {
            if (appIncomingCall.JustAnswered(slot) || !appIncomingCall.IsRinging(slot))
                ringingCallback = null;
            return;
        }
        if (call != null || appContacts.IsDialing(slot) || Game.IsPaused || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
            return;
        if (UpdateScriptReload()) return;
        if (DateTime.UtcNow < nextCallbackCheck || !appIncomingCall.CanStartCall()) return;
        nextCallbackCheck = DateTime.UtcNow.AddSeconds(1);
        string folder = Path.Combine(runtime, "callbacks");
        if (!Directory.Exists(folder)) return;
        string path = Directory.EnumerateFiles(folder, "*.json").OrderBy(File.GetLastWriteTimeUtc).FirstOrDefault();
        if (path == null || !Regex.IsMatch(Path.GetFileNameWithoutExtension(path), "^[a-f0-9]{12}$")) return;
        try
        {
            var report = json.Deserialize<CallbackReport>(File.ReadAllText(path));
            if (report == null || report.id != Path.GetFileNameWithoutExtension(path) || string.IsNullOrWhiteSpace(report.summary))
            {
                File.Move(path, path + ".invalid");
                return;
            }
            if (!appIncomingCall.StartCall(slot)) return;
            ringingCallback = report;
            File.Move(path, path + ".offered");
        }
        catch (IOException) { }
        catch (ArgumentException) { }
    }

    public sealed class CallbackReport
    {
        public string id { get; set; }
        public string summary { get; set; }
    }
}
