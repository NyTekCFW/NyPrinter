using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NyPrinter.Infrastructure;

public sealed record SupplyReading(string Name, string Color, int? Percent, string Raw, bool IsWaste);
public sealed record PrinterReading(string Model, IReadOnlyList<SupplyReading> Supplies, IReadOnlyList<TrayReading> Trays, IReadOnlyList<AlertReading> Alerts);
public sealed record TrayReading(string Name, string Media, int? Level, int? Capacity);
public sealed record AlertReading(int Severity, int Group, int Code, string Message);

/// <summary>Lecture seule (GetNext) de Printer-MIB et Host Resources MIB, SNMP v1/v2c.</summary>
public sealed class SnmpPrinterService(int port = 161)
{
    private const string Supply = "1.3.6.1.2.1.43.11.1.1.";
    private const string Input = "1.3.6.1.2.1.43.8.2.1.";

    public static bool IsLocalAddress(string text) =>
        IPAddress.TryParse(text, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork &&
        ip.GetAddressBytes() is var b &&
        (b[0] is 10 or 127 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254));

    public async Task<PrinterReading> ReadAsync(string address, string community, CancellationToken token = default)
    {
        if (!IsLocalAddress(address)) { throw new ArgumentException("IPv4 LAN only"); }
        // Durée totale bornée, même face à un appareil qui répond très lentement.
        using var total = CancellationTokenSource.CreateLinkedTokenSource(token);
        total.CancelAfter(TimeSpan.FromSeconds(60));
        token = total.Token;
        using var udp = new UdpClient();
        udp.Connect(address, port);

        int version = 1;
        Dictionary<string, string> model;
        try { model = await Walk("1.3.6.1.2.1.25.3.2.1.3"); }
        catch (TimeoutException) { version = 0; model = await Walk("1.3.6.1.2.1.25.3.2.1.3"); }

        var names = await Walk(Supply + "6");
        var colorants = await Walk(Supply + "3");
        var classes = await Walk(Supply + "4");
        var max = await Walk(Supply + "8");
        var level = await Walk(Supply + "9");
        var colors = await Walk("1.3.6.1.2.1.43.12.1.1.4");

        var supplies = names.Select(pair =>
        {
            var index = pair.Key;
            var device = index.Split('.')[0];
            int.TryParse(level.GetValueOrDefault(index), out var current);
            int.TryParse(max.GetValueOrDefault(index), out var capacity);
            int? percent = level.ContainsKey(index) && current >= 0 && capacity > 0 && current <= capacity
                ? (int)Math.Round(100.0 * current / capacity) : null;
            return new SupplyReading(pair.Value,
                colors.GetValueOrDefault($"{device}.{colorants.GetValueOrDefault(index)}") ?? "",
                percent, level.GetValueOrDefault(index) ?? "", classes.GetValueOrDefault(index) == "4");
        }).ToList();

        var trayNames = await Walk(Input + "13");
        var descriptions = await Walk(Input + "18");
        var media = await Walk(Input + "12");
        var trayMax = await Walk(Input + "9");
        var trayLevel = await Walk(Input + "10");
        var trays = trayNames.Keys.Union(descriptions.Keys).Union(trayLevel.Keys).Select(k => new TrayReading(
            trayNames.GetValueOrDefault(k) is { Length: > 0 } n ? n : descriptions.GetValueOrDefault(k) ?? "",
            media.GetValueOrDefault(k) ?? "", Int(trayLevel, k), Int(trayMax, k))).ToList();

        const string Alert = "1.3.6.1.2.1.43.18.1.1.";
        var severity = await Walk(Alert + "2");
        var group = await Walk(Alert + "4");
        var code = await Walk(Alert + "7");
        var text = await Walk(Alert + "8");
        var alerts = severity.Keys.Union(text.Keys).Select(k => new AlertReading(
            Int(severity, k) ?? 0, Int(group, k) ?? 0, Int(code, k) ?? 0, text.GetValueOrDefault(k) ?? "")).ToList();
        return new PrinterReading(model.Values.FirstOrDefault() ?? "", supplies, trays, alerts);

        static int? Int(Dictionary<string, string> values, string key) =>
            int.TryParse(values.GetValueOrDefault(key), out var number) ? number : null;

        async Task<Dictionary<string, string>> Walk(string root)
        {
            var result = new Dictionary<string, string>();
            var oid = root;
            while (result.Count < 64)
            {
                var id = Random.Shared.Next(1, int.MaxValue);
                var reply = await Exchange(GetNext(version, community, id, oid), id);
                if (reply.Error != 0) { break; }
                var (next, tag, value) = (reply.Oid, reply.Tag, reply.Value);
                if (!next.StartsWith(root + ".") || next == oid || tag >= 0x80) { break; }
                result[next[(root.Length + 1)..]] = tag == 4
                    ? Clean(Encoding.UTF8.GetString(value))
                    : Number(value).ToString();
                oid = next;
            }
            return result;
        }

        // Les réponses tardives d'une requête précédente sont ignorées.
        async Task<(long Id, long Error, string Oid, byte Tag, byte[] Value)> Exchange(byte[] request, int id)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                await udp.SendAsync(request, token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(1500);
                try
                {
                    while (true)
                    {
                        var reply = ParseReply((await udp.ReceiveAsync(timeout.Token)).Buffer);
                        if (reply.Id == id) { return reply; }
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            }
            throw new TimeoutException("SNMP");
        }
    }

    /// <summary>Texte reçu d'un appareil : sans caractères de contrôle et de longueur bornée.</summary>
    public static string Clean(string text) => new string(text.Where(c => !char.IsControl(c)).Take(256).ToArray()).Trim();

    internal static byte[] GetNext(int version, string community, int id, string oid) =>
        Tlv(0x30, [.. Integer(version), .. Tlv(4, Encoding.UTF8.GetBytes(community)),
            .. Tlv(0xA1, [.. Integer(id), .. Integer(0), .. Integer(0),
                .. Tlv(0x30, Tlv(0x30, [.. Tlv(6, EncodeOid(oid)), 5, 0]))])]);

    internal static (long Id, long Error, string Oid, byte Tag, byte[] Value) ParseReply(byte[] data)
    {
        var message = new Reader(new Reader(data).Next().Value);
        message.Next(); message.Next();
        var response = message.Next();
        if (response.Tag != 0xA2) { throw new InvalidDataException("Not an SNMP response"); }
        var pdu = new Reader(response.Value);
        var id = Number(pdu.Next().Value);
        var error = Number(pdu.Next().Value);
        pdu.Next();
        var binding = new Reader(new Reader(pdu.Next().Value).Next().Value);
        var oid = DecodeOid(binding.Next().Value);
        var (tag, value) = binding.Next();
        return (id, error, oid, tag, value);
    }

    private static byte[] Tlv(byte tag, byte[] value) => value.Length < 128
        ? [tag, (byte)value.Length, .. value]
        : [tag, 0x82, (byte)(value.Length >> 8), (byte)value.Length, .. value];

    private static byte[] Integer(int v) => Tlv(2, [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);

    private static long Number(byte[] bytes)
    {
        long result = bytes.Length > 0 && (bytes[0] & 0x80) != 0 ? -1 : 0;
        foreach (var b in bytes) { result = (result << 8) | b; }
        return result;
    }

    private static byte[] EncodeOid(string oid)
    {
        var parts = oid.Split('.').Select(uint.Parse).ToArray();
        var output = new List<byte> { (byte)(parts[0] * 40 + parts[1]) };
        foreach (var part in parts.Skip(2))
        {
            var chunk = new List<byte> { (byte)(part & 0x7F) };
            for (var v = part >> 7; v > 0; v >>= 7) { chunk.Insert(0, (byte)(v & 0x7F | 0x80)); }
            output.AddRange(chunk);
        }
        return [.. output];
    }

    private static string DecodeOid(byte[] bytes)
    {
        if (bytes.Length == 0) { throw new InvalidDataException("OID"); }
        var parts = new List<long> { bytes[0] / 40, bytes[0] % 40 };
        long v = 0;
        foreach (var b in bytes.Skip(1))
        {
            v = (v << 7) | (uint)(b & 0x7F);
            if (b < 128) { parts.Add(v); v = 0; }
        }
        return string.Join('.', parts);
    }

    private sealed class Reader(byte[] data)
    {
        private int _position;
        public (byte Tag, byte[] Value) Next()
        {
            var tag = data[_position++];
            int length = data[_position++];
            if (length >= 128)
            {
                var count = length & 0x7F;
                length = 0;
                while (count-- > 0) { length = (length << 8) | data[_position++]; }
            }
            var value = data.AsSpan(_position, length).ToArray();
            _position += length;
            return (tag, value);
        }
    }
}
