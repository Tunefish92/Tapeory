using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace Tapeory.Api.Printing.Network;

/// <summary>
/// The question for printers with a raw printing port, and what their answers say. An answer names
/// the printer (PTR record) and comes with its port and host name (SRV), its model (TXT, with keys
/// from Apple's Bonjour Printing Specification) and its address (A).
/// </summary>
public static class MdnsPrinterReply
{
    private const string Service = "_pdl-datastream._tcp.local";
    private const string LocalDomain = ".local";
    private const int DefaultPort = 9100;

    private const int HeaderLength = 12;
    private const int MostNameJumps = 32;

    private const ushort TypeA = 1, TypePtr = 12, TypeTxt = 16, TypeSrv = 33;

    public static ReadOnlyMemory<byte> Question { get; } = BuildQuestion();

    /// <summary>The label printers an answer names; none if it isn't one, or is damaged.
    /// <paramref name="sender"/> stands in for an address the answer leaves out.</summary>
    public static IReadOnlyList<NetworkPrinterInfo> Read(ReadOnlySpan<byte> message, IPAddress sender)
    {
        try
        {
            return ReadRecords(message) is { } records ? Printers(records, sender) : [];
        }
        catch (FormatException)
        {
            return []; // Anyone on the network can send anything here.
        }
    }

    private sealed class Records
    {
        public HashSet<string> Printers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, (int Port, string Host)> Services { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Dictionary<string, string>> Texts { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string Host, IPAddress Address)> Addresses { get; } = [];
    }

    private static List<NetworkPrinterInfo> Printers(Records records, IPAddress sender)
    {
        var printers = new List<NetworkPrinterInfo>();

        foreach (var fullName in records.Printers)
        {
            var ownName = fullName[..^(Service.Length + 1)];
            var text = records.Texts.GetValueOrDefault(fullName);
            var described = text?.GetValueOrDefault("ty");

            // Its own name comes last, because it can be changed in the printer's settings.
            var model = new[] { text?.GetValueOrDefault("usb_MDL"), described, text?.GetValueOrDefault("product"), ownName }
                .FirstOrDefault(BrotherCatalog.IsKnown);

            if (model is null)
            {
                continue; // An office printer, or a label printer Tapeory can't print on.
            }

            var hasService = records.Services.TryGetValue(fullName, out var service);
            var addresses = records.Addresses
                .Where(record => hasService && record.Host.Equals(service.Host, StringComparison.OrdinalIgnoreCase))
                .Select(record => record.Address)
                .ToList();

            // A printer with several addresses is reached at the one it answered from.
            var address = addresses.Count == 0 || addresses.Contains(sender) ? sender : addresses[0];

            printers.Add(new NetworkPrinterInfo(
                string.IsNullOrWhiteSpace(described) ? ownName : described,
                BrotherCatalog.Find(model).Name,
                address.ToString(),
                hasService && service.Port != 0 ? service.Port : DefaultPort,
                hasService ? WithoutLocal(service.Host) : null));
        }

        return printers;
    }

    private static string? WithoutLocal(string host)
    {
        var name = host.EndsWith(LocalDomain, StringComparison.OrdinalIgnoreCase) ? host[..^LocalDomain.Length] : host;
        return name.Length == 0 ? null : name;
    }

    private static Records? ReadRecords(ReadOnlySpan<byte> message)
    {
        const ushort answerFlag = 0x8000;

        if (message.Length < HeaderLength || (Number(message, 2) & answerFlag) == 0)
        {
            return null;
        }

        int questions = Number(message, 4);
        var count = Number(message, 6) + Number(message, 8) + Number(message, 10);
        var position = HeaderLength;

        for (var i = 0; i < questions; i++)
        {
            ReadName(message, ref position);
            position += 4; // type and class
        }

        var records = new Records();

        for (var i = 0; i < count; i++)
        {
            var name = ReadName(message, ref position);
            var type = Number(message, position);
            int length = Number(message, position + 8);
            var start = position + 10;
            var data = Part(message, start, length);

            switch (type)
            {
                case TypePtr when name.Equals(Service, StringComparison.OrdinalIgnoreCase):
                    var printer = ReadName(message, ref start);

                    if (printer.EndsWith("." + Service, StringComparison.OrdinalIgnoreCase))
                    {
                        records.Printers.Add(printer);
                    }

                    break;

                case TypeSrv:
                    var host = start + 6; // after priority, weight and port
                    records.Services[name] = (Number(message, start + 4), ReadName(message, ref host));
                    break;

                case TypeTxt:
                    records.Texts[name] = ReadText(data);
                    break;

                case TypeA when length == 4:
                    records.Addresses.Add((name, new IPAddress(data)));
                    break;
            }

            position += 10 + length;
        }

        return records;
    }

    /// <summary>"key=value" strings, each after a byte with its length. The first of a key counts,
    /// and keys ignore case (RFC 6763, section 6.4).</summary>
    private static Dictionary<string, string> ReadText(ReadOnlySpan<byte> data)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var position = 0; position < data.Length; position += 1 + data[position])
        {
            var entry = Encoding.UTF8.GetString(Part(data, position + 1, data[position]));
            var equals = entry.IndexOf('=');

            if (equals > 0)
            {
                values.TryAdd(entry[..equals], entry[(equals + 1)..]);
            }
        }

        return values;
    }

    /// <summary>A name's parts, joined with dots. The rest of a name can be a jump to where the
    /// message already has it.</summary>
    private static string ReadName(ReadOnlySpan<byte> message, ref int position)
    {
        var parts = new List<string>();
        var at = position;
        var jumps = 0;

        while (true)
        {
            int length = Part(message, at, 1)[0];

            if (length >= 0xC0)
            {
                if (jumps++ == 0)
                {
                    position = at + 2;
                }
                else if (jumps > MostNameJumps)
                {
                    throw new FormatException("The name jumps in circles.");
                }

                at = Number(message, at) & 0x3FFF;
                continue;
            }

            at++;

            if (length == 0)
            {
                break;
            }

            parts.Add(Encoding.UTF8.GetString(Part(message, at, length)));
            at += length;
        }

        if (jumps == 0)
        {
            position = at;
        }

        return string.Join('.', parts);
    }

    private static ushort Number(ReadOnlySpan<byte> message, int position) =>
        BinaryPrimitives.ReadUInt16BigEndian(Part(message, position, 2));

    private static ReadOnlySpan<byte> Part(ReadOnlySpan<byte> message, int position, int length) =>
        position <= message.Length - length
            ? message.Slice(position, length)
            : throw new FormatException("The message ends too early.");

    private static byte[] BuildQuestion()
    {
        List<byte> question = [0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0]; // a query with one question

        foreach (var part in Service.Split('.'))
        {
            question.Add((byte)part.Length);
            question.AddRange(Encoding.ASCII.GetBytes(part));
        }

        question.AddRange([0, 0, (byte)TypePtr, 0, 1]); // end of the name, type PTR, class IN
        return [.. question];
    }
}
