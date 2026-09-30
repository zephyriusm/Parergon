# Native image core

## Scope

Phase 8.2 defined native image-domain types. Phase 8.3 adds JPEG decoding
through `JpegDecoder`, Phase 8.4 adds PNG decoding through `PngDecoder`, and
Phase 8.5 adds memory-only JPEG and PNG encoding through `JpegEncoder` and
`PngEncoder`. Phase 8.6.1 adds validated RGB ICC profile handling and
sample-space transforms. Phase 8.6.2 adds `ColorManagedCompositor` for
prepared raster layers. Phase 8.6.3 adds managed structural template intent
and the pure native `LayoutResolver`, which maps a pre-merged effective
template and source size to logical pixel rectangles. Native Contract v8 carries
the Managed-resolved final InfoBar content plan, including bounds, clipping,
and LogoRegistry resources, through the native request. Phase 8.6.4 adds the
direct `RasterFrameRenderer`, which turns those resolved rectangles into a new
`DecodedImage` with source placement, Borders, and Structural InfoBar
backgrounds. Phase 8.6.6 adds `InfoBarTextRenderer`: FreeType/HarfBuzz
measurement and glyph alpha rasterization followed by existing color-managed
compositing. Native Contract v8 additionally carries Logo rasterization inputs: PNG/JPEG
use the existing decoders and SVG uses LunaSVG 3.5.0. Native font-registry
dispatch and P/Invoke remain outside the current native scope.

```text
JPEG file (Phase 8.3) ──> JpegDecoder ──┐
                                         ├──> DecodedImage
PNG file (Phase 8.4) ───> PngDecoder ───┘
        |
        v
PixelBuffer
        |
        v
LayoutResolver + InfoBar Grid + Text Raster (Phase 8.6.3 / 8.6.5 / 8.6.6)
        |
        v
JpegEncoder / PngEncoder (Phase 8.5) --> EncodedImage bytes
```

## Pixel format and storage

`PixelFormat` has exactly four current layouts:

| Format | Channels | Bits/channel | Bytes/pixel | Alpha |
| --- | ---: | ---: | ---: | --- |
| `Rgb8` | 3 | 8 | 3 | No |
| `Rgba8` | 4 | 8 | 4 | Straight alpha |
| `Rgb16` | 3 | 16 | 6 | No |
| `Rgba16` | 4 | 16 | 8 | Straight alpha |

All layouts are interleaved CPU byte storage. For 16-bit formats, the memory
representation is host byte order; a file codec is responsible for conversion
from and to a format-specific byte order. `PixelFormat` deliberately does not
encode an RGB color space.

`PixelBuffer` owns its bytes through `std::vector<std::byte>`, is move-only,
and records `width`, `height`, `format`, and byte `row_stride` explicitly. A
caller may request a padded stride, but it cannot be smaller than the tight
row stride. Multiplication for row and total storage sizes is checked before
allocation. `row(index)` returns the whole storage row, including any padding.

## Color and metadata ownership

`DecodedImage` owns:

```text
PixelBuffer
ImageFormat source_format
optional ColorProfile
MetadataBundle
```

`ColorProfile` owns RGB ICC bytes. Its presence tells the renderer how to
interpret pixel samples; it is never inferred from `PixelFormat`. It may be
absent at the model boundary, which Phase 8.6.1 resolves explicitly to
canonical sRGB. `JpegDecoder` validates JPEG APP2 ICC data; `PngDecoder`
validates `iCCP`, resolves `sRGB`, and turns a complete `gAMA+cHRM`
declaration into a serializable RGB ICC profile. Decoders preserve sample
values—they do not transform them.

`RgbColorProfile` and `ColorTransform` provide the Phase 8.6.1 color-management
foundation for valid RGB ICC profiles with `Rgb8`, `Rgba8`, `Rgb16`, and
`Rgba16` pixels. Transforms preserve straight alpha and respect padded row
strides. JPEG and PNG encoders validate and embed the resolved profile; absent
profiles are written as canonical sRGB. They never silently transform samples.

