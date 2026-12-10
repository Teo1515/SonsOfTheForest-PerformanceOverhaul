using System.Runtime.InteropServices;

namespace SotfPerf.Preload;

/// <summary>
/// Per-INSTANCE swapchain hooks: the hooked COM object gets a private copy of its vtable (pointer at offset 0 replaced);
/// DXGI's shared vtable, used by every other swapchain in the process, is never modified.
/// Why: patching the shared vtable chains our hooks with other hookers (overlays, driver layers). When such a hooker re-hooks
/// the shared slot after us (e.g. for a newly created swapchain), it saves OUR hook as its "original" while our saved original is
/// ITS hook -> endless Present recursion (crash 2026-12-09 01:59:18, 0xc00000fd stack overflow in nvwgf2umx.dll).
/// With private copies, other hookers only ever see DXGI's own table, and our copy calls whatever the object had before.
///  - KindUnity: Unity's (dummy-window) swapchain - Present/Present1 (the bridge), ResizeBuffers, fullscreen, latency waitable.
///  - KindDisplay: the native swapchain on the real window behind our D3D12 bridge - Present/Present1 only (frame counting).
/// </summary>
internal static unsafe class SwapHooks
{
    public const int KindUnity = 1, KindDisplay = 2;
    private const int Entries = 41;   // IDXGISwapChain4: IUnknown 3 + IDXGIObject 4 + DeviceSubObject 1 + SwapChain 10 + 1: 11 + 2: 7 + 3: 4 + 4: 1

    private sealed class Inst { public IntPtr Obj; public IntPtr* Orig; public IntPtr* Copy; public int Kind; }
    private static volatile Inst[] _all = Array.Empty<Inst>();
    private static readonly object WriteLock = new();

    public static void Hook(IntPtr obj, int kind)
    {
        if (obj == IntPtr.Zero) return;
        lock (WriteLock)
        {
            var cur = *(IntPtr**)obj;
            foreach (var e in _all) if (e.Obj == obj && e.Copy == cur) return;   // already hooked
            var copy = (IntPtr*)NativeMemory.Alloc((nuint)(Entries * sizeof(IntPtr)));   // never freed: the object may outlive us
            for (int i = 0; i < Entries; i++) copy[i] = cur[i];
            copy[Com.SC_Present] = (IntPtr)(delegate* unmanaged<IntPtr, uint, uint, int>)&PreloadPatcher.PresentHook;
            copy[Com.SC1_Present1] = (IntPtr)(delegate* unmanaged<IntPtr, uint, uint, IntPtr, int>)&PreloadPatcher.Present1Hook;
            if (kind == KindUnity)
            {
                copy[Com.SC_ResizeBuffers] = (IntPtr)(delegate* unmanaged<IntPtr, uint, uint, uint, int, uint, int>)&PreloadPatcher.ResizeBuffersHook;
                copy[Com.SC_SetFullscreenState] = (IntPtr)(delegate* unmanaged<IntPtr, int, IntPtr, int>)&PreloadPatcher.SetFullscreenStateHook;
                copy[Com.SC_GetFullscreenState] = (IntPtr)(delegate* unmanaged<IntPtr, int*, IntPtr*, int>)&PreloadPatcher.GetFullscreenStateHook;
                copy[Com.SC2_GetFrameLatencyWaitableObject] = (IntPtr)(delegate* unmanaged<IntPtr, IntPtr>)&PreloadPatcher.GetWaitableHook;
                copy[Com.SC2_SetMaximumFrameLatency] = (IntPtr)(delegate* unmanaged<IntPtr, uint, int>)&PreloadPatcher.SetMaxLatencyHook;
                copy[Com.SC3_ResizeBuffers1] = (IntPtr)(delegate* unmanaged<IntPtr, uint, uint, uint, int, uint, uint*, IntPtr*, int>)&ResizeBuffers1Hook;
            }
            var list = new List<Inst>(_all.Where(x => x.Obj != obj)) { new Inst { Obj = obj, Orig = cur, Copy = copy, Kind = kind } };
            _all = list.ToArray();
            *(IntPtr**)obj = copy;   // aligned pointer store: atomic on x64
            Native.Log($"swapchain 0x{obj.ToInt64():x} hooked per instance ({(kind == KindUnity ? "Unity" : "display")}); its Present was in {Native.ModuleOfAddress(cur[Com.SC_Present])}");
        }
    }

    /// <summary>Give the object its original vtable back (before it is released / resized by its owner).</summary>
    public static void Unhook(IntPtr obj)
    {
        if (obj == IntPtr.Zero) return;
        lock (WriteLock)
        {
            foreach (var e in _all)
            {
                if (e.Obj != obj) continue;
                if (*(IntPtr**)obj == e.Copy) *(IntPtr**)obj = e.Orig;
                _all = _all.Where(x => x != e).ToArray();
                Native.Log($"swapchain 0x{obj.ToInt64():x} unhooked (original vtable restored)");
                return;
            }
        }
    }

    /// <summary>Original method of a hooked object (never one of our hooks -> no call cycles).</summary>
    public static IntPtr Orig(IntPtr obj, int slot)
    {
        var a = _all;
        for (int i = 0; i < a.Length; i++) if (a[i].Obj == obj) return a[i].Orig[slot];
        var cur = *(IntPtr**)obj;   // e.g. another interface pointer of the same object: find our copy by vtable
        for (int i = 0; i < a.Length; i++) if (a[i].Copy == cur) return a[i].Orig[slot];
        return cur[slot];
    }

    private static int _rb1Logged;

    [UnmanagedCallersOnly]
    private static int ResizeBuffers1Hook(IntPtr sc, uint count, uint w, uint h, int fmt, uint flags, uint* nodeMask, IntPtr* queues)
    {
        if (_rb1Logged++ < 5) Native.Log($"ResizeBuffers1({count}, {w}x{h}, fmt={fmt}) on Unity swapchain -> forwarded (bridge resize not applied)");
        return ((delegate* unmanaged<IntPtr, uint, uint, uint, int, uint, uint*, IntPtr*, int>)Orig(sc, Com.SC3_ResizeBuffers1))(sc, count, w, h, fmt, flags, nodeMask, queues);
    }
}
