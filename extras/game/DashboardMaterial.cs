using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public sealed partial class GtaDouyinPhone
{
    private Bitmap model3MaterialAtlas, model3MaterialSource;
    private ImageAttributes model3MaterialColor, model3NightColor;

    internal static RectangleF Model3DisplayBounds => new RectangleF(NativePhoneTexture.DashboardSize * Model3SceneProtocol.ScreenLeft,
        NativePhoneTexture.DashboardSize * Model3SceneProtocol.ScreenTop, NativePhoneTexture.DashboardSize * Model3SceneProtocol.ScreenWidth,
        NativePhoneTexture.DashboardSize * Model3SceneProtocol.ScreenHeight);

    private NativePhoneTexture.Frame FitModel3Texture(NativePhoneTexture.Frame frame, bool letterbox = false,
        int sourceSize = NativePhoneTexture.Size, bool liftShadows = false)
    {
        const int size = NativePhoneTexture.DashboardSize;
        if (model3MaterialAtlas == null)
        {
            model3MaterialAtlas = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            model3MaterialColor = new ImageAttributes();
            // The vehicle's emissive shader amplifies highlights. Feed it a dimmer source.
            model3MaterialColor.SetColorMatrix(new ColorMatrix {
                Matrix00 = .66f, Matrix11 = .68f, Matrix22 = .70f
            });
            model3NightColor = (ImageAttributes)model3MaterialColor.Clone();
            model3NightColor.SetGamma(.78f);
        }

        if (model3MaterialSource == null || model3MaterialSource.Width != sourceSize)
        {
            model3MaterialSource?.Dispose();
            model3MaterialSource = new Bitmap(sourceSize, sourceSize, PixelFormat.Format32bppArgb);
        }
        if (frame.Pixels.Length != sourceSize * sourceSize * 4)
            throw new InvalidOperationException("Invalid Model 3 screen source dimensions");
        var bounds = new Rectangle(0, 0, size, size);
        var sourceBounds = new Rectangle(0, 0, sourceSize, sourceSize);
        BitmapData source = model3MaterialSource.LockBits(sourceBounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(frame.Pixels, 0, source.Scan0, frame.Pixels.Length); }
        finally { model3MaterialSource.UnlockBits(source); }

        using (var graphics = Graphics.FromImage(model3MaterialAtlas))
        {
            graphics.Clear(Color.FromArgb(6, 9, 12));
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            // The original front screen occupies this region inside the UV-mapped bezel.
            var display = Model3DisplayBounds;
            if (letterbox && frame.Height > 0)
            {
                float fit = (frame.Width / (float)frame.Height) / DashboardAspect;
                float width = display.Width * Math.Min(1f, fit);
                float height = display.Height * Math.Min(1f, 1f / fit);
                display = new RectangleF(display.X + (display.Width - width) * .5f,
                                         display.Y + (display.Height - height) * .5f, width, height);
            }
            graphics.DrawImage(model3MaterialSource, Rectangle.Round(display), 0, 0, sourceSize, sourceSize,
                               GraphicsUnit.Pixel, liftShadows ? model3NightColor : model3MaterialColor);
        }

        byte[] output = new byte[size * size * 4];
        BitmapData atlas = model3MaterialAtlas.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(atlas.Scan0, output, 0, output.Length); }
        finally { model3MaterialAtlas.UnlockBits(atlas); }
        return new NativePhoneTexture.Frame(output, frame.Sequence, frame.Width, frame.Height);
    }

    private void DisposeModel3Material()
    {
        model3MaterialAtlas?.Dispose();
        model3MaterialSource?.Dispose();
        model3MaterialColor?.Dispose();
        model3NightColor?.Dispose();
        model3MaterialAtlas = model3MaterialSource = null;
        model3MaterialColor = model3NightColor = null;
    }
}
