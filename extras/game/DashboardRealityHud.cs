using System;
using System.Globalization;
using GTA;
using GTA.Math;
using GTA.Native;

internal sealed partial class DashboardDrivingView
{
    private DateTime nextRealityHud, nextParkingRanges, nextRealityDistance;
    private Vector3? measuredRealityGoal;
    private int realityRouteMetres, realityTurnMetres;
    private float realityEstimateSpeed = 32f, parkingFront, parkingRear;
    private string realityStreet, realityNextStreet, realityDestinationStreet;
    private string realityTurn;
    private Vector3? realityTurnPoint;
    private Vector3 realityTurnDirection;

    private Model3SceneProtocol.Turn liveTurn;
    internal bool RealityAssistActive => navigationMode == "active" || navigationMode == "assist" || navigationMode == "starting";
    internal string RealityTelemetry => $"turn={realityTurn ?? "straight"} roadMetres={realityRouteMetres}" +
        $" front={parkingFront:0.0} rear={parkingRear:0.0}" +
        (navigationGoal is Vector3 goal ? FormattableString.Invariant($" goal={goal.X:F3},{goal.Y:F3},{goal.Z:F3}") : "");

    private void DrawRealityHud(Vehicle car, DateTime now, bool parking, int zoom, Vector3 forward, bool routeBehind)
    {
        if (now >= nextRealityHud)
        {
            nextRealityHud = now.AddMilliseconds(350);
            UpdateRealityHud(car, now);
        }
        if (parking && now >= nextParkingRanges)
        {
            nextParkingRanges = now.AddMilliseconds(175);
            ScanParkingRanges(car);
        }

        // A slight cool glaze separates the visualization from the cockpit and normal chase camera.
        Function.Call(Hash.DRAW_RECT, .5f, .5f, 1f, 1f, 21, 46, 66, 15, false);

        RealityPanel(.105f, .121f, .146f, .154f);
        OverheadLabel(Math.Round(car.Speed * 3.6f).ToString("0", CultureInfo.InvariantCulture) + " km/h",
                      .046f, .061f, .65f, 245, 250, 251);
        OverheadLabel(RealityAssistActive ? "自动驾驶" : "手动驾驶", .047f, .120f, .34f,
                      RealityAssistActive ? 115 : 202, RealityAssistActive ? 246 : 214, RealityAssistActive ? 210 : 223);
        OverheadLabel(ShortRoad(realityStreet, "洛圣都"), .047f, .153f, .30f, 173, 191, 203);

        if (parking)
        {
            RealityPanel(.50f, .120f, .228f, .141f);
            OverheadLabel("泊车观察", .404f, .068f, .46f, 244, 251, 253);
            DrawParkingRange("前方", parkingFront, .404f);
            DrawParkingRange("后方", parkingRear, .514f);
            var bounds = car.Model.Dimensions;
            DrawBumperGuides(car, bounds.Item2.Y + .08f, 1f, bounds.Item2.X * .78f, parkingFront);
            DrawBumperGuides(car, bounds.Item1.Y - .08f, -1f, bounds.Item2.X * .78f, parkingRear);
        }
        else
        {
            if (navigationGoal.HasValue)
            {
                RealityPanel(.282f, .104f, .189f, .120f);
                string maneuver = routeBehind ? "导航路线在车后" : realityTurn == null ? "沿当前道路行驶" :
                    realityTurn + "   " + FormatRealityDistance(realityTurnMetres);
                OverheadLabel(maneuver, .204f, .063f, .42f, 159, 244, 223);
                OverheadLabel(ShortRoad(realityNextStreet, ShortRoad(realityStreet, "GTA 导航")),
                              .204f, .115f, .33f, 221, 239, 244);
                if (realityTurnPoint.HasValue && RealityForward(realityTurnPoint.Value, car.Position, forward) > 2f)
                    DrawRealityTurnArrow(realityTurnPoint.Value, realityTurnDirection);

                RealityPanel(.854f, .877f, .220f, .116f);
                OverheadLabel(ShortRoad(realityDestinationStreet, "目的地"), .759f, .829f, .37f, 237, 250, 252);
                string remaining = realityRouteMetres > 0
                    ? FormatRealityDistance(realityRouteMetres) + "   约 " +
                      Math.Max(1, (int)Math.Ceiling(realityRouteMetres * .06 / realityEstimateSpeed)) + " 分钟"
                    : FormatRealityDistance((int)Math.Sqrt(FlatDistanceSquared(navigationGoal.Value, car.Position))) +
                      "   直线";
                OverheadLabel(remaining, .759f, .874f, .34f, 164, 239, 219);
            }
        }

        RealityPanel(.50f, .949f, .416f, .047f);
        string controls = parking ? "Ctrl+F11 返回导航   ·   距离为保险杠至障碍物" :
            "Ctrl+ ↑↓ " + (zoom == 0 ? "近景" : zoom == 1 ? "标准" : "广角") +
            "     Ctrl+Enter 设点     Ctrl+F11 泊车     Ctrl+F7 CarPlay";
        OverheadLabel(controls, .304f, .931f, .30f, 213, 230, 236);
    }

