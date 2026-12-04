using System;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private static readonly int BrzDriftModel = new Model("subbrz22").Hash;
    private static readonly int Gr86DriftModel = new Model("toygr86").Hash;
    private readonly DriftSteeringController driftSteering = new DriftSteeringController();
    private bool driftAssistEnabled;
    private bool driftAssistActive;
    private int driftCarHandle;
    private string driftCarName;
    private int driftAssistFrames;
    private float driftSlip;
    private float driftApplied;

    private string SetDriftAssist(bool enabled)
    {
        if (enabled != driftAssistEnabled)
        {
            ResetDriftSteering();
            if (enabled) driftAssistFrames = 0;
            driftAssistEnabled = enabled;
        }
        return enabled
            ? "漂移反打辅助已开启。驾驶 BRZ 或 GR86 进入侧滑时会辅助转向，挂断后仍有效。"
            : "漂移反打辅助已关闭。";
    }

    private string DriftAssistStatus()
    {
        if (!driftAssistEnabled) return "漂移反打辅助已关闭。";
        if (driftCarName == null) return "漂移反打辅助已开启，等待你驾驶 BRZ 或 GR86。";
        return "漂移反打辅助已开启，当前车辆 " + driftCarName +
            (driftAssistActive ? "，正在辅助反打。" : "，等待达到侧滑条件。");
    }

    private void ResetDriftSteering()
    {
        driftSteering.Reset();
        driftAssistActive = false;
        driftCarHandle = 0;
        driftCarName = null;
        driftSlip = 0;
        driftApplied = 0;
    }

    private void UpdateDriftAssist(Ped player)
    {
        if (!driftAssistEnabled) return;
        if (autopilot != null || driverHandoff != null || pendingTrainerAction != null || Game.IsPaused ||
            !Function.Call<bool>(Hash.IS_PLAYER_CONTROL_ON, Game.Player.Handle) ||
            Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
        {
            ResetDriftSteering();
            return;
        }
        Vehicle car = player.CurrentVehicle;
        if (car == null || !car.Exists() || car.GetPedOnSeat(VehicleSeat.Driver) != player)
        {
            ResetDriftSteering();
            return;
        }
        int model = car.Model.Hash;
        if (model != BrzDriftModel && model != Gr86DriftModel)
        {
            ResetDriftSteering();
            return;
        }
        if (driftCarHandle != car.Handle)
        {
            driftSteering.Reset();
            driftCarHandle = car.Handle;
            driftCarName = model == BrzDriftModel ? "BRZ" : "GR86";
        }

        const Control steer = Control.VehicleMoveLeftRight;
        if (!car.IsDriveable || !Function.Call<bool>(Hash.IS_VEHICLE_ON_ALL_WHEELS, car.Handle) ||
            !Function.Call<bool>(Hash.IS_CONTROL_ENABLED, 0, (int)steer))
        {
            driftSteering.Reset();
            driftAssistActive = false;
            driftSlip = 0;
            driftApplied = 0;
            return;
        }

        Vector3 localVelocity = Function.Call<Vector3>(Hash.GET_ENTITY_SPEED_VECTOR, car.Handle, true);
        float manual = Function.Call<float>(Hash.GET_CONTROL_UNBOUND_NORMAL, 0, (int)steer);
        // Local +X is vehicle right. Steering into that component counters the slide.
        float combined = driftSteering.Update(localVelocity.X, localVelocity.Y, manual, Game.LastFrameTime);
        driftSlip = driftSteering.SlipDegrees;
        driftApplied = combined - manual;
        driftAssistActive = Math.Abs(driftApplied) >= 0.015f &&
            Function.Call<bool>(Hash.SET_CONTROL_VALUE_NEXT_FRAME, 0, (int)steer, combined);
        if (driftAssistActive) driftAssistFrames++;
    }
}

internal sealed class DriftSteeringController
{
    private const float EnterSlip = 9f;
    private const float ExitSlip = 5f;
    private const float MaximumCorrection = 0.58f;
    private const float ManualOverride = 0.82f;
    private bool sliding;
    private float correction;

    internal float SlipDegrees { get; private set; }

    internal void Reset()
    {
        sliding = false;
        correction = 0;
        SlipDegrees = 0;
    }

    internal float Update(float lateral, float forward, float manual, float seconds)
    {
        float speed = (float)Math.Sqrt(lateral * lateral + forward * forward);
        if (forward < 5.5f || speed < 6.5f || speed >= 34f)
        {
            Reset();
            return manual;
        }

        SlipDegrees = (float)(Math.Atan2(lateral, forward) * (180.0 / Math.PI));
        float angle = Math.Abs(SlipDegrees);
        sliding = angle >= (sliding ? ExitSlip : EnterSlip) && angle < 64f;
        float driverAuthority = Unit(1f - Math.Abs(manual) / ManualOverride);
        if (!sliding || driverAuthority == 0)
        {
            correction = 0;
            return manual;
        }

        float angleGain = Unit((angle - ExitSlip) / 24f) * Unit((64f - angle) / 14f);
        float speedGain = Unit((speed - 6.5f) / 3f) * Unit((34f - speed) / 8f);
        float target = Math.Sign(SlipDegrees) * MaximumCorrection * angleGain * speedGain * driverAuthority;
        if (correction * target < 0) correction = 0;
        float step = 5f * Math.Max(0f, Math.Min(seconds, 0.05f));
        correction += Math.Max(-step, Math.Min(step, target - correction));
        return Math.Max(-1f, Math.Min(1f, manual + correction));
    }

    private static float Unit(float value)
    {
        return Math.Max(0f, Math.Min(1f, value));
    }
}
