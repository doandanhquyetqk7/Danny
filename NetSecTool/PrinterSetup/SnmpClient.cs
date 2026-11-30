using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetSecTool;

/// <summary>
/// Client SNMP v1/v2c toi giong - dung de doc ten model may in LAN.
///
/// <para>Viet thuan bang C# (kh dung thu vien ngoai) de ban phan phoi
/// khong can them dependency gi va chay duoc tren may air-gapped.</para>
///
/// <para> Chi doc (GetRequest) - khong bao gio phat truc tiep (SetRequest).</para>
/// </summary>
public static class SnmpClient
{
    /// <summary>Community string mac dinh.</summary>
    public const string DefaultCommunity = "public";

    // OID chuan: 1.3.6.1.2.1.1.x
    private static readonly byte[] OidSysDescrPrefix = { 0x2B, 0x06, 0x01, 0x02, 0x01, 0x01, 0x01 };
    // OID chuan: 1.3.6.1.2.1.25.3.2.1.3.1
    private static readonly byte[] OidHrDeviceDescrPrefix = { 0x2B, 0x06, 0x01, 0x02, 0x01, 0x25, 0x03, 0x02, 0x01, 0x03, 0x01 };

    /// <summary>
    /// Gui GetRequest SNMP v2c va tra ve chuoi gia tri (String/OctetString).
    /// Neu thiet bi khong phan hoi hoac OID khong ton tai tra ve null.
    /// </summary>
    public static async Task<string?> GetStringAsync(string host, string oid, CancellationToken ct = default,
        string community = DefaultCommunity, int timeoutMs = 1200, int port = PrinterDetector.SnmpPort)
    {
        byte[]? raw = await GetRawAsync(host, oid, ct, community, timeoutMs, port).ConfigureAwait(false);
        if (raw == null) return null;
        return Encoding.UTF8.GetString(raw).Trim('\0').Trim();
    }

    /// <summary>Goi GetRequest va tra ve payload goc cua OctetString.</summary>
    public static async Task<byte[]?> GetRawAsync(string host, string oid, CancellationToken ct = default,
        string community = DefaultCommunity, int timeoutMs = 1200, int port = PrinterDetector.SnmpPort)
    {
        byte[]? packet = BuildGetRequest(oid, community);
        if (packet == null) return null;

        using var udp = new UdpClient();
        udp.Client.ReceiveTimeout = timeoutMs;
        udp.Client.SendTimeout = timeoutMs;

        try
        {
            await udp.SendAsync(packet, packet.Length, new IPEndPoint(IPAddress.Parse(host), port))
                .ConfigureAwait(false);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            var receive = udp.ReceiveAsync(cts.Token);
            UdpReceiveResult result = await receive.ConfigureAwait(false);

            return ParseGetResponse(result.Buffer, oid);
        }
        catch
        {
            return null;
        }
    }

    // ==================================================================
    //  DUNG GOI TIN
    // ==================================================================

    /// <summary>Bien OID chuoi "1.3.6.1..." thanh byte BER.</summary>
    public static byte[]? EncodeOid(string oid)
    {
        if (string.IsNullOrWhiteSpace(oid)) return null;
        string[] parts = oid.TrimStart('.').Split('.');
        if (parts.Length < 2) return null;

        var bytes = new List<byte>();
        try
        {
            int first = int.Parse(parts[0]);
            int second = int.Parse(parts[1]);
            bytes.Add((byte)(first * 40 + second));
            for (int i = 2; i < parts.Length; i++)
            {
                long v = long.Parse(parts[i]);
                if (v < 0 || v > int.MaxValue) return null;

                // BER: 7 bit moi xung, byte cuoi co bit 8 = 1
                var chunk = new List<byte>();
                chunk.Insert(0, (byte)(v & 0x7F));
                v >>= 7;
                while (v > 0)
                {
                    chunk.Insert(0, (byte)((v & 0x7F) | 0x80));
                    v >>= 7;
                }
                bytes.AddRange(chunk);
            }
        }
        catch { return null; }

        return bytes.ToArray();
    }

