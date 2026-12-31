using System.IO;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace NyPrinter.Infrastructure;

public sealed record NetworkPrinter(string Address, string Name)
{
    public string Label => $"{Name} — {Address}";
}

public static class PrinterDiscovery
{
    private static readonly string[] Services = ["_ipp._tcp.local", "_printer._tcp.local", "_pdl-datastream._tcp.local"];

    public static async Task<IReadOnlyList<NetworkPrinter>> FindAsync(CancellationToken token = default)
    {
        var found = new ConcurrentDictionary<string, string>();
        var probes = new List<Task>();
        foreach (var network in NetworkInterface.GetAllNetworkInterfaces()
                     .Where(n => n.OperationalStatus == OperationalStatus.Up && !IsExcluded(n.NetworkInterfaceType, n.Description,
                         n.GetIPProperties().GatewayAddresses.Count > 0)))
        {
            foreach (var info in network.GetIPProperties().UnicastAddresses
                         .Where(a => SnmpPrinterService.IsLocalAddress(a.Address.ToString())))
            {
                var mask = info.IPv4Mask.GetAddressBytes();
                var broadcast = new IPAddress(info.Address.GetAddressBytes().Select((b, i) => (byte)(b | ~mask[i])).ToArray());

                // Réponses du seul sous-réseau interrogé, en nombre borné.
                bool Accept(string ip) => found.Count < 256 && IPAddress.Parse(ip).GetAddressBytes()
                    .Zip(info.Address.GetAddressBytes(), mask).All(x => (x.First & x.Third) == (x.Second & x.Third));

                // Seul un appareil qui expose Printer-MIB répond dans cette branche.
                const string Root = "1.3.6.1.2.1.43.5.1.1";
                probes.Add(ProbeAsync(info.Address, new IPEndPoint(broadcast, 161),
                    SnmpPrinterService.GetNext(0, "public", 1, Root), 2500, (ip, data) =>
                    {
                        if (Accept(ip) && SnmpPrinterService.ParseReply(data).Oid.StartsWith(Root + ".")) { found.TryAdd(ip, ""); }
                    }, token));

                probes.Add(ProbeAsync(info.Address, new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353),
                    MdnsQuery(), 2500, (ip, data) =>
                    {
                        if (Accept(ip) && ReadInstance(data) is { } instance && SnmpPrinterService.Clean(instance) is var name) { found.AddOrUpdate(ip, name, (_, old) => old.Length > 0 ? old : name); }
                    }, token));
            }
        }
        await Task.WhenAll(probes);

        // Modèle annoncé par Host Resources MIB, lorsqu'il est disponible.
        await Task.WhenAll(found.Keys.ToList().Select(ip =>
            ProbeAsync(IPAddress.Any, new IPEndPoint(IPAddress.Parse(ip), 161),
                SnmpPrinterService.GetNext(0, "public", 2, "1.3.6.1.2.1.25.3.2.1.3"), 1200, (_, data) =>
                {
                    var reply = SnmpPrinterService.ParseReply(data);
                    if (reply.Tag == 4 && reply.Oid.StartsWith("1.3.6.1.2.1.25.3.2.1.3."))
                    {
                        found[ip] = SnmpPrinterService.Clean(Encoding.UTF8.GetString(reply.Value));
                    }
                }, token)));

        return found.Where(p => SnmpPrinterService.IsLocalAddress(p.Key))
            .Select(p => new NetworkPrinter(p.Key, p.Value.Length > 0 ? p.Value : "Printer"))
            .OrderBy(p => p.Name).ToList();
    }

    /// <summary>Tunnels, VPN et cartes virtuelles sans passerelle : pas de découverte automatique.</summary>
    public static bool IsExcluded(NetworkInterfaceType type, string description, bool hasGateway) =>
        type is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp ||
        Regex.IsMatch(description, @"VPN|WireGuard|Wintun|TAP-|\bTUN\b", RegexOptions.IgnoreCase) ||
        (!hasGateway && Regex.IsMatch(description, "Virtual|Hyper-V|VMware", RegexOptions.IgnoreCase));

    private static async Task ProbeAsync(IPAddress local, IPEndPoint target, byte[] packet, int milliseconds,
        Action<string, byte[]> received, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            using var udp = new UdpClient(new IPEndPoint(local, 0)) { EnableBroadcast = true };
            if (!local.Equals(IPAddress.Any))
            {
                udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            }
            await udp.SendAsync(packet, target, token);
            stop.CancelAfter(milliseconds);
            while (true)
            {
                var result = await udp.ReceiveAsync(stop.Token);
                try { received(result.RemoteEndPoint.Address.ToString(), result.Buffer); }
                catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidDataException) { }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        catch (SocketException) { }
    }

    private static byte[] MdnsQuery()
    {
        var packet = new List<byte> { 0, 0, 0, 0, 0, (byte)Services.Length, 0, 0, 0, 0, 0, 0 };
        foreach (var service in Services)
        {
            foreach (var label in service.Split('.'))
            {
                packet.Add((byte)label.Length);
                packet.AddRange(Encoding.ASCII.GetBytes(label));
            }
            packet.AddRange([0, 0, 12, 0x80, 1]); // PTR, réponse unicast demandée
        }
        return [.. packet];
    }

    public static string? ReadInstance(byte[] data)
    {
        if (data.Length < 12 || (data[2] & 0x80) == 0) { return null; }
        var position = 12;
        for (var i = (data[4] << 8) | data[5]; i > 0; i--) { Name(data, ref position); position += 4; }
        for (var i = (data[6] << 8) | data[7]; i > 0; i--)
        {
            var owner = string.Join('.', Name(data, ref position));
            var type = (data[position] << 8) | data[position + 1];
            var length = (data[position + 8] << 8) | data[position + 9];
            position += 10;
            if (type == 12 && Services.Contains(owner, StringComparer.OrdinalIgnoreCase))
            {
                var start = position;
                return Name(data, ref start).FirstOrDefault();
            }
            position += length;
        }
        return null;
    }

    private static List<string> Name(byte[] data, ref int position)
    {
        var labels = new List<string>();
        int at = position, jumps = 0, end = -1;
        while (data[at] != 0)
        {
            if ((data[at] & 0xC0) == 0xC0)
            {
                if (++jumps > 8) { throw new InvalidDataException("DNS"); }
                if (end < 0) { end = at + 2; }
                at = ((data[at] & 0x3F) << 8) | data[at + 1];
                continue;
            }
            labels.Add(Encoding.UTF8.GetString(data, at + 1, data[at]));
            at += data[at] + 1;
        }
        position = end < 0 ? at + 1 : end;
        return labels;
    }
}
