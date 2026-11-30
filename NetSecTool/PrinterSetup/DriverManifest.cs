using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NetSecTool;

/// <summary>
/// Mot dong trong kho driver offline (manifest.json).
///
/// <para> Moi dong mo ta MOT driver:
///   • nhom USB_Dedicated  - driver rieng cho may in USB (Canon LBP2900...)
///   • nhom LAN_Universal  - driver PCL6 Universal cho may photocopy/may in LAN</para>
///
/// <para> File manifest.json duoc dat o canh phan mem, sua tay duoc ma KHONG
/// can bien dich lai. Driver duoc luu o duoi dang file goc (.inf/.cat/.dll/.sys)
/// de giu nguyen chu ky so WHQL.</para>
/// </summary>
public sealed class DriverManifestEntry
{
    /// <summary>Khoa duy nhat, dung de tham chieu trong log va lenh cuoi.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    /// <summary>Ten hien thi cua driver.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>Nhom driver: USB_Dedicated | LAN_Universal.</summary>
    [JsonPropertyName("group")]
    public string Group { get; set; } = "LAN_Universal";

    /// <summary>Kien truc: x64 | x86 | x64_arm64.</summary>
    [JsonPropertyName("arch")]
    public string Arch { get; set; } = "x64";

    /// <summary>Loai ket noi: USB | LAN.</summary>
    [JsonPropertyName("connection")]
    public string Connection { get; set; } = "LAN";

    /// <summary>Phien ban driver, dinh dang "MM/dd/yyyy,1.0.0.0".</summary>
    [JsonPropertyName("driver_ver")]
    public string DriverVer { get; set; } = "";

    /// <summary>Danh sach Hardware ID (VID/PID) de nhan dien may in USB.</summary>
    [JsonPropertyName("hardware_ids")]
    public List<string> HardwareIds { get; set; } = new();

    /// <summary>Tu khoa trong ten model de nhan dien may in LAN qua SNMP.</summary>
    [JsonPropertyName("snmp_keywords")]
    public List<string> SnmpKeywords { get; set; } = new();

    /// <summary>Duong dan tuong doi toi file .inf trong thu muc phat hanh.</summary>
    [JsonPropertyName("inf_path")]
    public string InfPath { get; set; } = "";

    /// <summary>Ten driver dang ky trong Print Spooler (dung cho Add-PrinterDriver).</summary>
    [JsonPropertyName("driver_model_name")]
    public string DriverModelName { get; set; } = "";

    /// <summary>SHA-256 cua file .inf - dung de kiem tra toan ven.</summary>
    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";

    /// <summary>Ten hien thi cua may in se tao (neu rong thi dung DriverModelName).</summary>
    [JsonPropertyName("printer_name")]
    public string PrinterName { get; set; } = "";

    /// <summary>Ghi chu cho nguoi van hanh.</summary>
    [JsonPropertyName("note")]
    public string Note { get; set; } = "";

    /// <summary>Driver co con duoc theo doi cap nhat hay khong.</summary>
    [JsonIgnore]
    public bool IsUsbGroup =>
        string.Equals(Group, "USB_Dedicated", StringComparison.OrdinalIgnoreCase);

    /// <summary>Duong dan .inf tuyet doi.</summary>
    public string ResolveInfPath(string rootDir)
    {
        if (string.IsNullOrWhiteSpace(InfPath)) return "";
        return System.IO.Path.Combine(rootDir, InfPath.Replace('\\', System.IO.Path.DirectorySeparatorChar));
    }
}
