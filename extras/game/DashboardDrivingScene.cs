using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using GTA;
using GTA.Math;
using GTA.Native;

internal sealed partial class DashboardDrivingView
{
    private readonly Dictionary<int, Vector3> dimensions = new Dictionary<int, Vector3>();
    private Ped[] walkers = Array.Empty<Ped>();
    private DateTime nextScenery;
    private float daylight;
    private string street;

    private void UpdateScenery(Projection view, DateTime now)
    {
        if (now < nextScenery) return;
        nextScenery = now.AddMilliseconds(480);
        float hour = Function.Call<int>(Hash.GET_CLOCK_HOURS) + Function.Call<int>(Hash.GET_CLOCK_MINUTES) / 60f;
        daylight = Math.Max(0f, (float)Math.Sin((hour - 5.7f) / 13.1f * Math.PI));
        if (hour < 5.7f || hour > 18.8f) daylight = 0f;
        street = World.GetStreetName(view.Origin);

        walkers = World.GetNearbyPeds(view.Origin, 60f)
            .Where(person => person.Exists() && person.IsAlive && person.IsOnFoot &&
                             person.IsVisible && person != Game.Player.Character && VisibleLocation(view, person.Position))
            .OrderBy(person => (person.Position - view.Origin).LengthSquared())
            .Take(10).ToArray();
    }

    private static bool VisibleLocation(Projection view, Vector3 location)
    {
        Vector3 position = view.Local(location);
        return position.Y > Near && position.Y < Far && Math.Abs(position.X) < 55f && Math.Abs(position.Z) < 12f;
    }

    private Vector3 SizeOf(Model model)
    {
        if (dimensions.TryGetValue(model.Hash, out Vector3 result)) return result;
        var bounds = model.Dimensions;
        Vector3 shape = bounds.Item2 - bounds.Item1;
        if (dimensions.Count >= 384) dimensions.Clear();
        dimensions[model.Hash] = shape;
        return shape;
    }

    private Color SceneTone(Color dark, Color light, int opacity = 255)
    {
        int Blend(int a, int b) => a + (int)((b - a) * daylight);
        return Color.FromArgb(opacity, Blend(dark.R,light.R), Blend(dark.G,light.G), Blend(dark.B,light.B));
    }

    private static Color Shade(Color color, float intensity)
    {
        int Channel(int value) => Math.Max(0, Math.Min(255, (int)(value * intensity)));
        return Color.FromArgb(color.A, Channel(color.R), Channel(color.G), Channel(color.B));
    }

    private void DrawEnvironment(Graphics graphics)
    {
        using (var land = new LinearGradientBrush(new Rectangle(0, 0, Width, Height),
                        SceneTone(Color.FromArgb(39, 55, 66), Color.FromArgb(134, 142, 131)),
                        SceneTone(Color.FromArgb(29, 42, 53), Color.FromArgb(94, 103, 96)), 90f))
            graphics.FillRectangle(land, 0, 0, Width, Height);
    }

    private void DrawSurroundings(Graphics graphics, Projection view, Vehicle ownCar, Vehicle[] nearby)
    {
        var entities = walkers.Where(ped => ped.Exists() && ped.IsOnFoot).Cast<Entity>()
            .Concat(nearby.Where(car => car.Exists()));
        foreach (Entity entity in entities.OrderByDescending(value => view.Local(value.Position).Y))
        {
            if (!VisibleLocation(view, entity.Position)) continue;
            if (entity is Vehicle car) DrawLiveCar(graphics, view, car, false);
            else if (entity is Ped person) DrawPedestrian(graphics, view, person);
        }

        DrawLiveCar(graphics, view, ownCar, true);
    }

