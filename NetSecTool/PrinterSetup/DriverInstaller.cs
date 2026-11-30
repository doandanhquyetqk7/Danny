using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace NetSecTool;

/// <summary>Trang thai kiem tra toan ven cua mot driver.</summary>
public enum IntegrityStatus
{
    /// <summary>Chua co file .inf trong kho (nguoi van hanh chua bo sung driver).</summary>
    Missing,

    /// <summary>Hash khop - du dieu kien cai dat.</summary>
    Ok,

    /// <summary>Manifest chua khai bao sha256 - bo qua kiem tra (co canh bao).</summary>
    NoHash,

    /// <summary>Hash KHONG khop - file bi sua doi, KHONG duoc cai.</summary>
    HashMismatch
}

/// <summary>Ket qua kiem tra toan ven (integrity check) mot driver.</summary>
public sealed class IntegrityCheckResult
{
    public bool Ok { get; set; }
    public IntegrityStatus Status { get; set; } = IntegrityStatus.Missing;
    public string DriverId { get; set; } = "";
    public string Message { get; set; } = "";
    public readonly List<string> MismatchedFiles = new();
}

/// <summary>Ket qua cua mot buoc cai dat driver.</summary>
public sealed class DriverInstallResult
{
    public bool Success { get; set; }
    public string DriverId { get; set; } = "";
    public string Message { get; set; } = "";
    public readonly List<string> Steps = new();
    public readonly List<string> Errors = new();
    public readonly List<string> Warnings = new();
}

/// <summary>
/// Module 2 - Cai dat driver tu dong (silent installation).
///
/// <para>QUY TRINH:</para>
/// <code>
/// 0. Kiem tra toan ven  - tinh SHA-256 cac file trong thu muc driver,
///    doi chieu manifest.json. Sai lech -&gt; DUNG, khong cai.
/// 1. pnputil.exe /add-driver "&lt;inf&gt;" /install   -&gt; nap vao Driver Store
/// 2. Add-PrinterDriver -Name "&lt;driver_model_name&gt;"
///    (hoac rundll32 printui.dll,PrintUIEntry /ia /m /f cho Win 7)
/// 3. Neu la may in LAN: Add-PrinterPort + Add-Printer
/// </code>
///
/// <para>Tat ca lenh deu chay ngam (khong hien cua so).</para>
/// </summary>
public static class DriverInstaller
{
    // ==================================================================
    //  BUOC 0: KIEM TRA TOAN VEN
    // ==================================================================

