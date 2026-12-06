using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaDouyinPhone
{
    private bool pendingOverheadCamera;
    private Camera overheadCamera;
    private Vector3 overheadPosition, overheadLook;
    private DateTime overheadAt, overheadSettleUntil, nextOverheadLog;

    private void ToggleOverheadCamera(Vehicle car, DateTime now)
    {
        if (overheadCamera != null)
        {
            StopOverheadCamera();
            return;
        }
        if (dashboardPage != DashboardPage.Driving || drivingView == null ||
            Function.Call<int>(Hash.GET_RENDERING_CAM) > 0 ||
            Function.Call<bool>(Hash.NETWORK_IS_SESSION_ACTIVE)) return;

        GetOverheadTargets(car, out overheadPosition, out overheadLook);
        overheadCamera = Camera.Create("DEFAULT_SCRIPTED_CAMERA", overheadPosition, Vector3.Zero, 52f, true,
                                       GTA.EulerRotationOrder.YXZ);
        if (overheadCamera == null || !overheadCamera.Exists())
        {
            overheadCamera = null;
            return;
        }
        overheadCamera.PointAt(overheadLook);
        StartRealityColor();
        Function.Call(Hash.RENDER_SCRIPT_CAMS, true, true, 330, true, false, 0);
        overheadAt = now;
        overheadSettleUntil = now.AddMilliseconds(550);
        nextOverheadLog = now.AddMilliseconds(700);
        Log("Model 3 overhead navigation enabled");
    }

    private static void GetOverheadTargets(Vehicle car, out Vector3 position, out Vector3 look)
        => GetOverheadTargets(car.Position, car.Heading, out position, out look);

    private static void GetOverheadTargets(Vector3 origin, float yaw, out Vector3 position, out Vector3 look)
    {
        float heading = yaw * (float)(Math.PI / 180d);
        var forward = new Vector3(-(float)Math.Sin(heading), (float)Math.Cos(heading), 0f);
        // Keep the car in the lower third while leaving most of the frame for the road ahead.
        position = origin - forward * 15f + new Vector3(0f, 0f, 6.1f);
        look = origin + forward * 7.8f + new Vector3(0f, 0f, .3f);
    }

    private bool UpdateOverheadCamera(Vehicle car, DateTime now)
    {
        if (overheadCamera == null) return false;
        if (!overheadCamera.Exists() || Function.Call<bool>(Hash.NETWORK_IS_SESSION_ACTIVE) ||
            now >= overheadSettleUntil && Function.Call<int>(Hash.GET_RENDERING_CAM) != overheadCamera.Handle)
        {
            StopOverheadCamera();
            return false;
        }

        UpdateRealityControls(car, now);
        GetOverheadTargets(car, out Vector3 position, out Vector3 look);
        if (realityParking) GetParkingCameraTargets(car, out position, out look);
        float blend = OverheadCameraBlend(position - overheadPosition, now - overheadAt);
        overheadAt = now;
        overheadPosition += (position - overheadPosition) * blend;
        overheadLook += (look - overheadLook) * blend;
        overheadCamera.Position = overheadPosition;
        overheadCamera.PointAt(overheadLook);
        float fieldOfView = realityParking ? 49f : RealityZoomFields[realityZoom];
        overheadCamera.FieldOfView += (fieldOfView - overheadCamera.FieldOfView) * blend;

        int segments = drivingView.DrawOverheadNavigation(car, now, realityParking, realityZoom);
        DrawRealityTarget(now);
        Function.Call(Hash.HIDE_HUD_AND_RADAR_THIS_FRAME);
        UpdateRealityCapture(car, now);
        if (realityParking) DrawParkingGuideInWorld(now);
        if (now >= nextOverheadLog)
        {
            Log($"Model 3 overhead navigation route={segments} noseAligned={drivingView.OverheadLeadAligned} zoom={realityZoom} parking={realityParking} grade={realityColorIndex >= 0} {drivingView.RealityTelemetry} kmh={car.Speed * 3.6f:0}");
            nextOverheadLog = now.AddSeconds(3);
        }
        return true;
    }

    internal static float OverheadCameraBlend(Vector3 movement, TimeSpan elapsed)
        => elapsed.TotalMilliseconds > 250 || movement.LengthSquared() > 1600f ? 1f :
           (float)(1d - Math.Exp(-Math.Max(0d, elapsed.TotalMilliseconds) / 145d));

    private void StopOverheadCamera()
    {
        pendingOverheadCamera = false;
        if (overheadCamera == null) return;
        CloseRealityCapture();
        StopRealityControls();
        if (overheadCamera.Exists())
        {
            if (Function.Call<int>(Hash.GET_RENDERING_CAM) == overheadCamera.Handle)
                Function.Call(Hash.RENDER_SCRIPT_CAMS, false, false, 0, true, false, 0);
            overheadCamera.Delete();
        }
        overheadCamera = null;
        Log("Model 3 overhead navigation closed");
    }
}