    private void DrawLiveCar(Graphics g, Projection view, Vehicle car, bool ego)
    {
        Vector3 size = SizeOf(car.Model);
        float halfWidth = Math.Max(.32f, Math.Min(1.65f, size.X * .48f));
        float halfLength = Math.Max(1.05f, Math.Min(5.75f, size.Y * .48f));
        float height = Math.Max(.8f, Math.Min(size.Z, 3.9f));
        Vector3 center = car.Position;
        var axes = new VehicleAxes(car.Heading);
        Vector3 At(float x,float y,float z) => view.Local(center + axes.Right * x + axes.Forward * y + new Vector3(0, 0, z));
        Quad(g,Color.FromArgb(112, 7, 12, 16),At(-halfWidth*1.12f,halfLength*1.07f,-height*.47f),
             At(halfWidth*1.12f,halfLength*1.07f,-height*.47f),At(halfWidth*1.16f,-halfLength*1.1f,-height*.47f),
             At(-halfWidth*1.16f,-halfLength*1.1f,-height*.47f));
        Color paint = ego ? SceneTone(Color.FromArgb(170,205,209),Color.FromArgb(235,243,242)) :
                      car.Mods.IsPrimaryColorCustom ? Shade(car.Mods.CustomPrimaryColor, .7f + daylight * .3f) :
                      SceneTone(BodyTone(car.Mods.PrimaryColor, true), BodyTone(car.Mods.PrimaryColor, false));
        if (ego)
        {
            DrawModel3(g, At, halfWidth, halfLength, height, paint);
            return;
        }
        var shell = Corners(At, halfWidth, halfLength, -height*.35f, height*.12f);
        Box(g, shell, paint);
        if (size.X > 1.16f)
        {
            Vector3[] roof = Corners(At, halfWidth*.79f, halfLength*.57f, height*.12f, height*.54f);
            for (int i=4;i<8;i++) roof[i] = At((i==4 || i==7 ? -.64f : .64f)*halfWidth,
                                               (i==4 || i==5 ? .31f : -.41f)*halfLength,height*.54f);
            Box(g, roof, SceneTone(Color.FromArgb(39,57,72), Color.FromArgb(69, 97, 114)));
            Quad(g, Shade(paint,.96f), roof[4], roof[5], roof[6], roof[7]);
        }
        using (var stop = new Pen(Color.FromArgb(242, 108, 95), 1.85f))
        using (var lamp = new Pen(Color.FromArgb(210, 227, 247), 1.6f))
        {
            DrawLine(g, stop, At(-halfWidth*.95f,-halfLength,height*.031f), At(-halfWidth*.63f,-halfLength,height*.031f));
            DrawLine(g, stop, At(halfWidth*.95f,-halfLength,height*.031f), At(halfWidth*.63f,-halfLength,height*.031f));
            if (daylight < .35f)
                DrawLine(g, lamp, At(-halfWidth*.82f,halfLength,height*.04f), At(halfWidth*.82f,halfLength,height*.04f));
        }
    }

    private static Color BodyTone(VehicleColor color, bool night)
    {
        string label = color.ToString();
        Color tone = label.IndexOf("red", StringComparison.OrdinalIgnoreCase) >= 0 ? Color.FromArgb(155, 57, 49)
                   : label.IndexOf("black", StringComparison.OrdinalIgnoreCase) >= 0 ? Color.FromArgb(66,70,77)
                   : label.IndexOf("blue", StringComparison.OrdinalIgnoreCase) >= 0 ? Color.FromArgb(75,115,158)
                   : label.IndexOf("white", StringComparison.OrdinalIgnoreCase) >= 0 ? Color.FromArgb(220,225,226)
                   : Color.FromArgb(138,150,154);
        return night ? Shade(tone,.75f) : tone;
    }

