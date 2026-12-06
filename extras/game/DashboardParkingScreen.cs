using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaDouyinPhone
{
    private void DrawParkingGuideInWorld(DateTime now)
    {
        void Box(DashboardParkingBay bay, bool selected)
        {
            var a = bay.At(-bay.HalfWidth, -bay.HalfLength);
            var b = bay.At(bay.HalfWidth, -bay.HalfLength);
            var c = bay.At(bay.HalfWidth, bay.HalfLength);
            var d = bay.At(-bay.HalfWidth, bay.HalfLength);
            int red = !selected ? 145 : bay.Available ? 86 : 247;
            int green = !selected ? 181 : bay.Available ? 246 : 152;
            void Line(Vector3 start, Vector3 end)
            {
                Vector3 lift = new Vector3(0f, 0f, .22f);
                start += lift;
                end += lift;
                Function.Call(Hash.DRAW_LINE, start.X, start.Y, start.Z, end.X, end.Y, end.Z, red, green, 184, 255);
            }
            Line(a, b); Line(b, c); Line(c, d); Line(d, a);
            if (selected)
            {
                Line(bay.At(-.50f, .9f), bay.At(0f, 1.75f));
                Line(bay.At(.50f, .9f), bay.At(0f, 1.75f));
            }
        }
        if (!ParkingOperationActive)
            foreach (var candidate in parkingCandidates)
                if (candidate != parkingBay) Box(candidate, false);
        if (parkingBay != null) Box(parkingBay, true);
        string status = ParkingOperationActive ? "正在自动泊车  Ctrl+Backspace 取消" :
            parkingSelecting ? "Ctrl+方向键 移动车位   Ctrl+PgUp/PgDn 旋转   Ctrl+Enter 确认" :
            "Ctrl+Enter 选择车位";
        if (now < parkingFeedbackUntil && parkingFeedback != null) status = parkingFeedback;
        DashboardDrivingView.OverheadLabel(status, .30f, .817f, .40f, 226, 246, 244);
    }
}