`ColorManagedCompositor` is the Phase 8.6.2 prepared-layer primitive. It
interprets source and destination pixels in their own resolved RGB ICC
profiles, converts both to linear CIE XYZ, applies straight-alpha source-over,
and encodes the result back into the destination profile. It supports all four
pixel layouts, padded rows, signed clipping, and sRGB solid-color fills for
future frame edges. It leaves the destination profile attached and does not
make canvas or layout decisions.

`LayoutResolver` is the separate Phase 8.6.3 geometry primitive. It accepts
only effective template intent and source dimensions; it produces canvas,
image, structural-side, and logical Overlay rectangles without allocating
pixel storage or touching color samples. Its left/right sides cover the full
canvas height while top/bottom sides span only the image width, so the four
structural rectangles never overlap. It allows logical Overlay bounds outside
the canvas for a later raster renderer to clip. A zero-percent Border and a
None side yield the same zero-size geometry, while retaining distinct template
semantics.

Native Contract v8 is the current integration boundary. Managed constructs an
`EffectiveTemplate` using defaults and runtime overrides, filters inactive
optional items, resolves `Combination` and the InfoBar Grid, turns metadata
into final one-line Text content, converts Text size to `fontSizePx`, resolves
stable `fontId` values through the application FontRegistry into absolute
`fontPath`, and resolves Logo `assetId` values through LogoRegistry into an
absolute resource path, format, and true intrinsic size. Native receives only
that final layout/content plan and does not recreate Grid or template geometry.
This preserves one structural geometry authority and one managed content-layout
authority.

`RasterFrameRenderer` is the Phase 8.6.4/8.6.6 raster consumer of that plan. It
allocates exactly the resolved canvas. Legacy compositions copy the source 1:1;
v8 `composition.photo` compositions resample the complete source into the
resolved image bounds, preserve its aspect ratio, and apply the requested
rounded-corner mask. It fills Border and
Structural InfoBar rectangles, then asks `InfoBarTextRenderer` to render Text
and glyph connectors, `InfoBarLogoRenderer` to render Logo items, and the
primitive route to render dividers/line connectors. Logo rasterization may
apply an optional sRGB tint through the decoded alpha mask. Overlay InfoBars remain
background-transparent but their content is rendered inside the existing
physical overlay bounds. It preserves the source format and profile bytes,
discards opaque metadata, and never performs file I/O. `prepare_for_jpeg()`
is a separate explicit final step that flattens RGBA over white and converts
16-bit data to RGB8 before `JpegEncoder`.

`MetadataBundle` owns zero or more opaque EXIF, IPTC, and XMP byte blocks.
It is an intentionally passive extension point: JPEG and PNG decoding in
Phases 8.3–8.4 do not fill or interpret it. A later codec may do so without
changing `DecodedImage`.

## Codec boundary

`ImageDecoder` remains path-based because existing decoder implementations read
files. Encoding is deliberately different: `JpegEncoder` and `PngEncoder` are
independent concrete classes with format-specific options and return
`ImageResult<EncodedImage>`. `EncodedImage` owns only an `ImageFormat` and
encoded bytes. There is no common `ImageEncoder`, no generic `EncodeOptions`,
and no output-path ownership in the native encoding layer.

All codec operations return `ImageResult` rather than making codec failures
part of a future ABI exception contract.

There is deliberately no codec registry yet. `JpegDecoder` and `PngDecoder`
are called directly in Phases 8.3–8.4; dispatch based on `NativeRenderRequest`
remains a later decision.

## Tests

`native/watermark_core/tests/image_core_tests.cpp` verifies format metadata,
PixelBuffer dimensions/stride/overflow/move-only behavior, DecodedImage
ownership of fake ICC and metadata bytes.