    private void UpdateRealityHud(Vehicle car, DateTime now)
    {
        Vector3 origin = car.Position;
        realityStreet = World.GetStreetName(origin);
        realityDestinationStreet = navigationGoal.HasValue ? World.GetStreetName(navigationGoal.Value) : null;
        if (now >= nextRealityDistance || measuredRealityGoal != navigationGoal)
        {
            measuredRealityGoal = navigationGoal;
            nextRealityDistance = now.AddSeconds(2);
            realityRouteMetres = navigationGoal.HasValue && navigationSlot >= 0 && route.Count >= 2
                ? MeasureRealityRoute(origin, navigationGoal.Value) : 0;
        }
        float speed = car.Speed * 3.6f;
        if (speed >= 12f) realityEstimateSpeed += (Math.Max(18f, Math.Min(80f, speed)) - realityEstimateSpeed) * .05f;

        liveTurn = Model3SceneProtocol.Turn.None;
        realityTurn = realityNextStreet = null;
        realityTurnPoint = null;
        int count = route.Count;
        float distance = count > 0 ? FlatLength(route[0] - origin) : 0f;
        for (int i = 1; i + 3 < count; i++)
        {
            Vector3 segment = route[i] - route[i - 1];
            float step = FlatLength(segment);
            if (step > 13f) break;
            distance += step;
            if (i < 3 || distance < 9f) continue;

            Vector3 incoming = route[i - 1] - route[i - 3];
            Vector3 outgoing = route[i + 3] - route[i + 1];
            float inLength = FlatLength(incoming), outLength = FlatLength(outgoing);
            if (inLength < 3f || outLength < 3f) continue;

            float dot = (incoming.X * outgoing.X + incoming.Y * outgoing.Y) / (inLength * outLength);
            if (dot >= .80f) continue;

            float cross = incoming.X * outgoing.Y - incoming.Y * outgoing.X;
            liveTurn = dot < -.60f ? Model3SceneProtocol.Turn.UTurn :
                cross > 0f ? Model3SceneProtocol.Turn.Left : Model3SceneProtocol.Turn.Right;
            realityTurn = liveTurn == Model3SceneProtocol.Turn.UTurn ? "掉头" :
                liveTurn == Model3SceneProtocol.Turn.Left ? "左转" : "右转";
            realityTurnMetres = (int)Math.Round(distance / 5f) * 5;
            realityNextStreet = World.GetStreetName(route[Math.Min(i + 6, count - 1)]);
            realityTurnPoint = route[i + 1];
            realityTurnDirection = new Vector3(outgoing.X / outLength, outgoing.Y / outLength, 0f);
            break;
        }
    }

    private int MeasureRealityRoute(Vector3 origin, Vector3 goal)
    {
        int metres = Function.Call<int>(Hash.GET_GPS_BLIP_ROUTE_LENGTH);
        if (metres > 0 && navigationSlot == 1) return metres;
        float straight = FlatLength(goal - origin);

        // The normal map waypoint uses GPS slot 0. Measure the end of that active path.
        using (var point = new OutputArgument())
        {
            bool Sample(int distance, out Vector3 position)
            {
                bool exists = Function.Call<bool>(Hash.GET_POS_ALONG_GPS_TYPE_ROUTE, point, true,
                                                    (float)distance, navigationSlot);
                position = exists ? point.GetResult<Vector3>() : Vector3.Zero;
                return exists;
            }

            int low = 2, high = Math.Min(50000, Math.Max(180, (int)(straight * 2.8f + 250f)));
            Vector3 last = route[0];
            bool clamps = Sample(high, out Vector3 end) && FlatDistanceSquared(end, goal) < 55f * 55f;
            while (high - low > 4)
            {
                int middle = (low + high) / 2;
                if (Sample(middle, out Vector3 probe) &&
                    (!clamps || FlatDistanceSquared(probe, end) > 2.25f))
                {
                    low = middle;
                    last = probe;
                }
                else high = middle;
            }
            if (low + 55f >= straight && FlatDistanceSquared(last, goal) < 55f * 55f) return low;
        }

        float estimate = Function.Call<float>(Hash.CALCULATE_TRAVEL_DISTANCE_BETWEEN_POINTS,
                                               origin.X, origin.Y, origin.Z, goal.X, goal.Y, goal.Z);
        return estimate >= Math.Max(1f, straight - 25f) && estimate < 90000f ? (int)estimate : 0;
    }

