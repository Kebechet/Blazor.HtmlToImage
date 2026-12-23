using Microsoft.Playwright;
using Xunit;

namespace Blazor.HtmlToImage.E2E;

/// <summary>What happens to a capture, and what .NET is told, when an image or a text in it is broken.</summary>
[Collection(DemoCollectionDefinition.Name)]
public sealed class ImageFailureTests
{
    private const string MissingImageGlob = "**/img/missing.png";
    private const string UndecodableImageGlob = "**/img/undecodable.png";
    private const string RedPlaceholder = "data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20width='20'%20height='20'%3E%3Crect%20width='20'%20height='20'%20fill='red'/%3E%3C/svg%3E";

    private readonly DemoFixture _fixture;

    public ImageFailureTests(DemoFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>
    /// Subscribing to ImageLoadFailed must not decide whether the capture succeeds: an app that only wants to
    /// log broken images would start shipping pictures with images missing.
    /// </summary>
    [Theory]
    [InlineData("missing.png", "http 404", false)]
    [InlineData("missing.png", "http 404", true)]
    [InlineData("undecodable.png", "decode", false)]
    [InlineData("undecodable.png", "decode", true)]
    public async Task Capture_BrokenImage_FailsNamingTheImageWhetherOrNotSomeoneListens(string fileName, string reason, bool isSubscribed)
    {
        // Act
        var capture = await CaptureImageAsync(fileName, new { }, isSubscribed);

        // Assert
        Assert.Contains($"/img/{fileName} ({reason})", capture.Error);
        AssertReported(capture, fileName, isSubscribed);
    }

    [Theory]
    [InlineData("missing.png", false)]
    [InlineData("missing.png", true)]
    [InlineData("undecodable.png", false)]
    [InlineData("undecodable.png", true)]
    public async Task Capture_BrokenImageLeftBlank_Succeeds(string fileName, bool isSubscribed)
    {
        // Act
        var capture = await CaptureImageAsync(fileName, new { shouldLeaveBrokenImagesBlank = true }, isSubscribed);

        // Assert
        Assert.Null(capture.Error);
        Assert.Equal(["0,0,0,0"], capture.Colors);
        AssertReported(capture, fileName, isSubscribed);
    }

    [Fact]
    public async Task Capture_BrokenSvgImageLeftBlank_Succeeds()
    {
        // Arrange
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        const string markup = "<svg width='100' height='100'><image href='data:image/png;base64,AAAA' width='100' height='100'/></svg>";

        // Act
        var capture = await _fixture.CaptureMarkupAsync(markup, new { shouldLeaveBrokenImagesBlank = true }, [[10, 10], [50, 50]]);

        // Assert
        Assert.Null(capture.Error);
        Assert.Equal(["0,0,0,0", "0,0,0,0"], capture.Colors);
        _fixture.AssertNoJsErrors();
    }

    /// <summary>
    /// Handling broken images must not cost the working ones: html-to-image ignores srcset and picture
    /// sources as soon as it is given an image error handler.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Capture_ResponsiveImagesWhileBrokenOnesAreLeftBlank_ShowTheChosenSource(bool hasMissingImage)
    {
        // Arrange
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        const string blue = "data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20width='20'%20height='20'%3E%3Crect%20width='20'%20height='20'%20fill='blue'/%3E%3C/svg%3E";
        var missingImage = hasMissingImage
            ? "<img src='img/missing.png' alt='' width='20' height='20' style='position: absolute; left: 0; top: 60px'>"
            : string.Empty;
        var markup = $"""
            <picture><source srcset="{blue}"><img src="{RedPlaceholder}" alt="" width="20" height="20" style="position: absolute; left: 0; top: 0"></picture>
            <img srcset="{blue} 1x" src="{RedPlaceholder}" alt="" width="20" height="20" style="position: absolute; left: 0; top: 30px">
            {missingImage}
            """;
        await _fixture.Page.RouteAsync(MissingImageGlob, route => route.FulfillAsync(new RouteFulfillOptions { Status = 404 }));

        try
        {
            // Act
            var capture = await _fixture.CaptureMarkupAsync(markup, new { shouldLeaveBrokenImagesBlank = true }, [[10, 10], [10, 40], [10, 70]]);

            // Assert
            Assert.Null(capture.Error);
            Assert.Equal(["0,0,255,255", "0,0,255,255", "0,0,0,0"], capture.Colors);
            _fixture.AssertNoJsErrors();
        }
        finally
        {
            await _fixture.Page.UnrouteAsync(MissingImageGlob);
        }
    }

    [Fact]
    public async Task Capture_MissingImageWithAPlaceholder_ShowsThePlaceholderAndReportsTheImage()
    {
        // Act
        var capture = await CaptureImageAsync("missing.png", new { imagePlaceholder = RedPlaceholder }, isSubscribed: true);

        // Assert
        Assert.Null(capture.Error);
        Assert.Equal(["255,0,0,255"], capture.Colors);
        AssertReported(capture, "missing.png", isSubscribed: true);
    }

    /// <summary>
    /// XML does not allow most control characters, and the picture is drawn from an XML document. User text can
    /// contain them, for example when pasted from a PDF.
    /// </summary>
    [Fact]
    public async Task Capture_TextWithAControlCharacter_Succeeds()
    {
        // Arrange
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");

        // Act
        var capture = await _fixture.CaptureMarkupAsync("<div style='height: 100px; background: red'>Bench\u0001press</div>", new { }, [[90, 90]]);

        // Assert
        Assert.Null(capture.Error);
        Assert.Equal(["255,0,0,255"], capture.Colors);
        _fixture.AssertNoJsErrors();
    }

    private async Task<MarkupCapture> CaptureImageAsync(string fileName, object options, bool isSubscribed)
    {
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        await _fixture.Page.RouteAsync(MissingImageGlob, route => route.FulfillAsync(new RouteFulfillOptions { Status = 404 }));
        await _fixture.Page.RouteAsync(
            UndecodableImageGlob,
            route => route.FulfillAsync(new RouteFulfillOptions { ContentType = "image/png", Body = "not an image" }));
        try
        {
            var markup = $"<img src='img/{fileName}' alt='' style='position: absolute; left: 0; top: 0' width='20' height='20'>";
            var capture = await _fixture.CaptureMarkupAsync(markup, options, [[10, 10]], isSubscribed);
            _fixture.AssertNoJsErrors();
            return capture;
        }
        finally
        {
            await _fixture.Page.UnrouteAsync(MissingImageGlob);
            await _fixture.Page.UnrouteAsync(UndecodableImageGlob);
        }
    }

    private static void AssertReported(MarkupCapture capture, string fileName, bool isSubscribed)
    {
        if (!isSubscribed)
        {
            Assert.Empty(capture.FailedImages);
            return;
        }

        var failedImage = Assert.Single(capture.FailedImages);
        Assert.EndsWith($"/img/{fileName}", failedImage);
    }
}