`native/watermark_core/tests/jpeg_decoder_tests.cpp` reads the existing
`tests/TestsPhotos/DSC_0411-3.jpg` fixture without modifying it. It verifies a
tightly packed `Rgb8` output at the fixture's known dimensions, source format,
embedded ICC ownership, empty metadata bundle, move behavior, missing-input
failure, and rejection of an existing PNG supplied to `JpegDecoder`. The test
is added only when that user-provided fixture exists.

`native/watermark_core/tests/png_decoder_tests.cpp` uses the two normal-sized
project PNG fixtures plus read-only fixtures included with the locally supplied
libpng source. It verifies `Rgb16` with validated ICC ownership, palette plus
`tRNS` expansion to `Rgba8`, gray-plus-alpha expansion to `Rgba16`, Adam7
interlaced `Rgba16`, `sRGB`, complete `gAMA+cHRM`, missing-input failure, and
rejection of an existing JPEG passed to `PngDecoder`. The large Unicode-path
`_DSC8013-编辑.png` is covered by a separate, opt-in stress test
(`WATERMARK_ENABLE_LARGE_PNG_DECODER_TEST=ON`) so ordinary parallel regression
runs do not consume several hundred MB at once.

`native/watermark_core/tests/jpeg_encoder_tests.cpp` and
`native/watermark_core/tests/png_encoder_tests.cpp` use synthetic pixel buffers
without relying on image fixtures. They verify memory encoding, padded stride,
parameter boundaries, format-specific rejection, and decoder round-trips. PNG
round-trips are byte-exact for effective rows, including 16-bit host-order
samples; JPEG uses a tolerant pixel-error assertion because it is lossy.

`native/watermark_core/tests/color_management_tests.cpp` verifies malformed
profile rejection, canonical sRGB fallback, a real ProPhoto RGB profile,
complete gAMA/cHRM profile construction, RGB/RGBA 8/16-bit transforms with
padded rows and unchanged alpha, plus exact ICC round-trips through both
encoders. Test-only temporary files bridge the existing path-based decoders;
native encoders remain memory-only.

`native/watermark_core/tests/color_compositor_tests.cpp` verifies linear-light
mixing, cross-profile ProPhoto composition, straight alpha in `Rgba8` and
`Rgba16`, padded-row preservation, transparent/no-op behavior, signed clipping,
self-composition rejection, and a real Olympus Logo layer. The separate
`watermark_core_color_compositor_visual_review` executable creates fresh PNG
files for human inspection with user-selected valid ICC profiles; it is not a
CTest assertion because visual color judgment remains a manual acceptance step.

`native/watermark_core/tests/layout_resolver_tests.cpp` verifies minimal
four-border geometry, left/right portrait sidebars, a bottom structural
InfoBar, over-100-percent structural widths, zero Border/None equivalence,
all nine Overlay anchors, width/height references, logical off-canvas
Overlays, rounding, invalid references, and dimension-overflow failures.

`native/watermark_core/tests/raster_frame_renderer_tests.cpp` verifies RGB8/
RGB16 padded source placement, RGBA8/RGBA16 transparent-canvas alpha behavior,
ICC-byte preservation with a real ProPhoto profile, Border and Structural
InfoBar colors, transparent Overlay behavior, invalid layout rejection,
explicit JPEG preparation, and synthetic JPEG/PNG Decode → Render → Encode →
Decode integration. The non-CTest
`watermark_core_raster_frame_renderer_visual_review` executable creates
non-overwriting JPEG/PNG review outputs from the supplied `TestsPhotos` files
for final human inspection.

`native/watermark_core/tests/info_bar_text_renderer_tests.cpp` verifies the
new UTF-8 shaping and glyph raster route, including Chinese, missing glyph
diagnostics, actual metrics, rowSpan clip/baseline behavior, every supported
pixel format, and color-managed black/white text. The non-CTest
`watermark_core_native_text_rasterization_visual_review` executable consumes a
managed v8 request produced from real ExifTool metadata and writes the declared
new JPEG/PNG output path.
