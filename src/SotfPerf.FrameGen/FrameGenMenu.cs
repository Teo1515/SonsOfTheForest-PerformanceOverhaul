using System.Text.RegularExpressions;
using HarmonyLib;
using Il2CppInterop.Runtime;
using RedLoader;
using Sons.Gui.Options;
using Sons.UiElements;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

namespace SotfPerf.FrameGen;

/// <summary>
/// Phase 5: native "FRAME GENERATION" row in the game's GRAPHICS options (main menu and pause menu).
/// The row is a clone of the game's own DLSS row (same prefab, fonts, sounds, navigation look), placed right under it.
/// Values: OFF (the game's own localized "off" text) / NVIDIA DLSS FRAME GENERATION. Unsupported technologies are not offered
/// (AMD FSR FG is not implemented; DLSS-G only on GeForce RTX 40/50 or when Streamline reports it as supported).
/// The choice is stored in &lt;Game&gt;\UserData\SotfPerfOverhaul.cfg (read by the RedLoader patcher at game start), never in the
/// game's own settings file.
///  - bridge running + OFF selected: DLSS-G is switched off AND unloaded immediately; the remaining D3D11->D3D12 bridge (the
///    original rendering path) is removed only at the next start -> the label says so.
///  - bridge not running + DLSS-G selected: takes effect at the next start -> the label says so.
///  - after an automatic fallback (crash sentinel) the label says so; selecting DLSS-G again re-arms it.
/// </summary>
internal static class FrameGenMenu
{
    public const string OptDlssg = "NVIDIA DLSS FRAME GENERATION";   // NVIDIA product name: not translated
    private static readonly HashSet<int> Injected = new();
    private static float _nextScan;
    // 0.5.1: event-driven. The game's graphics panel registers itself when it is shown (postfix on GraphicsOptionsGui.OnPostEnable);
    // the row is injected on the next frame(s). 0.5.0 searched the whole scene every second (FindObjectsOfType) - in the world
    // that cost ~80-100 ms of main-thread time once per second = the regular micro-stutter.
    private static bool _hooked;
    private static readonly List<(GraphicsOptionsGui gui, int tries)> PendingPanels = new();
    /// <summary>Test switch (developer machine, runtime\testkit\legacy_menu_scan): the 0.5.0 behaviour, for A/B captures.</summary>
#if SOTF_DEV
    internal static readonly bool LegacyScan = DevUiTest.Root != null && File.Exists(Path.Combine(DevUiTest.Root, "runtime", "testkit", "legacy_menu_scan"));
#else
    internal static readonly bool LegacyScan = false;
#endif

