using System;
using System.Drawing;

using GTA.Math;

internal sealed partial class DashboardDrivingView
{
    private static void DrawModel3(Graphics graphics, Func<float, float, float, Vector3> point,
                                   float width, float length, float height, Color paint)
    {
        Vector3 At(float x, float y, float z) => point(x * width, y * length, z * height);

        var shell = new[] {
            At(-.64f,1,-.10f),At(.64f,1,-.10f),At(.97f,.74f,-.04f),At(1,-.60f,-.02f),
            At(.76f,-.99f,-.05f),At(-.76f,-.99f,-.05f),At(-1,-.60f,-.02f),At(-.97f,.74f,-.04f)
        };
        var underbody = new[] {
            At(-.61f,.97f,-.31f),At(.61f,.97f,-.31f),At(.84f,.67f,-.32f),At(.86f,-.64f,-.34f),
            At(.63f,-1,-.32f),At(-.63f,-1,-.32f),At(-.86f,-.64f,-.34f),At(-.84f,.67f,-.32f)
        };
        for (int i = 0; i < shell.Length; i++)
        {
            int next = (i + 1) % shell.Length;
            Quad(graphics, Shade(paint, i % 3 == 0 ? .67f : .78f), shell[i], shell[next], underbody[next], underbody[i]);
        }
        using (var body = new SolidBrush(Shade(paint, 1.07f)))
            graphics.FillPolygon(body, Array.ConvertAll(shell, Projection.Screen));

        var canopy = new[] {
            At(-.76f,.51f,.03f),At(.76f,.51f,.03f),At(.72f,-.59f,.06f),At(-.72f,-.59f,.06f),
            At(-.60f,.16f,.40f),At(.60f,.16f,.40f),At(.50f,-.26f,.38f),At(-.50f,-.26f,.38f)
        };
        Color glass = Color.FromArgb(35, 61, 82);
        Quad(graphics, Shade(glass, 1.22f), canopy[0],canopy[1],canopy[5],canopy[4]);
        Quad(graphics, Shade(glass, .82f), canopy[1],canopy[2],canopy[6],canopy[5]);
        Quad(graphics, Shade(glass, .86f), canopy[2],canopy[3],canopy[7],canopy[6]);
        Quad(graphics, Shade(glass, 1.06f), canopy[3],canopy[0],canopy[4],canopy[7]);
        Quad(graphics, Color.FromArgb(30,43,60), canopy[4],canopy[5],canopy[6],canopy[7]);

        using (var front = new Pen(Color.FromArgb(220, 241, 251), 2.2f))
        using (var tail = new Pen(Color.FromArgb(249, 93, 82), 2.9f))
        using (var trim = new Pen(Color.FromArgb(140, 202, 231), 1.2f))
        {
            foreach (int side in new[] {-1, 1})
            {
                DrawLine(graphics, front, At(side*.28f,.95f,-.035f), At(side*.79f,.86f,-.036f));
                DrawLine(graphics, tail, At(side*.24f,-.99f,-.045f), At(side*.72f,-.99f,-.045f));
                DrawLine(graphics, trim, At(side*.71f,.51f,.056f), At(side*.69f,-.60f,.07f));
            }
        }
    }
}
