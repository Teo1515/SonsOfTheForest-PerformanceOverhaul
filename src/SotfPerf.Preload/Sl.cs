using System.Runtime.InteropServices;

namespace SotfPerf.Preload;

/// <summary>
/// Minimal C# binding of NVIDIA Streamline 2.14.16 (headers: third_party\streamline-2.14.16\sdk\include, MIT).
/// Structures are built in unmanaged memory with the exact x64 layouts of the C++ headers:
///   sl::BaseStructure = { BaseStructure* next @0; StructType(GUID) @8; size_t structVersion @24 } = 32 bytes.
/// Only NVIDIA-signed, unmodified binaries are loaded (WinVerifyTrust on every SL DLL before LoadLibrary).
/// </summary>
internal static unsafe class Sl
{
    // ---- features / buffers / misc constants (sl_core_types.h, sl_pcl.h, sl_consts.h)
    public const uint FeatureReflex = 3, FeaturePCL = 4, FeatureDLSS_G = 1000;
    public const uint BufDepth = 0, BufMvec = 1, BufHudless = 2;
    public const int LifecycleValidUntilPresent = 1;
    public const uint MarkerSimStart = 0, MarkerSimEnd = 1, MarkerRenderSubmitStart = 2, MarkerRenderSubmitEnd = 3, MarkerPresentStart = 4, MarkerPresentEnd = 5;
    public const ulong SdkVersion = (2UL << 48) | (14UL << 32) | (16UL << 16) | 0xfedc;
    public const float InvalidFloat = 3.40282346638528859811704183484516925440e38f;

    public static readonly string[] ResultNames =
    {
        "eOk", "eErrorIO", "eErrorDriverOutOfDate", "eErrorOSOutOfDate", "eErrorOSDisabledHWS", "eErrorDeviceNotCreated", "eErrorNoSupportedAdapterFound",
        "eErrorAdapterNotSupported", "eErrorNoPlugins", "eErrorVulkanAPI", "eErrorDXGIAPI", "eErrorD3DAPI", "eErrorNRDAPI", "eErrorNVAPI", "eErrorReflexAPI",
        "eErrorNGXFailed", "eErrorJSONParsing", "eErrorMissingProxy", "eErrorMissingResourceState", "eErrorInvalidIntegration", "eErrorMissingInputParameter",
        "eErrorNotInitialized", "eErrorComputeFailed", "eErrorInitNotCalled", "eErrorExceptionHandler", "eErrorInvalidParameter", "eErrorMissingConstants",
        "eErrorDuplicatedConstants", "eErrorMissingOrInvalidAPI", "eErrorCommonConstantsMissing", "eErrorUnsupportedInterface", "eErrorFeatureMissing",
        "eErrorFeatureNotSupported", "eErrorFeatureMissingHooks", "eErrorFeatureFailedToLoad", "eErrorFeatureWrongPriority", "eErrorFeatureMissingDependency",
        "eErrorFeatureManagerInvalidState", "eErrorInvalidState", "eWarnOutOfVRAM",
    };
    public static string R(int r) => r >= 0 && r < ResultNames.Length ? ResultNames[r] : $"Result({r})";

    // ---- struct GUIDs (StructType) + versions + sizes
    public static readonly Guid GPreferences = new(0x1ca10965, 0xbf8e, 0x432b, 0x8d, 0xa1, 0x67, 0x16, 0xd8, 0x79, 0xfb, 0x14);
    public static readonly Guid GAdapterInfo = new(0x0677315f, 0xa746, 0x4492, 0x9f, 0x42, 0xcb, 0x61, 0x42, 0xc9, 0xc3, 0xd4);
    public static readonly Guid GViewport = new(0x171b6435, 0x9b3c, 0x4fc8, 0x99, 0x94, 0xfb, 0xe5, 0x25, 0x69, 0xaa, 0xa4);
    public static readonly Guid GResource = new(0x3a9d70cf, 0x2418, 0x4b72, 0x83, 0x91, 0x13, 0xf8, 0x72, 0x1c, 0x72, 0x61);
    public static readonly Guid GResourceTag = new(0x4c6a5aad, 0xb445, 0x496c, 0x87, 0xff, 0x1a, 0xf3, 0x84, 0x5b, 0xe6, 0x53);
    public static readonly Guid GConstants = new(0xdcd35ad7, 0x4e4a, 0x4bad, 0xa9, 0x0c, 0xe0, 0xc4, 0x9e, 0xb2, 0x3a, 0xfe);
    public static readonly Guid GDLSSGOptions = new(0xfac5f1cb, 0x2dfd, 0x4f36, 0xa1, 0xe6, 0x3a, 0x9e, 0x86, 0x52, 0x56, 0xc5);
    public static readonly Guid GDLSSGState = new(0xcc8ac8e1, 0xa179, 0x44f5, 0x97, 0xfa, 0xe7, 0x41, 0x12, 0xf9, 0xbc, 0x61);
    public static readonly Guid GReflexOptions = new(0xf03af81a, 0x6d0b, 0x4902, 0xa6, 0x51, 0xc4, 0x96, 0x5e, 0x21, 0x54, 0x34);
    public static readonly Guid GReflexState = new(0xf0bb5985, 0xdaf9, 0x4728, 0xb2, 0xfd, 0xae, 0x80, 0xa2, 0xbd, 0x79, 0x89);
    public static readonly Guid GReflexReport = new(0x0d569b37, 0xa1c8, 0x4453, 0xbe, 0x4d, 0x40, 0xf4, 0xde, 0x57, 0x95, 0x2b);
    public static readonly Guid GReflexReport2 = new(0x68bb0632, 0x5e1c, 0x402b, 0x89, 0x9d, 0xb4, 0x9f, 0x63, 0x3c, 0x56, 0xc2);
    public const int SzReflexState = 12848, SzReflexReport = 152, SzReflexReport2 = 48, ReflexReportsOffset = 40, ReflexReports2Offset = 9776;