internal sealed partial class DashboardDrivingView
{
    private readonly List<Vector3> alignedRoute = new List<Vector3>(56);
    internal readonly struct RouteSegment
    {
        internal readonly Vector3 Start, End;
        internal RouteSegment(Vector3 start, Vector3 end) { Start = start; End = end; }
    }
    private readonly List<RouteSegment> overheadSegments = new List<RouteSegment>(56);
    internal bool OverheadLeadAligned { get; private set; }

    internal int DrawOverheadNavigation(Vehicle car, DateTime now, bool parking, int zoom)
    {
        Vector3 position = car.Position;
        UpdateNavigation(car, position, now, maximumRouteDistance: 152);
        Vector3 forward = RouteForward(car.Heading);
        Vector3 nose = RouteNose(car);
        bool routeBehind = route.Count >= 2 &&
                           RealityForward(route[0], position, forward) < -.8f &&
                           RealityForward(route[1], position, forward) < -2f;
        List<RouteSegment> path = GetOverheadRouteSegments(position, nose, forward);
        foreach (RouteSegment segment in path)
        {
            if (parking) break;
            Vector3 a = segment.Start, b = segment.End;
            Vector3 axis = b - a;
            float distance = (float)Math.Sqrt(axis.X * axis.X + axis.Y * axis.Y);
            var side = new Vector3(axis.Y / distance, -axis.X / distance, 0f) * .65f;
            Vector3 left = a - side, right = a + side;
            Vector3 endLeft = b - side, endRight = b + side;
            OverheadRouteTriangle(left, right, endRight);
            OverheadRouteTriangle(left, endRight, endLeft);
            Function.Call(Hash.DRAW_LINE, a.X, a.Y, a.Z, b.X, b.Y, b.Z, 181, 255, 239, 215);
        }
        DrawRealityHud(car, now, parking, zoom, forward, routeBehind);
        return parking ? 0 : path.Count;
    }

    private List<RouteSegment> GetOverheadRouteSegments(Vector3 position, Vector3 nose, Vector3 forward)
    {
        List<Vector3> pathPoints = AlignRouteLead(nose, forward);
        float bumperPlane = RealityForward(nose, position, forward) - .01f;
        overheadSegments.Clear();
        var raised = new Vector3(0f, 0f, .35f);
        for (int i = 1; i < pathPoints.Count; i++)
        {
            Vector3 a = pathPoints[i - 1], b = pathPoints[i];
            if ((b - a).LengthSquared() > 13f * 13f) continue;
            float startAhead = RealityForward(a, position, forward);
            float endAhead = RealityForward(b, position, forward);
            if (startAhead < bumperPlane && endAhead < bumperPlane) continue;
            if (startAhead < bumperPlane)
                a += (b - a) * ((bumperPlane - startAhead) / (endAhead - startAhead));
            if (endAhead < bumperPlane)
                b += (a - b) * ((bumperPlane - endAhead) / (startAhead - endAhead));

            Vector3 path = b - a;
            float distance = (float)Math.Sqrt(path.X * path.X + path.Y * path.Y);
            if (distance < .2f) continue;

            overheadSegments.Add(new RouteSegment(a + raised, b + raised));
        }
        return overheadSegments;
    }

