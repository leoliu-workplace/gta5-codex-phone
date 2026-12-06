using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using GTA.Native;

internal sealed class NativePhoneTexture : IDisposable
{
    internal const int Size = 512;
    internal const int ByteCount = Size * Size * 4;
    internal const int DashboardSize = 768;
    internal const uint FrameMagic = 0x58545644; // DVTX, followed by an uncompressed BGRA frame.
    internal const string Dictionary = "dd_phone_video";
    internal const string Sprite = "dd_phone_screen";

    private const int StreamingManager = 0x2EA2588;
    private const int GetStore = 0x169410C;
    // Legacy builds since 2802 added six entries before the streaming-store methods.
    private const int FindSlotIndex = 8;
    private const int GetAssetIndex = 14;

    private readonly Action<string> log;
    private readonly object renderLock = new object();
    private readonly PresentCallback present;
    private readonly IntPtr store;
    private readonly uint slot;
    private readonly bool dashboardMaterial;
    private int UploadSize => dashboardMaterial ? DashboardSize : Size;
    private string TextureDictionary => dashboardMaterial ? "24model3" : Dictionary;
    private string TextureName => dashboardMaterial ? "112" : Sprite;
    private readonly GetAsset getAsset;
    private IntPtr resource, context;
    private IntPtr spriteResource, spriteView, viewAddress, replacementView;
    private UpdateSubresource update;
    private Frame pending;
    private Frame displayed;
    private byte[][] dashboardFrames;
    private long presentCount;
    internal long PresentCount => Interlocked.Read(ref presentCount);
    private bool registered, requested, disposed, viewInstalled, closing, restored, uploadFailed;

    internal sealed class Frame
    {
        internal readonly byte[] Pixels;
        internal readonly int Sequence, Width, Height;

        internal Frame(byte[] pixels, int sequence, int width, int height)
        {
            Pixels = pixels;
            Sequence = sequence;
            Width = width;
            Height = height;
        }
    }

    private NativePhoneTexture(Action<string> log, IntPtr store, uint slot, GetAsset getAsset, bool dashboardMaterial = false)
    {
        this.log = log;
        this.store = store;
        this.slot = slot;
        this.getAsset = getAsset;
        this.dashboardMaterial = dashboardMaterial;
        present = UploadOnPresent;
    }

    internal static NativePhoneTexture Open(Action<string> log, bool textureChart, bool dashboardMaterial = false)
    {
        if (textureChart) return new NativePhoneTexture(log, IntPtr.Zero, 0, null);
        using (var process = Process.GetCurrentProcess())
        {
            var module = process.MainModule;
            if (module.ModuleName != "GTA5.exe" || !module.FileVersionInfo.FileVersion.StartsWith("1.0.3889.0", StringComparison.Ordinal))
            {
                log("video texture unavailable on this game build");
                return null;
            }

            var game = module.BaseAddress;
            var getStoreAddress = IntPtr.Add(game, GetStore);
            if (!BytesMatch(getStoreAddress, 0x40, 0x53, 0x48, 0x83, 0xEC, 0x20, 0x48, 0x8B, 0xC2))
                return null;

            var getStore = Bind<GetStreamingStore>(getStoreAddress);
            IntPtr store = getStore(IntPtr.Add(game, StreamingManager), "ytd");
            var find = Bind<FindAsset>(GameVirtual(game, store, FindSlotIndex));
            var getAsset = Bind<GetAsset>(GameVirtual(game, store, GetAssetIndex));
            if (find == null || getAsset == null) return null;

            uint slot = uint.MaxValue;
            log("checking the startup-mounted video texture dictionary");
            find(store, ref slot, dashboardMaterial ? "24model3" : Dictionary);
            if (slot == uint.MaxValue)
            {
                log("video texture dictionary was not mounted");
                return null;
            }
            log("video texture dictionary registered slot=" + slot);
            return new NativePhoneTexture(log, store, slot, getAsset, dashboardMaterial);
        }
    }

