using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace SotfPerfInstaller.Core;

/// <summary>
/// Embedded Authenticode signature check through WinVerifyTrust (WINTRUST_ACTION_GENERIC_VERIFY_V2) plus the signer certificate
/// taken from the verified chain. Offline by design: no revocation check, cache-only URL retrieval (no network access).
/// </summary>
public static class Authenticode
{
    public sealed record Result(bool Trusted, string Signer, string Error);

    public static Result Verify(string path)
    {
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");   // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var pPath = Marshal.StringToHGlobalUni(path);
        var fileInfo = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = pPath };
        var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        Marshal.StructureToPtr(fileInfo, pFile, false);
        var data = new WINTRUST_DATA
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(), dwUIChoice = WTD_UI_NONE, fdwRevocationChecks = WTD_REVOKE_NONE,
            dwUnionChoice = WTD_CHOICE_FILE, pFile = pFile, dwStateAction = WTD_STATEACTION_VERIFY,
            dwProvFlags = WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL,
        };
        try
        {
            int hr = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            string signer = "";
            try
            {
                var prov = WTHelperProvDataFromStateData(data.hWVTStateData);
                var sgnr = prov == IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvSignerFromChain(prov, 0, false, 0);
                var cert = sgnr == IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvCertFromChain(sgnr, 0);
                var ctx = cert == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(cert, IntPtr.Size);   // CRYPT_PROVIDER_CERT.pCert
                if (ctx != IntPtr.Zero) using (var x = new X509Certificate2(ctx)) signer = x.Subject;
            }
            catch { /* no signer information */ }
            return new Result(hr == 0, signer, hr == 0 ? "" : Describe(hr));
        }
        finally
        {
            data.dwStateAction = WTD_STATEACTION_CLOSE;
            WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            Marshal.FreeHGlobal(pFile);
            Marshal.FreeHGlobal(pPath);
        }
    }

    /// <summary>True if the file has a valid signature whose signer certificate subject has O=&lt;organization&gt;...</summary>
    public static bool IsSignedBy(string path, string organization, out string detail)
    {
        var r = Verify(path);
        if (!r.Trusted) { detail = $"подпись недействительна / signature not valid: {r.Error}"; return false; }
        var org = Regex.Match(r.Signer, @"(?:^|,\s*)O=(""[^""]*""|[^,]*)").Groups[1].Value.Trim('"', ' ');
        bool ok = org.StartsWith(organization, StringComparison.OrdinalIgnoreCase);
        detail = ok ? $"подписано / signed by: {org}" : $"подписано не тем издателем / wrong signer: '{org}' (нужен / expected '{organization}')";
        return ok;
    }

    private static string Describe(int hr) => (uint)hr switch
    {
        0x800B0100 => "нет подписи / no signature (TRUST_E_NOSIGNATURE)",
        0x800B0003 => "не подписанный PE-файл / not a signed PE file (TRUST_E_SUBJECT_FORM_UNKNOWN)",
        0x80096010 => "файл изменён после подписи / file modified after signing (TRUST_E_BAD_DIGEST)",
        0x800B0101 => "сертификат просрочен / certificate expired (CERT_E_EXPIRED)",
        0x800B0109 => "недоверенный корневой сертификат / untrusted root (CERT_E_UNTRUSTEDROOT)",
        0x800B0004 => "издатель не доверен / subject not trusted (TRUST_E_SUBJECT_NOT_TRUSTED)",
        0x800B0111 => "издатель запрещён / explicitly distrusted (TRUST_E_EXPLICIT_DISTRUST)",
        _ => $"WinVerifyTrust 0x{hr:X8}",
    };

    private const uint WTD_UI_NONE = 2, WTD_REVOKE_NONE = 0, WTD_CHOICE_FILE = 1, WTD_STATEACTION_VERIFY = 1, WTD_STATEACTION_CLOSE = 2;
    private const uint WTD_REVOCATION_CHECK_NONE = 0x10, WTD_CACHE_ONLY_URL_RETRIEVAL = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_FILE_INFO { public uint cbStruct; public IntPtr pcwszFilePath, hFile, pgKnownSubject; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct; public IntPtr pPolicyCallbackData, pSIPClientData;
        public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice; public IntPtr pFile;
        public uint dwStateAction; public IntPtr hWVTStateData, pwszURLReference;
        public uint dwProvFlags, dwUIContext; public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll")] private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);
    [DllImport("wintrust.dll")] private static extern IntPtr WTHelperProvDataFromStateData(IntPtr hStateData);
    [DllImport("wintrust.dll")] private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provData, uint idxSigner, [MarshalAs(UnmanagedType.Bool)] bool counterSigner, uint idxCounterSigner);
    [DllImport("wintrust.dll")] private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr sgnr, uint idxCert);
}