    private static void DrawPedestrian(Graphics g, Projection view, Ped ped)
    {
        Vector3 feet = view.Local(ped.Position) - new Vector3(0,0,.9f);
        var basePoint = Projection.Screen(feet);
        var head = Projection.Screen(feet + new Vector3(0,0,1.73f));
        float h = basePoint.Y - head.Y;
        if (h < 1.5f) return;
        using (var coat = new Pen(Color.FromArgb(197,169,131), Math.Max(1.3f,h*.19f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(coat, head.X, head.Y+h*.17f, basePoint.X, basePoint.Y-h*.12f);
        using (var skin = new SolidBrush(Color.FromArgb(239,213,183)))
            g.FillEllipse(skin, head.X-h*.087f, head.Y, h*.174f,h*.174f);
    }

    private static Vector3[] Corners(Func<float,float,float,Vector3> at,float w,float l,float bottom,float top)
        => new[] { at(-w,l,bottom),at(w,l,bottom),at(w,-l,bottom),at(-w,-l,bottom),
                   at(-w,l,top),at(w,l,top),at(w,-l,top),at(-w,-l,top) };

    private static void Box(Graphics g, Vector3[] p, Color tone)
    {
        bool left = p[0].X + p[3].X > 0;
        if (left) Quad(g, Shade(tone,.73f), p[3],p[0],p[4],p[7]);
        else Quad(g, Shade(tone,.86f),p[1],p[2],p[6],p[5]);
        if (p[0].Y < p[3].Y) Quad(g, Shade(tone,.78f), p[0],p[1],p[5],p[4]);
        else Quad(g, Shade(tone,.66f),p[2],p[3],p[7],p[6]);
        Quad(g, Shade(tone,1.10f),p[4],p[5],p[6],p[7]);
    }

    private static void Quad(Graphics g,Color color,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
    {
        using (var brush = new SolidBrush(color))
            g.FillPolygon(brush,new[] {Projection.Screen(a),Projection.Screen(b),Projection.Screen(c),Projection.Screen(d)});
    }

    private readonly struct VehicleAxes
    {
        internal readonly Vector3 Forward, Right;
        internal VehicleAxes(float heading)
        {
            float angle=heading*(float)(Math.PI/180);
            Forward = new Vector3(-(float)Math.Sin(angle),(float)Math.Cos(angle),0);
            Right = new Vector3(Forward.Y,-Forward.X,0);
        }
    }

    private void DrawDashboardNavigationCard(Graphics graphics, int zoom, bool picking, string message)
    {
        using (var panel = new SolidBrush(Color.FromArgb(222, 13, 23, 30)))
        {
            if (navigationGoal.HasValue)
            {
                graphics.FillRectangle(panel, 477, 23, 266, 83);
                string action = realityTurn == null ? "沿当前道路行驶" :
                    realityTurn + "  " + FormatRealityDistance(realityTurnMetres);
                Label(graphics, action, label, Accent, 491, 34);
                Label(graphics, ShortRoad(realityNextStreet, ShortRoad(realityStreet, "GTA 导航")),
                      small, Color.White, 491, 65);
            }
            graphics.FillRectangle(panel, 26, 406, 717, 27);
        }

        string hint = message ?? (picking ? "Ctrl+方向键 移动   Ctrl+Enter 确认   Ctrl+Backspace 取消" :
            "Ctrl+↑↓ " + (zoom == 0 ? "近景" : zoom == 2 ? "广角" : "标准") +
            "   Ctrl+Enter 设点   Ctrl+F11 泊车   Ctrl+F12 放大   Ctrl+F7 CarPlay");
        Label(graphics, hint, small, Color.WhiteSmoke, 36, 410);
    }

    private void DrawInstrumentHud(Graphics g, string mode, float currentSpeed, Vector3? goal, Vector3 position, int routePoints)
    {
        bool active = mode == "active" || mode == "assist";
        string drive = active ? "自动驾驶" : mode == "starting" ? "正在接管" :
                       mode == "handoff" ? "交还驾驶" : "手动驾驶";
        using (var panel = new SolidBrush(Color.FromArgb(210,13,23,30)))
        using (var outline = new Pen(Color.FromArgb(151,125,160,163),1f))
        {
            var speedPanel = new Rectangle(22,21,138,128);
            g.FillRectangle(panel,speedPanel);
            g.DrawRectangle(outline,speedPanel);
            g.FillRectangle(panel,26,440,293,42);
            g.DrawRectangle(outline,26,440,293,42);
        }
        Label(g, Math.Round(currentSpeed*3.6f).ToString("0",CultureInfo.InvariantCulture),speed,Color.White,29,14);
        Label(g, "km/h",small,Color.Gainsboro,39,88);
        using (var dot = new SolidBrush(active ? Accent : Color.FromArgb(167,183,192)))
            g.FillEllipse(dot,40,121,7,7);
        Label(g, drive,label,active ? Accent : Color.White,53,113);

        string road = string.IsNullOrWhiteSpace(street) ? "车外视图" : street;
        if (road.Length > 24) road = road.Substring(0,24);
        Label(g,road, small,Color.White,37,449);

        if (goal.HasValue)
        {
            double remaining = Math.Sqrt(FlatDistanceSquared(goal.Value,position));
            string distance = realityRouteMetres > 0 ? FormatRealityDistance(realityRouteMetres) : remaining >= 1000 ? (remaining/1000).ToString("0.0",CultureInfo.InvariantCulture)+" km" :
                              remaining.ToString("0",CultureInfo.InvariantCulture)+" m";
            using (var panel = new SolidBrush(Color.FromArgb(200,13,23,30)))
                g.FillRectangle(panel,572,440,171,42);
            Label(g,distance,headline,routePoints>0 ? Accent : Color.White,581,445);
            string detail = realityRouteMetres > 0 ? "约 " + Math.Max(1,
                (int)Math.Ceiling(realityRouteMetres * .06 / realityEstimateSpeed)) + " 分" : "直线";
            Label(g,detail,small,Color.Gainsboro,665,454);
        }
    }
}
