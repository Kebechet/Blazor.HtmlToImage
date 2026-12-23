using Microsoft.Playwright;
using Xunit;

namespace Blazor.HtmlToImage.E2E;

/// <summary>
/// Covers the options and entry points added for full upstream coverage. An option that serializes
/// correctly but never reaches html-to-image produces a capture that looks plausible and ignores the
/// setting, which is exactly what a unit test cannot see.
/// </summary>
[Collection(DemoCollectionDefinition.Name)]
public sealed class OptionCoverageTests
{
    private readonly DemoFixture _fixture;

    public OptionCoverageTests(DemoFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ToCanvasAsync_ReturnsALiveCanvasWithRealDimensions()
    {
        // Arrange
        var canvas = await _fixture.NavigateToStoryAsync("capture-htmltoimage--canvas");

        // Act
        var state = await _fixture.CaptureAsync(canvas, "canvas");

        // Assert
        // The dimensions are read back off the canvas element over interop, so a non-zero size
        // proves an actual HTMLCanvasElement crossed the boundary rather than a null reference.
        Assert.True(StoryState.Int(state, "width") > 0, $"Expected a real canvas width. State: {state}");
        Assert.True(StoryState.Int(state, "height") > 0, $"Expected a real canvas height. State: {state}");
        // The demo hands the reference back to page JS, which attaches the element - proving the
        // reference revives to the ORIGINAL live canvas, and that it survives disposing the handle.
        var isCanvasAttached = await _fixture.Page.EvaluateAsync<bool>(
            "() => !!document.querySelector('[data-testid=\"canvas-canvas-host\"] canvas')");
        Assert.True(isCanvasAttached, "Expected the live canvas element attached to the page.");
        _fixture.AssertNoJsErrors();
    }

    [Fact]
    public async Task ImageLoadFailed_ReportsAnImageThatCouldNotResolve()
    {
        // Arrange
        var canvas = await _fixture.NavigateToStoryAsync("capture-htmltoimage--broken-images");

        // Act
        var state = await _fixture.CaptureAsync(canvas, "broken");

        // Assert
        // The poster contains one deliberately unresolvable image.
        Assert.True(
            StoryState.Int(state, "failedImages") > 0,
            $"Expected the failed image to be reported. State: {state}");
        // The story sets ShouldLeaveBrokenImagesBlank, so the capture succeeds despite the failure.
        Assert.True(StoryState.Bool(state, "isPng"), $"Expected a PNG despite the broken image. State: {state}");
        _fixture.AssertNoJsErrors();
    }

    [Fact]
    public async Task CanvasWidthAndHeight_SizeTheOutputIndependentlyOfTheElement()
    {
        // Arrange
        var canvas = await _fixture.NavigateToStoryAsync("capture-htmltoimage--explicit-size");

        // Act
        var state = await _fixture.CaptureAsync(canvas, "size");

        // Assert
        // The story renders the node at 260x160 and exports onto a 520x320 canvas. Reading the
        // dimensions from the PNG's IHDR chunk is what distinguishes "the option was passed" from
        // "the encoded image really is that size".
        Assert.Equal(520, StoryState.Int(state, "width"));
        Assert.Equal(320, StoryState.Int(state, "height"));
        _fixture.AssertNoJsErrors();
    }

    [Fact]
    public async Task StyleOverride_ReachesThePixels_NotJustTheOptions()
    {
        // Arrange
        var canvas = await _fixture.NavigateToStoryAsync("capture-htmltoimage--style-overrides");

        // Act
        var state = await _fixture.CaptureAsync(canvas, "style");

        // Assert
        Assert.True(StoryState.Bool(state, "isPng"), $"Expected a PNG. State: {state}");
        // The story overrides the background to #b4231f - a colour nowhere in the on-screen design.
        // The clone's inner layout under IncludeStyleProperties is not pixel-stable (white text can
        // land anywhere), so sample five interior points and require a majority to be that red:
        // if the Style dictionary never reached the clone, all five would be the dark #101418 ramp.
        var points = new (double X, double Y)[] { (0.15, 0.5), (0.5, 0.85), (0.85, 0.5), (0.85, 0.85), (0.5, 0.15) };
        var reddish = 0;
        foreach (var point in points)
        {
            var pixel = await _fixture.SamplePreviewPixelAsync("style", point.X, point.Y);
            if (pixel[0] > 120 && pixel[1] < 90 && pixel[2] < 80)
            {
                reddish++;
            }
        }

        Assert.True(reddish >= 3, $"Expected the overridden #b4231f background in the capture; {reddish}/5 sampled points were red.");
        _fixture.AssertNoJsErrors();
    }

    [Fact]
    public async Task FontOptions_CaptureSucceeds_AndGetFontEmbedCssRoundTrips()
    {
        // Arrange
        var canvas = await _fixture.NavigateToStoryAsync("capture-htmltoimage--fonts-and-caching");

        // Act
        var state = await _fixture.CaptureAsync(canvas, "fonts");

        // Assert
        // SkipFonts, PreferredFontFormat, CacheBust, IncludeQueryParams and SkipAutoScale all travel
        // together here; any one of them arriving malformed aborts the capture.
        Assert.True(StoryState.Bool(state, "isPng"), $"Expected a PNG. State: {state}");
        // The story calls GetFontEmbedCssAsync before capturing and reports the CSS length. Zero is
        // the CORRECT value for a page with no web fonts - the assertion is that the call
        // round-tripped and returned a string, i.e. the value is present rather than null.
        Assert.True(
            state.TryGetProperty("fontCssLength", out var fontCssLength) &&
            fontCssLength.ValueKind == System.Text.Json.JsonValueKind.Number &&
            fontCssLength.GetInt32() >= 0,
            $"Expected GetFontEmbedCssAsync to round-trip. State: {state}");
        _fixture.AssertNoJsErrors();
    }

    [Fact]
    public async Task FetchRequestInit_PartiallySet_StillLoadsTheImagesItFetches()
    {
        // Arrange
        var canvas = await _fixture.NavigateToStoryAsync("capture-htmltoimage--fetch-request-init");
        await canvas.GetByTestId("fetch-fetched-image").WaitForAsync();
        var imageFraction = await _fixture.Page.EvaluateAsync<double[]>(
            @"() => {
                const poster = document.querySelector('[data-testid=""fetch-poster""]').getBoundingClientRect();
                const image = document.querySelector('[data-testid=""fetch-fetched-image""]').getBoundingClientRect();
                return [
                    (image.x - poster.x + image.width / 2) / poster.width,
                    (image.y - poster.y + image.height / 2) / poster.height,
                ];
            }");

        // Act
        var state = await _fixture.CaptureAsync(canvas, "fetch");

        // Assert
        Assert.True(StoryState.Bool(state, "isPng"), $"Expected a PNG. State: {state}");
        // The story sets four RequestInit members and leaves four unset - the usual way to use it.
        // An unset member that reaches fetch() as null makes the browser reject the request.
        var pixel = await _fixture.SamplePreviewPixelAsync("fetch", imageFraction[0], imageFraction[1]);
        Assert.True(
            Math.Abs(pixel[0] - 0x2a) <= 12 && Math.Abs(pixel[1] - 0x9d) <= 12 && Math.Abs(pixel[2] - 0x8f) <= 12,
            $"Expected the fetched #2a9d8f square in the capture, sampled rgba({pixel[0]},{pixel[1]},{pixel[2]},{pixel[3]}).");
        _fixture.AssertNoJsErrors();
    }

    /// <summary>
    /// A property left out is lost, and only for the elements the selector matches. Several selectors
    /// matching one element add up.
    /// </summary>
    [Fact]
    public async Task StylePropertiesBySelector_LimitsTheCopiedStylesOfMatchingElementsOnly()
    {
        // Arrange
        // In the page, not in the element: a style sheet inside the element is copied along with it.
        const string css = """
            .square { position: absolute; top: 0; width: 20px; height: 20px; background-color: rgb(255, 0, 0); }
            .figure { position: absolute; top: 50px; left: 0; }
            rect { fill: rgb(0, 0, 255); stroke: rgb(0, 255, 0); stroke-width: 10px; }
            """;
        const string markup = """
            <i class="square" style="left: 0"></i>
            <i class="square" style="left: 50px"></i>
            <svg class="figure" width="40" height="40"><rect width="40" height="40"/></svg>
            <svg class="figure" width="40" height="40" style="left: 50px"><rect class="outlined" width="40" height="40"/></svg>
            """;
        int[][] points = [[10, 10], [60, 10], [20, 70], [2, 70], [70, 70], [52, 70]];
        var options = new
        {
            stylePropertiesBySelector = new Dictionary<string, string[]>
            {
                [".square:last-of-type"] = ["position", "top", "left", "width", "height"],
                ["svg rect"] = ["fill"],
                [".outlined"] = ["stroke", "stroke-width"],
            },
        };
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        await _fixture.Page.AddStyleTagAsync(new PageAddStyleTagOptions { Content = css });

        // Act
        var capture = await _fixture.CaptureMarkupAsync(markup, options, points);

        // Assert
        Assert.Null(capture.Error);
        const string red = "255,0,0,255", blue = "0,0,255,255", green = "0,255,0,255", nothing = "0,0,0,0";
        Assert.Equal([red, nothing, blue, blue, blue, green], capture.Colors);
        _fixture.AssertNoJsErrors();
    }

    /// <summary>
    /// WebKit finishes the first drawing of a large CSS background image before it has decoded the image.
    /// </summary>
    [Fact]
    public async Task Capture_LargeBackgroundImage_IsDrawn()
    {
        // Arrange
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        const int captureCount = 3;
        var colors = new List<string>();

        // Act
        for (var i = 0; i < captureCount; i++)
        {
            // Every capture gets an image of its own, because a decoded one is drawn at once.
            var imageUrl = await _fixture.Page.EvaluateAsync<string>(
                @"async size => {
                    const canvas = document.createElement('canvas');
                    canvas.width = canvas.height = size;
                    const context = canvas.getContext('2d');
                    context.fillStyle = 'red';
                    context.fillRect(0, 0, size, size);
                    return URL.createObjectURL(await new Promise(resolve => canvas.toBlob(resolve)));
                }",
                1000 + i);
            var capture = await _fixture.CaptureMarkupAsync($"<div style='height: 100px; background: url({imageUrl}) 0 0 / cover'></div>", new { }, [[50, 50]]);
            Assert.Null(capture.Error);
            colors.AddRange(capture.Colors);
        }

        // Assert
        // WebKit never tells when the image is ready, so a rare blank one remains possible.
        Assert.True(colors.Count(x => x == "255,0,0,255") >= captureCount - 1, $"Sampled: {string.Join(" | ", colors)}");
        _fixture.AssertNoJsErrors();
    }