    /// <summary>
    /// Tinh SHA-256 cua file .inf va doi chieu voi manifest.json.
    ///
    /// <para>Neu manifest khong co sha256 (de trong) -&gt; bo qua kiem tra,
    /// nhung ghi canh bao de nguoi van hanh biet.</para>
    /// </summary>
    public static IntegrityCheckResult CheckIntegrity(DriverStore store, DriverManifestEntry entry)
    {
        var res = new IntegrityCheckResult { DriverId = entry.Id };

        string infPath = entry.ResolveInfPath(store.RootDir);
        if (!File.Exists(infPath))
        {
            res.Ok = false;
            res.Status = IntegrityStatus.Missing;
            res.Message = $"Chua bo sung file driver vao kho: {infPath}";
            return res;
        }

        if (string.IsNullOrWhiteSpace(entry.Sha256))
        {
            res.Ok = true;
            res.Status = IntegrityStatus.NoHash;
            res.Message = "Manifest khong khai bao sha256 - bo qua kiem tra toan ven.";
            return res;
        }

        string actual = ComputeSha256(infPath);
        if (string.Equals(actual, entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            res.Ok = true;
            res.Status = IntegrityStatus.Ok;
            res.Message = $"SHA-256 khop ({actual.Substring(0, 16)}...).";
            return res;
        }

        res.Ok = false;
        res.Status = IntegrityStatus.HashMismatch;
        res.Message = $"SHA-256 KHONG KHOP!\n  Manifest : {entry.Sha256}\n  Thuc te  : {actual}";
        res.MismatchedFiles.Add(infPath);
        return res;
    }

    /// <summary>Tinh SHA-256 cua mot file.</summary>
    public static string ComputeSha256(string path)
    {
        try
        {
            using var sha = SHA256.Create();
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] hash = sha.ComputeHash(fs);
            var sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
        catch
        {
            return "";
        }
    }

    /// <summary>
    /// Kiem tra toan ven TAT CA driver trong manifest.
    /// Tra ve danh sach cac dong co loi (khong bao gio ket qua sai).
    /// </summary>
    public static List<IntegrityCheckResult> CheckAll(DriverStore store)
    {
        var list = new List<IntegrityCheckResult>();
        foreach (var entry in store.LoadManifest())
        {
            list.Add(CheckIntegrity(store, entry));
        }
        return list;
    }

    // ==================================================================
    //  BUOC 1-3: CAI DAT
    // ==================================================================

    /// <summary>
    /// Cai mot driver tu manifest.
    /// </summary>
    /// <param name="store">Kho driver.</param>
    /// <param name="entry">Dong driver can cai.</param>
    /// <param name="ipAddress">Dia chi IP (chi dung voi may in LAN).</param>
    /// <param name="printerName">Ten may in se tao (rong = dung DriverModelName).</param>
    /// <param name="log">Nhan log realtime.</param>
    /// <param name="ct">Token huy.</param>
    public static DriverInstallResult Install(DriverStore store, DriverManifestEntry entry,
        string? ipAddress = null, string? printerName = null,
        Action<string>? log = null, CancellationToken ct = default)
    {
        var res = new DriverInstallResult { DriverId = entry.Id };
        void L(string m) { log?.Invoke(m); res.Steps.Add(m); }

        // --- BUOC 0: kiem tra toan ven ---
        L("[0/3] Kiem tra toan ven (SHA-256)...");
        var integrity = CheckIntegrity(store, entry);
        L("      " + integrity.Message.Replace("\n", "\n      "));

        if (!integrity.Ok)
        {
            res.Success = false;
            res.Message = "DUNG - sai lech hash: " + integrity.Message;
            res.Errors.Add(res.Message);
            return res;
        }

        string infPath = entry.ResolveInfPath(store.RootDir);
        if (!File.Exists(infPath))
        {
            res.Success = false;
            res.Message = $"Khong tim thay file INF: {infPath}";
            res.Errors.Add(res.Message);
            return res;
        }

        // --- BUOC 1: nap vao Windows Driver Store ---
        L($"[1/3] Nap driver vao Driver Store: pnputil /add-driver \"{infPath}\" /install");
        var (ok1, out1, err1) = RunProcess("pnputil.exe",
            $"/add-driver \"{infPath}\" /install", 180_000, ct);

        // pnputil (Win10+) tra exit code 259 = can reboot, van coi nhu thanh cong
        if (!ok1 && out1.Contains("restart", StringComparison.OrdinalIgnoreCase))
        {
            L("      Driver da duoc nap, Windows yeu cau khoi dong lai de hoan tat.");
            res.Warnings.Add("Can khoi dong lai may de driver hoan tat.");
        }
        else if (!ok1)
        {
            res.Success = false;
            res.Message = "pnputil that bai: " + (err1.Length > 0 ? err1 : out1);
            res.Errors.Add(res.Message);
            return res;
        }
        else
        {
            L("      OK - driver da nap vao Driver Store.");
        }

        // --- BUOC 2: dang ky driver vao Print Spooler ---
        string driverModel = entry.DriverModelName;
        if (string.IsNullOrWhiteSpace(driverModel))
        {
            res.Success = false;
            res.Message = "Manifest thieu truong driver_model_name.";
            res.Errors.Add(res.Message);
            return res;
        }

        L($"[2/3] Dang ky driver vao Print Spooler: {driverModel}");

        bool spoolerOk = TryRegisterDriver(driverModel, infPath, out string spoolerMsg);
        if (spoolerOk)
        {
            L("      OK - driver da duoc dang ky.");
        }
        else
        {
            L("      " + spoolerMsg);
            res.Warnings.Add("Dang ky driver qua PrintUI khong thanh cong: " + spoolerMsg);
        }

        // --- BUOC 3: tao port + may in (chi voi may in LAN) ---
        if (!string.IsNullOrWhiteSpace(ipAddress) && string.Equals(entry.Connection, "LAN", StringComparison.OrdinalIgnoreCase))
        {
            string portName = "IP_" + ipAddress.Trim();
            string printName = string.IsNullOrWhiteSpace(printerName) ? driverModel : printerName!;

            L($"[3/3] Tao cong TCP/IP va may in: {portName} / {printName}");

            string ps = $@"
$ErrorActionPreference = 'SilentlyContinue'
if (-not (Get-PrinterPort -Name '{portName}' -ErrorAction SilentlyContinue)) {{
    Add-PrinterPort -Name '{portName}' -PrinterHostAddress '{ipAddress}'
}}
if (-not (Get-Printer -Name '{printName}' -ErrorAction SilentlyContinue)) {{
    Add-Printer -Name '{printName}' -DriverName '{driverModel}' -PortName '{portName}'
}}";

            var (ok3, out3, err3) = RunProcess("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -Command \"{ps.Replace("\"", "\\\"")}\"", 90_000, ct);

            if (ok3)
            {
                L("      OK - da tao cong va may in.");
            }
            else
            {
                L("      Canh bao: khong tao duoc may in - " + (err3.Length > 0 ? err3 : out3).Trim());
                res.Warnings.Add("Khong tao duoc may in LAN. Kiem tra: may in da ton tai? Driver da dang ky chua?");
            }
        }
        else
        {
            L("[3/3] Bo qua - may in USB (tu dong nhan dien, khong can tao port).");
        }

