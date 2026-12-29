using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Tapeory.Api.Printing.Network;

namespace Tapeory.Api.Tests.Unit;

/// <summary>Finding printers over mDNS. The answers are laid out like those of a PT-P950NW, a
/// PT-P750W and an MFC-L3720CDW: the question again, a PTR record, then SRV, TXT and A.</summary>
public sealed class MdnsPrinterSearchTests
{
    private const string Service = "_pdl-datastream._tcp.local";
    private static readonly IPAddress Sender = IPAddress.Parse("192.0.2.20");

    [Fact]
    public void ReadsNameModelAddressAndPort()
    {
        var answer = Answer("Label printer", "BRN001122334455.local", 9101, ["ty=Brother PT-P950NW", "usb_MDL=PT-P950NW"], "192.0.2.20");

        Assert.Equal(
            [new NetworkPrinterInfo("Brother PT-P950NW", "PT-P950NW", "192.0.2.20", 9101, "BRN001122334455")],
            MdnsPrinterReply.Read(answer, Sender));
    }

    [Theory]
    [InlineData("Brother PT-P750W [001122334455]", "ty=Brother PT-P750W", "PT-P750W")]
    [InlineData("Lab. 2nd floor", "usb_MDL=QL-820NWB", "QL-820NWB")]
    [InlineData("Lab", "product=(Brother PT-P900W)", "PT-P900W")]
    [InlineData("Lab", "TY=Brother PT-E550W", "PT-E550W")]
    [InlineData("Brother PT-P750W", "note=no model here", "PT-P750W")]
    public void RecognizesTheModel(string name, string text, string model)
    {
        Assert.Equal(model, Assert.Single(MdnsPrinterReply.Read(Answer(name, "p.local", 9100, [text], "192.0.2.20"), Sender)).Model);
    }

    [Theory]
    [InlineData("MFC-L3720CDW series")] // an office printer
    [InlineData("PT-D800W")] // a label printer without a published protocol
    public void LeavesOutPrintersTapeoryCantPrintOn(string model)
    {
        var answer = Answer($"Brother {model}", "p.local", 9100, [$"ty=Brother {model}", $"usb_MDL={model}"], "192.0.2.20");

        Assert.Empty(MdnsPrinterReply.Read(answer, Sender));
    }

    [Fact]
    public void AnAnswerWithoutDetails_UsesTheNameAndTheSender()
    {
        var answer = Message([], (Service, 12, Name($"Brother PT-P750W.{Service}")));

        Assert.Equal(
            [new NetworkPrinterInfo("Brother PT-P750W", "PT-P750W", "192.0.2.20", 9100, null)],
            MdnsPrinterReply.Read(answer, Sender));
    }

    [Fact]
    public void AnAddressInTheAnswer_WinsOverTheSender()
    {
        // As when a router passes answers on between networks.
        var answer = Answer("Brother PT-P750W", "p.local", 9100, [], "198.51.100.7");

        Assert.Equal("198.51.100.7", Assert.Single(MdnsPrinterReply.Read(answer, Sender)).Address);
    }

    [Fact]
    public void FollowsNamesThatPointBack()
    {
        // The printer's name ends in a pointer to the service name in the question, at byte 12.
        byte[] name = [.. Label("Brother PT-P750W"), 0xC0, 12];
        var answer = Message(Name(Service), (Service, 12, name));

        Assert.Equal("Brother PT-P750W", Assert.Single(MdnsPrinterReply.Read(answer, Sender)).Name);
    }

    [Fact]
    public void IgnoresDamagedMessages()
    {
        var answer = Answer("Brother PT-P750W", "p.local", 9100, ["ty=Brother PT-P750W"], "192.0.2.20");

        for (var length = 0; length < answer.Length; length++)
        {
            Assert.Empty(MdnsPrinterReply.Read(answer.AsSpan(0, length), Sender));
        }

        // A name that points to itself, and a question instead of an answer.
        Assert.Empty(MdnsPrinterReply.Read(Message([], (Service, 12, [0xC0, 12 + 28 + 10])), Sender));
        Assert.Empty(MdnsPrinterReply.Read(MdnsPrinterReply.Question.Span, Sender));
    }

    [Fact]
    public async Task Search_CollectsEachPrinterOnce()
    {
        using var network = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var search = new MdnsPrinterSearch(NullLogger<MdnsPrinterSearch>.Instance, (IPEndPoint)network.Client.LocalEndPoint!)
        {
            SearchTime = TimeSpan.FromSeconds(1),
            RepeatAfter = TimeSpan.FromMilliseconds(100)
        };

        var searching = search.FindAsync(CancellationToken.None);

        for (var asked = 0; asked < 2; asked++)
        {
            var question = await network.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(MdnsPrinterReply.Question.ToArray(), question.Buffer);

            foreach (var answer in new[]
            {
                Answer("B", "B.local", 9100, ["usb_MDL=PT-P750W"], "192.0.2.2"),
                "not DNS"u8.ToArray(),
                Answer("A", "A.local", 9100, ["usb_MDL=PT-P750W"], "192.0.2.3"),
            })
            {
                await network.SendAsync(answer, question.RemoteEndPoint);
            }
        }

        Assert.Equal(["192.0.2.3", "192.0.2.2"], (await searching).Select(printer => printer.Address));
    }

    [Fact]
    public async Task Search_StopsWhenTheRequestIsGone()
    {
        using var network = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var gone = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var search = new MdnsPrinterSearch(NullLogger<MdnsPrinterSearch>.Instance, (IPEndPoint)network.Client.LocalEndPoint!)
        {
            SearchTime = TimeSpan.FromMinutes(5)
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => search.FindAsync(gone.Token).WaitAsync(TimeSpan.FromSeconds(30)));
    }

    private static byte[] Answer(string printer, string host, int port, string[] text, string address)
    {
        // The printer's own name is one part, even with dots in it.
        byte[] fullName = [.. Label(printer), .. Name(Service)];

        return Message(
            Name(Service),
            (Name(Service), 12, fullName),
            (fullName, 33, [0, 0, 0, 0, (byte)(port >> 8), (byte)port, .. Name(host)]),
            (fullName, 16, [.. text.SelectMany(Label)]),
            (Name(host), 1, IPAddress.Parse(address).GetAddressBytes()));
    }

    private static byte[] Message(byte[] question, params (string Name, int Type, byte[] Data)[] records) =>
        Message(question, [.. records.Select(record => (Name(record.Name), record.Type, record.Data))]);

    private static byte[] Message(byte[] question, params (byte[] Name, int Type, byte[] Data)[] records)
    {
        List<byte> message = [0, 0, 0x84, 0, 0, (byte)(question.Length > 0 ? 1 : 0), 0, 1, 0, 0, 0, (byte)(records.Length - 1)];

        if (question.Length > 0)
        {
            message.AddRange([.. question, 0, 12, 0, 1]);
        }

        foreach (var (name, type, data) in records)
        {
            var length = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)data.Length);
            message.AddRange([.. name, 0, (byte)type, 0, 1, 0, 0, 0, 10, .. length, .. data]);
        }

        return [.. message];
    }

    private static byte[] Name(string name) => [.. name.Split('.').SelectMany(Label), 0];

    private static byte[] Label(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return [(byte)bytes.Length, .. bytes];
    }
}
