'use strict';

// Set by the JS initializer (Kebechet.Blazor.HtmlToImage.lib.module.js) before any component can
// render. Awaiting the script's own load event is the real readiness signal - polling for the
// global would still be a race on a slow device, only a noisier one.
const READY_PROMISE_KEY = '__kebechetHtmlToImageReady';
const LOAD_FUNCTION_KEY = '__kebechetHtmlToImageLoad';

async function getLibrary() {
	if (!globalThis.htmlToImage) {
		const ready = globalThis[READY_PROMISE_KEY];
		try {
			await ready;
		} catch {
			// The initializer's load failed. Load again rather than rethrowing the same rejection on
			// every later capture; the identity check keeps concurrent captures to a single reload.
			if (globalThis[READY_PROMISE_KEY] === ready) {
				globalThis[READY_PROMISE_KEY] = globalThis[LOAD_FUNCTION_KEY]();
			}
			await globalThis[READY_PROMISE_KEY];
		}
	}

	const library = globalThis.htmlToImage;
	if (!library) {
		throw new Error(
			'html-to-image did not load. The package injects it automatically via its Blazor JS ' +
			'initializer; if this app disables JS initializers, add a script tag for ' +
			'_content/Kebechet.Blazor.HtmlToImage/html-to-image.js instead.');
	}

	return library;
}

function resolveNode(target) {
	if (typeof target !== 'string') {
		return target;
	}

	const node = document.getElementById(target);
	if (!node) {
		throw new Error(`No element found with id "${target}".`);
	}

	return node;
}

function withoutUnsetMembers(source) {
	const result = {};
	for (const [key, value] of Object.entries(source)) {
		if (value !== null && value !== undefined) {
			result[key] = value;
		}
	}
	return result;
}

/**
 * StylePropertiesBySelector as upstream's `stylePropertiesForNode`. A node matched by several selectors keeps the
 * properties of all of them, one matched by none keeps what it would have kept without this option.
 */
function compileStyleProperties(stylePropertiesBySelector, includeStyleProperties) {
	const rules = Object.entries(stylePropertiesBySelector);
	return (node) => {
		const matches = rules.filter(([selector]) => node.matches(selector));
		return matches.length > 0 ? matches.flatMap(([, properties]) => properties) : includeStyleProperties;
	};
}

const IS_WEBKIT = navigator.vendor === 'Apple Computer, Inc.';

/**
 * WebKit finishes the first drawing of a large CSS background image before it has decoded the image, so the
 * image is missing. Upstream draws again only in desktop Safari 27.2, which leaves out iOS and every WKWebView.
 * 3 is what upstream uses there. It is not a guarantee: on a page short of memory the image can still be missing.
 */
const WEBKIT_STABILIZATION_ATTEMPTS = 3;

const TRANSPARENT_PIXEL = 'data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7';

/**
 * Upstream calls its image error handler with the copy of the failed image as `this`. Without a replacement
 * Chrome draws its broken-image icon into the picture.
 */
function blankBrokenImage() {
	this.setAttribute(this.localName === 'img' ? 'src' : 'href', TRANSPARENT_PIXEL);
}

/**
 * Blazor's interop serializer emits every unset nullable as JSON null. Passing those straight
 * through would override html-to-image's own defaults with null - so unset members are dropped
 * here rather than forwarded.
 * fetchRequestInit needs the same one level down: upstream hands it to fetch() as-is, and fetch
 * rejects null for mode, redirect, headers or referrer, so a partly-set FetchRequestInit would fail
 * every resource request.
 */
function buildOptions(options, errorListener) {
	const { excludeCssClasses, excludeSelector, stylePropertiesBySelector, shouldLeaveBrokenImagesBlank, fetchRequestInit, ...result } =
		withoutUnsetMembers(options ?? {});

	result.exclude = (excludeCssClasses ?? []).filter(Boolean).map(cssClass => `.${CSS.escape(cssClass)}`);
	if (excludeSelector) {
		result.exclude.push(excludeSelector);
	}
	if (stylePropertiesBySelector) {
		result.stylePropertiesForNode = compileStyleProperties(stylePropertiesBySelector, result.includeStyleProperties);
	}
	if (fetchRequestInit) {
		result.fetchRequestInit = withoutUnsetMembers(fetchRequestInit);
	}
	if (shouldLeaveBrokenImagesBlank) {
		result.imagePlaceholder ??= TRANSPARENT_PIXEL;
	}
	if (IS_WEBKIT) {
		result.stabilizationAttempts ??= WEBKIT_STABILIZATION_ATTEMPTS;
	}
	// Wired only when something is subscribed, so an unsubscribed capture pays no interop cost.
	if (errorListener) {
		const reportedImages = new Set();
		result.onEvent = (event) => {
			if (event.type === 'warning' && event.diagnostic.kind === 'image' && !reportedImages.has(event.diagnostic.resource)) {
				reportedImages.add(event.diagnostic.resource);
				errorListener.invokeMethodAsync('OnImageLoadFailed', event.diagnostic.resource)
					// Fire-and-forget: a scope torn down mid-capture disposes the reference, and that
					// rejection must not surface as an unhandled one.
					.catch(() => {});
			}
		};
	}

	return result;
}

