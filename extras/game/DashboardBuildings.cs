using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using GTA;
using GTA.Math;

internal sealed partial class DashboardDrivingView
{
    private readonly Dictionary<int, (Vector3, Vector3)> buildingBounds =
        new Dictionary<int, (Vector3, Vector3)>();
    private BuildingShape[] buildings = Array.Empty<BuildingShape>();

    private sealed class BuildingShape
    {
        internal Vector3 Center;
        internal Vector3[] Corners;
    }

    private void SampleBuildings(Projection view)
    {
        var shapes = new List<BuildingShape>();
        foreach (Building building in World.GetNearbyBuildings(view.Origin, 113f))
        {
            if (!building.Exists()) continue;
            Matrix transform = building.Matrix;
            Model model = building.Model;
            if (!buildingBounds.TryGetValue(model.Hash, out var bounds))
            {
                if (buildingBounds.Count >= 512) buildingBounds.Clear();
                bounds = model.Dimensions;
                buildingBounds.Add(model.Hash, bounds);
            }

            Vector3 low = bounds.Item1, high = bounds.Item2, size = high - low;
            if (!(size.X > 2.4f && size.Y > 2.4f && size.Z > 3.2f &&
                  size.X < 113f && size.Y < 113f && size.Z < 160f)) continue;

            Vector3 center = transform.TransformPoint((low + high) * .5f);
            Vector3 local = view.Local(center);
            float radius = (float)Math.Sqrt(size.X * size.X + size.Y * size.Y) * .5f;
            if (!(local.Y > Near - radius && local.Y < Far + radius &&
                  Math.Abs(local.X) < 65f + radius &&
                  local.Z - size.Z * .5f < 19f && local.Z + size.Z * .5f > -8f)) continue;

            // Some map models combine several lots or include an oversized LOD envelope.
            // Suppress those envelopes where they cut across the sampled street surface.
            if (IntersectsStreet(transform, low, high, view.Origin)) continue;

            // Honor the model origin and placement matrix so off-center buildings stay on their lot.
            Vector3 At(float x, float y, float z) => transform.TransformPoint(new Vector3(x, y, z));
            shapes.Add(new BuildingShape {
                Center = center,
                Corners = new[] { At(low.X, high.Y, low.Z), At(high.X, high.Y, low.Z),
                                  At(high.X, low.Y, low.Z), At(low.X, low.Y, low.Z),
                                  At(low.X, high.Y, high.Z), At(high.X, high.Y, high.Z),
                                  At(high.X, low.Y, high.Z), At(low.X, low.Y, high.Z) }
            });
        }
        buildings = shapes.OrderBy(shape => FlatDistanceSquared(view.Origin, shape.Center)).Take(32).ToArray();
    }

    private bool IntersectsStreet(Matrix transform, Vector3 low, Vector3 high, Vector3 vehicle)
    {
        Vector3 point = transform.InverseTransformPoint(vehicle);
        if (Covers(point, low, high)) return true;
        foreach (Road road in roads)
            if (CutsFootprint(transform.InverseTransformPoint(road.A),
                              transform.InverseTransformPoint(road.B), low, high))
                return true;
        for (int i = 1; i < route.Count; i++)
            if (CutsFootprint(transform.InverseTransformPoint(route[i - 1]),
                              transform.InverseTransformPoint(route[i]), low, high))
                return true;
        return false;
    }

    private static bool Covers(Vector3 point, Vector3 low, Vector3 high)
        => point.X > low.X + 1f && point.X < high.X - 1f &&
           point.Y > low.Y + 1f && point.Y < high.Y - 1f &&
           point.Z > low.Z - 2f && point.Z < high.Z + 1f;

    private static bool CutsFootprint(Vector3 start, Vector3 end, Vector3 low, Vector3 high)
    {
        float from = 0f, to = 1f;
        return Slab(start.X, end.X - start.X, low.X + 1f, high.X - 1f, ref from, ref to) &&
               Slab(start.Y, end.Y - start.Y, low.Y + 1f, high.Y - 1f, ref from, ref to) &&
               Slab(start.Z, end.Z - start.Z, low.Z - 2f, high.Z + 1f, ref from, ref to);
    }

    private static bool Slab(float start, float step, float low, float high, ref float from, ref float to)
    {
        if (Math.Abs(step) < .001f) return start >= low && start <= high;
        float a = (low - start) / step, b = (high - start) / step;
        from = Math.Max(from, Math.Min(a, b));
        to = Math.Min(to, Math.Max(a, b));
        return from <= to;
    }

    private void DrawBuilding(Graphics graphics, Projection view, BuildingShape shape)
    {
        Vector3[] p = Array.ConvertAll(shape.Corners, view.Local);
        float distance = view.Local(shape.Center).Y;
        int opacity = distance < 10f ? 45 : distance < 31f ? 86 : 108;
        Color body = SceneTone(Color.FromArgb(58, 73, 79), Color.FromArgb(143, 151, 143), opacity);
        // Corners are clockwise as seen from above. Draw only walls facing the camera.
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            Vector3 edge = p[j] - p[i];
            Vector3 toCamera = new Vector3(-p[i].X, -17f - p[i].Y, 0f);
            if (edge.X * toCamera.Y - edge.Y * toCamera.X <= 0f) continue;
            DrawBuildingFace(graphics, Shade(body, .70f + .09f * i), p[i], p[j], p[j + 4], p[i + 4]);
        }
        if (p[4].Z < 24f || p[5].Z < 24f || p[6].Z < 24f || p[7].Z < 24f)
            DrawBuildingFace(graphics, Shade(body, 1.17f), p[4], p[5], p[6], p[7]);
    }

    private static void DrawBuildingFace(Graphics graphics, Color tone, params Vector3[] corners)
    {
        var face = new List<PointF>(5);
        Vector3 previous = corners[corners.Length - 1];
        const float nearPlane = 4.5f;
        foreach (Vector3 corner in corners)
        {
            float from = Projection.Depth(previous), to = Projection.Depth(corner);
            if ((from >= nearPlane) != (to >= nearPlane))
                face.Add(Projection.Screen(previous + (corner - previous) * ((nearPlane - from) / (to - from))));
            if (to >= nearPlane) face.Add(Projection.Screen(corner));
            previous = corner;
        }
        if (face.Count < 3) return;
        PointF[] polygon = face.ToArray();
        using (var fill = new SolidBrush(tone))
            graphics.FillPolygon(fill, polygon);
    }
}
