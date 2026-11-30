using System;
using System.Collections.Generic;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetSecTool;

/// <summary>Ket qua nhan dien mot thiet bi in.</summary>
public sealed class PrinterDevice
{
    /// <summary>Ten hien thi (model).</summary>
    public string Model { get; set; } = "";

    /// <summary>Loai ket noi: USB | LAN.</summary>
    public string Connection { get; set; } = "";

    /// <summary>Dia chi IP (chi voi may in LAN).</summary>
    public string IpAddress { get; set; } = "";

    /// <summary>Hardware ID (chi voi may in USB).</summary>
    public string HardwareId { get; set; } = "";

    /// <summary>Ten thiet bi trong WMI.</summary>
    public string DeviceName { get; set; } = "";

    /// <summary>
    /// Ma loi ConfigManagerErrorCode cua WMI.
    /// 28 = chua co driver, 0 = da co driver san.
    /// </summary>
    public int ErrorCode { get; set; }

    /// <summary>Ten driver da duoc gan (neu co).</summary>
    public string InstalledDriver { get; set; } = "";

    /// <summary>Co san sang khong (da co driver chua).</summary>
    public bool HasDriver => ErrorCode != 28 && !string.IsNullOrWhiteSpace(InstalledDriver);

    /// <summary>Chu thich mo ta ngan gon cho bang giao dien.</summary>
    public string DisplayLine =>
        Connection == "LAN"
            ? $"[LAN] {Model}  ({IpAddress})"
            : $"[USB] {Model}  ({(string.IsNullOrWhiteSpace(HardwareId) ? DeviceName : HardwareId)})";
}

/// <summary>Ket qua quet mot dai IP LAN.</summary>
public sealed class LanScanResult
{
    public List<PrinterDevice> Printers { get; } = new();
    public int HostsScanned { get; set; }
    public int HostsAlive { get; set; }
    public TimeSpan Elapsed { get; set; }
}

/// <summary>
/// Module 1 - Tu dong nhan dien thiet bi in (USB + LAN).
///
/// <para>USB: truy van WMI Win32_PnPEntity, loc PNPClass='Printer' hoac
/// ConfigManagerErrorCode=28 (chua co driver), trich xuat HardwareID va doi
/// chieu voi manifest.json.</para>
///
/// <para>LAN: quet da luong dia chi IP noi bo qua cong TCP 9100 (RAW printing)
/// de tim nhanh thiet bi, roi gui goi tin SNMP v1/v2c (UDP 161) truy van OID
/// hrDeviceDescr de lay ten model chinh xac.</para>
/// </summary>
public static class PrinterDetector
{
    // ==================================================================
    //  OID CHUAN DUNG DE DOC TEN MODEL MAY IN
    // ==================================================================
    /// <summary>hrDeviceDescr - ten model chinh xac cua thiet bi.</summary>
    public const string OidDeviceDescr = "1.3.6.1.2.1.25.3.2.1.3.1";
    /// <summary>sysDescr - thong tin du phong.</summary>
    public const string OidSysDescr = "1.3.6.1.2.1.1.1.0";

    /// <summary>Cong RAW printing (JetDirect).</summary>
    public const int RawPrintPort = 9100;
    /// <summary>Cong SNMP.</summary>
    public const int SnmpPort = 161;

    // ==================================================================
    //  MODULE 1A: NHAN DIEN MAY IN USB
    // ==================================================================

    /// <summary>
    /// Quet tat ca thiet bi in bang WMI (Win32_PnPEntity).
    ///
    /// <para>Loc theo PNPClass='Printer' hoac ConfigManagerErrorCode=28
    /// (thiet bi da gan nhung chua co driver).</para>
    /// </summary>
    public static List<PrinterDevice> DetectUsbPrinters()
    {
        var result = new List<PrinterDevice>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, DeviceID, PNPClass, HardwareID, ConfigManagerErrorCode, Service " +
                "FROM Win32_PnPEntity");

