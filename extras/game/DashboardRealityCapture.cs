using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using GTA;
using GTA.Math;

internal sealed class DashboardRealityCapture : IDisposable
{
    internal const int Width = 768, Height = 500;
    private const int Bytes = Width * Height * 4;
    private readonly Process process;
    private byte[] frame;
    private int closed;
    internal byte[] Latest => Volatile.Read(ref frame);

    internal DashboardRealityCapture(string ffmpeg, long window)
    {
        string filter = "hwdownload,format=bgra,scale=768:500:force_original_aspect_ratio=decrease,pad=768:500:(ow-iw)/2:(oh-ih)/2";
        var options = new ProcessStartInfo(ffmpeg,
            "-nostdin -hide_banner -loglevel error -filter_threads 1 -f lavfi -i gfxcapture=hwnd=" +
            window.ToString(CultureInfo.InvariantCulture) +
            ":capture_cursor=0:capture_border=0:display_border=0:max_framerate=10 -vf \"" + filter +
            "\" -an -c:v rawvideo -threads:v 1 -pix_fmt bgra -f rawvideo pipe:1") {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
                RedirectStandardError = true
            };
        options.EnvironmentVariables.Remove("SteamAppId");
        options.EnvironmentVariables.Remove("SteamGameId");
        options.EnvironmentVariables.Remove("SteamOverlayGameId");
        process = Process.Start(options) ?? throw new InvalidOperationException("GTA frame capture did not start");
        process.ErrorDataReceived += (sender, line) => { };
        process.BeginErrorReadLine();
        new Thread(Read) { IsBackground = true, Name = "Model 3 game view capture" }.Start();
    }

    private void Read()
    {
        try
        {
            Stream stream = process.StandardOutput.BaseStream;
            while (Volatile.Read(ref closed) == 0)
            {
                var next = new byte[Bytes];
                int offset = 0;
                while (offset < next.Length)
                {
                    int count = stream.Read(next, offset, next.Length - offset);
                    if (count <= 0) return;
                    offset += count;
                }
                Volatile.Write(ref frame, next);
            }
        }
        catch (IOException) { }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref closed, 1) != 0) return;
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        process.Dispose();
    }
}

public sealed partial class GtaDouyinPhone
{
    private DashboardRealityCapture realityCapture;
    private DateTime realityCaptureAttempt;
    private byte[] lastRealityImage;
    private bool previewOnDashboard;
    private Vector3 lastRealityPosition;
    private float lastRealityHeading;
    private int lastRealityCar;

    private void UpdateRealityCapture(Vehicle car, DateTime now)
    {
        if (realityCapture == null && now >= overheadSettleUntil && now >= realityCaptureAttempt)
        {
            realityCaptureAttempt = now.AddSeconds(20);
            try
            {
                using (var process = Process.GetCurrentProcess())
                {
                    long window = process.MainWindowHandle.ToInt64();
                    if (window > 0) realityCapture = new DashboardRealityCapture("ffmpeg.exe", window);
                }
            }
            catch (InvalidOperationException error) { Log("Model 3 preview capture: " + error.Message); }
            catch (System.ComponentModel.Win32Exception error) { Log("Model 3 preview capture: " + error.Message); }
        }

        byte[] current = realityCapture?.Latest;
        if (current == null) return;
        if (car.Speed < .55f && !realityParking && !realityChoosing && !ReferenceEquals(lastRealityImage, current))
        {
            lastRealityImage = current;
            previewOnDashboard = false;
            lastRealityPosition = car.Position;
            lastRealityHeading = car.Heading;
            lastRealityCar = car.Handle;
        }
    }

    private bool ShowRealityPreview(Vehicle car)
    {
        if (car.Handle != lastRealityCar || car.Speed >= 1.1f || realityParking || realityChoosing ||
            (car.Position - lastRealityPosition).LengthSquared() >= 3.5f * 3.5f ||
            Math.Abs((car.Heading - lastRealityHeading + 540f) % 360f - 180f) >= 12f)
            lastRealityImage = null;
        return lastRealityImage != null;
    }

    private void CloseRealityCapture()
    {
        if (lastRealityImage != null) Log("Model 3 reality preview captured");
        realityCapture?.Dispose();
        realityCapture = null;
        realityCaptureAttempt = DateTime.MinValue;
    }
}

internal sealed partial class DashboardDrivingView
{
    internal NativePhoneTexture.Frame RenderRealityPreview(byte[] source, int sequence)
    {
        var bounds = new Rectangle(0, 0, DashboardRealityCapture.Width, DashboardRealityCapture.Height);
        using (var image = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb))
        {
            BitmapData data = image.LockBits(bounds, ImageLockMode.WriteOnly, image.PixelFormat);
            try { Marshal.Copy(source, 0, data.Scan0, source.Length); }
            finally { image.UnlockBits(data); }
            using (var graphics = Graphics.FromImage(surface))
            {
                graphics.DrawImage(image, 0, 0, RasterSize, RasterSize);
                graphics.ScaleTransform(RasterSize / (float)Width, RasterSize / (float)Height);
                using (var fill = new SolidBrush(Color.FromArgb(235, 12, 25, 34)))
                    graphics.FillRectangle(fill, 445, 435, 309, 49);
                Label(graphics, "实景回看", label, Color.White, 456, 441);
                Label(graphics, "停驻快照  ·  Ctrl+F10 切换实时跟拍", small, Color.Gainsboro, 456, 462);
            }
        }
        Summary = "reality=parked-preview";
        return new NativePhoneTexture.Frame(ReadPixels(), sequence, Width, Height);
    }
}