/**
 * A transparent placeholder covers the images that cannot be downloaded. One that was downloaded but cannot be decoded
 * needs upstream's image error handler, and with a handler upstream stops selecting srcset and picture
 * sources. So the handler is used only in a second capture, once such an image has failed the first.
 */
async function captureNode(functionName, node, options, shouldLeaveBrokenImagesBlank) {
	const library = await getLibrary();
	try {
		return await library[functionName](node, options);
	} catch (error) {
		if (!shouldLeaveBrokenImagesBlank || error?.diagnostic?.reason !== 'decode') {
			throw error;
		}
		return await library[functionName](node, { ...options, onImageErrorHandler: blankBrokenImage });
	}
}

/**
 * Runs one of html-to-image's functions. Blazor passes only an error's message on to .NET, and upstream's messages
 * name neither the image that failed nor the option that raises the time limit.
 */
async function runLibrary(functionName, target, options, errorListener) {
	const node = resolveNode(target);
	try {
		return await captureNode(functionName, node, buildOptions(options, errorListener), options?.shouldLeaveBrokenImagesBlank);
	} catch (error) {
		const diagnostic = error?.diagnostic;
		if (diagnostic) {
			throw new Error(`${error.message}: ${diagnostic.resource} (${diagnostic.reason}${diagnostic.status ? ` ${diagnostic.status}` : ''})`);
		}
		if (error?.name === 'TimeoutError') {
			throw new Error(`html-to-image ${functionName} did not complete in time. Large captures can legitimately take longer - ` +
				'raise CaptureTimeoutMs if so.');
		}
		throw error;
	}
}

/**
 * Text results - data URLs, font CSS - go back as a Blob that .NET reads as a stream, never as a
 * string result. On Blazor Server a string result crosses SignalR as a single message, capped at
 * 32 KB by default, and a larger one closes the whole circuit; a data URL is routinely megabytes.
 * The leading byte-order mark keeps the Blob non-empty: Blazor refuses to stream zero bytes, and an
 * empty string is a valid answer (font CSS for a page with no web fonts). .NET strips it again.
 */
function asTextBlob(text) {
	return new Blob(['﻿', text], { type: 'text/plain;charset=utf-8' });
}

const DATA_URL_FUNCTIONS = { png: 'toPng', jpeg: 'toJpeg', svg: 'toSvg' };

function captureDataUrl(target, format, options, errorListener) {
	return runLibrary(DATA_URL_FUNCTIONS[format], target, options, errorListener);
}

export async function toDataUrl(target, format, options, errorListener) {
	return asTextBlob(await captureDataUrl(target, format, options, errorListener));
}

/**
 * Width and height as little-endian uint32 in front of the RGBA bytes - a wire contract with
 * PixelData.FromInteropBytes on the .NET side.
 */
const PIXEL_DATA_HEADER_BYTES = 8;

/**
 * Returns the raw Blob / ArrayBuffer, NOT a DotNet.createJSStreamReference(...) wrapper.
 *
 * Because the .NET side declares the result as IJSStreamReference, Blazor's own result converter
 * calls createJSStreamReference on whatever this returns. Wrapping it here too means the framework
 * re-wraps an already-wrapped marker object, which is neither a Blob nor a typed array, and the
 * call dies with "Supplied value is not a typed array or blob."
 */
export async function toStream(target, format, options, errorListener) {
	if (format === 'pixelData') {
		const imageData = await runLibrary('toImageData', target, options, errorListener);
		const result = new Uint8Array(PIXEL_DATA_HEADER_BYTES + imageData.data.length);
		const header = new DataView(result.buffer);
		header.setUint32(0, imageData.width, true);
		header.setUint32(4, imageData.height, true);
		result.set(imageData.data, PIXEL_DATA_HEADER_BYTES);
		return result.buffer;
	}

	return decodeDataUrl(await captureDataUrl(target, format, options, errorListener));
}

/**
 * The bytes of an image come from its data URL, never from upstream's toBlob, which calls canvas.toBlob.
 * In the Android WebView canvas.toBlob took 4.2 s to encode a 1812 x 2764 PNG that toDataURL encoded
 * in 0.1 s, to the same bytes (Pixel 6, WebView 159) - 4.2 s of the 5.5 s a .NET MAUI app waited
 * for its share image.
 */
function decodeDataUrl(dataUrl) {
	const payloadStart = dataUrl.indexOf(',') + 1;
	// A canvas the browser cannot encode, for example one that is too large, gives "data:,".
	if (payloadStart === dataUrl.length) {
		throw new Error('The browser produced no image for the requested element.');
	}

	const binary = atob(dataUrl.slice(payloadStart));
	const bytes = new Uint8Array(binary.length);
	for (let i = 0; i < binary.length; i++) {
		bytes[i] = binary.charCodeAt(i);
	}

	return new Blob([bytes]);
}

export async function getFontEmbedCss(target, options, errorListener) {
	return asTextBlob(await runLibrary('getFontEmbedCSS', target, options, errorListener));
}

/**
 * Returns the live HTMLCanvasElement. Blazor marshals it as an IJSObjectReference, so the caller
 * owns it and must dispose - otherwise the canvas and its backing bitmap outlive the capture.
 */
export function toCanvas(target, options, errorListener) {
	return runLibrary('toCanvas', target, options, errorListener);
}
