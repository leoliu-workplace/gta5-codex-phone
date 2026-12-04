using System;
using System.Collections.Generic;
using System.Linq;
using GTA;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private static readonly Dictionary<string, string> NpcScenarios =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "phone", "WORLD_HUMAN_STAND_MOBILE" },
            { "dance", "WORLD_HUMAN_PARTYING" },
            { "cheer", "WORLD_HUMAN_CHEERING" },
            { "sit", "WORLD_HUMAN_PICNIC" },
            { "relax", "WORLD_HUMAN_HANG_OUT_STREET" },
            { "coffee", "WORLD_HUMAN_AA_COFFEE" },
            { "smoke", "WORLD_HUMAN_SMOKING" },
            { "photos", "WORLD_HUMAN_PAPARAZZI" }
        };

    private Ped selectedNpc;
    private Ped companionNpc;
    private NpcSeatTask npcSeatTask;

    private sealed class NpcSeatTask
    {
        public string Id;
        public string Call;
        public Ped Ped;
        public Vehicle Car;
        public VehicleSeat Seat;
        public bool Leaving;
        public DateTime Deadline;
    }

    private static bool LiveNpc(Ped ped)
    {
        return ped != null && ped.Exists() && ped.IsAlive && ped.IsHuman && !ped.IsPlayer;
    }

    private bool CanControlNpc(Ped ped)
    {
        return LiveNpc(ped) && (ped == companionNpc || trainerPeds.Contains(ped) ||
            (!Function.Call<bool>(Hash.IS_ENTITY_A_MISSION_ENTITY, ped.Handle) && !ped.IsPersistent));
    }

    private Ped RequireNpc(Ped ped)
    {
        if (!CanControlNpc(ped))
            throw new ArgumentException("该人物已离开，或由游戏任务控制。请重新选一名 NPC。");
        return ped;
    }

    private Ped SelectNpc(Command req, Ped player, string fallback = "nearest")
    {
        if (req.npc_ref != null) return RequireNpc(ResolveSequenceEntity<Ped>(req.npc_ref, "NPC"));
        string target = (req.target ?? fallback).ToLowerInvariant();
        switch (target)
        {
            case "companion": return RequireNpc(companionNpc);
            case "selected": return RequireNpc(selectedNpc);
            case "last": return RequireNpc(trainerPeds.LastOrDefault(CanControlNpc));
            case "nearest":
            case "nearest_woman":
                int radius = req.action == "npc_select" ? Number(req, 3, 35, 20) : 20;
                var models = req.action == "npc_select" && !string.IsNullOrWhiteSpace(req.model)
                    ? new[] { new Model(req.model) } : new Model[0];
                var position = player.Position;
                var nearest = World.GetNearbyPeds(player, radius, models)
                    .Where(ped => CanControlNpc(ped) && ped.CurrentVehicle == null &&
                        (target != "nearest_woman" || !Function.Call<bool>(Hash.IS_PED_MALE, ped.Handle)))
                    .OrderBy(ped => (ped.Position - position).LengthSquared()).FirstOrDefault();
                if (nearest == null)
                    throw new ArgumentException("附近没有合适的步行 NPC。也可以先召唤一个人物再指定她。");
                return nearest;
            default:
                throw new ArgumentException("人物目标可选 nearby 对应 nearest、nearest_woman、selected、last 或 companion。");
        }
    }

    private string NpcStatus(Ped player)
    {
        if (!LiveNpc(selectedNpc) && !LiveNpc(companionNpc))
            return "当前没有选中的 NPC，也没有约会同伴。";
        var parts = new List<string>();
        if (LiveNpc(selectedNpc))
            parts.Add("已选中一名 NPC，距离 " + Math.Round((selectedNpc.Position - player.Position).Length()) + " 米");
        if (LiveNpc(companionNpc))
            parts.Add("约会同伴" + (companionNpc.CurrentVehicle == null ? "在车外" : "已在车内"));
        return string.Join("，", parts) + "。";
    }

    private string SetCompanion(Command req, Ped player)
    {
        if (!Enabled(req))
        {
            if (CanControlNpc(companionNpc))
                Function.Call(Hash.CLEAR_PED_TASKS, companionNpc.Handle);
            companionNpc = null;
            return "已取消约会同伴。";
        }
        var ped = SelectNpc(req, player, CanControlNpc(selectedNpc) ? "selected" : "nearest_woman");
        if (ped.CurrentVehicle != null)
            throw new ArgumentException("请在 NPC 下车后再设置为同伴。");
        if (companionNpc != ped && CanControlNpc(companionNpc))
            Function.Call(Hash.CLEAR_PED_TASKS, companionNpc.Handle);
        selectedNpc = companionNpc = ped;
        FollowNpc(ped, player);
        return "已设为剧情约会同伴，她会跟着你。可以继续说让女朋友上副驾、下车或在这里等。";
    }

    private static void FollowNpc(Ped npc, Ped player)
    {
        Function.Call(Hash.TASK_FOLLOW_TO_OFFSET_OF_ENTITY, npc.Handle, player.Handle, 0.8f, -1.6f, 0f, 2f, -1, 1.5f, true);
    }

    private string NpcAction(string id, Command req, Ped player)
    {
        string task = (req.text ?? "").ToLowerInvariant();
        if (task == "ride" || task == "leave")
        {
            if (req.target == "all_spawned") throw new ArgumentException("上车和下车请指定一名 NPC。");
            return BeginNpcSeatTask(id, req, player, SelectNpc(req, player, "selected"), task == "leave");
        }
        var targets = req.target == "all_spawned"
            ? trainerPeds.Where(CanControlNpc).ToArray()
            : new[] { SelectNpc(req, player, "selected") };
        if (targets.Length == 0) throw new ArgumentException("没有助手召唤的人物可分配任务。");
        string scenario;
        if (!NpcScenarios.TryGetValue(task, out scenario) && task != "follow" && task != "wait" &&
            task != "look" && task != "wander" && task != "hands_up" && task != "walk_to" &&
            task != "flee" && task != "cancel")
            throw new ArgumentException("请选择跟随、等候、看向你、闲逛、举手、走到坐标、离开或目录里的动作。");
        var destination = task == "walk_to" ? Coordinates(req) : default(GTA.Math.Vector3);
        if (task != "cancel" && task != "look" && targets.Any(npc => npc.CurrentVehicle != null))
            throw new ArgumentException("请先让目标下车，再分配步行动作。");
        if (task == "dance")
        {
            StartDance(id, req, targets);
            return null;
        }
        foreach (var npc in targets)
        {
            if (scenario != null)
            {
                Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, npc.Handle, scenario, 0, true);
                continue;
            }
            switch (task)
            {
                case "follow": FollowNpc(npc, player); break;
                case "wait": Function.Call(Hash.TASK_STAND_STILL, npc.Handle, -1); break;
                case "look": Function.Call(Hash.TASK_LOOK_AT_ENTITY, npc.Handle, player.Handle, 5000, 0, 2); break;
                case "wander": Function.Call(Hash.TASK_WANDER_STANDARD, npc.Handle, 10f, 10); break;
                case "hands_up": Function.Call(Hash.TASK_HANDS_UP, npc.Handle, 8000, player.Handle, -1, true); break;
                case "walk_to": Function.Call(Hash.TASK_FOLLOW_NAV_MESH_TO_COORD, npc.Handle, destination.X, destination.Y,
                    destination.Z, 1.2f, 20000, 1f, 0, 0f); break;
                case "flee": Function.Call(Hash.TASK_SMART_FLEE_PED, npc.Handle, player.Handle, 35f, 12000, false, false); break;
                case "cancel": Function.Call(Hash.CLEAR_PED_TASKS, npc.Handle); break;
            }
        }
        return "已为 " + targets.Length + " 名 NPC " + (task == "cancel" ? "取消动作。" : "发出动作指令。");
    }

    private string BeginNpcSeatTask(string id, Command req, Ped player, Ped npc, bool leaving)
    {
        if (npcSeatTask != null || guardTransport != null)
            throw new ArgumentException("已有 NPC 正在上车或下车，请稍等。");
        Vehicle car = leaving ? npc.CurrentVehicle : TrainerCar(player, req);
        if (leaving && req.car_ref != null && car != ResolveSequenceEntity<Vehicle>(req.car_ref, "车辆"))
            throw new ArgumentException("该 NPC 没坐在指定车辆里。");
        if (car == null || !car.Exists())
            throw new ArgumentException(leaving ? "这名 NPC 当前在车外。" : "请先上你的车，或让助手召唤一辆。");
        if (car.Speed > 2.0f) throw new ArgumentException("请先把车辆停稳。");
        if ((npc.Position - car.Position).Length() > 18f) throw new ArgumentException("NPC 离车太远，请开近后再让对方上车。");

        VehicleSeat seat = VehicleSeat.Passenger;
        if (!leaving)
        {
            if (npc.CurrentVehicle != null && npc.CurrentVehicle != car)
                throw new ArgumentException("这名 NPC 在另一辆车里，请先让对方下车。");
            if (req.index.HasValue)
                seat = (VehicleSeat)NumberForNpcSeat(req.index.Value, car.PassengerCapacity);
            else if (!car.IsSeatFree(seat) && car.GetPedOnSeat(seat) != npc)
            {
                var free = Enumerable.Range(0, car.PassengerCapacity).Select(number => (VehicleSeat)number)
                    .Where(candidate => car.IsSeatFree(candidate) || car.GetPedOnSeat(candidate) == npc).ToArray();
                if (free.Length == 0) throw new ArgumentException("车上没有空的乘客座位。");
                seat = free[0];
            }
            if (IsPedInSeat(npc, car, seat))
            {
                Respond(id, true, "游戏已确认这名 NPC 已在指定乘客座位上。", phase: "seated");
                return null;
            }
            if (!car.IsSeatFree(seat)) throw new ArgumentException("所选座位已经有人。");
            if (npc.CurrentVehicle == car)
                npc.SetIntoVehicle(car, seat);
            else
            {
                Function.Call(Hash.CLEAR_PED_TASKS, npc.Handle);
                Function.Call(Hash.TASK_ENTER_VEHICLE, npc.Handle, car.Handle, 5200, (int)seat, 2f, 1, 0);
            }
        }
        else
            Function.Call(Hash.TASK_LEAVE_VEHICLE, npc.Handle, car.Handle, 0);
        npcSeatTask = new NpcSeatTask {
            Id = id, Call = req.call, Ped = npc, Car = car, Seat = seat, Leaving = leaving,
            Deadline = DateTime.UtcNow.AddSeconds(5.5)
        };
        return null;
    }

    private static int NumberForNpcSeat(int index, int capacity)
    {
        if (index < 0 || index >= capacity) throw new ArgumentException("请指定这辆车有效的乘客座位，从 0 开始。");
        return index;
    }

    private void UpdateNpcSeatTask()
    {
        var task = npcSeatTask;
        if (task == null) return;
        bool valid = CanControlNpc(task.Ped) && task.Car.Exists();
        bool cancelled = task.Call != null && task.Call != call;
        bool success = valid && (task.Leaving ? task.Ped.CurrentVehicle != task.Car :
            IsPedInSeat(task.Ped, task.Car, task.Seat));
        if (!cancelled && valid && !success && task.Car.Speed <= 2f && DateTime.UtcNow < task.Deadline) return;
        if (!cancelled && valid && !success && !task.Leaving &&
            CanSeatNearbyPed(task.Ped, task.Car, task.Seat))
        {
            Function.Call(Hash.CLEAR_PED_TASKS, task.Ped.Handle);
            task.Ped.SetIntoVehicle(task.Car, task.Seat);
            success = IsPedInSeat(task.Ped, task.Car, task.Seat);
        }
        npcSeatTask = null;
        if (!cancelled && success)
        {
            Respond(task.Id, true, task.Leaving ? "游戏已确认 NPC 下车。" :
                task.Seat == VehicleSeat.Passenger ? "游戏已确认 NPC 坐进副驾。" : "游戏已确认 NPC 坐进指定乘客座位。",
                phase: task.Leaving ? "outside" : "seated");
            return;
        }
        if (valid && !success) Function.Call(Hash.CLEAR_PED_TASKS, task.Ped.Handle);
        Respond(task.Id, false, cancelled ? "通话已结束，未完成的上下车动作已取消。" :
            "NPC 未完成上下车，请停稳车辆并留出足够空间后重试。");
    }

    private string SetNpcOption(Command req, Ped player)
    {
        var npc = SelectNpc(req, player, "selected");
        switch (req.text)
        {
            case "god":
                npc.IsInvincible = Enabled(req);
                return ToggleMessage("NPC 无敌", req.enabled.Value);
            case "health":
                npc.Health = Number(req, 1, npc.MaxHealth);
                return "NPC 生命值已设为 " + npc.Health + "。";
            case "money":
                int money = Number(req, 0, 100000);
                Function.Call(Hash.SET_PED_MONEY, npc.Handle, money);
                return "NPC 的携带金钱为 " + Function.Call<int>(Hash.GET_PED_MONEY, npc.Handle) + "。";
            case "drop_weapon":
                Function.Call(Hash.SET_PED_DROPS_WEAPONS_WHEN_DEAD, npc.Handle, Enabled(req));
                return ToggleMessage("NPC 掉落武器", req.enabled.Value);
            default:
                return MoreNpcOptions(req, npc);
        }
    }
}
