namespace Tapeory.Api.Printing.Network;

/// <param name="Name">What the printer calls itself, e.g. "Brother PT-P950NW".</param>
/// <param name="Model">The model Tapeory knows it as, e.g. "PT-P950NW".</param>
/// <param name="HostName">Its name on the network ("BRW0080927AFBCE"), which tells printers of the
/// same model apart; null if it doesn't give one.</param>
public sealed record NetworkPrinterInfo(string Name, string Model, string Address, int Port, string? HostName);

/// <summary>Finds label printers on the network of the computer Tapeory runs on, for the printer form.</summary>
public interface INetworkPrinterSearch
{
    /// <summary>The printers that answer within a few seconds. Only models Tapeory can print on.</summary>
    Task<IReadOnlyList<NetworkPrinterInfo>> FindAsync(CancellationToken cancellationToken);
}
