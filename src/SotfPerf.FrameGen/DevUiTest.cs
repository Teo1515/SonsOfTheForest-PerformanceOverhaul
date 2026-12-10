#if SOTF_DEV
using RedLoader;
using Sons.Gameplay.GameSetup;
using Sons.Gui;
using Sons.Gui.Options;
using Sons.Save;
using Sons.UiElements;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SotfPerf.FrameGen;

/// <summary>
/// DEV ONLY self-test driver - compiled only into developer builds (-p:SotfDev=1), never into releases. Active only when the developer's
/// test runner wrote "_Redloader\Patchers\SotfPerfOverhaul.devroot" (the test-runtime root); commands in &lt;root&gt;\runtime\ui\request.txt,
/// one per line, executed one per second:
///   options        - click the main-menu / pause-menu OPTIONS button
///   graphics       - open the GRAPHICS tab
///   fg_on / fg_off - set the FRAME GENERATION row (same path as a mouse selection)
///   esc            - close the options (back button)
///   load &lt;id&gt;      - load single-player save slot &lt;id&gt; (same call as SonsSdk's --savegame; used only with an isolated test copy)
///   waitworld N / waittitle N / sleep N - block the queue until in world / back on the title screen / N seconds
///   totitle        - quit to the title screen without saving (PauseMenu.QuitToTitleSkipConfirm)
///   quit           - Application.Quit (clean exit: OnApplicationQuit runs, crash sentinel marker removed)
///   res W H M      - Screen.SetResolution(W, H, FullScreenMode M)   fsmode M - Screen.fullScreenMode = M
///   dlss I         - set the game's own DLSS row (options + graphics must be open)   dlssinfo - list its values
///   dump / bench N label / shot name / state - bridge buffer dump, frame capture, game-only screenshot, screen state
/// Results are logged to the RedLoader log with the tag [SotfPerf.FG] ui.
/// </summary>
internal static class DevUiTest
{
    public static readonly string Root = ReadDevRoot();
    public static readonly string Dir = Root == null ? null : Path.Combine(Root, "runtime", "ui");
    // developer test runs only; idle while the separate test kit (SotfPerfOverhaul.TestKit) drives the game
    public static readonly bool Enabled = Dir != null && Directory.Exists(Dir) && !File.Exists(Path.Combine(Root, "runtime", "testkit", "active"));

    private static string ReadDevRoot()
    {
        try
        {
            var f = Path.Combine(Path.GetDirectoryName(Application.dataPath)!, "_Redloader", "Patchers", "SotfPerfOverhaul.devroot");
            if (!File.Exists(f)) return null;
            var root = File.ReadAllText(f).Trim();
            return root.Length > 0 && Directory.Exists(Path.Combine(root, "runtime")) ? root : null;
        }
        catch { return null; }
    }
    private static readonly string Req = Dir == null ? null : Path.Combine(Dir, "request.txt");
    private static readonly Queue<string> Pending = new();
    private static float _next;
    internal static float SpinDeg, SpinUntil;
    private static float _spinAcc;
    internal static void SpinTick() { }
    /// <summary>beginCameraRendering of the world camera: add the accumulated yaw (the look controller resets the camera every
    /// frame, so the offset grows by SpinDeg per frame = a steady camera turn as HDRP sees it).</summary>
    internal static void SpinBeforeRender(Camera cam)
    {
        if (SpinDeg == 0f) { _spinAcc = 0f; return; }
        if (Time.realtimeSinceStartup > SpinUntil) { SpinDeg = 0f; _spinAcc = 0f; return; }
        if (cam == null || cam != FrameGenMod.WorldCam) return;
        _spinAcc += SpinDeg;
        cam.transform.rotation = Quaternion.AngleAxis(_spinAcc, Vector3.up) * cam.transform.rotation;
    }
    private static Func<bool> _waitCond;
    private static float _waitStart, _waitDeadline;
    private static string _waitName;

