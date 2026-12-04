using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private static readonly string[] RoadVehicles = { "asea", "buffalo", "comet2", "dominator", "elegy2", "futo", "sultan", "oracle", "sabregt", "tailgater", "zion", "banshee" };
    private static readonly HashSet<string> WeatherNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "extrasunny", "clear", "neutral", "smog", "foggy", "overcast", "clouds", "clearing",
        "rain", "thunder", "snow", "blizzard", "snowlight", "xmas", "halloween"
    };
    private static readonly Dictionary<string, int> ClothingSlots = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) {
        { "face", 0 }, { "masks", 1 }, { "hair", 2 }, { "torso", 3 }, { "legs", 4 }, { "bags", 5 },
        { "shoes", 6 }, { "accessories", 7 }, { "undershirt", 8 }, { "body_armor", 9 }, { "decals", 10 }, { "tops", 11 }
    };
    private static readonly Dictionary<string, int> PropSlots = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) {
        { "hat", 0 }, { "glasses", 1 }, { "ear", 2 }, { "watch", 6 }, { "bracelet", 7 }
    };
    private static readonly Dictionary<string, VehicleDoorIndex> DoorSlots = new Dictionary<string, VehicleDoorIndex>(StringComparer.OrdinalIgnoreCase) {
        { "front_left", (VehicleDoorIndex)0 }, { "front_right", (VehicleDoorIndex)1 }, { "rear_left", (VehicleDoorIndex)2 },
        { "rear_right", (VehicleDoorIndex)3 }, { "hood", (VehicleDoorIndex)4 }, { "trunk", (VehicleDoorIndex)5 }
    };

    private readonly Random random = new Random();
    private readonly List<Ped> trainerPeds = new List<Ped>();
    private Prop lastProp;
    private PendingTrainerAction pendingTrainerAction;
    private bool? godMode;
    private bool? neverWanted;
    private bool stamina;
    private bool ability;
    private bool superJump;
    private bool fastRun;
    private bool fastSwim;
    private bool noTraffic;
    private bool noPeds;
    private bool hiddenHud;
    private bool clockFrozen;
    private bool weatherFrozen;
    private bool blackout;
    private bool slowMotion;
    private bool changedVision;
    private bool mobileRadio;
    private Ped infiniteAmmoPed;
    private string animationDictionary;
    private string animationName;
    private bool animationLoop;

    private string RandomRoadVehicle() { return RoadVehicles[random.Next(RoadVehicles.Length)]; }

    private static bool ValidPlate(string plate)
    {
        return plate != null && Regex.IsMatch(plate, "^[A-Za-z0-9 ]{1,8}$") && plate.Trim().Length > 0;
    }

    private static bool MaxVehiclePart(VehicleModCollection mods, VehicleModType type)
    {
        var part = mods[type];
        if (part.Count == 0) return false;
        int max = part.Count - 1;
        part.Index = max;
        return part.Index == max;
    }

    private static void MaxPerformance(VehicleModCollection mods)
    {
        foreach (VehicleModType type in new[] { VehicleModType.Engine, VehicleModType.Brakes, VehicleModType.Transmission, VehicleModType.Suspension, VehicleModType.Armor })
            MaxVehiclePart(mods, type);
        mods[VehicleToggleModType.Turbo].IsInstalled = true;
    }

    private static string ApplySpawnOptions(Vehicle car, Command request, Color color)
    {
        var details = new List<string>();
        var mods = car.Mods;
        if (!color.IsEmpty)
        {
            mods.CustomPrimaryColor = color;
            details.Add("已喷指定车色");
        }
        if (request.plate_text != null)
        {
            mods.LicensePlate = request.plate_text.ToUpperInvariant();
            string plate = mods.LicensePlate.Trim();
            details.Add(plate == request.plate_text.Trim().ToUpperInvariant() ? "车牌 " + plate : "这台车无法显示指定车牌");
        }
        if (request.vehicle_god.HasValue)
        {
            car.IsInvincible = request.vehicle_god.Value;
            details.Add(request.vehicle_god.Value ? "车辆无敌已开启" : "车辆无敌已关闭");
        }
        if (request.performance_max == true || request.engine_max == true || request.suspension_max == true)
        {
            mods.InstallModKit();
            if (request.performance_max == true)
            {
                MaxPerformance(mods);
                details.Add("已升级可用的性能改件");
            }
            else
            {
                if (request.engine_max == true)
                    details.Add(MaxVehiclePart(mods, VehicleModType.Engine) ? "引擎已满级" : "此车没有可切换的引擎改件");
                if (request.suspension_max == true)
                    details.Add(MaxVehiclePart(mods, VehicleModType.Suspension) ? "避震已满级" : "此车没有可切换的避震改件");
            }
        }
        return details.Count > 0 ? string.Join("，", details) + "。" : "";
    }

    private Vehicle TrainerCar(Ped player, Command req = null)
    {
        if (req?.car_ref != null) return ResolveSequenceEntity<Vehicle>(req.car_ref, "车辆");
        Vehicle car = player.CurrentVehicle;
        if (car != null && car.Exists())
            return car;
        return lastSpawned != null && lastSpawned.Exists() ? lastSpawned : null;
    }

    private string TrainerStatus(Ped player)
    {
        Vehicle car = TrainerCar(player);
        int hours = Function.Call<int>(Hash.GET_CLOCK_HOURS);
        int minutes = Function.Call<int>(Hash.GET_CLOCK_MINUTES);
        return string.Format("故事模式就绪，Codex 联系人{0}。游戏时间 {1:00}:{2:00}，生命 {3}，护甲 {4}，通缉 {5} 星，车辆 {6}。",
            slot >= 0 ? "已注册" : "暂不可用", hours, minutes, player.Health, player.Armor,
            WantedStars(Game.Player), car == null ? "无" : car.DisplayName);
    }

    private static int WantedStars(Player player) { return Function.Call<int>(Hash.GET_PLAYER_WANTED_LEVEL, player.Handle); }

    private static void SetWantedStars(Player player, int stars)
    {
        if (stars == 0) Function.Call(Hash.CLEAR_PLAYER_WANTED_LEVEL, player.Handle);
        else
        {
            Function.Call(Hash.SET_PLAYER_WANTED_LEVEL, player.Handle, stars, false);
            Function.Call(Hash.SET_PLAYER_WANTED_LEVEL_NOW, player.Handle, false);
        }
    }

    private void ApplyTrainerEffects(Ped player)
    {
        Player p = Game.Player;
        ApplyCheatEffects(p);
        if (godMode == true && !p.IsInvincible) p.IsInvincible = true;
        if (neverWanted == true && WantedStars(p) > 0) SetWantedStars(p, 0);
        if (stamina) Function.Call(Hash.RESTORE_PLAYER_STAMINA, p.Handle, 1f);
        if (ability) p.RefillSpecialAbility();
        if (superJump) p.SetSuperJumpThisFrame();
        if (noTraffic)
        {
            Function.Call(Hash.SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, 0f);
            Function.Call(Hash.SET_RANDOM_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, 0f);
            Function.Call(Hash.SET_PARKED_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME, 0f);
        }
        if (noPeds)
        {
            Function.Call(Hash.SET_PED_DENSITY_MULTIPLIER_THIS_FRAME, 0f);
            Function.Call(Hash.SET_SCENARIO_PED_DENSITY_MULTIPLIER_THIS_FRAME, 0f, 0f);
        }
        if (hiddenHud)
        {
            Function.Call(Hash.HIDE_HUD_AND_RADAR_THIS_FRAME);
        }
    }

    private void ResetTrainerEffects()
    {
        if (Function.Call<bool>(Hash.NETWORK_IS_GAME_IN_PROGRESS)) return;
        ClearNewCheats();
        if (godMode == true) Game.Player.IsInvincible = false;
        if (clockFrozen) Function.Call(Hash.PAUSE_CLOCK, false);
        if (weatherFrozen) Function.Call(Hash.CLEAR_WEATHER_TYPE_PERSIST);
        if (blackout) Function.Call(Hash.SET_ARTIFICIAL_LIGHTS_STATE, false);
        if (slowMotion) Function.Call(Hash.SET_TIME_SCALE, 1f);
        if (fastRun) Function.Call(Hash.SET_RUN_SPRINT_MULTIPLIER_FOR_PLAYER, Game.Player.Handle, 1f);
        if (fastSwim) Function.Call(Hash.SET_SWIM_MULTIPLIER_FOR_PLAYER, Game.Player.Handle, 1f);
        if (mobileRadio) Function.Call(Hash.SET_MOBILE_RADIO_ENABLED_DURING_GAMEPLAY, false);
        if (changedVision) SetVision("normal");
        if (infiniteAmmoPed != null && infiniteAmmoPed.Exists())
            Function.Call(Hash.SET_PED_INFINITE_AMMO_CLIP, infiniteAmmoPed.Handle, false);
    }

    private static int Number(Command req, int min, int max, int? defaultValue = null)
    {
        int? value = req.value ?? defaultValue;
        if (!value.HasValue || value < min || value > max)
            throw new ArgumentException("数值范围为 " + min + " 到 " + max + "。");
        return value.Value;
    }

    private static bool Enabled(Command req)
    {
        if (!req.enabled.HasValue) throw new ArgumentException("请指定开启或关闭。");
        return req.enabled.Value;
    }

    private static T Choice<T>(string text) where T : struct
    {
        T value;
        if (string.IsNullOrWhiteSpace(text) || !Regex.IsMatch(text, "^[A-Za-z][A-Za-z0-9]*$") ||
            !Enum.TryParse(text, true, out value) || !Enum.IsDefined(typeof(T), value))
            throw new ArgumentException("该选项不存在：" + text);
        return value;
    }

    private static string ToggleMessage(string name, bool enabled)
    {
        return name + (enabled ? "已开启。" : "已关闭。");
    }

    private void TrainerCommand(string id, Command req, Ped player)
    {
        try
        {
            if (Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) && req.action != "location")
                throw new ArgumentException("正在播放过场，等恢复角色控制后再试。");
            string result;
            if (TryBackgroundAction(id, req, player, out result))
            {
                if (result != null) Respond(id, true, result);
                return;
            }
            result = PlayerOrWorldCommand(id, req, player);
            if (result == null) result = CarCommand(req, player);
            if (result != null) Respond(id, true, result);
        }
        catch (ArgumentException e)
        {
            Respond(id, false, e.Message);
        }
    }

    private string PlayerOrWorldCommand(string id, Command req, Ped player)
    {
        Player p = Game.Player;
        switch (req.action)
        {
            case "cheat":
                return ExecuteCheat(req, player);
            case "explode_vehicles":
                return ExplodeNearbyVehicles(req, player);
            case "drift_assist":
                return SetDriftAssist(Enabled(req));
            case "drift_assist_status":
                return DriftAssistStatus();
            case "autopilot_start":
                BeginAutopilot(id, req, player);
                return null;
            case "autopilot_stop":
                return StopOrRecoverAutopilot(player);
            case "autopilot_status":
                return AutopilotStatus();
            case "autopilot_wait":
                BeginAutopilotWait(id, req);
                return null;
            case "autopilot_speed":
                return ChangeAutopilotSpeed(Number(req, 10, 145));
            case "money":
                int amount = Number(req, 1, 1000000000);
                int before = p.Money;
                if ((long)before + amount > int.MaxValue)
                    throw new ArgumentException("金额超过单机现金上限，请减少金额。");
                p.Money = before + amount;
                if (p.Money != before + amount)
                    throw new ArgumentException("当前人物不支持故事现金，请切回麦克、富兰克林或崔佛。");
                return string.Format("已增加 {0:N0} 美元，余额 {1:N0} 美元。", amount, p.Money);
            case "god":
                p.IsInvincible = Enabled(req);
                godMode = req.enabled;
                return ToggleMessage("角色无敌", req.enabled.Value);
            case "heal":
                player.Health = player.MaxHealth;
                return "生命已加满。";
            case "armor":
                player.Armor = Number(req, 0, p.MaxArmor, p.MaxArmor);
                return "护甲已设置为 " + player.Armor + "。";
            case "wanted":
                if (fixedWantedLevel.HasValue)
                    fixedWantedLevel = Number(req, 0, 5);
                int level = Number(req, 0, 5);
                if (level > 0) neverWanted = false;
                SetWantedStars(p, level);
                return "通缉已设置为 " + level + " 星。";
            case "never_wanted":
                neverWanted = Enabled(req);
                if (neverWanted == true) SetWantedStars(p, 0);
                return ToggleMessage("永不通缉", neverWanted.Value);
            case "visibility":
                player.IsVisible = Enabled(req);
                return req.enabled.Value ? "角色已显形。" : "角色已隐身。";
            case "ragdoll":
                player.CanRagdoll = Enabled(req);
                return ToggleMessage("布娃娃效果", req.enabled.Value);
            case "unlimited_stamina":
                return ToggleMessage("无限体力", stamina = Enabled(req));
            case "unlimited_ability":
                return ToggleMessage("无限特殊能力", ability = Enabled(req));
            case "super_jump":
                return ToggleMessage("超级跳", superJump = Enabled(req));
            case "fast_run":
                fastRun = Enabled(req);
                Function.Call(Hash.SET_RUN_SPRINT_MULTIPLIER_FOR_PLAYER, p.Handle, fastRun ? 1.49f : 1f);
                return ToggleMessage("快速跑步", fastRun);
            case "fast_swim":
                fastSwim = Enabled(req);
                Function.Call(Hash.SET_SWIM_MULTIPLIER_FOR_PLAYER, p.Handle, fastSwim ? 1.49f : 1f);
                return ToggleMessage("快速游泳", fastSwim);
            case "vision":
                SetVision(req.text);
                changedVision = req.text != "normal";
                return "视觉模式已切换。";
            case "clothing_info":
            case "clothing":
            case "prop_clothing":
                return SetClothing(req, req.npc_ref == null && (req.target == null || req.target == "player") ? player : SelectNpc(req, player));
            case "time_freeze":
                StopBackgroundClock();
                clockFrozen = Enabled(req);
                Function.Call(Hash.PAUSE_CLOCK, clockFrozen);
                return ToggleMessage("时钟冻结", clockFrozen);
            case "time_scale":
                int percent = Number(req, 10, 100);
                Function.Call(Hash.SET_TIME_SCALE, percent / 100f);
                slowMotion = percent != 100;
                return "游戏速度已调到 " + percent + "% 。";
            case "weather":
                if (req.text == null || !WeatherNames.Contains(req.text))
                    throw new ArgumentException("天气名称无效。");
                Function.Call(Hash.CLEAR_OVERRIDE_WEATHER);
                Function.Call(Hash.CLEAR_WEATHER_TYPE_PERSIST);
                weatherFrozen = req.enabled == true;
                Function.Call(weatherFrozen ? Hash.SET_WEATHER_TYPE_NOW_PERSIST : Hash.SET_WEATHER_TYPE_NOW, req.text.ToUpperInvariant());
                return weatherFrozen ? "天气已切换并锁定。" : "天气已切换。";
            case "weather_release":
                Function.Call(Hash.CLEAR_OVERRIDE_WEATHER);
                Function.Call(Hash.CLEAR_WEATHER_TYPE_PERSIST);
                weatherFrozen = false;
                return "已解除天气锁定。";
            case "blackout":
                blackout = Enabled(req);
                Function.Call(Hash.SET_ARTIFICIAL_LIGHTS_STATE, blackout);
                return ToggleMessage("停电", blackout);
            case "wind":
                int wind = Number(req, -1, 100);
                Function.Call(Hash.SET_WIND_SPEED, wind < 0 ? -1f : wind / 100f);
                return "风速已设置。";
            case "traffic":
                return ToggleMessage("道路交通生成", !(noTraffic = !Enabled(req)));
            case "pedestrians":
                return ToggleMessage("行人生成", !(noPeds = !Enabled(req)));
            case "hud":
                return ToggleMessage("HUD 和小地图", !(hiddenHud = !Enabled(req)));
            case "location":
                Vector3 position = player.Position;
                if (req.text == "exact")
                    return string.Format(CultureInfo.InvariantCulture, "{0:F4}|{1:F4}|{2:F4}", position.X, position.Y, position.Z);
                return string.Format(CultureInfo.InvariantCulture, "{0}，坐标 {1:F1}, {2:F1}, {3:F1}。", World.GetStreetName(position), position.X, position.Y, position.Z);
            case "radio":
                if (req.text == null || !Regex.IsMatch(req.text, "^(RADIO_[A-Z0-9_]{1,60}|OFF)$"))
                    throw new ArgumentException("电台代码无效。");
                mobileRadio = req.enabled == true && req.text != "OFF";
                Function.Call(Hash.SET_MOBILE_RADIO_ENABLED_DURING_GAMEPLAY, mobileRadio);
                Function.Call(Hash.SET_RADIO_TO_STATION_NAME, req.text);
                return req.text == "OFF" ? "已关闭电台。" : "电台已切换。";
            case "teleport":
            case "ped_spawn":
            case "bodyguard":
            case "player_model":
            case "object_spawn":
            case "object_clone":
            case "animation":
            case "walk_style":
                BeginTrainerAction(id, req, player);
                return null;
            case "dismiss_peds":
                foreach (Guard guard in guards.ToArray()) ReleaseGuard(guard, false);
                foreach (Ped ped in trainerPeds.Where(ped => ped.Exists()))
                {
                    if (ped.IsInGroup) ped.LeaveGroup();
                    ped.MarkAsNoLongerNeeded();
                }
                trainerPeds.Clear();
                return "已遣散助手召唤的行人和保镖。";
            case "object_visible":
                LastProp().IsVisible = Enabled(req);
                return ToggleMessage("道具显示", req.enabled.Value);
            case "object_freeze":
                LastProp().IsPositionFrozen = Enabled(req);
                return ToggleMessage("道具固定", req.enabled.Value);
            case "object_move":
                LastProp().Position = Coordinates(req);
                return "已移动道具。";
            case "object_delete":
                Prop removed = LastProp();
                removed.Delete();
                trainerProps.Remove(removed);
                lastProp = trainerProps.LastOrDefault(prop => prop.Exists());
                return "已删除上个道具。";
            case "animation_stop":
                if (animationDictionary != null)
                    Function.Call(Hash.STOP_ANIM_TASK, player.Handle, animationDictionary, animationName, 4f);
                animationDictionary = animationName = null;
                return "已停止助手播放的动作。";
            case "weapon_give":
            case "weapon_remove":
            case "weapon_ammo":
            case "infinite_ammo":
                return WeaponCommand(req, player);
            default:
                return null;
        }
    }

    private static void SetVision(string mode)
    {
        if (mode != "normal" && mode != "night" && mode != "thermal")
            throw new ArgumentException("请选择普通、夜视或热成像。");
        Function.Call(Hash.SET_NIGHTVISION, mode == "night");
        Function.Call(Hash.SET_SEETHROUGH, mode == "thermal");
    }

    private static int Slot(Dictionary<string, int> choices, string name, int maximum)
    {
        int slot;
        if (name == null || (!choices.TryGetValue(name, out slot) && !int.TryParse(name, out slot)) || slot < 0 || slot > maximum)
            throw new ArgumentException("该服装部位不存在。");
        return slot;
    }

    private static string SetClothing(Command req, Ped ped)
    {
        bool prop = req.action == "prop_clothing";
        int slot = Slot(prop ? PropSlots : ClothingSlots, req.text ?? "tops", prop ? 7 : 11);
        int count = Function.Call<int>(prop ? Hash.GET_NUMBER_OF_PED_PROP_DRAWABLE_VARIATIONS : Hash.GET_NUMBER_OF_PED_DRAWABLE_VARIATIONS, ped.Handle, slot);
        if (req.action == "clothing_info")
            return string.Format("服装槽 {0} 当前为 {1}，可用款式 {2} 个。", slot, Function.Call<int>(Hash.GET_PED_DRAWABLE_VARIATION, ped.Handle, slot), count);
        int drawable = Number(req, prop ? -1 : 0, count - 1);
        if (drawable == -1)
            Function.Call(Hash.CLEAR_PED_PROP, ped.Handle, slot);
        else
        {
            int texture = req.index ?? 0;
            int textures = Function.Call<int>(prop ? Hash.GET_NUMBER_OF_PED_PROP_TEXTURE_VARIATIONS : Hash.GET_NUMBER_OF_PED_TEXTURE_VARIATIONS, ped.Handle, slot, drawable);
            if (texture < 0 || texture >= Math.Max(1, textures)) throw new ArgumentException("该纹理编号不存在。");
            if (prop)
                Function.Call(Hash.SET_PED_PROP_INDEX, ped.Handle, slot, drawable, texture, true, 0);
            else
                Function.Call(Hash.SET_PED_COMPONENT_VARIATION, ped.Handle, slot, drawable, texture, 0);
        }
        return "服装已更换。";
    }

    private string WeaponCommand(Command req, Ped ped)
    {
        if (req.action == "infinite_ammo")
        {
            bool enabled = Enabled(req);
            if (infiniteAmmoPed != null && infiniteAmmoPed.Exists())
                Function.Call(Hash.SET_PED_INFINITE_AMMO_CLIP, infiniteAmmoPed.Handle, false);
            Function.Call(Hash.SET_PED_INFINITE_AMMO_CLIP, ped.Handle, enabled);
            infiniteAmmoPed = enabled ? ped : null;
            return ToggleMessage("无限弹匣", enabled);
        }
        if (req.action == "weapon_ammo")
        {
            var weapon = ped.Weapons.Current;
            if (weapon == null || weapon.Hash == WeaponHash.Unarmed) throw new ArgumentException("请先切换到要补弹的武器。");
            weapon.Ammo = Number(req, 0, 9999);
            return "弹药已设置。";
        }
        if (req.action == "weapon_remove" && req.model == "all")
        {
            ped.Weapons.RemoveAll();
            return "已移除全部游戏武器。";
        }
        if (req.model == null || !Regex.IsMatch(req.model, "^WEAPON_[A-Z0-9_]+$", RegexOptions.IgnoreCase) || !ped.Weapons.IsWeaponValid(req.model))
            throw new ArgumentException("找不到这件游戏武器。");
        if (req.action == "weapon_give")
        {
            ped.Weapons.Give(req.model, Number(req, 0, 9999, 120), true, true);
            return "游戏武器已添加。";
        }
        Function.Call(Hash.REMOVE_WEAPON_FROM_PED, ped.Handle, Function.Call<uint>(Hash.GET_HASH_KEY, req.model));
        return "游戏武器已移除。";
    }

    private string CarCommand(Command req, Ped player)
    {
        if (pendingTrainerAction != null) return null;
        Vehicle car = TrainerCar(player, req);
        if (car == null) throw new ArgumentException("请先上车，或让我叫一辆车。");
        switch (req.action)
        {
            case "plate":
                if (!ValidPlate(req.text))
                    throw new ArgumentException("车牌支持 1 到 8 个英文字母、数字或空格。");
                if (req.value.HasValue)
                    car.Mods.LicensePlateStyle = (LicensePlateStyle)Number(req, 0, 12);
                car.Mods.LicensePlate = req.text.ToUpperInvariant();
                return "车牌现在是 " + car.Mods.LicensePlate.Trim() + "。";
            case "repair":
                car.Repair();
                return "车辆已修好。";
            case "wash":
                car.Wash();
                return "车辆已清洗。";
            case "flip":
                car.Rotation = new Vector3(0, 0, car.Heading);
                Function.Call(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, car.Handle, 5f);
                return "已扶正车辆。";
            case "vehicle_god":
                car.IsInvincible = Enabled(req);
                return ToggleMessage("车辆无敌", req.enabled.Value);
            case "engine":
                car.IsEngineRunning = Enabled(req);
                return ToggleMessage("发动机", req.enabled.Value);
            case "lock":
                car.LockStatus = Enabled(req) ? VehicleLockStatus.CannotEnter : VehicleLockStatus.Unlocked;
                return req.enabled.Value ? "车辆已上锁。" : "车辆已解锁。";
            case "siren":
                car.IsSirenActive = Enabled(req);
                return ToggleMessage("警笛", req.enabled.Value);
            case "vehicle_doors":
                return ChangeDoors(car, req);
            case "vehicle_lights":
                bool light = Enabled(req);
                if (req.text != "hazard" && req.text != "left" && req.text != "right")
                    throw new ArgumentException("请选择左灯、右灯或双闪。");
                if (req.text != "right") car.IsLeftIndicatorLightOn = light;
                if (req.text != "left") car.IsRightIndicatorLightOn = light;
                return ToggleMessage("所选车灯", light);
            case "vehicle_speed":
                Function.Call(Hash.SET_VEHICLE_FORWARD_SPEED, car.Handle, Number(req, 0, 250) / 3.6f);
                return "已设置车辆速度。";
            case "seat":
                var seat = (VehicleSeat)Number(req, -1, car.PassengerCapacity - 1);
                if (!car.IsSeatFree(seat) && car.GetPedOnSeat(seat) != player) throw new ArgumentException("该座位已有人。");
                player.SetIntoVehicle(car, seat);
                return "已切换座位。";
            case "vehicle_mod":
            case "vehicle_toggle_mod":
            case "vehicle_max":
            case "vehicle_info":
            case "livery":
            case "vehicle_neon":
            case "wheel_type":
            case "window_tint":
            case "vehicle_style_color":
                return VehicleMods(car, req);
            default:
                throw new ArgumentException("不支持这项游戏操作。");
        }
    }

    private static string ChangeDoors(Vehicle car, Command req)
    {
        bool open = Enabled(req);
        VehicleDoorIndex slot;
        if (req.text != "all" && !DoorSlots.TryGetValue(req.text ?? "", out slot))
            throw new ArgumentException("车门位置无效。");
        var choices = req.text == "all" ? DoorSlots.Values.ToArray() : new[] { DoorSlots[req.text] };
        int changed = 0;
        foreach (VehicleDoorIndex door in choices)
        {
            if (!Function.Call<bool>(Hash.GET_IS_DOOR_VALID, car.Handle, (int)door) || car.Doors[door].IsBroken) continue;
            if (open) car.Doors[door].Open(false, false);
            else car.Doors[door].Close(false);
            changed++;
        }
        if (changed == 0) throw new ArgumentException("该车没有可操作的车门。");
        return open ? "已打开选中的车门。" : "已关闭选中的车门。";
    }

    private static string VehicleMods(Vehicle car, Command req)
    {
        var mods = car.Mods;
        mods.InstallModKit();
        switch (req.action)
        {
            case "vehicle_info":
                if (string.IsNullOrEmpty(req.text))
                {
                    Color primary = mods.CustomPrimaryColor;
                    string paint = mods.IsPrimaryColorCustom ? string.Format("{0:X2}{1:X2}{2:X2}", primary.R, primary.G, primary.B) : mods.PrimaryColor.ToString();
                    var engine = mods[VehicleModType.Engine];
                    var suspension = mods[VehicleModType.Suspension];
                    return string.Format("{0}，车牌 {1}，主色 {2}，车辆无敌{3}。引擎 {4}，避震 {5}。当前涂装 {6}，原生涂装共 {7} 款。",
                        car.DisplayName, mods.LicensePlate.Trim(), paint, car.IsInvincible ? "开启" : "关闭",
                        VehicleModLevel(engine), VehicleModLevel(suspension), mods.Livery, mods.LiveryCount);
                }
                var info = mods[Choice<VehicleModType>(req.text)];
                return string.Format("{0} 当前编号 {1}，共 {2} 款，编号从 0 开始。", info.Type, info.Index, info.Count);
            case "vehicle_mod":
                var mod = mods[Choice<VehicleModType>(req.text)];
                if (mod.Type == VehicleModType.None || mod.Count == 0) throw new ArgumentException("该车没有这个改装槽位。");
                mod.Index = Number(req, -1, mod.Count - 1);
                return "改件已设为 " + mod.Index + "。";
            case "vehicle_toggle_mod":
                var toggle = mods[Choice<VehicleToggleModType>(req.text)];
                toggle.IsInstalled = Enabled(req);
                if (toggle.IsInstalled != req.enabled.Value) throw new ArgumentException("该车不支持此升级。");
                return ToggleMessage("升级", toggle.IsInstalled);
            case "vehicle_max":
                MaxPerformance(mods);
                return "已安装该车可用的最高性能改件。";
            case "livery":
                var liveryMod = mods[VehicleModType.Livery];
                if (liveryMod.Count > 0) liveryMod.Index = Number(req, -1, liveryMod.Count - 1);
                else if (mods.LiveryCount > 0) mods.Livery = Number(req, -1, mods.LiveryCount - 1);
                else throw new ArgumentException("该车没有可用涂装。");
                return "涂装已更换。";
            case "wheel_type":
                var wheelType = Choice<VehicleWheelType>(req.text);
                if (!mods.AllowedWheelTypes.Contains(wheelType)) throw new ArgumentException("该车不支持这套轮毂系列。");
                mods.WheelType = wheelType;
                return "轮毂系列已更换。";
            case "window_tint":
                mods.WindowTint = Choice<VehicleWindowTint>(req.text);
                return "车窗贴膜已更换。";
            case "vehicle_neon":
                bool enabled = Enabled(req);
                Color neon;
                if (req.color != null)
                {
                    if (!GetColor(req.color, out neon)) throw new ArgumentException("霓虹灯颜色无效。");
                    mods.NeonLightsColor = neon;
                }
                foreach (VehicleNeonLight side in Enum.GetValues(typeof(VehicleNeonLight)))
                    mods.SetNeonLightsOn(side, enabled);
                return ToggleMessage("底盘霓虹灯", enabled);
            case "vehicle_style_color":
                if (req.text == "tire_smoke")
                {
                    Color smoke;
                    if (!GetColor(req.color, out smoke)) throw new ArgumentException("轮胎烟雾颜色无效。");
                    mods[VehicleToggleModType.TireSmoke].IsInstalled = true;
                    mods.TireSmokeColor = smoke;
                }
                else
                {
                    var paint = (VehicleColor)Number(req, 0, 159);
                    switch (req.text)
                    {
                        case "rim": mods.RimColor = paint; break;
                        case "pearlescent": mods.PearlescentColor = paint; break;
                        case "trim": mods.TrimColor = paint; break;
                        case "dashboard": mods.DashboardColor = paint; break;
                        default: throw new ArgumentException("请选择轮毂、珠光、内饰、仪表台或轮胎烟雾。");
                    }
                }
                return "车辆指定部件颜色已设置。";
            default:
                throw new ArgumentException("该项改装不可用。");
        }
    }

    private static string VehicleModLevel(VehicleMod mod)
    {
        if (mod.Count == 0) return "无可用改件";
        return mod.Index < 0 ? "原厂" : string.Format("第 {0}/{1} 档", mod.Index + 1, mod.Count);
    }

    private Prop LastProp()
    {
        if (lastProp == null || !lastProp.Exists()) throw new ArgumentException("请先召唤一个道具。");
        return lastProp;
    }

    private static Vector3 Coordinates(Command req)
    {
        if (!req.x.HasValue || !req.y.HasValue || !req.z.HasValue ||
            float.IsNaN(req.x.Value) || float.IsNaN(req.y.Value) || float.IsNaN(req.z.Value) ||
            Math.Abs(req.x.Value) > 15000 || Math.Abs(req.y.Value) > 15000 || req.z.Value < -200 || req.z.Value > 2500)
            throw new ArgumentException("请提供有效的游戏坐标。");
        return new Vector3(req.x.Value, req.y.Value, req.z.Value);
    }

    private void BeginTrainerAction(string id, Command req, Ped player)
    {
        var task = new PendingTrainerAction { Id = id, Request = req, Deadline = DateTime.UtcNow.AddSeconds(4) };
        if (req.action == "bodyguard")
        {
            ValidateGuardRecruitment(req, player);
            if (string.IsNullOrWhiteSpace(req.model)) req.model = "s_m_m_highsec_01";
        }
        if (req.action == "teleport")
        {
            if (req.text == "waypoint")
            {
                var marker = World.WaypointBlip;
                if (marker == null || !marker.Exists()) throw new ArgumentException("请先在地图上设置标点。");
                task.Position = marker.Position;
                task.FindGround = true;
            }
            else task.Position = Coordinates(req);
        }
        else if (req.action == "walk_style")
        {
            task.AnimationPed = req.npc_ref != null || (req.target != null && req.target != "player")
                ? SelectNpc(req, player) : player;
            if (req.text != "reset")
            {
                req.model = WalkingClip(req.text);
                Function.Call(Hash.REQUEST_ANIM_SET, req.model);
            }
        }
        else if (req.action == "animation" || req.action == "npc_animation")
        {
            if (req.action == "npc_animation") task.AnimationPed = SelectNpc(req, player, "selected");
            if (req.model == null || req.text == null || !Regex.IsMatch(req.model, "^[a-zA-Z0-9_@]{1,120}$") || !Regex.IsMatch(req.text, "^[a-zA-Z0-9_@]{1,120}$") ||
                !Function.Call<bool>(Hash.DOES_ANIM_DICT_EXIST, req.model))
                throw new ArgumentException("没有找到该动画字典或动作名。");
            Function.Call(Hash.REQUEST_ANIM_DICT, req.model);
        }
        else
        {
            bool obj = req.action == "object_spawn" || req.action == "object_clone";
            if (obj) EnsureSceneCapacity(1);
            if (req.action == "object_clone")
            {
                Prop original = LastProp();
                task.Model = original.Model;
                task.Rotation = original.Rotation;
                req.enabled = original.IsPositionFrozen;
            }
            else
            {
                if (req.model == null || !Regex.IsMatch(req.model, "^[a-zA-Z0-9_-]{1,64}$"))
                    throw new ArgumentException("模型代码无效。");
                task.Model = new Model(req.model);
            }
            if (!task.Model.IsInCdImage || !task.Model.IsValid || (obj ? task.Model.IsPed || task.Model.IsVehicle : !task.Model.IsPed))
                throw new ArgumentException("找不到该模型或模型类型不匹配。");
            if ((req.action == "ped_spawn" || req.action == "bodyguard") && trainerPeds.Count >= 20)
            {
                trainerPeds.RemoveAll(ped => !ped.Exists());
                if (trainerPeds.Count >= 20) throw new ArgumentException("请先遣散现有的助手召唤人物。");
            }
            task.UsesModel = true;
            Function.Call(Hash.REQUEST_MODEL, task.Model.Hash);
        }
        pendingTrainerAction = task;
    }

    private void FinishTrainerAction(Ped player)
    {
        PendingTrainerAction task = pendingTrainerAction;
        Command req = task.Request;
        try
        {
            if (req.call != null && req.call != call) throw new ArgumentException("通话已结束。");
            if (DateTime.UtcNow > task.Deadline) throw new ArgumentException("目标资源还没加载完成，请再试一次。");
            if (Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE)) throw new ArgumentException("正在播放过场，操作已取消。");
            if (task.UsesModel && !task.Model.IsLoaded) return;
            string message;
            switch (req.action)
            {
                case "teleport":
                    if (task.FindGround)
                    {
                        Function.Call(Hash.REQUEST_COLLISION_AT_COORD, task.Position.X, task.Position.Y, 100f);
                        var ground = new OutputArgument();
                        if (!Function.Call<bool>(Hash.GET_GROUND_Z_FOR_3D_COORD, task.Position.X, task.Position.Y, 1000f, ground, false, false)) return;
                        task.Position.Z = ground.GetResult<float>() + 1f;
                    }
                    Entity target = player.CurrentVehicle;
                    if (target == null || !target.Exists()) target = player;
                    target.Position = task.Position;
                    message = "已传送到目标地点。";
                    break;
                case "player_model":
                    if (!Game.Player.ChangeModel(task.Model)) throw new ArgumentException("角色模型切换失败。");
                    message = "已切换玩家角色模型。";
                    break;
                case "doom_event":
                case "doom_duel":
                    message = SpawnDoom(task.Model, req, player);
                    break;
                case "bodyguard":
                    message = RecruitGuards(req, task.Model, player);
                    break;
                case "ped_spawn":
                    var ped = Ped.Create(task.Model, player.Position + player.ForwardVector * 3f, player.Heading);
                    if (ped == null || !ped.Exists()) throw new ArgumentException("人物生成失败。");
                    ped.IsInvincible = req.enabled == true;
                    trainerPeds.Add(ped);
                    Respond(task.Id, true, "人物已生成。", RememberSequenceEntity(ped), "npc");
                    ReleaseTrainerAction();
                    return;
                case "object_clone":
                case "object_spawn":
                    var prop = Prop.Create(task.Model, player.Position + player.ForwardVector * 3f, task.Rotation, true, true);
                    if (prop == null || !prop.Exists()) throw new ArgumentException("道具生成失败。");
                    prop.IsPersistent = true;
                    trainerProps.Add(prop);
                    lastProp = prop;
                    prop.IsPositionFrozen = req.enabled == true;
                    message = "道具已生成。";
                    break;
                case "walk_style":
                    Ped walker = task.AnimationPed == player ? player : RequireNpc(task.AnimationPed);
                    if (walker.CurrentVehicle != null) throw new ArgumentException("请先让角色下车，再调整步态。");
                    if (req.text == "reset")
                    {
                        Function.Call(Hash.RESET_PED_MOVEMENT_CLIPSET, walker.Handle, 0.25f);
                        message = "已请求恢复默认步态。";
                    }
                    else
                    {
                        if (!Function.Call<bool>(Hash.HAS_ANIM_SET_LOADED, req.model)) return;
                        Function.Call(Hash.SET_PED_MOVEMENT_CLIPSET, walker.Handle, req.model, 0.25f);
                        message = "步态资源已加载，已下达切换指令。";
                    }
                    break;
                case "animation":
                case "npc_animation":
                    if (!Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, req.model)) return;
                    if (Function.Call<float>(Hash.GET_ANIM_DURATION, req.model, req.text) <= 0f)
                        throw new ArgumentException("动画字典中没有这个动作。");
                    Ped actor = req.action == "npc_animation" ? RequireNpc(task.AnimationPed) : player;
                    if (task.AnimationPed != null && actor.CurrentVehicle != null)
                        throw new ArgumentException("请先让 NPC 下车，再播放这个动作。");
                    Function.Call(Hash.TASK_PLAY_ANIM, actor.Handle, req.model, req.text, 4f, -4f, -1,
                        req.enabled == true ? 1 : 0, 0f, false, false, false);
                    if (req.action == "animation")
                    {
                        animationDictionary = req.model;
                        animationName = req.text;
                        animationLoop = req.enabled == true;
                    }
                    message = "已发送播放动作的指令。";
                    break;
                default:
                    throw new ArgumentException("动作不可用。");
            }
            Respond(task.Id, true, message);
        }
        catch (Exception error)
        {
            Respond(task.Id, false, error is ArgumentException ? error.Message : "游戏没有完成操作：" + error.GetType().Name);
        }
        ReleaseTrainerAction();
    }

    private void ReleaseTrainerAction()
    {
        var task = pendingTrainerAction;
        pendingTrainerAction = null;
        if (task == null) return;
        if (task.UsesModel) task.Model.MarkAsNoLongerNeeded();
        if (task.Request.action == "walk_style" && task.Request.text != "reset")
            Function.Call(Hash.REMOVE_ANIM_SET, task.Request.model);
        if (task.Request.action == "animation" || task.Request.action == "npc_animation")
            Function.Call(Hash.REMOVE_ANIM_DICT, task.Request.model);
    }

    private sealed class PendingTrainerAction
    {
        public string Id;
        public Command Request;
        public Model Model;
        public bool UsesModel;
        public DateTime Deadline;
        public Vector3 Position;
        public Vector3 Rotation;
        public bool FindGround;
        public Ped AnimationPed;
    }
}
