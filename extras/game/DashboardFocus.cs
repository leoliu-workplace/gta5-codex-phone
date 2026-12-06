using System;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaDouyinPhone
{
    private static readonly Vector3 DashboardScreenCenter =
        (DashTopLeft + DashTopRight + DashBottomLeft + DashBottomRight) * .25f;
    private Camera dashboardFocus;
    private bool pendingDashboardFocus;
    private DateTime dashboardFocusReady, focusSeatChangedAt;
    private VehicleSeat focusSeat;
    private Vector3 focusPosition, focusFrom, focusTarget;
    private float focusFov, focusFromFov, focusTargetFov;

    private void ToggleDashboardFocus(Vehicle car, DateTime now)
    {
        if (dashboardFocus != null)
        {
            StopDashboardFocus();
            return;
        }
        if (overheadCamera != null && ParkingOperationActive) return;
        if (overheadCamera != null) StopOverheadCamera();
        if (Function.Call<int>(Hash.GET_RENDERING_CAM) > 0 ||
            Function.Call<bool>(Hash.NETWORK_IS_SESSION_ACTIVE)) return;
        VehicleSeat seat = DashboardFocusSeat(car);
        if (seat == VehicleSeat.None) return;

        FocusFraming(seat, out focusPosition, out focusFov);
        dashboardFocus = Camera.Create("DEFAULT_SCRIPTED_CAMERA", car.GetOffsetPosition(focusPosition), Vector3.Zero,
                                       focusFov, true, GTA.EulerRotationOrder.YXZ);
        if (dashboardFocus == null || !dashboardFocus.Exists())
        {
            dashboardFocus = null;
            return;
        }

        focusSeat = seat;
        focusSeatChangedAt = DateTime.MinValue;
        ApplyFocusFraming(car);
        Function.Call(Hash.SET_CAM_NEAR_CLIP, dashboardFocus.Handle, .045f);
        Function.Call(Hash.SET_CAM_USE_SHALLOW_DOF_MODE, dashboardFocus.Handle, true);
        Function.Call(Hash.SET_CAM_NEAR_DOF, dashboardFocus.Handle, .05f);
        Function.Call(Hash.SET_CAM_FAR_DOF, dashboardFocus.Handle, 75f);
        Function.Call(Hash.SET_CAM_DOF_PLANES, dashboardFocus.Handle, .045f, .08f, 75f, 150f);
        Function.Call(Hash.SET_CAM_DOF_STRENGTH, dashboardFocus.Handle, 0f);
        Function.Call(Hash.SET_CAM_MOTION_BLUR_STRENGTH, dashboardFocus.Handle, 0f);
        Function.Call(Hash.RENDER_SCRIPT_CAMS, true, true, 240, true, false, 0);
        dashboardFocusReady = now.AddMilliseconds(500);
        Log($"Model 3 dashboard closeup enabled seat={(int)seat} fov={focusFov:F1}");
    }

    private static VehicleSeat DashboardFocusSeat(Vehicle car)
    {
        Ped player = Game.Player.Character;
        if (car.GetPedOnSeat(VehicleSeat.Driver) == player) return VehicleSeat.Driver;
        foreach (VehicleSeat seat in Model3PassengerSeats)
            if (car.GetPedOnSeat(seat) == player) return seat;
        return VehicleSeat.None;
    }

    private static void FocusFraming(VehicleSeat seat, out Vector3 position, out float fieldOfView)
    {
        // Offsets are in the Highland model's local coordinates at the seat anchors.
        // The rear view leans into the aisle so the front seat backs clear the sightline.
        switch (seat)
        {
            case VehicleSeat.Passenger:
                position = new Vector3(.285f, -.025f, .46f);
                fieldOfView = 27f;
                break;
            case VehicleSeat.LeftRear:
                position = new Vector3(-.125f, -.825f, .53f);
                fieldOfView = 15.5f;
                break;
            case VehicleSeat.RightRear:
                position = new Vector3(.125f, -.825f, .53f);
                fieldOfView = 15.5f;
                break;
            default:
                position = new Vector3(-.275f, -.025f, .46f);
                fieldOfView = 27f;
                break;
        }
    }

    private void ApplyFocusFraming(Vehicle car)
    {
        dashboardFocus.AttachTo(car, focusPosition);
        dashboardFocus.PointAt(car, DashboardScreenCenter);
        dashboardFocus.FieldOfView = focusFov;
    }

    private void WatchDashboardFocus(Vehicle car, DateTime now)
    {
        if (dashboardFocus == null) return;
        if (!dashboardFocus.Exists() ||
            now >= dashboardFocusReady && Function.Call<int>(Hash.GET_RENDERING_CAM) != dashboardFocus.Handle)
        {
            StopDashboardFocus();
            return;
        }

        Function.Call(Hash.SET_USE_HI_DOF);
        VehicleSeat seat = DashboardFocusSeat(car);
        if (seat != VehicleSeat.None && seat != focusSeat)
        {
            focusSeat = seat;
            focusFrom = focusPosition;
            focusFromFov = focusFov;
            FocusFraming(seat, out focusTarget, out focusTargetFov);
            focusSeatChangedAt = now;
            Log($"Model 3 dashboard closeup switched seat={(int)seat} kmh={car.Speed * 3.6f:F1}");
        }
        if (focusSeatChangedAt == DateTime.MinValue) return;
        float t = Math.Min(1f, (float)(now - focusSeatChangedAt).TotalMilliseconds / 260f);
        float blend = t * t * (3f - 2f * t);
        focusPosition = focusFrom + (focusTarget - focusFrom) * blend;
        focusFov = focusFromFov + (focusTargetFov - focusFromFov) * blend;
        ApplyFocusFraming(car);
        if (t >= 1f) focusSeatChangedAt = DateTime.MinValue;
    }

    private void StopDashboardFocus()
    {
        pendingDashboardFocus = false;
        if (dashboardFocus == null) return;
        if (dashboardFocus.Exists())
        {
            if (Function.Call<int>(Hash.GET_RENDERING_CAM) == dashboardFocus.Handle)
                Function.Call(Hash.RENDER_SCRIPT_CAMS, false, false, 0, true, false, 0);
            dashboardFocus.Delete();
        }
        dashboardFocus = null;
        focusSeatChangedAt = DateTime.MinValue;
        Log("Model 3 dashboard closeup closed");
    }
}
