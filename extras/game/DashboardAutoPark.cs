using System;
using System.Linq;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;

internal sealed class DashboardParkingBay
{
    internal Vector3 Center;
    internal float Heading, HalfWidth, HalfLength;
    internal bool Available, Automatic;
    internal string Issue;
    internal Model3SceneProtocol.BayKind Kind;
    internal Vector3 Forward => Axes(Heading);
    internal Vector3 Right => new Vector3(Forward.Y, -Forward.X, 0f);

    internal static Vector3 Axes(float heading)
    {
        float angle = heading * (float)(Math.PI / 180.0);
        return new Vector3(-(float)Math.Sin(angle), (float)Math.Cos(angle), 0f);
    }

    internal Vector3 At(float x, float y) => Center + Right * x + Forward * y;
    internal static float DotXY(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y;
}

public sealed partial class GtaDouyinPhone
{
    private static readonly Model ParkingDriverModel = new Model("s_m_m_gentransport");
    private DashboardParkingBay parkingBay;
    private bool parkingSelecting;
    private Model3SceneProtocol.Maneuver parkingManeuver;
    private Model3SceneProtocol.Park parkingResult;
    private float parkingX, parkingY, parkingHeading;
    private DateTime parkingNextScan, parkingFeedbackUntil;
    private string parkingFeedback;
    private ParkingMove parkingMove;
    private ParkingMove parkingHandoff;

    private sealed class ParkingMove
    {
        internal Vehicle Car;
        internal Ped Player, Driver;
        internal VehicleSeat Seat;
        internal DashboardParkingBay Bay;
        internal int Deadline, Started, NextCheck, NextReport;
        internal int Attempts;
        internal bool Centering, GuidedReverse;
        internal int NextPathCheck, PreviousSteer;
        internal float ApproachLength, ApproachSide, ApproachSlope;
    }

    private bool ParkingOperationActive => parkingMove != null;

    private void SetParkingFeedback(string text, DateTime now)
    {
        parkingFeedback = text;
        parkingFeedbackUntil = now.AddSeconds(4);
    }

    private void BeginParkingSelection(Vehicle car, DateTime now)
    {
        if (car.Speed > .6f || car.GetPedOnSeat(VehicleSeat.Driver) != Game.Player.Character ||
            parkingHandoff != null)
        {
            SetParkingFeedback("请停车并坐回驾驶位", now);
            return;
        }
        parkingSelecting = true;
        parkingResult = Model3SceneProtocol.Park.Observe;
        parkingX = 0f;
        parkingY = 6f;
        parkingHeading = car.Heading;
        parkingNextScan = DateTime.MinValue;
        parkingFeedback = null;
        Log("Model 3 autopark selecting");
    }

