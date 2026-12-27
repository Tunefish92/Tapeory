using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace Tapeory.Api.Rendering;

/// <summary>A font that stands in for characters another one lacks. It is drawn from the very file
/// the editor downloads.</summary>
public sealed record SubstituteFont(string Id, SKTypeface Typeface, FontFile File);

/// <summary>
/// Chooses which installed font draws a character the label's own font doesn't have. Browsers do
/// this by themselves, each with the fonts of its own computer, while Skia draws an empty box. So
/// the choice is made here, once, for the printed label and for the editor (see FontsController).
/// </summary>
public static class SubstituteFonts
{
    // Both stay small: a character is only looked up when a label has it, and few fonts share
    // the work. The typefaces are kept for good, so nothing has to track who still draws with one.
    private static readonly ConcurrentDictionary<(string Family, bool Bold, int Character), SubstituteFont?> Choices = new();
    private static readonly ConcurrentDictionary<string, SubstituteFont> Fonts = new();

    /// <summary>The font for a character that <paramref name="typeface"/> lacks, or null if no
    /// installed font has it.</summary>
    public static SubstituteFont? For(SKTypeface typeface, bool bold, Rune character) =>
        Choices.GetOrAdd((typeface.FamilyName, bold, character.Value), Choose);

    /// <summary>A font chosen earlier, by its <see cref="SubstituteFont.Id"/>.</summary>
    public static SubstituteFont? Find(string id) => Fonts.GetValueOrDefault(id);

    /// <summary>Characters that show nothing, such as joiners and variation selectors. A font
    /// without them must not draw a box for them.</summary>
    public static bool IsInvisible(Rune character) =>
        Rune.GetUnicodeCategory(character) is UnicodeCategory.Format or UnicodeCategory.Control
        || character.Value is >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF;

    private static SubstituteFont? Choose((string Family, bool Bold, int Character) wanted)
    {
        // Private use characters mean something else in every font.
        if (Rune.GetUnicodeCategory(new Rune(wanted.Character)) == UnicodeCategory.PrivateUse)
        {
            return null;
        }

        // Not disposed here: a variable font goes on to draw with this very object.
        var match = SKFontManager.Default.MatchCharacter(
            wanted.Family,
            wanted.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            SKFontStyleWidth.Normal,
            SKFontStyleSlant.Upright,
            null,
            wanted.Character);

        if (match is null || Of(match, wanted.Bold) is not { } font)
        {
            return null;
        }

        // Font managers may answer with their best guess instead of nothing.
        using var glyphs = new SKFont(font.Typeface);
        return glyphs.ContainsGlyph(wanted.Character) ? font : null;
    }

    /// <summary>A given typeface as a substitute, or null if its file can't be read.</summary>
    public static SubstituteFont? Of(SKTypeface typeface, bool bold)
    {
        if (Identify(typeface, bold) is not { } id)
        {
            return null;
        }

        return Fonts.TryGetValue(id, out var known) ? known
            : Load(typeface, id) is { } loaded ? Fonts.GetOrAdd(id, loaded)
            : null;
    }

    /// <summary>A name for the font file itself, because different files can share a family name.</summary>
    private static string? Identify(SKTypeface typeface, bool bold)
    {
        using var stream = typeface.OpenStream(out var index);

        if (stream is null || !typeface.TryGetTableData(FontFile.HeadTable, out var head))
        {
            return null;
        }

        // The head table holds a checksum of the whole file.
        var weight = FontFile.IsVariable(typeface) && bold ? "bold" : "";
        var name = Encoding.UTF8.GetBytes($"{typeface.FamilyName}|{index}|{stream.Length}|{weight}|");
        return Convert.ToHexStringLower(SHA256.HashData([.. name, .. head]))[..32];
    }

    private static SubstituteFont? Load(SKTypeface typeface, string id)
    {
        if (FontFile.Of(typeface) is not { } file)
        {
            return null;
        }

        // Reading the font back from its file drops what only some systems add on their own, such
        // as thickened letters; LabelFont does that itself. A variable font needs its weight set,
        // though, and the system has done that.
        var drawn = FontFile.IsVariable(typeface)
            ? typeface
            : SKTypeface.FromData(SKData.CreateCopy(file.Data));

        return drawn is null ? null : new SubstituteFont(id, drawn, file);
    }
}
