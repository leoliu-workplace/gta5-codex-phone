using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private bool policeIgnore;
    private bool peopleIgnore;
    private bool dispatchDisabled;
    private Ped stealthPed;
    private Ped collisionPed;
    private bool previousCollision;
    private int? previousWantedLimit;
    private Vehicle poweredVehicle;
    private float powerMultiplier = 1f;
    private Vehicle cruiseVehicle;
    private float cruiseSpeed;
    private string clockMode;
    private DateTime clockModeStart;
    private int clockStartSeconds;
    private DateTime nextClockUpdate;
    private readonly Dictionary<uint, Ped> unlimitedReserve = new Dictionary<uint, Ped>();

    private bool TryBackgroundAction(string id, Command req, Ped player, out string result)
    {
        result = null;
        switch (req.action)
        {
            case "doom_event":
            case "doom_duel":
            case "doom_status": result = DoomCommand(id, req, player); return true;
            case "homelander_power":
            case "homelander_status": result = HomelanderCommand(req, player); return true;
            case "missile_strike":
            case "missile_strike_status": result = MissileStrikeCommand(req, player); return true;
            case "npc_select":
                selectedNpc = SelectNpc(req, player);
                result = NpcStatus(player); return true;
            case "npc_status": result = NpcStatus(player); return true;
            case "npc_task": result = NpcAction(id, req, player); return true;
            case "npc_companion":
                string companionResult = SetCompanion(req, player);
                Respond(id, true, companionResult,
                    companionNpc == null ? null : RememberSequenceEntity(companionNpc), "companion");
                return true;
            case "guard_status": result = GuardStatus(req); return true;
            case "guard_task": result = GuardTask(id, req, player); return true;
            case "guard_option": result = GuardOptions(req); return true;
            case "guard_weapon": result = GuardWeapons(req); return true;
            case "object_select": result = SelectTrainerProp(req); return true;
            case "world_effect": result = SetWorldEffect(req); return true;
            case "trainer_overlay": result = SetTrainerOverlay(req); return true;
            case "weapon_all": result = PlayerArmory(req, player); return true;
            case "npc_option": result = SetNpcOption(req, player); return true;
            case "npc_animation": BeginTrainerAction(id, req, player); return true;
            case "player_option": result = BackgroundPlayerOption(req, player); return true;
            case "vehicle_option": result = BackgroundVehicleOption(req, player); return true;
            case "vehicle_power": result = SetVehiclePower(req, player); return true;
            case "vehicle_cruise": result = SetVehicleCruise(req, player); return true;
            case "time_mode": result = SetClockMode(req.text); return true;
            case "time_weekday": result = SetWeekday(Number(req, 0, 6)); return true;
            case "waypoint":
                if (req.enabled == false)
                {
                    Function.Call(Hash.SET_WAYPOINT_OFF);
                    result = "已清除地图导航标点。";
                }
                else
                {
                    Vector3 point = Coordinates(req);
                    Function.Call(Hash.SET_NEW_WAYPOINT, point.X, point.Y);
                    result = "地图标点已设定。";
                }
                return true;
            case "mission_status":
                result = Function.Call<bool>(Hash.GET_MISSION_FLAG) ? "游戏当前报告有剧情任务运行。" : "游戏当前未报告活动剧情任务。";
                return true;
            case "object_transform": result = TransformObject(req, player); return true;
            case "weapon_option":
                bool other = req.npc_ref != null || (req.target != null && req.target != "player");
                if (other && req.text == "infinite_reserve")
                    throw new ArgumentException("保镖无限备弹请使用保镖武器选项。");
                result = BackgroundWeaponOption(req, other ? SelectNpc(req, player) : player);
                return true;
            case "preset_save": result = SaveBackgroundPreset(req, player); return true;
            case "preset_load": result = LoadBackgroundPreset(id, req, player); return true;
            case "preset_list": result = ListBackgroundPresets(req); return true;
            default: return false;
        }
    }

    private string BackgroundPlayerOption(Command req, Ped player)
    {
        int id = Game.Player.Handle;
        switch (req.text)
        {
            case "police_ignore":
                policeIgnore = Enabled(req);
                Function.Call(Hash.SET_POLICE_IGNORE_PLAYER, id, policeIgnore);
                return ToggleMessage("警察无视", policeIgnore);
            case "everyone_ignore":
                peopleIgnore = Enabled(req);
                Function.Call(Hash.SET_EVERYONE_IGNORE_PLAYER, id, peopleIgnore);
                return ToggleMessage("路人无视", peopleIgnore);
            case "dispatch":
                bool dispatch = Enabled(req);
                Function.Call(Hash.SET_DISPATCH_COPS_FOR_PLAYER, id, dispatch);
                dispatchDisabled = !dispatch;
                return ToggleMessage("警方调度", dispatch);
            case "stealth":
                bool silent = Enabled(req);
                if (stealthPed != null && stealthPed.Exists() && stealthPed != player)
                    Function.Call(Hash.SET_PED_STEALTH_MOVEMENT, stealthPed.Handle, false, "DEFAULT_ACTION");
                Function.Call(Hash.SET_PED_STEALTH_MOVEMENT, player.Handle, silent, "DEFAULT_ACTION");
                stealthPed = silent ? player : null;
                return ToggleMessage("潜行移动", silent);
            case "collision":
                bool collision = Enabled(req);
                if (collision)
                {
                    RestorePlayerCollision();
                    return "已恢复角色原有的碰撞设置。";
                }
                if (player.CurrentVehicle != null || Function.Call<bool>(Hash.GET_MISSION_FLAG))
                    throw new ArgumentException("此操作适用于自由活动中步行的角色。");
                if (collisionPed != player)
                {
                    RestorePlayerCollision();
                    previousCollision = player.IsCollisionEnabled;
                    collisionPed = player;
                    player.IsCollisionEnabled = false;
                }
                return ToggleMessage("角色碰撞", player.IsCollisionEnabled);
            case "wanted_limit":
                int stars = Number(req, 0, 5);
                if (!previousWantedLimit.HasValue)
                    previousWantedLimit = Function.Call<int>(Hash.GET_MAX_WANTED_LEVEL);
                Function.Call(Hash.SET_MAX_WANTED_LEVEL, stars);
                return "通缉上限为 " + Function.Call<int>(Hash.GET_MAX_WANTED_LEVEL) + " 星。";
            default:
                return SmallPlayerOption(req, player);
        }
    }

    private void RestorePlayerCollision()
    {
        if (collisionPed != null && collisionPed.Exists()) collisionPed.IsCollisionEnabled = previousCollision;
        collisionPed = null;
    }

    private string BackgroundVehicleOption(Command req, Ped player)
    {
        var car = TrainerCar(player, req);
        if (car == null) throw new ArgumentException("请先上车，或召唤要操作的载具。");
        switch (req.text)
        {
            case "despawn":
                if (car != lastSpawned || !car.Exists())
                    throw new ArgumentException("只能移除助手最近召唤的车辆。");
                if (car.Occupants.Length != 0)
                    throw new ArgumentException("请让所有人下车，再移除这辆车。");
                car.Delete();
                if (car.Exists()) throw new ArgumentException("游戏未确认车辆被移除。");
                lastSpawned = null;
                return "已移除助手最近召唤的车辆。";
            case "condition":
                return string.Format(CultureInfo.InvariantCulture,
                    "车辆 {0}，引擎 {1:0}，车身 {2:0}，油箱 {3:0}，脏污 {4:0.0}。",
                    car.DisplayName, car.EngineHealth, car.BodyHealth, car.PetrolTankHealth,
                    Function.Call<float>(Hash.GET_VEHICLE_DIRT_LEVEL, car.Handle));
            case "engine_health":
                car.EngineHealth = Number(req, 0, 1000);
                return "引擎健康值 " + Math.Round(car.EngineHealth) + "。";
            case "body_health":
                car.BodyHealth = Number(req, 0, 1000);
                return "车身健康值 " + Math.Round(car.BodyHealth) + "。";
            case "tank_health":
                car.PetrolTankHealth = Number(req, 0, 1000);
                return "油箱健康值 " + Math.Round(car.PetrolTankHealth) + "。";
            case "dirt":
                Function.Call(Hash.SET_VEHICLE_DIRT_LEVEL, car.Handle, (float)Number(req, 0, 15));
                return "车辆脏污为 " + Function.Call<float>(Hash.GET_VEHICLE_DIRT_LEVEL, car.Handle).ToString("0.0", CultureInfo.InvariantCulture) + "。";
            case "tyres_can_burst":
                car.CanTiresBurst = Enabled(req);
                return ToggleMessage("轮胎可爆", car.CanTiresBurst);
            case "extras":
                var extras = Enumerable.Range(0, 21).Where(extra => car.Extras[(VehicleExtraIndex)extra].Exists())
                    .Select(extra => extra + (car.Extras[(VehicleExtraIndex)extra].Enabled ? " 开" : " 关")).ToArray();
                return extras.Length > 0 ? "可用附件：" + string.Join("，", extras) + "。" : "这辆车没有可切换的附件。";
            case "extra":
                int number = Number(req, 0, 20);
                if (!car.Extras[(VehicleExtraIndex)number].Exists()) throw new ArgumentException("这辆车没有该编号的附件。");
                car.Extras[(VehicleExtraIndex)number].Enabled = Enabled(req);
                return ToggleMessage("附件 " + number, car.Extras[(VehicleExtraIndex)number].Enabled);
            case "window":
                int window = Number(req, 0, 3);
                if (!Function.Call<bool>(Hash.IS_VEHICLE_WINDOW_INTACT, car.Handle, window))
                    throw new ArgumentException("这个车窗已损坏或不存在。");
                bool down = Enabled(req);
                Function.Call(down ? Hash.ROLL_DOWN_WINDOW : Hash.ROLL_UP_WINDOW, car.Handle, window);
                return down ? "已发出降下车窗的指令。" : "已发出升起车窗的指令。";
            case "horn":
                int milliseconds = Number(req, 100, 4000, 500);
                Function.Call(Hash.START_VEHICLE_HORN, car.Handle, milliseconds,
                    Function.Call<uint>(Hash.GET_HASH_KEY, "NORMAL"), false);
                return "已发出鸣笛指令。";
            case "alarm":
                car.IsAlarmSet = Enabled(req);
                return ToggleMessage("车辆警报", car.IsAlarmSet);
            case "lights_mode":
                Function.Call(Hash.SET_VEHICLE_LIGHTS, car.Handle, Number(req, 0, 2));
                return "已设置车辆灯光模式。";
            default:
                return SmallVehicleOption(req, car);
        }
    }

    private string SetVehiclePower(Command req, Ped player)
    {
        if (req.enabled == false)
        {
            poweredVehicle = null;
            powerMultiplier = 1f;
            return "已关闭助手的动力倍率。";
        }
        var vehicle = player.CurrentVehicle;
        if (vehicle == null || !vehicle.Exists() || vehicle.GetPedOnSeat(VehicleSeat.Driver) != player)
            throw new ArgumentException("请坐在驾驶座再设动力倍率。");
        int percent = Number(req, 20, 180);
        poweredVehicle = percent == 100 ? null : vehicle;
        powerMultiplier = percent / 100f;
        return "车辆动力倍率已设为 " + percent + "% 。";
    }

    private string SetVehicleCruise(Command req, Ped player)
    {
        if (!Enabled(req))
        {
            cruiseVehicle = null;
            return "已关闭巡航。";
        }
        var vehicle = player.CurrentVehicle;
        if (vehicle == null || !vehicle.Exists() || !vehicle.Model.IsCar || vehicle.GetPedOnSeat(VehicleSeat.Driver) != player)
            throw new ArgumentException("请在汽车驾驶座行驶后再开启巡航。");
        if (vehicle.Speed < 10f / 3.6f || autopilot != null)
            throw new ArgumentException("请先手动开到每小时 10 公里以上，并结束自动驾驶。");
        int kmh = Number(req, 10, 145);
        cruiseVehicle = vehicle;
        cruiseSpeed = kmh / 3.6f;
        return "巡航已设为 " + kmh + " 公里每小时。踩刹车或手刹会退出。";
    }

    private void ApplyBackgroundEffects(Ped player)
    {
        if (collisionPed != null && (collisionPed != player || player.CurrentVehicle != null ||
            Function.Call<bool>(Hash.GET_MISSION_FLAG))) RestorePlayerCollision();
        UpdateBackgroundClock();
        if (poweredVehicle != null)
        {
            if (!poweredVehicle.Exists()) poweredVehicle = null;
            else if (autopilot == null && player.CurrentVehicle == poweredVehicle &&
                poweredVehicle.GetPedOnSeat(VehicleSeat.Driver) == player)
                Function.Call(Hash.SET_VEHICLE_CHEAT_POWER_INCREASE, poweredVehicle.Handle, powerMultiplier);
        }
        if (cruiseVehicle == null) return;
        if (!cruiseVehicle.Exists() || !cruiseVehicle.IsDriveable || player.CurrentVehicle != cruiseVehicle ||
            cruiseVehicle.GetPedOnSeat(VehicleSeat.Driver) != player || autopilot != null || Game.IsPaused ||
            !Function.Call<bool>(Hash.IS_PLAYER_CONTROL_ON, Game.Player.Handle) ||
            Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) ||
            Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, (int)Control.VehicleBrake) ||
            Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, (int)Control.VehicleHandbrake))
        {
            cruiseVehicle = null;
            return;
        }
        float gap = cruiseSpeed - cruiseVehicle.Speed;
        if (gap > 0.3f && cruiseVehicle.IsOnAllWheels &&
            Function.Call<Vector3>(Hash.GET_ENTITY_SPEED_VECTOR, cruiseVehicle.Handle, true).Y > 1.5f &&
            Function.Call<float>(Hash.GET_CONTROL_UNBOUND_NORMAL, 0, (int)Control.VehicleAccelerate) < 0.05f)
            Function.Call<bool>(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)Control.VehicleAccelerate,
                Math.Min(0.6f, gap * 0.18f));
    }

    private static string SetWeekday(int weekday)
    {
        int delta = (weekday - Function.Call<int>(Hash.GET_CLOCK_DAY_OF_WEEK) + 7) % 7;
        var date = new DateTime(Function.Call<int>(Hash.GET_CLOCK_YEAR),
            Function.Call<int>(Hash.GET_CLOCK_MONTH) + 1, Function.Call<int>(Hash.GET_CLOCK_DAY_OF_MONTH)).AddDays(delta);
        Function.Call(Hash.SET_CLOCK_DATE, date.Day, date.Month - 1, date.Year);
        return Function.Call<int>(Hash.GET_CLOCK_DAY_OF_WEEK) == weekday
            ? "游戏星期已设置。" : "游戏没有确认该星期设置。";
    }

    private string SetClockMode(string mode)
    {
        if (mode == "normal")
        {
            StopBackgroundClock();
            if (clockFrozen) Function.Call(Hash.PAUSE_CLOCK, false);
            clockFrozen = false;
            return "已恢复游戏时钟正常走时。";
        }
        if (mode != "system" && mode != "realtime")
            throw new ArgumentException("时钟模式支持系统时间、真实速度和正常走时。");
        clockStartSeconds = Function.Call<int>(Hash.GET_CLOCK_HOURS) * 3600 +
            Function.Call<int>(Hash.GET_CLOCK_MINUTES) * 60 + Function.Call<int>(Hash.GET_CLOCK_SECONDS);
        clockMode = mode;
        clockModeStart = DateTime.UtcNow;
        nextClockUpdate = DateTime.MinValue;
        clockFrozen = false;
        Function.Call(Hash.PAUSE_CLOCK, true);
        UpdateBackgroundClock();
        return mode == "system" ? "游戏时钟正在跟随电脑时间。" : "游戏时钟以真实时间速度走时。";
    }

    private void StopBackgroundClock()
    {
        if (clockMode == null) return;
        clockMode = null;
        Function.Call(Hash.PAUSE_CLOCK, false);
    }

    private void UpdateBackgroundClock()
    {
        if (clockMode == null || DateTime.UtcNow < nextClockUpdate) return;
        nextClockUpdate = DateTime.UtcNow.AddMilliseconds(500);
        var local = DateTime.Now;
        int seconds = clockMode == "system"
            ? local.Hour * 3600 + local.Minute * 60 + local.Second
            : (clockStartSeconds + (int)(DateTime.UtcNow - clockModeStart).TotalSeconds) % 86400;
        Function.Call(Hash.SET_CLOCK_TIME, seconds / 3600, seconds / 60 % 60, seconds % 60);
    }

    private string TransformObject(Command req, Ped player)
    {
        var prop = LastProp();
        switch (req.text)
        {
            case "status":
                return string.Format(CultureInfo.InvariantCulture, "道具模型 {0}，坐标 {1:F1}, {2:F1}, {3:F1}。",
                    prop.Model.Hash, prop.Position.X, prop.Position.Y, prop.Position.Z);
            case "rotate":
                prop.Rotation = new Vector3(Angle(req.x), Angle(req.y), Angle(req.z));
                return "道具角度已设置。";
            case "attach_player":
            case "attach_vehicle":
                Entity parent = req.text == "attach_player" ? (Entity)player : TrainerCar(player, req);
                if (parent == null || !parent.Exists()) throw new ArgumentException("请先上车，再把道具附到车上。");
                prop.IsPositionFrozen = false;
                prop.AttachTo(parent, new Vector3(Offset(req.x), Offset(req.y), Offset(req.z)), Vector3.Zero);
                return "道具已附着。";
            case "detach":
                prop.Detach();
                return "道具已解除附着。";
            default:
                throw new ArgumentException("道具支持查询、旋转、附着到角色或车辆、解除附着。");
        }
    }

    private static float Angle(float? value)
    {
        if (!value.HasValue || float.IsNaN(value.Value) || Math.Abs(value.Value) > 360f)
            throw new ArgumentException("旋转请明确填写 X、Y、Z 三轴角度（−360 至 360）。");
        return value.Value;
    }

    private static float Offset(float? value)
    {
        if (value.HasValue && (float.IsNaN(value.Value) || Math.Abs(value.Value) > 15f))
            throw new ArgumentException("附着偏移量每轴不得超过 15 米。");
        return value ?? 0f;
    }

    private string BackgroundWeaponOption(Command req, Ped ped)
    {
        var weapon = ped.Weapons.Current;
        if (weapon == null || weapon.Hash == WeaponHash.Unarmed) throw new ArgumentException("请先拿出要操作的游戏武器。");
        uint hash = (uint)weapon.Hash;
        switch (req.text)
        {
            case "status":
                int ammo = weapon.Ammo;
                return "当前武器 " + weapon.Hash + "，" +
                    (ammo < 0 ? "游戏未提供有限弹药数量" : "弹药总量 " + ammo) +
                    "，染色编号 " + (int)weapon.Tint + "。";
            case "tint":
                int count = Function.Call<int>(Hash.GET_WEAPON_TINT_COUNT, hash);
                if (count <= 0) throw new ArgumentException("这件武器没有可切换的染色。");
                int tint = Number(req, 0, count - 1);
                Function.Call(Hash.SET_PED_WEAPON_TINT_INDEX, ped.Handle, hash, tint);
                return "当前武器染色编号 " + Function.Call<int>(Hash.GET_PED_WEAPON_TINT_INDEX, ped.Handle, hash) + "。";
            case "infinite_reserve":
                bool enabled = Enabled(req);
                Ped previous;
                if (unlimitedReserve.TryGetValue(hash, out previous) && previous != ped && previous.Exists())
                    Function.Call(Hash.SET_PED_INFINITE_AMMO, previous.Handle, false, hash);
                Function.Call(Hash.SET_PED_INFINITE_AMMO, ped.Handle, enabled || (armoryReserve && armoryPlayer == ped), hash);
                if (enabled) unlimitedReserve[hash] = ped; else unlimitedReserve.Remove(hash);
                return ToggleMessage("当前武器无限备用弹药", enabled);
            case "visible":
                Function.Call(Hash.SET_PED_CURRENT_WEAPON_VISIBLE, ped.Handle, Enabled(req), false, false, false);
                return "已发出武器" + (req.enabled.Value ? "显示" : "隐藏") + "指令。";
            case "suppressor":
            case "scope":
            case "flashlight":
            case "clip":
                WeaponComponent attachment;
                switch (req.text)
                {
                    case "suppressor": attachment = weapon.Components.GetSuppressorComponent(); break;
                    case "scope": attachment = weapon.Components.GetScopeComponent(Number(req, 0, 20, 0)); break;
                    case "clip": attachment = weapon.Components.GetClipComponent(Number(req, 0, 20, 1)); break;
                    default: attachment = weapon.Components.GetFlashLightComponent(); break;
                }
                if (attachment == null || !Function.Call<bool>(Hash.DOES_WEAPON_TAKE_WEAPON_COMPONENT, hash, (uint)attachment.ComponentHash))
                    throw new ArgumentException("当前武器不支持指定类型或编号的配件。");
                bool active = Enabled(req);
                attachment.Active = active;
                if (attachment.Active != active) throw new ArgumentException("游戏未确认组件变动。");
                return "游戏已确认" + (active ? "装上" : "移除") + "指定配件。";
            case "component":
                if (req.model == null || !Regex.IsMatch(req.model, @"^COMPONENT_[A-Z0-9_]{1,90}$", RegexOptions.IgnoreCase))
                    throw new ArgumentException("请指定有效的游戏武器组件代码。");
                uint component = Function.Call<uint>(Hash.GET_HASH_KEY, req.model);
                if (!Function.Call<bool>(Hash.DOES_WEAPON_TAKE_WEAPON_COMPONENT, hash, component))
                    throw new ArgumentException("该武器不支持这个组件。");
                bool fitted = Enabled(req);
                Function.Call(fitted ? Hash.GIVE_WEAPON_COMPONENT_TO_PED : Hash.REMOVE_WEAPON_COMPONENT_FROM_PED,
                    ped.Handle, hash, component);
                if (Function.Call<bool>(Hash.HAS_PED_GOT_WEAPON_COMPONENT, ped.Handle, hash, component) != fitted)
                    throw new ArgumentException("游戏未确认组件变动。");
                return fitted ? "组件已装上。" : "组件已移除。";
            default:
                throw new ArgumentException("武器选项支持状态、染色、组件和无限备用弹药。");
        }
    }

    private void ResetBackgroundEffects()
    {
        if (Function.Call<bool>(Hash.NETWORK_IS_GAME_IN_PROGRESS)) return;
        int player = Game.Player.Handle;
        if (policeIgnore) Function.Call(Hash.SET_POLICE_IGNORE_PLAYER, player, false);
        if (peopleIgnore) Function.Call(Hash.SET_EVERYONE_IGNORE_PLAYER, player, false);
        if (dispatchDisabled) Function.Call(Hash.SET_DISPATCH_COPS_FOR_PLAYER, player, true);
        if (stealthPed != null && stealthPed.Exists())
            Function.Call(Hash.SET_PED_STEALTH_MOVEMENT, stealthPed.Handle, false, "DEFAULT_ACTION");
        if (previousWantedLimit.HasValue)
            Function.Call(Hash.SET_MAX_WANTED_LEVEL, previousWantedLimit.Value);
        RestorePlayerCollision();
        StopBackgroundClock();
        foreach (var pair in unlimitedReserve)
            if (pair.Value.Exists()) Function.Call(Hash.SET_PED_INFINITE_AMMO, pair.Value.Handle, false, pair.Key);
        foreach (var prop in trainerProps.Where(prop => prop.Exists())) prop.MarkAsNoLongerNeeded();
        CancelSceneRestore();
        if (npcSeatTask != null && CanControlNpc(npcSeatTask.Ped))
            Function.Call(Hash.CLEAR_PED_TASKS, npcSeatTask.Ped.Handle);
        npcSeatTask = null;
    }
}