    internal bool IsLoaded()
    {
        if (!requested)
        {
            Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, TextureDictionary, false);
            requested = true;
        }
        return Function.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, TextureDictionary);
    }

    internal bool Attach()
    {
        if (registered) return true;
        if (!IsLoaded()) return false;
        IntPtr dictionary = getAsset(store, slot);
        if (!CanRead(dictionary, 0x40)) return false;
        int count = (ushort)Marshal.ReadInt16(dictionary, 0x38);
        if (count < 1 || count > (dashboardMaterial ? 200 : 1)) return false;
        IntPtr items = Marshal.ReadIntPtr(dictionary, 0x30);
        if (!CanRead(items, 8 * count)) return false;
        IntPtr texture = IntPtr.Zero;
        for (int i = 0; i < count; i++)
        {
            IntPtr candidate = Marshal.ReadIntPtr(items, 8 * i);
            if (!CanRead(candidate, 0x80)) continue;
            IntPtr name = Marshal.ReadIntPtr(candidate, 0x28);
            string expected = TextureName;
            if (CanRead(name, expected.Length + 1) &&
                Marshal.ReadByte(name, expected.Length) == 0 &&
                Marshal.PtrToStringAnsi(name, expected.Length) == expected)
            {
                texture = candidate;
                break;
            }
        }
        int expectedWidth = dashboardMaterial ? 2492 : Size, expectedHeight = dashboardMaterial ? 1548 : Size;
        if (texture == IntPtr.Zero || Marshal.ReadInt16(texture, 0x50) != expectedWidth ||
            Marshal.ReadInt16(texture, 0x52) != expectedHeight) return false;
        IntPtr dxResource = Marshal.ReadIntPtr(texture, 0x38);
        if (Virtual(dxResource, 0) == IntPtr.Zero) return false;

        Guid textureInterface = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        if (Marshal.QueryInterface(dxResource, ref textureInterface, out resource) < 0) return false;
        try
        {
            Bind<GetTextureDescription>(Virtual(resource, 10))(resource, out var description);
            bool formatMatches = dashboardMaterial
                ? description.Format == 77 || description.Format == 78
                : description.Mips == 1 && (description.Format == 87 || description.Format == 91);
            if (description.Width != expectedWidth || description.Height != expectedHeight ||
                description.ArraySize != 1 || description.SampleCount != 1 || description.Usage > 1 || !formatMatches)
                throw new InvalidOperationException("Unexpected D3D texture layout, format=" + description.Format + " usage=" + description.Usage);

            Bind<GetDevice>(Virtual(resource, 3))(resource, out var device);
            try
            {
                if (dashboardMaterial)
                {
                    description.Width = DashboardSize;
                    description.Height = DashboardSize;
                    description.Mips = 1;
                    description.Format = 87;
                    CreateWritableView(device, texture, description);
                }
                else if (description.Usage == 1) CreateWritableView(device,texture,description);
                Bind<GetImmediateContext>(Virtual(device, 40))(device, out context);
            }
            finally { if (device != IntPtr.Zero) Marshal.Release(device); }
            update = Bind<UpdateSubresource>(Virtual(context, 48));
            if (update == null) throw new InvalidOperationException("D3D11 texture upload was unavailable");
            RegisterPresent(present);
            registered = true;
            log((dashboardMaterial ? "Model 3 native screen material 112 attached; " : "") + $"game-owned BGRA video texture attached {UploadSize}x{UploadSize} format=" + description.Format + " writable view=" + (replacementView != IntPtr.Zero));
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException || error is EntryPointNotFoundException || error is NullReferenceException)
        {
            log("native texture attach failed: " + error.Message);
            ReleaseResources();
            throw new InvalidOperationException("The game texture could not be attached", error);
        }
    }

    private void CreateWritableView(IntPtr device, IntPtr texture, TextureDescription description)
    {
        viewAddress = IntPtr.Add(texture,0x78);
        if (!Query(viewAddress,8,out var memory) || (memory.Protect & 0xCC) == 0)
            throw new InvalidOperationException("Texture view slot is not writable");
        spriteView = Marshal.ReadIntPtr(viewAddress);
        if (Virtual(spriteView,0) == IntPtr.Zero)
            throw new InvalidOperationException("The dedicated sprite has no shader resource view");

        Guid viewInterface = new Guid("b0e06fe0-8192-4e1a-b1ca-36d7414710b2");
        if (Marshal.QueryInterface(spriteView,ref viewInterface,out var view) < 0)
            throw new InvalidOperationException("Unrecognized shader resource view in the sprite");
        try
        {
            Bind<GetResource>(Virtual(view,7))(view,out var target);
            try
            {
                if (target != resource)
                    throw new InvalidOperationException("The shader resource view does not reference the dedicated sprite");
            }
            finally { if (target != IntPtr.Zero) Marshal.Release(target); }
        }
        finally { Marshal.Release(view); }

        description.Usage = 0;
        description.BindFlags = 8;
        description.CpuFlags = 0;
        description.MiscFlags = 0;
        var createTexture = Bind<CreateTexture>(Virtual(device,5));
        var createView = Bind<CreateView>(Virtual(device,7));
        if (createTexture(device,ref description,IntPtr.Zero,out var writable) < 0)
            throw new InvalidOperationException("Creating the writable video texture failed");
        spriteResource = resource;
        resource = writable;
        if (createView(device,resource,IntPtr.Zero,out replacementView) < 0)
            throw new InvalidOperationException("Creating the writable video texture view failed");
    }

    internal void Submit(Frame frame)
    {
        if (frame.Pixels.Length != UploadSize * UploadSize * 4)
            throw new InvalidOperationException("Frame dimensions do not match the native video texture");
        lock (renderLock) pending = frame;
    }

    internal Frame Displayed
    {
        get { lock (renderLock) return displayed; }
    }

    internal byte[] AcquireDashboardPixels()
    {
        lock (renderLock)
        {
            if (dashboardFrames == null)
                dashboardFrames = new[] { new byte[Model3SceneProtocol.PixelBytes], new byte[Model3SceneProtocol.PixelBytes], new byte[Model3SceneProtocol.PixelBytes] };
            foreach (byte[] buffer in dashboardFrames)
                if (!ReferenceEquals(buffer, pending?.Pixels) && !ReferenceEquals(buffer, displayed?.Pixels)) return buffer;
            throw new InvalidOperationException("No writable Model 3 texture buffer");
        }
    }

    private unsafe void UploadOnPresent(IntPtr swapChain)
    {
        if (dashboardMaterial) Interlocked.Increment(ref presentCount);
        lock (renderLock)
        {
            if (disposed) return;
            if (closing)
            {
                RestoreView();
                restored = true;
                return;
            }
            if (pending == null) return;
            var next = pending;
            pending = null;
            fixed (byte* pixels = next.Pixels)
                update(context, resource, 0, IntPtr.Zero, (IntPtr)pixels, (uint)(UploadSize * 4), (uint)next.Pixels.Length);
            if (replacementView != IntPtr.Zero && !viewInstalled)
            {
                viewInstalled = Interlocked.CompareExchange(ref *(IntPtr*)viewAddress,replacementView,spriteView) == spriteView;
                if (!viewInstalled)
                {
                    uploadFailed = true;
                    return;
                }
            }
            displayed = next;
        }
    }

    internal bool UploadFailed
    {
        get { lock (renderLock) return uploadFailed; }
    }

    private unsafe void RestoreView()
    {
        if (!viewInstalled) return;
        Interlocked.CompareExchange(ref *(IntPtr*)viewAddress,spriteView,replacementView);
        viewInstalled = false;
    }

    internal void BeginClose()
    {
        lock (renderLock)
        {
            closing = true;
            pending = null;
        }
    }

    internal bool CloseAfterPresent()
    {
        lock (renderLock)
            if (registered && !restored) return false;
        Dispose();
        return true;
    }

    public void Dispose()
    {
        lock (renderLock)
        {
            if (disposed) return;
            disposed = true;
            RestoreView();
            pending = null;
            displayed = null;
        }
        if (registered) UnregisterPresent(present);
        ReleaseResources();
        if (requested) Function.Call(Hash.SET_STREAMED_TEXTURE_DICT_AS_NO_LONGER_NEEDED, TextureDictionary);
    }

    private void ReleaseResources()
    {
        if (context != IntPtr.Zero) Marshal.Release(context);
        if (replacementView != IntPtr.Zero) Marshal.Release(replacementView);
        if (resource != IntPtr.Zero) Marshal.Release(resource);
        if (spriteResource != IntPtr.Zero) Marshal.Release(spriteResource);
        context = resource = spriteResource = replacementView = IntPtr.Zero;
    }

    private static IntPtr GameVirtual(IntPtr game, IntPtr obj, int index)
    {
        IntPtr method = Virtual(obj, index);
        long relative = method.ToInt64() - game.ToInt64();
        return relative >= 0x1000 && relative < 0x19CF000 ? method : IntPtr.Zero;
    }

    private static IntPtr Virtual(IntPtr obj, int index)
    {
        if (!CanRead(obj, 8)) return IntPtr.Zero;
        IntPtr entry = IntPtr.Add(Marshal.ReadIntPtr(obj), index * 8);
        if (!CanRead(entry, 8)) return IntPtr.Zero;
        IntPtr method = Marshal.ReadIntPtr(entry);
        return Query(method, 1, out var memory) && (memory.Protect & 0xF0) != 0 ? method : IntPtr.Zero;
    }

    private static bool BytesMatch(IntPtr address, params byte[] expected)
    {
        if (!CanRead(address, expected.Length)) return false;
        for (int i = 0; i < expected.Length; i++)
            if (Marshal.ReadByte(address, i) != expected[i]) return false;
        return true;
    }

    private static T Bind<T>(IntPtr pointer) where T : Delegate => pointer == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(pointer);

    private static bool CanRead(IntPtr address, int bytes) => Query(address, bytes, out var memory) && (memory.Protect & 0xEE) != 0;

    private static bool Query(IntPtr address, int bytes, out MemoryRegion region)
    {
        region = default;
        return address.ToInt64() >= 0x10000 &&
            VirtualQuery(address, out region, (UIntPtr)Marshal.SizeOf<MemoryRegion>()) != UIntPtr.Zero &&
            region.State == 0x1000 && (region.Protect & 0x101) == 0 &&
            (ulong)(address.ToInt64() - region.Base.ToInt64()) + (uint)bytes <= region.Length.ToUInt64();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryRegion
    {
        internal IntPtr Base, AllocationBase;
        internal uint AllocationProtection;
        internal UIntPtr Length;
        internal uint State, Protect, Type;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureDescription
    {
        internal uint Width, Height, Mips, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuFlags, MiscFlags;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetStreamingStore(IntPtr manager, [MarshalAs(UnmanagedType.LPStr)] string extension);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr FindAsset(IntPtr store, ref uint id, [MarshalAs(UnmanagedType.LPStr)] string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetAsset(IntPtr store, uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PresentCallback(IntPtr swapChain);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetTextureDescription(IntPtr texture, out TextureDescription description);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetDevice(IntPtr texture, out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetImmediateContext(IntPtr device, out IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetResource(IntPtr view,out IntPtr resource);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateTexture(IntPtr device,ref TextureDescription description,IntPtr initialData,out IntPtr texture);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateView(IntPtr device,IntPtr texture,IntPtr description,out IntPtr view);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void UpdateSubresource(IntPtr context, IntPtr texture, uint subresource, IntPtr box,
        IntPtr pixels, uint rowPitch, uint slicePitch);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryRegion region, UIntPtr length);
    [DllImport("ScriptHookV.dll", EntryPoint = "?presentCallbackRegister@@YAXP6AXPEAX@Z@Z", ExactSpelling = true)]
    private static extern void RegisterPresent(PresentCallback callback);
    [DllImport("ScriptHookV.dll", EntryPoint = "?presentCallbackUnregister@@YAXP6AXPEAX@Z@Z", ExactSpelling = true)]
    private static extern void UnregisterPresent(PresentCallback callback);
}
