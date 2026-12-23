using System.Text.Json.Serialization;

namespace Kebechet.Blazor.HtmlToImage;

/// <summary>
/// Options forwarded to html-to-image. Every member is nullable: leaving one unset is the only
/// signal for "keep html-to-image's own default". The one default this package changes is
/// <see cref="StabilizationAttempts"/> in WebKit.
/// </summary>
/// <remarks>
/// Upstream options that are JavaScript functions cannot cross JS interop without a round-trip per
/// DOM node. The useful ones are modelled as data the interop layer compiles into a function:
/// <see cref="ExcludeSelector"/> and <see cref="StylePropertiesBySelector"/>.
/// <para>
/// Upstream's <c>type</c> is not modelled: the method you call decides the output format.
/// </para>
/// </remarks>
public sealed class HtmlToImageOptions
{
    /// <summary>Width in pixels applied to the node before rendering.</summary>
    [JsonPropertyName("width")]
    public int? Width { get; set; }

    /// <summary>Height in pixels applied to the node before rendering.</summary>
    [JsonPropertyName("height")]
    public int? Height { get; set; }

    /// <summary>Any valid CSS color used as the background of the captured image.</summary>
    [JsonPropertyName("backgroundColor")]
    public string? BackgroundColor { get; set; }

    /// <summary>Width in pixels applied to the output canvas.</summary>
    [JsonPropertyName("canvasWidth")]
    public int? CanvasWidth { get; set; }

    /// <summary>Height in pixels applied to the output canvas.</summary>
    [JsonPropertyName("canvasHeight")]
    public int? CanvasHeight { get; set; }

    /// <summary>CSS properties copied onto the node's inline style before rendering.</summary>
    [JsonPropertyName("style")]
    public Dictionary<string, string>? Style { get; set; }

    /// <summary>
    /// Restricts style copying to these properties. On a large subtree, naming only what matters is
    /// markedly faster than copying every computed property.
    /// </summary>
    [JsonPropertyName("includeStyleProperties")]
    public string[]? IncludeStyleProperties { get; set; }

    /// <summary>
    /// Restricts style copying only for the elements a CSS selector matches, given as selector and
    /// style properties. Copying every computed style of every element takes most of a capture's
    /// time, so for hundreds of similar elements, such as the shapes of an SVG figure, naming the few
    /// properties they use makes the capture much faster. An element matched by several selectors
    /// keeps the properties of all of them; one matched by none keeps every style, or
    /// <see cref="IncludeStyleProperties"/> when that is set.
    /// </summary>
    /// <remarks>
    /// ⚠️ A property that is needed but not named is lost without an error. Compare the picture with
    /// one captured without this option.
    /// <para>
    /// ⚠️ With this option or <see cref="IncludeStyleProperties"/>, html-to-image does not move a captured
    /// element that is itself positioned back to the corner of the picture: one with
    /// <c>position: fixed; bottom: 0</c> gives a blank picture. Set <c>position</c> to <c>static</c> in
    /// <see cref="Style"/> for such an element.
    /// </para>
    /// </remarks>
    [JsonPropertyName("stylePropertiesBySelector")]
    public Dictionary<string, string[]>? StylePropertiesBySelector { get; set; }

    /// <summary>JPEG quality between 0 and 1. Ignored by the PNG and SVG entry points.</summary>
    [JsonPropertyName("quality")]
    public double? Quality { get; set; }

    /// <summary>
    /// Print density written into a JPEG, in dots per inch from 1 to 65535. Ignored by the PNG and SVG entry
    /// points. Makes large captures several seconds slower in the Android WebView.
    /// </summary>
    [JsonPropertyName("jpegDpi")]
    public int? JpegDpi { get; set; }

    /// <summary>Appends the current time to requested URLs so caches are bypassed.</summary>
    [JsonPropertyName("cacheBust")]
    public bool? CacheBust { get; set; }

    /// <summary>
    /// Whether URLs that differ only in their query string are different resources. They are by default;
    /// set false to load such a resource once and reuse it.
    /// </summary>
    [JsonPropertyName("includeQueryParams")]
    public bool? IncludeQueryParams { get; set; }

    /// <summary>
    /// Data URL substituted for an image that cannot be downloaded. An image that was downloaded but does
    /// not decode is not replaced; <see cref="ShouldLeaveBrokenImagesBlank"/> decides what happens then.
    /// </summary>
    [JsonPropertyName("imagePlaceholder")]
    public string? ImagePlaceholder { get; set; }

    /// <summary>
    /// Leaves an <c>img</c> or an SVG <c>image</c> that cannot be loaded blank and completes the capture. By
    /// default such an image fails the capture, with an error that names it.
    /// </summary>
    /// <remarks>
    /// Subscribing to <see cref="IHtmlToImageService.ImageLoadFailed"/> only reports the image; it does
    /// not change whether the capture fails.
    /// <para>
    /// An image that was downloaded but cannot be decoded makes the package capture the element a second
    /// time. Images chosen through <c>srcset</c> or <c>picture</c> can be wrong or blank in that capture.
    /// </para>
    /// </remarks>
    [JsonPropertyName("shouldLeaveBrokenImagesBlank")]
    public bool? ShouldLeaveBrokenImagesBlank { get; set; }

    /// <summary>
    /// Pixel ratio of the captured image. Defaults to the device's own ratio; set 1 to pin the
    /// output to CSS pixels regardless of display density.
    /// </summary>
    [JsonPropertyName("pixelRatio")]
    public double? PixelRatio { get; set; }

    /// <summary>
    /// Waits until the page's web fonts have loaded before measuring the element. Set it when capturing
    /// an element right after rendering it.
    /// </summary>
    [JsonPropertyName("waitForFonts")]
    public bool? WaitForFonts { get; set; }

