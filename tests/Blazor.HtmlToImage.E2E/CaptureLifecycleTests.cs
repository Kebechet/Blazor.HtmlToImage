using System.Diagnostics;
using Microsoft.Playwright;
using Xunit;

namespace Blazor.HtmlToImage.E2E;

/// <summary>
/// How captures behave over time: bounded when they would otherwise never finish, and kept apart when
/// several run at once on the one scoped service.
/// </summary>
[Collection(DemoCollectionDefinition.Name)]
public sealed class CaptureLifecycleTests
{
    private const string ImportInterop =
        "import(new URL('_content/Kebechet.Blazor.HtmlToImage/html-to-image-interop.js', document.baseURI).href)";

    private readonly DemoFixture _fixture;

    public CaptureLifecycleTests(DemoFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Capture_ImageRequestThatNeverAnswers_FailsWithTheTimeoutError()
    {
        // Arrange
        // A context of its own: holding a request open would otherwise stall the shared page.
        await using var context = await _fixture.Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        // Neither fulfilled, continued nor aborted, so the request stays open and html-to-image's fetch
        // of the image never settles - only CaptureTimeoutMs (1500 in this story) can end the capture.
        await page.RouteAsync("**/img/never-arrives.png", _ => Task.CompletedTask);
        await page.GotoAsync(
            $"{_fixture.BaseUrl}/iframe.html?viewMode=story&id=capture-htmltoimage--capture-timeout",
            new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync(
            "() => typeof globalThis.htmlToImage !== 'undefined'",
            null,
            new PageWaitForFunctionOptions { Timeout = 60_000 });
        var canvas = page.Locator("body");
        var stopwatch = Stopwatch.StartNew();

        // Act
        await canvas.GetByTestId("timeout-capture").ClickAsync();
        var state = await StoryState.WaitForAsync(canvas, "timeout-state", StoryState.IsFinished, "the hanging capture to time out");

        // Assert
        Assert.False(StoryState.Bool(state, "hasCaptured"), $"Expected the capture to fail. State: {state}");
        Assert.Contains("did not complete within 1500 ms", state.GetProperty("error").GetString());
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(8), $"Expected the timeout to end the capture promptly, took {stopwatch.Elapsed}.");
    }

    /// <summary>
    /// Only WebKit rasterises before large embedded images have decoded, so for a loaded element only there is
    /// a second render worth its cost: on a phone it doubles the wait for a share image.
    /// </summary>
    [Fact]
    public async Task Capture_DefaultStabilizeAttempts_RendersAgainOnlyInWebKit()
    {
        // Arrange
        var isWebKit = _fixture.Browser.BrowserType.Name == "webkit";
        var canvas = await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        await CountRendersAsync();

        try
        {
            // Act
            var state = await _fixture.CaptureAsync(canvas, "pixel-ratio");

            // Assert
            Assert.True(StoryState.Bool(state, "isPng"), $"Expected PNG magic bytes. State: {state}");
            var renderCount = await RenderCountAsync();
            if (isWebKit)
            {
                Assert.InRange(renderCount, 2, 3);
            }
            else
            {
                Assert.Equal(1, renderCount);
            }
            _fixture.AssertNoJsErrors();
        }
        finally
        {
            await StopCountingRendersAsync();
        }
    }

    /// <summary>
    /// A render copies the element's sizes at that moment. An image without fixed dimensions has none until it
    /// loads, so a single render of a poster captured as soon as it is on the page would come back cut off.
    /// </summary>
    [Theory]
    [InlineData("<img src=\"img/late-image.svg\">", false)]
    [InlineData("<img src=\"img/late-image.svg\">", true)]
    [InlineData("<video poster=\"img/late-image.svg\"></video>", false)]
    public async Task Capture_ImageStillLoading_HasTheSizeOfTheLoadedElement(string markup, bool isInShadowRoot)
    {
        // Arrange
        const string lateImageGlob = "**/img/late-image.svg";
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        await _fixture.Page.RouteAsync(lateImageGlob, ServeLateImageAsync);

        try
        {
            // Act
            var heights = await _fixture.Page.EvaluateAsync<int[]>(
                $@"async ([markup, isInShadowRoot]) => {{
                    const interop = await {ImportInterop};
                    const poster = document.createElement('div');
                    poster.style.width = '200px';
                    const host = poster.appendChild(document.createElement('div'));
                    (isInShadowRoot ? host.attachShadow({{ mode: 'open' }}) : host).innerHTML = markup;
                    document.body.append(poster);
                    const canvas = await interop.toCanvas(poster, {{ pixelRatio: 1 }});
                    const deadline = performance.now() + 5000;
                    while (poster.getBoundingClientRect().height < 400 && performance.now() < deadline) {{
                        await new Promise(resolve => setTimeout(resolve, 50));
                    }}
                    return [canvas.height, Math.round(poster.getBoundingClientRect().height)];
                }}",
                new object[] { markup, isInShadowRoot });

            // Assert
            Assert.True(heights.Last() >= 400, $"Expected the image to have loaded, the element is {heights.Last()} px high.");
            Assert.Equal(heights.Last(), heights.First());
            _fixture.AssertNoJsErrors();
        }
        finally
        {
            await _fixture.Page.UnrouteAsync(lateImageGlob);
        }
    }

    /// <summary>
    /// Text is measured in its fallback font until the web font arrives. The font starts loading only once the
    /// element is laid out, which has not happened yet when it is captured right after it was added.
    /// </summary>
    [Fact]
    public async Task Capture_FontStillLoading_RendersAgainOnEveryEngine()
    {
        // Arrange
        const string lateFontGlob = "**/fonts/late-font.woff2";
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        await _fixture.Page.RouteAsync(lateFontGlob, async route =>
        {
            await Task.Delay(300);
            await route.FulfillAsync(new RouteFulfillOptions { Status = 404 });
        });
        await CountRendersAsync();

        try
        {
            // Act
            await _fixture.Page.EvaluateAsync(
                $@"async () => {{
                    const interop = await {ImportInterop};
                    const style = document.createElement('style');
                    style.textContent = '@font-face {{ font-family: LateFont; src: url(fonts/late-font.woff2); }}';
                    const poster = document.createElement('div');
                    poster.style.fontFamily = 'LateFont, sans-serif';
                    poster.textContent = 'Late font';
                    document.head.append(style);
                    document.body.append(poster);
                    await interop.toCanvas(poster, {{ pixelRatio: 1, skipFonts: true }});
                }}");

            // Assert
            Assert.InRange(await RenderCountAsync(), 2, 3);
        }
        finally
        {
            await StopCountingRendersAsync();
            await _fixture.Page.UnrouteAsync(lateFontGlob);
        }
    }

    /// <summary>
    /// A first render taken while an entry animation runs shows it half way, and nothing tells whether the
    /// document in an iframe has finished loading. An endless animation never settles, so waiting for it to
    /// would only cost renders.
    /// </summary>
    [Theory]
    [InlineData("<b style='animation: poster-fade 10s'>Entering</b>", false, false, true)]
    [InlineData("<b style='animation: poster-fade 10s'>Entering</b>", true, false, true)]
    [InlineData("<iframe srcdoc='<b>Frame</b>'></iframe>", false, false, true)]
    [InlineData("<b style='animation: poster-fade 1s infinite'>Spinning</b>", false, false, false)]
    [InlineData("<b style='animation: poster-fade 1ms'>Entered</b>", false, true, false)]
    public async Task Capture_ContentThatCanStillChange_RendersAgain(string markup, bool isInShadowRoot, bool isAnimationFinished, bool canStillChange)
    {
        // Arrange
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        var isWebKit = await _fixture.Page.EvaluateAsync<bool>("() => navigator.vendor === 'Apple Computer, Inc.'");
        await CountRendersAsync();

        try
        {
            // Act
            await _fixture.Page.EvaluateAsync(
                $@"async ([markup, isInShadowRoot, isAnimationFinished]) => {{
                    const interop = await {ImportInterop};
                    const poster = document.createElement('div');
                    const host = poster.appendChild(document.createElement('div'));
                    (isInShadowRoot ? host.attachShadow({{ mode: 'open' }}) : host).innerHTML =
                        '<style>@keyframes poster-fade {{ from {{ opacity: 0; }} }}</style>' + markup;
                    document.body.append(poster);
                    if (isAnimationFinished) {{
                        // Not a fixed delay: on a busy machine no frame may be drawn during it, and the animation
                        // is then still at its start.
                        await Promise.all(poster.getAnimations({{ subtree: true }}).map(animation => animation.finished));
                    }}
                    await interop.toCanvas(poster, {{ pixelRatio: 1, skipFonts: true }});
                }}",
                new object[] { markup, isInShadowRoot, isAnimationFinished });

            // Assert
            var renderCount = await RenderCountAsync();
            if (canStillChange || isWebKit)
            {
                Assert.InRange(renderCount, 2, 3);
            }
            else
            {
                Assert.Equal(1, renderCount);
            }
        }
        finally
        {
            await StopCountingRendersAsync();
        }
    }

    /// <summary>
    /// A form exposes its fields as properties of itself, and they win over the built-in ones: a field named
    /// "children" replaces <c>form.children</c>.
    /// </summary>
    [Theory]
    [InlineData("<input name='children' value='2'>")]
    [InlineData("<select name='children'><option>2</option></select>")]
    public async Task Capture_FormFieldNamedLikeADomProperty_IsCapturedWithItsLateImage(string field)
    {
        // Arrange
        const string lateImageGlob = "**/img/late-image.svg";
        await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        await _fixture.Page.RouteAsync(lateImageGlob, ServeLateImageAsync);

        try
        {
            // Act
            var heights = await _fixture.Page.EvaluateAsync<int[]>(
                $@"async field => {{
                    const interop = await {ImportInterop};
                    const poster = document.createElement('div');
                    poster.innerHTML = `<form>${{field}}<img src=""img/late-image.svg""></form>`;
                    document.body.append(poster);
                    const canvas = await interop.toCanvas(poster, {{ pixelRatio: 1 }});
                    await poster.querySelector('img').decode();
                    return [canvas.height, Math.round(poster.getBoundingClientRect().height)];
                }}",
                field);

            // Assert
            Assert.True(heights.Last() >= 400, $"Expected the image to have loaded, the element is {heights.Last()} px high.");
            Assert.Equal(heights.Last(), heights.First());
            _fixture.AssertNoJsErrors();
        }
        finally
        {
            await _fixture.Page.UnrouteAsync(lateImageGlob);
        }
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(3, 2, 3)]
    public async Task Capture_ExplicitStabilizeAttempts_AppliesToEveryEngine(int stabilizeAttempts, int minimumRenderCount, int maximumRenderCount)
    {
        // Arrange
        var canvas = await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        await canvas.GetByTestId("pixel-ratio-poster").WaitForAsync();
        await CountRendersAsync();

        try
        {
            // Act
            await _fixture.Page.EvaluateAsync(
                $@"async stabilizeAttempts => {{
                    const interop = await {ImportInterop};
                    await interop.toStream(document.querySelector('[data-testid=""pixel-ratio-poster""]'), 'png', {{ stabilizeAttempts, pixelRatio: 1 }});
                }}",
                stabilizeAttempts);

            // Assert
            Assert.InRange(await RenderCountAsync(), minimumRenderCount, maximumRenderCount);
            _fixture.AssertNoJsErrors();
        }
        finally
        {
            await StopCountingRendersAsync();
        }
    }

    private static async Task ServeLateImageAsync(IRoute route)
    {
        await Task.Delay(300);
        await route.FulfillAsync(new RouteFulfillOptions
        {
            ContentType = "image/svg+xml",
            Body = "<svg xmlns='http://www.w3.org/2000/svg' width='120' height='400'><rect width='120' height='400' fill='#2a9d8f'/></svg>",
        });
    }

    private Task<int> RenderCountAsync()
    {
        return _fixture.Page.EvaluateAsync<int>("() => globalThis.__renderCount");
    }

    private async Task CountRendersAsync()
    {
        await _fixture.Page.WaitForFunctionAsync("() => typeof globalThis.htmlToImage !== 'undefined'");
        await _fixture.Page.EvaluateAsync(
            @"() => {
                const library = globalThis.htmlToImage;
                globalThis.__originalToCanvas = library.toCanvas;
                globalThis.__renderCount = 0;
                library.toCanvas = (...args) => {
                    globalThis.__renderCount++;
                    return globalThis.__originalToCanvas(...args);
                };
            }");
    }

    private async Task StopCountingRendersAsync()
    {
        await _fixture.Page.EvaluateAsync("() => { globalThis.htmlToImage.toCanvas = globalThis.__originalToCanvas; }");
    }

    [Fact]
    public async Task Capture_TwoElementsAtOnce_EachReturnsItsOwnElement()
    {
        // Arrange
        var canvas = await _fixture.NavigateToStoryAsync("capture-htmltoimage--concurrent-captures");
        await canvas.GetByTestId("concurrent-narrow-poster").WaitForAsync();
        var cssWidths = await _fixture.Page.EvaluateAsync<int[]>(
            @"() => ['concurrent-poster', 'concurrent-narrow-poster'].map(id =>
                Math.round(document.querySelector(`[data-testid=""${id}""]`).getBoundingClientRect().width))");

        // Act
        var state = await _fixture.CaptureAsync(canvas, "concurrent");

        // Assert
        // The story starts both captures before awaiting either, at pixel ratio 1. Each PNG's IHDR
        // width has to be its own element's width - 320 and 200 - not the other one's.
        Assert.Equal(cssWidths.First(), StoryState.Int(state, "posterWidth"));
        Assert.Equal(cssWidths.Last(), StoryState.Int(state, "narrowPosterWidth"));
        Assert.NotEqual(cssWidths.First(), cssWidths.Last());
        _fixture.AssertNoJsErrors();
    }
}
