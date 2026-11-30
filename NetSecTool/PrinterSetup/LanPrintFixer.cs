using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace NetSecTool;

/// <summary>Ket qua buoc sua loi chia se may in LAN.</summary>
public sealed class LanFixResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public string BackupFile { get; set; } = "";
    public readonly List<string> Steps = new();
    public readonly List<string> Errors = new();
    public readonly List<string> Warnings = new();
}

/// <summary>
/// Module 3 - Tu dong sua loi chia se may in mang LAN (1-click) + Rollback.
///
/// <para>QUY TRINH 4 BUOC:</para>
/// <code>
/// Buoc 0 (BAT BUOC): reg export sao luu cac nhanh Registry chuan bi can
///              thi ep vao Logs\Backup_Registry_&lt;Timestamp&gt;.reg
/// Buoc 1: sua loi 0x0000011b (may chu chia se)
///        HKLM\SYSTEM\CurrentControlSet\Control\Print
///        DWORD RpcAuthnLevelPrivacyEnabled = 0
/// Buoc 2: sua loi 0x00000709 / 0x00000040 (may khach)
///        HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC
///        DWORD RpcUseNamedPipeProtocol = 1
///        DWORD RpcProtocols = 7
/// Buoc 3: dich vu + firewall + xac thuc
///        Spooler (Automatic), FDResPub (Automatic)
///        Firewall: mo nhom "File and Printer Sharing" tren Private + Domain
///        (tuy chon) cmdkey /add:&lt;IP&gt; /user /pass
///        (tuy chon cao) AllowInsecureGuestAuth = 1  + canh bao bao mat
/// Buoc 4: ap dung - restart Print Spooler
/// </code>
/// </summary>
public static class LanPrintFixer
{
    /// <summary>Cong in dung chung (Windows sharing).</summary>
    public const int DefaultPrintPort = 445;

    // --- Cac nhanh Registry se bi can thi ep (backup truoc khi sua) ---
    private static readonly string[] RegistryKeysToBackup =
    {
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Print",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC",
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Spooler",
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\FDResPub",
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters",
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters"
    };

    // ==================================================================
    //  BUOC 0: BACKUP REGISTRY
    // ==================================================================

