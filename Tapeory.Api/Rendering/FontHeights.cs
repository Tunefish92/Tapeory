using System.Buffers.Binary;
using SkiaSharp;

namespace Tapeory.Api.Rendering;

/// <summary>
/// A font's ascent and descent as a share of its size, read from the font file. Skia reports what
/// the operating system makes of the file, and Windows prefers other values than Linux and macOS:
/// with Roboto, 36pt text would print 0.6 mm lower there than the editor shows it.
/// </summary>
public static class FontHeights
{
    private const uint Head = 0x68656164; // "head"
    private const uint Hhea = 0x68686561; // "hhea"
    private const uint Os2 = 0x4F532F32;  // "OS/2"

    private const int UseTypoMetrics = 1 << 7;

    /// <summary>The hhea values, or the OS/2 "typo" ones if the font asks for them (as FreeType
    /// and browsers choose); Skia's own for a font without either.</summary>
    public static (float Ascent, float Descent) Of(SKTypeface typeface)
    {
        if (typeface.TryGetTableData(Head, out var head) && head.Length >= 20
            && BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(18)) is > 0 and var unitsPerEm)
        {
            if (typeface.TryGetTableData(Os2, out var os2) && os2.Length >= 72
                && (BinaryPrimitives.ReadUInt16BigEndian(os2.AsSpan(62)) & UseTypoMetrics) != 0
                && Read(os2, 68, unitsPerEm) is { } typo)
            {
                return typo;
            }

            if (typeface.TryGetTableData(Hhea, out var hhea) && hhea.Length >= 8
                && Read(hhea, 4, unitsPerEm) is { } horizontal)
            {
                return horizontal;
            }
        }

        using var font = new SKFont(typeface, 1f) { Hinting = SKFontHinting.None, LinearMetrics = true };
        var metrics = font.Metrics;
        return (-metrics.Ascent, metrics.Descent);
    }

    /// <summary>Ascender and descender (negative in the file) next to each other; null if unset.</summary>
    private static (float Ascent, float Descent)? Read(byte[] table, int offset, ushort unitsPerEm)
    {
        var ascender = BinaryPrimitives.ReadInt16BigEndian(table.AsSpan(offset));
        var descender = BinaryPrimitives.ReadInt16BigEndian(table.AsSpan(offset + 2));
        return ascender == 0 && descender == 0
            ? null
            : (ascender / (float)unitsPerEm, -descender / (float)unitsPerEm);
    }
}