    public static void InstallHook(HarmonyLib.Harmony harmony)
    {
        try
        {
            var target = AccessTools.Method(typeof(GraphicsOptionsGui), nameof(GraphicsOptionsGui.OnPostEnable));
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(FrameGenMenu), nameof(OnPostEnablePostfix)));
            _hooked = true;
            RLog.Msg($"{FrameGenMod.Tag} menu: graphics panel hook installed (GraphicsOptionsGui.OnPostEnable){(LegacyScan ? "; LEGACY per-second scan also active (test switch)" : "")}");
        }
        catch (Exception e) { RLog.Error($"{FrameGenMod.Tag} menu: hook failed ({e.Message}) - fallback: search only while a menu is open"); }
    }

    private static void OnPostEnablePostfix(GraphicsOptionsGui __instance)
    {
        try
        {
            if (__instance == null || Injected.Contains(__instance.GetInstanceID())) return;
            foreach (var p in PendingPanels) if (p.gui != null && p.gui.Pointer == __instance.Pointer) return;
            PendingPanels.Add((__instance, 0));
        }
        catch { }
    }

    private static void ProcessPending()
    {
        for (int i = PendingPanels.Count - 1; i >= 0; i--)
        {
            var (gui, tries) = PendingPanels[i];
            try
            {
                if (gui == null || gui.WasCollected) { PendingPanels.RemoveAt(i); continue; }
                int id = gui.GetInstanceID();
                if (Injected.Contains(id)) { PendingPanels.RemoveAt(i); continue; }
                if (TryInject(gui)) { Injected.Add(id); PendingPanels.RemoveAt(i); }
                else if (tries >= 300) { PendingPanels.RemoveAt(i); RLog.Msg($"{FrameGenMod.Tag} menu: graphics panel '{gui.name}' not ready after 300 frames - skipped"); }
                else PendingPanels[i] = (gui, tries + 1);
            }
            catch (Exception e) { PendingPanels.RemoveAt(i); RLog.Error($"{FrameGenMod.Tag} menu inject: {e.Message}"); }
        }
    }
    internal static Action<bool> SetFgWanted;
    internal static Func<bool> BridgeActive, FgEnabled, AutoDisabled;
    internal static Action ResetHealth;
    internal static string StartupMode = "";
    private static bool _ru;

    private static string T(string en, string ru) => _ru ? ru : en;

    public static string CfgPath => Path.Combine(Path.GetDirectoryName(Application.dataPath)!, "UserData", "SotfPerfOverhaul.cfg");

    public static string ReadSetting()
    {
        try
        {
            if (!File.Exists(CfgPath)) return "Off";
            var m = Regex.Match(File.ReadAllText(CfgPath), "^\\s*frame_generation\\s*=\\s*\"?(\\w+)\"?", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "Off";
        }
        catch { return "Off"; }
    }

    public static void WriteSetting(string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CfgPath)!);
        File.WriteAllText(CfgPath,
            "[SotfPerfOverhaul]\n" +
            "# Frame Generation: \"Off\" or \"DLSSG\" (NVIDIA DLSS Frame Generation via Streamline). Set in-game: Options > Graphics > FRAME GENERATION.\n" +
            "# \"Off\" = the mod installs no graphics hooks at all at the next start (original rendering path).\n" +
            $"frame_generation = \"{value}\"\n");
    }

    /// <summary>Without the bridge we cannot ask Streamline; offer DLSS-G only on GPUs that support it (GeForce RTX 40/50 series).</summary>
    private static bool LikelyDlssgGpu()
    {
        try
        {
            return SystemInfo.graphicsDeviceVendorID == 0x10DE &&
                   Regex.IsMatch(SystemInfo.graphicsDeviceName ?? "", @"RTX\s*(40|50)\d\d|RTX\s*\d{4}\s*Ada|RTX\s*PRO\s*\d{4}", RegexOptions.IgnoreCase);
        }
        catch { return false; }
    }

    public static void Tick()
    {
        if (PendingPanels.Count > 0) ProcessPending();
        if (_hooked && !LegacyScan) return;   // normal case: nothing to do per frame
        // fallback (hook not installed) or legacy test switch: periodic scene-wide search
        if (Time.realtimeSinceStartup < _nextScan) return;
        _nextScan = Time.realtimeSinceStartup + (LegacyScan ? 1f : 2f);
        if (!LegacyScan && !Cursor.visible) return;   // fallback: only while a menu can be open
        try
        {
            foreach (var gui in UnityEngine.Object.FindObjectsOfType<GraphicsOptionsGui>())
            {
                if (gui == null || Injected.Contains(gui.GetInstanceID())) continue;
                if (TryInject(gui)) Injected.Add(gui.GetInstanceID());
            }
        }
        catch (Exception e) { RLog.Error($"{FrameGenMod.Tag} menu scan: {e.Message}"); _nextScan = Time.realtimeSinceStartup + 10f; }
    }

    private static bool TryInject(GraphicsOptionsGui gui)
    {
        var opts = gui._menuOptions;
        if (opts == null) return false;
        CustomMenuOptionGui dlss = null;
        for (int i = 0; i < opts.Count; i++)
        {
            var o = opts[i]?.TryCast<DlssOptionGui>();
            if (o != null) { dlss = o; break; }
        }
        var root = dlss?._optionGuiRoot;
        if (root == null) return false;

        // language: Cyrillic in the DLSS row (its values, e.g. "Качество") or anywhere in the graphics panel;
        // "off" wording: the game's own value from another row of this panel (e.g. anti-aliasing "Выкл.")
        string offText = null;
        try
        {
            var texts = new List<string>();
            var dlssLabel = dlss._label != null ? dlss._label.GetComponent<TMP_Text>() : null;
            if (dlssLabel != null) texts.Add(dlssLabel.text ?? "");
            foreach (var d in gui.GetComponentsInChildren<SonsDropdown>(true))
                for (int i = 0; i < d.options.Count; i++)
                {
                    var t = d.options[i].text ?? "";
                    texts.Add(t);
                    if (offText == null && Regex.IsMatch(t.Trim(), @"^(выкл|откл|off)\b", RegexOptions.IgnoreCase)) offText = t.Trim();
                }
            _ru = texts.Any(t => Regex.IsMatch(t, "[А-Яа-яЁё]"));
        }
        catch { }
        if (string.IsNullOrWhiteSpace(offText) || offText.Length > 24) offText = T("Off", "Выкл.");

        var clone = UnityEngine.Object.Instantiate(root, root.transform.parent);
        clone.name = "SotfPerfOverhaul_FrameGeneration";
        clone.transform.SetSiblingIndex(root.transform.GetSiblingIndex() + 1);
        // the clone must not be re-localised into "DLSS"
        foreach (var c in clone.GetComponentsInChildren<Component>(true))
        {
            var tn = c.GetIl2CppType().Name;
            if (tn is "LocalizeStringEvent" or "GameObjectLocalizer") UnityEngine.Object.Destroy(c);
        }
        // label: same relative path as the DLSS option's label
        var labelPath = RelPath(root.transform, dlss._label != null ? dlss._label.transform : null);
        var label = labelPath != null ? clone.transform.Find(labelPath)?.GetComponent<TMP_Text>() : clone.GetComponentInChildren<TMP_Text>(true);
        var dd = clone.GetComponentInChildren<SonsDropdown>(true);
        if (dd == null || label == null) { UnityEngine.Object.Destroy(clone); RLog.Msg($"{FrameGenMod.Tag} menu: DLSS row layout not recognised"); return true; }

        bool bridge = BridgeActive?.Invoke() == true, fg = FgEnabled?.Invoke() == true, auto = AutoDisabled?.Invoke() == true;
        string saved = ReadSetting();
        bool savedOn = saved.Equals("DLSSG", StringComparison.OrdinalIgnoreCase);
        // bridge running: Streamline knows (fg). Bridge not running (Off, or auto-disabled): GPU check.
        bool available = bridge ? fg : LikelyDlssgGpu();
        // order like the game's own on/off rows ("on" first, "off" last); the game's arrows: LEFT = next item, RIGHT = previous
        var items = new Il2CppSystem.Collections.Generic.List<string>();
        if (available) items.Add(OptDlssg);
        items.Add(offText);
        int onIndex = available ? 0 : -1, offIndex = available ? 1 : 0;
        dd.onValueChanged.RemoveAllListeners();
        dd.ClearOptions();
        dd.AddOptions(items);
        dd.SetValueWithoutNotify(savedOn && available ? onIndex : offIndex);
        dd.RefreshShownValue();
        dd.interactable = available;
        label.enableAutoSizing = true;   // longer status texts must fit the row (TMP shrinks the font only when needed)
        label.fontSizeMax = label.fontSize;
        label.fontSizeMin = Math.Max(8f, label.fontSize * 0.6f);
        label.text = LabelFor(savedOn, bridge, available, auto);
        // arrows: the cloned row keeps the game's own ◀ ▶ wiring and state logic (SonsDropdown) - nothing to do here
        dd.onValueChanged.AddListener(DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(idx =>
        {
            bool on = idx == onIndex;
            try
            {
                WriteSetting(on ? "DLSSG" : "Off");
                if (on && auto) { ResetHealth?.Invoke(); auto = false; }   // the user re-arms frame generation after a fallback
                if (FgEnabled?.Invoke() == true) SetFgWanted?.Invoke(on);
                label.text = LabelFor(on, BridgeActive?.Invoke() == true, true, auto);
                RLog.Msg($"{FrameGenMod.Tag} menu: FRAME GENERATION -> {(on ? "DLSSG" : "Off")} (saved to {CfgPath}); label '{label.text}'");
            }
            catch (Exception e) { RLog.Error($"{FrameGenMod.Tag} menu change: {e.Message}"); }
        })));
        RLog.Msg($"{FrameGenMod.Tag} menu: FRAME GENERATION row added to '{gui.name}' (saved={saved}, bridge={bridge}, dlssg={fg}, auto-disabled={auto}, available={available}, ru={_ru}, off='{offText}'); label '{label.text}'");
        return true;
    }

    private static string LabelFor(bool on, bool bridge, bool available, bool auto)
    {
        string title = T("FRAME GENERATION", "ГЕНЕРАЦИЯ КАДРОВ");
        if (!available) return title + T(" (N/A)", " (НЕДОСТУПНО)");
        if (on && auto) return title + T(" (OFF AFTER CRASHES)", " (ОТКЛ. ПОСЛЕ СБОЕВ)");
        if (on && !bridge) return title + T(" (AFTER RESTART)", " (ПОСЛЕ ПЕРЕЗАПУСКА)");                 // bridge is only created at game start
        if (!on && bridge) return title + T(" (FULLY OFF AFTER RESTART)", " (ПОЛНОСТЬЮ — ПОСЛЕ ПЕРЕЗАПУСКА)"); // DLSS-G already off+unloaded
        return title;
    }

    private static string RelPath(Transform root, Transform t)
    {
        if (t == null) return null;
        var parts = new List<string>();
        while (t != null && t != root) { parts.Insert(0, t.name); t = t.parent; }
        return t == root ? string.Join("/", parts) : null;
    }
}
