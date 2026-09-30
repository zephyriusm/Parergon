# Native render contract v8

## Scope

Version 8 is the current boundary between the managed render planner and
`watermark_core`. Managed code loads Template v5 or v6, applies runtime overrides,
resolves metadata, expands `Combination`, filters inactive optional items,
resolves the complete InfoBar Grid, and converts every content item to final
physical bounds and clipping. It resolves Text fonts and LogoRegistry resources
to absolute paths before serializing the request. Native parses and rasterizes
that final plan; it does not receive or recalculate Grid, `order`, `row`,
`rowSpan`, `column`, gap, or logical-layout inputs.

`RasterFrameRenderer` still does no resource discovery. Its file-I/O review
entry decodes the input, rasterizes the final plan, and encodes the output.
Native v8 keeps PNG/JPEG Logo decoding through the existing decoder chain and
SVG Logo rasterization through LunaSVG 3.5.0. It adds an optional photo plan
for contain resampling and rounded corners, plus optional Logo tinting. It does
not add resource discovery or an Avalonia-specific rendering path.

## Envelope

RenderRequestEnvelope carries a caller-owned UTF-8 JSON payload for the
duration of one native call.

| Field | Rule |
| --- | --- |
| contract_version | Must equal JSON contractVersion. Version 8 is current; version 7 remains accepted for legacy requests. |
| encoding | JsonUtf8 only. |
| payload / payload_size | Native copies parsed strings and collections; it never retains or mutates the payload. |

Versions 1 through 6 are deliberately rejected. Their content models do not
carry the final raster-ready plan or LogoRegistry-resolved resources. A v7
request must omit the v8-only `composition.photo`, `background.solidColor`, and
`logo.tintColor` fields.

## Final v8 composition payload

`composition.layout` always contains final canvas and image rectangles.
`composition.background` selects a solid or source-image background and carries
resolved blur/shadow intensities. A fixed solid canvas may additionally supply
an opaque `background.solidColor` such as `"#FF000000"`; Native fills the
whole canvas before placing the photo. The field requires solid mode and v8.

Image backgrounds use a separable Gaussian blur with reflect-101 edges. The
existing normalized `blur` value remains 0..1: zero bypasses filtering, otherwise
`sigma = max(0.5, canvasShortEdge * 0.10 * blur / sqrt(3))` pixels, with a
normalized kernel truncated at three sigma. This approximately matches the
former box filter's spatial variance; saved intensity values and the contract
shape are unchanged. No saturation, exposure, or haze adjustment is applied.
For larger canvases, area downsampling to a 512px working long edge is used
only when both working sigmas remain at least 2px, followed by Gaussian filtering
and bilinear enlargement. Lower strengths use full-size line filtering. Both
paths preserve 8/16-bit channel storage and run before foreground placement.
Preview, export, and thumbnails share this implementation; replacing the native
renderer also updates blurred backgrounds in existing template snapshots.

The optional v8 photo field is:

~~~json
{
  "photo": { "cornerRadiusPx": 16 }
}
~~~

When `photo` exists, Native rescales the complete decoded source into
`layout.imageBounds` using high-quality contain sampling and applies the corner
mask. Managed has already centered and aspect-fitted that rectangle; Native
does not crop or derive layout. When `photo` is absent, the legacy v7 1:1 source
placement behavior remains in effect.

The `composition.infoBarPlacements` payload contains only raster-ready items:

~~~json
{
  "id": "frame.bottom",
  "backgroundColor": "#FFFFFFFF",
  "items": [
    {
      "type": "logo",
      "id": "primary-logo",
      "bounds": { "x": 470, "y": 595, "width": 100, "height": 50 },
      "clipBounds": { "x": 40, "y": 540, "width": 1000, "height": 160 },
      "logo": {
        "assetId": "brand.nikon",
        "resourcePath": "C:/app/assets/logos/nikon.png",
        "format": "png",
        "intrinsicSize": { "widthPx": 2500, "heightPx": 2500 },
        "tintColor": "#FFFFFFFF"
      }
    },
    {
      "type": "divider",
      "id": "metadata-divider",
      "bounds": { "x": 582, "y": 564, "width": 2, "height": 112 },
      "clipBounds": { "x": 40, "y": 540, "width": 1000, "height": 160 },
      "color": "#FFD2D2D7"
    },
    {
      "type": "text",
      "id": "shooting-params",
      "bounds": { "x": 800, "y": 570, "width": 200, "height": 16 },
      "clipBounds": { "x": 40, "y": 540, "width": 1000, "height": 80 },
      "text": "50mm f/2.8",
      "fontPath": "C:/app/assets/fonts/PingFangSC-Regular.ttf",
      "color": "#FF202124",
      "fontSizePx": 16
    }
  ]
}
~~~

