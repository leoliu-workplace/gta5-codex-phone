using System;
using System.Globalization;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    [Flags]
    private enum TrainerOverlay
    {
        None = 0, Speed = 1, Position = 2, Health = 4, Clock = 8, All = 15
    }

    private const Hash SetVehicleDoorCanBreak = (Hash)0x2FA133A4A9D37ED8UL;
    private TrainerOverlay trainerOverlay;
    private bool weaponPowerChanged;
    private Ped seatbeltPed;
    private bool originalWindscreen;
    private bool originalDrag;

    private string SetTrainerOverlay(Command req)
    {
        TrainerOverlay selected;
        switch (req.text ?? "status")
        {
            case "speed": selected = TrainerOverlay.Speed; break;
            case "coords": selected = TrainerOverlay.Position; break;
            case "health": selected = TrainerOverlay.Health; break;
            case "clock": selected = TrainerOverlay.Clock; break;
            case "all": selected = TrainerOverlay.All; break;
            case "status":
                return "当前显示：车速" + ((trainerOverlay & TrainerOverlay.Speed) != 0 ? "开" : "关") +
                    "，坐标" + ((trainerOverlay & TrainerOverlay.Position) != 0 ? "开" : "关") +
                    "，生命" + ((trainerOverlay & TrainerOverlay.Health) != 0 ? "开" : "关") +
                    "，时钟" + ((trainerOverlay & TrainerOverlay.Clock) != 0 ? "开" : "关") + "。";
            default: throw new ArgumentException("屏幕显示支持车速、坐标、生命、游戏时钟和全部。");
        }
        if (Enabled(req)) trainerOverlay |= selected;
        else trainerOverlay &= ~selected;
        return ToggleMessage("所选屏幕显示", req.enabled.Value);
    }

    private void DrawTrainerOverlay(Ped player)
    {
        if (trainerOverlay == TrainerOverlay.None || Game.IsPaused || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE)) return;
        var values = new System.Collections.Generic.List<string>(4);
        if ((trainerOverlay & TrainerOverlay.Speed) != 0 && player.CurrentVehicle != null)
            values.Add(string.Format(CultureInfo.InvariantCulture, "{0:0} km/h", player.CurrentVehicle.Speed * 3.6f));
        if ((trainerOverlay & TrainerOverlay.Position) != 0)
        {
            Vector3 pos = player.Position;
            values.Add(string.Format(CultureInfo.InvariantCulture, "XYZ {0:0.0} / {1:0.0} / {2:0.0}", pos.X, pos.Y, pos.Z));
        }
        if ((trainerOverlay & TrainerOverlay.Health) != 0)
            values.Add("HP " + player.Health + " / ARM " + player.Armor);
        if ((trainerOverlay & TrainerOverlay.Clock) != 0)
            values.Add(string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}",
                Function.Call<int>(Hash.GET_CLOCK_HOURS), Function.Call<int>(Hash.GET_CLOCK_MINUTES)));
        if (values.Count == 0) return;
        Function.Call(Hash.SET_TEXT_FONT, 0);
        Function.Call(Hash.SET_TEXT_SCALE, 0.34f, 0.34f);
        Function.Call(Hash.SET_TEXT_COLOUR, 240, 245, 250, 245);
        Function.Call(Hash.SET_TEXT_OUTLINE);
        Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
        Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, string.Join("  |  ", values));
        Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, 0.025f, 0.055f, 0);
    }

    private string SetSeatbelt(Command req, Ped player)
    {
        if (!Enabled(req))
        {
            RestoreSeatbelt();
            return "已恢复玩家原先的座椅和挡风玻璃弹出行为。";
        }
        if (player.CurrentVehicle == null) throw new ArgumentException("请先上车再开启安全带保护。");
        if (seatbeltPed != player)
        {
            RestoreSeatbelt();
            seatbeltPed = player;
            originalWindscreen = Function.Call<bool>(Hash.GET_PED_CONFIG_FLAG, player.Handle, 32, true);
            originalDrag = Function.Call<bool>(Hash.GET_PED_CONFIG_FLAG, player.Handle, 26, true);
        }
        Function.Call(Hash.SET_PED_CONFIG_FLAG, player.Handle, 32, false);
        Function.Call(Hash.SET_PED_CAN_BE_DRAGGED_OUT, player.Handle, false);
        return "已开启安全带保护，玩家不会被从车内拖出或从挡风玻璃甩出。";
    }

    private void RestoreSeatbelt()
    {
        if (seatbeltPed == null || !seatbeltPed.Exists()) { seatbeltPed = null; return; }
        Function.Call(Hash.SET_PED_CONFIG_FLAG, seatbeltPed.Handle, 32, originalWindscreen);
        Function.Call(Hash.SET_PED_CAN_BE_DRAGGED_OUT, seatbeltPed.Handle, !originalDrag);
        seatbeltPed = null;
    }

    private string SmallPlayerOption(Command req, Ped player)
    {
        switch (req.text)
        {
            case "seatbelt": return SetSeatbelt(req, player);
            case "weapon_damage":
                int percent = req.enabled == false ? 100 : Number(req, 10, 500);
                Function.Call(Hash.SET_PLAYER_WEAPON_DAMAGE_MODIFIER, Game.Player.Handle, percent / 100f);
                weaponPowerChanged = percent != 100;
                return "玩家武器伤害倍率已设为 " + percent + "%。";
            case "clean":
                player.ClearBloodDamage();
                player.ClearVisibleDamage();
                Function.Call(Hash.CLEAR_PED_WETNESS, player.Handle);
                return "已清理玩家角色的血迹、可见污渍和水渍。";
            default:
                return MorePlayerOptions(req, player);
        }
    }

    private static string SmallVehicleOption(Command req, Vehicle car)
    {
        bool on;
        switch (req.text)
        {
            case "bullet_proof": car.IsBulletProof = Enabled(req); return ToggleMessage("载具防弹", car.IsBulletProof);
            case "fire_proof": car.IsFireProof = Enabled(req); return ToggleMessage("载具防火", car.IsFireProof);
            case "collision_proof": car.IsCollisionProof = Enabled(req); return ToggleMessage("载具碰撞免伤", car.IsCollisionProof);
            case "explosion_proof": car.IsExplosionProof = Enabled(req); return ToggleMessage("载具防爆", car.IsExplosionProof);
            case "melee_proof": car.IsMeleeProof = Enabled(req); return ToggleMessage("载具近战免伤", car.IsMeleeProof);
            case "visual_damage": car.CanBeVisiblyDamaged = Enabled(req); return ToggleMessage("载具可见损坏", req.enabled.Value);
            case "wheels_break": car.CanWheelsBreak = Enabled(req); return ToggleMessage("车轮可以脱落", car.CanWheelsBreak);
            case "doors_break":
                on = Enabled(req);
                int changed = 0;
                for (int i = 0; i < 6; i++)
                {
                    if (!Function.Call<bool>(Hash.GET_IS_DOOR_VALID, car.Handle, i)) continue;
                    Function.Call(SetVehicleDoorCanBreak, car.Handle, i, on);
                    changed++;
                }
                return ToggleMessage(changed + " 个车门的可损坏性", on);
            case "radio_enabled":
                on = Enabled(req);
                Function.Call(Hash.SET_VEHICLE_RADIO_ENABLED, car.Handle, on);
                return ToggleMessage("载具电台", on);
            case "handbrake":
                on = Enabled(req);
                Function.Call(Hash.SET_VEHICLE_HANDBRAKE, car.Handle, on);
                return ToggleMessage("载具手刹", on);
            case "stolen":
                on = Enabled(req);
                Function.Call(Hash.SET_VEHICLE_IS_STOLEN, car.Handle, on);
                return ToggleMessage("车辆被盗标记", Function.Call<bool>(Hash.IS_VEHICLE_STOLEN, car.Handle));
            case "roof":
                if (!Function.Call<bool>(Hash.IS_VEHICLE_A_CONVERTIBLE, car.Handle, false))
                    throw new ArgumentException("这辆车没有可操作的敞篷车顶。");
                on = Enabled(req);
                Function.Call(on ? Hash.RAISE_CONVERTIBLE_ROOF : Hash.LOWER_CONVERTIBLE_ROOF, car.Handle, false);
                return on ? "已发出关闭敞篷车顶的指令。" : "已发出打开敞篷车顶的指令。";
            default:
                return MoreVehicleOptions(req, car);
        }
    }

    private void ResetSmallTrainerOptions()
    {
        RestoreSeatbelt();
        if (weaponPowerChanged) Function.Call(Hash.SET_PLAYER_WEAPON_DAMAGE_MODIFIER, Game.Player.Handle, 1f);
    }
}