    private static float RealityForward(Vector3 point, Vector3 position, Vector3 forward)
        => (point.X - position.X) * forward.X + (point.Y - position.Y) * forward.Y;

    private static Vector3 RouteNose(Vehicle car)
    {
        var bounds = car.Model.Dimensions;
        return car.GetOffsetPosition(new Vector3((bounds.Item1.X + bounds.Item2.X) * .5f,
                                                bounds.Item2.Y + .08f, bounds.Item1.Z));
    }

    private static Vector3 RouteForward(float heading)
    {
        float radians = heading * (float)(Math.PI / 180d);
        return new Vector3(-(float)Math.Sin(radians), (float)Math.Cos(radians), 0f);
    }

    private List<Vector3> AlignRouteLead(Vector3 nose, Vector3 forward)
    {
        OverheadLeadAligned = false;
        if (route.Count < 2) return route;

        // Join a point along a near GPS segment so sampling and tight bends do not make the lead jump between vertices.
        Vector3 target = nose + forward * 7f;
        float score = float.MaxValue;
        int join = -1;
        Vector3 end = Vector3.Zero, tangent = Vector3.Zero;
        for (int i = 0; i < Math.Min(10, route.Count - 1); i++)
        {
            Vector3 start = route[i], edge = route[i + 1] - start;
            float lengthSquared = edge.X * edge.X + edge.Y * edge.Y;
            if (lengthSquared < .04f || lengthSquared > 169f) continue;

            float t = ((target.X - start.X) * edge.X + (target.Y - start.Y) * edge.Y) / lengthSquared;
            t = Math.Max(0f, Math.Min(.99f, t));
            Vector3 candidate = start + edge * t, offset = candidate - nose;
            float ahead = offset.X * forward.X + offset.Y * forward.Y;
            float sideways = Math.Abs(offset.X * forward.Y - offset.Y * forward.X);
            if (ahead < 2.2f || ahead > 16f || sideways > 8f || Math.Abs(offset.Z) > 2.5f) continue;

            Vector3 direction = edge / (float)Math.Sqrt(lengthSquared);
            float facing = direction.X * forward.X + direction.Y * forward.Y;
            if (facing < -.15f) continue;
            float candidateScore = Math.Abs(ahead - 7f) + sideways * .85f + (1f - facing) * 1.7f + i * .23f;
            if (candidateScore >= score) continue;
            score = candidateScore;
            join = i + 1;
            end = candidate;
            tangent = direction;
        }
        if (join < 0) return route;

        float handle = Math.Min(4f, RealityForward(end, nose, forward) * .36f);
        Vector3 first = nose + forward * handle;
        Vector3 last = end - tangent * handle;
        first.Z = nose.Z + (end.Z - nose.Z) / 3f;
        last.Z = end.Z - (end.Z - nose.Z) / 3f;
        alignedRoute.Clear();
        for (int step = 0; step <= 6; step++)
        {
            float t = step / 6f, u = 1f - t;
            alignedRoute.Add(nose * (u * u * u) + first * (3f * u * u * t) +
                             last * (3f * u * t * t) + end * (t * t * t));
        }
        for (int i = join; i < route.Count; i++) alignedRoute.Add(route[i]);
        OverheadLeadAligned = true;
        return alignedRoute;
    }

    private static void OverheadRouteTriangle(Vector3 a, Vector3 b, Vector3 c)
    {
        // Draw both faces so the path still shows up on grades and banked turns.
        Function.Call(Hash.DRAW_POLY, a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z, 58, 227, 190, 146);
        Function.Call(Hash.DRAW_POLY, c.X, c.Y, c.Z, b.X, b.Y, b.Z, a.X, a.Y, a.Z, 58, 227, 190, 146);
    }

    internal static void OverheadLabel(string text, float x, float y, float size, int red, int green, int blue)
    {
        Function.Call(Hash.SET_TEXT_FONT, 0);
        Function.Call(Hash.SET_TEXT_SCALE, 0f, size);
        Function.Call(Hash.SET_TEXT_COLOUR, red, green, blue, 255);
        Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
        Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text);
        Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, x, y, 0);
    }
}
