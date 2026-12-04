using System;
using System.Collections.Generic;
using System.Linq;
using GTA;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private sealed class SequenceEntity
    {
        public Entity Entity;
        public int Model;
    }

    private readonly Dictionary<string, SequenceEntity> sequenceEntities =
        new Dictionary<string, SequenceEntity>(StringComparer.Ordinal);
    private readonly Queue<string> sequenceEntityOrder = new Queue<string>();

    private string RememberSequenceEntity(Entity entity)
    {
        var key = Guid.NewGuid().ToString("N");
        sequenceEntities.Add(key, new SequenceEntity { Entity = entity, Model = entity.Model.Hash });
        sequenceEntityOrder.Enqueue(key);
        if (sequenceEntityOrder.Count > 256) sequenceEntities.Remove(sequenceEntityOrder.Dequeue());
        return key;
    }

    private T ResolveSequenceEntity<T>(string key, string label) where T : Entity
    {
        if (sequenceEntities.TryGetValue(key, out SequenceEntity binding) &&
            binding.Entity is T entity && entity.Exists() && entity.Model.Hash == binding.Model)
            return entity;
        throw new ArgumentException("刚才选定的" + label + "已失效，请重新指定。");
    }

    private const string DanceDictionary = "anim@amb@nightclub@mini@dance@dance_solo@female@var_a@";
    private const string DanceClip = "high_center";
    private DanceConfirmation danceConfirmation;

    private sealed class DanceConfirmation
    {
        public string Id;
        public string Call;
        public Ped[] Targets;
        public DateTime Deadline;
        public int HoldMs;
        public int? FirstPlayingAt;
        public bool Started;
    }

    private void StartDance(string id, Command req, Ped[] targets)
    {
        if (danceConfirmation != null) throw new ArgumentException("已有跳舞指令在等待游戏确认。");
        int seconds = Number(req, 0, 15, 2);
        if (!Function.Call<bool>(Hash.DOES_ANIM_DICT_EXIST, DanceDictionary))
            throw new ArgumentException("游戏里没有找到这套舞蹈动作。");
        Function.Call(Hash.REQUEST_ANIM_DICT, DanceDictionary);
        danceConfirmation = new DanceConfirmation {
            Id = id, Call = req.call, Targets = targets, HoldMs = seconds * 1000,
            Deadline = DateTime.UtcNow.AddSeconds(7 + seconds)
        };
    }

    private static bool IsDancing(Ped ped)
    {
        return Function.Call<bool>(Hash.IS_ENTITY_PLAYING_ANIM, ped.Handle, DanceDictionary, DanceClip, 3);
    }

    private void UpdateDanceConfirmation()
    {
        var task = danceConfirmation;
        if (task == null) return;
        if (task.Call != null && task.Call != call)
            FinishDance(false, "通话已结束，未完成的跳舞指令已取消。");
        else if (task.Targets.Any(ped => !CanControlNpc(ped) || ped.CurrentVehicle != null))
            FinishDance(false, "有人已离场或上车，跳舞未完成。");
        else if (DateTime.UtcNow >= task.Deadline)
            FinishDance(false, "游戏未在限时内确认舞蹈持续播放。");
        else if (!Game.IsPaused && !Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
        {
            if (!task.Started)
            {
                if (!Function.Call<bool>(Hash.HAS_ANIM_DICT_LOADED, DanceDictionary)) return;
                if (Function.Call<float>(Hash.GET_ANIM_DURATION, DanceDictionary, DanceClip) <= 0f)
                {
                    FinishDance(false, "游戏未能加载指定舞蹈动作。");
                    return;
                }
                foreach (Ped ped in task.Targets)
                    Function.Call(Hash.TASK_PLAY_ANIM, ped.Handle, DanceDictionary, DanceClip,
                        4f, -4f, -1, 1, 0f, false, false, false);
                task.Started = true;
                return;
            }
            if (!task.Targets.All(IsDancing))
                task.FirstPlayingAt = null;
            else
            {
                if (!task.FirstPlayingAt.HasValue) task.FirstPlayingAt = Game.GameTime;
                if (Game.GameTime - task.FirstPlayingAt.Value >= task.HoldMs)
                    FinishDance(true, "游戏已确认 " + task.Targets.Length + " 名 NPC 正在跳舞" +
                        (task.HoldMs > 0 ? "，已持续 " + task.HoldMs / 1000 + " 秒。" : "。"));
            }
        }
    }

    private void FinishDance(bool success, string message)
    {
        var task = danceConfirmation;
        if (task == null) return;
        danceConfirmation = null;
        if (!success && task.Started)
            foreach (Ped ped in task.Targets.Where(CanControlNpc))
                Function.Call(Hash.STOP_ANIM_TASK, ped.Handle, DanceDictionary, DanceClip, 4f);
        Function.Call(Hash.REMOVE_ANIM_DICT, DanceDictionary);
        Respond(task.Id, success, message, phase: success ? "playing" : null);
    }

    private static bool CanSeatNearbyPed(Ped ped, Vehicle car, VehicleSeat seat)
    {
        return LiveNpc(ped) && car.Exists() && car.IsDriveable && car.Speed <= 0.75f &&
            ped.CurrentVehicle == null && (ped.Position - car.Position).LengthSquared() <= 100f &&
            Function.Call<bool>(Hash.IS_VEHICLE_SEAT_FREE, car.Handle, (int)seat, false);
    }

    private static bool IsPedInSeat(Ped ped, Vehicle car, VehicleSeat seat)
    {
        return car.Exists() && ped.Exists() &&
            Function.Call<int>(Hash.GET_PED_IN_VEHICLE_SEAT, car.Handle, (int)seat, false) == ped.Handle;
    }
}
