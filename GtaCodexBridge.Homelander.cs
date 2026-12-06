using System;
using GTA;
using GTA.Math;
using GTA.Native;
using iFruitJailbreak;

public sealed partial class GtaCodexBridge
{
    private static readonly int HomelanderModel = new Model("homelander").Hash;
    private static readonly Control[] HomelanderFlightControls = {
        Control.MoveLeftRight, Control.MoveUpDown, Control.Jump, Control.Duck, Control.Sprint
    };
    private bool homelanderFlying;
    private bool homelanderLanding;
    private bool homelanderAirborne;
    private int homelanderLiftUntil;
    private int homelanderHeatUntil;
    private int homelanderHeatFrames;
    private int homelanderNextRay;
    private float homelanderHeight;
    private float homelanderPeakHeight;
    private float homelanderLiftFrom;
    private string homelanderHeatHit;
    private Entity homelanderHeatTarget;
    private Vector3 homelanderHeatEnd;

    private string HomelanderCommand(Command req, Ped player)
    {
        if (req.action == "homelander_status")
            return $"祖国人外观：{(player.Model.Hash == HomelanderModel ? "已变身" : "未变身")}。" +
                   $"飞行：{(homelanderLanding ? "下降中" : homelanderFlying ? (homelanderAirborne ? "已离地" : "起飞中") : "已关闭")}。" +
                   $"当前离地 {homelanderHeight:0.0} 米，本次最高 {homelanderPeakHeight:0.0} 米。" +
                   $"热视线：{(homelanderHeatUntil > Game.GameTime ? "释放中" : "已停止")}。" +
                   $"上一次绘制 {homelanderHeatFrames} 帧，{homelanderHeatHit ?? "没有命中记录"}。";

        if (player.Model.Hash != HomelanderModel || !player.IsAlive)
            throw new InvalidOperationException("请先变身成祖国人，再使用他的技能。");
        if (player.IsInVehicle() || Game.IsPaused || Function.Call<bool>(Hash.GET_MISSION_FLAG) ||
            Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
            throw new InvalidOperationException("请在故事模式自由活动时下车再用祖国人的技能。");

        int now = Game.GameTime;
        switch (req.text)
        {
            case "flight":
                if (Function.Call<bool>(Hash.IS_INTERIOR_SCENE))
                    throw new InvalidOperationException("请先到室外再起飞。");
                if (!homelanderFlying || homelanderLanding)
                {
                    homelanderFlying = true;
                    homelanderLanding = false;
                    homelanderAirborne = false;
                    homelanderPeakHeight = 0f;
                    homelanderLiftFrom = player.HeightAboveGround;
                    homelanderLiftUntil = now + 1050;
                }
                return homelanderAirborne ? "祖国人正在飞行。" : "祖国人开始起飞。";
            case "land":
                if (!homelanderFlying) return "祖国人当前没有开启飞行。";
                homelanderLanding = true;
                return "祖国人开始下降，落地后交还步行控制。";
            case "heat":
                homelanderHeatFrames = 0;
                homelanderHeatHit = null;
                homelanderHeatTarget = null;
                homelanderNextRay = now;
                homelanderHeatUntil = now + Number(req, 1, 3, 2) * 1000;
                return "已启动热视线，光束朝镜头瞄准的方向发射。";
            case "stop_heat":
                homelanderHeatUntil = 0;
                return "祖国人的热视线已关闭。";
            default:
                throw new ArgumentException("祖国人技能支持飞行、降落、热视线和停止热视线。");
        }
    }

    private void UpdateHomelander(Ped player)
    {
        if (player.Model.Hash != HomelanderModel || !player.IsAlive || player.IsInVehicle())
        {
            homelanderFlying = false;
            homelanderLanding = false;
            homelanderHeatUntil = 0;
            homelanderHeatTarget = null;
            homelanderHeight = 0f;
            return;
        }

        int now = Game.GameTime;
        homelanderHeight = player.HeightAboveGround;
        if (homelanderFlying) UpdateHomelanderFlight(player, now);
        if (now < homelanderHeatUntil) DrawHomelanderHeat(player, now);
        else homelanderHeatTarget = null;
    }

    private void UpdateHomelanderFlight(Ped player, int now)
    {
        homelanderPeakHeight = Math.Max(homelanderPeakHeight, homelanderHeight);
        homelanderAirborne |= homelanderHeight >= homelanderLiftFrom + 0.85f;

        if ((homelanderLanding && homelanderHeight <= 0.75f) ||
            Function.Call<bool>(Hash.GET_MISSION_FLAG) || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
        {
            homelanderFlying = false;
            homelanderLanding = false;
            return;
        }

        Vector3 travel = Vector3.Zero;
        float vertical = homelanderLanding ? -4f : now < homelanderLiftUntil ? 7f : 0f;
        if (appIncomingCall.CanStartCall())
        {
            foreach (Control control in HomelanderFlightControls) Game.DisableControlThisFrame(control);
            if (!homelanderLanding)
            {
                Vector3 forward = GameplayCamera.Direction;
                forward.Z = 0f;
                if (forward.LengthSquared() > 0.001f)
                {
                    forward.Normalize();
                    Vector3 right = new Vector3(forward.Y, -forward.X, 0f);
                    travel = forward * -Game.GetDisabledControlValueNormalized(Control.MoveUpDown) +
                             right * Game.GetDisabledControlValueNormalized(Control.MoveLeftRight);
                    if (travel.LengthSquared() > 1f) travel.Normalize();
                    travel *= Game.GetDisabledControlValueNormalized(Control.Sprint) > 0.1f ? 28f : 14f;
                }
                vertical += 9f * (Game.GetDisabledControlValueNormalized(Control.Jump) -
                                   Game.GetDisabledControlValueNormalized(Control.Duck));
                if (homelanderHeight < 0.85f) vertical = Math.Max(vertical, 4f);
            }
        }
        player.Velocity = new Vector3(travel.X, travel.Y, vertical);
    }

    private void DrawHomelanderHeat(Ped player, int now)
    {
        Vector3 head = player.Bones[Bone.SkelHead].Position;
        Vector3 forward = GameplayCamera.Direction;
        if (now >= homelanderNextRay)
        {
            homelanderNextRay = now + 120;
            Vector3 camera = GameplayCamera.Position;
            RaycastResult sight = World.Raycast(camera, camera + forward * 70f, IntersectFlags.Everything, player);
            Vector3 destination = sight.DidHit ? sight.HitPosition : camera + forward * 70f;
            Vector3 beamStart = head + forward * 0.24f;
            RaycastResult impact = World.Raycast(beamStart, destination, IntersectFlags.Everything, player);
            homelanderHeatEnd = impact.DidHit ? impact.HitPosition : destination;
            Entity target = impact.DidHit ? impact.HitEntity : sight.HitEntity;
            if (target != null && target.Exists() && target != homelanderHeatTarget &&
                !Function.Call<bool>(Hash.IS_ENTITY_A_MISSION_ENTITY, target.Handle))
            {
                homelanderHeatTarget = target;
                homelanderHeatHit = $"命中实体 {target.Handle}";
                if (target is Vehicle car)
                    car.EngineHealth = Math.Min(car.EngineHealth, Math.Max(100f, car.EngineHealth - 450f));
                else if (target is Ped victim)
                    victim.ApplyDamage(30);
            }
            else if (homelanderHeatHit == null && (impact.DidHit || sight.DidHit))
                homelanderHeatHit = "命中场景";
        }

        Vector3 side = new Vector3(forward.Y, -forward.X, 0f) * 0.065f;
        Vector3 eye = head + forward * 0.14f + new Vector3(0f, 0f, 0.045f);
        DrawHomelanderRay(eye + side, homelanderHeatEnd, 34);
        DrawHomelanderRay(eye - side, homelanderHeatEnd, 85);
        Function.Call(Hash.DRAW_LIGHT_WITH_RANGE, homelanderHeatEnd.X, homelanderHeatEnd.Y,
            homelanderHeatEnd.Z, 255, 25, 40, 2.8f, 3.5f);
        homelanderHeatFrames++;
    }

    private static void DrawHomelanderRay(Vector3 from, Vector3 to, int green)
    {
        Function.Call(Hash.DRAW_LINE, from.X, from.Y, from.Z, to.X, to.Y, to.Z, 255, green, 45, 255);
    }
}
