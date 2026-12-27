using System.Text.Json;
using Tapeory.Api.Data.Entities;

namespace Tapeory.Api.PrintJobs;

public static class PrintJobMapper
{
    /// <summary>What comes before the printer's or the connection's own message.</summary>
    public const string PrintingFailed = "Rendered successfully but printing failed: ";

    // The messages about the printer itself, which whoever stands in front of it can act on.
    private static readonly string[] ForEveryone =
    [
        "The printer has ", "The printer reports a problem: ", "The printer stopped: ",
        "The printer accepted the job but ", "The printer didn't take the data "
    ];

    /// <summary>The job as a guest sees it. Messages about reaching the printer name its address,
    /// a print server or a device file on the server, so a guest gets those without the details.</summary>
    public static PrintJobResponse ForGuest(PrintJobResponse job) =>
        job with { Items = [.. job.Items.Select(item => item with { ErrorMessage = ForGuest(item.ErrorMessage) })] };

    private static string? ForGuest(string? message)
    {
        if (message is null || !message.StartsWith(PrintingFailed, StringComparison.Ordinal))
        {
            return message;
        }

        var reason = message[PrintingFailed.Length..];

        // The rest of a message can come from a print server, so it may still name a file or an address.
        return ForEveryone.Any(start => reason.StartsWith(start, StringComparison.Ordinal)) && reason.IndexOfAny(['/', '\\']) < 0
            ? message
            : PrintingFailed + "the printer can't be reached or refused the job. An administrator sees the details in the print history.";
    }

    public static PrintJobItemResponse ToItemResponse(PrintJobItem item) => new(
        item.Id,
        DeserializeFieldValues(item.FieldValuesJson),
        item.Quantity,
        item.Status.ToString(),
        item.ErrorMessage,
        item.RenderedImageFileId is null ? null : $"/api/print-jobs/items/{item.Id}/preview");

    public static PrintJobResponse ToResponse(PrintJob job)
    {
        var templateName = job.Template?.Name
            ?? throw new InvalidOperationException($"PrintJob {job.Id} has no Template loaded.");

        return new PrintJobResponse(
            job.Id,
            job.TemplateId,
            templateName,
            job.Template.DeletedAt is not null,
            job.TemplateVersionNumber,
            job.PrinterId,
            job.PrinterName,
            job.PrintedByName,
            job.Quality.ToString(),
            job.CutMode.ToString(),
            job.Status.ToString(),
            job.ErrorMessage,
            job.CreatedAt,
            job.CompletedAt,
            [.. job.Items.Select(ToItemResponse)]);
    }

    private static Dictionary<string, string> DeserializeFieldValues(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
