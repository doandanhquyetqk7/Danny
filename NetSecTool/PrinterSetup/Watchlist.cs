using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NetSecTool;

/// <summary>
/// Mot dong trong watchlist.json - danh sach driver can theo doi cap nhat.
///
/// <para> watchlist.json chi dung khi may co Internet (may ky thuat).
/// Tren may air-gapped, file nay chi de tham khao - khong co tac dong gi
/// tu dong len mang.</para>
/// </summary>
public sealed class WatchlistEntry
{
    /// <summary>Khoa duy nhat, khop voi manifest.json.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    /// <summary>Ten hien thi.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>Nhom: USB_Dedicated | LAN_Universal.</summary>
    [JsonPropertyName("group")]
    public string Group { get; set; } = "LAN_Universal";

    /// <summary>Kien truc: x64 | x86.</summary>
    [JsonPropertyName("arch")]
    public string Arch { get; set; } = "x64";

    /// <summary>
    /// Tu khoa tim kiem tren Microsoft Update Catalog.
    /// Nhom LAN_Universal: ten hieu (Ricoh, HP, Canon...)
    /// Nhom USB_Dedicated: tu khoa hoac Hardware ID can tim.
    /// </summary>
    [JsonPropertyName("search_keyword")]
    public string SearchKeyword { get; set; } = "";

    /// <summary>Hardware ID dung de tim driver rieng trong Catalog (nhom USB).</summary>
    [JsonPropertyName("hardware_ids")]
    public List<string> HardwareIds { get; set; } = new();

    /// <summary>Link tai thang tu Microsoft Update Catalog - uu tien hon SearchKeyword.</summary>
    [JsonPropertyName("direct_url")]
    public string DirectUrl { get; set; } = "";

    /// <summary>
    /// false = KHONG cap nhat tu dong (dung cho dong may cu dang chay on dinh,
    /// vi du Canon LBP2900). Chi cap nhat khi co lenh thuong cong.
    /// </summary>
    [JsonPropertyName("auto_update")]
    public bool AutoUpdate { get; set; } = true;

    /// <summary>Pin phien ban cu the - khi co gia tri, bo qua moi phien ban moi hon.</summary>
    [JsonPropertyName("pin_version")]
    public string PinVersion { get; set; } = "";

    /// <summary>Ghi chu.</summary>
    [JsonPropertyName("note")]
    public string Note { get; set; } = "";
}
