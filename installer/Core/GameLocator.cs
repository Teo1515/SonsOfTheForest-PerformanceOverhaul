using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SotfPerfInstaller.Core;

public enum RedLoaderState { Missing, Ok, UnknownVersion, WrongVersion }

/// <summary>Result of checking a folder: is it Sons of the Forest, and is RedLoader 0.8.x installed in it.</summary>
public sealed record GameCheck(string Dir, bool IsSotf, RedLoaderState RedLoader, string? RedLoaderVersion)
{
    public bool CanInstall => IsSotf && (RedLoader == RedLoaderState.Ok || RedLoader == RedLoaderState.UnknownVersion);

    public string RedLoaderText => RedLoader switch
    {
        RedLoaderState.Ok => $"RedLoader {RedLoaderVersion}: OK",
        RedLoaderState.UnknownVersion => "RedLoader: найден, версия не определена / found, version unknown",
        RedLoaderState.WrongVersion => $"RedLoader {RedLoaderVersion}: нужна 0.8.x / 0.8.x required",
        _ => "RedLoader: НЕ НАЙДЕН / NOT FOUND (_Redloader\\net6\\RedLoader.dll)",
    };
}

/// <summary>Finds Sons of the Forest through Steam (registry + libraryfolders.vdf + appmanifest) and validates a game folder.</summary>
public static class GameLocator
{
    public const string ExeName = "SonsOfTheForest.exe", ProcessName = "SonsOfTheForest", SteamAppId = "1326470";
    public const string DefaultInstallDir = "Sons Of The Forest";
    public const string RedLoaderDll = @"_Redloader\net6\RedLoader.dll";

    /// <summary>Steam installation folders known to this PC (registry first, then the default location).</summary>
    public static IEnumerable<string> SteamRoots()
    {
        var roots = new List<string>();
        void Add(object? v) { if (v is string s && s.Length > 0) roots.Add(Path.GetFullPath(s.Replace('/', '\\'))); }
        try { Add(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null)); } catch { }
        try { Add(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null)); } catch { }
        Add(@"C:\Program Files (x86)\Steam");
        return roots.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>All Sons of the Forest folders in the Steam libraries of the given Steam roots (default: this PC).</summary>
    public static List<string> FindGames(IEnumerable<string>? steamRoots = null)
    {
        var found = new List<string>();
        foreach (var root in steamRoots ?? SteamRoots())
        {
            var libs = new List<string>();
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            try { if (File.Exists(vdf)) libs.AddRange(LibraryPaths(File.ReadAllText(vdf))); } catch { /* unreadable vdf: fall back to the root */ }
            libs.Add(root);
            foreach (var lib in libs)
            {
                var installDir = DefaultInstallDir;
                var acf = Path.Combine(lib, "steamapps", $"appmanifest_{SteamAppId}.acf");
                try
                {
                    if (File.Exists(acf) && Vdf.Parse(File.ReadAllText(acf)).GetValueOrDefault("AppState") is Dictionary<string, object> st
                        && st.GetValueOrDefault("installdir") is string d && d.Length > 0) installDir = d;
                }
                catch { }
                var game = Path.GetFullPath(Path.Combine(lib, "steamapps", "common", installDir));
                if (File.Exists(Path.Combine(game, ExeName)) && !found.Contains(game, StringComparer.OrdinalIgnoreCase)) found.Add(game);
            }
        }
        return found;
    }

    /// <summary>Library folders from libraryfolders.vdf; libraries that list the game's app id come first.</summary>
    public static List<string> LibraryPaths(string vdfText)
    {
        var withGame = new List<string>(); var others = new List<string>();
        if (Vdf.Parse(vdfText).GetValueOrDefault("libraryfolders") is not Dictionary<string, object> lf) return others;
        foreach (var (key, v) in lf)
        {
            if (v is string old && int.TryParse(key, out _)) others.Add(old);   // pre-2021 format: "1" "D:\\SteamLibrary"
            else if (v is Dictionary<string, object> d && d.GetValueOrDefault("path") is string path)
                (d.GetValueOrDefault("apps") is Dictionary<string, object> apps && apps.ContainsKey(SteamAppId) ? withGame : others).Add(path);
        }
        return withGame.Concat(others).ToList();
    }

    public static GameCheck Check(string dir)
    {
        bool sotf = File.Exists(Path.Combine(dir, ExeName));
        var dll = Path.Combine(dir, RedLoaderDll);
        if (!Directory.Exists(Path.Combine(dir, "_Redloader")) || !File.Exists(dll)) return new(dir, sotf, RedLoaderState.Missing, null);
        var ver = RedLoaderVersion(dll);
        return new(dir, sotf, EvaluateRedLoader(ver), ver);
    }

    /// <summary>
    /// RedLoader version: _Redloader\info.json {"version":"0.8.6"} (shipped in the official release zip), else the assembly version of
    /// RedLoader.dll (0.8.6.0 for 0.8.6), else its file version, else null.
    /// </summary>
    public static string? RedLoaderVersion(string dll)
    {
        try
        {
            var info = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(dll)!)!, "info.json");
            if (File.Exists(info) && System.Text.Json.JsonDocument.Parse(File.ReadAllText(info)).RootElement.TryGetProperty("version", out var v)
                && v.GetString() is { Length: > 0 } s) return s;
        }
        catch { }
        try { return AssemblyName.GetAssemblyName(dll).Version?.ToString(); } catch { }
        try { var fi = FileVersionInfo.GetVersionInfo(dll); return string.IsNullOrWhiteSpace(fi.FileVersion) ? null : fi.FileVersion; } catch { }
        return null;
    }

    public static RedLoaderState EvaluateRedLoader(string? version) =>
        string.IsNullOrWhiteSpace(version) || version.StartsWith("0.0.0") ? RedLoaderState.UnknownVersion
        : Regex.IsMatch(version, @"^\s*v?0\.8\.\d") ? RedLoaderState.Ok : RedLoaderState.WrongVersion;

    /// <summary>Process checked by "the game is running" (the self-test / screenshot mode point it at a name that never exists:
    /// their fake games must not depend on a real game running on the same PC).</summary>
    public static string GameProcess { get; set; } = ProcessName;

    public static bool IsRunning(string? processName = null)
    {
        var ps = Process.GetProcessesByName(processName ?? GameProcess);
        foreach (var p in ps) p.Dispose();
        return ps.Length > 0;
    }
}

/// <summary>Minimal Valve KeyValues (VDF/ACF) reader: quoted keys/values and nested { } blocks. Keys are case-insensitive.</summary>
public static class Vdf
{
    public static Dictionary<string, object> Parse(string text) { int i = 0; return Block(text, ref i); }

    private static Dictionary<string, object> Block(string s, ref int i)
    {
        var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        while (Next(s, ref i) is { } key && !(key.Text == "}" && !key.Quoted))
        {
            if (Next(s, ref i) is not { } val) break;
            if (val.Text == "{" && !val.Quoted) d[key.Text] = Block(s, ref i);
            else d[key.Text] = val.Text;
        }
        return d;
    }

    private static (string Text, bool Quoted)? Next(string s, ref int i)
    {
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c is '{' or '}') { i++; return (c.ToString(), false); }
            var sb = new StringBuilder();
            if (c == '"')
            {
                for (i++; i < s.Length && s[i] != '"'; i++) sb.Append(s[i] == '\\' && i + 1 < s.Length ? s[++i] : s[i]);
                i++;
            }
            else while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('{' or '}' or '"')) sb.Append(s[i++]);
            return (sb.ToString(), true);
        }
        return null;
    }
}
