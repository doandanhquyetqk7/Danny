using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NetSecTool;

/// <summary>Ket qua cap nhat kho driver.</summary>
public sealed class DriverUpdateResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public string DeltaPackage { get; set; } = "";
    public readonly List<string> Steps = new();
    public readonly List<string> Errors = new();
    public readonly List<string> Warnings = new();
}

/// <summary>
/// Module 4 - Cap nhat kho driver offline (CHAY TREN MAY KY THUAT CO INTERNET).
///
/// <para>QUY TRINH 5 BUOC:</para>
/// <code>
/// 1. Fetch   - truy van Microsoft Update Catalog, loc theo kien truc + ngay
///              phat hanh moi nhat, tai file .cab vao Staging/
/// 2. Extract - expand.exe -F:* &lt;file.cab&gt; &lt;Staging_Temp&gt;
///              (7z.exe neu la .exe)
/// 3. Version Diff - doc DriverVer trong .inf, so sanh manifest.json.
///              Chi tiep tuc neu co phien ban MOI HON.
/// 4. Security Gate - kiem tra chu ky so .cat bang Get-AuthenticodeSignature
///              (chi chap nhan Valid) + quet Windows Defender (MpCmdRun.exe)
/// 5. Index &amp; Pack - chuyen ban cu vao Archive/, chep ban moi vao Drivers/,
///              tinh lai SHA-256, cap nhat manifest.json, xuat goi Delta Update
/// </code>
///
/// <para>Tren may air-gapped, module nay KHONG chay - chi dung de tao goi
/// Delta Update roi mang sang.</para>
/// </summary>
public static class DriverRepositoryUpdater
{
    /// <summary>Dia chi goc Microsoft Update Catalog.</summary>
    public const string CatalogBaseUrl = "https://www.catalog.update.microsoft.com";

    /// <summary>Duong dan MpCmdRun.exe cua Windows Defender.</summary>
    public const string MpCmdRunRelative = @"Windows Defender\MpCmdRun.exe";

    // ==================================================================
    //  KIEM TRA MANG
    // ==================================================================

    /// <summary>Kiểm tra có Internet hay không (không chặn quá lâu).</summary>
    public static async Task<bool> IsOnlineAsync(CancellationToken ct = default)
    {
        try
        {
            using var handler = new HttpClientHandler { UseProxy = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(6) };
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));

