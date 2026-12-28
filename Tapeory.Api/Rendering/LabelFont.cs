using System.Text;
using SkiaSharp;

namespace Tapeory.Api.Rendering;

/// <summary>
/// The font of a text box, together with the substitutes for the characters it lacks. Measuring
/// and drawing go through here, so fitted text allows for the substitutes' widths.
/// </summary>
public sealed class LabelFont(string family, bool bold) : IDisposable
{
    // Glyph advances are linear in the size, so one font measures for every size.
    private const float ReferenceSize = 10f;

    /// <param name="Thicken">For bold text in a font without bold letters.</param>
    private readonly record struct Face(SKTypeface Typeface, bool Thicken);

    private readonly Dictionary<Face, SKFont> _measuring = [];

    // Where the system can thicken letters, it already has.
    private Face Own => new(Typeface, false);

    public SKTypeface Typeface { get; } = FontResolver.Typeface(family, bold);

    /// <summary>
    /// Sizes are in millimetres on a canvas scaled up to the output resolution, so a font is often
    /// only a few units tall. Hinting would snap each glyph's advance to whole units at that size,
    /// and the scale-up turns the rounding into visibly uneven letter spacing; unhinted, linear
    /// metrics keep the spacing true at any size.
    /// </summary>
    public static SKFont Create(SKTypeface typeface, float size, bool thicken = false) => new(typeface, size)
    {
        Hinting = SKFontHinting.None,
        Subpixel = true,
        LinearMetrics = true,
        Embolden = thicken
    };

    /// <summary>The width of one line at the given font size.</summary>
    public float Measure(string line, float size) =>
        Runs(line).Sum(run => Measuring(run.Face).MeasureText(run.Text)) * size / ReferenceSize;

    /// <summary>Draws one line. <paramref name="x"/> is its left edge, centre or right edge,
    /// depending on <paramref name="align"/>.</summary>
    public void Draw(SKCanvas canvas, string line, float x, float baseline, float size, SKTextAlign align, SKPaint paint)
    {
        var runs = Runs(line);

        if (runs.Count == 1)
        {
            using var font = Create(runs[0].Face.Typeface, size, runs[0].Face.Thicken);
            canvas.DrawText(runs[0].Text, x, baseline, align, font, paint);
            return;
        }

        x -= align switch
        {
            SKTextAlign.Center => Measure(line, size) / 2f,
            SKTextAlign.Right => Measure(line, size),
            _ => 0f
        };

        foreach (var (face, text) in runs)
        {
            using var font = Create(face.Typeface, size, face.Thicken);
            canvas.DrawText(text, x, baseline, SKTextAlign.Left, font, paint);
            x += Measuring(face).MeasureText(text) * size / ReferenceSize;
        }
    }

    /// <summary>
    /// The substitutes a text needs, each with the characters it stands in for, and the characters
    /// no installed font has, which print as boxes. If the family itself isn't installed, that
    /// includes the font used in its place.
    /// </summary>
    public (IReadOnlyDictionary<SubstituteFont, string> Substitutes, string Missing) Check(string text)
    {
        var own = Measuring(Own);
        var substitutes = new Dictionary<SubstituteFont, string>();
        var missing = new StringBuilder();
        var standIn = string.Equals(Typeface.FamilyName, family, StringComparison.OrdinalIgnoreCase)
            ? null
            : SubstituteFonts.Of(Typeface, bold);

        foreach (var character in text.EnumerateRunes().Distinct())
        {
            var has = own.ContainsGlyph(character.Value);

            if ((has && standIn is null) || (!has && SubstituteFonts.IsInvisible(character)))
            {
                continue;
            }

            if ((has ? standIn : SubstituteFonts.For(Typeface, bold, character)) is { } substitute)
            {
                substitutes[substitute] = substitutes.GetValueOrDefault(substitute) + character;
            }
            else
            {
                missing.Append(character);
            }
        }

        return (substitutes, missing.ToString());
    }

    /// <summary>Splits a line into stretches that are drawn with one font each.</summary>
    private List<(Face Face, string Text)> Runs(string line)
    {
        var own = Measuring(Own);

        if (own.ContainsGlyphs(line))
        {
            return [(Own, line)];
        }

        var runs = new List<(Face Face, string Text)>();
        var text = new StringBuilder();
        var current = Own;

        foreach (var character in line.EnumerateRunes())
        {
            var face = Own;

            if (!own.ContainsGlyph(character.Value))
            {
                if (SubstituteFonts.IsInvisible(character))
                {
                    continue;
                }

                if (SubstituteFonts.For(Typeface, bold, character) is { } substitute)
                {
                    face = new Face(substitute.Typeface, bold && !substitute.File.Bold);
                }
            }

            if (face != current && text.Length > 0)
            {
                runs.Add((current, text.ToString()));
                text.Clear();
            }

            current = face;
            text.Append(character);
        }

        runs.Add((current, text.ToString()));
        return runs;
    }

    private SKFont Measuring(Face face)
    {
        if (!_measuring.TryGetValue(face, out var font))
        {
            _measuring[face] = font = Create(face.Typeface, ReferenceSize, face.Thicken);
        }

        return font;
    }

    public void Dispose()
    {
        foreach (var font in _measuring.Values)
        {
            font.Dispose();
        }

        // Substitutes are shared and stay loaded; only the box's own font belongs to it.
        Typeface.Dispose();
    }
}
