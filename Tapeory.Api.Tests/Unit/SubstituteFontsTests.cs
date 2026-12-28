using System.Buffers.Binary;
using System.Text;
using SkiaSharp;
using Tapeory.Api.Rendering;

namespace Tapeory.Api.Tests.Unit;

public sealed class SubstituteFontsTests
{
    private const string Family = "Bebas Neue";

    // No font assigns this private use character, and none may stand in for it.
    private const string Unprintable = "\U0010FFFD";

    private static readonly LabelRenderer Renderer = new();

    /// <summary>A character the bundled font lacks and some font of this computer has.</summary>
    internal static string LackingCharacter()
    {
        using var font = new LabelFont(Family, bold: false);
        return new[] { "Ω", "ж", "→", "✓", "測" }.First(character => font.Check(character).Substitutes.Count == 1);
    }

    private static byte[] Render(string text, string align = "left") => Renderer.RenderPng(
        new RenderableDocument(40m, 12m,
        [
            new RenderableText(0m, 0m, 0m, false, false, text, 40m, 12m, 20m, Family, "normal", align, "#000000")
        ]),
        new Dictionary<string, string>(),
        _ => null);

    [Fact]
    public void ACharacterTheFontLacks_IsDrawnFromTheFileTheEditorGets()
    {
        var character = LackingCharacter();
        using var font = new LabelFont(Family, bold: false);
        var (substitute, characters) = Assert.Single(font.Check($"A{character}").Substitutes);
        Assert.Equal(character, characters);
        Assert.Same(substitute, SubstituteFonts.Find(substitute.Id));

        using var downloaded = SKTypeface.FromData(SKData.CreateCopy(substitute.File.Data));
        using var expected = LabelFont.Create(downloaded, 10f);
        Assert.True(expected.ContainsGlyphs(character));
        Assert.Equal(expected.MeasureText(character), font.Measure(character, 10f), 3);
        Assert.NotEqual(Render(Unprintable), Render(character));
    }

    [Fact]
    public void MixedText_IsAsWideAsItsParts_AndAlignsAsAWhole()
    {
        var text = $"AB{LackingCharacter()}CD";
        using var font = new LabelFont(Family, bold: false);

        Assert.Equal(
            font.Measure("AB", 5f) + font.Measure(LackingCharacter(), 5f) + font.Measure("CD", 5f),
            font.Measure(text, 5f), 3);

        using var left = SKBitmap.Decode(Render(text));
        using var right = SKBitmap.Decode(Render(text, "right"));
        var shift = (40f - font.Measure(text, 20f * 0.352778f)) * 300f / 25.4f;
        Assert.InRange(FirstInk(right) - FirstInk(left), shift - 2, shift + 2);
    }

    [Fact]
    public void CharactersNoFontHas_AreReported()
    {
        using var font = new LabelFont(Family, bold: false);
        var (substitutes, missing) = font.Check($"A{Unprintable}");
        Assert.Empty(substitutes);
        Assert.Equal(Unprintable, missing);

        var field = new RenderableDynamicField(0m, 0m, 0m, false, false, "name", 40m, 12m, 20m, Family, "normal", "left", "#000000");
        var warnings = Renderer.TextWarnings(
            new RenderableDocument(40m, 12m, [field]), new Dictionary<string, string> { ["name"] = $"A{Unprintable}" });
        Assert.Contains("come out as boxes", Assert.Single(warnings));
    }

    [Fact]
    public void AFamilyThatIsNotInstalled_NamesTheFontUsedInItsPlace()
    {
        using var font = new LabelFont("Definitely Not Installed 7f3a", bold: false);

        var (substitute, characters) = Assert.Single(font.Check("Ab").Substitutes);

        Assert.Equal("Ab", characters);
        Assert.Equal(font.Typeface.FamilyName, substitute.Typeface.FamilyName);
    }

    [Fact]
    public void InvisibleCharacters_LeaveNoBox() => Assert.Equal(Render("AB"), Render("A\uFE0F\u2060B"));

    [Fact]
    public void AFontFile_KnowsWhetherItHasBoldLetters()
    {
        Assert.True(BundledFonts.File("Lato", bold: true)!.Bold);
        Assert.False(BundledFonts.File("Lato", bold: false)!.Bold);

        using var bold = FontResolver.Typeface("Lato", bold: true);
        using var regular = FontResolver.Typeface("Lato", bold: false);
        Assert.True(FontFile.Of(bold)!.Bold);
        Assert.False(FontFile.Of(regular)!.Bold);
    }

    [Fact]
    public void BoldText_ThickensASubstituteWithoutBoldLetters()
    {
        var character = LackingCharacter();
        using var font = new LabelFont(Family, bold: true);
        var substitute = Assert.Single(font.Check(character).Substitutes).Key;
        if (substitute.File.Bold)
        {
            return; // This computer has a bold font for it.
        }

        Assert.True(Ink(font) > Ink(new LabelFont(Family, bold: false)));

        int Ink(LabelFont labelFont)
        {
            using var bitmap = new SKBitmap(200, 200);
            using var canvas = new SKCanvas(bitmap);
            using var paint = new SKPaint { Color = SKColors.Black };
            canvas.Clear(SKColors.White);
            labelFont.Draw(canvas, character, 20f, 150f, 120f, SKTextAlign.Left, paint);
            return bitmap.Pixels.Count(pixel => pixel.Red < 128);
        }
    }

    [Fact]
    public void AFontFromACollection_IsServedAsAFileOfItsOwn()
    {
        var single = BundledFonts.File("Lato", bold: true)!.Data;
        using var typeface = SKTypeface.FromData(SKData.CreateCopy(Collection(BundledFonts.File("Roboto", bold: false)!.Data, single)), 1);

        var file = FontFile.Of(typeface);

        Assert.Equal("font/ttf", file!.ContentType);
        using var extracted = SKTypeface.FromData(SKData.CreateCopy(file.Data));
        Assert.Equal("Lato", extracted.FamilyName);
        using var original = SKTypeface.FromData(SKData.CreateCopy(single));
        Assert.Equal(original.TableCount, extracted.TableCount);
        using var expected = LabelFont.Create(original, 10f);
        using var actual = LabelFont.Create(extracted, 10f);
        Assert.Equal(expected.MeasureText("Größe 42"), actual.MeasureText("Größe 42"));
    }

    /// <summary>Joins font files to a TrueType collection.</summary>
    private static byte[] Collection(params byte[][] fonts)
    {
        var file = new List<byte>(new byte[12 + 4 * fonts.Length]);
        var starts = new List<int>();

        foreach (var font in fonts)
        {
            var copy = font.ToArray();
            var start = file.Count;
            starts.Add(start);

            for (var table = 0; table < BinaryPrimitives.ReadUInt16BigEndian(copy.AsSpan(4)); table++)
            {
                var offset = copy.AsSpan(12 + 16 * table + 8);
                BinaryPrimitives.WriteUInt32BigEndian(offset, BinaryPrimitives.ReadUInt32BigEndian(offset) + (uint)start);
            }

            file.AddRange(copy);
            file.AddRange(new byte[-copy.Length & 3]);
        }

        var data = file.ToArray();
        Encoding.ASCII.GetBytes("ttcf").CopyTo(data, 0);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), (uint)fonts.Length);
        for (var i = 0; i < fonts.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12 + 4 * i), (uint)starts[i]);
        }

        return data;
    }

    private static int FirstInk(SKBitmap bitmap) =>
        Enumerable.Range(0, bitmap.Width).First(x => Enumerable.Range(0, bitmap.Height).Any(y => bitmap.GetPixel(x, y).Red < 128));
}