            // Chi can phan giai ten may chu - khong tai ve noi dung
            var req = new HttpRequestMessage(HttpMethod.Head, "https://www.catalog.update.microsoft.com/");
            var resp = await client.SendAsync(req, cts.Token).ConfigureAwait(false);
            return resp.IsSuccessStatusCode || resp.StatusCode == System.Net.HttpStatusCode.Forbidden;
        }
        catch
        {
            return false;
        }
    }

    // ==================================================================
    //  BUOC 1: FETCH
    // ==================================================================

    /// <summary>
    /// Tim file driver moi tren Microsoft Update Catalog.
    ///
    /// <para>Catalog khong co API cong khai - phai POST form de lay danh sach
    /// ket qua roi trich xuat link tai.</para>
    /// </summary>
    public static async Task<List<CatalogResult>> SearchCatalogAsync(
        string keyword, string arch = "x64", CancellationToken ct = default)
    {
        var results = new List<CatalogResult>();
        try
        {
            using var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = true };
            using var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(30)
            };

            client.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Danny/5.7");

            // --- B1: tra ID cua Catalog ---
            var page = await client.GetStringAsync(CatalogBaseUrl + "/Search.aspx?q=" +
                Uri.EscapeDataString(keyword), ct).ConfigureAwait(false);

            var idMatch = Regex.Match(page, @"goToDetails[^""]*?(""[^""]+"")", RegexOptions.IgnoreCase);
            string catalogId = "";
            var m = Regex.Match(page, @"<a[^>]*onclick=""goToDetails\('([^']+)'""", RegexOptions.IgnoreCase);
            if (m.Success) catalogId = m.Groups[1].Value;
            else if (idMatch.Success) catalogId = idMatch.Groups[1].Value.Trim('"', '\'');

            if (string.IsNullOrWhiteSpace(catalogId)) return results;

            // --- B2: truy van danh sach update ---
            string payload =
                "<script type='text/javascript'>" +
                "var MaxQuery = 1000; var EnrollmentToolbarSearch = false;" +
                "var ServerSelection = 0; var IsAU = false;" +
                "var XmlRequest = false; var XPath = ''; var IsLocal = false;" +
                "var AllLanguages = true; var IsCompressed = false;" +
                "var TargetFilters = new Array();" +
                "var PrefixGuid = '';" +
                "</script>" +
                $"<input type='hidden' name='updateIDs' value='{catalogId}' />" +
                "<input type='hidden' name='content' value='' />" +
                "<input type='hidden' name='type' value='Software' />";

            var resp = await client.PostAsync(CatalogBaseUrl + "/Search.aspx?q=" +
                Uri.EscapeDataString(keyword), new StringContent(payload, Encoding.UTF8),
                ct).ConfigureAwait(false);

            string html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            // --- B3: trich xuat cac dong ket qua ---
            var rows = Regex.Matches(html,
                @"<tr[^>]*id=""[^""]*?goToDetails\('(?<id>[^']+)'"".*?</tr>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);

            foreach (Match row in rows)
            {
                string id = row.Groups["id"].Value;
                string title = StripHtml(row.Value);
                var dateMatch = Regex.Match(row.Value, @"\d{4}-\d{2}-\d{2}");
                string date = dateMatch.Success ? dateMatch.Value : "";

                results.Add(new CatalogResult
                {
                    UpdateId = id,
                    Title = title,
                    PublishDate = date,
                    Architecture = arch
                });
            }
        }
        catch
        {
            // Khong co mang / Catalog doi layout -> tra ve rong
        }

        return results;
    }

    /// <summary>Loai bo the HTML, rut gon chuoi.</summary>
    private static string StripHtml(string html)
    {
        try
        {
            string s = Regex.Replace(html, @"<[^>]+>", " ");
            s = System.Net.WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length > 300 ? s.Substring(0, 300) : s;
        }
        catch { return ""; }
    }

    // ==================================================================
    //  BUOC 2: EXTRACT
    // ==================================================================

    /// <summary>
    /// Giai nen file .cab (hoac .exe bang 7z) vao thu muc dich.
    /// </summary>
    public static (bool Ok, string Message) ExtractArchive(string archivePath, string destDir)
    {
        try
        {
            Directory.CreateDirectory(destDir);

            string ext = Path.GetExtension(archivePath).ToLowerInvariant();

            if (ext == ".cab")
            {
                var (ok, stdout, stderr) = DriverInstaller.RunProcess("expand.exe",
                    $"-F:* \"{archivePath}\" \"{destDir}\"", 120_000, CancellationToken.None);
                if (ok) return (true, $"Da giai nen .cab ({stdout.Trim()})");
                return (false, "expand.exe that bai: " + (stderr.Length > 0 ? stderr : stdout).Trim());
            }

            if (ext == ".exe" || ext == ".zip")
            {
                // Tim 7z.exe
                string sevenZip = LocateSevenZip();
                if (!string.IsNullOrWhiteSpace(sevenZip))
                {
                    var (ok7, out7, err7) = DriverInstaller.RunProcess(sevenZip,
                        $"x -y -o\"{destDir}\" \"{archivePath}\"", 180_000, CancellationToken.None);
                    if (ok7) return (true, "Da giai nen bang 7-Zip.");
                    return (false, "7z that bai: " + (err7.Length > 0 ? err7 : out7).Trim());
                }

                // Windows 11 co tar.exe, Windows 10 1813+ co bsdtar
                var (okT, outT, errT) = DriverInstaller.RunProcess("tar.exe",
                    $"-xf \"{archivePath}\" -C \"{destDir}\"", 180_000, CancellationToken.None);
                if (okT) return (true, "Da giai nen bang tar.exe.");

                return (false, "Khong co 7z.exe hoac tar.exe de giai nen " + ext);
            }

            return (false, "Dinh dang khong ho tro: " + ext);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>Tim 7z.exe tren may.</summary>
    private static string LocateSevenZip()
    {
        string[] candidates =
        {
            @"C:\Program Files\7-Zip\7z.exe",
            @"C:\Program Files (x86)\7-Zip\7z.exe"
        };
        foreach (string c in candidates)
            if (File.Exists(c)) return c;

        try
        {
            var (ok, stdout, _) = DriverInstaller.RunProcess("where.exe", "7z.exe", 10_000, CancellationToken.None);
            if (ok)
            {
                string first = stdout.Split('\n')[0].Trim();
                if (File.Exists(first)) return first;
            }
        }
        catch { }
        return "";
    }

    // ==================================================================
    //  BUOC 3: VERSION DIFF
    // ==================================================================

    /// <summary>
    /// Doc truong DriverVer tu file .inf.
    ///
    /// <para>Format: <c>DriverVer=MM/DD/YYYY,1.0.0.0</c>. Neu khong doc
    /// duoc tra ve chuoi rong.</para>
    /// </summary>
    public static string ReadDriverVersion(string infPath)
    {
        try
        {
            foreach (string line in File.ReadLines(infPath))
            {
                var m = Regex.Match(line, @"^\s*DriverVer\s*=\s*(?<ver>[^,\r\n]+)",
                    RegexOptions.IgnoreCase);
                if (m.Success) return m.Groups["ver"].Value.Trim();
            }
        }
        catch { }
        return "";
    }

    /// <summary>
    /// So sanh hai chuoi phien ban driver.
    ///
    /// <para>Format "MM/dd/yyyy,1.0.0.0" - so sanh ngay thang truoc, sau do
    /// so sanh phan con lai theo tung thanh phan so.</para>
    /// </summary>
    public static int CompareDriverVersions(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a)) return -1;
        if (string.IsNullOrWhiteSpace(b)) return 1;

        string[] pa = a.Split(',');
        string[] pb = b.Split(',');

        // --- Ngay thang ---
        if (DateTime.TryParse(pa[0].Trim(), out DateTime da) &&
            DateTime.TryParse(pb[0].Trim(), out DateTime db))
        {
            if (da != db) return da.CompareTo(db);
        }
        else
        {
            // So sanh chuoi fallback
            int cmp = string.Compare(pa[0].Trim(), pb[0].Trim(), StringComparison.OrdinalIgnoreCase);
            if (cmp != 0) return cmp;
        }

        // --- Phan con lai (1.0.0.0) ---
        string[] va = pa.Length > 1 ? pa[1].Trim().Split('.') : new[] { "0" };
        string[] vb = pb.Length > 1 ? pb[1].Trim().Split('.') : new[] { "0" };

        int len = Math.Max(va.Length, vb.Length);
        for (int i = 0; i < len; i++)
        {
            int xa = i < va.Length && int.TryParse(va[i], out int t1) ? t1 : 0;
            int xb = i < vb.Length && int.TryParse(vb[i], out int t2) ? t2 : 0;
            if (xa != xb) return xa.CompareTo(xb);
        }

        return 0;
    }

    // ==================================================================
    //  BUOC 4: SECURITY GATE
    // ==================================================================

    /// <summary>
    /// Kiem duyet an toan bat buoc truoc khi dua driver vao kho:
    ///   4a. Chu ky so .cat phai co trang thai Valid
    ///   4b. Quet thu muc tam bang Windows Defender
    /// </summary>
    public static (bool Ok, string Message) SecurityGate(string driverDir, Action<string>? log = null)
    {
        void L(string m) { log?.Invoke(m); }

        // --- 4a: chu ky so ---
        L("Kiem tra chu ky so Authenticode...");
        string[] catFiles = Directory.Exists(driverDir)
            ? Directory.GetFiles(driverDir, "*.cat", SearchOption.AllDirectories)
            : Array.Empty<string>();

        if (catFiles.Length == 0)
        {
            L("  Canh bao: khong tim thay file .cat trong thu muc driver.");
            return (false, "Khong tim thay file .cat - khong the xac nhan chu ky so WHQL.");
        }

        bool allValid = true;
        var details = new List<string>();

        foreach (string cat in catFiles)
        {
            string ps = $@"
$s = Get-AuthenticodeSignature -LiteralPath '{cat}'
Write-Output $s.Status
Write-Output $s.SignerCertificate.Subject";

            var (ok, stdout, stderr) = DriverInstaller.RunProcess("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -Command \"{ps}\"", 45_000, CancellationToken.None);

            if (!ok)
            {
                allValid = false;
                details.Add($"{Path.GetFileName(cat)}: khong doc duoc chu ky so");
                continue;
            }

            string[] lines = stdout.Split('\n');
            string status = lines.Length > 0 ? lines[0].Trim() : "";
            string subject = lines.Length > 1 ? lines[1].Trim() : "";

            if (string.Equals(status, "Valid", StringComparison.OrdinalIgnoreCase))
            {
                L($"  OK - {Path.GetFileName(cat)}: Valid ({Truncate(subject, 60)})");
                details.Add($"{Path.GetFileName(cat)}: Valid");
            }
            else
            {
                allValid = false;
                L($"  [LOI] {Path.GetFileName(cat)}: trang thai = {status}");
                details.Add($"{Path.GetFileName(cat)}: {status}");
            }
        }

        if (!allValid)
        {
            return (false, "Chu ky so khong hop le: " + string.Join("; ", details));
        }

        // --- 4b: quet Windows Defender ---
        L("Quet Windows Defender thu muc staging...");
        string mpCmdRun = LocateMpCmdRun();
        if (string.IsNullOrWhiteSpace(mpCmdRun))
        {
            L("  Canh bao: khong tim thay MpCmdRun.exe - bo qua quet virus.");
            return (true, "Chu ky so hop le (khong quet duoc vi khong co Windows Defender).");
        }

        var (okScan, outScan, errScan) = DriverInstaller.RunProcess(mpCmdRun,
            $"-Scan -ScanType 3 -File \"{driverDir}\"", 300_000, CancellationToken.None);

        // Defender exit code 0 = khong phat hien, 2 = phat hien malware
        if (okScan)
        {
            L("  OK - Windows Defender khong phat hien gi.");
            return (true, "Kiem duyet an toan thanh cong.");
        }

        string scanMsg = (errScan.Length > 0 ? errScan : outScan).Trim();
        L("  [CANH BAO] Defender bao: " + scanMsg);
        return (false, "Windows Defender khong hoan tat quet: " + scanMsg);
    }

    /// <summary>Tim MpCmdRun.exe cua Windows Defender.</summary>
    private static string LocateMpCmdRun()
    {
        try
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string[] candidates =
            {
                Path.Combine(pf, MpCmdRunRelative),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), MpCmdRunRelative)
            };
            foreach (string c in candidates)
                if (File.Exists(c)) return c;
        }
        catch { }
        return "";
    }

    private static string Truncate(string s, int n)
        => string.IsNullOrEmpty(s) ? "" : (s.Length <= n ? s : s.Substring(0, n) + "...");

    // ==================================================================
    //  BUOC 5: INDEX & PACK
    // ==================================================================

    /// <summary>
    /// Chuyen ban driver cu vao Archive/, chep ban moi vao Drivers/,
    /// tinh lai SHA-256 va cap nhat manifest.json.
    /// </summary>
    public static (bool Ok, string Message, string Sha256) IndexAndPack(
        DriverStore store, DriverManifestEntry entry, string newDriverDir,
        Action<string>? log = null)
    {
        void L(string m) { log?.Invoke(m); }

        try
        {
            store.EnsureDirectories();

            // --- Giai nen driver moi vao thu muc dich ---
            string targetDir = Path.Combine(store.DriversDir, entry.Id);
            if (Directory.Exists(targetDir))
            {
                // Luu ban cu vao Archive de rollback
                string archiveDir = Path.Combine(store.ArchiveDir,
                    $"{entry.Id}_{DateTime.Now:yyyyMMdd_HHmmss}");
                L($"  Luu ban cu vao Archive: {archiveDir}");
                Directory.CreateDirectory(Path.GetDirectoryName(archiveDir)!);
                Directory.Move(targetDir, archiveDir);
            }

            // Copy driver moi
            L($"  Chep driver moi vao: {targetDir}");
            CopyDirectory(newDriverDir, targetDir);

            // --- Tim file .inf moi ---
            string[] infs = Directory.Exists(targetDir)
                ? Directory.GetFiles(targetDir, "*.inf", SearchOption.AllDirectories)
                : Array.Empty<string>();

            if (infs.Length == 0)
            {
                return (false, "Khong tim thay file .inf trong driver moi da giai nen.", "");
            }

            string infPath = infs[0];

            // --- Doc version moi ---
            string newVer = ReadDriverVersion(infPath);
            L($"  DriverVer moi: {newVer}");

            // --- Tinh SHA-256 ---
            string sha = DriverInstaller.ComputeSha256(infPath);
            L($"  SHA-256 moi: {(sha.Length > 16 ? sha.Substring(0, 16) + "..." : sha)}");

            // --- Cap nhat manifest ---
            var manifest = store.LoadManifest();
            int idx = manifest.FindIndex(m => string.Equals(m.Id, entry.Id, StringComparison.OrdinalIgnoreCase));

            string relPath = "Drivers\\" + entry.Id + "\\" + Path.GetFileName(infPath);

            if (idx >= 0)
            {
                manifest[idx].DriverVer = newVer;
                manifest[idx].InfPath = relPath;
                manifest[idx].Sha256 = sha;
            }
            else
            {
                entry.DriverVer = newVer;
                entry.InfPath = relPath;
                entry.Sha256 = sha;
                manifest.Add(entry);
            }

            store.SaveManifest(manifest);
            L("  OK - da cap nhat manifest.json.");

            return (true, $"Da cap nhat driver {entry.Id} (version {newVer}).", sha);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, "");
        }
    }

    /// <summary>Copy thu muc (de quy) - bo qua file dang khoa.</summary>
    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);

        foreach (string f in Directory.GetFiles(src))
        {
            try
            {
                string target = Path.Combine(dst, Path.GetFileName(f));
                File.Copy(f, target, true);
            }
            catch { }
        }

        foreach (string d in Directory.GetDirectories(src))
        {
            try
            {
                CopyDirectory(d, Path.Combine(dst, Path.GetFileName(d)));
            }
            catch { }
        }
    }

    // ==================================================================
    //  XUAT GOI DELTA UPDATE
    // ==================================================================

    /// <summary>
    /// Tao goi Delta Update chi gom cac driver MOI + manifest.json.
    /// Mang duoc sang may air-gapped de ap dung bang tay.
    /// </summary>
    public static string ExportDeltaPackage(DriverStore store, IEnumerable<DriverManifestEntry> updatedEntries,
        string outputPath, Action<string>? log = null)
    {
        void L(string m) { log?.Invoke(m); }

        try
        {
            var entries = updatedEntries.ToList();
            if (entries.Count == 0) return "";

            string stageDir = Path.Combine(store.StagingDir,
                $"Delta_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(stageDir);

            // --- Copy driver moi ---
            foreach (var e in entries)
            {
                string src = Path.Combine(store.DriversDir, e.Id);
                if (!Directory.Exists(src)) continue;
                CopyDirectory(src, Path.Combine(stageDir, "Drivers", e.Id));
                L($"  Da chep driver: {e.Id}");
            }

            // --- manifest.json (chi cac dong da cap nhat) ---
            var manifest = store.LoadManifest();
            var subset = manifest
                .Where(m => entries.Any(e => string.Equals(e.Id, m.Id, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            File.WriteAllText(Path.Combine(stageDir, "manifest.json"),
                System.Text.Json.JsonSerializer.Serialize(subset,
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

            // --- watchlist.json ---
            var watchlist = store.LoadWatchlist();
            if (watchlist.Count > 0)
            {
                File.WriteAllText(Path.Combine(stageDir, "watchlist.json"),
                    System.Text.Json.JsonSerializer.Serialize(watchlist,
                        new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }

            // --- Tao file ZIP ---
            string zipPath = outputPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? outputPath
                : outputPath + ".zip";

            if (File.Exists(zipPath)) File.Delete(zipPath);
            System.IO.Compression.ZipFile.CreateFromDirectory(stageDir, zipPath,
                System.IO.Compression.CompressionLevel.Optimal, false);

            L($"  OK - da tao goi delta: {zipPath}");
            return zipPath;
        }
        catch (Exception ex)
        {
            log?.Invoke("Loi tao goi delta: " + ex.Message);
            return "";
        }
    }
}

/// <summary>Ket qua tim kiem tren Microsoft Update Catalog.</summary>
public sealed class CatalogResult
{
    public string UpdateId { get; set; } = "";
    public string Title { get; set; } = "";
    public string PublishDate { get; set; } = "";
    public string Architecture { get; set; } = "x64";

    /// <summary>Link tai truc tiep tu Catalog.</summary>
    public string DownloadUrl =>
        DriverRepositoryUpdater.CatalogBaseUrl + "/Download.aspx?updateID=" + UpdateId;
}
