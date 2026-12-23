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

    private const string SmallImage =
        "data:image/svg+xml,%3Csvg%20xmlns=%22http://www.w3.org/2000/svg%22%20width=%2220%22%20height=%2220%22/%3E";

    private const string OtherSmallImage =
        "data:image/svg+xml,%3Csvg%20xmlns=%22http://www.w3.org/2000/svg%22%20width=%2220%22%20height=%2220%22%3E%3Crect%20width=%2220%22%20height=%2220%22/%3E%3C/svg%3E";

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
    /// Only WebKit rasterises before large embedded images have decoded, so for an element that does not change
    /// only there is a second render worth its cost: on a phone it doubles the wait for a share image.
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
        await OpenLoadedPageAsync();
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
    /// A render copies the element as it was at one moment. Whatever changes while the first render runs is
    /// missing from it, so only a second one shows the element as the user sees it.
    /// </summary>
    [Theory]
    [InlineData("<b style='display: inline-block; width: 90px'>Text</b>", "poster.firstChild.textContent = 'Later'")]
    [InlineData("<b>Changed with the next frame</b>", "requestAnimationFrame(() => poster.firstChild.textContent = 'Later')")]
    [InlineData("<b>Added content</b>", "poster.append(document.createElement('hr'))")]
    [InlineData("<b style='opacity: 0'>Faded in by a script</b>", "poster.firstChild.style.opacity = 1")]
    [InlineData("<b>Late stylesheet</b>", "document.head.append(Object.assign(document.createElement('style'), { textContent: 'b { text-decoration: underline; }' }))")]
    [InlineData("<b>Late web font</b>", "document.fonts.add(await new FontFace('LateFont', \"local('Arial'), local('Liberation Sans'), local('DejaVu Sans')\").load())")]
    [InlineData("<b>Theme class on an ancestor</b>", "document.body.classList.add('dark')")]
    [InlineData("<b>Pushed aside by a neighbour</b>", "poster.insertAdjacentHTML('beforebegin', '<i style=\"float: left; width: 50px; height: 9px\"></i>')")]
    [InlineData("<b>Colour fading in on an ancestor</b>", "poster.parentElement.animate({ color: ['red', 'blue'] }, 10000).currentTime = 5000")]
    [InlineData("<style>b { border: 1px solid red; }</style><b>Style rule edited by a script</b>", "poster.firstChild.sheet.cssRules[0].style.borderColor = 'blue'")]
    [InlineData("<b>Style sheet adopted by the page</b>", "document.adoptedStyleSheets = [new CSSStyleSheet()]")]
    [InlineData("<b>Moved into a form with a field named like a DOM property</b>", "document.body.insertAdjacentHTML('beforeend', '<form><input name=\"parentElement\"></form>'); document.body.lastElementChild.append(poster.parentElement)")]
    [InlineData("<input>", "poster.firstChild.value = 'Later'")]
    [InlineData("<input type='checkbox'>", "poster.firstChild.checked = true")]
    [InlineData($"<video poster='{SmallImage}'></video>", "poster.firstChild.currentTime = 5")]
    [InlineData("<svg><circle r='9' stroke='red' stroke-dasharray='1 60'/></svg>", "poster.querySelector('circle').setAttribute('stroke-dasharray', '50 60')")]
    [InlineData("<style>@keyframes fade { from { opacity: 0; } } b::before { content: '*'; animation: fade 10s; }</style><b>Animation</b>", "poster.getAnimations({ subtree: true })[0].currentTime = 5000")]
    [InlineData($"<img src='{SmallImage}' width='20' height='20'>", $"poster.firstChild.src = '{OtherSmallImage}'; await poster.firstChild.decode()")]
    [InlineData("<canvas></canvas>", "poster.firstChild.getContext('2d').fillRect(0, 0, 9, 9)")]
    [InlineData("<div></div>", "poster.firstChild.shadowRoot.firstChild.textContent = 'Later in the shadow root'")]
    [InlineData("<iframe srcdoc='<b>Frame</b>'></iframe>", "poster.firstChild.contentDocument.body.textContent = 'Later in the frame'")]
    [InlineData("<form><input name='children'><b>Field named like a DOM property</b></form>", "poster.querySelector('b').textContent = 'Later'")]
    public async Task Capture_ElementChangesDuringTheFirstRender_RendersAgain(string markup, string change)
    {
        // Act
        var renderCount = await CaptureWithChangeDuringTheFirstRenderAsync(markup, change);

        // Assert
        Assert.InRange(renderCount, 2, 3);
        _fixture.AssertNoJsErrors();
    }


    /// <summary>
    /// What the picture does not show must not cost a second render: the pressed look of an excluded Share
    /// button, the element moving on the page, or content that only looks as if it could still change. Nor may
    /// the check keep the capture waiting: on a page that stops drawing frames, or one where
    /// <c>document.host</c> is an element, which leads from the document back into the page.
    /// </summary>
    [Theory]
    [InlineData("<b>Poster</b><button class='excluded'>Share</button>", "poster.lastChild.textContent = 'Sharing...'")]
    [InlineData("<b>Poster</b>", "poster.parentElement.before('Text above the poster')")]
    [InlineData("<b>Poster</b>", "if (navigator.vendor !== 'Apple Computer, Inc.') { window.requestAnimationFrame = () => 0; }")]
    [InlineData("<b>Poster</b><form name='host'></form>", "")]
    [InlineData("<iframe srcdoc='<b>Frame</b>'></iframe>", "")]
    [InlineData($"<video poster='{SmallImage}'></video>", "")]
    public async Task Capture_PictureDoesNotChangeDuringTheFirstRender_RendersAgainOnlyInWebKit(string markup, string change)
    {
        // Act
        var renderCount = await CaptureWithChangeDuringTheFirstRenderAsync(markup, change);

        // Assert
        if (_fixture.Browser.BrowserType.Name == "webkit")
        {
            Assert.InRange(renderCount, 2, 3);
        }
        else
        {
            Assert.Equal(1, renderCount);
        }
        _fixture.AssertNoJsErrors();
    }

    /// <summary>
    /// Captures a poster with default options and applies the change after the library has copied the element and
    /// before the first render returns. Not timed on purpose: a busy machine would move a timed change to another
    /// moment.
    /// </summary>
    private async Task<int> CaptureWithChangeDuringTheFirstRenderAsync(string markup, string change)
    {
        await OpenLoadedPageAsync();
        return await _fixture.Page.EvaluateAsync<int>(
            $@"async ([markup, change]) => {{
                const interop = await {ImportInterop};
                const panel = document.createElement('div');
                panel.style.width = '300px';
                const poster = panel.appendChild(document.createElement('div'));
                poster.innerHTML = markup;
                if (markup === '<div></div>') {{
                    poster.firstChild.attachShadow({{ mode: 'open' }}).innerHTML = '<b>Shadow root</b>';
                }}
                const frame = poster.querySelector('iframe');
                const frameLoaded = frame && new Promise(resolve => frame.addEventListener('load', resolve, {{ once: true }}));
                document.body.append(panel);
                await frameLoaded;


                const AsyncFunction = (async () => {{}}).constructor;
                const applyChange = new AsyncFunction('poster', change);
                const library = globalThis.htmlToImage;
                const originalToCanvas = library.toCanvas;
                let renderCount = 0;
                library.toCanvas = async (...args) => {{
                    renderCount++;
                    const canvas = await originalToCanvas(...args);
                    if (renderCount === 1) {{
                        await applyChange(poster);
                    }}
                    return canvas;
                }};
                try {{
                    await interop.toCanvas(poster, {{ pixelRatio: 1, skipFonts: true, excludeCssClasses: ['excluded'] }});
                    return renderCount;
                }} finally {{
                    library.toCanvas = originalToCanvas;
                    panel.remove();
                }}
            }}",
            new object[] { markup, change }).WaitAsync(TimeSpan.FromSeconds(60));
    }

    /// <summary>
    /// A form exposes its fields as properties of itself, and they win over the built-in ones: a field named
    /// "children" replaces <c>form.children</c>.
    /// </summary>
    [Theory]
    [InlineData("<input name='children' value='2'>")]
    [InlineData("<select name='children'><option>2</option></select>")]
    [InlineData("<input name='getBoundingClientRect'>")]
    public async Task Capture_FormFieldNamedLikeADomProperty_IsCapturedWithItsLateImage(string field)
    {
        // Arrange
        const string lateImageGlob = "**/img/late-image.svg";
        await OpenLoadedPageAsync();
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

    /// <summary>
    /// For a test that captures its own element. Waits for the story, because the page still changes while it
    /// starts: styles arrive during the capture, and leaving it early cancels downloads, which the next test
    /// would report as errors.
    /// </summary>
    private async Task OpenLoadedPageAsync()
    {
        var canvas = await _fixture.NavigateToStoryAsync("capture-htmltoimage--pixel-ratio");
        await canvas.GetByTestId("pixel-ratio-poster").WaitForAsync();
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