    private static void DrawRealityTurnArrow(Vector3 at, Vector3 direction)
    {
        Vector3 center = at + new Vector3(0f, 0f, .45f);
        Vector3 cross = new Vector3(direction.Y, -direction.X, 0f);
        Vector3 tip = center + direction * 1.05f;
        Vector3 back = center - direction * .50f;
        RealityLine(tip, back + cross * .51f, 205, 255, 242, 255);
        RealityLine(tip, back - cross * .51f, 205, 255, 242, 255);
        RealityLine(back + cross * .51f, center - direction * .14f, 185, 255, 235, 230);
        RealityLine(back - cross * .51f, center - direction * .14f, 185, 255, 235, 230);
    }

    private static void RealityLine(Vector3 a, Vector3 b, int r, int g, int blue, int alpha)
    {
        Function.Call(Hash.DRAW_LINE, a.X, a.Y, a.Z, b.X, b.Y, b.Z, r, g, blue, alpha);
    }

    private void ScanParkingRanges(Vehicle car)
    {
        var bounds = car.Model.Dimensions;
        float z = bounds.Item1.Z + .55f;
        parkingFront = ScanParkingBumper(car, bounds.Item2.Y + .08f, z, 1f, bounds.Item2.X * .78f);
        parkingRear = ScanParkingBumper(car, bounds.Item1.Y - .08f, z, -1f, bounds.Item2.X * .78f);
    }

    private static float ScanParkingBumper(Vehicle car, float bumper, float z, float direction, float width)
    {
        float nearest = 5f;
        for (int offset = -1; offset <= 1; offset++)
        {
            Vector3 start = car.GetOffsetPosition(new Vector3(offset * width, bumper, z));
            Vector3 end = car.GetOffsetPosition(new Vector3(offset * width, bumper + direction * 5f, z));
            if (RealityRay(start, end, 1 | 2 | 4 | 16, car.Handle, out Vector3 hit))
                nearest = Math.Min(nearest, (hit - start).Length());
        }
        return nearest;
    }

    private static void DrawBumperGuides(Vehicle car, float bumper, float direction, float width, float distance)
    {
        float z = car.Model.Dimensions.Item1.Z + .13f;
        int red = distance <= 1.25f ? 255 : 132, green = distance <= 1.25f ? 161 : 239;
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 start = car.GetOffsetPosition(new Vector3(side * width, bumper, z));
            Vector3 end = car.GetOffsetPosition(new Vector3(side * width, bumper + direction * distance, z));
            RealityLine(start, end, red, green, 205, 182);
        }
    }

    internal static bool RealityRay(Vector3 start, Vector3 end, int flags, int ignore, out Vector3 hit)
    {
        int handle = Function.Call<int>(Hash.START_EXPENSIVE_SYNCHRONOUS_SHAPE_TEST_LOS_PROBE,
            start.X, start.Y, start.Z, end.X, end.Y, end.Z, flags, ignore, 7);
        using (var didHit = new OutputArgument())
        using (var point = new OutputArgument())
        using (var normal = new OutputArgument())
        using (var entity = new OutputArgument())
        {
            bool found = Function.Call<int>(Hash.GET_SHAPE_TEST_RESULT, handle, didHit, point, normal, entity) == 2 &&
                         didHit.GetResult<bool>();
            hit = found ? point.GetResult<Vector3>() : Vector3.Zero;
            if (!found) return false;

            // A reported hit outside the probe segment cannot describe an obstacle on this ray.
            Vector3 direction = end - start, delta = hit - start;
            float t = Vector3.Dot(delta, direction) / Math.Max(.0001f, direction.LengthSquared());
            return t >= -.015f && t <= 1.015f &&
                   (delta - direction * t).LengthSquared() <= .30f * .30f;
        }
    }

    private static void DrawParkingRange(string caption, float distance, float x)
    {
        string value = distance >= 4.99f ? "> 5 m" : distance.ToString("0.0", CultureInfo.InvariantCulture) + " m";
        OverheadLabel(caption + "  " + value, x, .127f, .34f,
                      distance < 1.25f ? 255 : 186, distance < 1.25f ? 177 : 235, 215);
    }

    private static string FormatRealityDistance(int distance)
        => distance < 1000 ? distance.ToString(CultureInfo.InvariantCulture) + " m" :
           (distance / 1000d).ToString("0.00", CultureInfo.InvariantCulture) + " km";

    private static float FlatLength(Vector3 value)
        => (float)Math.Sqrt(value.X * value.X + value.Y * value.Y);

    private static string ShortRoad(string road, string fallback)
        => string.IsNullOrWhiteSpace(road) ? fallback : road.Substring(0, Math.Min(26, road.Length));

    private static void RealityPanel(float x, float y, float width, float height)
    {
        Function.Call(Hash.DRAW_RECT, x, y, width, height, 12, 25, 34, 222, false);
    }
}
