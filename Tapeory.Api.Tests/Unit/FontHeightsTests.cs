using SkiaSharp;
using Tapeory.Api.Rendering;

namespace Tapeory.Api.Tests.Unit;

public class FontHeightsTests
{
    // Each of these fonts has other values for Windows, which would print the text lower there.
    [Theory]
    [InlineData("Roboto", 1900f / 2048f, 500f / 2048f)]
    [InlineData("Montserrat", 0.968f, 0.251f)]
    [InlineData("Quicksand", 1f, 0.25f)]
    public void ComeFromTheFontFile_OnEverySystem(string family, float ascent, float descent)
    {
        using var typeface = BundledFonts.Typeface(family, bold: false)!;

        var heights = FontHeights.Of(typeface);

        Assert.Equal(ascent, heights.Ascent, 0.0005f);
        Assert.Equal(descent, heights.Descent, 0.0005f);
    }

    [Fact]
    public void AreTheOnesSkiaUsesOnLinux()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        foreach (var family in BundledFonts.FamilyNames.Concat(SKFontManager.Default.FontFamilies))
        {
            foreach (var bold in new[] { false, true })
            {
                using var typeface = FontResolver.Typeface(family, bold);
                using var font = new SKFont(typeface, 1000f) { Hinting = SKFontHinting.None, LinearMetrics = true };
                var metrics = font.Metrics;
                var (ascent, descent) = FontHeights.Of(typeface);

                // Skia rounds the heights of bitmap fonts (such as emoji) to whole pixels of the bitmap.
                Assert.True(
                    Math.Abs(ascent * 1000 + metrics.Ascent) < 5 && Math.Abs(descent * 1000 - metrics.Descent) < 5,
                    $"{family} (bold: {bold}): {ascent}, {descent} instead of {-metrics.Ascent / 1000}, {metrics.Descent / 1000}");
            }
        }
    }
}
