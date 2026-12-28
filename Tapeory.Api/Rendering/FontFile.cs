using System.Buffers.Binary;
using SkiaSharp;

namespace Tapeory.Api.Rendering;

/// <summary>A font file as stored on the server, ready to hand to the browser.</summary>
/// <param name="Bold">Whether it has bold letters. Bold text in a font without any is drawn with its
/// regular letters, thickened: by the renderer here and by the browser in the editor.</param>
public sealed record FontFile(byte[] Data, string ContentType, bool Bold)
{
    private const uint Os2Table = 0x4F532F32; // "OS/2"
    private const uint VariationsTable = 0x66766172; // "fvar"

    internal const uint HeadTable = 0x68656164; // "head"

    /// <summary>The file a typeface was loaded from, or null if it can't be read.</summary>
    public static FontFile? Of(SKTypeface typeface)
    {
        using var stream = typeface.OpenStream(out _);

        if (stream is null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = stream.Read(chunk, chunk.Length)) > 0)
        {
            buffer.Write(chunk, 0, read);
        }

        var data = buffer.ToArray();

        // Many CJK fonts come as a collection. A browser can't be told which of its fonts to use
        // and takes the first one, so it gets a file with just the right one.
        if (data.AsSpan().StartsWith("ttcf"u8))
        {
            data = Extract(typeface);
        }

        return data.Length == 0 ? null : new FontFile(data, FontCatalog.DetectContentType(data), IsBold(typeface));
    }

    internal static bool IsVariable(SKTypeface typeface) => typeface.TryGetTableData(VariationsTable, out _);

    /// <summary>What the file says. The typeface itself claims to be bold as soon as the system
    /// thickens it. A variable font has every weight.</summary>
    private static bool IsBold(SKTypeface typeface) =>
        IsVariable(typeface)
        || (typeface.TryGetTableData(Os2Table, out var os2) && os2.Length >= 6
            && BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(4)) >= (int)SKFontStyleWeight.SemiBold);

    /// <summary>Writes the tables of a typeface as a font file of its own.</summary>
    private static byte[] Extract(SKTypeface typeface)
    {
        var tables = typeface.GetTableTags()
            .Order() // The format wants the directory sorted by tag.
            .Select(tag => (Tag: tag, Data: typeface.TryGetTableData(tag, out var data) ? data : []))
            .Where(table => table.Data.Length > 0)
            .ToList();

        const int headerSize = 12, entrySize = 16;
        var file = new byte[headerSize + entrySize * tables.Count + tables.Sum(table => Padded(table.Data.Length))];
        var hasCff = tables.Any(table => table.Tag is 0x43464620 or 0x43464632); // "CFF " or "CFF2"
        var log2 = tables.Count == 0 ? 0 : (int)Math.Log2(tables.Count);
        var searchRange = (1 << log2) * entrySize;

        BinaryPrimitives.WriteUInt32BigEndian(file, hasCff ? 0x4F54544Fu : 0x00010000u); // "OTTO" or TrueType
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(4), (ushort)tables.Count);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(6), (ushort)searchRange);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(8), (ushort)log2);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(10), (ushort)(tables.Count * entrySize - searchRange));

        var entry = headerSize;
        var offset = headerSize + entrySize * tables.Count;

        foreach (var (tag, data) in tables)
        {
            data.CopyTo(file, offset);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry), tag);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry + 4), Checksum(file.AsSpan(offset, Padded(data.Length))));
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry + 8), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(entry + 12), (uint)data.Length);
            entry += entrySize;
            offset += Padded(data.Length);
        }

        return file;
    }

    private static int Padded(int length) => (length + 3) & ~3;

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        var sum = 0u;
        for (var i = 0; i < data.Length; i += 4)
        {
            sum += BinaryPrimitives.ReadUInt32BigEndian(data[i..]);
        }

        return sum;
    }
}