internal sealed partial class DashboardDrivingView
{
    internal NativePhoneTexture.Frame RenderParkingDashboard(Vehicle car, int sequence, DateTime now,
        DashboardParkingBay bay, bool selecting, bool parking, string feedback,
        System.Collections.Generic.IReadOnlyList<DashboardParkingBay> candidates)
    {
        if (now >= nextParkingRanges)
        {
            nextParkingRanges = now.AddMilliseconds(175);
            ScanParkingRanges(car);
        }

        var view = new Projection(car.Position, car.Heading);
        using (var graphics = Graphics.FromImage(surface))
        {
            SetMaterialViewport(graphics, Color.FromArgb(14, 25, 34));
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var divider = new Pen(Color.FromArgb(50, 85, 99), 1f))
            using (var grid = new Pen(Color.FromArgb(36, 58, 71), 1f))
            {
                graphics.DrawLine(divider, 220, 26, 220, Height - 53);
                graphics.SetClip(new Rectangle(228, 23, 519, 402));
                for (int line = -7; line <= 7; line++)
                {
                    graphics.DrawLine(grid, 487 + line * 38, 23, 487 + line * 38, 425);
                    graphics.DrawLine(grid, 228, 308 + line * 38, 747, 308 + line * 38);
                }

                foreach (Vehicle nearby in World.GetNearbyVehicles(car.Position, 19f))
                    if (nearby != car && nearby.Exists() && Math.Abs(nearby.Position.Z - car.Position.Z) < 2.4f)
                        DrawParkingCar(graphics, view, nearby, isEgo: false);

                if (candidates != null)
                    foreach (var candidate in candidates)
                        if (candidate != bay) DrawParkingBay(graphics, view, candidate, false);
                if (bay != null) DrawParkingBay(graphics, view, bay, true);
                DrawParkingCar(graphics, view, car, isEgo: true);
                graphics.ResetClip();
            }

            Label(graphics, parking ? "自动泊车" : "泊车", headline, Color.White, 24, 25);
            Label(graphics, parking ? "正在泊入" : selecting ? "选择车位" : "泊车观察", label, Accent, 25, 75);
            Label(graphics, ParkingRangeText("前方", parkingFront), label, Color.Gainsboro, 25, 131);
            Label(graphics, ParkingRangeText("后方", parkingRear), label, Color.Gainsboro, 25, 169);
            string state = feedback ?? (parking ? "车辆正在调整位置" : selecting
                ? (bay?.Available == true ? "车位可用" : bay?.Issue ?? "请移动到空车位")
                : "Ctrl+Enter 选择车位");
            Label(graphics, state, small, Color.WhiteSmoke, 25, 232);
            Label(graphics, "Ctrl+F12 放大中控", small, Color.Silver, 25, 276);

            using (var strip = new SolidBrush(Color.FromArgb(22, 40, 53)))
                graphics.FillRectangle(strip, 22, 440, 724, 42);
            string hints = parking ? "Ctrl+Backspace 取消并接管" : selecting
                ? "Ctrl+方向键 移动    Ctrl+PgUp/PgDn 转向    Ctrl+Enter 确认    Ctrl+Backspace 取消"
                : "Ctrl+F11 返回导航";
            Label(graphics, hints, small, Color.WhiteSmoke, 33, 451);
        }
        Summary = $"parking={(parking ? "active" : selecting ? "select" : "view")} available={bay?.Available == true} kmh={car.Speed * 3.6f:0.0}";
        return new NativePhoneTexture.Frame(ReadPixels(materialReady: true), sequence, Width, Height);
    }

    private static void DrawParkingBay(Graphics graphics, Projection view, DashboardParkingBay bay, bool selected)
    {
        PointF a = ParkingPoint(view, bay.At(-bay.HalfWidth, -bay.HalfLength));
        PointF b = ParkingPoint(view, bay.At(bay.HalfWidth, -bay.HalfLength));
        PointF c = ParkingPoint(view, bay.At(bay.HalfWidth, bay.HalfLength));
        PointF d = ParkingPoint(view, bay.At(-bay.HalfWidth, bay.HalfLength));
        Color accent = !selected ? Color.FromArgb(156, 198, 224) : bay.Available ? Accent : Color.FromArgb(250, 161, 114);
        using (var fill = new SolidBrush(Color.FromArgb(42, accent)))
        using (var outline = new Pen(accent, 2.8f))
        {
            var shape = new[] { a, b, c, d };
            if (selected) graphics.FillPolygon(fill, shape);
            graphics.DrawPolygon(outline, shape);
            if (selected) graphics.DrawLines(outline, new[] {
                ParkingPoint(view, bay.At(-.46f,.65f)), ParkingPoint(view, bay.At(0f,1.4f)),
                ParkingPoint(view, bay.At(.46f,.65f))
            });
        }
    }

    private static void DrawParkingCar(Graphics graphics, Projection view, Vehicle car, bool isEgo)
    {
        var bounds = car.Model.Dimensions;
        Vector3 front = DashboardParkingBay.Axes(car.Heading);
        Vector3 right = new Vector3(front.Y, -front.X, 0f);
        Vector3 origin = car.Position;
        PointF At(float x, float y) => ParkingPoint(view, origin + right * x + front * y);
        float l = bounds.Item1.X, r = bounds.Item2.X, rear = bounds.Item1.Y, nose = bounds.Item2.Y;
        var body = new[] { At(l, rear + .25f), At(l + .15f, rear), At(r - .15f, rear),
                           At(r, rear + .25f), At(r, nose - .32f), At(r - .18f, nose),
                           At(l + .18f, nose), At(l, nose - .32f) };
        using (var paint = new SolidBrush(isEgo ? Color.FromArgb(226, 240, 243) : Color.FromArgb(96, 119, 133)))
        using (var glass = new SolidBrush(isEgo ? Color.FromArgb(45, 74, 91) : Color.FromArgb(52, 75, 88)))
        {
            graphics.FillPolygon(paint, body);
            graphics.FillPolygon(glass, new[] { At(l * .74f, rear * .54f), At(r * .74f, rear * .54f),
                At(r * .67f, nose * .48f), At(l * .67f, nose * .48f) });
        }
    }

    private static PointF ParkingPoint(Projection view, Vector3 position)
    {
        Vector3 local = view.Local(position);
        return new PointF(487 + local.X * 19f, 308 - local.Y * 19f);
    }

    private static string ParkingRangeText(string label, float distance)
        => label + (distance >= 4.99f ? "  > 5 m" : $"  {distance:0.0} m");
}
