using System;
using System.IO;
using System.Linq;
using System.Reflection;
using iFruitJailbreak;

public sealed partial class GtaCodexBridge
{
    private readonly string bridgeInstance = Guid.NewGuid().ToString("N");
    private ReloadReceipt reloadReceipt;
    private MethodInfo pendingReload;

    private string ReloadPath { get { return Path.Combine(runtime, "script-reload.json"); } }

    private void RestoreReloadReceipt()
    {
        try
        {
            if (!File.Exists(ReloadPath)) return;
            reloadReceipt = json.Deserialize<ReloadReceipt>(File.ReadAllText(ReloadPath));
            if (reloadReceipt == null) return;
            if (reloadReceipt.status == "reloading" && reloadReceipt.pid == pid && reloadReceipt.instance != bridgeInstance)
                SetReloadStatus("loaded");
            else if (reloadReceipt.status == "queued" || reloadReceipt.status == "reloading")
                SetReloadStatus("interrupted");
        }
        catch (IOException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    private bool SetReloadStatus(string status)
    {
        string oldStatus = reloadReceipt.status;
        double oldUpdated = reloadReceipt.updated;
        reloadReceipt.status = status;
        reloadReceipt.updated = Now();
        if (WriteJson(ReloadPath, reloadReceipt)) return true;
        reloadReceipt.status = oldStatus;
        reloadReceipt.updated = oldUpdated;
        return false;
    }

    private void ScheduleScriptReload(string id)
    {
        if (reloadReceipt != null && (reloadReceipt.status == "queued" || reloadReceipt.status == "reloading"))
        {
            Respond(id, true, DescribeReload());
            return;
        }
        Type commands = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("SHVDN.BuiltInCommands", false)).FirstOrDefault(type => type != null);
        MethodInfo method = commands == null ? null : commands.GetMethod("Reload", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
        if (method == null || method.ReturnType != typeof(void))
        {
            Respond(id, false, "这版脚本加载器需要在游戏中按 F9 后输入 Reload()。");
            return;
        }
        var previous = reloadReceipt;
        reloadReceipt = new ReloadReceipt { id = id, instance = bridgeInstance, pid = pid };
        if (!SetReloadStatus("queued"))
        {
            reloadReceipt = previous;
            Respond(id, false, "暂时无法保存热重载记录，请重试。");
            return;
        }
        pendingReload = method;
        Respond(id, true, DescribeReload());
    }

    private bool UpdateScriptReload()
    {
        if (reloadReceipt == null) return false;
        if (reloadReceipt.status == "reloading" && Now() - reloadReceipt.updated > 20)
            SetReloadStatus("failed");
        if (pendingReload == null) return false;
        if (Now() - reloadReceipt.updated > 600)
        {
            if (SetReloadStatus("expired")) pendingReload = null;
            return false;
        }
        if (autopilot != null || driverHandoff != null || spawning != null || pendingTrainerAction != null ||
            sceneRestore != null || npcSeatTask != null || guardTransport != null || danceConfirmation != null || autopilotWait != null || !appIncomingCall.CanStartCall())
            return false;
        if (!SetReloadStatus("reloading")) return false;
        var reload = pendingReload;
        pendingReload = null;
        try { reload.Invoke(null, null); }
        catch (TargetInvocationException) { SetReloadStatus("failed"); }
        catch (MemberAccessException) { SetReloadStatus("failed"); }
        return true;
    }

    private string DescribeReload()
    {
        if (reloadReceipt == null) return "暂无后台热重载记录。";
        switch (reloadReceipt.status)
        {
            case "queued": return "已排队，挂断后等游戏空闲，将热重载已安装的 .NET 脚本。";
            case "reloading": return "正在热重载，等待游戏桥重新上线。";
            case "loaded": return "后台热重载已完成，游戏桥已在同一个 GTA 进程重新上线。";
            case "expired": return "游戏未进入可重载状态，本次热重载请求已超时。";
            case "interrupted": return "上次热重载没有在同一个 GTA 进程确认完成。";
            default: return "后台热重载失败，游戏桥没有确认重新上线。";
        }
    }

    public sealed class ReloadReceipt
    {
        public string id { get; set; }
        public string status { get; set; }
        public string instance { get; set; }
        public int pid { get; set; }
        public double updated { get; set; }
    }
}