    public static void Tick()
    {
        if (Time.realtimeSinceStartup < _next) return;
        _next = Time.realtimeSinceStartup + 1f;
        try
        {
            if (_waitCond != null)
            {
                float now = Time.realtimeSinceStartup;
                bool ok = false;
                try { ok = _waitCond(); } catch { }
                if (ok) RLog.Msg($"{FrameGenMod.Tag} ui: {_waitName} -> OK after {now - _waitStart:F0} s");
                else if (now >= _waitDeadline) RLog.Msg($"{FrameGenMod.Tag} ui: {_waitName} -> {(_waitName.StartsWith("sleep") ? "done" : "TIMEOUT")} after {now - _waitStart:F0} s");
                else return;
                _waitCond = null;
                return;
            }
            if (Pending.Count == 0)
            {
                if (!File.Exists(Req)) return;
                foreach (var l in File.ReadAllLines(Req)) if (!string.IsNullOrWhiteSpace(l)) Pending.Enqueue(l.Trim());
                File.Move(Req, Path.Combine(Dir, $"request.taken_{DateTime.Now:HHmmss}.txt"), true);
                return;
            }
            var cmd = Pending.Dequeue();
            RLog.Msg($"{FrameGenMod.Tag} ui: {cmd} -> {Run(cmd)}");
        }
        catch (Exception e) { RLog.Error($"{FrameGenMod.Tag} ui: {e.Message}"); }
    }

    private static string Wait(string name, float seconds, Func<bool> cond)
    {
        _waitName = name; _waitStart = Time.realtimeSinceStartup; _waitDeadline = _waitStart + seconds; _waitCond = cond;
        return "waiting";
    }

    private static string State() =>
        $"screen {Screen.width}x{Screen.height} mode={Screen.fullScreenMode} display={Screen.currentResolution.width}x{Screen.currentResolution.height}, " +
        $"cam={(FrameGenMod.MainCam != null ? FrameGenMod.MainCam.name + " " + FrameGenMod.MainCam.pixelWidth + "x" + FrameGenMod.MainCam.pixelHeight : "none")}, inWorld={FrameGenMod.InWorld}, " +
        $"vsync={QualitySettings.vSyncCount} targetFps={Application.targetFrameRate}, focused={Application.isFocused}";

    private static SonsDropdown DlssDropdown()
    {
        foreach (var gui in UnityEngine.Object.FindObjectsOfType<GraphicsOptionsGui>())
        {
            var opts = gui._menuOptions;
            if (opts == null) continue;
            for (int i = 0; i < opts.Count; i++)
            {
                var o = opts[i]?.TryCast<DlssOptionGui>();
                var root = o?._optionGuiRoot;
                var dd = root != null ? root.GetComponentInChildren<SonsDropdown>(true) : null;
                if (dd != null) return dd;
            }
        }
        return null;
    }