    /// <summary>Dung goi tin SNMP v2c GetRequest.</summary>
    private static byte[]? BuildGetRequest(string oid, string community)
    {
        byte[]? oidBytes = EncodeOid(oid);
        if (oidBytes == null) return null;

        byte[] communityBytes = Encoding.ASCII.GetBytes(community ?? DefaultCommunity);

        // --- VarBind: <OID> = NULL ---
        var varBind = new List<byte>();
        // OID (tag 0x06)
        varBind.Add(0x06);
        varBind.Add((byte)oidBytes.Length);
        varBind.AddRange(oidBytes);
        // NULL (tag 0x05, len 0)
        varBind.Add(0x05);
        varBind.Add(0x00);

        // --- VarBindList ---
        var varBindList = new List<byte>();
        varBindList.Add(0x30);
        varBindList.Add((byte)varBind.Count);
        varBindList.AddRange(varBind);

        // --- Request-id (tu vong) ---
        int reqId = Environment.TickCount & 0x7FFFFFFF;
        byte[] reqIdBytes = { (byte)(reqId >> 24), (byte)(reqId >> 16), (byte)(reqId >> 8), (byte)reqId };

        // --- PDU GetRequest (tag 0xA0) ---
        var pdu = new List<byte>();
        pdu.Add(0xA0);
        pdu.Add((byte)(2 + reqIdBytes.Length + 2 + varBindList.Count)); // len se sua lai
        pdu.Add(0x02); // error-status
        pdu.Add(0x01);
        pdu.Add(0x00);
        pdu.Add(0x02); // error-index
        pdu.Add(0x01);
        pdu.Add(0x00);
        pdu.AddRange(reqIdBytes);
        pdu.AddRange(varBindList);
        // sua do dai PDU
        pdu[1] = (byte)(pdu.Count - 2);

        // --- Community ---
        var communityField = new List<byte>();
        communityField.Add(0x04);
        communityField.Add((byte)communityBytes.Length);
        communityField.AddRange(communityBytes);

        // --- Version v2c = 1 ---
        var version = new List<byte> { 0x02, 0x01, 0x01 };

        // --- Message ---
        var msg = new List<byte>();
        msg.Add(0x30);
        msg.Add(0x00); // placeholder
        msg.AddRange(version);
        msg.AddRange(communityField);
        msg.AddRange(pdu);
        msg[1] = (byte)(msg.Count - 2);

        return msg.ToArray();
    }

    // ==================================================================
    //  PHAN TICH GOI TIN PHAN HOI
    // ==================================================================

    /// <summary>
    /// Phan tich GetResponse va tra ve chuoi gia tri.
    ///
    /// <para>Tim VarBind co OID khop, doc OctetString (tag 0x04) hoac
    /// DisplayString (tag 0x41).</para>
    /// </summary>
    private static byte[]? ParseGetResponse(byte[] buffer, string requestedOid)
    {
        try
        {
            int pos = 0;
            if (buffer.Length < 2) return null;

            // SEQUENCE
            if (buffer[pos++] != 0x30) return null;
            pos++; // do dai - bo qua (co the la long form)

            // Version
            pos = SkipTlv(buffer, pos);
            // Community
            pos = SkipTlv(buffer, pos);

            // PDU
            if (pos >= buffer.Length) return null;
            byte pduTag = buffer[pos++];
            if (pduTag != 0xA2) return null; // GetResponse
            pos = SkipLength(buffer, pos);

            // error-status, error-index, request-id
            pos = SkipTlv(buffer, pos);
            pos = SkipTlv(buffer, pos);
            pos = SkipTlv(buffer, pos);

            // VarBindList
            if (pos >= buffer.Length || buffer[pos++] != 0x30) return null;
            pos = SkipLength(buffer, pos);

            // VarBind
            if (pos >= buffer.Length || buffer[pos++] != 0x30) return null;
            pos = SkipLength(buffer, pos);

            // OID
            if (pos >= buffer.Length || buffer[pos++] != 0x06) return null;
            int oidLen = buffer[pos++];
            if (oidLen > 128) return null;
            byte[] oidBytes = new byte[oidLen];
            Array.Copy(buffer, pos, oidBytes, 0, oidLen);
            pos += oidLen;

            // Value
            if (pos >= buffer.Length) return null;
            byte valueTag = buffer[pos++];
            int valueLen = buffer[pos++];
            if (valueLen > 0 && valueLen < 0x80)
            {
                var value = new byte[valueLen];
                Array.Copy(buffer, pos, value, 0, valueLen);
                // Chi nhan gia tri chuoi
                if (valueTag == 0x04 || valueTag == 0x41) return value;
                return null;
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Bo qua mot TLV (tag + length + value).</summary>
    private static int SkipTlv(byte[] buf, int pos)
    {
        if (pos + 1 >= buf.Length) return buf.Length;
        pos++;              // tag
        pos = SkipLength(buf, pos);
        if (pos >= buf.Length) return pos;

        int len = buf[pos - 1];
        // Do dai long form (> 0x80) -> da xu ly trong SkipLength
        return pos + len;
    }

    /// <summary>Doc do dai BER, tra ve vi tri moi sau do dai.</summary>
    private static int SkipLength(byte[] buf, int pos)
    {
        if (pos >= buf.Length) return pos;
        byte b = buf[pos++];
        if ((b & 0x80) == 0) return pos;

        int n = b & 0x7F;
        if (n == 0 || n > 4) return pos;

        int len = 0;
        for (int i = 0; i < n && pos < buf.Length; i++)
        {
            len = (len << 8) | buf[pos++];
        }
        return pos;
    }
}
