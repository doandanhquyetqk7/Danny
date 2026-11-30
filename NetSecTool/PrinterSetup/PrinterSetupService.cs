using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NetSecTool;

/// <summary>
/// Bo dieu phoi cua tab "CAI MAY IN 1 CHAM".
///
/// <para>Ket noi 4 module:
///   • PrinterDetector         - nhan dien thiet bi (USB qua WMI, LAN qua TCP+SNMP)
///   • DriverInstaller         - kiem tra toan ven + cai driver silent
///   • LanPrintFixer           - sua loi chia se may in LAN + rollback Registry
///   • DriverRepositoryUpdater - cap nhat kho driver (chi tren may co Internet)</para>
/// </summary>
public sealed class PrinterSetupService
{
    private readonly DriverStore _store;

    public PrinterSetupService(string? rootDir = null)
    {
        _store = new DriverStore(rootDir);
        _store.EnsureDirectories();
    }

    public DriverStore Store => _store;

    // ==================================================================
    //  MODULE 1: NHAN DIEN
    // ==================================================================

    /// <summary>Nhan dien may in USB qua WMI + doi chieu manifest.</summary>
    public List<(PrinterDevice Device, DriverManifestEntry? Match)> DetectUsb()
    {
        var devices = PrinterDetector.DetectUsbPrinters();
        var result = new List<(PrinterDevice, DriverManifestEntry?)>();

        foreach (var d in devices)
        {
            DriverManifestEntry? match = _store.FindByHardwareId(d.HardwareId);
            if (match == null)
            {
                // Thu so khop voi ten model (mot so may in USB khong co HID cu the)
                match = _store.FindBySnmpDescription(d.Model);
            }
            result.Add((d, match));
        }

        return result;
    }

    /// <summary>Quet dai IP LAN, doc ten model qua SNMP + doi chieu manifest.</summary>
    public async Task<(List<(PrinterDevice Device, DriverManifestEntry? Match)> Devices, LanScanResult Scan)> DetectLanAsync(
        string startIp, string endIp, int port = PrinterDetector.RawPrintPort,
        Action<string>? log = null, CancellationToken ct = default)
    {
        log?.Invoke($"Quet dai IP {startIp} - {endIp} (cong {port})...");

        var scan = await PrinterDetector.ScanLanRangeAsync(startIp, endIp, port, ct: ct).ConfigureAwait(false);

        log?.Invoke($"  Quet xong {scan.HostsScanned} host trong {scan.Elapsed.TotalSeconds:F1}s " +
                    $"— {scan.HostsAlive} host dang mo cong RAW.");

        var devices = new List<(PrinterDevice, DriverManifestEntry?)>();
        foreach (var p in scan.Printers)
        {
            DriverManifestEntry? match = _store.FindBySnmpDescription(p.Model);
            devices.Add((p, match));
        }

        return (devices, scan);
    }

    // ==================================================================
    //  MODULE 2: CAI DRIVER
    // ==================================================================

    /// <summary>Kiem tra toan ven tat ca driver trong manifest.</summary>
    public List<IntegrityCheckResult> VerifyAll() => DriverInstaller.CheckAll(_store);

    /// <summary>Cai driver cho mot thiet bi da nhan dien.</summary>
    public DriverInstallResult InstallFor(PrinterDevice device, DriverManifestEntry entry,
        Action<string>? log = null, CancellationToken ct = default)
    {
        string? ip = string.Equals(device.Connection, "LAN", StringComparison.OrdinalIgnoreCase)
            ? device.IpAddress : null;

        return DriverInstaller.Install(_store, entry, ip, device.Model, log, ct);
    }

    /// <summary>Cai driver theo dong manifest (khong can thiet bi).</summary>
    public DriverInstallResult InstallById(string driverId, string? ipAddress = null,
        Action<string>? log = null, CancellationToken ct = default)
    {
        var entry = _store.LoadManifest()
            .FirstOrDefault(e => string.Equals(e.Id, driverId, StringComparison.OrdinalIgnoreCase));

        if (entry == null)
        {
            return new DriverInstallResult
            {
                Success = false,
                Message = $"Khong tim thay driver '{driverId}' trong manifest.json."
            };
        }

        return DriverInstaller.Install(_store, entry, ipAddress, null, log, ct);
    }

