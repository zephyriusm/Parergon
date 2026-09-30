# Template JSON contract v6

## Scope and migration

Template JSON describes renderer-independent watermark intent. It contains no
UI state, source-image metadata values, pixel buffers, or filesystem paths.

New templates use `formatVersion: 6`. Version 5 remains accepted and preserves
its source-sized frame behavior. Versions 1 through 4 are rejected: their
InfoBar models cannot be migrated to Grid, Combination, and registry-owned
resources without making visual choices, so they require explicit manual
migration.

Structural frame semantics remain unchanged. frame.top, right, bottom, and
left each describe exactly one border, infoBar, or none region. The native
LayoutResolver remains the sole authority for structural and Overlay pixel
bounds.

## InfoBar Grid

An InfoBar is reusable content. A structural side or a template Overlay
references it by infoBarId; neither placement changes its internal grid.
There is no flow, slot, or primary-axis padding field in v5/v6. `rowGapLogical`
is the explicit uniform gap between logical Grid rows.

~~~json
{
  "id": "bottom-info",
  "backgroundColor": "#FFFFFFFF",
  "itemGapLogical": 12,
  "rowGapLogical": 0,
  "items": [
    {
      "type": "combination",
      "id": "shooting-metadata",
      "order": 100,
      "row": 0,
      "rowSpan": 1,
      "column": "right",
      "direction": "vertical",
      "horizontalAlignment": "start",
      "rowGapLogical": 2,
      "items": [
        {
          "type": "text",
          "id": "shooting-params",
          "content": {
            "segments": [{ "type": "metadata", "source": "exposure.iso" }]
          },
          "font": {
            "fontId": "font.pingfang-sc.medium",
            "fontSizePt": 12,
            "color": "#FF202124"
          }
        }
      ]
    },
    {
      "type": "logo",
      "id": "primary-logo",
      "order": 300,
      "row": 0,
      "rowSpan": 1,
      "column": "right",
      "assetId": "brand.nikon",
      "logoHeightLogical": 50
    }
  ]
}
~~~

Top-level item types are `text`, `logo`, `divider`, `connector`, `combination`,
and the v6-only `icon`. A Combination is non-recursive and currently contains only
vertical text leaves. It participates in the outer Grid as one normal item;
its leaves share its resolved X basis and do not alter outer row-height
semantics.

`optional: true` reserves a stable item ID and order. An optional item may
default to `active: false` and be enabled by a sparse runtime override.
Inactive items are removed before sizing, gaps, Grid placement, and Native
planning. This is intentionally different from empty metadata, which follows
the Text item's `onMissing` behavior without changing configured activity.

For every item:

- row is zero-based.
- rowSpan is at least one.
- column is left, center, or right.
- A content group key is (row, rowSpan, column).
- order is unique within that group.

The managed content resolver derives:

~~~text
rowCount = max(item.row + item.rowSpan)
rowHeight = contentBounds.height / rowCount
~~~

All rows have equal height. A group has one shared item gap and lays out its
ordered items horizontally. `left` and `center` retain ascending-order growth
to the right. In a `right` group, the lowest order is nearest the right anchor
and successive items grow leftward. `column` is only a horizontal anchor; it
is not a cell that clips content. The Grid always uses physical coordinates,
including on a vertical structural side or Overlay.

Horizontal clipping is always contentBounds.left/right. Vertical clipping is
the current item group's row-span rectangle. Content overflow is legal: the
resolver never shrinks, reflows, or otherwise modifies user-supplied sizes.

## Content sizing and overrides

Runtime changes are sparse RuntimeTemplateOverrides patches; they do not
mutate template JSON. The precedence is:

~~~text
BuiltInTemplateDefaults < TemplateDefinition < RuntimeTemplateOverrides
~~~

Text template and runtime values use point-style `fontSizePt`. Managed
resolution converts it exactly once:

~~~text
fontSizePx = effectiveFontSizePt * 96 / 72
~~~

The Native contract receives only the resulting finite positive fontSizePx as
a double; it receives no point, percent, em, row-gap, or offset sizing field.

A Logo template supplies `assetId` and a default `logoHeightLogical`; its
runtime override may replace that height or supply an asset ID for an inactive
optional Logo slot. `LogoRegistry` resolves the logical ID through
`assets/logos/logos.json` to a validated path, format, and true intrinsic size.
Managed preserves that aspect ratio, then sends the registry result and final
physical bounds to Native v8. Each item is independent. Neither Managed nor
Native auto-fits or adjusts values because of overflow.

## Font resources and defaults

Template Text uses `font.fontId` and `font.fontSizePt`. `FontRegistry` reads
the explicit `assets/fonts/fonts.json` registry; each entry provides a stable
ID, descriptive metadata, and a relative `.ttf` or `.otf` file. Directory
scanning and family/weight matching are intentionally absent.

For ordinary Text, an unavailable requested font produces a diagnostic and
uses the configured registry default (or the first usable registered font).
Glyph Connectors use the InfoBar's explicitly configured `defaultFontId` and
must not silently fall back. Managed resolves every selected font to an
absolute `fontPath` only after content is resolved, so Native never receives a
logical font lookup request.

## Metadata, assets, and colors

TextInfoBarItem contains ordered metadata or literal segments. Managed
MetadataTextResolver resolves missing-value behavior and formatting before
Native receives the final one-line UTF-8 string.