    /// <summary>Skips downloading and embedding web fonts. Much faster when the capture has no custom fonts.</summary>
    [JsonPropertyName("skipFonts")]
    public bool? SkipFonts { get; set; }

    /// <summary>When set, only this font format is embedded and all others are ignored.</summary>
    [JsonPropertyName("preferredFontFormat")]
    public string? PreferredFontFormat { get; set; }

    /// <summary>
    /// Pre-computed font CSS to embed. Pair with <c>GetFontEmbedCssAsync</c> to compute the CSS once
    /// and reuse it across repeated captures instead of re-resolving fonts every time.
    /// </summary>
    [JsonPropertyName("fontEmbedCSS")]
    public string? FontEmbedCss { get; set; }

    /// <summary>Disables the automatic downscaling applied to very large images.</summary>
    [JsonPropertyName("skipAutoScale")]
    public bool? SkipAutoScale { get; set; }

    /// <summary>
    /// Elements carrying any of these CSS classes are dropped from the capture, along with their
    /// children. Compiled into upstream's <c>exclude</c> selectors by the interop layer.
    /// </summary>
    [JsonPropertyName("excludeCssClasses")]
    public string[]? ExcludeCssClasses { get; set; }

    /// <summary>
    /// Elements matching this CSS selector are dropped from the capture, along with their children.
    /// Combined with <see cref="ExcludeCssClasses"/> when both are set.
    /// </summary>
    [JsonPropertyName("excludeSelector")]
    public string? ExcludeSelector { get; set; }

    /// <summary>
    /// Request options applied to every resource html-to-image fetches while inlining the subtree -
    /// images, fonts, stylesheets. Set it when those resources need credentials or a specific CORS
    /// mode, which is the usual reason an otherwise-correct capture comes back with blank images.
    /// </summary>
    [JsonPropertyName("fetchRequestInit")]
    public FetchRequestInit? FetchRequestInit { get; set; }

    /// <summary>
    /// How many times the picture is drawn from the one copy of the element, 1 to 10; the last drawing is
    /// returned. Defaults to 3 in WebKit, so in Safari and in every iOS app, where a large CSS background
    /// image is missing from the first drawing; elsewhere html-to-image decides, and usually draws once. Set 1
    /// to save that time when the element has no such background. It does not wait for content that is still
    /// loading, because the element is copied only once.
    /// </summary>
    [JsonPropertyName("stabilizationAttempts")]
    public int? StabilizationAttempts { get; set; }

    /// <summary>
    /// Upper bound in milliseconds before a capture fails with an error. It applies to copying the
    /// element and to drawing the picture separately, so a capture can take up to twice as long.
    /// Defaults to 30000; 0 removes the bound, and a negative value fails the capture.
    /// </summary>
    [JsonPropertyName("timeout")]
    public int? CaptureTimeoutMs { get; set; }

    /// <summary>
    /// How long, in milliseconds, copying the element may block the page before it lets the browser handle
    /// other work. Defaults to 16. With 0 the element is copied in one go, so nothing on the page can
    /// change halfway through, but a large element freezes the page for that long.
    /// </summary>
    [JsonPropertyName("cloneTimeSliceMs")]
    public int? CloneTimeSliceMs { get; set; }

    /// <summary>
    /// Largest result, in bytes, a capture may transfer back to .NET. Defaults to 32 MB. A larger
    /// result fails the capture instead of exhausting memory; raise it for very large captures at a
    /// high <see cref="PixelRatio"/>, whose size grows with the square of the ratio.
    /// </summary>
    /// <remarks>
    /// Enforced while .NET reads the result stream, so it never reaches the browser.
    /// </remarks>
    [JsonIgnore]
    public long? MaxResultBytes { get; set; }
}

/// <summary>
/// The subset of the browser's <c>RequestInit</c> that is meaningful for resource fetches during a
/// capture and can cross JS interop as data.
/// </summary>
/// <remarks>
/// <c>RequestInit</c> also carries members that are live JavaScript objects - <c>signal</c>,
/// <c>body</c>, <c>window</c> - which have no data representation. They are omitted rather than
/// half-modelled; the fields below are the ones that change whether a resource loads at all.
/// </remarks>
public sealed class FetchRequestInit
{
    /// <summary>CORS mode, e.g. <c>cors</c>, <c>no-cors</c>, <c>same-origin</c>.</summary>
    [JsonPropertyName("mode")]
    public string? Mode { get; set; }

    /// <summary>Whether cookies travel with the request: <c>omit</c>, <c>same-origin</c>, <c>include</c>.</summary>
    [JsonPropertyName("credentials")]
    public string? Credentials { get; set; }

    /// <summary>Cache mode, e.g. <c>default</c>, <c>no-store</c>, <c>reload</c>.</summary>
    [JsonPropertyName("cache")]
    public string? Cache { get; set; }

    /// <summary>Redirect handling: <c>follow</c>, <c>error</c>, <c>manual</c>.</summary>
    [JsonPropertyName("redirect")]
    public string? Redirect { get; set; }

    /// <summary>Referrer URL sent with the request.</summary>
    [JsonPropertyName("referrer")]
    public string? Referrer { get; set; }

    /// <summary>Referrer policy, e.g. <c>no-referrer</c>, <c>origin</c>.</summary>
    [JsonPropertyName("referrerPolicy")]
    public string? ReferrerPolicy { get; set; }

    /// <summary>Subresource-integrity metadata for the fetched resource.</summary>
    [JsonPropertyName("integrity")]
    public string? Integrity { get; set; }

    /// <summary>Additional request headers.</summary>
    [JsonPropertyName("headers")]
    public Dictionary<string, string>? Headers { get; set; }
}