    // ==================================================================
    //  MODULE 3: SUA LOI LAN
    // ==================================================================

    /// <summary>Chay quy trinh sua loi chia se may in LAN.</summary>
    public LanFixResult FixLanSharing(string? serverIp = null, string? username = null,
        string? password = null, bool allowInsecureGuest = false,
        Action<string>? log = null, CancellationToken ct = default)
    {
        return LanPrintFixer.RunFix(_store, serverIp, username, password, allowInsecureGuest, log, ct);
    }

    /// <summary>Khoi phuc Registry tu file backup.</summary>
    public (bool Ok, string Message) RollbackRegistry(string backupFile, Action<string>? log = null)
    {
        return LanPrintFixer.Rollback(backupFile, log);
    }

    /// <summary>Liet ke cac file backup Registry (moi nhat truoc).</summary>
    public List<string> ListRegistryBackups() => LanPrintFixer.ListBackups(_store);

    // ==================================================================
    //  MODULE 4: CAP NHAT KHO DRIVER
    // ==================================================================

    /// <summary>
    /// Cap nhat kho driver theo watchlist.json.
    ///
    /// <para>Chi chay tren may CO INTERNET. May air-gapped se bi bo qua
    /// (fail-soft) va ghi log trang thai offline.</para>
    /// </summary>
    public async Task<DriverUpdateResult> UpdateRepositoryAsync(
        Action<string>? log = null, CancellationToken ct = default)
    {
        var res = new DriverUpdateResult();
        void L(string m) { log?.Invoke(m); res.Steps.Add(m); }

        // --- Kiem tra Internet ---
        L("[1/5] Kiem tra ket noi Internet...");
        bool online = await DriverRepositoryUpdater.IsOnlineAsync(ct).ConfigureAwait(false);
        if (!online)
        {
            res.Success = false;
            res.Message = "May khong co Internet - bo qua cap nhat kho driver. " +
                          "Hay chay lai tren may ky thuat co Internet.";
            res.Warnings.Add(res.Message);
            return res;
        }
        L("      OK - co Internet.");

        var watchlist = _store.LoadWatchlist();
        if (watchlist.Count == 0)
        {
            res.Success = false;
            res.Message = "watchlist.json rong - khong co gi de cap nhat.";
            return res;
        }

        var manifest = _store.LoadManifest();
        var updated = new List<DriverManifestEntry>();

        foreach (var w in watchlist)
        {
            if (ct.IsCancellationRequested) break;

            // --- Bo qua dong co auto_update = false ---
            if (!w.AutoUpdate)
            {
                L($"  Bo qua [{w.Name}] - auto_update = false (dong may dang chay on dinh).");
                res.Skipped++;
                continue;
            }

            // --- Pin version ---
            if (!string.IsNullOrWhiteSpace(w.PinVersion))
            {
                L($"  Bo qua [{w.Name}] - pin_version = {w.PinVersion}.");
                res.Skipped++;
                continue;
            }

            string keyword = string.IsNullOrWhiteSpace(w.SearchKeyword)
                ? (w.HardwareIds.Count > 0 ? w.HardwareIds[0] : w.Name)
                : w.SearchKeyword;

            L($"  Tim tren Microsoft Update Catalog: {keyword} ({w.Arch})...");

            var hits = await DriverRepositoryUpdater.SearchCatalogAsync(keyword, w.Arch, ct).ConfigureAwait(false);

            if (hits.Count == 0)
            {
                L($"    Khong tim thay ket qua.");
                res.Failed++;
                continue;
            }

            var newest = hits
                .Where(h => !string.IsNullOrWhiteSpace(h.PublishDate))
                .OrderByDescending(h => h.PublishDate)
                .FirstOrDefault() ?? hits[0];

            L($"    Phat hanh moi nhat: {newest.PublishDate} — {Truncate(newest.Title, 60)}");

            // --- So sanh version voi manifest ---
            var entry = manifest.FirstOrDefault(m =>
                string.Equals(m.Id, w.Id, StringComparison.OrdinalIgnoreCase));

            if (entry == null)
            {
                L($"    Driver chua co trong manifest - can tai va kiem duyet thu cong.");
                res.Failed++;
                continue;
            }

            // --- Tai file .cab ---
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string stageTemp = Path.Combine(_store.StagingDir, $"{w.Id}_{stamp}");
            Directory.CreateDirectory(stageTemp);

            string cabPath = Path.Combine(stageTemp, $"{w.Id}.cab");
            L($"    Tai: {newest.DownloadUrl}");

            bool downloaded = await DownloadAsync(newest.DownloadUrl, cabPath, log, ct).ConfigureAwait(false);
            if (!downloaded)
            {
                L("    Tai that bai.");
                res.Failed++;
                continue;
            }

            // --- BUOC 2: giai nen ---
            L("    Giai nen...");
            var (exOk, exMsg) = DriverRepositoryUpdater.ExtractArchive(cabPath, stageTemp);
            if (!exOk)
            {
                L("    Giai nen that bai: " + exMsg);
                res.Failed++;
                continue;
            }

            // --- BUOC 3: version diff ---
            string[] infs = Directory.GetFiles(stageTemp, "*.inf", SearchOption.AllDirectories);
            if (infs.Length == 0)
            {
                L("    Khong tim thay .inf trong file giai nen.");
                res.Failed++;
                continue;
            }

            string newVer = DriverRepositoryUpdater.ReadDriverVersion(infs[0]);
            int cmp = DriverRepositoryUpdater.CompareDriverVersions(newVer, entry.DriverVer);

            if (cmp <= 0)
            {
                L($"    Phien ban moi ({newVer}) khong moi hon hien tai ({entry.DriverVer}) - bo qua.");
                res.Skipped++;
                continue;
            }
            L($"    Version moi: {newVer} (hien tai: {entry.DriverVer})");

            // --- BUOC 4: security gate ---
            L("    Kiem duyet an toan...");
            var (gateOk, gateMsg) = DriverRepositoryUpdater.SecurityGate(stageTemp, log);
            if (!gateOk)
            {
                L("    [LOI] " + gateMsg);
                res.Errors.Add($"{w.Name}: {gateMsg}");
                res.Failed++;
                continue;
            }

            // --- BUOC 5: index & pack ---
            L("    Lap chi muc va cập nhật manifest...");
            var (packOk, packMsg, sha) = DriverRepositoryUpdater.IndexAndPack(_store, entry, stageTemp, log);
            if (!packOk)
            {
                L("    That bai: " + packMsg);
                res.Failed++;
                continue;
            }

            L("    OK - " + packMsg);
            updated.Add(entry);
            res.Updated++;
        }

        // --- Xuat goi delta ---
        if (updated.Count > 0)
        {
            string deltaPath = Path.Combine(_store.RootDir, $"Update_{DateTime.Now:yyyy_MM_dd}.zip");
            res.DeltaPackage = DriverRepositoryUpdater.ExportDeltaPackage(_store, updated, deltaPath, log);
            if (!string.IsNullOrWhiteSpace(res.DeltaPackage))
            {
                L($"Da tao goi delta: {res.DeltaPackage}");
            }
        }

        res.Success = res.Errors.Count == 0;
        res.Message = $"Cap nhat xong: {res.Updated} moi, {res.Skipped} bo qua, {res.Failed} that bai.";
        return res;
    }

    /// <summary>Tai file tu Catalog.</summary>
    private async Task<bool> DownloadAsync(string url, string destPath, Action<string>? log, CancellationToken ct)
    {
        try
        {
            using var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = true };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 Danny/5.7");

            using var resp = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                log?.Invoke($"      HTTP {(int)resp.StatusCode}");
                return false;
            }

            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await src.CopyToAsync(dst, ct).ConfigureAwait(false);

            long size = new FileInfo(destPath).Length;
            log?.Invoke($"      Da tai {size / 1024.0:F1} KB.");
            return size > 0;
        }
        catch (Exception ex)
        {
            log?.Invoke("      Loi tai: " + ex.Message);
            return false;
        }
    }

    private static string Truncate(string s, int n)
        => string.IsNullOrEmpty(s) ? "" : (s.Length <= n ? s : s.Substring(0, n) + "...");
}
