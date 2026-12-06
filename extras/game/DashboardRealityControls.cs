using System;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaDouyinPhone
{
    private static readonly float[] RealityZoomFields = { 44f, 52f, 62f };
    private int realityZoom = 1, realityColorIndex = -1;
    private bool realityParking, realityChoosing;
    private float realityTargetX = .5f, realityTargetY = .365f;
    private Keys pendingRealityKey, realityKeyHeld;
    private DateTime nextRealityProbe, realityMessageUntil;
    private Vector3? realityDestination, realityAimPoint;
    private string realityMessage;

    private void StartRealityColor()
    {
        if (Function.Call<int>(Hash.GET_TIMECYCLE_MODIFIER_INDEX) >= 0) return;
        Function.Call(Hash.SET_TIMECYCLE_MODIFIER, "hud_def_desat_cold");
        realityColorIndex = Function.Call<int>(Hash.GET_TIMECYCLE_MODIFIER_INDEX);
        if (realityColorIndex >= 0) Function.Call(Hash.SET_TIMECYCLE_MODIFIER_STRENGTH, .27f);
    }

    private void StopRealityControls()
    {
        FinishAutoPark(null, DateTime.UtcNow);
        ResetParkingSelection();
        ClearParkingSurvey();
        if (realityColorIndex >= 0 &&
            Function.Call<int>(Hash.GET_TIMECYCLE_MODIFIER_INDEX) == realityColorIndex)
            Function.Call(Hash.CLEAR_TIMECYCLE_MODIFIER);
        realityColorIndex = -1;
        realityParking = realityChoosing = false;
        realityDestination = null;
        pendingRealityKey = realityKeyHeld = Keys.None;
    }

    private bool QueueRealityInput(KeyEventArgs args)
    {
        if (args.Modifiers != Keys.Control) return false;
        switch (args.KeyCode)
        {
            case Keys.Tab:
                if (!realityParking) return false;
                goto case Keys.F11;
            case Keys.Space:
                if (!realityParking && (realityChoosing ||
                    (drivingView?.RealityAssistActive != true && !Function.Call<bool>(Hash.IS_WAYPOINT_ACTIVE)))) return false;
                goto case Keys.F11;
            case Keys.F11:
            case Keys.Enter:
            case Keys.Back:
            case Keys.PageUp:
            case Keys.PageDown:
            case Keys.Left:
            case Keys.Right:
            case Keys.Up:
            case Keys.Down:
                if (realityKeyHeld != args.KeyCode)
                {
                    realityKeyHeld = args.KeyCode;
                    pendingRealityKey = args.KeyCode;
                }
                return true;
            default:
                return false;
        }
    }

    private void UpdateRealityControls(Vehicle car, DateTime now)
    {
        Keys key = pendingRealityKey;
        pendingRealityKey = Keys.None;
        drivingView.UpdateDriveReceipt(now);
        UpdateAutoPark(car, now);
        if (car.Speed >= 3.5f && !ParkingOperationActive) realityParking = false;
        UpdateParkingSurvey(car, now);
        if (car.Speed > 1.5f) realityChoosing = false;
        if (ApplyParkingInput(car, key, now)) return;
        switch (key)
        {
            case Keys.Space:
                drivingView.ApplyDriveShortcut(car, now, 0);
                break;
            case Keys.PageUp:
            case Keys.PageDown:
                if (!realityChoosing) drivingView.ApplyDriveShortcut(car, now, key == Keys.PageUp ? 1 : -1);
                break;
            case Keys.F11:
                if (car.Speed >= 3.5f)
                {
                    SetRealityMessage("降到 12 km/h 以下可打开泊车视图", now);
                    break;
                }
                realityChoosing = false;
                realityParking = !realityParking;
                if (!realityParking) ClearParkingSurvey();
                parkingFeedback = null;
                parkingResult = Model3SceneProtocol.Park.Observe;
                Log("Model 3 parking view " + (realityParking ? "opened" : "closed"));
                break;
            case Keys.Enter:
                if (car.Speed > 1.5f || drivingView.RealityAssistActive)
                {
                    SetRealityMessage("停车并交回驾驶后可选择目的地", now);
                    break;
                }
                if (realityChoosing)
                {
                    ProbeRealityDestination(car);
                    if (realityDestination.HasValue)
                    {
                        Vector3 point = realityDestination.Value;
                        Function.Call(Hash.SET_NEW_WAYPOINT, point.X, point.Y);
                        realityChoosing = false;
                        SetRealityMessage("已设置导航点", now);
                        Log("Model 3 reality waypoint selected");
                    }
                    else SetRealityMessage("把准星移到更远的可通行道路上", now);
                }
                else
                {
                    realityParking = false;
                    realityChoosing = true;
                    realityTargetX = .5f;
                    realityTargetY = .365f;
                    nextRealityProbe = DateTime.MinValue;
                }
                break;
            case Keys.Back:
                if (realityChoosing) realityChoosing = false;
                break;
            case Keys.Left:
            case Keys.Right:
            case Keys.Up:
            case Keys.Down:
                if (realityChoosing)
                {
                    if (key == Keys.Left) realityTargetX = Math.Max(.10f, realityTargetX - .04f);
                    if (key == Keys.Right) realityTargetX = Math.Min(.90f, realityTargetX + .04f);
                    if (key == Keys.Up) realityTargetY = Math.Max(.30f, realityTargetY - .045f);
                    if (key == Keys.Down) realityTargetY = Math.Min(.74f, realityTargetY + .045f);
                    nextRealityProbe = DateTime.MinValue;
                }
                else if (key == Keys.Up || key == Keys.Down)
                {
                    realityZoom = Math.Max(0, Math.Min(RealityZoomFields.Length - 1,
                                                     realityZoom + (key == Keys.Up ? -1 : 1)));
                }
                break;
        }
        if (realityChoosing && now >= nextRealityProbe)
        {
            ProbeRealityDestination(car);
            nextRealityProbe = now.AddMilliseconds(225);
        }
    }

    private void SetRealityMessage(string message, DateTime now)
    {
        realityMessage = message;
        realityMessageUntil = now.AddSeconds(2.5);
    }

    private void ProbeRealityDestination(Vehicle car)
    {
        realityDestination = realityAimPoint = null;
        Vector3 carPosition = car.Position;
        Vector3 hit;
        if (overheadCamera == null)
        {
            Vector3 point = car.GetOffsetPosition(new Vector3((realityTargetX - .5f) * 90f,
                                                               (.86f - realityTargetY) * 86f, 0f));
            realityAimPoint = point;
            if (!DashboardDrivingView.RealityRay(point + new Vector3(0f, 0f, 9f),
                                                point - new Vector3(0f, 0f, 9f),
                                                1, car.Handle, out hit)) return;
        }
        else
        {
            Vector3 axis = overheadLook - overheadPosition;
            axis /= axis.Length();
            var right = new Vector3(axis.Y, -axis.X, 0f);
            right /= right.Length();
            Vector3 up = Vector3.Cross(right, axis);
            float tangent = (float)Math.Tan(overheadCamera.FieldOfView * Math.PI / 360d);
            float aspect = Function.Call<float>(Hash.GET_ASPECT_RATIO, false);
            Vector3 direction = axis + right * ((realityTargetX * 2f - 1f) * tangent * aspect) +
                                up * ((1f - 2f * realityTargetY) * tangent);
            Vector3 end = overheadPosition + direction * 120f;
            if (!DashboardDrivingView.RealityRay(overheadPosition, end, 1, 0, out hit)) return;
        }
        realityAimPoint = hit;
        using (var node = new OutputArgument())
            if (Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE, hit.X, hit.Y, hit.Z, node, 1, 3f, 0f))
            {
                Vector3 road = node.GetResult<Vector3>();
                if ((road - hit).LengthSquared() <= 12f * 12f && Math.Abs(road.Z - hit.Z) < 4f &&
                    (road - carPosition).LengthSquared() >= 29f * 29f)
                {
                    realityDestination = road;
                    realityAimPoint = road;
                }
            }
    }

    private void DrawRealityTarget(DateTime now)
    {
        if (realityChoosing)
        {
            bool valid = realityDestination.HasValue;
            int red = valid ? 123 : 255, green = valid ? 246 : 191, blue = valid ? 212 : 112;
            Function.Call(Hash.DRAW_RECT, realityTargetX, realityTargetY, .017f, .0025f, red, green, blue, 255, false);
            Function.Call(Hash.DRAW_RECT, realityTargetX, realityTargetY, .0015f, .028f, red, green, blue, 255, false);
            DashboardDrivingView.OverheadLabel("Ctrl+方向键 移动   Ctrl+Enter 确认   Ctrl+Backspace 取消",
                .294f, .802f, .38f, 234, 245, 248);
        }
        if (now < realityMessageUntil)
            DashboardDrivingView.OverheadLabel(realityMessage, .37f, .752f, .42f, 252, 226, 152);
    }

    private static void GetParkingCameraTargets(Vehicle car, out Vector3 position, out Vector3 look)
    {
        float heading = car.Heading * (float)(Math.PI / 180d);
        var forward = new Vector3(-(float)Math.Sin(heading), (float)Math.Cos(heading), 0f);
        look = car.Position + forward * 2.5f;
        position = look - forward * 4f + new Vector3(0f, 0f, 23f);
    }
}
