using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using GTA;
using GTA.Math;
using GTA.Native;

internal sealed partial class DashboardDrivingView : IDisposable
{
    private const int Width = 768, Height = 500, SceneWidth = Width;
    private const int RasterSize = NativePhoneTexture.DashboardSize;
    private const float LaneWidth = 3.25f;
    private const float Near = -10f, Far = 104f;
    private static readonly Color Accent = Color.FromArgb(105, 246, 209);
    private readonly Bitmap surface = new Bitmap(RasterSize, RasterSize, PixelFormat.Format32bppArgb);
    // FitModel3Texture copies this scratch frame on the script thread before the next render.
    private readonly byte[] rasterPixels = new byte[RasterSize * RasterSize * 4];
    private readonly Font headline = new Font("Microsoft YaHei UI", 23f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font label = new Font("Microsoft YaHei UI", 18f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font small = new Font("Microsoft YaHei UI", 16f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font speed = new Font("Bahnschrift", 74f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private readonly string statePath;
    private readonly int gamePid;
    private static readonly int[] ProfileSpeeds = { 30, 42, 55, 68, 82 };
    private static readonly string[] ProfileLabels = { "慢行", "舒缓", "标准", "快速", "运动" };
    private int driveProfile = 2, requestedProfile = -1;
    private string driveRequest;
    private DateTime driveDeadline, driveFeedbackUntil, driveNextPoll;
    private string driveFeedback;
    internal string LiveDriveNotice(DateTime now) => now < driveFeedbackUntil ? driveFeedback :
        RealityAssistActive ? $"快捷档位 {ProfileLabels[driveProfile]}  {ProfileSpeeds[driveProfile]} km/h" : null;
    private readonly List<Road> roads = new List<Road>(24);
    private readonly List<Vector3> route = new List<Vector3>(49);
    private readonly List<Vector3> nextRoute = new List<Vector3>(49);
    private DateTime nextRoads, nextRouteSample, nextState, routeLastSeen, lastHeadingAt;
    private int previousRouteSlot = -1;
    private Vector3? previousGoal;
    private float viewHeading;
    private Vehicle[] traffic = Array.Empty<Vehicle>();
    private DateTime nextTraffic;
    private Vector3? lastRoadCenter;
    private Road[] foregroundRoads = Array.Empty<Road>();
    private Road[] sideStreets = Array.Empty<Road>();
    private Trip trip;
    private Vector3? navigationGoal;
    private string navigationMode;
    private int navigationSlot;

    private sealed class Trip
    {
        internal int Car, Blip;
        internal string Mode;
        internal Vector3 Destination;
    }

    private sealed class Road
    {
        internal Vector3 A, B;
        internal int Lanes, Oncoming;
        internal float Median;
        internal DateTime LastSeen, LastDriven;
    }

    internal DashboardDrivingView()
    {
        using (var process = Process.GetCurrentProcess())
        {
            gamePid = process.Id;
            string bridge = Path.Combine(Path.GetDirectoryName(process.MainModule.FileName), "scripts", "GtaCodexBridge.home");
            try
            {
                if (File.Exists(bridge))
                    statePath = Path.Combine(File.ReadAllText(bridge).Trim(), "runtime", "state.json");
            }
            catch (IOException) { }
        }
    }

    internal string Summary { get; private set; }

    internal NativePhoneTexture.Frame Render(Vehicle car, int sequence, DateTime now, int zoom,
        Vector3? selectedPoint, bool pointAvailable, string navigationMessage)
    {
        var view = new Projection(car.Position, SmoothHeading(car.Heading, now));
        UpdateNavigation(car, view.Origin, now);
        if (now >= nextRealityHud)
        {
            nextRealityHud = now.AddMilliseconds(350);
            UpdateRealityHud(car, now);
        }
        if (now >= nextRoads)
        {
            nextRoads = now.AddMilliseconds(420);
            SampleRoads(view, now);
        }
        if (now >= nextTraffic)
        {
            nextTraffic = now.AddMilliseconds(160);
            var previous = new HashSet<int>(traffic.Select(vehicle => vehicle.Handle));
            traffic = World.GetNearbyVehicles(view.Origin, 72f)
                .Where(other => other.Handle != car.Handle && Math.Abs(other.Position.Z - view.Origin.Z) < 6f)
                .OrderBy(other => (other.Position - view.Origin).LengthSquared() -
                                  (previous.Contains(other.Handle) ? 390f : 0f)).Take(20).ToArray();
        }

        using (var graphic = Graphics.FromImage(surface))
        {
            SetMaterialViewport(graphic, Color.FromArgb(11, 22, 28));
            graphic.SmoothingMode = SmoothingMode.AntiAlias;
            graphic.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            graphic.SetClip(new Rectangle(0, 0, SceneWidth, Height));
            UpdateScenery(view, now);
            DrawEnvironment(graphic);
            GraphicsState scene = graphic.Save();
            float scale = zoom == 0 ? 1.15f : zoom == 2 ? .85f : 1f;
            graphic.TranslateTransform(Width * .52f, 360f);
            graphic.ScaleTransform(scale, scale);
            graphic.TranslateTransform(-Width * .52f, -360f);
            DrawRoadNetwork(graphic, view);
            int routePoints = DrawRoute(graphic, view, AlignRouteLead(RouteNose(car), RouteForward(car.Heading)));
            DrawSurroundings(graphic, view, car, traffic);
            if (selectedPoint.HasValue)
            {
                PointF screen = Projection.Screen(view.Local(selectedPoint.Value));
                using (var pen = new Pen(pointAvailable ? Accent : Color.BurlyWood, 2.6f))
                {
                    graphic.DrawEllipse(pen, screen.X - 10f, screen.Y - 10f, 20f, 20f);
                    graphic.DrawLine(pen, screen.X - 15f, screen.Y, screen.X + 15f, screen.Y);
                    graphic.DrawLine(pen, screen.X, screen.Y - 15f, screen.X, screen.Y + 15f);
                }
            }
            graphic.Restore(scene);
            graphic.ResetClip();
            DrawInstrumentHud(graphic, navigationMode, car.Speed, navigationGoal, view.Origin, routePoints);
            DrawDashboardNavigationCard(graphic, zoom, selectedPoint.HasValue, navigationMessage);
            Summary = $"mode={navigationMode} roads={foregroundRoads.Length}+{sideStreets.Length} traffic={traffic.Length} peds={walkers.Length} route={routePoints} noseAligned={OverheadLeadAligned} slot={navigationSlot} view=chase3d kmh={car.Speed * 3.6f:0}";
        }
        return new NativePhoneTexture.Frame(ReadPixels(materialReady: true), sequence, Width, Height);
    }

    private void UpdateNavigation(Vehicle car, Vector3 position, DateTime now, int maximumRouteDistance = 101)
    {
        if (now >= nextState)
        {
            nextState = now.AddMilliseconds(275);
            trip = ReadTrip();
        }

        Trip current = trip?.Car == car.Handle ? trip : null;
        Blip waypoint = World.WaypointBlip;
        bool hasWaypoint = waypoint != null && waypoint.Exists();
        Vector3? goal = current != null && current.Mode != "handoff" ? current.Destination :
                        hasWaypoint ? (Vector3?)waypoint.Position : null;
        int routeSlot = current != null && current.Blip != 0 && !hasWaypoint ? 1 :
                        hasWaypoint && (current == null || current.Mode == "handoff" ||
                        FlatDistanceSquared(waypoint.Position, current.Destination) < 2500f) ? 0 : -1;

        navigationMode = current?.Mode ?? DetectHiddenDriver(car);
        navigationSlot = routeSlot;
        navigationGoal = goal;
        UpdateRoute(position, routeSlot, goal, now, maximumRouteDistance);
    }

    internal void UpdateDriveReceipt(DateTime now)
    {
        if (driveRequest == null || now < driveNextPoll) return;
        driveNextPoll = now.AddMilliseconds(100);
        try
        {
            var runtime = Path.GetDirectoryName(statePath);
            string path = Path.Combine(runtime, "results", driveRequest + ".json");
            if (File.Exists(path))
            {
                var result = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (requestedProfile >= 0 && result.TryGetValue("ok", out object ok) && ok is bool success && success)
                    driveProfile = requestedProfile;
                driveFeedback = result.TryGetValue("message", out object message) ? message as string : "已收到游戏回执";
                driveFeedbackUntil = now.AddSeconds(3);
                driveRequest = null;
                return;
            }
            if (now < driveDeadline) return;
            File.Delete(Path.Combine(runtime, "requests", driveRequest + ".json"));
            driveRequest = null;
            driveFeedback = "游戏助手未确认";
            driveFeedbackUntil = now.AddSeconds(3);
        }
        catch (IOException) { }
        catch (ArgumentException) { driveRequest = null; }
    }

    internal void ApplyDriveShortcut(Vehicle car, DateTime now, int profileStep)
    {
        if (driveRequest != null) return;
        int selected = Math.Max(0, Math.Min(ProfileSpeeds.Length - 1, driveProfile + profileStep));
        if (profileStep != 0 && !RealityAssistActive)
        {
            driveProfile = selected;
            driveFeedback = $"档位 {ProfileLabels[driveProfile]}  {ProfileSpeeds[driveProfile]} km/h";
            driveFeedbackUntil = now.AddSeconds(3);
            return;
        }

        if (statePath == null) return;
        bool stop = profileStep == 0 && RealityAssistActive;
        if (profileStep == 0 && !stop && (car.GetPedOnSeat(VehicleSeat.Driver) != Game.Player.Character ||
            !Function.Call<bool>(Hash.IS_WAYPOINT_ACTIVE)))
        {
            driveFeedback = "请坐在驾驶位并先设置导航点";
            driveFeedbackUntil = now.AddSeconds(3);
            return;
        }

        try
        {
            string runtime = Path.GetDirectoryName(statePath);
            string id = Guid.NewGuid().ToString("N");
            string path = Path.Combine(runtime, "requests", id);
            string action = stop ? "autopilot_stop" : profileStep == 0 ? "autopilot_start" : "autopilot_speed";
            File.WriteAllText(path + ".tmp", json.Serialize(new {
                action, pid = gamePid, at = new DateTimeOffset(now).ToUnixTimeMilliseconds() / 1000d,
                text = "waypoint", value = ProfileSpeeds[selected]
            }));
            File.Move(path + ".tmp", path + ".json");
            requestedProfile = selected;
            driveRequest = id;
            driveDeadline = now.AddSeconds(5);
        }
        catch (IOException)
        {
            driveFeedback = "游戏助手未就绪";
            driveFeedbackUntil = now.AddSeconds(3);
        }
    }

    private Trip ReadTrip()
    {
        if (statePath == null) return null;
        try
        {
            using (var stream = new FileStream(statePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                var state = json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                if (state == null || Integer(state, "pid") != gamePid || !state.TryGetValue("at", out object at) ||
                    Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d -
                             Convert.ToDouble(at, CultureInfo.InvariantCulture)) > 2.5d ||
                    !state.TryGetValue("dashboard_trip", out object value) || !(value is Dictionary<string, object> data))
                    return null;
                return new Trip {
                    Car = Integer(data, "car"),
                    Blip = Integer(data, "gps_blip"),
                    Mode = data.TryGetValue("mode", out object mode) ? mode as string : null,
                    Destination = new Vector3(Number(data, "x"), Number(data, "y"), Number(data, "z"))
                };
            }
        }
        catch (IOException) { return trip; }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static float Number(Dictionary<string, object> data, string key)
        => data.TryGetValue(key, out object value) ? Convert.ToSingle(value, CultureInfo.InvariantCulture) : 0f;
    private static int Integer(Dictionary<string, object> data, string key)
        => data.TryGetValue(key, out object value) ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : 0;

    private static string DetectHiddenDriver(Vehicle car)
    {
        Ped driver = car.GetPedOnSeat(VehicleSeat.Driver);
        if (driver == null || !driver.Exists() || driver == Game.Player.Character || driver.IsVisible) return "manual";
        int task = Function.Call<int>(Hash.GET_SCRIPT_TASK_STATUS, driver.Handle, (uint)ScriptTaskNameHash.VehicleDriveToCoordLongrange);
        return task == (int)ScriptTaskStatus.Performing ? "assist" : "manual";
    }

    private float SmoothHeading(float heading, DateTime now)
    {
        double elapsed = (now - lastHeadingAt).TotalMilliseconds;
        float delta = (heading - viewHeading + 540f) % 360f - 180f;
        viewHeading = elapsed > 280 || Math.Abs(delta) > 80f ? heading :
            (viewHeading + delta * (float)(1 - Math.Exp(-elapsed / 66d)) + 360f) % 360f;
        lastHeadingAt = now;
        return viewHeading;
    }

    private void UpdateRoute(Vector3 origin, int slot, Vector3? goal, DateTime now, int maximumDistance)
    {
        bool changed = slot != previousRouteSlot || goal.HasValue != previousGoal.HasValue ||
                       goal.HasValue && previousGoal.HasValue &&
                       FlatDistanceSquared(goal.Value, previousGoal.Value) > 144f;
        if (changed)
        {
            route.Clear();
            routeLastSeen = DateTime.MinValue;
            previousRouteSlot = slot;
            previousGoal = goal;
        }
        if (slot < 0 || !changed && now < nextRouteSample) return;
        nextRouteSample = now.AddMilliseconds(115);
        nextRoute.Clear();
        using (var point = new OutputArgument())
            for (int meters = 2; meters <= maximumDistance; meters += meters < 80 ? 3 : 5)
            {
                if (!Function.Call<bool>(Hash.GET_POS_ALONG_GPS_TYPE_ROUTE, point, true, (float)meters, slot))
                    break;
                Vector3 position = point.GetResult<Vector3>();
                if (FlatDistanceSquared(position, origin) > (maximumDistance + 25f) * (maximumDistance + 25f)) break;
                if (nextRoute.Count == 0 || FlatDistanceSquared(position, nextRoute[nextRoute.Count - 1]) > .4f)
                    nextRoute.Add(position);
            }
        if (nextRoute.Count >= 2)
        {
            routeLastSeen = now;
            route.Clear();
            route.AddRange(nextRoute);
        }
        else if ((now - routeLastSeen).TotalMilliseconds > 650) route.Clear();
    }

    private void SampleRoads(Projection view, DateTime now)
    {
        Vector3 position = view.Origin;
        if (lastRoadCenter.HasValue && FlatDistanceSquared(position, lastRoadCenter.Value) > 55f * 55f)
            roads.Clear();
        lastRoadCenter = position;

        using (var start = new OutputArgument())
        using (var end = new OutputArgument())
        using (var forward = new OutputArgument())
        using (var backward = new OutputArgument())
        using (var width = new OutputArgument())
        {
            void Probe(Vector3 point, bool driven = false)
            {
                if (!Function.Call<bool>(Hash.GET_CLOSEST_ROAD, point.X, point.Y, point.Z, 1f, 1,
                                        start, end, forward, backward, width, false)) return;
                Vector3 a = start.GetResult<Vector3>(), b = end.GetResult<Vector3>();
                int oncoming = backward.GetResult<int>(), lanes = forward.GetResult<int>() + oncoming;
                if (lanes < 1 || lanes > 9 || FlatDistanceSquared(a, b) < 2f ||
                    Math.Min(Math.Abs(a.Z - point.Z), Math.Abs(b.Z - point.Z)) > 8f) return;
                Road existing = roads.Find(old => SameRoadEnd(old.A, a) && SameRoadEnd(old.B, b) ||
                                                  SameRoadEnd(old.A, b) && SameRoadEnd(old.B, a));
                if (existing != null)
                {
                    existing.LastSeen = now;
                    if (driven) existing.LastDriven = now;
                    return;
                }
                float median = width.GetResult<float>();
                roads.Add(new Road { A = a, B = b, Lanes = lanes, Oncoming = oncoming, LastSeen = now,
                                     LastDriven = driven ? now : DateTime.MinValue,
                                     Median = float.IsNaN(median) ? 0f : Math.Max(0f, Math.Min(median, 6f)) });
            }

            const int step = 23;
            float gridX = (float)Math.Round(position.X / step) * step;
            float gridY = (float)Math.Round(position.Y / step) * step;
            for (int x = -2; x <= 2; x++)
                for (int y = -2; y <= 2; y++)
                    Probe(new Vector3(gridX + x * step, gridY + y * step, position.Z));
            Probe(position, driven: true);
            for (int i = 0; i < route.Count; i += 3) Probe(route[i], driven: true);
            if (route.Count < 2)
            {
                Probe(view.World(0f, 20f), driven: true);
                Probe(view.World(0f, 40f), driven: true);
            }
        }
        roads.RemoveAll(road => (now - road.LastSeen).TotalMilliseconds > 1350 &&
                                Math.Min(FlatDistanceSquared(position, road.A), FlatDistanceSquared(position, road.B)) > 26f * 26f);
        foregroundRoads = roads.Where(road => (now - road.LastDriven).TotalMilliseconds <= 780).ToArray();
        sideStreets = roads.Where(road => (now - road.LastDriven).TotalMilliseconds > 780 &&
                                         FlatDistanceSquared(road.A, road.B) > 17f * 17f &&
                                         foregroundRoads.Any(travel => SharesJunction(travel, road)))
                           .OrderBy(road => Math.Min(FlatDistanceSquared(position, road.A),
                                                     FlatDistanceSquared(position, road.B)))
                           .Take(6).ToArray();
    }

    private static bool SharesJunction(Road a, Road b)
    {
        bool NextTo(Vector3 p, Vector3 q) => FlatDistanceSquared(p, q) <= 8f * 8f && Math.Abs(p.Z - q.Z) < 2.5f;
        return NextTo(a.A, b.A) || NextTo(a.A, b.B) || NextTo(a.B, b.A) || NextTo(a.B, b.B);
    }

    private static bool SameRoadEnd(Vector3 a, Vector3 b)
        => FlatDistanceSquared(a, b) < 1.5f && Math.Abs(a.Z - b.Z) < 1f;

    private static float FlatDistanceSquared(Vector3 a, Vector3 b)
    {
        float x = a.X - b.X, y = a.Y - b.Y;
        return x * x + y * y;
    }

    private static bool Clip(ref Vector3 a, ref Vector3 b)
    {
        if (a.Y > b.Y) { Vector3 temporary = a; a = b; b = temporary; }
        if (b.Y < Near || a.Y > Far) return false;
        if (a.Y < Near) a += (b - a) * ((Near - a.Y) / (b.Y - a.Y));
        if (b.Y > Far) b = a + (b - a) * ((Far - a.Y) / (b.Y - a.Y));
        return true;
    }

    private void DrawRoadNetwork(Graphics graphics, Projection view)
    {
        var spans = new List<RoadSpan>(roads.Count);
        using (var asphalt = new Region())
        using (var sideAsphalt = new Region())
        using (var shoulders = new Region())
        using (var junctions = new Region())
        {
            asphalt.MakeEmpty();
            sideAsphalt.MakeEmpty();
            shoulders.MakeEmpty();
            junctions.MakeEmpty();

            foreach (Road road in sideStreets.Concat(foregroundRoads))
            {
                bool primary = Array.IndexOf(foregroundRoads, road) >= 0;
                Vector3 a = view.Local(road.A), b = view.Local(road.B);
                if (!Clip(ref a, ref b)) continue;
                Vector3 axis = b - a;
                float length = (float)Math.Sqrt(axis.X * axis.X + axis.Y * axis.Y);
                if (length < .5f) continue;
                Vector3 forward = axis / length;
                Vector3 right = new Vector3(forward.Y, -forward.X, 0f);
                float half = (road.Lanes * LaneWidth + road.Median) * .5f;
                if (!primary)
                {
                    using (var side = RoadFootprint(a, b, right, half)) sideAsphalt.Union(side);
                    continue;
                }
                if (length >= 9f) spans.Add(new RoadSpan {
                    Start = a, End = b, Forward = forward, Right = right,
                    Length = length, HalfWidth = half, Road = road
                });

                using (var footprint = RoadFootprint(a, b, right, half))
                using (var overlap = new Region(footprint))
                using (var shoulder = RoadFootprint(a, b, right, half + .65f))
                {
                    overlap.Intersect(asphalt);
                    junctions.Union(overlap);
                    asphalt.Union(footprint);
                    shoulders.Union(shoulder);
                }
            }

            using (var side = new SolidBrush(SceneTone(Color.FromArgb(66, 84, 99), Color.FromArgb(119, 130, 135))))
            using (var shoulder = new SolidBrush(SceneTone(Color.FromArgb(89, 112, 126), Color.FromArgb(142, 154, 156))))
            using (var surface = new SolidBrush(SceneTone(Color.FromArgb(73, 91, 107), Color.FromArgb(87, 105, 112))))
            {
                graphics.FillRegion(side, sideAsphalt);
                graphics.FillRegion(shoulder, shoulders);
                graphics.FillRegion(surface, asphalt);
            }

            GraphicsState state = graphics.Save();
            try
            {
                graphics.ExcludeClip(junctions);
                foreach (RoadSpan span in spans) DrawRoadMarkings(graphics, span);
            }
            finally { graphics.Restore(state); }
        }
    }

    private sealed class RoadSpan
    {
        internal Road Road;
        internal Vector3 Start, End, Forward, Right;
        internal float Length, HalfWidth;
    }

    private static GraphicsPath RoadFootprint(Vector3 a, Vector3 b, Vector3 right, float half)
    {
        var path = new GraphicsPath();
        Vector3 width = right * half;
        path.AddPolygon(new[] { Projection.Screen(a - width), Projection.Screen(a + width),
                                Projection.Screen(b + width), Projection.Screen(b - width) });
        return path;
    }

    private static void DrawRoadMarkings(Graphics graphics, RoadSpan span)
    {
        float endGap = Math.Min(2.8f, span.Length * .24f);
        Vector3 a = span.Start + span.Forward * endGap, b = span.End - span.Forward * endGap;
        Road road = span.Road;
        using (var lane = new Pen(Color.FromArgb(171, 224, 232, 235), 1.4f) { DashPattern = new[] { 6f, 8f } })
        using (var center = new Pen(Color.FromArgb(202, 235, 207, 134), 1.6f))
            for (int i = 1; i < road.Lanes; ++i)
            {
                Vector3 offset = span.Right * ((i / (float)road.Lanes * 2f - 1f) * span.HalfWidth);
                bool divider = road.Oncoming > 0 && road.Oncoming < road.Lanes && i == road.Lanes / 2;
                DrawLine(graphics, divider ? center : lane, a + offset, b + offset);
            }
    }

    private static void RoadRibbon(Graphics g, Vector3 a, Vector3 b, Vector3 right, float half, Brush brush)
    {
        Vector3 row = right * half;
        g.FillPolygon(brush, new[] { Projection.Screen(a - row), Projection.Screen(a + row),
                                     Projection.Screen(b + row), Projection.Screen(b - row) });
    }

    private static void DrawLine(Graphics graphics, Pen pen, Vector3 a, Vector3 b)
        => graphics.DrawLine(pen, Projection.Screen(a), Projection.Screen(b));

    private int DrawRoute(Graphics graphics, Projection view, List<Vector3> path)
    {
        if (path.Count < 2) return 0;
        using (var ribbon = new SolidBrush(Color.FromArgb(145, 41, 211, 167)))
        using (var center = new Pen(Accent, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            int visible = 0;
            for (int i = 1; i < path.Count; ++i)
            {
                Vector3 a = view.Local(path[i - 1]), b = view.Local(path[i]);
                if (a.Y < Near && b.Y < Near || a.Y > Far && b.Y > Far ||
                    Math.Abs(a.X) > 58f || Math.Abs(b.X) > 58f ||
                    Math.Abs(a.Z) > 8f || Math.Abs(b.Z) > 8f) continue;
                Vector3 heading = b - a;
                float length = (float)Math.Sqrt(heading.X * heading.X + heading.Y * heading.Y);
                if (length < .25f || length > 20f) continue;
                Vector3 right = new Vector3(heading.Y / length, -heading.X / length, 0);
                RoadRibbon(graphics, a, b, right, 1.17f, ribbon);
                DrawLine(graphics, center, a, b);
                if (i % 3 == 1)
                {
                    Vector3 point = a + heading * .45f, front = heading / length;
                    var tip = Projection.Screen(point + front * .57f);
                    graphics.DrawLines(center, new[] {
                        Projection.Screen(point - right * .4f), tip, Projection.Screen(point + right * .4f)
                    });
                }
                visible++;
            }
            return visible == 0 ? 0 : visible + 1;
        }
    }

    private static void Label(Graphics graphics, string text, Font font, Color color, float x, float y)
    {
        using (var brush = new SolidBrush(color)) graphics.DrawString(text, font, brush, x, y);
    }

    private static void SetMaterialViewport(Graphics graphics, Color background)
    {
        RectangleF inner = GtaDouyinPhone.Model3DisplayBounds;
        graphics.Clear(Color.FromArgb(9, 13, 17));
        using (var brush = new SolidBrush(background)) graphics.FillRectangle(brush, inner);
        graphics.TranslateTransform(inner.X, inner.Y);
        graphics.ScaleTransform(inner.Width / Width, inner.Height / Height);
    }

    private unsafe byte[] ReadPixels(bool materialReady = false)
    {
        byte[] destination = materialReady ? new byte[rasterPixels.Length] : rasterPixels;
        var bounds = new Rectangle(0, 0, surface.Width, surface.Height);
        BitmapData data = surface.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = surface.Width * 4;
            if (data.Stride == stride) Marshal.Copy(data.Scan0, destination, 0, destination.Length);
            else for (int y = 0; y < surface.Height; ++y)
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), destination, y * stride, stride);
        }
        finally { surface.UnlockBits(data); }
        if (materialReady)
        {
            // Match the photographic tint without resizing a second bitmap on every navigation frame.
            fixed (byte* bytes = destination)
                for (int i = 0; i < destination.Length; i += 4)
                {
                    bytes[i] = (byte)(bytes[i] * 179 >> 8);
                    bytes[i + 1] = (byte)(bytes[i + 1] * 174 >> 8);
                    bytes[i + 2] = (byte)(bytes[i + 2] * 169 >> 8);
                }
        }
        return destination;
    }

    public void Dispose()
    {
        surface.Dispose();
        headline.Dispose();
        label.Dispose();
        small.Dispose();
        speed.Dispose();
    }

    private readonly struct Projection
    {
        internal readonly Vector3 Origin;
        private readonly float sin, cos;
        internal Projection(Vector3 origin, float heading)
        {
            Origin = origin;
            float angle = heading * (float)(Math.PI / 180);
            sin = (float)Math.Sin(angle);
            cos = (float)Math.Cos(angle);
        }
        internal Vector3 World(float right, float forward)
            => Origin + new Vector3(right * cos - forward * sin, right * sin + forward * cos, 0f);

        internal Vector3 Local(Vector3 point)
        {
            Vector3 diff = point - Origin;
            return new Vector3(diff.X * cos + diff.Y * sin, -diff.X * sin + diff.Y * cos, diff.Z);
        }
        // A fixed virtual camera behind and above the vehicle, looking down its heading.
        internal static float Depth(Vector3 local)
            => (local.Y + 17f) * .616f - (local.Z - 24f) * .788f;

        internal static PointF Screen(Vector3 local)
        {
            float vertical = (local.Y + 17f) * .788f + (local.Z - 24f) * .616f;
            float scale = 455f / Math.Max(3.5f, Depth(local));
            return new PointF(SceneWidth * .52f + local.X * scale, 363f - vertical * scale);
        }
    }
}