    public const int SzPreferences = 144, SzAdapterInfo = 56, SzViewport = 40, SzResource = 112, SzResourceTag = 64, SzConstants = 456,
        SzDLSSGOptions = 120, SzDLSSGState = 88, SzReflexOptions = 48;

    public static byte* Alloc(Guid type, ulong version, int size)
    {
        var p = (byte*)Marshal.AllocHGlobal(size);
        new Span<byte>(p, size).Clear();
        *(Guid*)(p + 8) = type;
        *(ulong*)(p + 24) = version;
        return p;
    }

    // ---- entry points
    public static IntPtr Interposer;
    public static delegate* unmanaged<byte*, ulong, int> slInit;
    public static delegate* unmanaged<int> slShutdown;
    public static delegate* unmanaged<uint, byte*, int> slIsFeatureSupported;
    public static delegate* unmanaged<uint, byte*, int> slIsFeatureLoaded;      // (feature, bool&)
    public static delegate* unmanaged<uint, byte, int> slSetFeatureLoaded;      // (feature, bool) - DLSS-G guide section 18
    public static delegate* unmanaged<IntPtr, IntPtr*, int> slGetNativeInterface;   // proxy -> AddRef'ed native interface
    public static delegate* unmanaged<IntPtr, int> slSetD3DDevice;
    public static delegate* unmanaged<IntPtr*, uint*, int> slGetNewFrameToken;
    public static delegate* unmanaged<byte*, IntPtr, byte*, int> slSetConstants;
    public static delegate* unmanaged<IntPtr, byte*, byte*, uint, IntPtr, int> slSetTagForFrame;
    public static delegate* unmanaged<uint, byte*, IntPtr*, int> slGetFeatureFunction;
    public static delegate* unmanaged<byte*, byte*, int> slDLSSGSetOptions;
    public static delegate* unmanaged<byte*, byte*, byte*, int> slDLSSGGetState;
    public static delegate* unmanaged<byte*, int> slReflexSetOptions;
    public static delegate* unmanaged<byte*, int> slReflexGetState;
    public static delegate* unmanaged<IntPtr, int> slReflexSleep;
    public static delegate* unmanaged<uint, IntPtr, int> slPCLSetMarker;
    public static delegate* unmanaged<uint, Guid*, IntPtr*, int> CreateDXGIFactory2;
    public static delegate* unmanaged<IntPtr, int, Guid*, IntPtr*, int> D3D12CreateDevice;

    private static readonly string[] Dlls = { "sl.interposer.dll", "sl.common.dll", "sl.dlss_g.dll", "sl.reflex.dll", "sl.pcl.dll", "nvngx_dlssg.dll" };

