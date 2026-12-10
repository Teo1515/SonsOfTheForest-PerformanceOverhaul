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
/// Native rows in the game's GRAPHICS options (main menu and pause menu), clones of the game's own DLSS row (same prefab, fonts,
/// sounds, arrows), placed right under it:
///   ГЕНЕРАЦИЯ КАДРОВ / FRAME GENERATION:  NVIDIA DLSS FRAME GENERATION | AMD FSR FRAME GENERATION | Off (the game's own word)
///   МНОЖИТЕЛЬ ГЕНЕРАЦИИ / GENERATION MULTIPLIER:  x2 | x3 | x4 (| x5 | x6 | AUTO only when Streamline reports them)
/// Capabilities come from the patcher (Streamline / FSR API results of this or an earlier session, installed DLLs, HAGS) - a mode
/// this PC cannot run is shown with the reason and is NOT saved (no fake modes, no GPU spoofing).
/// The choice is stored in &lt;Game&gt;\UserData\SotfPerfOverhaul.cfg (read by the RedLoader patcher at game start), never in the
/// game's own settings file. One backend per game start: switching DLSS-G and FSR takes effect after a restart; turning the running
/// one off works at once (fully removed at the next start); the DLSS-G multiplier applies live.
/// </summary>
internal static class FrameGenMenu
{
    public const string OptDlssg = "NVIDIA DLSS FRAME GENERATION";   // product names: not translated
    public const string OptFsr = "AMD FSR FRAME GENERATION";
    private static readonly HashSet<int> Injected = new();
    private static float _nextScan;
    // 0.5.1: event-driven. The game's graphics panel registers itself when it is shown (postfix on GraphicsOptionsGui.OnPostEnable);
    // the rows are injected on the next frame(s). 0.5.0 searched the whole scene every second (FindObjectsOfType) - in the world
    // that cost ~80-100 ms of main-thread time once per second = the regular micro-stutter. Never bring that back.
    private static bool _hooked;
    private static readonly List<(GraphicsOptionsGui gui, int tries)> PendingPanels = new();
#if SOTF_DEV
    /// <summary>Developer builds only (test-runtime root\runtime\testkit\legacy_menu_scan): the 0.5.0 behaviour, for A/B captures.</summary>
    internal static readonly bool LegacyScan = DevUiTest.Root != null && File.Exists(Path.Combine(DevUiTest.Root, "runtime", "testkit", "legacy_menu_scan"));
#else
    internal static readonly bool LegacyScan = false;   // release builds: never the old per-second scan
#endif

    // ---- wired by FrameGenMod from SotfPerf.Preload.Api (reflection); all optional
    internal static Action<bool> SetFgWanted;
    internal static Func<bool> BridgeActive, FgEnabled, AutoDisabled, GenActive;
    internal static Action ResetHealth;
    internal static Action<int> SetMultiplier;
    internal static Func<string> Backend;            // off | bridge | dlssg | fsr (this session)
    internal static Func<int> DlssgMaxMultiplier, DlssgSupported, Hags, FsrMaxMultiplier;
    internal static Func<bool> DynamicMfg, StreamlineInstalled, FsrInstalled;
    internal static Func<uint> GpuVendorId;
    internal static Func<string> GpuName;
    internal static string StartupMode = "";
    private static bool _ru;

    private static string T(string en, string ru) => _ru ? ru : en;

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

    // ------------------------------------------------------------------ settings file
    public static string CfgPath => Path.Combine(Path.GetDirectoryName(Application.dataPath)!, "UserData", "SotfPerfOverhaul.cfg");