    private bool ApplyParkingInput(Vehicle car, Keys key, DateTime now)
    {
        if (!realityParking) return false;
        if (parkingMove != null)
        {
            if (key == Keys.Back || key == Keys.F11)
                FinishAutoPark("已取消泊车，已交还驾驶", now);
            return true;
        }

        if (key == Keys.Enter)
        {
            if (!parkingSelecting)
            {
                BeginParkingSelection(car, now);
                if (parkingSelecting && parkingCandidates.Count > 0) SelectParkingCandidate(0, now);
            }
            else
            {
                if (parkingCandidateIndex >= 0) ValidateParkingBay(car, parkingBay, parkingBay.Center.Z + .55f);
                else ScanParkingBay(car);
                if (parkingBay?.Available == true) BeginAutoPark(car, now);
                else SetParkingFeedback("车位不可用，移动方框后再确认", now);
            }
            return true;
        }
        if (key == Keys.Space)
        {
            if (!parkingSelecting) BeginParkingSelection(car, now);
            if (!parkingSelecting) return true;
            if (parkingManual && parkingCandidates.Count > 0)
                SelectParkingCandidate(0, now);
            else
            {
                parkingManual = true;
                parkingCandidateIndex = -1;
                parkingNextScan = DateTime.MinValue;
            }
            return true;
        }
        if ((key == Keys.Left || key == Keys.Right) && !parkingManual && parkingCandidates.Count > 0)
        {
            if (!parkingSelecting) BeginParkingSelection(car, now);
            if (parkingSelecting)
                SelectParkingCandidate(parkingCandidateIndex < 0 ? 0 : parkingCandidateIndex + (key == Keys.Left ? -1 : 1), now);
            return true;
        }
        if (!parkingSelecting && key != Keys.Tab) return false;
        if (parkingCandidateIndex >= 0 &&
            (key == Keys.Up || key == Keys.Down || key == Keys.PageUp || key == Keys.PageDown)) return true;

        switch (key)
        {
            case Keys.Tab:
                parkingManeuver = (Model3SceneProtocol.Maneuver)(((int)parkingManeuver + 1) % 3);
                StartParkingSurvey(car, now, keepSelection: parkingCandidateIndex >= 0);
                SetParkingFeedback("泊车方式已切换", now);
                return true;
            case Keys.F11:
                ResetParkingSelection();
                return false;
            case Keys.Back:
                ResetParkingSelection();
                return true;
            case Keys.Left: parkingX = Math.Max(-9f, parkingX - .65f); break;
            case Keys.Right: parkingX = Math.Min(9f, parkingX + .65f); break;
            case Keys.Up: parkingY = Math.Min(13f, parkingY + .65f); break;
            case Keys.Down: parkingY = Math.Max(-8f, parkingY - .65f); break;
            case Keys.PageUp: parkingHeading = (parkingHeading + 15f) % 360f; break;
            case Keys.PageDown: parkingHeading = (parkingHeading + 345f) % 360f; break;
            default: return true;
        }
        parkingNextScan = DateTime.MinValue;
        return true;
    }

    private void ResetParkingSelection()
    {
        parkingSelecting = false;
        parkingBay = null;
        parkingCandidateIndex = -1;
        parkingManual = false;
    }

    private void ScanParkingBay(Vehicle car)
    {
        Vector3 at = car.GetOffsetPosition(new Vector3(parkingX, parkingY, 0f));
        var kind = parkingManeuver == Model3SceneProtocol.Maneuver.Parallel && PointOnParkingRoad(car, at)
            ? Model3SceneProtocol.BayKind.Curb : Model3SceneProtocol.BayKind.Open;
        var bay = CreateParkingBay(car, at - new Vector3(0f, 0f, .4f), parkingHeading, kind);
        parkingBay = bay;
        ValidateParkingBay(car, bay, at.Z);
    }

    private static DashboardParkingBay CreateParkingBay(Vehicle car, Vector3 center, float heading, Model3SceneProtocol.BayKind kind)
    {
        var bounds = car.Model.Dimensions;
        return new DashboardParkingBay {
            Center = center,
            Heading = heading,
            Kind = kind,
            Issue = "找不到可用于泊车的地面",
            HalfWidth = (bounds.Item2.X - bounds.Item1.X) * .5f + (kind == Model3SceneProtocol.BayKind.Curb ? .48f : .30f),
            HalfLength = (bounds.Item2.Y - bounds.Item1.Y) * .5f + (kind == Model3SceneProtocol.BayKind.Curb ? .82f : .60f)
        };
    }

    private static void ValidateParkingBay(Vehicle car, DashboardParkingBay bay, float probeHeight)
    {
        Vector3 at = new Vector3(bay.Center.X, bay.Center.Y, probeHeight);
        bay.Available = false;
        bay.Issue = "找不到可用于泊车的地面";
        if (TryParkingGround(car, at, out Vector3 ground, out MaterialHash material))
        {
            bay.Center = ground;
            float distance = (bay.Center - car.Position).LengthSquared();
            bay.Issue = bay.Automatic && !IsParkingPaved(material) ? "候选点没有铺装路面" :
                        distance < 4.25f * 4.25f || distance > 18f * 18f ? "将车位移到 4 至 18 米内" :
                        !ParkingGroundIsEven(car, bay) ? "地面不平或跨越路沿" :
                        !ParkingBayClear(car, bay, includeFixed: true) ? "车位范围内有障碍" : null;
            bay.Available = bay.Issue == null;
        }
    }

