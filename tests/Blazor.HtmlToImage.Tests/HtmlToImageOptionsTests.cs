using Xunit;
using System.Text.Json;
using Shouldly;

namespace Kebechet.Blazor.HtmlToImage.Tests;

/// <summary>
/// The JSON property names are a wire contract with html-to-image's own option object. A rename on
/// the C# side that is not mirrored in <c>[JsonPropertyName]</c> silently stops the option reaching
/// the library - the capture still succeeds, just ignoring the setting.
/// </summary>
public class HtmlToImageOptionsTests
{
    /// <summary>
    /// Every option html-to-image reads in the entry points this wrapper calls - toPng, toJpeg, toSvg,
    /// toCanvas, toImageData, getFontEmbedCSS - plus the members html-to-image-interop.js consumes
    /// itself. Upstream's <c>type</c> is absent on purpose: only its <c>toBlob</c> reads it, and the
    /// wrapper never calls <c>toBlob</c>.
    /// </summary>
    private static readonly string[] _consumedOptionNames =
    [
        "width", "height", "backgroundColor", "canvasWidth", "canvasHeight", "style",
        "includeStyleProperties", "quality", "cacheBust", "includeQueryParams", "imagePlaceholder",
        "pixelRatio", "skipFonts", "preferredFontFormat", "fontEmbedCSS", "skipAutoScale",
        "fetchRequestInit", "jpegDpi", "waitForFonts", "stabilizationAttempts", "timeout", "cloneTimeSliceMs",
        "excludeCssClasses", "excludeSelector", "stylePropertiesBySelector", "shouldLeaveBrokenImagesBlank",
    ];

    [Fact]
    public void Serialize_EveryMember_IsReadByTheInteropOrByUpstream()
    {
        // Arrange
        var options = new HtmlToImageOptions();

        // Act
        var json = JsonSerializer.Serialize(options);

        // Assert
        // An option nothing reads still serializes, still reaches the browser and still lets the
        // capture succeed - it just never does anything, which no capture test can tell apart from a
        // value that happened to match the default.
        using var document = JsonDocument.Parse(json);
        var serializedNames = document.RootElement.EnumerateObject().Select(x => x.Name).ToList();
        serializedNames.ShouldBeSubsetOf(_consumedOptionNames);
    }

    [Fact]
    public void Serialize_OptionsWithUpstreamNames_UsesExactUpstreamCasing()
    {
        // Arrange
        var options = new HtmlToImageOptions
        {
            BackgroundColor = "#fff",
            CanvasWidth = 100,
            PixelRatio = 3,
            CacheBust = true,
            IncludeQueryParams = true,
            ImagePlaceholder = "data:image/png;base64,AAA",
            SkipAutoScale = true,
            SkipFonts = false,
            PreferredFontFormat = "woff2",
            FontEmbedCss = ".a{}",
            IncludeStyleProperties = ["color"],
            JpegDpi = 300,
            WaitForFonts = true,
            StabilizationAttempts = 2,
            CaptureTimeoutMs = 1000,
            CloneTimeSliceMs = 0
        };

        // Act
        var json = JsonSerializer.Serialize(options);

        // Assert
        json.ShouldContain("\"backgroundColor\"");
        json.ShouldContain("\"canvasWidth\"");
        json.ShouldContain("\"pixelRatio\"");
        json.ShouldContain("\"cacheBust\"");
        json.ShouldContain("\"includeQueryParams\"");
        json.ShouldContain("\"imagePlaceholder\"");
        json.ShouldContain("\"skipAutoScale\"");
        json.ShouldContain("\"skipFonts\"");
        json.ShouldContain("\"preferredFontFormat\"");
        // Upstream spells this one with a capitalised acronym; camelCase would be silently ignored.
        json.ShouldContain("\"fontEmbedCSS\"");
        json.ShouldContain("\"includeStyleProperties\"");
        json.ShouldContain("\"jpegDpi\"");
        json.ShouldContain("\"waitForFonts\"");
        json.ShouldContain("\"stabilizationAttempts\"");
        json.ShouldContain("\"timeout\"");
        json.ShouldContain("\"cloneTimeSliceMs\"");
    }

    [Fact]
    public void Serialize_DefaultOptions_LeavesEveryMemberNull()
    {
        // Arrange
        var options = new HtmlToImageOptions();

        // Act
        var json = JsonSerializer.Serialize(options);

        // Assert
        // Every value must be null so the interop layer can drop it and let html-to-image apply its
        // own default. A non-null default here would silently override upstream behaviour.
        using var document = JsonDocument.Parse(json);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            property.Value.ValueKind.ShouldBe(JsonValueKind.Null, $"{property.Name} should be unset by default");
        }
    }

    [Fact]
    public void Serialize_MaxResultBytes_StaysOnTheDotNetSide()
    {
        // Arrange
        var options = new HtmlToImageOptions { MaxResultBytes = 64L * 1024 * 1024 };

        // Act
        var json = JsonSerializer.Serialize(options);

        // Assert
        // The limit is enforced when .NET reads the result stream; the browser has no use for it.
        json.ShouldNotContain("maxResultBytes", Case.Insensitive);
    }

    [Fact]
    public void Serialize_WrapperOnlyMembers_AreCarriedForTheInterop()
    {
        // Arrange
        var options = new HtmlToImageOptions
        {
            ExcludeCssClasses = ["screenshot-ignore"],
            ExcludeSelector = "[data-private]",
            StylePropertiesBySelector = new() { ["svg path"] = ["fill"] },
            ShouldLeaveBrokenImagesBlank = true
        };

        // Act
        var json = JsonSerializer.Serialize(options);

        // Assert
        json.ShouldContain("\"excludeCssClasses\"");
        json.ShouldContain("\"excludeSelector\"");
        json.ShouldContain("\"stylePropertiesBySelector\":{\"svg path\":[\"fill\"]}");
        json.ShouldContain("\"shouldLeaveBrokenImagesBlank\"");
    }
}
