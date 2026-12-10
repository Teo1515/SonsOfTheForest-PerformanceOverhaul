using System.Runtime.InteropServices;

namespace SotfPerf.Preload;

/// <summary>Raw COM helpers + the IIDs / vtable slots we use (x64: one calling convention, `this` first).</summary>
internal static unsafe class Com
{
    public static IntPtr Fn(IntPtr obj, int slot) => (*(IntPtr**)obj)[slot];

    public static uint Release(IntPtr obj) => obj == IntPtr.Zero ? 0 : ((delegate* unmanaged<IntPtr, uint>)Fn(obj, 2))(obj);
    public static uint AddRef(IntPtr obj) => ((delegate* unmanaged<IntPtr, uint>)Fn(obj, 1))(obj);

    public static int QI(IntPtr obj, Guid iid, out IntPtr res)
    {
        IntPtr r = IntPtr.Zero;
        int hr = ((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Fn(obj, 0))(obj, &iid, &r);
        res = r;
        return hr;
    }

    public static void Check(int hr, string what)
    {
        if (hr < 0) throw new InvalidOperationException($"{what} failed: hr=0x{hr:x8}");
    }

    public static void SafeRelease(ref IntPtr p)
    {
        if (p != IntPtr.Zero) { Release(p); p = IntPtr.Zero; }
    }

    // ---- IIDs
    public static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    public static readonly Guid IID_IDXGIAdapter = new("2411e7e1-12ac-4ccf-bd14-9798e8534dc0");
    public static readonly Guid IID_IDXGIFactory4 = new("1bc6ea02-ef36-464f-bf0c-21ca39e5168a");
    public static readonly Guid IID_IDXGISwapChain3 = new("94d99bdb-f1f8-4ab0-b236-7da0170edab1");
    public static readonly Guid IID_ID3D12Device = new("189819f1-1db6-4b57-be54-1821339b85f7");
    public static readonly Guid IID_ID3D12CommandQueue = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
    public static readonly Guid IID_ID3D12CommandAllocator = new("6102dee4-af59-4b09-b999-b44d73f09b24");
    public static readonly Guid IID_ID3D12GraphicsCommandList = new("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");
    public static readonly Guid IID_ID3D12Resource = new("696442be-a72e-4059-bc79-5b5c98040fad");
    public static readonly Guid IID_ID3D12Fence = new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");
    public static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    public static readonly Guid IID_ID3D11Device1 = new("a04bfb29-08ef-43d6-a49c-a9bdbdcbe686");
    public static readonly Guid IID_ID3D11Device5 = new("8ffde202-a0e7-45df-9e01-e837801b5ea0");
    public static readonly Guid IID_ID3D11DeviceContext4 = new("917600da-f58c-4c33-98d8-3e15b390fa24");
    public static readonly Guid IID_ID3D11Fence = new("affde9d1-1df7-4bb7-8a34-0f46251dab80");

    // ---- vtable slots
    // IDXGIObject 3..6, IDXGIDevice
    public const int DXGIDevice_GetAdapter = 7;
    public const int DXGIAdapter_GetDesc = 8;
    // IDXGIFactory .. IDXGIFactory4
    public const int Factory_MakeWindowAssociation = 8, Factory_CreateSwapChain = 10, Factory2_CreateSwapChainForHwnd = 15, Factory4_EnumAdapterByLuid = 26;
    // IDXGISwapChain .. 3
    public const int SC_Present = 8, SC_GetBuffer = 9, SC_SetFullscreenState = 10, SC_GetFullscreenState = 11, SC_GetDesc = 12, SC_ResizeBuffers = 13,
        SC1_Present1 = 22, SC2_SetMaximumFrameLatency = 31, SC2_GetMaximumFrameLatency = 32, SC2_GetFrameLatencyWaitableObject = 33, SC3_GetCurrentBackBufferIndex = 36, SC3_ResizeBuffers1 = 39;
    // ID3D12Device
    public const int D12_CreateCommandQueue = 8, D12_CreateCommandAllocator = 9, D12_CreateCommandList = 12, D12_CreateCommittedResource = 27,
        D12_CreateSharedHandle = 31, D12_CreateFence = 36, D12_GetDeviceRemovedReason = 37;
    // ID3D12CommandQueue
    public const int Q_ExecuteCommandLists = 10, Q_Signal = 14, Q_Wait = 15;
    // ID3D12CommandAllocator / GraphicsCommandList
    public const int Alloc_Reset = 8, CL_Close = 9, CL_Reset = 10, CL_CopyResource = 17, CL_ResourceBarrier = 26;
    // ID3D12Fence
    public const int F_GetCompletedValue = 8, F_SetEventOnCompletion = 9;
    // ID3D11Device / 1 / 5
    public const int D11_CreateTexture2D = 5, D11_GetImmediateContext = 40, D11_1_OpenSharedResource1 = 48, D11_5_OpenSharedFence = 67;
    // ID3D11DeviceContext / 4
    public const int Ctx_Map = 14, Ctx_Unmap = 15, Ctx_CopySubresourceRegion = 46, Ctx_CopyResource = 47, Ctx_Flush = 111, Ctx4_Signal = 147, Ctx4_Wait = 148;

    [DllImport("kernel32")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32")] public static extern IntPtr CreateEventW(IntPtr attr, bool manual, bool initial, IntPtr name);
    [DllImport("kernel32")] public static extern uint WaitForSingleObject(IntPtr h, uint ms);
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D12_RESOURCE_BARRIER
{
    public int Type;          // 0 = transition
    public int Flags;
    public IntPtr pResource;
    public uint Subresource;  // 0xffffffff = all
    public int StateBefore;
    public int StateAfter;
    public int _pad;
}
