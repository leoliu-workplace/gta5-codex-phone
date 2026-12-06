using System;
using System.Linq;
using System.Reflection;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private const BindingFlags StrikeFields = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags StrikeMembers = BindingFlags.Public | BindingFlags.NonPublic;

    private string MissileStrikeCommand(Command req, Ped player)
    {
        var mod = FindMissileStrike();
        if (mod == null) throw new ArgumentException("Missile Strike 1.0 尚未在当前故事模式加载。");

        if (req.action == "missile_strike_status")
        {
            if (StrikeFlag(mod, "_falloutActive")) return "游戏中的核爆余波仍在持续。";
            if (StrikeFlag(mod, "_giantExplosionActive", "_nukeFlashActive")) return "游戏里的核爆已经触发。";
            if (StrikeFlag(mod, "_nukeWarheadFalling")) return "游戏中的核弹正在下落。";
            if (StrikeFlag(mod, "_countingDown")) return "游戏中的打击正在倒计时。";
            if (StrikeFlag(mod, "_strikeActive", "_falloutTransitionPending")) return "游戏中的打击正在进行。";
            var completion = mod.GetType().GetField("_strikeCompleteTick", StrikeFields);
            if (completion?.FieldType == typeof(int) && (int)completion.GetValue(mod) > 0)
                return "Missile Strike 报告最近一次打击已完成。";
            return "Missile Strike 已加载，当前没有打击。";
        }

        if (Function.Call<bool>(Hash.GET_MISSION_FLAG) ||
            Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, player.Handle) != 0)
            throw new ArgumentException("请在故事模式的室外自由活动时使用导弹打击。");
        if (StrikeFlag(mod, "_menuOpen", "_targetingMode", "_countingDown", "_strikeActive",
            "_nukeWarheadFalling", "_giantExplosionActive", "_falloutTransitionPending", "_falloutActive"))
            throw new ArgumentException("Missile Strike 正在使用。请先关掉菜单或等这次打击结束。");
        if (!Game.IsWaypointActive)
            throw new ArgumentException("请先在 GTA 地图上标记打击地点。");

        int mode;
        string label;
        switch (req.text)
        {
            case "small": mode = 0; label = "小型导弹打击"; break;
            case "medium": mode = 1; label = "中型导弹打击"; break;
            case "nuclear": mode = 2; label = "核爆打击"; break;
            default: throw new ArgumentException("请选择小型、中型或核爆打击。");
        }

        Vector3 target = World.WaypointPosition;
        var difference = target - player.Position;
        if (target == Vector3.Zero || difference.X * difference.X + difference.Y * difference.Y > 550f * 550f)
            throw new ArgumentException("请把 GTA 地图标点放在角色附近 550 米内，让地面先载入。");
        using (var ground = new OutputArgument())
        {
            if (!Function.Call<bool>(Hash.GET_GROUND_Z_FOR_3D_COORD, target.X, target.Y, player.Position.Z + 350f, ground, false, false))
                throw new ArgumentException("游戏还没有加载这个标点的地面。请靠近标点再试。");
            target.Z = ground.GetResult<float>();
        }

        Type type = mod.GetType();
        MethodInfo confirm = type.GetMethod("ConfirmTarget", StrikeFields, null, Type.EmptyTypes, null);
        var kind = type.GetField("_selectedStrikeType", StrikeFields);
        var point = type.GetField("_currentTargetPos", StrikeFields);
        if (confirm?.ReturnType != typeof(void) || kind?.FieldType != typeof(int) || point?.FieldType != typeof(Vector3))
            throw new ArgumentException("当前 Missile Strike 版本的目标接口有变化。");
        kind.SetValue(mod, mode);
        point.SetValue(mod, target);
        try { confirm.Invoke(mod, null); }
        catch (TargetInvocationException)
        {
            throw new ArgumentException("Missile Strike 无法确认标点，请检查游戏日志。");
        }
        if (!StrikeFlag(mod, "_countingDown"))
            throw new ArgumentException("Missile Strike 没有进入倒计时。");
        return "已在 GTA 标点启动" + label + "倒计时。";
    }

    private static Script FindMissileStrike()
    {
        var domainType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("SHVDN.ScriptDomain", false)).FirstOrDefault(t => t != null);
        object domain = domainType?.GetProperty("CurrentDomain", StrikeMembers | BindingFlags.Static)?.GetValue(null);
        if (domain == null) return null;
        var running = domainType.GetProperty("RunningScripts", StrikeMembers | BindingFlags.Instance)?.GetValue(domain) as Array;
        if (running == null) return null;
        foreach (object wrapper in running)
        {
            var instance = wrapper.GetType().GetProperty("ScriptInstance", StrikeMembers | BindingFlags.Instance)
                ?.GetValue(wrapper) as Script;
            if (instance == null || !instance.IsRunning || instance.GetType().FullName != "MissileStrike")
                continue;
            var name = instance.GetType().Assembly.GetName();
            if (name.Name == "MSStrike" && name.Version == new Version(1, 0, 0, 0)) return instance;
        }
        return null;
    }

    private static bool StrikeFlag(Script mod, params string[] fields)
    {
        foreach (string name in fields)
        {
            var flag = mod.GetType().GetField(name, StrikeFields);
            if (flag?.FieldType != typeof(bool))
                throw new ArgumentException("当前 Missile Strike 版本无法核对游戏回执。");
            if ((bool)flag.GetValue(mod)) return true;
        }
        return false;
    }
}