    private static bool TryParkingGround(Vehicle car, Vector3 at, out Vector3 ground, out MaterialHash material)
    {
        int handle = Function.Call<int>(Hash.START_EXPENSIVE_SYNCHRONOUS_SHAPE_TEST_LOS_PROBE,
            at.X, at.Y, at.Z + 1.1f, at.X, at.Y, at.Z - 2f, 1, car.Handle, 7);
        using (var hit = new OutputArgument())
        using (var point = new OutputArgument())
        using (var normal = new OutputArgument())
        using (var surface = new OutputArgument())
        using (var entity = new OutputArgument())
        {
            bool found = Function.Call<int>(Hash.GET_SHAPE_TEST_RESULT_INCLUDING_MATERIAL, handle, hit,
                point, normal, surface, entity) == 2 && hit.GetResult<bool>();
            ground = found ? point.GetResult<Vector3>() : Vector3.Zero;
            material = found ? (MaterialHash)surface.GetResult<uint>() : default;
            return found;
        }
    }

    private static bool IsParkingPaved(MaterialHash material) =>
        material == MaterialHash.Tarmac || material == MaterialHash.TarmacPainted ||
        material == MaterialHash.TarmacPothole || material == MaterialHash.Concrete ||
        material == MaterialHash.ConcretePothole || material == MaterialHash.ConcreteDusty ||
        material == MaterialHash.ConcretePavement || material == MaterialHash.PavingSlab ||
        material == MaterialHash.BrickPavement;

    private static bool ParkingGroundIsEven(Vehicle car, DashboardParkingBay bay)
    {
        foreach (int side in new[] { -1, 1 })
            foreach (int end in new[] { -1, 1 })
            {
                Vector3 corner = bay.At(side * bay.HalfWidth, end * bay.HalfLength);
                if (!DashboardDrivingView.RealityRay(corner + new Vector3(0f, 0f, .85f),
                     corner - new Vector3(0f, 0f, .85f), 1, car.Handle, out Vector3 surface) ||
                     Math.Abs(surface.Z - bay.Center.Z) > .44f)
                    return false;
            }
        return true;
    }

    private static bool ParkingBayClear(Vehicle car, DashboardParkingBay bay, bool includeFixed)
    {
        foreach (Vehicle other in World.GetNearbyVehicles(bay.Center, 10f))
        {
            if (other == car || !other.Exists() || Math.Abs(other.Position.Z - bay.Center.Z) > 2.4f) continue;
            var bounds = other.Model.Dimensions;
            Vector3 forward = DashboardParkingBay.Axes(other.Heading);
            Vector3 right = new Vector3(forward.Y, -forward.X, 0f);
            Vector3 center = other.GetOffsetPosition((bounds.Item1 + bounds.Item2) * .5f);
            Vector3 offset = center - bay.Center;
            float width = (bounds.Item2.X - bounds.Item1.X) * .5f;
            float length = (bounds.Item2.Y - bounds.Item1.Y) * .5f;
            bool Overlaps(Vector3 axis)
            {
                float a = bay.HalfWidth * Math.Abs(DashboardParkingBay.DotXY(bay.Right, axis)) +
                          bay.HalfLength * Math.Abs(DashboardParkingBay.DotXY(bay.Forward, axis));
                float b = width * Math.Abs(DashboardParkingBay.DotXY(right, axis)) +
                          length * Math.Abs(DashboardParkingBay.DotXY(forward, axis));
                return Math.Abs(DashboardParkingBay.DotXY(offset, axis)) < a + b;
            }
            if (Overlaps(bay.Right) && Overlaps(bay.Forward) && Overlaps(right) && Overlaps(forward)) return false;
        }

        foreach (Ped person in World.GetNearbyPeds(bay.Center, 4f))
        {
            if (!person.Exists() || !person.IsOnFoot || person == Game.Player.Character) continue;
            Vector3 delta = person.Position - bay.Center;
            if (Math.Abs(delta.Z) < 2f &&
                Math.Abs(DashboardParkingBay.DotXY(delta, bay.Right)) < bay.HalfWidth + .3f &&
                Math.Abs(DashboardParkingBay.DotXY(delta, bay.Forward)) < bay.HalfLength + .3f) return false;
        }
        if (!includeFixed) return true;

        Vector3 lift = new Vector3(0f, 0f, .58f);
        for (int side = -1; side <= 1; side++)
        {
            float x = side * bay.HalfWidth * .92f;
            if (DashboardDrivingView.RealityRay(bay.At(x, -bay.HalfLength) + lift,
                bay.At(x, bay.HalfLength) + lift, 1 | 16, car.Handle, out _)) return false;
        }
        return true;
    }