    [Fact]
    public async Task ExcludeCssClasses_EmptyName_IsIgnored()
    {
        // Arrange
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");

        // Act
        var capture = await _fixture.CaptureMarkupAsync("<div style='height: 100px; background: red'></div>", new { excludeCssClasses = new[] { "" } }, [[50, 50]]);

        // Assert
        Assert.Null(capture.Error);
        Assert.Equal(["255,0,0,255"], capture.Colors);
        _fixture.AssertNoJsErrors();
    }

    /// <summary>The server answers each query string with a colour of its own.</summary>
    [Theory]
    [InlineData(null, "255,0,0,255", "0,0,255,255")]
    [InlineData(false, "255,0,0,255", "255,0,0,255")]
    public async Task IncludeQueryParams_UrlsDifferingInTheirQuery_AreOneImageOnlyWhenFalse(bool? includeQueryParams, params string[] expectedColors)
    {
        // Arrange
        const string imageGlob = "**/img/colour.svg*";
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        await _fixture.Page.RouteAsync(imageGlob, route => route.FulfillAsync(new RouteFulfillOptions
        {
            ContentType = "image/svg+xml",
            Body = $"<svg xmlns='http://www.w3.org/2000/svg' width='20' height='20'><rect width='20' height='20' fill='{(route.Request.Url.Contains("red") ? "red" : "blue")}'/></svg>",
        }));
        const string markup = """
            <img src="img/colour.svg?red" alt="" width="20" height="20" style="position: absolute; left: 0; top: 0">
            <img src="img/colour.svg?blue" alt="" width="20" height="20" style="position: absolute; left: 0; top: 30px">
            """;

        try
        {
            // Act
            var capture = await _fixture.CaptureMarkupAsync(markup, new { includeQueryParams }, [[10, 10], [10, 40]]);

            // Assert
            Assert.Null(capture.Error);
            Assert.Equal(expectedColors, capture.Colors);
            _fixture.AssertNoJsErrors();
        }
        finally
        {
            await _fixture.Page.UnrouteAsync(imageGlob);
        }
    }

    /// <summary>Utility classes such as Tailwind's contain characters a CSS selector would read as syntax.</summary>
    [Theory]
    [InlineData("md:hidden")]
    [InlineData("w-1/2")]
    [InlineData("top-[3px]")]
    public async Task ExcludeCssClasses_ClassWithSelectorSyntaxInItsName_ExcludesTheElement(string cssClass)
    {
        // Arrange
        var markup = $"<div class='{cssClass}' style='width: 50px; height: 50px; background: red'></div>";
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");

        // Act
        var capture = await _fixture.CaptureMarkupAsync(markup, new { excludeCssClasses = new[] { cssClass } }, [[10, 10]]);

        // Assert
        Assert.Null(capture.Error);
        Assert.Equal(["0,0,0,0"], capture.Colors);
        _fixture.AssertNoJsErrors();
    }
}