            using var results = searcher.Get();
            foreach (ManagementObject raw in results)
            {
                try
                {
                    using var obj = new ManagementObject(raw.Path.Path);
                    obj.Get();

                    string pnpClass = SafeStr(obj, "PNPClass");
                    string name = SafeStr(obj, "Name");
                    string service = SafeStr(obj, "Service");

                    int errCode = SafeInt(obj, "ConfigManagerErrorCode");

                    // Chi lay thiet bi la may in
                    bool isPrinter = string.Equals(pnpClass, "Printer", StringComparison.OrdinalIgnoreCase)
                                     || service.Equals("cupsd", StringComparison.OrdinalIgnoreCase)
                                     || name.Contains("Printer", StringComparison.OrdinalIgnoreCase)
                                     || name.Contains("Máy in", StringComparison.OrdinalIgnoreCase)
                                     || name.Contains("may in", StringComparison.OrdinalIgnoreCase);

                    if (!isPrinter) continue;

                    var dev = new PrinterDevice
                    {
                        Model = name,
                        DeviceName = SafeStr(obj, "DeviceID"),
                        Connection = "USB",
                        ErrorCode = errCode,
                        InstalledDriver = SafeStr(obj, "Service"),
                        HardwareId = ExtractHardwareId(obj)
                    };

                    result.Add(dev);
                }
                catch
                {
                    // Bo qua tung thiet bi loi - van tiep tuc quet
                }
            }
        }
        catch
        {
            // WMI khong hoat dong - tra ve danh sach rong
        }

        return result;
    }

    /// <summary>Trich xuat Hardware ID dau tien tu mang HardwareID (chuoi tach boi ';').</summary>
    private static string ExtractHardwareId(ManagementObject obj)
    {
        try
        {
            object? raw = obj["HardwareID"];
            if (raw == null) return "";

            if (raw is string[] arr)
            {
                foreach (string s in arr)
                {
                    if (!string.IsNullOrWhiteSpace(s)) return s.Split(';')[0].Trim();
                }
            }

            string text = raw.ToString() ?? "";
            foreach (string part in text.Split(';'))
            {
                if (!string.IsNullOrWhiteSpace(part)) return part.Trim();
            }
            return text.Trim();
        }
        catch
        {
            return "";
        }
    }

    // ==================================================================
    //  MODULE 1B: QUET DAU IP LAN
    // ==================================================================

    /// <summary>
    /// Quet da luong dia chi IP noi bo, tim may in qua cong TCP 9100.
    /// </summary>
    /// <param name="startIp">Dau dai (VD "192.168.1.1").</param>
    /// <param name="endIp">Cuoi dai (VD "192.168.1.254").</param>
    /// <param name="port">Cong RAW printing (mac dinh 9100).</param>
    /// <param name="timeoutMs">Thoi gian cho moi ket noi (mac dinh 250 ms).</param>
    /// <param name="maxParallel">So host quet song song (mac dinh 64).</param>
    /// <param name="ct">Token huy.</param>
    public static async Task<LanScanResult> ScanLanRangeAsync(
        string startIp, string endIp, int port = RawPrintPort, int timeoutMs = 250,
        int maxParallel = 64, CancellationToken ct = default)
    {
        var res = new LanScanResult();
        var sw = System.Diagnostics.Stopwatch.StartNew();

        if (!IPAddress.TryParse(startIp, out IPAddress? start) ||
            !IPAddress.TryParse(endIp, out IPAddress? end))
        {
            res.Elapsed = sw.Elapsed;
            return res;
        }

        byte[] s = start.GetAddressBytes();
        byte[] e = end.GetAddressBytes();
        if (s.Length != 4 || e.Length != 4) { res.Elapsed = sw.Elapsed; return res; }

        long startVal = (long)s[0] << 24 | (long)s[1] << 16 | (long)s[2] << 8 | s[3];
        long endVal = (long)e[0] << 24 | (long)e[1] << 16 | (long)e[2] << 8 | e[3];
        if (endVal < startVal) { res.Elapsed = sw.Elapsed; return res; }

        var semaphore = new SemaphoreSlim(maxParallel);
        var alive = new List<string>();
        var tasks = new List<Task>();

        for (long v = startVal; v <= endVal; v++)
        {
            if (ct.IsCancellationRequested) break;

            var ip = new IPAddress(new[]
            {
                (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v
            }).ToString();

            res.HostsScanned++;

            tasks.Add(Task.Run(async () =>
            {
                await semaphore.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if (await IsPortOpenAsync(ip, port, timeoutMs, ct).ConfigureAwait(false))
                    {
                        lock (alive) alive.Add(ip);
                    }
                }
                catch { }
                finally { semaphore.Release(); }
            }, ct));
        }

        try { await Task.WhenAll(tasks).ConfigureAwait(false); }
        catch { }

        res.HostsAlive = alive.Count;

        // --- Buoc 2: doc ten model qua SNMP ---
        foreach (string ip in alive)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                string desc = await SnmpClient.GetStringAsync(ip, OidDeviceDescr, ct).ConfigureAwait(false)
                              ?? await SnmpClient.GetStringAsync(ip, OidSysDescr, ct).ConfigureAwait(false)
                              ?? "";

                res.Printers.Add(new PrinterDevice
                {
                    Model = string.IsNullOrWhiteSpace(desc) ? "Thiet bi in (RAW 9100)" : desc,
                    Connection = "LAN",
                    IpAddress = ip,
                    DeviceName = ip,
                    ErrorCode = 0,
                    InstalledDriver = ""
                });
            }
            catch
            {
                res.Printers.Add(new PrinterDevice
                {
                    Model = "Thiet bi in (RAW 9100)",
                    Connection = "LAN",
                    IpAddress = ip,
                    DeviceName = ip,
                    ErrorCode = 0,
                    InstalledDriver = ""
                });
            }
        }

        res.Elapsed = sw.Elapsed;
        return res;
    }

    /// <summary>Mo ket noi TCP toi cong de kiem tra host co song hay khong.</summary>
    private static async Task<bool> IsPortOpenAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        using var client = new TcpClient();
        try
        {
            var connect = client.ConnectAsync(host, port);
            var completed = await Task.WhenAny(connect, Task.Delay(timeoutMs, ct)).ConfigureAwait(false);
            if (completed != connect) return false;
            if (connect.IsFaulted) return false;
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Tu dong nhan dien subnet hien tai de quet LAN.
    /// </summary>
    /// <returns>Tuple (startIp, endIp). Neu khong xac dinh duoc tra ve rong.</returns>
    public static (string Start, string End) GuessCurrentSubnet()
    {
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                    if (IPAddress.IsLoopback(ua.Address)) continue;

                    IPAddress ip = ua.Address;
                    byte[] b = ip.GetAddressBytes();

                    // Lop /24 mac dinh - an toan, khong qua lan rong
                    string start = $"{b[0]}.{b[1]}.{b[2]}.1";
                    string end = $"{b[0]}.{b[1]}.{b[2]}.254";
                    return (start, end);
                }
            }
        }
        catch { }
        return ("", "");
    }

    // ==================================================================
    //  DOC PROPERTY WMI AN TOAN
    // ==================================================================

    private static string SafeStr(ManagementBaseObject o, string name)
    {
        try { return o[name]?.ToString() ?? ""; }
        catch { return ""; }
    }

    private static int SafeInt(ManagementBaseObject o, string name)
    {
        try
        {
            object? v = o[name];
            return v == null ? 0 : Convert.ToInt32(v);
        }
        catch { return 0; }
    }
}