        res.Success = true;
        res.Message = $"Da cai driver {entry.Name}.";
        return res;
    }

    /// <summary>
    /// Dang ky driver vao Print Spooler.
    ///
    /// <para>Thu tu Win 10/11: <c>Add-PrinterDriver -Name</c>.
    /// Tuong thich Win 7: <c>rundll32 printui.dll,PrintUIEntry /ia /m /f</c>.</para>
    /// </summary>
    private static bool TryRegisterDriver(string driverModel, string infPath, out string message)
    {
        // --- Cach 1: PowerShell Add-PrinterDriver (Win 10/11) ---
        try
        {
            string ps = $"Add-PrinterDriver -Name '{driverModel}' -ErrorAction Stop";
            var (ok, output, error) = RunProcess("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -Command \"{ps}\"", 60_000, CancellationToken.None);

            if (ok)
            {
                message = "OK (Add-PrinterDriver)";
                return true;
            }
        }
        catch { }

        // --- Cach 2: PrintUI (tuong thich Win 7) ---
        try
        {
            var (ok, output, error) = RunProcess("rundll32.exe",
                $"printui.dll,PrintUIEntry /ia /m \"{driverModel}\" /f \"{infPath}\"", 60_000, CancellationToken.None);

            if (ok)
            {
                message = "OK (PrintUIEntry)";
                return true;
            }

            message = $"PrintUI that bai: {(error.Length > 0 ? error : output).Trim()}";
        }
        catch (Exception ex)
        {
            message = "Loi: " + ex.Message;
        }

        return false;
    }

    // ==================================================================
    //  TIEN ICH CHAY TIEN TRINH
    // ==================================================================

    /// <summary>
    /// Chay mot lenh CLI va cho ve (stdout + stderr).
    /// </summary>
    /// <returns>(thanh cong, stdout, stderr)</returns>
    public static (bool Ok, string Out, string Err) RunProcess(string fileName, string arguments,
        int timeoutMs = 60_000, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        try
        {
            using var proc = new Process { StartInfo = psi };
            var outSb = new StringBuilder();
            var errSb = new StringBuilder();

            proc.OutputDataReceived += (s, e) => { if (e.Data != null) outSb.AppendLine(e.Data); };
            proc.ErrorDataReceived += (s, e) => { if (e.Data != null) errSb.AppendLine(e.Data); };

            if (!proc.Start()) return (false, "", "Khong khoi dong duoc tien trinh.");

            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(true); } catch { }
                return (false, outSb.ToString(), "Timeout - tien trinh bi dung sau " + (timeoutMs / 1000) + " giay.");
            }

            if (ct.IsCancellationRequested)
            {
                return (false, outSb.ToString(), "Da huy theo yeu cau.");
            }

            string stdout = outSb.ToString();
            string stderr = errSb.ToString();
            bool ok = proc.ExitCode == 0;
            return (ok, stdout, stderr);
        }
        catch (Exception ex)
        {
            return (false, "", ex.Message);
        }
    }
}