    private static string Run(string line)
    {
        var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string cmd = a[0];
        float Arg(int i, float def) => a.Length > i && float.TryParse(a[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : def;
        switch (cmd)
        {
            case "load":
                {
                    int id = a.Length > 1 && int.TryParse(a[1], out var sid) ? sid : -1;   // not via float: 999000001 would round to 999000000
                    var all = Resources.FindObjectsOfTypeAll<LoadMenu>().Where(x => x != null).ToList();
                    // after "quit to title" the panel can be a re-created instance: prefer the live (scene) one with the expected name
                    var lm = all.Where(x => x.gameObject.scene.IsValid()).FirstOrDefault(x => x.name.StartsWith("SinglePlayerLoadPanel"))
                             ?? all.FirstOrDefault(x => x.name.StartsWith("SinglePlayerLoadPanel"))
                             ?? all.FirstOrDefault(x => x.name.Contains("SinglePlayer"));
                    if (lm == null) return "SinglePlayerLoadPanel not found; LoadMenus: " + string.Join(", ", all.Select(x => x.name + (x.gameObject.scene.IsValid() ? "" : "(asset)")));
                    var data = SaveGameManager.GetData<GameStateData>((SaveGameType)0, id);
                    if (data == null) return $"no GameStateData for slot {id}";
                    lm.LoadSlotActivated(id, data);
                    return $"loading slot {id}";
                }
            case "waitworld":
                return Wait(line, Arg(1, 180), () => FrameGenMod.InWorld);
            case "waittitle":
                return Wait(line, Arg(1, 120), () => !FrameGenMod.InWorld);
            case "sleep":
                return Wait(line, Arg(1, 5), () => false);
            case "totitle":
                PauseMenu.QuitToTitleSkipConfirm();
                return "QuitToTitleSkipConfirm called";
            case "quit":
                RLog.Msg($"{FrameGenMod.Tag} ui: quit -> Application.Quit()");
                Application.Quit();
                return "Application.Quit called";
            case "res":
                Screen.SetResolution((int)Arg(1, 2560), (int)Arg(2, 1440), (FullScreenMode)(int)Arg(3, (int)Screen.fullScreenMode));
                return "SetResolution requested; before: " + State();
            case "fsmode":
                Screen.fullScreenMode = (FullScreenMode)(int)Arg(1, 1);
                return "fullScreenMode requested; before: " + State();
            case "state":
                return State();
            case "dlssinfo":
                {
                    var dd = DlssDropdown();
                    return dd == null ? "DLSS row not found (open options+graphics)" : $"value={dd.value} options=[{string.Join(" | ", Enumerable.Range(0, dd.options.Count).Select(i => dd.options[i].text))}]";
                }
            case "dlss":
                {
                    var dd = DlssDropdown();
                    if (dd == null) return "DLSS row not found (open options+graphics)";
                    int v = Math.Clamp((int)Arg(1, 0), 0, dd.options.Count - 1);
                    dd.value = v;
                    return $"DLSS -> {v} ({dd.options[v].text})";
                }
            case "dump":
                File.WriteAllText(Path.Combine(Root, "runtime", "bridge", "dump.request"), "1");
                return "dump requested";
            case "bench":
                Directory.CreateDirectory(Path.Combine(Root, "runtime", "bench"));
                File.WriteAllText(Path.Combine(Root, "runtime", "bench", "request.json"), $"{{\"seconds\": {(int)Arg(1, 10)}, \"label\": \"{(a.Length > 2 ? a[2] : "ui")}\"}}");
                return "frame capture requested";
            case "probe":   // engine-side uncapped 12 s measurement by the read-only probe mod (works in every mode, also Off)
                Directory.CreateDirectory(Path.Combine(Root, "runtime", "probe"));
                File.WriteAllText(Path.Combine(Root, "runtime", "probe", "request.json"), $"{{\"label\": \"bench_{(a.Length > 1 ? a[1] : "ui")}\"}}");
                return "probe bench requested";
            case "fgapi":   // DLSS-G on/off through the same API the menu uses (works in the world without opening the pause menu)
                if (FrameGenMenu.FgEnabled?.Invoke() != true) return "DLSS-G not enabled in this session";
                FrameGenMenu.SetFgWanted?.Invoke(a.Length > 1 && a[1] == "on");
                return "SetFgWanted(" + (a.Length > 1 && a[1] == "on") + ")";
            case "optinfo":
            case "opt":
                {
                    if (a.Length < 2) return "usage: opt <label part> <index>";
                    string part = a[1].Replace('_', ' ');
                    foreach (var gui in UnityEngine.Object.FindObjectsOfType<GraphicsOptionsGui>())
                    {
                        var opts = gui._menuOptions;
                        if (opts == null) continue;
                        var rows = new List<string>();
                        for (int i = 0; i < opts.Count; i++)
                        {
                            var o = opts[i]?.TryCast<CustomMenuOptionGui>();
                            var lbl = o?._label != null ? o._label.GetComponent<TMP_Text>()?.text ?? "" : "";
                            var root = o?._optionGuiRoot;
                            var dd = root != null ? root.GetComponentInChildren<SonsDropdown>(true) : null;
                            rows.Add(lbl);
                            if (dd == null || lbl.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            var vals = string.Join(" | ", Enumerable.Range(0, dd.options.Count).Select(k => dd.options[k].text));
                            if (cmd == "optinfo" || a.Length < 3) return $"'{lbl}' value={dd.value} [{vals}]";
                            int v = Math.Clamp((int)Arg(2, 0), 0, dd.options.Count - 1);
                            dd.value = v;
                            return $"'{lbl}' -> {v} ({dd.options[v].text}) [{vals}]";
                        }
                        return $"row '{part}' not found; rows: {string.Join(" / ", rows)}";
                    }
                    return "graphics options not open";
                }
            case "arrows":
            case "clickarrow":
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var gui in UnityEngine.Object.FindObjectsOfType<GraphicsOptionsGui>())
                    {
                        Transform ours = FindRow(gui.transform);
                        var rows = new List<Transform>();
                        if (ours != null) rows.Add(ours);
                        var opts = gui._menuOptions;
                        for (int i = 0; opts != null && i < opts.Count; i++)
                        {
                            var d = opts[i]?.TryCast<DlssOptionGui>();
                            if (d?._optionGuiRoot != null) rows.Add(d._optionGuiRoot.transform);
                        }
                        foreach (var row in rows)
                        {
                            var dd = row.GetComponentInChildren<SonsDropdown>(true);
                            var btns = row.GetComponentsInChildren<Button>(true).Where(b => b.name.Contains("Left") || b.name.Contains("Right"))
                                          .OrderBy(b => b.transform.position.x).ToList();
                            sb.Append($"\n  row {row.name}: value={dd?.value}/{dd?.options.Count} " + string.Join(", ", btns.Select(b =>
                                $"{b.name}@x={b.transform.position.x:F0} interactable={b.interactable} onClick={b.onClick.GetPersistentEventCount()}")));
                            if (cmd == "clickarrow" && row == ours && btns.Count >= 2)
                            {
                                var b = a.Length > 1 && a[1] == "R" ? btns[btns.Count - 1] : btns[0];
                                int before = dd != null ? dd.value : -1;
                                b.onClick.Invoke();
                                sb.Append($"\n  clicked {b.name} (visually {(b == btns[0] ? "left" : "right")}): value {before} -> {dd?.value}");
                            }
                        }
                    }
                    return sb.Length > 0 ? sb.ToString() : "graphics options not open";
                }
            case "cams":
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var c in Camera.allCameras)
                    {
                        if (c == null) continue;
                        var hd = c.GetComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData>();
                        sb.Append($"\n  '{c.name}' depth={c.depth} enabled={c.isActiveAndEnabled} type={c.cameraType} target={(c.targetTexture != null ? c.targetTexture.name : "screen")} " +
                                  $"fov={c.fieldOfView:F1} near={c.nearClipPlane} far={c.farClipPlane} rect={c.pixelRect} mask=0x{c.cullingMask:x} " +
                                  $"clear={(hd != null ? hd.clearColorMode.ToString() : "-")} clearDepth={(hd != null ? hd.clearDepth.ToString() : "-")} volMask=0x{(hd != null ? hd.volumeLayerMask.value : 0):x} " +
                                  $"pos={c.transform.position} parent={(c.transform.parent != null ? c.transform.parent.name : "-")} executed={CapturePass.ExecCount(c.name)}");
                    }
                    return sb.ToString();
                }
            case "spin":
                SpinDeg = Arg(1, 0.5f); SpinUntil = Time.realtimeSinceStartup + Arg(2, 3f);
                return $"spinning world camera {SpinDeg} deg/frame for {Arg(2, 3f)} s";
            case "passes":
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var v in UnityEngine.Object.FindObjectsOfType<UnityEngine.Rendering.HighDefinition.CustomPassVolume>())
                    {
                        sb.Append($"\n  volume '{v.gameObject.name}' global={v.isGlobal} point={v.injectionPoint} prio={v.priority} target={(v.useTargetCamera ? (v.targetCamera != null ? v.targetCamera.name : "null") : "-")} layer={v.gameObject.layer} enabled={v.isActiveAndEnabled}:");
                        var ps = v.customPasses;
                        for (int i = 0; ps != null && i < ps.Count; i++)
                        {
                            var cp = ps[i];
                            sb.Append($"\n     pass '{cp.name}' type={cp.GetIl2CppType().Name} enabled={cp.enabled} clear={cp.clearFlags} color={cp.targetColorBuffer} depth={cp.targetDepthBuffer}");
                        }
                    }
                    return sb.Length > 0 ? sb.ToString() : "no custom pass volumes";
                }
            case "inject":
                {
                    if (a.Length < 2 || !Enum.TryParse<UnityEngine.Rendering.HighDefinition.CustomPassInjectionPoint>(a[1], out var ip)) return "usage: inject BeforeRendering|AfterOpaqueDepthAndNormal|AfterOpaqueColor|BeforePreRefraction|BeforeTransparent|BeforePostProcess";
                    FrameGenMod.WorldInjection = ip;
                    if (FrameGenMod.WorldVolume != null) FrameGenMod.WorldVolume.injectionPoint = ip;
                    return "world capture injection point -> " + ip;
                }
            case "shot":
                {
                    var file = Path.Combine(Dir, (a.Length > 1 ? a[1] : "shot_" + DateTime.Now.ToString("HHmmss")) + ".png");
                    ScreenCapture.CaptureScreenshot(file);
                    return "game screenshot -> " + file;
                }
            case "options":
                foreach (var b in UnityEngine.Object.FindObjectsOfType<Button>())
                {
                    if (!b.isActiveAndEnabled) continue;
                    var n = b.gameObject.name.ToUpperInvariant();
                    var texts = string.Join("|", b.GetComponentsInChildren<TMP_Text>(true).Select(x => x.text?.Trim().ToUpperInvariant() ?? ""));
                    if (n.Contains("SETTINGS") || n.Contains("OPTIONS") || texts.Contains("НАСТРОЙКИ") || texts.Contains("OPTIONS"))
                    { b.onClick.Invoke(); return $"clicked '{b.gameObject.name}'"; }
                }
                return "options button not found";
            case "graphics":
                {
                    var all = Resources.FindObjectsOfTypeAll<GraphicsOptionsGui>();
                    var info = string.Join("; ", all.Select(g => $"{g.name} active={g.gameObject.activeInHierarchy} btn={(g._groupButton != null ? g._groupButton.name + "/" + g._groupButton.gameObject.activeInHierarchy : "null")}"));
                    foreach (var g in all)
                        if (g._groupButton != null && g._groupButton.gameObject.activeInHierarchy) { g._groupButton.onClick.Invoke(); return "clicked graphics tab; " + info; }
                    foreach (var g in all)
                        if (g.transform.root.gameObject.activeInHierarchy) { g.SetActive(true); return "SetActive(true) on " + g.name + "; " + info; }
                    return "graphics tab not found; " + info;
                }
            case "wait":
                return "ok";
            case "dumprow":   // our cloned row vs the original DLSS row: selectables and their persistent listeners
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var sel in UnityEngine.Object.FindObjectsOfType<Selectable>())
                    {
                        Transform t = sel.transform; string rowName = null;
                        for (var x = t; x != null; x = x.parent) if (x.name == "SotfPerfOverhaul_FrameGeneration" || x.name.Contains("Dlss") || x.name.Contains("DLSS")) { rowName = x.name; break; }
                        if (rowName == null) continue;
                        var comps = string.Join(",", sel.GetComponents<Component>().Select(c => c.GetIl2CppType().Name));
                        string pl = "";
                        var b = sel.TryCast<Button>();
                        if (b != null) { int n = b.onClick.GetPersistentEventCount(); pl = $" onClick persistent={n}" + string.Concat(Enumerable.Range(0, n).Select(i => $" [{b.onClick.GetPersistentTarget(i)?.name}.{b.onClick.GetPersistentMethodName(i)}]")); }
                        sb.Append($"\n  row={rowName} obj={sel.name} [{comps}] interactable={sel.interactable}{pl}");
                    }
                    return sb.ToString();
                }
            case "showfg":   // scroll the options list so that the FRAME GENERATION row is in the middle of the view
                foreach (var sr in UnityEngine.Object.FindObjectsOfType<ScrollRect>())
                {
                    var row = sr.content != null ? FindRow(sr.content) : null;
                    if (row == null) continue;
                    Canvas.ForceUpdateCanvases();
                    float contentH = sr.content.rect.height, viewH = sr.viewport != null ? sr.viewport.rect.height : ((RectTransform)sr.transform).rect.height;
                    float rowY = -sr.content.InverseTransformPoint(row.position).y;   // distance from content top
                    float pos = contentH > viewH ? 1f - Mathf.Clamp01((rowY - viewH * 0.5f) / (contentH - viewH)) : 1f;
                    sr.verticalNormalizedPosition = pos;
                    return $"scrolled to {pos:F2} (rowY={rowY:F0}, content={contentH:F0}, view={viewH:F0})";
                }
                return "row/scroll not found";
            case "fg_on":
            case "fg_off":
                foreach (var dd in UnityEngine.Object.FindObjectsOfType<SonsDropdown>())
                    if (dd.transform.GetComponentInParent<Transform>() != null && IsOurRow(dd.transform))
                    {
                        int want = -1;   // by text: order is [NVIDIA DLSS FRAME GENERATION, Выкл.]
                        for (int k = 0; k < dd.options.Count; k++) if ((dd.options[k].text == FrameGenMenu.OptDlssg) == (cmd == "fg_on")) { want = k; break; }
                        if (want < 0) return "option not available";
                        dd.value = want;
                        return $"value={dd.value} ({dd.options[dd.value].text})";
                    }
                return "FRAME GENERATION row not found";
            case "mul":   // mul N - select "xN" in the MULTIPLIER row (same path as a mouse selection); returns the row's texts
            case "gen":   // gen dlss|fsr|off - select a value in the FRAME GENERATION row by its value text
                {
                    string rowName = cmd == "mul" ? "SotfPerfOverhaul_FrameMultiplier" : "SotfPerfOverhaul_FrameGeneration";
                    string arg = a.Length > 1 ? a[1].ToLowerInvariant() : "";
                    foreach (var dd in UnityEngine.Object.FindObjectsOfType<SonsDropdown>())
                    {
                        bool ours = false;
                        for (var t = dd.transform; t != null; t = t.parent) if (t.name == rowName) { ours = true; break; }
                        if (!ours) continue;
                        int want = -1;
                        for (int k = 0; k < dd.options.Count && want < 0; k++)
                        {
                            var txt = dd.options[k].text ?? "";
                            bool hit = cmd == "mul" ? txt.StartsWith("×" + arg)
                                : arg == "dlss" ? txt.StartsWith(FrameGenMenu.OptDlssg) : arg == "fsr" ? txt.StartsWith(FrameGenMenu.OptFsr)
                                : !txt.StartsWith(FrameGenMenu.OptDlssg) && !txt.StartsWith(FrameGenMenu.OptFsr);
                            if (hit) want = k;
                        }
                        if (want < 0) return $"value '{arg}' not in [{string.Join(" | ", Enumerable.Range(0, dd.options.Count).Select(k => dd.options[k].text))}]";
                        dd.value = want;
                        var row = dd.transform; while (row != null && row.name != rowName) row = row.parent;
                        var texts = row != null ? string.Join(" | ", row.GetComponentsInChildren<TMP_Text>(true).Select(x => x.text)) : "";
                        return $"value={dd.value} ({dd.options[dd.value].text}); row texts: {texts}";
                    }
                    return rowName + " not found";
                }
            case "dumpui":
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var t in UnityEngine.Object.FindObjectsOfType<TMP_Text>())
                    {
                        var s = t.text?.Trim().ToUpperInvariant() ?? "";
                        if (!(s.Contains("НАСТРОЙ") || s.Contains("OPTION") || s.Contains("ГРАФИК") || s.Contains("GRAPHIC"))) continue;
                        var tr = t.transform;
                        sb.Append($"\n  '{t.text}' path=");
                        var parts = new List<string>();
                        for (var x = tr; x != null && parts.Count < 6; x = x.parent)
                        {
                            var comps = string.Join(",", x.GetComponents<Component>().Select(c => c.GetIl2CppType().Name).Where(n => n != "Transform" && n != "RectTransform" && n != "CanvasRenderer"));
                            parts.Add($"{x.name}[{comps}]");
                        }
                        sb.Append(string.Join(" < ", parts));
                    }
                    return sb.ToString();
                }
            case "click":   // click the first active object whose TMP text matches the argument-less list (options/graphics)
                return "unused";
            case "esc":
                foreach (var b in UnityEngine.Object.FindObjectsOfType<BackButton>()) { b.gameObject.GetComponent<Button>()?.onClick.Invoke(); return "back"; }
                return "back button not found";
        }
        return "unknown command";
    }

    private static Transform FindRow(Transform t)
    {
        if (t.name == "SotfPerfOverhaul_FrameGeneration") return t;
        for (int i = 0; i < t.childCount; i++) { var r = FindRow(t.GetChild(i)); if (r != null) return r; }
        return null;
    }

    private static bool IsOurRow(Transform t)
    {
        for (; t != null; t = t.parent) if (t.name == "SotfPerfOverhaul_FrameGeneration") return true;
        return false;
    }
}

#endif
