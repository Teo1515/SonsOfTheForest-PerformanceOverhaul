using System.Runtime.InteropServices;

namespace SotfPerf.Preload;

/// <summary>
/// AMD FSR API (FSR SDK 2.4.0, signed amd_fidelityfx_loader_dx12.dll + amd_fidelityfx_framegeneration_dx12.dll from AMD).
/// Raw C ABI. Structure types and x64 offsets are taken from the SDK headers (api/include/ffx_api.h, ffx_api_types.h,
/// framegeneration/include/ffx_framegeneration.h, framegeneration/include/dx12/ffx_api_framegeneration_dx12.h).
/// Every structure starts with ffxApiHeader { uint64 type; ffxApiHeader* pNext; } (16 bytes).
/// </summary>
internal static unsafe class Ffx
{
    public static IntPtr Loader;
    // ffxReturnCode_t f(ffxContext* context, header* desc, ...)
    public static delegate* unmanaged<IntPtr*, byte*, IntPtr, uint> CreateContext;
    public static delegate* unmanaged<IntPtr*, IntPtr, uint> DestroyContext;
    public static delegate* unmanaged<IntPtr*, byte*, uint> Configure;
    public static delegate* unmanaged<IntPtr*, byte*, uint> Query;
    public static delegate* unmanaged<IntPtr*, byte*, uint> Dispatch;

    // ---- structure types (FFX_API_MAKE_[BACKEND_][EFFECT_]SUB_ID)
    public const ulong TBackendDX12 = 0x00000002;            // ffxCreateBackendDX12Desc
    public const ulong TGetProviderVersion = 6;               // ffxQueryGetProviderVersion
    public const ulong TGlobalDebug = 7;                      // ffxConfigureDescGlobalDebug
    public const ulong TFgCreate = 0x00020001;                // ffxCreateContextDescFrameGeneration
    public const ulong TFgConfigure = 0x00020002;             // ffxConfigureDescFrameGeneration
    public const ulong TFgPrepareV2 = 0x0002000c;             // ffxDispatchDescFrameGenerationPrepareV2
    public const ulong TFgVersion = 0x0002000e;               // ffxCreateContextDescFrameGenerationVersion
    public const ulong TScForHwndDX12 = 0x00030006;           // ffxCreateContextDescFrameGenerationSwapChainForHwndDX12
    public const ulong TScVersionDX12 = 0x0003000b;           // ffxCreateContextDescFrameGenerationSwapChainVersionDX12

    // ---- versions the integration was written against (headers of FSR SDK 2.4.0)
    public const uint FgVersion = (4u << 22) | (0u << 12) | 2u;   // FFX_FRAMEGENERATION_VERSION 4.0.2
    public const uint ScVersion = (4u << 22) | (0u << 12) | 0u;   // FFX_FRAMEGENERATION_SWAPCHAIN_DX12_VERSION 4.0.0

    // ---- enums
    public const uint FmtRGBA8 = 10, FmtRG16F = 18, FmtR32F = 28;   // FfxApiSurfaceFormat
    public const uint TypeTexture2D = 2;                             // FfxApiResourceType
    public const uint StateCommon = 1;                               // FfxApiResourceStates (FFX_API_RESOURCE_STATE_COMMON)
    public const uint CreateDepthInverted = 1u << 3;                 // FFX_FRAMEGENERATION_ENABLE_DEPTH_INVERTED

    // ---- sizes / offsets
    public const int SzResource = 48;   // FfxApiResource { void* resource; FfxApiResourceDescription (8 x uint32); uint32 state; } + padding

    public static void Load(string dir)
    {
        var path = Path.Combine(dir, "amd_fidelityfx_loader_dx12.dll");
        if (!File.Exists(path)) throw new FileNotFoundException("FSR loader not installed", path);
        if (!File.Exists(Path.Combine(dir, "amd_fidelityfx_framegeneration_dx12.dll"))) throw new FileNotFoundException("FSR frame generation DLL not installed");
        // only AMD-signed, unmodified binaries are loaded (same rule as for Streamline: valid Authenticode chain AND signer = AMD)
        foreach (var d in new[] { "amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_framegeneration_dx12.dll" })
        {
            var p = Path.Combine(dir, d);
            int trust = Trust.Verify(p);
            if (trust != 0) throw new InvalidOperationException($"{d}: Authenticode signature not trusted (WinVerifyTrust 0x{trust:x8})");
            var signer = Trust.Signer(p);
            if (!signer.Contains("O=Advanced Micro Devices", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{d}: signed by '{signer}', not by Advanced Micro Devices");
        }
        // LOAD_WITH_ALTERED_SEARCH_PATH: the loader looks up its effect DLLs next to itself (SDK 2.4.0)
        Loader = LoadLibraryExW(path, IntPtr.Zero, 0x8);
        if (Loader == IntPtr.Zero) throw new InvalidOperationException($"LoadLibrary({path}) failed: {Marshal.GetLastWin32Error()}");
        CreateContext = (delegate* unmanaged<IntPtr*, byte*, IntPtr, uint>)Fn("ffxCreateContext");
        DestroyContext = (delegate* unmanaged<IntPtr*, IntPtr, uint>)Fn("ffxDestroyContext");
        Configure = (delegate* unmanaged<IntPtr*, byte*, uint>)Fn("ffxConfigure");
        Query = (delegate* unmanaged<IntPtr*, byte*, uint>)Fn("ffxQuery");
        Dispatch = (delegate* unmanaged<IntPtr*, byte*, uint>)Fn("ffxDispatch");
    }

    private static IntPtr Fn(string name)
    {
        var p = Native.GetProcAddress(Loader, name);
        if (p == IntPtr.Zero) throw new EntryPointNotFoundException("amd_fidelityfx_loader_dx12.dll!" + name);
        return p;
    }

    /// <summary>Zeroed unmanaged structure with its header type set (lives for the whole session).</summary>
    public static byte* Alloc(ulong type, int size)
    {
        var p = (byte*)Marshal.AllocHGlobal(size);
        new Span<byte>(p, size).Clear();
        *(ulong*)p = type;
        return p;
    }

    /// <summary>Fill an FfxApiResource for one of our 2D textures (single mip, read-only usage, COMMON between frames).</summary>
    public static void Res(byte* r, IntPtr resource, uint format, uint w, uint h)
    {
        new Span<byte>(r, SzResource).Clear();
        if (resource == IntPtr.Zero) return;
        *(IntPtr*)r = resource;
        *(uint*)(r + 8) = TypeTexture2D;
        *(uint*)(r + 12) = format;
        *(uint*)(r + 16) = w;
        *(uint*)(r + 20) = h;
        *(uint*)(r + 24) = 1;   // depth / array size
        *(uint*)(r + 28) = 1;   // mipCount
        *(uint*)(r + 32) = 0;   // flags
        *(uint*)(r + 36) = 0;   // usage: read only
        *(uint*)(r + 40) = StateCommon;
    }

    public static string R(uint r) => r switch
    {
        0 => "OK", 1 => "ERROR", 2 => "ERROR_UNKNOWN_DESCTYPE", 3 => "ERROR_RUNTIME_ERROR", 4 => "NO_PROVIDER", 5 => "ERROR_MEMORY",
        6 => "ERROR_PARAMETER", 7 => "PROVIDER_NO_SUPPORT_NEW_DESCTYPE", _ => "code " + r,
    };

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);
}