    /// <summary>Verify signatures, load sl.interposer and resolve the core API. Throws with a readable reason on failure.</summary>
    public static void Load(string dir)
    {
        foreach (var d in Dlls)
        {
            var path = Path.Combine(dir, d);
            if (!File.Exists(path)) throw new FileNotFoundException("Streamline file missing", path);
            int trust = Trust.Verify(path);
            if (trust != 0) throw new InvalidOperationException($"{d}: Authenticode signature not trusted (WinVerifyTrust 0x{trust:x8})");
            // a valid signature alone is not enough (DLSS-G checklist: validate NVIDIA's certificate): the signer must be NVIDIA
            var signer = Trust.Signer(path);
            if (!signer.Contains("O=NVIDIA Corporation", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{d}: signed by '{signer}', not by NVIDIA Corporation");
        }
        Interposer = Native.LoadLibraryW(Path.Combine(dir, "sl.interposer.dll"));
        if (Interposer == IntPtr.Zero) throw new InvalidOperationException("LoadLibrary(sl.interposer.dll) failed: " + Marshal.GetLastWin32Error());
        IntPtr F(string n) { var p = Native.GetProcAddress(Interposer, n); if (p == IntPtr.Zero) throw new EntryPointNotFoundException(n); return p; }
        slInit = (delegate* unmanaged<byte*, ulong, int>)F("slInit");
        slShutdown = (delegate* unmanaged<int>)F("slShutdown");
        slIsFeatureSupported = (delegate* unmanaged<uint, byte*, int>)F("slIsFeatureSupported");
        slIsFeatureLoaded = (delegate* unmanaged<uint, byte*, int>)F("slIsFeatureLoaded");
        slSetFeatureLoaded = (delegate* unmanaged<uint, byte, int>)F("slSetFeatureLoaded");
        slGetNativeInterface = (delegate* unmanaged<IntPtr, IntPtr*, int>)F("slGetNativeInterface");
        slSetD3DDevice = (delegate* unmanaged<IntPtr, int>)F("slSetD3DDevice");
        slGetNewFrameToken = (delegate* unmanaged<IntPtr*, uint*, int>)F("slGetNewFrameToken");
        slSetConstants = (delegate* unmanaged<byte*, IntPtr, byte*, int>)F("slSetConstants");
        slSetTagForFrame = (delegate* unmanaged<IntPtr, byte*, byte*, uint, IntPtr, int>)F("slSetTagForFrame");
        slGetFeatureFunction = (delegate* unmanaged<uint, byte*, IntPtr*, int>)F("slGetFeatureFunction");
        CreateDXGIFactory2 = (delegate* unmanaged<uint, Guid*, IntPtr*, int>)F("CreateDXGIFactory2");
        D3D12CreateDevice = (delegate* unmanaged<IntPtr, int, Guid*, IntPtr*, int>)F("D3D12CreateDevice");
    }

    /// <summary>Resolve feature functions (valid after slInit + device creation).</summary>
    public static void LoadFeatureFunctions()
    {
        slDLSSGSetOptions = (delegate* unmanaged<byte*, byte*, int>)FeatureFn(FeatureDLSS_G, "slDLSSGSetOptions");
        slDLSSGGetState = (delegate* unmanaged<byte*, byte*, byte*, int>)FeatureFn(FeatureDLSS_G, "slDLSSGGetState");
        slReflexSetOptions = (delegate* unmanaged<byte*, int>)FeatureFn(FeatureReflex, "slReflexSetOptions");
        slReflexSleep = (delegate* unmanaged<IntPtr, int>)FeatureFn(FeatureReflex, "slReflexSleep");
        slReflexGetState = (delegate* unmanaged<byte*, int>)FeatureFn(FeatureReflex, "slReflexGetState");
        slPCLSetMarker = (delegate* unmanaged<uint, IntPtr, int>)FeatureFn(FeaturePCL, "slPCLSetMarker");
    }

    private static IntPtr FeatureFn(uint feature, string name)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(name + "\0");
        IntPtr fn = IntPtr.Zero;
        int r;
        fixed (byte* p = bytes) r = slGetFeatureFunction(feature, p, &fn);
        if (r != 0 || fn == IntPtr.Zero) throw new InvalidOperationException($"slGetFeatureFunction({feature}, {name}) = {R(r)}");
        return fn;
    }
}

/// <summary>WinVerifyTrust (Authenticode) check of a file, no UI, whole-chain revocation check off (offline-safe).</summary>
internal static unsafe class Trust
{
    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, Guid* action, void* data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO { public uint cbStruct; public IntPtr pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData; public uint dwUIChoice; public uint fdwRevocationChecks;
        public uint dwUnionChoice; public IntPtr pFile; public uint dwStateAction; public IntPtr hWVTStateData; public IntPtr pwszURLReference;
        public uint dwProvFlags; public uint dwUIContext; public IntPtr pSignatureSettings;
    }

    /// <summary>Subject of the Authenticode signer certificate ("" if unsigned).</summary>
    public static string Signer(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057
            using var c = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return c.Subject ?? "";
        }
        catch { return ""; }
    }

    public static int Verify(string path)
    {
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var pPath = Marshal.StringToHGlobalUni(path);
        try
        {
            var fi = new WINTRUST_FILE_INFO { cbStruct = (uint)sizeof(WINTRUST_FILE_INFO), pcwszFilePath = pPath };
            var wd = new WINTRUST_DATA
            {
                cbStruct = (uint)sizeof(WINTRUST_DATA), dwUIChoice = 2 /*NONE*/, fdwRevocationChecks = 0 /*NONE*/, dwUnionChoice = 1 /*FILE*/,
                pFile = (IntPtr)(&fi), dwStateAction = 0, dwProvFlags = 0x80 /*CACHE_ONLY_URL_RETRIEVAL*/,
            };
            return WinVerifyTrust(new IntPtr(-1) /*INVALID_HANDLE_VALUE: no UI*/, &action, &wd);
        }
        finally { Marshal.FreeHGlobal(pPath); }
    }
}
