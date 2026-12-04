using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private sealed class Guard
    {
        public int Number;
        public Ped Ped;
        public Blip Marker;
        public bool Clip;
        public bool Reserve;
        public readonly HashSet<WeaponHash> Unlimited = new HashSet<WeaponHash>();
    }

    private sealed class GuardSeat
    {
        public Guard Guard;
        public Vehicle Car;
        public VehicleSeat Seat;
    }

    private sealed class GuardTransport
    {
        public string Id;
        public string Call;
        public bool Leave;
        public int ExpiresAt;
        public List<GuardSeat> Seats;
    }

    private readonly List<Guard> guards = new List<Guard>();
    private readonly List<Guard> latestGuards = new List<Guard>();
    private GuardTransport guardTransport;
    private int guardSerial;
    private int nextArmoryRefresh;
    private Ped armoryPlayer;
    private bool armoryReserve;
    private readonly HashSet<WeaponHash> allPlayerReserve = new HashSet<WeaponHash>();
    private static readonly WeaponHash[] GuardRandomWeapons = {
        WeaponHash.Pistol, WeaponHash.CombatPistol, WeaponHash.MicroSMG, WeaponHash.SMG,
        WeaponHash.CarbineRifle, WeaponHash.AssaultRifle, WeaponHash.PumpShotgun,
    };

    private void PruneGuards()
    {
        foreach (Guard guard in guards.Where(member => !LiveNpc(member.Ped)).ToArray())
            ReleaseGuard(guard, false);
    }

    private void ValidateGuardRecruitment(Command req, Ped player)
    {
        PruneGuards();
        if (Function.Call<bool>(Hash.GET_MISSION_FLAG))
            throw new ArgumentException("请在故事模式自由活动时招募保镖。");
        int count = Number(req, 1, 7, 1);
        if (guards.Count + count > 7 || player.PedGroup.MemberCount + count > 7)
            throw new ArgumentException("队伍的空位不够，最多能招募七名，剧情队友也会占用队伍位置。");
        if (trainerPeds.Count(ped => ped.Exists() && ped.IsAlive) + count > 20)
            throw new ArgumentException("请先遣散部分助手召唤的人物。");
    }

    private string RecruitGuards(Command req, Model model, Ped player)
    {
        ValidateGuardRecruitment(req, player);
        var recruits = new List<Guard>();
        int count = Number(req, 1, 7, 1);
        try
        {
            for (int i = 0; i < count; i++)
            {
                float side = (i - (count - 1) / 2f) * 1.25f;
                Vector3 position = player.GetOffsetPosition(new Vector3(side, 3.1f + (i % 2) * 1.6f, 0f));
                Ped ped = Ped.Create(model, position, player.Heading);
                if (!LiveNpc(ped))
                {
                    if (ped != null && ped.Exists()) ped.Delete();
                    throw new ArgumentException("保镖模型未生成，或不是可跟随的人类角色。");
                }
                var guard = new Guard { Ped = ped, Number = guardSerial + i + 1 };
                recruits.Add(guard);
                ped.IsPersistent = true;
                ped.IsInvincible = req.enabled == true;
                ped.RelationshipGroup = player.RelationshipGroup;
                JoinGuardGroup(guard, player);
            }
        }
        catch
        {
            foreach (Guard guard in recruits) ReleaseGuard(guard, true);
            throw;
        }
        guardSerial += count;
        guards.AddRange(recruits);
        trainerPeds.AddRange(recruits.Select(guard => guard.Ped));
        latestGuards.Clear();
        latestGuards.AddRange(recruits);
        return "已招募 " + count + " 名保镖，编号 " +
            string.Join("、", recruits.Select(guard => guard.Number)) + "。";
    }

    private static void JoinGuardGroup(Guard guard, Ped player)
    {
        var ped = guard.Ped;
        var group = player.PedGroup;
        if (!Function.Call<bool>(Hash.IS_PED_GROUP_MEMBER, ped.Handle, group.Handle))
        {
            group.Add(ped, false);
            if (!Function.Call<bool>(Hash.IS_PED_GROUP_MEMBER, ped.Handle, group.Handle))
                throw new ArgumentException("游戏没有把保镖加入队伍。");
        }
        Function.Call(Hash.SET_PED_NEVER_LEAVES_GROUP, ped.Handle, true);
    }

    private void ReleaseGuard(Guard guard, bool delete)
    {
        if (guard.Marker != null && guard.Marker.Exists()) guard.Marker.Delete();
        Ped ped = guard.Ped;
        if (ped != null && ped.Exists())
        {
            ClearAmmoReserve(ped, guard.Unlimited, false);
            if (guard.Clip) Function.Call(Hash.SET_PED_INFINITE_AMMO_CLIP, ped.Handle, false);
            if (ped.IsInGroup) ped.LeaveGroup();
            if (delete) ped.Delete();
            else
            {
                if (ped.IsAlive && ped.CurrentVehicle == null) Function.Call(Hash.CLEAR_PED_TASKS, ped.Handle);
                ped.MarkAsNoLongerNeeded();
            }
        }
        guards.Remove(guard);
        latestGuards.Remove(guard);
        trainerPeds.Remove(ped);
    }

    private Guard[] GuardTargets(string target)
    {
        PruneGuards();
        Guard[] result;
        switch ((target ?? "all").ToLowerInvariant())
        {
            case "all": result = guards.ToArray(); break;
            case "new": result = latestGuards.ToArray(); break;
            case "last": result = guards.Skip(Math.Max(0, guards.Count - 1)).ToArray(); break;
            default:
                if (!int.TryParse(target, out int number))
                    throw new ArgumentException("请指定全体、刚招募的一批、最后一名或具体保镖编号。");
                result = guards.Where(guard => guard.Number == number).ToArray();
                break;
        }
        if (result.Length == 0) throw new ArgumentException("没有找到指定的助手保镖。");
        return result;
    }

    private string GuardStatus(Command req)
    {
        PruneGuards();
        if (guards.Count == 0) return "当前没有助手保镖。";
        var selected = GuardTargets(req.target);
        return selected.Length + " 名保镖。 " + string.Join("；", selected.Select(guard =>
        {
            Ped ped = guard.Ped;
            var loadout = OwnedWeapons(ped);
            return guard.Number + "号，生命 " + ped.Health + "、护甲 " + ped.Armor +
                "、" + (ped.CurrentVehicle == null ? "车外" : "车内") + "、武器 " +
                (loadout.Length == 0 ? "无" : string.Join("/", loadout.Take(5))) +
                (guard.Reserve ? "、无限备弹" : "") + (guard.Clip ? "、无需换弹" : "");
        })) + "。";
    }

    private string GuardOptions(Command req)
    {
        var selected = GuardTargets(req.target);
        string option = req.text ?? "";
        switch (option)
        {
            case "god":
            case "drop_weapon":
            case "blip":
            case "driveby":
            case "critical_hits":
                bool enabled = Enabled(req);
                foreach (Guard guard in selected)
                {
                    Ped ped = guard.Ped;
                    switch (option)
                    {
                        case "god": ped.IsInvincible = enabled; break;
                        case "drop_weapon": Function.Call(Hash.SET_PED_DROPS_WEAPONS_WHEN_DEAD, ped.Handle, enabled); break;
                        case "driveby":
                            if (enabled) GiveGuardWeapon(ped, WeaponHash.MicroSMG, 120, false);
                            Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, ped.Handle, 2, enabled);
                            break;
                        case "critical_hits": Function.Call(Hash.SET_PED_SUFFERS_CRITICAL_HITS, ped.Handle, enabled); break;
                        case "blip":
                            if (enabled && (guard.Marker == null || !guard.Marker.Exists()))
                            {
                                guard.Marker = ped.AddBlip();
                                if (guard.Marker != null && guard.Marker.Exists())
                                {
                                    guard.Marker.Color = BlipColor.Green;
                                    guard.Marker.Name = "Bodyguard " + guard.Number;
                                }
                            }
                            else if (!enabled && guard.Marker != null && guard.Marker.Exists()) guard.Marker.Delete();
                            break;
                    }
                }
                return ToggleMessage(selected.Length + " 名保镖的" + new Dictionary<string, string> {
                    {"god", "无敌"}, {"drop_weapon", "掉落武器"}, {"driveby", "随车射击"}, {"critical_hits", "暴击伤害"}, {"blip", "地图标记"}
                }[option], enabled);
            case "health":
                int health = Number(req, 1, 1000);
                foreach (Guard guard in selected)
                {
                    if (guard.Ped.MaxHealth < health) guard.Ped.MaxHealth = health;
                    guard.Ped.Health = health;
                }
                return selected.Length + " 名保镖生命值已设置，游戏读回 " +
                    string.Join("、", selected.Select(guard => guard.Ped.Health)) + "。";
            case "armor":
                int armor = Number(req, 0, 100, 100);
                foreach (Guard guard in selected) guard.Ped.Armor = armor;
                return selected.Length + " 名保镖护甲已设置，游戏读回 " +
                    string.Join("、", selected.Select(guard => guard.Ped.Armor)) + "。";
            case "money":
                int money = Number(req, 0, 100000);
                foreach (Guard guard in selected) Function.Call(Hash.SET_PED_MONEY, guard.Ped.Handle, money);
                return "保镖携带现金读回 " + string.Join("、", selected.Select(guard =>
                    Function.Call<int>(Hash.GET_PED_MONEY, guard.Ped.Handle))) + "。";
            default: throw new ArgumentException("保镖设置支持无敌、生命、护甲、金钱、地图标记、掉落武器、暴击伤害和随车射击。");
        }
    }

    private string GuardTask(string id, Command req, Ped player)
    {
        var selected = GuardTargets(req.target);
        string task = req.text ?? "";
        if (task == "dismiss")
        {
            foreach (Guard guard in selected) ReleaseGuard(guard, false);
            return "已遣散 " + selected.Length + " 名保镖。";
        }
        if (task == "board" || task == "leave")
            return StartGuardTransport(id, req, selected, player, task == "leave");

        if (task == "drive")
        {
            var marker = World.WaypointBlip;
            if (marker == null || !marker.Exists()) throw new ArgumentException("请先在地图上设置驾驶目的地。");
            if (selected.Length != 1) throw new ArgumentException("请指定一名坐在司机位的保镖。");
            Ped driver = selected[0].Ped;
            Vehicle car = driver.CurrentVehicle;
            if (car == null || car.Driver != driver) throw new ArgumentException("该保镖需要先坐上司机位。");
            Vector3 destination = marker.Position;
            int speed = Number(req, 10, 145, 45);
            int style = req.index ?? 0;
            if (style < 0 || style > 3) throw new ArgumentException("驾驶风格编号为 0 到 3。");
            int[] flags = { 786603, 1074528293, 786468, 786599 };
            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE, driver.Handle, car.Handle,
                destination.X, destination.Y, destination.Z, speed / 3.6f, flags[style], 14f);
            return "已命令 " + selected[0].Number + " 号保镖开往地图标点。";
        }

        if (task == "select")
        {
            if (selected.Length != 1) throw new ArgumentException("请选择一名保镖。");
            selectedNpc = selected[0].Ped;
            return "已选中 " + selected[0].Number + " 号保镖，可以继续安排单人动作或服装。";
        }
        if (task == "dance")
        {
            if (selected.Any(guard => guard.Ped.CurrentVehicle != null))
                throw new ArgumentException("请先让保镖下车再跳舞。");
            StartDance(id, req, selected.Select(guard => guard.Ped).ToArray());
            return null;
        }
        string scenario;
        NpcScenarios.TryGetValue(task, out scenario);
        if (scenario == null && !new[] { "follow", "defend", "wait", "recall", "cancel", "fight", "flee",
            "hands_up", "look", "walk_to", "wander" }.Contains(task))
            throw new ArgumentException("请选择动作目录里的保镖指令。");
        if (selected.Any(guard => guard.Ped.CurrentVehicle != null))
            throw new ArgumentException("请先让这些保镖下车，再安排步行动作。");
        Ped opponent = task == "fight" ? RequireNpc(selectedNpc) : null;
        if (opponent != null && guards.Any(guard => guard.Ped == opponent))
            throw new ArgumentException("请选择队外的游戏 NPC 作为交战目标。");
        if (task == "follow" || task == "defend" || task == "recall")
        {
            int outside = selected.Count(guard => !Function.Call<bool>(Hash.IS_PED_GROUP_MEMBER, guard.Ped.Handle, player.PedGroup.Handle));
            if (player.PedGroup.MemberCount + outside > 7)
                throw new ArgumentException("玩家队伍没有足够空位让这些保镖重新跟随。");
        }
        Vector3 destinationOnFoot = task == "walk_to" ? Coordinates(req) : default(Vector3);
        for (int i = 0; i < selected.Length; i++)
        {
            Guard guard = selected[i];
            Ped ped = guard.Ped;
            if (task == "wait" || task == "flee" || task == "wander" || task == "walk_to" || scenario != null)
            {
                Function.Call(Hash.SET_PED_NEVER_LEAVES_GROUP, ped.Handle, false);
                if (ped.IsInGroup) ped.LeaveGroup();
            }
            if (scenario != null)
            {
                Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, ped.Handle, scenario, 0, true);
                continue;
            }
            switch (task)
            {
                case "recall":
                    ped.Position = player.GetOffsetPosition(new Vector3((i - (selected.Length - 1) / 2f) * 1.2f, -2.5f, 0f));
                    goto case "follow";
                case "follow":
                case "defend":
                    Function.Call(Hash.CLEAR_PED_TASKS, ped.Handle);
                    JoinGuardGroup(guard, player);
                    if (task == "defend")
                        Function.Call(Hash.TASK_COMBAT_HATED_TARGETS_AROUND_PED, ped.Handle, 18f, 0);
                    break;
                case "wait": Function.Call(Hash.TASK_STAND_STILL, ped.Handle, -1); break;
                case "cancel": Function.Call(Hash.CLEAR_PED_TASKS, ped.Handle); break;
                case "fight": Function.Call(Hash.TASK_COMBAT_PED, ped.Handle, opponent.Handle, 0, 16); break;
                case "flee": Function.Call(Hash.TASK_SMART_FLEE_PED, ped.Handle, player.Handle, 70f, 12000, false, false); break;
                case "hands_up": Function.Call(Hash.TASK_HANDS_UP, ped.Handle, 8000, player.Handle, -1, true); break;
                case "look": Function.Call(Hash.TASK_LOOK_AT_ENTITY, ped.Handle, player.Handle, 5000, 0, 2); break;
                case "wander": Function.Call(Hash.TASK_WANDER_STANDARD, ped.Handle, 10f, 10); break;
                case "walk_to": Function.Call(Hash.TASK_FOLLOW_NAV_MESH_TO_COORD, ped.Handle,
                    destinationOnFoot.X, destinationOnFoot.Y, destinationOnFoot.Z, 2f, -1, 1f, 0, 0f); break;
            }
        }
        return "已向 " + selected.Length + " 名保镖下达该指令。";
    }

    private string StartGuardTransport(string id, Command req, Guard[] selected, Ped player, bool leave)
    {
        if (guardTransport != null || npcSeatTask != null)
            throw new ArgumentException("已有 NPC 上下车动作正在等待游戏确认。");
        var assignments = new List<GuardSeat>();
        if (leave)
        {
            foreach (Guard guard in selected)
            {
                Vehicle car = guard.Ped.CurrentVehicle;
                if (car == null) continue;
                if (car.Speed > 1f) throw new ArgumentException("请先停稳保镖所在车辆。");
                assignments.Add(new GuardSeat { Guard = guard, Car = car });
            }
            if (assignments.Count == 0) return "指定保镖都已在车外。";
        }
        else
        {
            Vehicle car = TrainerCar(player, req);
            if (car == null || !car.Exists() || car.Speed > 1f)
                throw new ArgumentException("请先停稳当前车辆，或让助手召唤一辆停稳的车。");
            if (req.index.HasValue && selected.Length != 1)
                throw new ArgumentException("指定座位时只能选一名保镖。");
            int passengers = Function.Call<int>(Hash.GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS, car.Handle);
            if (req.index.HasValue && (req.index < -1 || req.index >= passengers))
                throw new ArgumentException("这辆车没有该座位。");
            var seats = req.index.HasValue
                ? new[] { req.index.Value }
                : Enumerable.Range(0, Math.Max(0, passengers)).ToArray();
            var free = new Queue<int>(seats.Where(seat =>
                Function.Call<bool>(Hash.IS_VEHICLE_SEAT_FREE, car.Handle, seat, true)));
            foreach (Guard guard in selected)
            {
                if (guard.Ped.CurrentVehicle == car) continue;
                if (guard.Ped.CurrentVehicle != null) throw new ArgumentException("请让目标保镖先离开原来的车辆。");
                if (free.Count == 0) throw new ArgumentException("车辆没有足够空座给这些保镖。");
                assignments.Add(new GuardSeat { Guard = guard, Car = car, Seat = (VehicleSeat)free.Dequeue() });
            }
            if (assignments.Count == 0) return "指定保镖都已在这辆车内。";
        }
        foreach (GuardSeat item in assignments)
        {
            Ped ped = item.Guard.Ped;
            if (leave) Function.Call(Hash.TASK_LEAVE_VEHICLE, ped.Handle, item.Car.Handle, 0);
            else Function.Call(Hash.TASK_ENTER_VEHICLE, ped.Handle, item.Car.Handle, 6000, (int)item.Seat, 2f, 1, 0);
        }
        guardTransport = new GuardTransport {
            Id = id, Call = req.call, Leave = leave, ExpiresAt = Game.GameTime + 4750, Seats = assignments
        };
        return null;
    }

    private void UpdateGuardTransport()
    {
        var task = guardTransport;
        if (task == null) return;
        bool cancelled = task.Call != null && task.Call != call;
        var completed = task.Seats.Where(item => GuardSeatConfirmed(item, task.Leave)).ToArray();
        if (!cancelled && completed.Length < task.Seats.Count && Game.GameTime < task.ExpiresAt) return;
        if (!cancelled && !task.Leave && completed.Length < task.Seats.Count)
        {
            foreach (var item in task.Seats.Except(completed))
            {
                var ped = item.Guard.Ped;
                var car = item.Car;
                if (!CanSeatNearbyPed(ped, car, item.Seat)) continue;
                Function.Call(Hash.CLEAR_PED_TASKS, ped.Handle);
                ped.SetIntoVehicle(car, item.Seat);
            }
            completed = task.Seats.Where(item => GuardSeatConfirmed(item, false)).ToArray();
        }
        guardTransport = null;
        foreach (var item in task.Seats.Except(completed))
            if (LiveNpc(item.Guard.Ped)) Function.Call(Hash.CLEAR_PED_TASKS, item.Guard.Ped.Handle);
        bool success = !cancelled && completed.Length == task.Seats.Count;
        Respond(task.Id, success, "游戏已确认 " + completed.Length + "/" + task.Seats.Count +
            " 名保镖" + (task.Leave ? "下车" : "进入指定座位") + (cancelled ? "，通话已结束。" : "。"));
    }

    private static bool GuardSeatConfirmed(GuardSeat item, bool leaving)
    {
        Ped ped = item.Guard.Ped;
        if (!LiveNpc(ped)) return false;
        return leaving ? ped.CurrentVehicle == null :
            IsPedInSeat(ped, item.Car, item.Seat);
    }

    private static WeaponHash[] OwnedWeapons(Ped ped)
    {
        return ped.Weapons.GetAllWeaponHashes().Where(hash => hash != WeaponHash.Unarmed &&
            Function.Call<bool>(Hash.IS_WEAPON_VALID, (uint)hash)).Distinct().ToArray();
    }

    private static WeaponHash GuardWeaponHash(string code)
    {
        if (code == null || !Regex.IsMatch(code, @"^WEAPON_[A-Z0-9_]{1,85}$", RegexOptions.IgnoreCase))
            throw new ArgumentException("请指定有效的游戏武器名称。");
        var hash = (WeaponHash)Function.Call<uint>(Hash.GET_HASH_KEY, code);
        if (hash == WeaponHash.Unarmed || !Function.Call<bool>(Hash.IS_WEAPON_VALID, (uint)hash))
            throw new ArgumentException("游戏中找不到该武器。");
        return hash;
    }

    private static bool HasWeapon(Ped ped, WeaponHash hash)
    {
        return Function.Call<bool>(Hash.HAS_PED_GOT_WEAPON, ped.Handle, (uint)hash, false);
    }

    private static bool GiveGuardWeapon(Ped ped, WeaponHash hash, int ammo, bool select)
    {
        ped.Weapons.Give(hash, ammo, select, true);
        return HasWeapon(ped, hash);
    }

    private string GuardWeapons(Command req)
    {
        var selected = GuardTargets(req.target);
        string mode = req.text ?? "give";
        bool giving = mode == "give" || mode == "random";
        switch (mode)
        {
            case "give":
            case "random":
            case "remove":
            case "select":
            case "ammo":
                WeaponHash? hash = req.model == null || req.model == "all" || mode == "random"
                    ? (WeaponHash?)null : GuardWeaponHash(req.model);
                if ((mode == "give" || mode == "select") && !hash.HasValue)
                    throw new ArgumentException("请指定给保镖操作的武器。");
                int ammo = giving || mode == "ammo" ? Number(req, 0, 9999, 120) : 0;
                int affected = 0;
                foreach (Guard guard in selected)
                {
                    Ped ped = guard.Ped;
                    if (giving)
                    {
                        var issued = mode == "random" ? GuardRandomWeapons[random.Next(GuardRandomWeapons.Length)] : hash.Value;
                        if (GiveGuardWeapon(ped, issued, ammo, req.enabled != false)) affected++;
                        if (guard.Reserve) ApplyAmmoReserve(ped, guard.Unlimited);
                    }
                    else if (mode == "select")
                    {
                        if (!HasWeapon(ped, hash.Value)) continue;
                        Function.Call(Hash.SET_CURRENT_PED_WEAPON, ped.Handle, (uint)hash.Value, true);
                        if (ped.Weapons.Current.Hash == hash.Value) affected++;
                    }
                    else if (mode == "remove")
                    {
                        if (hash.HasValue) Function.Call(Hash.REMOVE_WEAPON_FROM_PED, ped.Handle, (uint)hash.Value);
                        else ped.Weapons.RemoveAll();
                        if (hash.HasValue ? !HasWeapon(ped, hash.Value) : OwnedWeapons(ped).Length == 0) affected++;
                    }
                    else
                    {
                        var hashes = hash.HasValue ? new[] { hash.Value }.Where(item => HasWeapon(ped, item)).ToArray()
                            : OwnedWeapons(ped);
                        if (hashes.Length == 0) continue;
                        foreach (var item in hashes) Function.Call(Hash.SET_PED_AMMO, ped.Handle, (uint)item, ammo, false);
                        affected++;
                    }
                }
                if (affected == 0) throw new ArgumentException("游戏未确认该武器操作，请先核对保镖的装备。");
                return mode == "ammo"
                    ? "已向 " + affected + "/" + selected.Length + " 名持有指定武器的保镖下达补弹指令。"
                    : "游戏已确认 " + affected + "/" + selected.Length + " 名保镖完成武器操作。";
            case "infinite_reserve":
            case "infinite_clip":
                bool enabled = Enabled(req);
                foreach (Guard guard in selected)
                {
                    if (mode == "infinite_clip")
                    {
                        Function.Call(Hash.SET_PED_INFINITE_AMMO_CLIP, guard.Ped.Handle, enabled);
                        guard.Clip = enabled;
                    }
                    else
                    {
                        guard.Reserve = enabled;
                        if (enabled) ApplyAmmoReserve(guard.Ped, guard.Unlimited);
                        else ClearAmmoReserve(guard.Ped, guard.Unlimited, false);
                    }
                }
                return ToggleMessage(selected.Length + " 名保镖的" + (mode == "infinite_clip" ? "无限弹匣" : "无限备用弹药"), enabled);
            default: throw new ArgumentException("保镖武器支持配发、随机配发、收回、切换、补弹和无限弹药。");
        }
    }

    private static int ApplyAmmoReserve(Ped ped, HashSet<WeaponHash> tracked)
    {
        var owned = OwnedWeapons(ped);
        foreach (var gone in tracked.Except(owned).ToArray())
        {
            Function.Call(Hash.SET_PED_INFINITE_AMMO, ped.Handle, false, (uint)gone);
            tracked.Remove(gone);
        }
        foreach (var hash in owned)
            if (tracked.Add(hash)) Function.Call(Hash.SET_PED_INFINITE_AMMO, ped.Handle, true, (uint)hash);
        return owned.Length;
    }

    private void ClearAmmoReserve(Ped ped, HashSet<WeaponHash> tracked, bool keepIndividual)
    {
        if (ped != null && ped.Exists())
            foreach (var hash in tracked)
            {
                bool keep = keepIndividual && unlimitedReserve.TryGetValue((uint)hash, out Ped owner) && owner == ped;
                Function.Call(Hash.SET_PED_INFINITE_AMMO, ped.Handle, keep, (uint)hash);
            }
        tracked.Clear();
    }

    private string PlayerArmory(Command req, Ped player)
    {
        switch (req.text ?? "status")
        {
            case "status":
                return "已持有 " + OwnedWeapons(player).Length + " 件武器，全武器无限备弹" +
                    (armoryReserve ? "开启" : "关闭") + "，无限弹匣" +
                    (infiniteAmmoPed == player ? "开启" : "关闭") + "。";
            case "list":
                var names = OwnedWeapons(player);
                return names.Length == 0 ? "当前没有游戏武器。" : "武器库存 " + string.Join("、", names) + "。";
            case "infinite_reserve":
                armoryReserve = Enabled(req);
                ClearAmmoReserve(armoryPlayer, allPlayerReserve, true);
                armoryPlayer = armoryReserve ? player : null;
                int affected = armoryReserve ? ApplyAmmoReserve(player, allPlayerReserve) : 0;
                return armoryReserve ? "已给 " + affected + " 件已持有武器开启无限备用弹药，后来拿到的武器会自动覆盖。"
                    : "已关闭全武器无限备用弹药。";
            case "infinite_clip":
                req.action = "infinite_ammo";
                return WeaponCommand(req, player);
            case "give":
                int ammo = Number(req, 0, 9999, 120);
                var known = Enum.GetValues(typeof(WeaponHash)).Cast<WeaponHash>().Distinct()
                    .Where(hash => hash != WeaponHash.Unarmed && Function.Call<bool>(Hash.IS_WEAPON_VALID, (uint)hash));
                int issued = 0;
                foreach (var hash in known)
                    if (!HasWeapon(player, hash) && GiveGuardWeapon(player, hash, ammo, false)) issued++;
                if (armoryReserve) ApplyAmmoReserve(player, allPlayerReserve);
                return "已发放 " + issued + " 件新武器，游戏当前库存 " + OwnedWeapons(player).Length + " 件。";
            case "refill":
                int refilled = 0;
                using (var limit = new OutputArgument())
                    foreach (var hash in OwnedWeapons(player))
                    {
                        int max;
                        if (req.value.HasValue) max = Number(req, 0, 9999);
                        else if (Function.Call<bool>(Hash.GET_MAX_AMMO, player.Handle, (uint)hash, limit))
                            max = limit.GetResult<int>();
                        else continue;
                        Function.Call(Hash.SET_PED_AMMO, player.Handle, (uint)hash, max, false);
                        refilled++;
                    }
                return "已给 " + refilled + " 件持有武器设置弹药。";
            case "select":
                WeaponHash weapon = GuardWeaponHash(req.model);
                if (!HasWeapon(player, weapon)) throw new ArgumentException("你还没有这件武器。");
                Function.Call(Hash.SET_CURRENT_PED_WEAPON, player.Handle, (uint)weapon, true);
                return player.Weapons.Current.Hash == weapon ? "已切换到 " + weapon + "。" : "已请求切换，游戏尚未确认。";
            default: throw new ArgumentException("请选择武器库存、全武器补弹、无限备弹、无限弹匣、发放全武器或切换指定武器。");
        }
    }

    private void UpdateGuardArmory(Ped player)
    {
        UpdateGuardTransport();
        if (Game.GameTime < nextArmoryRefresh) return;
        nextArmoryRefresh = Game.GameTime + 850;
        PruneGuards();
        if (armoryReserve)
        {
            if (armoryPlayer != player)
            {
                ClearAmmoReserve(armoryPlayer, allPlayerReserve, true);
                armoryPlayer = player;
            }
            ApplyAmmoReserve(player, allPlayerReserve);
        }
        foreach (Guard guard in guards.Where(member => member.Reserve))
            ApplyAmmoReserve(guard.Ped, guard.Unlimited);
    }

    private void ResetGuardArmory()
    {
        ClearAmmoReserve(armoryPlayer, allPlayerReserve, true);
        foreach (Guard guard in guards.ToArray()) ReleaseGuard(guard, false);
    }
}