    /// <summary>
    /// Sao luu cac nhanh Registry chuan bi can thi ep.
    ///
    /// <para>Dung <c>reg export</c> - ket qua la file .reg co the mo bang
    /// Registry Editor de khoi phuc thu cong.</para>
    /// </summary>
    public static string BackupRegistry(DriverStore store, out string error)
    {
        error = "";
        try
        {
            store.EnsureDirectories();
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string target = Path.Combine(store.LogsDir, $"Backup_Registry_{stamp}.reg");

            var okAll = true;
            var parts = new List<string>();

            foreach (string key in RegistryKeysToBackup)
            {
                // reg export khong dung duong dan co dau ":" -> chuyen sang \ khac
                string safe = key.Replace("HKEY_LOCAL_MACHINE\\", "HKLM\\")
                                .Replace("HKEY_CURRENT_USER\\", "HKCU\\")
                                .Replace("HKEY_CLASSES_ROOT\\", "HKCR\\")
                                .Replace("HKEY_USERS\\", "HKU\\");

                string tmp = Path.Combine(store.LogsDir, $"_tmp_{Guid.NewGuid():N}.reg");
                var (ok, stdout, stderr) = DriverInstaller.RunProcess("reg.exe",
                    $"export \"{safe}\" \"{tmp}\" /y", 30_000, CancellationToken.None);

                if (ok && File.Exists(tmp))
                {
                    parts.Add(File.ReadAllText(tmp));
                    try { File.Delete(tmp); } catch { }
                }
                else
                {
                    okAll = false;
                    // Mot so nhanh co the khong ton tai - van tiep tuc
                    if (!stdout.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
                    {
                        error += $"Khong export duoc {safe}: {stderr.Trim()} ";
                    }
                }
            }

            if (parts.Count == 0)
            {
                error = string.IsNullOrWhiteSpace(error)
                    ? "Khong export duoc nhanh Registry nao."
                    : error;
                return "";
            }

            File.WriteAllText(target, string.Join("\r\n\r\n", parts), Encoding.UTF8);
            return target;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return "";
        }
    }

    // ==================================================================
    //  BUOC 1-4: SUA LOI
    // ==================================================================

    /// <summary>
    /// Chay toan bo quy trinh sua loi chia se may in LAN.
    /// </summary>
    /// <param name="store">Kho driver (dung thu muc Logs).</param>
    /// <param name="serverIp">IP may chu may in (dung cho cmdkey - tuy chon).</param>
    /// <param name="username">Ten dang nhap may chu (tuy chon).</param>
    /// <param name="password">Mat khau may chu (tuy chon).</param>
    /// <param name="allowInsecureGuest">Bat AllowInsecureGuestAuth (canh bao bao mat).</param>
    /// <param name="log">Nhan log realtime.</param>
    /// <param name="ct">Token huy.</param>
    public static LanFixResult RunFix(DriverStore store, string? serverIp = null,
        string? username = null, string? password = null, bool allowInsecureGuest = false,
        Action<string>? log = null, CancellationToken ct = default)
    {
        var res = new LanFixResult();
        void L(string m) { log?.Invoke(m); res.Steps.Add(m); }

        // ==================================================================
        //  BUOC 0: BACKUP REGISTRY
        // ==================================================================
        L("[0/4] Sao luu Registry truoc khi can thi ep...");
        string backup = BackupRegistry(store, out string backupErr);
        if (string.IsNullOrWhiteSpace(backup))
        {
            res.Success = false;
            res.Message = "Khong sao luu duoc Registry - DUNG de tranh hong may. " + backupErr;
            res.Errors.Add(res.Message);
            return res;
        }
        res.BackupFile = backup;
        L($"      OK - {backup}");

        // ==================================================================
        //  BUOC 1: SUA LOI 0x0000011b (MAY CHU CHIA SE)
        // ==================================================================
        L("[1/4] Sua loi 0x0000011b - may chu chia se (RpcAuthnLevelPrivacyEnabled = 0)...");
        var (ok1, out1, err1) = WriteDword(
            @"HKLM\SYSTEM\CurrentControlSet\Control\Print", "RpcAuthnLevelPrivacyEnabled", 0, ct);

        if (ok1) L("      OK - da dat RpcAuthnLevelPrivacyEnabled = 0.");
        else
        {
            L("      That bai: " + (err1.Length > 0 ? err1 : out1).Trim());
            res.Errors.Add("Khong sua duoc RpcAuthnLevelPrivacyEnabled.");
        }

        // ==================================================================
        //  BUOC 2: SUA LOI 0x00000709 / 0x00000040 (MAY KHACH)
        // ==================================================================
        L("[2/4] Sua loi 0x00000709 & 0x00000040 - may khach (RPC protocol)...");

        string rpcKey = @"HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC";

        var (ok2a, out2a, err2a) = WriteDword(rpcKey, "RpcUseNamedPipeProtocol", 1, ct);
        var (ok2b, out2b, err2b) = WriteDword(rpcKey, "RpcProtocols", 7, ct);

        if (ok2a && ok2b) L("      OK - RpcUseNamedPipeProtocol = 1, RpcProtocols = 7.");
        else
        {
            string msg = (!ok2a ? err2a : err2b).Trim();
            L("      Canh bao: " + msg);
            res.Warnings.Add("Khong sua duoc mot so gia tri RPC: " + msg);
        }

        // ==================================================================
        //  BUOC 3: DICH VU + FIREWALL + XAC THUC
        // ==================================================================
        L("[3/4] Khoi dong dich vu, mo Firewall, luu thong tin dang nhap may chu...");

        // --- Spooler ---
        var (okS, outS, errS) = RunCmd("net stop spooler /y", ct);
        var (okS2, outS2, errS2) = RunCmd("net start spooler", ct);
        if (okS2) L("      OK - Print Spooler dang chay.");
        else
        {
            L("      Canh bao: khong khoi dong duoc Spooler: " + (errS2.Length > 0 ? errS2 : outS2).Trim());
            res.Warnings.Add("Khong khoi dong duoc Print Spooler.");
        }

        // --- FDResPub ---
        var (okF, outF, errF) = RunCmd("sc config FDResPub start=auto", ct);
        var (okF2, outF2, errF2) = RunCmd("net start FDResPub", ct);
        if (okF) L("      OK - FDResPub chuyen sang Automatic.");
        else res.Warnings.Add("Khong chuyen duoc FDResPub sang Automatic.");

        // --- Firewall: mo nhom File and Printer Sharing ---
        var (okFw, outFw, errFw) = EnableFilePrinterSharingFirewall();
        if (okFw) L("      OK - da mo Firewall 'File and Printer Sharing' (Private + Domain).");
        else
        {
            L("      Canh bao: " + outFw.Trim());
            res.Warnings.Add("Khong bat duoc quy tac Firewall: " + outFw.Trim());
        }

        // --- cmdkey: luu thong tin dang nhap may chu ---
        if (!string.IsNullOrWhiteSpace(serverIp) && !string.IsNullOrWhiteSpace(username))
        {
            string pass = password ?? "";
            var (okC, outC, errC) = RunCmd($"cmdkey /add:{serverIp} /user:{username} /pass:{pass}", ct);
            if (okC) L($"      OK - da luu thong tin dang nhap cho may chu {serverIp}.");
            else
            {
                L("      Canh bao: khong luu duoc thong tin dang nhap: " + (errC.Length > 0 ? errC : outC).Trim());
                res.Warnings.Add("Khong luu duoc thong tin dang nhap may chu.");
            }
        }

        // --- AllowInsecureGuestAuth (tuy chon, canh bao bao mat) ---
        if (allowInsecureGuest)
        {
            const string lsaKey = @"HKLM\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters";
            var (okG, outG, errG) = WriteDword(lsaKey, "AllowInsecureGuestAuth", 1, ct);
            if (okG)
            {
                L("      [CANH BAO BAO MAT] Da bat AllowInsecureGuestAuth = 1.");
                L("      Chi nen bat tren mang noi bo tin cay. KHONG bat tren mang dung chung.");
                res.Warnings.Add("AllowInsecureGuestAuth = 1: cho phep khach khong xac thuc truy cap may in. " +
                                 "CHI bat tren mang noi bo tin cay.");
            }
            else
            {
                L("      Canh bao: khong bat duoc AllowInsecureGuestAuth.");
            }
        }

        // ==================================================================
        //  BUOC 4: AP DUNG
        // ==================================================================
        L("[4/4] Ap dung - khoi dong lai Print Spooler...");
        RunCmd("net stop spooler /y", ct);
        var (ok4, out4, err4) = RunCmd("net start spooler", ct);
        if (ok4) L("      OK - da khoi dong lai Print Spooler.");
        else
        {
            L("      That bai: " + (err4.Length > 0 ? err4 : out4).Trim());
            res.Errors.Add("Khong khoi dong lai duoc Print Spooler.");
        }

        res.Success = res.Errors.Count == 0;
        res.Message = res.Success
            ? "Da sua loi chia se may in LAN."
            : $"Sua xong nhung co {res.Errors.Count} loi. Xem log.";
        res.Message += $" Backup Registry: {backup}";
        return res;
    }

    // ==================================================================
    //  ROLLBACK
    // ==================================================================

    /// <summary>
    /// Khoi phuc Registry tu file .reg da backup.
    /// </summary>
    public static (bool Ok, string Message) Rollback(string backupFile, Action<string>? log = null)
    {
        void L(string m) { log?.Invoke(m); }

        if (string.IsNullOrWhiteSpace(backupFile) || !File.Exists(backupFile))
        {
            return (false, $"Khong tim thay file backup: {backupFile}");
        }

        L($"Khoi phuc Registry tu: {backupFile}");
        var (ok, stdout, stderr) = DriverInstaller.RunProcess("reg.exe",
            $"import \"{backupFile}\"", 60_000, CancellationToken.None);

        if (ok)
        {
            L("OK - da khoi phuc Registry.");
            RunCmd("net stop spooler /y", CancellationToken.None);
            RunCmd("net start spooler", CancellationToken.None);
            L("Da khoi dong lai Print Spooler.");
            return (true, "Da khoi phuc Registry thanh cong.");
        }

        string msg = (stderr.Length > 0 ? stderr : stdout).Trim();
        L("That bai: " + msg);
        return (false, "Khoi phuc that bai: " + msg);
    }

    /// <summary>Liet ke cac file backup Registry trong thu muc Logs (moi nhat truoc).</summary>
    public static List<string> ListBackups(DriverStore store)
    {
        var list = new List<string>();
        try
        {
            if (!Directory.Exists(store.LogsDir)) return list;
            foreach (string f in Directory.GetFiles(store.LogsDir, "Backup_Registry_*.reg"))
            {
                list.Add(f);
            }
            list.Sort((a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
        }
        catch { }
        return list;
    }

    // ==================================================================
    //  TIEN ICH
    // ==================================================================

    /// <summary>Ghi mot gia tri DWORD vao Registry (tao khoa neu chua co).</summary>
    private static (bool Ok, string Out, string Err) WriteDword(string keyPath, string valueName, int value,
        CancellationToken ct)
    {
        string ps = $@"
$ErrorActionPreference = 'Stop'
if (-not (Test-Path '{keyPath}')) {{ New-Item -Path '{keyPath}' -Force | Out-Null }}
New-ItemProperty -Path '{keyPath}' -Name '{valueName}' -Value {value} -PropertyType DWord -Force | Out-Null
Write-Output 'OK'";

        return DriverInstaller.RunProcess("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -Command \"{ps}\"", 45_000, ct);
    }

    /// <summary>Mo quy tac Windows Firewall cho nhom File and Printer Sharing.</summary>
    private static (bool Ok, string Out, string Err) EnableFilePrinterSharingFirewall()
    {
        string ps = $@"
$ErrorActionPreference = 'Continue'
$ok = $true
foreach ($p in @('Private','Domain')) {{
    $groups = Get-NetFirewallRule -DisplayGroup 'File and Printer Sharing' -ErrorAction SilentlyContinue |
              Where-Object {{ $_.Enabled -eq 'False' -or $_.Enabled -eq 'NotEnabled' }}
    foreach ($g in $groups) {{
        Set-NetFirewallRule -Name $g.Name -Profile $p -Enabled True -ErrorAction SilentlyContinue
    }}
    $r = Get-NetFirewallRule -DisplayGroup 'File and Printer Sharing' -ErrorAction SilentlyContinue |
         Where-Object {{ $_.Profile -match $p -and $_.Enabled -ne 'False' }}
    if (-not $r) {{ $ok = $false }}
}}
if ($ok) {{ Write-Output 'OK' }} else {{ Write-Output 'Mot so quy tac khong bat duoc' }}";

        return DriverInstaller.RunProcess("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -Command \"{ps}\"", 60_000, CancellationToken.None);
    }

    /// <summary>Chay lenh qua cmd.exe.</summary>
    private static (bool Ok, string Out, string Err) RunCmd(string command, CancellationToken ct)
    {
        return DriverInstaller.RunProcess("cmd.exe", $"/c {command}", 45_000, ct);
    }
}