    private static string ReadKey(string key, string def)
    {
        try
        {
            if (!File.Exists(CfgPath)) return def;
            var m = Regex.Match(File.ReadAllText(CfgPath), "^\\s*" + key + "\\s*=\\s*\"?(\\w+)\"?", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : def;
        }
        catch { return def; }
    }

    /// <summary>"Off" | "DLSSG" | "FSR" (as written in the file).</summary>
    public static string ReadSetting() => ReadKey("frame_generation", "Off");

    /// <summary>2, 3, 4 ... or 0 = auto (dynamic MFG).</summary>
    public static int ReadMultiplier()
    {
        var v = ReadKey("frame_multiplier", "2");
        if (v.Equals("auto", StringComparison.OrdinalIgnoreCase)) return 0;
        return int.TryParse(v.TrimStart('x', 'X'), out var m) ? Math.Clamp(m, 2, 8) : 2;
    }

    public static void WriteSetting(string generation, int multiplier)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CfgPath)!);
        File.WriteAllText(CfgPath,
            "[SotfPerfOverhaul]\n" +
            "# Frame Generation: \"Off\", \"DLSSG\" (NVIDIA DLSS Frame Generation via Streamline) or \"FSR\" (AMD FSR Frame Generation).\n" +
            "# Set in-game: Options > Graphics > FRAME GENERATION. \"Off\" = no graphics hooks at all at the next start (original rendering path).\n" +
            $"frame_generation = \"{generation}\"\n" +
            "# Output multiplier: 2, 3, 4 ... or \"auto\". Only what the GPU officially supports is used (DLSS x3/x4: GeForce RTX 50).\n" +
            $"frame_multiplier = {(multiplier == 0 ? "\"auto\"" : multiplier.ToString())}\n");
    }

    // ------------------------------------------------------------------ capabilities -> availability + reason
    private static uint Vendor()
    {
        uint v = 0;
        try { v = GpuVendorId?.Invoke() ?? 0; } catch { }
        if (v == 0) try { v = (uint)SystemInfo.graphicsDeviceVendorID; } catch { }
        return v;
    }

    private static string Gpu()
    {
        string n = "";
        try { n = GpuName?.Invoke() ?? ""; } catch { }
        if (string.IsNullOrWhiteSpace(n)) try { n = SystemInfo.graphicsDeviceName ?? ""; } catch { }
        return n;
    }

    private static bool RtxFrameGenGpu() => Regex.IsMatch(Gpu(), @"RTX\s*(40|50)\d\d|RTX\s*\d{4}\s*Ada|RTX\s*PRO\s*\d{4}", RegexOptions.IgnoreCase);

    /// <summary>null = available, otherwise the reason (shown in the row label).</summary>
    private static string DlssReason()
    {
        if (Vendor() != 0x10DE) return T("NEEDS AN NVIDIA GEFORCE RTX 40/50", "НУЖНА NVIDIA GEFORCE RTX 40/50");
        if (StreamlineInstalled != null && !StreamlineInstalled()) return T("NVIDIA STREAMLINE NOT INSTALLED", "НЕ УСТАНОВЛЕН NVIDIA STREAMLINE");
        int sup = DlssgSupported?.Invoke() ?? -1;
        if (sup == 0) return T("NOT SUPPORTED BY THIS GPU/DRIVER", "НЕ ПОДДЕРЖИВАЕТСЯ ВИДЕОКАРТОЙ/ДРАЙВЕРОМ");
        if ((Hags?.Invoke() ?? -1) == 1) return T("TURN ON HARDWARE-ACCELERATED GPU SCHEDULING", "ВКЛЮЧИТЕ АППАРАТНОЕ ПЛАНИРОВАНИЕ GPU");
        if (sup != 1 && !RtxFrameGenGpu()) return T("NEEDS A GEFORCE RTX 40/50", "НУЖНА GEFORCE RTX 40/50");
        return null;
    }

    private static string FsrReason()
    {
        if (FsrInstalled != null && !FsrInstalled()) return T("AMD FSR LIBRARIES NOT INSTALLED", "НЕ УСТАНОВЛЕНЫ БИБЛИОТЕКИ AMD FSR");
        return null;
    }

    /// <summary>Highest multiplier the given backend officially supports on this PC; -1 = not verified yet.</summary>
    private static int MaxMultiplier(string gen) => gen switch
    {
        "DLSSG" => DlssgMaxMultiplier?.Invoke() ?? -1,
        "FSR" => FsrMaxMultiplier?.Invoke() ?? 2,
        _ => 0,
    };

    private static string MultiplierReason(string gen, int mult)
    {
        if (gen == "Off") return T("FRAME GENERATION IS OFF", "ГЕНЕРАЦИЯ КАДРОВ ВЫКЛЮЧЕНА");
        if (mult == 2) return null;
        if (gen == "FSR") return T("AMD FSR GENERATES ONE FRAME (x2)", "AMD FSR ГЕНЕРИРУЕТ 1 КАДР (×2)");
        if (mult == 0) return DynamicMfg?.Invoke() == true ? null : T("AUTO: GEFORCE RTX 50 ONLY", "АВТО — ТОЛЬКО GEFORCE RTX 50");
        int max = MaxMultiplier(gen);
        if (max < 0) return T("CHECKED AFTER A START WITH DLSS", "ПРОВЕРИТСЯ ПОСЛЕ ЗАПУСКА С DLSS");
        if (mult > max) return T($"x{mult}: GEFORCE RTX 50 ONLY (DLSS MFG)", $"×{mult} — ТОЛЬКО GEFORCE RTX 50 (DLSS MFG)");
        return null;
    }

    // ------------------------------------------------------------------ per frame (only while a graphics panel waits for its rows)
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

    private sealed class Row
    {
        public SonsDropdown Dd;
        public TMP_Text Label;
        public readonly List<string> Values = new();   // value behind each item ("DLSSG"/"FSR"/"Off" or "2"/"3"/... / "0" = auto)
        public string Gen = "Off";                     // multiplier row: generator it currently belongs to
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

        var labelPath = RelPath(root.transform, dlss._label != null ? dlss._label.transform : null);
        var gen = MakeRow(root, labelPath, "SotfPerfOverhaul_FrameGeneration", 1);
        var mul = gen != null ? MakeRow(root, labelPath, "SotfPerfOverhaul_FrameMultiplier", 2) : null;
        if (gen == null || mul == null) { RLog.Msg($"{FrameGenMod.Tag} menu: DLSS row layout not recognised"); return true; }

        string backend = Backend?.Invoke() ?? "off";
        bool auto = AutoDisabled?.Invoke() == true;
        string saved = Norm(ReadSetting());
        string dlssWhy = DlssReason(), fsrWhy = FsrReason();
        if ((saved == "DLSSG" && dlssWhy != null) || (saved == "FSR" && fsrWhy != null)) saved = "Off";   // a stale config never selects an impossible mode

        // ---- generator row: order like the game's own rows ("on" values first, "off" last; LEFT arrow = next item)
        var items = new Il2CppSystem.Collections.Generic.List<string>();
        gen.Values.Add("DLSSG"); items.Add(dlssWhy == null ? OptDlssg : OptDlssg + T(" (N/A)", " (НЕДОСТУПНО)"));
        gen.Values.Add("FSR"); items.Add(fsrWhy == null ? OptFsr : OptFsr + T(" (N/A)", " (НЕДОСТУПНО)"));
        gen.Values.Add("Off"); items.Add(offText);
        gen.Dd.onValueChanged.RemoveAllListeners();
        gen.Dd.ClearOptions();
        gen.Dd.AddOptions(items);
        gen.Dd.SetValueWithoutNotify(gen.Values.IndexOf(saved));
        gen.Dd.RefreshShownValue();
        gen.Label.text = GenLabel(saved, backend, auto, null);

        // ---- multiplier row (one listener; it reads the generator it belongs to from the row)
        FillMultiplier(mul, saved);
        mul.Dd.onValueChanged.AddListener(DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i => OnMultiplier(mul, i))));

        gen.Dd.onValueChanged.AddListener(DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(idx =>
        {
            try
            {
                string pick = idx >= 0 && idx < gen.Values.Count ? gen.Values[idx] : "Off";
                string why = pick == "DLSSG" ? DlssReason() : pick == "FSR" ? FsrReason() : null;
                if (why != null)
                {
                    gen.Label.text = GenLabel(pick, backend, auto, why);   // shown, not saved
                    RLog.Msg($"{FrameGenMod.Tag} menu: FRAME GENERATION -> {pick} refused: {why}");
                    return;
                }
                int mult = ReadMultiplier();
                if (MultiplierReason(pick, mult) != null) mult = 2;
                WriteSetting(pick, mult);
                if (pick != "Off" && auto) { ResetHealth?.Invoke(); auto = false; }   // the user re-arms frame generation after a fallback
                // live part: the running backend follows on/off; the other backend waits for the restart (never both at once)
                bool runningIsPick = (pick == "DLSSG" && backend == "dlssg") || (pick == "FSR" && backend == "fsr");
                if (GenActive?.Invoke() == true) SetFgWanted?.Invoke(runningIsPick);
                gen.Label.text = GenLabel(pick, backend, auto, null);
                FillMultiplier(mul, pick);
                RLog.Msg($"{FrameGenMod.Tag} menu: FRAME GENERATION -> {pick} x{mult} (saved to {CfgPath}); label '{gen.Label.text}'");
            }
            catch (Exception e) { RLog.Error($"{FrameGenMod.Tag} menu change: {e.Message}"); }
        })));

        RLog.Msg($"{FrameGenMod.Tag} menu: rows added to '{gui.name}' (saved={saved} x{ReadMultiplier()}, backend={backend}, auto-disabled={auto}, " +
                 $"DLSS {dlssWhy ?? "available"}, FSR {fsrWhy ?? "available"}, DLSS max x{MaxMultiplier("DLSSG")}, gpu '{Gpu()}', ru={_ru}, off='{offText}')");
        return true;
    }

    private static void FillMultiplier(Row mul, string forGen)
    {
        mul.Gen = forGen;
        var mi = new Il2CppSystem.Collections.Generic.List<string>();
        mul.Values.Clear();
        int max = MaxMultiplier(forGen);
        foreach (var m in new[] { 2, 3, 4, 5, 6 })
        {
            if (m >= 5 && max < m) continue;          // x5/x6 only exist on GPUs that report them
            mul.Values.Add(m.ToString());
            mi.Add("×" + m + (MultiplierReason(forGen, m) == null ? "" : T(" (N/A)", " (НЕДОСТУПНО)")));
        }
        if (forGen == "DLSSG" && DynamicMfg?.Invoke() == true) { mul.Values.Add("0"); mi.Add(T("AUTO (DYNAMIC)", "АВТО (ДИНАМИЧЕСКИЙ)")); }
        mul.Dd.ClearOptions();
        mul.Dd.AddOptions(mi);
        int cur = ReadMultiplier();
        if (MultiplierReason(forGen, cur) != null) cur = 2;
        int idx = mul.Values.IndexOf(cur.ToString());
        mul.Dd.SetValueWithoutNotify(idx < 0 ? 0 : idx);
        mul.Dd.RefreshShownValue();
        mul.Dd.interactable = forGen != "Off";
        mul.Label.text = MulLabel(forGen, null);
    }

    private static void OnMultiplier(Row mul, int idx)
    {
        try
        {
            string gen = mul.Gen;
            int m = idx >= 0 && idx < mul.Values.Count && int.TryParse(mul.Values[idx], out var v) ? v : 2;
            string why = MultiplierReason(gen, m);
            if (why != null)
            {
                mul.Label.text = MulLabel(gen, why);   // shown, not saved
                RLog.Msg($"{FrameGenMod.Tag} menu: MULTIPLIER -> x{m} refused: {why}");
                return;
            }
            WriteSetting(gen, m);
            SetMultiplier?.Invoke(m);                  // DLSS-G applies it live (clamped by Streamline's maximum)
            mul.Label.text = MulLabel(gen, null);
            RLog.Msg($"{FrameGenMod.Tag} menu: MULTIPLIER -> {(m == 0 ? "auto" : "x" + m)} for {gen} (saved)");
        }
        catch (Exception e) { RLog.Error($"{FrameGenMod.Tag} menu multiplier: {e.Message}"); }
    }

    private static string Norm(string v) => v.Equals("dlssg", StringComparison.OrdinalIgnoreCase) ? "DLSSG" : v.Equals("fsr", StringComparison.OrdinalIgnoreCase) ? "FSR" : "Off";

    private static Row MakeRow(GameObject root, string labelPath, string name, int offset)
    {
        var clone = UnityEngine.Object.Instantiate(root, root.transform.parent);
        clone.name = name;
        clone.transform.SetSiblingIndex(root.transform.GetSiblingIndex() + offset);
        // the clone must not be re-localised into "DLSS"
        foreach (var c in clone.GetComponentsInChildren<Component>(true))
        {
            var tn = c.GetIl2CppType().Name;
            if (tn is "LocalizeStringEvent" or "GameObjectLocalizer") UnityEngine.Object.Destroy(c);
        }
        var label = labelPath != null ? clone.transform.Find(labelPath)?.GetComponent<TMP_Text>() : clone.GetComponentInChildren<TMP_Text>(true);
        var dd = clone.GetComponentInChildren<SonsDropdown>(true);
        if (dd == null || label == null) { UnityEngine.Object.Destroy(clone); return null; }
        label.enableAutoSizing = true;   // longer status texts must fit the row (TMP shrinks the font only when needed)
        label.fontSizeMax = label.fontSize;
        label.fontSizeMin = Math.Max(8f, label.fontSize * 0.55f);
        dd.interactable = true;
        dd.onValueChanged.RemoveAllListeners();
        // arrows: the cloned row keeps the game's own arrow wiring and state logic (SonsDropdown) - nothing to do here
        return new Row { Dd = dd, Label = label };
    }

    private static string GenLabel(string gen, string backend, bool auto, string refused)
    {
        string title = T("FRAME GENERATION", "ГЕНЕРАЦИЯ КАДРОВ");
        if (refused != null) return $"{title} — {refused}";
        bool on = gen != "Off";
        string running = backend switch { "dlssg" => "DLSSG", "fsr" => "FSR", _ => "Off" };
        if (on && auto) return title + T(" (OFF AFTER CRASHES)", " (ОТКЛ. ПОСЛЕ СБОЕВ)");
        if (on && gen != running) return title + T(" (AFTER RESTART)", " (ПОСЛЕ ПЕРЕЗАПУСКА)");                      // one backend per game start
        if (!on && backend != "off") return title + T(" (FULLY OFF AFTER RESTART)", " (ПОЛНОСТЬЮ — ПОСЛЕ ПЕРЕЗАПУСКА)"); // generation already off
        return title;
    }

    private static string MulLabel(string gen, string refused)
    {
        string title = T("GENERATION MULTIPLIER", "МНОЖИТЕЛЬ ГЕНЕРАЦИИ");
        if (refused != null) return $"{title} — {refused}";
        if (gen == "Off") return title + T(" (FRAME GENERATION OFF)", " (ГЕНЕРАЦИЯ ВЫКЛ.)");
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