    private void BeginAutoPark(Vehicle car, DateTime now)
    {
        Ped player = Game.Player.Character;
        if (car.Speed > .6f || car.GetPedOnSeat(VehicleSeat.Driver) != player || parkingHandoff != null)
        {
            SetParkingFeedback("请停车并坐回驾驶位", now);
            return;
        }
        VehicleSeat? passengerSeat = Enumerable.Range(0, car.PassengerCapacity).Select(index => (VehicleSeat)index)
            .Where(seat => car.IsSeatFree(seat)).Select(seat => (VehicleSeat?)seat).FirstOrDefault();
        if (!passengerSeat.HasValue)
        {
            SetParkingFeedback("需要留一个空乘客座", now);
            return;
        }
        Function.Call(Hash.REQUEST_MODEL, ParkingDriverModel.Hash);
        parkingMove = new ParkingMove {
            Car = car, Player = player, Seat = passengerSeat.Value, Bay = parkingBay,
            Deadline = Game.GameTime + 4500
        };
        parkingSelecting = false;
        parkingFeedback = null;
        Log(FormattableString.Invariant($"Model 3 autopark accepted mode={parkingManeuver} x={parkingBay.Center.X:F3} y={parkingBay.Center.Y:F3} z={parkingBay.Center.Z:F3} heading={parkingBay.Heading:F1}"));
    }

