using System;
using GTA;
using System.Linq;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private int? fixedWantedLevel;

    private string SelectTrainerProp(Command req)
    {
        trainerProps.RemoveAll(prop => prop == null || !prop.Exists());
        if (trainerProps.Count == 0) throw new ArgumentException("没有助手生成的道具。");
        if (req.text == "list")
        {
            int page = req.index ?? 1;
            int total = (trainerProps.Count + 19) / 20;
            if (page < 1 || page > total) throw new ArgumentException("道具页码可选 1 到 " + total + "。");
            int offset = (page - 1) * 20;
            return "助手道具共 " + trainerProps.Count + " 件，第 " + page + "/" + total + " 页。" +
                string.Join("；", trainerProps.Skip(offset).Take(20).Select((prop, index) =>
                    (offset + index + 1) + "号/" + prop.Model.Hash + "/" +
                    Math.Round(prop.Position.X) + "," + Math.Round(prop.Position.Y) + "," + Math.Round(prop.Position.Z)));
        }
        int number = Number(req, 1, trainerProps.Count);
        lastProp = trainerProps[number - 1];
        return "已选中第 " + number + " 件道具，后续移动、旋转、附着和删除可用现有道具命令。";
    }

    private static string WalkingClip(string style)
    {
        switch (style)
        {
            case "casual": return "move_m@casual@d";
            case "brave": return "move_m@brave";
            case "injured": return "move_injured_generic";
            case "crouched": return "move_ped_crouched";
            case "drunk": return "move_m@drunk@slightlydrunk";
            case "posh": return "move_f@posh@";
            default: throw new ArgumentException("可选步态包括休闲、昂首、跛行、蹲行、微醉、优雅及恢复默认。");
        }
    }
    private bool extraTimecycle;
    // Cfx Native Reference: extra modifiers use a separate layer from the normal timecycle.
    private const Hash SetExtraTimecycle = (Hash)0x5096FD9CCB49056DUL;
    private const Hash ClearExtraTimecycle = (Hash)0x92CCC17A7A2285DAUL;

    private string MorePlayerOptions(Command req, Ped player)
    {
        switch (req.text)
        {
            case "wanted_freeze":
                bool freeze = Enabled(req);
                fixedWantedLevel = freeze ? WantedStars(Game.Player) : (int?)null;
                return freeze ? "已锁定目前的 " + fixedWantedLevel.Value + " 星通缉。" : "已解除通缉等级锁定。";
            case "helmet":
                bool helmet = Enabled(req);
                Function.Call(Hash.SET_PED_HELMET, player.Handle, helmet);
                if (!helmet && player.IsWearingHelmet) player.RemoveHelmet(true);
                return ToggleMessage("角色允许自动戴头盔", helmet);
            case "parachute":
                Function.Call(Hash.SET_PLAYER_HAS_RESERVE_PARACHUTE, Game.Player.Handle);
                if (!Function.Call<bool>(Hash.GET_PLAYER_HAS_RESERVE_PARACHUTE, Game.Player.Handle))
                    throw new ArgumentException("游戏没有确认备用降落伞。");
                return "游戏已确认装备备用降落伞。";
            case "parachute_tint":
            case "parachute_reserve_tint":
                bool reserve = req.text == "parachute_reserve_tint";
                Function.Call(reserve ? Hash.SET_PLAYER_RESERVE_PARACHUTE_TINT_INDEX : Hash.SET_PLAYER_PARACHUTE_TINT_INDEX,
                    Game.Player.Handle, Number(req, 0, 13));
                using (var actual = new OutputArgument())
                {
                    Function.Call(reserve ? Hash.GET_PLAYER_RESERVE_PARACHUTE_TINT_INDEX : Hash.GET_PLAYER_PARACHUTE_TINT_INDEX,
                        Game.Player.Handle, actual);
                    return "游戏读回降落伞颜色编号 " + actual.GetResult<int>() + "。";
                }
            case "parachute_smoke":
                if (req.enabled == false)
                {
                    Function.Call(Hash.SET_PLAYER_CAN_LEAVE_PARACHUTE_SMOKE_TRAIL, Game.Player.Handle, false);
                    return "已关闭降落伞烟轨。";
                }
                if (!GetColor(req.color, out System.Drawing.Color color)) throw new ArgumentException("请提供降落伞烟轨颜色。");
                Function.Call(Hash.SET_PLAYER_PARACHUTE_SMOKE_TRAIL_COLOR, Game.Player.Handle, color.R, color.G, color.B);
                Function.Call(Hash.SET_PLAYER_CAN_LEAVE_PARACHUTE_SMOKE_TRAIL, Game.Player.Handle, true);
                return "已开启指定颜色的降落伞烟轨。";
            default: throw new ArgumentException("该角色选项尚无后台动作，请查询后台菜单清单。");
        }
    }

    private void UpdateMoreTrainerOptions()
    {
        if (fixedWantedLevel.HasValue && neverWanted != true &&
            WantedStars(Game.Player) != fixedWantedLevel.Value)
            SetWantedStars(Game.Player, fixedWantedLevel.Value);
    }

    private void ResetMoreTrainerOptions()
    {
        if (extraTimecycle && !Function.Call<bool>(Hash.NETWORK_IS_GAME_IN_PROGRESS))
            Function.Call(ClearExtraTimecycle);
    }

    private string SetWorldEffect(Command req)
    {
        switch (req.text)
        {
            case "time_shift":
                int minutes = Number(req, -1440, 1440);
                StopBackgroundClock();
                GTA.Chrono.GameClock.Now += GTA.Chrono.GameClockDuration.FromMinutes(minutes);
                return string.Format("游戏时间已调整到 {0:00}:{1:00}。",
                    Function.Call<int>(Hash.GET_CLOCK_HOURS), Function.Call<int>(Hash.GET_CLOCK_MINUTES));
            case "timecycle":
                if (req.enabled == false)
                {
                    if (extraTimecycle) Function.Call(ClearExtraTimecycle);
                    extraTimecycle = false;
                    return "已清除助手附加的场景滤镜。";
                }
                if (req.model != "NG_filmic01" && req.model != "MP_Bull_tost" && req.model != "hud_def_blur")
                    throw new ArgumentException("请选择已经核对的滤镜代码 NG_filmic01、MP_Bull_tost 或 hud_def_blur。");
                if (Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) || Function.Call<bool>(Hash.GET_MISSION_FLAG))
                    throw new ArgumentException("请在自由活动时设置场景滤镜。");
                Function.Call(SetExtraTimecycle, req.model);
                extraTimecycle = true;
                return "已请求设置场景滤镜 " + req.model + "。";
            default: throw new ArgumentException("请选择场景滤镜。");
        }
    }

    private static string MoreVehicleOptions(Command req, Vehicle car)
    {
        switch (req.text)
        {
            case "interior_light": car.IsInteriorLightOn = Enabled(req); return ToggleMessage("车内灯", car.IsInteriorLightOn);
            case "keep_engine":
                Function.Call(Hash.SET_VEHICLE_KEEP_ENGINE_ON_WHEN_ABANDONED, car.Handle, Enabled(req));
                return ToggleMessage("下车后保持发动机运转", req.enabled.Value);
            case "rotate":
                if (car.Speed > 1f) throw new ArgumentException("请先停稳车辆再旋转。");
                if (car.Occupants.Length > 1) throw new ArgumentException("请先让其他乘员下车再旋转。");
                car.Heading = (car.Heading + Number(req, -360, 360, 90) + 360f) % 360f;
                return "车辆朝向已更新为 " + Math.Round(car.Heading) + " 度。";
            case "tyres":
                var listed = car.Wheels.GetAllWheels();
                if (listed.Length == 0) throw new ArgumentException("这辆载具没有可操作的轮胎。");
                return "当前车轮：" + string.Join("；", listed.Select((wheel, index) =>
                    index + " " + wheel.BoneId + (wheel.IsBurst ? " 已爆" : " 完好"))) + "。";
            case "tyre":
                var wheels = car.Wheels.GetAllWheels();
                if (wheels.Length == 0) throw new ArgumentException("这辆载具没有可操作的轮胎。");
                var selected = wheels[Number(req, 0, wheels.Length - 1)];
                bool inflate = Enabled(req);
                if (inflate) selected.Fix();
                else selected.Burst();
                bool burst = selected.IsBurst;
                if (inflate == burst)
                    throw new ArgumentException("游戏未确认该轮胎操作，请核对防爆设置。");
                return "游戏已确认所选轮胎" + (burst ? "已爆胎。" : "未爆胎。");
            case "neon_side":
                var side = (VehicleNeonLight)Number(req, 0, 3);
                car.Mods.SetNeonLightsOn(side, Enabled(req));
                return ToggleMessage("所选侧底盘霓虹", car.Mods.IsNeonLightsOn(side));
            default: throw new ArgumentException("该车辆细项尚无后台动作，请查询后台菜单清单。");
        }
    }

    private static string MoreNpcOptions(Command req, Ped npc)
    {
        switch (req.text)
        {
            case "freeze": npc.IsPositionFrozen = Enabled(req); return ToggleMessage("NPC 原地冻结", npc.IsPositionFrozen);
            case "visible": npc.IsVisible = Enabled(req); return ToggleMessage("NPC 可见", npc.IsVisible);
            case "ragdoll":
                if (npc.CurrentVehicle != null) throw new ArgumentException("请先让 NPC 下车。");
                npc.Ragdoll(Number(req, 100, 5000, 1500), RagdollType.Relax);
                return "已向这名 NPC 下达倒地动作。";
            case "heading":
                npc.Heading = Number(req, 0, 359);
                return "NPC 的朝向为 " + Math.Round(npc.Heading) + " 度。";
            default: throw new ArgumentException("请选择可用的 NPC 属性。");
        }
    }
}
