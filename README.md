[!["Buy Me A Coffee"](https://www.buymeacoffee.com/assets/img/custom_images/orange_img.png)](https://www.buymeacoffee.com/kebechet)

# Blazor.HtmlToImage
[![NuGet Version](https://img.shields.io/nuget/v/Kebechet.Blazor.HtmlToImage)](https://www.nuget.org/packages/Kebechet.Blazor.HtmlToImage/)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Kebechet.Blazor.HtmlToImage)](https://www.nuget.org/packages/Kebechet.Blazor.HtmlToImage/)
[![Build](https://github.com/Kebechet/Blazor.HtmlToImage/actions/workflows/build.yml/badge.svg)](https://github.com/Kebechet/Blazor.HtmlToImage/actions/workflows/build.yml)
[![codecov](https://codecov.io/gh/Kebechet/Blazor.HtmlToImage/graph/badge.svg)](https://codecov.io/gh/Kebechet/Blazor.HtmlToImage)
[![Storybook](https://img.shields.io/badge/storybook-live%20demo-ff4785)](https://kebechet.github.io/Blazor.HtmlToImage/)
![Last updated](https://img.shields.io/github/last-commit/Kebechet/Blazor.HtmlToImage/main?label=last%20updated)
[![Twitter](https://img.shields.io/twitter/url/https/twitter.com/samuel_sidor.svg?style=social&label=Follow%20samuel_sidor)](https://x.com/samuel_sidor)

> 💼 **Need a developer for a Blazor or .NET MAUI Blazor Hybrid app?** I wrote this package and contribute to .NET MAUI. [Contact me →](https://www.linkedin.com/in/samuel-sidor/)

Blazor wrapper for [html-to-image](https://github.com/bubkoo/html-to-image): capture any DOM element as PNG, JPEG, SVG, raw bytes or pixel data.

The html-to-image build is **vendored and pinned** inside the package and injected by a Blazor JS initializer, so there is no npm step, no CDN, and no `<script>` tag to add. That matters beyond convenience: a CDN reference breaks a MAUI or hybrid app offline, lets a shipped store build change behaviour without a release, and counts as downloading executable code at runtime under App Store guideline 2.5.2.

**[Live storybook](https://kebechet.github.io/Blazor.HtmlToImage/)** - interactive stories for the main features.

## Installation

```bash
dotnet add package Kebechet.Blazor.HtmlToImage
```

Register the service:

```csharp
using Kebechet.Blazor.HtmlToImage;

builder.Services.AddHtmlToImage();
```

## Usage

```razor
@inject IHtmlToImageService _htmlToImage

<div @ref="_poster" class="poster">
    <h1>Bench press - 120 kg x 5</h1>
    <button class="capture-ignore" @onclick="Capture">Share</button>
</div>

@code {
    private ElementReference _poster;

    private async Task Capture()
    {
        var png = await _htmlToImage.ToPngBytesAsync(_poster, new HtmlToImageOptions
        {
            PixelRatio = 3,
            BackgroundColor = "#0b0b0b",
            ExcludeCssClasses = ["capture-ignore"],
        });

        // upload, save, or hand to a native share sheet
    }
}
```

Every method also takes a DOM id instead of an `ElementReference`:

```csharp
var dataUrl = await _htmlToImage.ToPngAsync("poster");
```

### Data URL vs. bytes

`ToPngAsync` returns a `data:image/png;base64,...` string, matching upstream. `ToPngBytesAsync` returns the raw `byte[]`. Prefer the bytes overload for anything you intend to upload or save: a poster at `PixelRatio = 3` is several megabytes, and a data URL is the same image as base64 text - roughly 33% larger.

Both come back over a JS interop **stream**, never as a single interop message - which matters on Blazor Server, where one message is capped at 32 KB by default and a larger one closes the circuit. The largest result a capture may return is `MaxResultBytes` (default 32 MB).

In a MAUI `BlazorWebView` the stream does not avoid base64 entirely: the WebView bridge only carries text, so `blazor.webview.js` base64-encodes each chunk on its way across. Streaming there keeps every bridge message small; it does not remove the encoding.

### Cancellation

Every method takes a `CancellationToken`. Cancelling stops the caller waiting; it does not stop the browser. A cancelled capture still runs to completion (or to `CaptureTimeoutMs`) in the page and its result is discarded.

### Hosting models

Blazor WebAssembly, Blazor Server (interactive server render mode) and Blazor Hybrid (MAUI `BlazorWebView`). The browser suite runs captures in a WebAssembly app and in a Server app pinned to SignalR's default 32 KB message limit; MAUI is verified on devices by hand.

### Excluding elements from the capture

```csharp
new HtmlToImageOptions
{
    ExcludeCssClasses = ["capture-ignore", "debug-overlay"],
    ExcludeSelector = "[data-private]",
}
```

Excluding a node excludes its whole subtree. A selector the browser cannot parse fails the capture.

### Repeated captures of the same subtree

Font resolution dominates the cost of a capture that uses web fonts. Resolve once and reuse:

```csharp
var fontCss = await _htmlToImage.GetFontEmbedCssAsync(_poster);

foreach (var frame in frames)
{
    var png = await _htmlToImage.ToPngBytesAsync(_poster, new HtmlToImageOptions
    {
        FontEmbedCss = fontCss,
    });
}
```

### Faster captures of elements with many nodes

html-to-image copies every computed style of every node, and that takes most of a capture's time. When an element holds hundreds of similar nodes, such as the shapes of an SVG figure, name the few properties they use:

```csharp
new HtmlToImageOptions
{
    StylePropertiesBySelector = new()
    {
        ["svg path"] = ["fill", "fill-rule", "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin"],
    },
}
```

A node matched by several selectors keeps the properties of all of them, and one matched by none keeps every style. On a poster with 372 SVG paths this took a capture from 2.3 to 1.2 s on a Samsung A53 and from 1.4 to 0.7 s on an iPhone 11.

⚠️ A property that is needed but not named is lost without an error. Compare the picture with one captured without the option.

⚠️ With this option or `IncludeStyleProperties`, html-to-image does not move a captured element that is itself positioned back to the corner of the picture: one with `position: fixed; bottom: 0` gives a blank picture. Add `Style = new() { ["position"] = "static" }` for such an element.

### A capture is a snapshot of the moment you call it

The element is copied once, and the picture is drawn from that copy. What arrives later is missing: an image or a style sheet that is still loading, a font, the end of an entry animation. When you capture an element right after rendering it, wait for those first. `WaitForFonts = true` waits for the fonts.

The page keeps working while a large element is being copied, so a change in the middle of it can end up half in the picture. `CloneTimeSliceMs = 0` copies the element in one go, and blocks the page for that long.

`CaptureTimeoutMs` (default 30000, 0 for no limit) ends a capture that would otherwise wait forever, for example for an image request that never answers. It applies to copying the element and to drawing the picture separately.

`StabilizationAttempts` draws the picture several times from the same copy and returns the last drawing. In WebKit, so in Safari and in every iOS app, it defaults to 3, because a large CSS background image is missing from the first drawing there. Set it to 1 to save that time when the element has no such background. An `<img>` does not have this problem, so prefer one for a picture that must not be missing.

### Images that cannot be loaded

By default an `<img>` or an SVG `<image>` that cannot be loaded fails the capture, with an error that names the image and the reason. So does the poster of a `<video>`. Two options change that:

| Option | What happens |
|---|---|
| `ShouldLeaveBrokenImagesBlank = true` | The capture completes and the image's place stays blank. An image that was downloaded but cannot be decoded makes the package capture the element a second time, and images chosen through `srcset` or `<picture>` can be wrong or blank in that capture. A video poster that cannot be decoded still fails it |
| `ImagePlaceholder = "data:..."` | An image that cannot be downloaded is replaced by this one. An image that was downloaded but cannot be decoded still fails the capture |

A CSS background image never fails the capture. When it cannot be loaded, it is left out.

The `ImageLoadFailed` event reports the URLs of images that cannot be loaded. It only reports; subscribing does not change whether the capture fails. Two kinds of image are not reported: those after an image that has failed the capture, and CSS background images that were downloaded but cannot be decoded.

## Upgrading from 1.11.13.x

2.3.3 bundles html-to-image 2, a rewrite of the library. What breaks or behaves differently:

- **`StabilizeAttempts` is gone.** Captures no longer repeat until two of them match, so a capture shows only what was there when you called it. Wait for images, style sheets and animations first. `StabilizationAttempts` is a different option: it redraws the same copy of the element.
- **Subscribing to `ImageLoadFailed` no longer makes the capture succeed.** Set `ShouldLeaveBrokenImagesBlank = true` to keep that behaviour.
- **`ImageLoadFailed` reports the image's URL**, also when `ImagePlaceholder` replaces the image. For a data URL it reports only the media type part.
- **URLs that differ only in their query string are different images now.** Set `IncludeQueryParams = false` to treat them as one.
- **Elements with hundreds of nodes are copied more slowly**, because every style of every node is copied. SVG figures are affected most; see [Faster captures](#faster-captures-of-elements-with-many-nodes).
- **The page can change while an element is being copied.** Set `CloneTimeSliceMs = 0` to rule that out.
- **A scrolled element is captured at its scroll position**, no longer from its top.
- **`CaptureTimeoutMs = 0` removes the time limit** and a negative value fails the capture. Both meant 30 seconds.
- **A capture without a size fails** instead of returning an empty picture: a hidden element, `Width = 0` or `CanvasWidth = 0`.
- **`Quality = 0` is the lowest JPEG quality.** It was treated as 1.
- **The download grows** from about 7 to 105 KB gzipped.

## Coverage vs. html-to-image 2.3.3

Every upstream function that captures an element is reachable, and so is every option that can be expressed as data.

**Entry points:** `toPng`, `toJpeg`, `toSvg`, `toCanvas` and `getFontEmbedCSS` map to `ToPngAsync`, `ToJpegAsync`, `ToSvgAsync`, `ToCanvasAsync` and `GetFontEmbedCssAsync`. `ToPixelDataAsync` returns the width and height with the bytes, so it calls `toImageData` rather than `toPixelData`. `toBlob`'s role is served by `ToPngBytesAsync` and `ToJpegBytesAsync` - see the deviation below. `createRenderer`, which shares resources and plugins between captures, is not exposed.

**Options:** 22 of 34 are passed on as they are, under upstream's names except for `timeout`, which is `CaptureTimeoutMs` here. 4 more are JavaScript functions or have a form that is easier to use from .NET, so they are reshaped:

| Upstream | Here |
|---|---|
| `exclude` | `ExcludeCssClasses`, `ExcludeSelector` |
| `stylePropertiesForNode` | `StylePropertiesBySelector` |
| `onImageErrorHandler` | `ShouldLeaveBrokenImagesBlank` |
| `onEvent` | `ImageLoadFailed` event, for failed images. Wired only while something is subscribed |

`FetchRequestInit` models the members that carry data; `signal`, `body` and `window` are live JavaScript objects.

The other 8 are left out: `filter`, `stylesheetFilter`, `onClone`, `onCloneNode`, `resources` and `plugins` are JavaScript functions or objects with no data form, `signal` is a live object, and `type` is read only by `toBlob`, which this package never calls. `Serialize_EveryMember_IsReadByTheInteropOrByUpstream` keeps an option that nothing reads from being added.

Coverage is measured against html-to-image's published type definitions, `lib/types.d.ts`, and re-checked on every upstream version bump.

### Deliberate deviations from upstream

⚠️ **`ToPngBytesAsync` and `ToJpegBytesAsync` never call `canvas.toBlob`,** which is what upstream's `toBlob` uses.

They take the data URL and decode it into a `Blob`. In the Android WebView, and so in every .NET MAUI app on Android, `canvas.toBlob` took 4.2 s to encode a 1812 x 2764 PNG that `toDataURL` encoded in 0.1 s, to the same bytes (Pixel 6, WebView 159). Pinned by the `Capture_PngBytesWhileCanvasToBlobNeverCallsBack_StillReturnsThePng` browser test. `JpegDpi` is the exception: upstream writes the density through `canvas.toBlob`.

⚠️ **`StabilizationAttempts` defaults to 3 in WebKit.** Upstream draws once on iOS, and every tested CSS background image, 600 x 600 px and larger, was missing from the picture on an iPhone 11 (iOS 26.2). With 2 and with 3 drawings none was missing in 36 captures each, but on a page with 5 images of 1200 x 1200 px it was still missing in 2 of 3 runs. Pinned by the `Capture_LargeBackgroundImage_IsDrawn` browser test.

## Captures stall in hidden tabs

⚠️ **A capture started while the tab is hidden or fully occluded makes no progress until the tab is visible again.** If that happens within `CaptureTimeoutMs`, the capture then completes normally. If the tab stays hidden longer, the capture fails with the timeout error. The same applies to a MAUI app sent to the background during a capture.

The browser causes this: html-to-image waits for `img.decode()`, and Chrome does not decode images for a hidden page. Timers still fire there, which is why the timeout does. A capture made in response to a user action in a visible tab never sees this. It matters only if a capture races a tab switch, or if you drive the page from automation that keeps it in the background.

## Vendored library provenance

| | |
|---|---|
| Version | html-to-image 2.3.3 |
| File | `wwwroot/html-to-image.js` |
| Source | npm tarball `html-to-image-2.3.3.tgz`, `package/dist/html-to-image.js` |
| SHA-256 | `4aac730a01ff081321d4fd0e4281a846db20376ce2f6cf2c8e9c33658732122b` |
| Size | 347 KB, 105 KB gzipped |

The file is shipped exactly as published, and `VendoredBundleTests` fails if it no longer matches the hash above.

## Versioning

The first three parts of the version track the bundled html-to-image release - `2.3.3` and `2.3.3.x` bundle html-to-image 2.3.3 - and the fourth is this wrapper's own revision. That leaves no part to signal a breaking change, so ⚠️ **a revision can contain breaking changes to the wrapper's API**; each release's notes list them under "Breaking".

## License

[MIT](LICENSE). html-to-image is itself [MIT licensed](https://github.com/bubkoo/html-to-image/blob/master/LICENSE).
