using Microsoft.Playwright;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Blazor.HtmlToImage.E2E;

[CollectionDefinition(Name)]
public sealed class DemoCollectionDefinition : ICollectionFixture<DemoFixture>
{
    public const string Name = "BlazingStory demo";
}

/// <summary>The BlazingStory demo - a standalone Blazor WebAssembly app - open in a real browser.</summary>
public sealed class DemoFixture : BrowserAppFixture
{
    protected override string ProjectPath => Path.Combine("demo", "Blazor.HtmlToImage.Demo.csproj");

    /// <summary>
    /// Navigates straight to a story canvas, then waits until the vendored library is actually on
    /// the page.
    /// </summary>
    /// <remarks>
    /// The canvas page (<c>iframe.html</c>) is what BlazingStory's shell hosts in an iframe anyway,
    /// so addressing it directly is faster and steadier - no sidebar, no panels, no cross-frame hop.
    /// <para>
    /// Waiting on <c>globalThis.htmlToImage</c> rather than on Blazor's first paint is the point:
    /// the package injects the script from its JS initializer, and that injection is exactly what
    /// these tests exist to prove. A capture fired before it resolves would fail for a reason that
    /// has nothing to do with the wrapper.
    /// </para>
    /// </remarks>
    public async Task<ILocator> NavigateToStoryAsync(string storyId)
    {
        ClearJsErrors();
        var url = $"{BaseUrl}/iframe.html?viewMode=story&id={storyId}&e2e={Guid.NewGuid():N}";
        await Page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

        await Page.WaitForFunctionAsync(
            "() => typeof globalThis.htmlToImage !== 'undefined'",
            null,
            new PageWaitForFunctionOptions { Timeout = 60_000 });

        // BlazingStory sets this class on <html> last. A capture that runs before it sees the page change.
        await Page.WaitForFunctionAsync(
            "() => document.documentElement.classList.contains('_blazing_story_ready_for_visible')",
            null,
            new PageWaitForFunctionOptions { Timeout = 60_000 });

        return Page.Locator("body");
    }

    /// <summary>Clicks a story's Capture button and waits for the panel to report a finished capture.</summary>
    public async Task<System.Text.Json.JsonElement> CaptureAsync(ILocator canvas, string testId)
    {
        await canvas.GetByTestId($"{testId}-capture").ClickAsync();

        return await StoryState.WaitForAsync(
            canvas,
            $"{testId}-state",
            state => state.TryGetProperty("hasCaptured", out var captured) && captured.GetBoolean(),
            $"the {testId} story to finish capturing");
    }

    /// <summary>
    /// Captures <paramref name="markup"/> through the interop module, for options and content no story shows.
    /// </summary>
    /// <param name="markup">Placed in a 100 x 100 px box, whose coordinates the sampled points use.</param>
    /// <param name="options">The options as the interop receives them.</param>
    /// <param name="points">Points whose colours are returned as "r,g,b,a".</param>
    /// <param name="isImageLoadFailedSubscribed">Whether failed images are reported, as with a subscribed event.</param>
    public async Task<MarkupCapture> CaptureMarkupAsync(string markup, object options, int[][]? points = null, bool isImageLoadFailedSubscribed = false)
    {
        var state = await Page.EvaluateAsync<System.Text.Json.JsonElement>(
            @"async ([markup, options, points, isImageLoadFailedSubscribed]) => {
                const interop = await import(new URL('_content/Kebechet.Blazor.HtmlToImage/html-to-image-interop.js', document.baseURI).href);
                const poster = document.createElement('div');
                poster.style.cssText = 'position: relative; width: 100px; height: 100px; overflow: hidden';
                poster.innerHTML = markup;
                document.body.append(poster);
                const failedImages = [];
                const errorListener = { invokeMethodAsync: async (name, url) => { failedImages.push(url); } };
                try {
                    const canvas = await interop.toCanvas(poster, { pixelRatio: 1, skipFonts: true, ...options }, isImageLoadFailedSubscribed ? errorListener : null);
                    const context = canvas.getContext('2d');
                    return { colors: points.map(([x, y]) => context.getImageData(x, y, 1, 1).data.join()), failedImages, error: null };
                } catch (error) {
                    return { colors: [], failedImages, error: error instanceof Error ? error.message : String(error) };
                } finally {
                    poster.remove();
                }
            }",
            new object[] { markup, options, points ?? [], isImageLoadFailedSubscribed });

        return new MarkupCapture(
            state.GetProperty("colors").EnumerateArray().Select(x => x.GetString()!).ToArray(),
            state.GetProperty("failedImages").EnumerateArray().Select(x => x.GetString()!).ToArray(),
            state.GetProperty("error").GetString());
    }

    /// <summary>
    /// Samples one pixel of a story's preview image, at fractional coordinates of its natural size.
    /// Returns [r, g, b, a].
    /// </summary>
    /// <remarks>
    /// This is what turns "the capture succeeded" into "the option reached the pixels": the preview
    /// is drawn onto a scratch canvas and read back, so the assertion is against the encoded image
    /// the library actually produced. Data-URL images are same-origin, so the canvas is not tainted.
    /// </remarks>
    public async Task<int[]> SamplePreviewPixelAsync(string testId, double xFraction, double yFraction)
    {
        return await Page.EvaluateAsync<int[]>(
            @"([id, xf, yf]) => new Promise((resolve, reject) => {
                const img = document.querySelector(`[data-testid=""${id}-preview""]`);
                if (!img) { reject(new Error('no preview image for ' + id)); return; }
                const sample = () => {
                    const canvas = document.createElement('canvas');
                    canvas.width = img.naturalWidth;
                    canvas.height = img.naturalHeight;
                    const ctx = canvas.getContext('2d');
                    ctx.drawImage(img, 0, 0);
                    const x = Math.min(canvas.width - 1, Math.round(canvas.width * xf));
                    const y = Math.min(canvas.height - 1, Math.round(canvas.height * yf));
                    resolve([...ctx.getImageData(x, y, 1, 1).data]);
                };
                img.complete && img.naturalWidth ? sample() : (img.onload = sample);
            })",
            new object[] { testId, xFraction, yFraction });
    }
}

/// <summary>What <see cref="DemoFixture.CaptureMarkupAsync"/> brought back from the page.</summary>
/// <param name="Colors">The sampled colours, empty when the capture failed.</param>
/// <param name="FailedImages">What was reported as <c>ImageLoadFailed</c>.</param>
/// <param name="Error">The message .NET would get, or null when the capture succeeded.</param>
public sealed record MarkupCapture(string[] Colors, string[] FailedImages, string? Error);