    private void UpdateAutoPark(Vehicle car, DateTime now)
    {
        if (parkingSelecting)
        {
            if (car.Speed > 1.0f) ResetParkingSelection();
            else if (now >= parkingNextScan)
            {
                if (parkingCandidateIndex >= 0) ValidateParkingBay(car, parkingBay, parkingBay.Center.Z + .55f);
                else ScanParkingBay(car);
                parkingNextScan = now.AddMilliseconds(240);
            }
        }
        ParkingMove move = parkingMove;
        if (move == null) return;
        int tick = Game.GameTime;
        if (car != move.Car || !car.Exists() || !car.IsDriveable || move.Player.CurrentVehicle != car)
        {
            FinishAutoPark("泊车已中止", now);
            return;
        }
        if (tick > move.Deadline)
        {
            FinishAutoPark("未能在时限内泊入，已交还驾驶", now);
            return;
        }
        if (move.Driver == null)
        {
            if (!ParkingDriverModel.IsLoaded) return;
            if (!car.IsSeatFree(move.Seat) || !ParkingBayClear(car, move.Bay, includeFixed: false))
            {
                FinishAutoPark("乘客座或车位被占用，已取消", now);
                return;
            }
            move.Player.SetIntoVehicle(car, move.Seat);
            if (car.GetPedOnSeat(move.Seat) != move.Player || !car.IsSeatFree(VehicleSeat.Driver))
            {
                FinishAutoPark("无法接管驾驶位，已取消", now);
                return;
            }
            move.Driver = car.CreatePedOnSeat(VehicleSeat.Driver, ParkingDriverModel);
            ParkingDriverModel.MarkAsNoLongerNeeded();
            if (move.Driver == null || !move.Driver.Exists() || car.GetPedOnSeat(VehicleSeat.Driver) != move.Driver)
            {
                FinishAutoPark("无法接管驾驶位，已取消", now);
                return;
            }
            move.Driver.IsPersistent = true;
            move.Driver.IsVisible = false;
            move.Driver.BlockPermanentEvents = true;
            car.IsEngineRunning = true;
            if (Function.Call<bool>(Hash.IS_VEHICLE_BEING_BROUGHT_TO_HALT, car.Handle))
                Function.Call(Hash.STOP_BRINGING_VEHICLE_TO_HALT, car.Handle);
            Function.Call(Hash.SET_DRIVER_ABILITY, move.Driver.Handle, 1f);
            Function.Call(Hash.SET_DRIVER_AGGRESSIVENESS, move.Driver.Handle, 0f);
            move.Started = tick;
            move.Deadline = tick + 36000;
            var modelBounds = car.Model.Dimensions;
            Vector3 initialOffset = car.GetOffsetPosition((modelBounds.Item1 + modelBounds.Item2) * .5f) - move.Bay.Center;
            float initialHeading = Math.Abs((car.Heading - move.Bay.Heading + 540f) % 360f - 180f);
            float side = DashboardParkingBay.DotXY(initialOffset, move.Bay.Right);
            float approach = DashboardParkingBay.DotXY(initialOffset, move.Bay.Forward);
            if (parkingManeuver != Model3SceneProtocol.Maneuver.Forward && initialHeading <= 14f &&
                Math.Abs(side) <= 3.6f && approach >= Math.Max(3.5f, Math.Abs(side) * 2.4f + 1f))
            {
                move.GuidedReverse = true;
                move.ApproachLength = approach;
                move.ApproachSide = side;
                Vector3 carAxis = DashboardParkingBay.Axes(car.Heading);
                move.ApproachSlope = DashboardParkingBay.DotXY(carAxis, move.Bay.Right) /
                    DashboardParkingBay.DotXY(carAxis, move.Bay.Forward);
                move.PreviousSteer = tick;
                move.Deadline = tick + 23000;
                Log(FormattableString.Invariant($"Model 3 autopark guided reverse starts side={side:F2} approach={approach:F2}"));
                return;
            }
            ParkType technique = parkingManeuver == Model3SceneProtocol.Maneuver.Parallel ? ParkType.Parallel :
                parkingManeuver == Model3SceneProtocol.Maneuver.Reverse ? ParkType.PerpendicularBackIn : ParkType.PerpendicularNoseIn;
            IssueNativeParking(move, technique);
            return;
        }
        if (!move.Driver.Exists() || car.GetPedOnSeat(VehicleSeat.Driver) != move.Driver ||
            Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, (int)GTA.Control.VehicleBrake) ||
            Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, (int)GTA.Control.VehicleAccelerate) ||
            Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, (int)GTA.Control.VehicleExit))
        {
            FinishAutoPark("已接管，泊车取消", now);
            return;
        }

        var bounds = car.Model.Dimensions;
        Vector3 center = car.GetOffsetPosition((bounds.Item1 + bounds.Item2) * .5f);
        Vector3 offset = center - move.Bay.Center;
        float dx = Math.Abs(DashboardParkingBay.DotXY(offset, move.Bay.Right));
        float dy = Math.Abs(DashboardParkingBay.DotXY(offset, move.Bay.Forward));
        float heading = Math.Abs((car.Heading - move.Bay.Heading + 540f) % 360f - 180f);
        if (tick >= move.NextReport)
        {
            move.NextReport = tick + 1800;
            float direction = DashboardParkingBay.DotXY(car.Velocity, DashboardParkingBay.Axes(car.Heading));
            Log(FormattableString.Invariant($"Model 3 autopark moving lateral={dx:F2} longitudinal={dy:F2} headingError={heading:F1} yaw={car.Heading:F1} side={DashboardParkingBay.DotXY(offset, move.Bay.Right):F2} kmh={car.Speed * 3.6f:F1} signedMps={direction:F2}"));
        }
        if (tick >= move.NextCheck)
        {
            move.NextCheck = tick + 390;
            if (!ParkingBayClear(car, move.Bay, includeFixed: false))
            {
                FinishAutoPark("车位出现障碍，泊车已取消", now);
                return;
            }
        }

        Vector3 carForward = DashboardParkingBay.Axes(car.Heading);
        Vector3 carRight = new Vector3(carForward.Y, -carForward.X, 0f);
        float halfWidth = (bounds.Item2.X - bounds.Item1.X) * .5f;
        float halfLength = (bounds.Item2.Y - bounds.Item1.Y) * .5f;
        float ProjectedHalfSize(Vector3 axis)
            => Math.Abs(DashboardParkingBay.DotXY(carRight, axis)) * halfWidth +
               Math.Abs(DashboardParkingBay.DotXY(carForward, axis)) * halfLength;
        bool inside = dx + ProjectedHalfSize(move.Bay.Right) <= move.Bay.HalfWidth &&
                      dy + ProjectedHalfSize(move.Bay.Forward) <= move.Bay.HalfLength;
        bool inBay = inside && heading < 14f && Math.Abs(offset.Z) < 1.6f;
        if (inBay && (move.Centering || move.GuidedReverse && car.Speed < .50f && heading < 7f || car.Speed < .29f))
        {
            car.ForwardSpeed = 0f;
            Log(FormattableString.Invariant($"Model 3 autopark completed mode={parkingManeuver} lateral={dx:F2} longitudinal={dy:F2} headingError={heading:F1} kmh={car.Speed * 3.6f:F1}"));
            FinishAutoPark("已泊入车位，已交还驾驶", now, completed: true);
        }
        else
        {
            if (move.GuidedReverse)
            {
                if (!UpdateGuidedReverse(move, tick, offset, halfWidth, bounds.Item1.Y, bounds.Item1.Z))
                    FinishAutoPark("倒车路径被挡住或偏离车位，已交还驾驶", now);
                return;
            }
            bool aligned = dx + ProjectedHalfSize(move.Bay.Right) <= move.Bay.HalfWidth && heading < 8f;
            bool settling = tick - move.Started >= 2300 && car.Speed < .32f && dy <= 2f;
            bool nearParallel = parkingManeuver == Model3SceneProtocol.Maneuver.Parallel && dy <= 3.4f &&
                car.Speed < 3.4f && (tick - move.Started > 3500);
            if (move.Centering || aligned && (settling || nearParallel))
            {
                float correction = -DashboardParkingBay.DotXY(offset, carForward);
                float direction = correction < 0f ? -1f : 1f;
                if (!move.Centering)
                {
                    move.Centering = true;
                    move.Deadline = Math.Min(move.Deadline, tick + 4200);
                    Function.Call(Hash.CLEAR_PED_TASKS, move.Driver.Handle);
                    Log("Model 3 autopark final centering");
                }
                if (heading >= 9f || (dx + ProjectedHalfSize(move.Bay.Right) > move.Bay.HalfWidth))
                {
                    FinishAutoPark("未能对准车位，已交还驾驶", now);
                    return;
                }
                float bumper = direction > 0f ? bounds.Item2.Y : bounds.Item1.Y;
                if (!ParkingPathClear(move, tick, carForward, direction, bumper, halfWidth, bounds.Item1.Z))
                {
                    FinishAutoPark("泊车校正时发现障碍，已交还驾驶", now);
                    return;
                }
                car.ForwardSpeed = direction * Math.Min(.62f, Math.Max(.50f, Math.Abs(correction)));
                return;
            }
            if (tick - move.Started > 3800 && car.Speed < .30f)
            {
                int status = Function.Call<int>(Hash.GET_SCRIPT_TASK_STATUS, move.Driver.Handle, (uint)ScriptTaskNameHash.VehiclePark);
                if (status >= (int)ScriptTaskStatus.Finished)
                {
                    if (move.Attempts == 1 && parkingManeuver == Model3SceneProtocol.Maneuver.Forward)
                    {
                        move.Started = tick;
                        IssueNativeParking(move, ParkType.PerpendicularBackIn);
                    }
                    else FinishAutoPark("车辆未进入所选范围，已交还驾驶", now);
                }
            }
        }
    }

    private static bool UpdateGuidedReverse(ParkingMove move, int tick, Vector3 offset, float halfWidth,
        float rear, float floor)
    {
        Vehicle car = move.Car;
        DashboardParkingBay bay = move.Bay;
        float along = DashboardParkingBay.DotXY(offset, bay.Forward);
        float across = DashboardParkingBay.DotXY(offset, bay.Right);
        if (along < -.34f || Math.Abs(across) > Math.Abs(move.ApproachSide) + 1.3f)
            return false;

        float lookBehind = Math.Min(1.65f, Math.Max(.72f, along));
        float taper = Math.Min(1.3f, move.ApproachLength * .20f);
        float curvedLength = move.ApproachLength - taper;
        float t = Math.Max(0f, Math.Min(1f, (along - lookBehind - taper) / curvedLength));
        float nextSide = move.ApproachSide * t * t * (3f - 2f * t) +
            move.ApproachSlope * curvedLength * t * t * (t - 1f);
        // Turn toward the bay early enough to leave a straight final section.
        float correction = (across - nextSide) / lookBehind;
        float alignment = Math.Max(0f, Math.Min(1f, (along - .50f) / 1.1f));
        if (Math.Abs(across) < .35f) correction *= alignment;
        Vector3 aim = bay.Forward + bay.Right * correction;
        float desired = (float)(Math.Atan2(-aim.X, aim.Y) * 180d / Math.PI);
        float steer = (desired - car.Heading + 900f) % 360f - 180f;
        float dt = Math.Min(.08f, Math.Max(0f, (tick - move.PreviousSteer) * .001f));
        move.PreviousSteer = tick;
        Vector3 forward = DashboardParkingBay.Axes(car.Heading);
        if (!ParkingPathClear(move, tick, forward, -1f, rear, halfWidth, floor)) return false;

        // Advance through normal GTA collisions at walking speed. No position warp is used.
        float rotation = Math.Max(-23f * dt, Math.Min(23f * dt, steer));
        car.Heading = (car.Heading + rotation + 360f) % 360f;
        float speedLimit = Math.Abs(steer) >= 10f ? .60f : 1.25f;
        float speed = along > .18f ? Math.Min(speedLimit, Math.Max(.22f, along * .62f)) : 0f;
        car.ForwardSpeed = -speed;
        return true;
    }

    private static bool ParkingPathClear(ParkingMove move, int tick, Vector3 forward, float sign,
        float bumper, float width, float floor)
    {
        if (tick < move.NextPathCheck) return true;
        move.NextPathCheck = tick + 115;
        for (int side = -1; side <= 1; side++)
        {
            Vector3 start = move.Car.GetOffsetPosition(new Vector3(side * width * .86f, bumper, floor + .60f));
            if (DashboardDrivingView.RealityRay(start, start + forward * (sign * 1.05f),
                                                1 | 2 | 4 | 16, move.Car.Handle, out _)) return false;
        }
        return true;
    }

    private static void IssueNativeParking(ParkingMove move, ParkType type)
    {
        move.Attempts++;
        move.Driver.Task.ParkVehicle(move.Car, move.Bay.Center, move.Bay.Heading, type, 2.5f, true);
    }

    private void FinishAutoPark(string message, DateTime now, bool completed = false)
    {
        ParkingMove move = parkingMove;
        parkingMove = null;
        if (move != null)
        {
            if (move.Car.Exists() && move.Player.Exists() && move.Player.CurrentVehicle == move.Car)
            {
                if (move.Driver != null && move.Driver.Exists())
                {
                    move.Car.ForwardSpeed = 0f;
                    if (move.GuidedReverse) move.Car.SteeringAngle = 0f;
                }
                parkingHandoff = move;
                move.Deadline = Game.GameTime + 1400;
            }
            if (move.Driver != null && move.Driver.Exists()) move.Driver.Delete();
            ParkingDriverModel.MarkAsNoLongerNeeded();
            RestoreParkingDriver();
            if (message != null) Log("Model 3 autopark result " + message);
        }
        if (message != null)
        {
            SetParkingFeedback(message, now);
            parkingResult = completed ? Model3SceneProtocol.Park.Complete : Model3SceneProtocol.Park.Cancelled;
            parkingFeedbackUntil = now.AddSeconds(18);
        }
    }

    private void RestoreParkingDriver()
    {
        ParkingMove move = parkingHandoff;
        if (move == null) return;
        Vehicle car = move.Car;
        if (!car.Exists() || !move.Player.Exists() || move.Player.CurrentVehicle != car || Game.GameTime > move.Deadline)
        {
            parkingHandoff = null;
            return;
        }
        if (car.GetPedOnSeat(VehicleSeat.Driver) != move.Player && car.IsSeatFree(VehicleSeat.Driver))
            move.Player.SetIntoVehicle(car, VehicleSeat.Driver);
        if (car.GetPedOnSeat(VehicleSeat.Driver) == move.Player)
        {
            if (Function.Call<bool>(Hash.IS_VEHICLE_BEING_BROUGHT_TO_HALT, car.Handle))
                Function.Call(Hash.STOP_BRINGING_VEHICLE_TO_HALT, car.Handle);
            Log("Model 3 autopark driver seat restored");
            parkingHandoff = null;
        }
    }
}
