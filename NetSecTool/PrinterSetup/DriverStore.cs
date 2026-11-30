using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetSecTool;

/// <summary>
/// Kho driver offline cua tab "CAI MAY IN 1 CHAM".
///
/// <para>Cau truc thu muc canh phan mem:</para>
/// <code>
/// manifest.json          bang anh xa HardwareID / SNMP -&gt; Driver + SHA-256
/// watchlist.json         danh sach theo doi cap nhat driver
/// Drivers\               loi driver goc (.inf/.cat/.dll/.sys) - giu chu ky WHQL
/// Archive\               ban driver cu de rollback
/// Staging\               thu muc tam khi tai & kiem duyet driver moi
/// Logs\                  nhat ky cai dat + file backup Registry (.reg)
/// </code>
///
/// <para> KHONG luu file cai dat .exe - chi luu loi driver goc de giu nguyen
/// chu ky so (WHQL).</para>
/// </summary>
public sealed class DriverStore
{
    public const string ManifestFileName = "manifest.json";
    public const string WatchlistFileName = "watchlist.json";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Thu muc goc cua phan mem (noi chua manifest.json).</summary>
    public string RootDir { get; }

    public string ManifestPath => Path.Combine(RootDir, ManifestFileName);
    public string WatchlistPath => Path.Combine(RootDir, WatchlistFileName);
    public string DriversDir => Path.Combine(RootDir, "Drivers");
    public string ArchiveDir => Path.Combine(RootDir, "Archive");
    public string StagingDir => Path.Combine(RootDir, "Staging");
    public string LogsDir => Path.Combine(RootDir, "Logs");

    public DriverStore(string? rootDir = null)
    {
        RootDir = string.IsNullOrWhiteSpace(rootDir)
            ? AppContext.BaseDirectory
            : rootDir!;
    }

    // ==================================================================
    //  TAO THU MUC CANH BAN
    // ==================================================================

    /// <summary>Dam bao cac thu muc canh ban ton tai.</summary>
    public void EnsureDirectories()
    {
        foreach (string d in new[] { DriversDir, ArchiveDir, StagingDir, LogsDir })
        {
            try { Directory.CreateDirectory(d); } catch { }
        }
    }

    // ==================================================================
    //  DOC / GHI MANIFEST
    // ==================================================================

    /// <summary>Doc manifest.json. Neu file khong ton tai tra ve danh sach rong.</summary>
    public List<DriverManifestEntry> LoadManifest()
    {
        try
        {
            if (!File.Exists(ManifestPath)) return new List<DriverManifestEntry>();
            string json = File.ReadAllText(ManifestPath);
            var list = JsonSerializer.Deserialize<List<DriverManifestEntry>>(json, JsonOpts);
            return list ?? new List<DriverManifestEntry>();
        }
        catch
        {
            return new List<DriverManifestEntry>();
        }
    }

    /// <summary>Ghi manifest.json (dung sau khi cap nhat kho driver).</summary>
    public void SaveManifest(List<DriverManifestEntry> entries)
    {
        EnsureDirectories();
        string json = JsonSerializer.Serialize(entries, JsonOpts);
        File.WriteAllText(ManifestPath, json);
    }

    // ==================================================================
    //  DOC / GHI WATCHLIST
    // ==================================================================

    /// <summary>Doc watchlist.json. Neu file khong ton tai tra ve danh sach rong.</summary>
    public List<WatchlistEntry> LoadWatchlist()
    {
        try
        {
            if (!File.Exists(WatchlistPath)) return new List<WatchlistEntry>();
            string json = File.ReadAllText(WatchlistPath);
            var list = JsonSerializer.Deserialize<List<WatchlistEntry>>(json, JsonOpts);
            return list ?? new List<WatchlistEntry>();
        }
        catch
        {
            return new List<WatchlistEntry>();
        }
    }

    /// <summary>Ghi watchlist.json.</summary>
    public void SaveWatchlist(List<WatchlistEntry> entries)
    {
        EnsureDirectories();
        string json = JsonSerializer.Serialize(entries, JsonOpts);
        File.WriteAllText(WatchlistPath, json);
    }

    // ==================================================================
    //  TIM KIEM
    // ==================================================================

    /// <summary>
    /// Tim driver phu hop voi danh sach Hardware ID cua may in USB.
    ///
    /// <para>So khop khong phan biet hoa thuong: "USBPRINT\\CANONLBP2900" se
    /// khop voi "USBPRINT\\CANONLBP2900" va nguoc lai. Mot Hardware ID trong
    /// manifest co the chua nhieu dong (VID/PID + chuoi goc).</para>
    /// </summary>
    public DriverManifestEntry? FindByHardwareId(string? hardwareId)
    {
        if (string.IsNullOrWhiteSpace(hardwareId)) return null;
        string needle = hardwareId.Trim();

        foreach (var e in LoadManifest())
        {
            foreach (string hid in e.HardwareIds)
            {
                if (string.IsNullOrWhiteSpace(hid)) continue;
                if (hid.Equals(needle, StringComparison.OrdinalIgnoreCase)) return e;
                if (needle.Contains(hid, StringComparison.OrdinalIgnoreCase)) return e;
                if (hid.Contains(needle, StringComparison.OrdinalIgnoreCase)) return e;
            }
        }
        return null;
    }

    /// <summary>
    /// Tim driver phu hop voi ten model tra ve tu SNMP (may in LAN).
    ///
    /// <para>So khop khong phan biet hoa thuong va bo qua khoang trang,
    /// vi du "RICOH PCL6 UniversalDriver V4.36" khop tu khoa "RICOH".</para>
    /// </summary>
    public DriverManifestEntry? FindBySnmpDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        string desc = description.Trim();

        foreach (var e in LoadManifest())
        {
            foreach (string kw in e.SnmpKeywords)
            {
                if (string.IsNullOrWhiteSpace(kw)) continue;
                if (desc.Contains(kw.Trim(), StringComparison.OrdinalIgnoreCase)) return e;
            }
        }
        return null;
    }

    /// <summary>Tra ve tat ca cac dong cua manifest, kem duong dan .inf tuy doi da resolve.</summary>
    public List<(DriverManifestEntry Entry, string InfPath)> ListWithPaths()
    {
        var result = new List<(DriverManifestEntry, string)>();
        foreach (var e in LoadManifest())
        {
            string p = e.ResolveInfPath(RootDir);
            result.Add((e, p));
        }
        return result;
    }
}