Logo `resourcePath` is absolute; `format` is `png`, `jpeg`, or `svg`; and
`intrinsicSize` must describe the actual registered resource. Optional v8
`tintColor` recolors the rasterized non-transparent pixels while preserving
their alpha. Text, divider,
and connector items also carry only final bounds and clip bounds. A connector
is either a primitive vertical line or a glyph with its resolved font inputs.
There is no Native registry lookup, aspect-ratio correction, content sizing,
or optional-state decision.

## Historical v3 payload (not accepted by Native v8)

The content portion of a v3 request has this shape:

~~~json
{
  "id": "bottom-info",
  "backgroundColor": "#FFFFFFFF",
  "itemGapPx": 12,
  "items": [
    {
      "type": "logo",
      "id": "brand-logo",
      "order": 0,
      "row": 0,
      "rowSpan": 2,
      "column": "center",
      "asset": { "id": "brand.nikon", "kind": "logo" },
      "widthPx": 100,
      "heightPx": 50
    },
    {
      "type": "text",
      "id": "separator",
      "order": 1,
      "row": 0,
      "rowSpan": 2,
      "column": "center",
      "text": "|",
      "fontPath": "C:/WatermarkTools/assets/fonts/Roboto-Regular.ttf",
      "color": "#FF202124",
      "fontSizePx": 16
    }
  ]
}
~~~

Text and logo are the only item types. A Text item carries only final UTF-8
text, Managed's absolute `fontPath`, final `fontSizePx`, and sRGB `#AARRGGBB`
color. The parser validates non-blank `fontPath`, a one-line text value, positive
finite `fontSizePx`, widthPx, and heightPx; rowSpan >= 1; valid
left/center/right columns; unique item IDs; and unique order inside each
`(row, rowSpan, column)` group. There is no Native pt, percent, em, flow,
slot, padding, row-gap, per-item offset, font family, font weight, font asset,
metadata field, or ExifTool tag field.

`InfoBarTextRenderer` additionally rejects a non-absolute path before opening
it, so rendering never inherits a font location from the Native working
directory.

The former v3 `font`, `segments`, and `separator` Text fields are deliberately
not compatible with Phase 8.6.6. `contractVersion` remains 3 because the
contract is not yet a stable production/PInvoke interface.

### Historical font resolution and Text rasterization

Managed `FontRegistry` scans only `assets/fonts` using the strict
`<Family>-<WeightName>.ttf|otf` protocol. It maps the fixed numeric weights
100/200/300/400/500/600/700/800/900 to
Thin/ExtraLight/Light/Regular/Medium/SemiBold/Bold/ExtraBold/Black and sends
the final absolute path to Native. Native never scans that directory, looks up
a family or weight, or accesses a system font API.

`InfoBarTextRenderer` holds a per-render `fontPath → FreeType Face +
HarfBuzz Font` cache. It shapes UTF-8 with HarfBuzz, measures width from the
sum of shaped advances and vertical placement from FreeType ascender/descender
metrics, feeds those sizes to the existing Grid resolver, then rasterizes
grayscale glyph alpha masks with FreeType. It consumes the resolver's final
bounds and asymmetric clip bounds; it does not alter row, rowSpan, column,
font size, or overflow.

The sRGB text-color layer and glyph alpha are composited only through
`ColorManagedCompositor`, so RGB/RGBA and 8/16-bit destinations keep their
existing ICC behavior. Native has no font fallback: a missing glyph is drawn
as the selected face's `.notdef` glyph and reported as a non-fatal structured
warning. An unreadable resource, unsupported face, invalid final size,
shaping failure, or rasterization failure is an error.

### Historical Grid resolution

resolve_info_bar_content() accepts the parsed NativeInfoBarPlan, physical
ContentPixelRect bounds, and independently measured item boxes. It never
measures or rasterizes text/logo content itself.

~~~text
rowCount = max(row + rowSpan)
rowHeight = contentBounds.height / rowCount
~~~

Every row is equal height. Ordered items in a group advance horizontally by
their measurement plus itemGapPx; group column chooses only the left, center,
or right anchor. The same logic applies to structural and Overlay InfoBars, so
side orientation never rotates or changes the Grid.

Each item gets the whole contentBounds horizontal clip and its group's row-span
vertical clip. Horizontal and vertical overflow are accepted; no automatic
fitting or size mutation occurs.

### Historical structural layout and safety

effectiveTemplate still carries only merged structural side and Overlay intent.
Native LayoutResolver remains the only percent-to-pixel geometry authority.
Parsing and layout failures return typed errors before raster work or file
access.

The CTest suite covers v3 parsing, v2 rejection, invalid Grid fields,
structural Side/Overlay layout, equal rows, grouping/order, all anchors,
spanning, clipping, legal horizontal overflow, HarfBuzz UTF-8 shaping,
FreeType metrics/rasterization, missing-glyph diagnostics, real font sizes,
RGB/RGBA 8/16-bit output, and sRGB/Display-P3/Adobe-RGB/ProPhoto RGB ICC
destinations.