MetadataField uses the strict canonical v2 field set documented in
[exiftool-metadata.md](exiftool-metadata.md). Template JSON may never bind an
ExifTool namespace or raw tag directly. In particular, the former
`capture.focalLength`, `capture.aperture`, `capture.shutterSpeed`,
`capture.iso`, and `capture.dateTime` names are rejected; the v2 names are
under `exposure.*` and `capture.dateTimeOriginal`. This semantic migration does
not change the InfoBar or Native v8 render-contract shape.

Templates use logical logo IDs, never paths, formats, or `intrinsicSize`.
`LogoRegistry` owns physical logo metadata, and its registered dimensions must
match the actual source asset; it is not a layout-aspect-ratio override. Native
v8 receives the resolved absolute resource path, format, intrinsic metadata,
and Managed-calculated final display bounds. Font resources are the explicit
exception at the managed-to-Native boundary: Native receives an absolute,
already-resolved `fontPath`, never a template path or lookup ID. Colors use
#AARRGGBB.

## Fixed canvas and v6 additions

`canvas.fixedLayout` opts into a renderer-independent fixed composition. It
contains `designWidth`, `designHeight`, percentage `photoBounds` and
`infoBounds`, an `infoBarId`, and `photoCornerRadiusLogical`. Its
`visualReference` must be `canvasLongEdge`; a source-sized v5 layout continues
to use `longEdge`.

Without `fixedLayout.sourceSize`, the resolver preserves the fixed design aspect ratio at any preview/export
size. It scales the complete source image uniformly into `photoBounds`
(`contain`) and centers it without cropping. A portrait, landscape, square, or
extreme-aspect source therefore changes only the unused space inside the photo
region. It never changes the canvas, information-region bounds, or Grid plan.
Fixed layouts require all four frame sides to be `none` and cannot declare
source-relative overlays.

An optional `fixedLayout.infoLayout` repositions a fixed InfoBar after its
content has been measured. `parameterStartRow` separates the leading Logo
rows from the camera-parameter rows; the latter are centered vertically in
`infoBounds`. `logoGapMultiplier` scales the visible gap between adjacent
camera icons for the Logo-to-first-icon gap; `logoBottomInsetPercent` excludes
transparent pixels below the rendered Logo from that measurement.
`iconColumnXPercent` anchors the camera icons and, when no independent Logo
anchor is set, the Logo, while `valueColumnCenterXPercent` centers each measured
value on a shared horizontal line. These percentages are relative to
`infoBounds`. The Impression Frame preset documents its editable values in
`docs/impression-frame-layout.md`.

Optional `logoCenterXPercent` independently centers leading Logos at a percentage
of the information area's width (strictly between 0 and 100). The current
Impression Frame preset uses 50. Omitted/null values preserve the former shared
icon left anchor and are omitted during serialization to preserve old snapshot
hashes. In source-size mode the parameter group is centered separately; the
information area expands when necessary to keep the anchored Logo and padding
inside its bounds. The percentage refers to the full asset rectangle, including
any transparent margins.

`fixedLayout.sourceSize` is an optional v6 extension for an unscaled photograph
with a measured, expandable information region. Older fixed-layout snapshots
omit it and retain their contain behavior. Its initial design width is
`D = H / (short/long - 2 * borderPercent/100)`, bounded by
`maxDesignWidthToPhotoHeight * H`; nonpositive denominators use that bound.
Source dimensions are EXIF-oriented before resolving this layout. The final
photo rectangle retains those dimensions exactly.

Borders and Logo/Text visual units use the frozen design width. Icon visual
units and information padding use photograph height. `rowPitchPercent` uses
design width; `itemGapPercent` uses photograph height. Full text and resource
measurement determines the minimum information width and canvas height before
final placement. Extra width or symmetric vertical padding preserves content
size and the parameter values' independent vertical center. A configurable
`minimumLandscapeRatio` keeps the output horizontal. Neither the initial
short/long ratio nor the original percentage rectangles constrain final content
to clipping bounds. `photoBounds`, `infoBounds`, and the legacy column anchors
remain present for compatibility but are unused by this mode.

Preview composition, export, and source-size viewport sizing share this
content measurement. The Native v8 contract is unchanged: it receives only the
final canvas, an unscaled photo rectangle, and measured content rectangles.

Version 6 also adds:

- `icon` InfoBar items backed by stable IDs from `assets/icons/icons.json`;
- optional `logo.tintColor` for sRGB `#AARRGGBB` recoloring after rasterization;
- metadata `valueFormat: "valueOnly"` for aperture, shutter speed, and ISO, so
  templates can display `2.8`, `1/125`, and `400` without the usual labels.

Icons are fixed template decoration rather than editable Logo slots. A tinted
template Logo is treated as an explicitly selected registered asset unless a
runtime Logo source override is supplied; image camera metadata cannot replace
that template default.

## Phase boundary

Native Contract v8 consumes final Managed plans rather than Grid inputs. It
rasterizes registry-resolved PNG/JPEG Logos through the existing decoder chain
and SVG Logos through LunaSVG 3.5.0. It does not add an Avalonia Multi-Logo
switch, nested Combinations, font fallback, system fonts, word wrapping,
automatic fitting, or a generic 2D graphics layer.
