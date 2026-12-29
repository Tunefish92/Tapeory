using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Tapeory.Api.Printing.Network;

/// <summary>
/// Asks the local network over multicast DNS (Bonjour) who offers a raw printing port, which
/// Brother's network printers answer by default. The question goes out from an ordinary port, so
/// each printer replies directly to it (RFC 6762, section 6.7): that needs neither port 5353, which
/// the system's own Bonjour service may hold, nor a rule in the Windows firewall, which lets
/// replies to a multicast in for three seconds.
/// Multicast stays in the local network, so printers behind a router aren't found, and in a Docker
/// container none are, unless it uses the host's network.
/// </summary>
/// <param name="target">Where to ask instead of the mDNS group, for tests.</param>
public sealed class MdnsPrinterSearch(ILogger<MdnsPrinterSearch> logger, IPEndPoint? target = null) : INetworkPrinterSearch
{
    private static readonly IPEndPoint MdnsGroup = new(IPAddress.Parse("224.0.0.251"), 5353);

    private const int MdnsTimeToLive = 255;

    /// <summary>How long to collect answers. Printers take up to a few tenths of a second.</summary>
    public TimeSpan SearchTime { get; init; } = TimeSpan.FromSeconds(2.5);

    /// <summary>When to ask again, because Wi-Fi loses a multicast now and then.</summary>
    public TimeSpan RepeatAfter { get; init; } = TimeSpan.FromSeconds(1);

    public async Task<IReadOnlyList<NetworkPrinterInfo>> FindAsync(CancellationToken cancellationToken)
    {
        var sockets = target is null ? OpenOnEachNetwork() : [OpenSocket(IPAddress.Any, null)];

        try
        {
            using var searching = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            searching.CancelAfter(SearchTime);

            var found = await Task.WhenAll(sockets.Select(async socket =>
            {
                var asking = AskAsync(socket, searching.Token);
                var answers = await ReadAnswersAsync(socket, searching.Token);
                await asking;
                return answers;
            }));

            cancellationToken.ThrowIfCancellationRequested();

            // The same printer answers twice, and on each network this computer shares with it.
            return
            [
                .. found.SelectMany(printers => printers)
                    .DistinctBy(printer => (printer.Address, printer.Port))
                    .OrderBy(printer => printer.Model, StringComparer.Ordinal)
                    .ThenBy(printer => printer.HostName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(printer => printer.Address, StringComparer.Ordinal),
            ];
        }
        finally
        {
            sockets.ForEach(socket => socket.Dispose());
        }
    }

    private async Task AskAsync(Socket socket, CancellationToken searching)
    {
        try
        {
            await socket.SendToAsync(MdnsPrinterReply.Question, target ?? MdnsGroup, searching);
            await Task.Delay(RepeatAfter, searching);
            await socket.SendToAsync(MdnsPrinterReply.Question, target ?? MdnsGroup, searching);
        }
        catch (OperationCanceledException)
        {
            // The search is over.
        }
        catch (SocketException error)
        {
            // Such as a VPN that takes no multicast; the other networks still get asked.
            logger.LogDebug(error, "Couldn't search {Network} for printers", socket.LocalEndPoint);
        }
    }

    private static async Task<List<NetworkPrinterInfo>> ReadAnswersAsync(Socket socket, CancellationToken searching)
    {
        var printers = new List<NetworkPrinterInfo>();
        var buffer = new byte[9000]; // the largest mDNS message (RFC 6762, section 17)

        while (true)
        {
            try
            {
                var received = await socket.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), searching);
                printers.AddRange(MdnsPrinterReply.Read(
                    buffer.AsSpan(0, received.ReceivedBytes), ((IPEndPoint)received.RemoteEndPoint).Address));
            }
            catch (OperationCanceledException)
            {
                return printers;
            }
            catch (SocketException error) when (error.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize)
            {
                // One bad answer (Windows reports "port unreachable" this way); others may follow.
            }
            catch (SocketException)
            {
                return printers; // The network went away.
            }
        }
    }

    private List<Socket> OpenOnEachNetwork()
    {
        var sockets = new List<Socket>();

        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (network.OperationalStatus != OperationalStatus.Up
                || network.NetworkInterfaceType == NetworkInterfaceType.Loopback
                || !network.SupportsMulticast
                || !network.Supports(NetworkInterfaceComponent.IPv4))
            {
                continue;
            }

            try
            {
                var properties = network.GetIPProperties();
                var address = properties.UnicastAddresses
                    .FirstOrDefault(unicast => unicast.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;

                if (address is not null)
                {
                    sockets.Add(OpenSocket(address, properties.GetIPv4Properties().Index));
                }
            }
            catch (Exception error) when (error is SocketException or NetworkInformationException)
            {
                logger.LogDebug(error, "Couldn't search {Network} for printers", network.Name);
            }
        }

        return sockets;
    }

    private static Socket OpenSocket(IPAddress address, int? networkIndex)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        try
        {
            socket.Bind(new IPEndPoint(address, 0));

            if (networkIndex is { } index)
            {
                socket.SetSocketOption(
                    SocketOptionLevel.IP, SocketOptionName.MulticastInterface, IPAddress.HostToNetworkOrder(index));
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, MdnsTimeToLive);
            }

            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
