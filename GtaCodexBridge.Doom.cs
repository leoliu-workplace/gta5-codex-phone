using System;
using System.Linq;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private const float DoomShockwaveRadius = 7.5f;
    private const string DoomParticleAsset = "core";
    private DoomEncounter doomEncounter;
    private string doomOutcome;

    private enum DoomPower { None, Beam, Shockwave }

    private sealed class DoomEncounter
    {
        public Ped Actor;
        public Blip Blip;
        public bool Duel;
        public int PlayerHandle;
        public int EndsAt;
        public int NextStreetAttack;
        public int NextPower;
        public int NextPursuit;
        public int SeenCasts;
        public int PlayerHits;
        public int Damaged;
        public int ResolveAt;
        public int EffectUntil;
        public DoomPower Charging;
        public Vector3 Aim;
        public Vector3 EffectOrigin;
        public Vector3 EffectEnd;
        public DoomPower LastPower;
    }

    private string DoomCommand(string id, Command req, Ped player)
    {
        if (req.action == "doom_status") return DescribeDoom();
        if (!Enabled(req))
        {
            if (doomEncounter == null) return "毁灭博士事件目前未运行。";
            StopDoomEncounter("毁灭博士事件已结束。");
            return doomOutcome;
        }
        if (doomEncounter != null) throw new ArgumentException("已有一场毁灭博士事件正在进行。");
        if (Function.Call<bool>(Hash.GET_MISSION_FLAG))
            throw new ArgumentException("请在故事模式自由活动时启动毁灭博士事件。");
        bool duel = req.action == "doom_duel";
        if (duel && Function.Call<int>(Hash.GET_INTERIOR_FROM_ENTITY, player.Handle) != 0)
            throw new ArgumentException("到室外街道再启动毁灭博士首领战。");
        DoomDuration(req, duel);
        req.model = "drdoom";
        BeginTrainerAction(id, req, player);
        return null;
    }

    private static int DoomDuration(Command req, bool duel)
    {
        return duel ? Number(req, 30, 300, 180) : Number(req, 15, 90, 45);
    }

    private string DescribeDoom()
    {
        var encounter = doomEncounter;
        if (encounter == null) return doomOutcome ?? "毁灭博士事件目前未运行。";
        int seconds = Math.Max(0, (int)Math.Ceiling((encounter.EndsAt - Game.GameTime) / 1000.0));
        string street = "已攻击 " + encounter.Damaged + " 台街头车辆，约剩 " + seconds + " 秒。";
        if (!encounter.Duel) return "毁灭博士仍在场，" + street;
        return "毁灭博士首领战进行中，首领生命 " + encounter.Actor.Health +
            "，已释放 " + encounter.SeenCasts + " 次超能力，命中你 " + encounter.PlayerHits + " 次，" + street;
    }

    private string SpawnDoom(Model model, Command req, Ped player)
    {
        bool duel = req.action == "doom_duel";
        var position = player.Position + player.ForwardVector * (duel ? 11f : 12f);
        if (duel)
        {
            using (var safe = new OutputArgument())
            {
                if (Function.Call<bool>(Hash.GET_SAFE_COORD_FOR_PED, position.X, position.Y, position.Z, false, safe, 14))
                {
                    Vector3 pavement = safe.GetResult<Vector3>();
                    float distance = (pavement - player.Position).LengthSquared();
                    if (distance >= 64f && distance <= 400f) position = pavement;
                }
            }
        }
        Ped doom = Ped.Create(model, position, duel ? (player.Heading + 180f) % 360f : player.Heading);
        if (doom == null || !doom.Exists()) throw new ArgumentException("毁灭博士模型召唤失败。");

        var encounter = new DoomEncounter {
            Actor = doom, Duel = duel, PlayerHandle = player.Handle,
            EndsAt = Game.GameTime + DoomDuration(req, duel) * 1000,
            NextPower = Game.GameTime + 1700, NextStreetAttack = Game.GameTime + (duel ? 4000 : 2000)
        };
        doomEncounter = encounter;
        try
        {
            doom.IsPersistent = true;
            doom.IsInvincible = !duel;
            doom.BlockPermanentEvents = true;
            if (!duel)
            {
                Function.Call(Hash.TASK_WANDER_STANDARD, doom.Handle, 8f, 10);
                doomOutcome = null;
                return "毁灭博士已现身，街区事件已启动。你可以随时说结束毁灭博士事件。";
            }
            doom.MaxHealth = 650;
            doom.Health = doom.MaxHealth;
            doom.Armor = 100;
            Function.Call(Hash.SET_PED_SUFFERS_CRITICAL_HITS, doom.Handle, false);
            Function.Call(Hash.REQUEST_NAMED_PTFX_ASSET, DoomParticleAsset);
            encounter.Blip = doom.AddBlip();
            if (encounter.Blip != null && encounter.Blip.Exists())
            {
                encounter.Blip.Color = BlipColor.Red;
                encounter.Blip.Name = "Doctor Doom";
            }
            doomOutcome = null;
            return "毁灭博士首领战已开始。他会追击你，用能量束和冲击波攻击。你可以还击，或说结束毁灭博士事件。";
        }
        catch
        {
            StopDoomEncounter();
            throw;
        }
    }

    private void UpdateDoomEncounter(Ped player)
    {
        var encounter = doomEncounter;
        if (encounter == null) return;
        int now = Game.GameTime;
        if (!LiveNpc(encounter.Actor))
            StopDoomEncounter(encounter.Duel ? "毁灭博士已被击败。" : null);
        else if (!player.IsAlive)
            StopDoomEncounter(encounter.Duel ? "你被击倒了，毁灭博士首领战已结束。" : null);
        else if (now >= encounter.EndsAt)
            StopDoomEncounter(encounter.Duel ? "首领战时间到了，毁灭博士撤退了。" : null);
        else if (player.Handle != encounter.PlayerHandle || Function.Call<bool>(Hash.GET_MISSION_FLAG))
            StopDoomEncounter();
        else if (!Game.IsPaused && !Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
        {
            float range = (encounter.Actor.Position - player.Position).Length();
            if (range > 115f && encounter.Duel)
            {
                StopDoomEncounter("你已离开交战区域，毁灭博士撤退了。");
                return;
            }
            if (encounter.Duel) UpdateDoomDuel(encounter, player, now, range);
            if (range <= 90f && encounter.Charging == DoomPower.None && now >= encounter.NextStreetAttack)
            {
                encounter.NextStreetAttack = now + (encounter.Duel ? 7500 : 3000);
                AttackDoomStreetVehicle(encounter, player);
            }
        }
    }

    private void AttackDoomStreetVehicle(DoomEncounter encounter, Ped player)
    {
        Vector3 origin = encounter.Actor.Position;
        Vector3 playerPosition = player.Position;
        Vehicle playerCar = player.CurrentVehicle;
        Vehicle target = World.GetNearbyVehicles(origin, 32f)
            .Where(vehicle => vehicle.Exists() && vehicle.IsAlive && vehicle.IsDriveable &&
                vehicle != playerCar && vehicle != lastSpawned && !vehicle.IsPersistent &&
                !Function.Call<bool>(Hash.IS_ENTITY_A_MISSION_ENTITY, vehicle.Handle) &&
                (vehicle.Position - playerPosition).LengthSquared() > (encounter.Duel ? 225f : 100f) &&
                (vehicle.Position - origin).LengthSquared() > 36f)
            .OrderBy(vehicle => (vehicle.Position - origin).LengthSquared()).FirstOrDefault();
        if (target == null) return;
        Vector3 impact = target.Position;
        if (!encounter.Duel)
            Function.Call(Hash.TASK_TURN_PED_TO_FACE_ENTITY, encounter.Actor.Handle, target.Handle, 500);
        Function.Call(Hash.ADD_OWNED_EXPLOSION, encounter.Actor.Handle, impact.X, impact.Y, impact.Z,
            2, 1.2f, true, false, 0.15f);
        encounter.Damaged++;
    }

    private static void UpdateDoomDuel(DoomEncounter encounter, Ped player, int now, float range)
    {
        Ped doom = encounter.Actor;
        if (now < encounter.EffectUntil)
        {
            if (encounter.LastPower == DoomPower.Beam)
            {
                DrawDoomBeam(encounter.EffectOrigin, encounter.EffectEnd, 255);
                DrawDoomOrb(encounter.EffectEnd, 0.6f, 210);
            }
            else
            {
                float progress = 1f - (encounter.EffectUntil - now) / 320f;
                DrawDoomRing(encounter.EffectEnd, DoomShockwaveRadius * Math.Max(0.15f, progress), 190);
            }
        }

        if (encounter.Charging != DoomPower.None)
        {
            Vector3 hand = DoomHand(doom);
            if (encounter.Charging == DoomPower.Beam)
            {
                DrawDoomOrb(hand, 0.32f, 215);
                DrawDoomBeam(hand, encounter.Aim, 75);
            }
            else
                DrawDoomRing(encounter.Aim, DoomShockwaveRadius, 115);

            if (now >= encounter.ResolveAt) ResolveDoomPower(encounter, player, now);
            return;
        }

        bool inSight = range <= 32f && DoomCanSee(doom, player);
        if (inSight && now >= encounter.NextPower)
        {
            encounter.Charging = range <= DoomShockwaveRadius ? DoomPower.Shockwave : DoomPower.Beam;
            encounter.Aim = encounter.Charging == DoomPower.Beam ? DoomAimAt(player) : doom.Position;
            int windup = encounter.Charging == DoomPower.Beam ? 820 : 1050;
            encounter.ResolveAt = now + windup;
            Function.Call(Hash.TASK_TURN_PED_TO_FACE_ENTITY, doom.Handle, player.Handle, windup);
        }
        else if ((range > 9f || !inSight) && now >= encounter.NextPursuit)
        {
            encounter.NextPursuit = now + 1400;
            Function.Call(Hash.TASK_GO_TO_ENTITY, doom.Handle, player.Handle, 2000, 5.5f, 3f, 0f, 0);
        }
    }

    private static void ResolveDoomPower(DoomEncounter encounter, Ped player, int now)
    {
        Ped doom = encounter.Actor;
        bool beam = encounter.Charging == DoomPower.Beam;
        encounter.EffectOrigin = DoomHand(doom);
        encounter.EffectEnd = encounter.Aim;
        encounter.LastPower = encounter.Charging;
        encounter.Charging = DoomPower.None;
        encounter.EffectUntil = now + (beam ? 260 : 320);
        encounter.NextPower = now + (beam ? 2350 : 2900);
        encounter.NextPursuit = now + 360;
        encounter.SeenCasts++;
        Vector3 impact = encounter.EffectEnd;
        if (Function.Call<bool>(Hash.HAS_NAMED_PTFX_ASSET_LOADED, DoomParticleAsset))
        {
            Function.Call(Hash.USE_PARTICLE_FX_ASSET, DoomParticleAsset);
            Function.Call(Hash.START_PARTICLE_FX_NON_LOOPED_AT_COORD, "ent_sht_electrical_box",
                impact.X, impact.Y, impact.Z + (beam ? 0f : 0.35f), 0f, 0f, 0f, beam ? 1.4f : 2.1f, false, false, false);
        }
        Function.Call(Hash.ADD_EXPLOSION, impact.X, impact.Y, impact.Z, beam ? 36 : 70,
            0f, true, false, beam ? 0.08f : 0.16f, true);

        Vector3 offset = player.Position - encounter.Aim;
        bool inHitArea = beam
            ? NearDoomBeam(DoomAimAt(player), encounter.EffectOrigin, encounter.EffectEnd)
            : offset.LengthSquared() <= DoomShockwaveRadius * DoomShockwaveRadius && Math.Abs(offset.Z) < 2.8f;
        if (!inHitArea || !DoomCanSee(doom, player) || Game.Player.IsInvincible || player.IsInvincible) return;
        int before = player.Health + player.Armor;
        Function.Call(Hash.APPLY_DAMAGE_TO_PED, player.Handle, beam ? 18 : 24, true, 0);
        if (player.Health + player.Armor < before) encounter.PlayerHits++;
    }

    private static bool DoomCanSee(Ped doom, Ped player)
    {
        return Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, doom.Handle, player.Handle, 17);
    }

    private static Vector3 DoomAimAt(Ped player) => player.Position + new Vector3(0, 0, 0.48f);

    private static Vector3 DoomHand(Ped doom)
    {
        return Function.Call<Vector3>(Hash.GET_PED_BONE_COORDS, doom.Handle, 57005, 0.1f, 0f, 0f);
    }

    private static bool NearDoomBeam(Vector3 target, Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        float lengthSquared = delta.LengthSquared();
        if (lengthSquared < 0.01f) return false;
        float point = Math.Max(0f, Math.Min(1f, Vector3.Dot(target - from, delta) / lengthSquared));
        return (from + delta * point - target).LengthSquared() <= 1.2f * 1.2f;
    }

    private static void DrawDoomBeam(Vector3 from, Vector3 to, int alpha)
    {
        Function.Call(Hash.DRAW_LINE, from.X, from.Y, from.Z, to.X, to.Y, to.Z, 115, 255, 154, alpha);
        if (alpha < 100) return;
        Function.Call(Hash.DRAW_LINE, from.X, from.Y, from.Z + 0.04f, to.X, to.Y, to.Z + 0.04f,
            212, 255, 232, alpha);
        Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, to.X, to.Y, to.Z, 75, 255, 128, 4f, 3f);
    }

    private static void DrawDoomOrb(Vector3 point, float diameter, int alpha)
    {
        Function.Call(Hash.DRAW_MARKER, 28, point.X, point.Y, point.Z, 0f, 0f, 0f,
            0f, 0f, 0f, diameter, diameter, diameter, 75, 255, 121, alpha, false, false, 2,
            false, 0, 0, false);
        Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, point.X, point.Y, point.Z, 75, 255, 121, 2.6f, 2.2f);
    }

    private static void DrawDoomRing(Vector3 point, float radius, int alpha)
    {
        Function.Call(Hash.DRAW_MARKER, 1, point.X, point.Y, point.Z - 0.62f, 0f, 0f, 0f,
            0f, 0f, 0f, radius * 2f, radius * 2f, 0.18f, 52, 255, 118, alpha, false, false, 2,
            false, 0, 0, false);
    }

    private void StopDoomEncounter(string outcome = null)
    {
        var encounter = doomEncounter;
        doomEncounter = null;
        if (encounter == null) return;
        doomOutcome = outcome;
        if (encounter.Blip != null && encounter.Blip.Exists()) encounter.Blip.Delete();
        if (encounter.Actor != null && encounter.Actor.Exists()) encounter.Actor.Delete();
    }
}
