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

Source-sized v6 frames may declare `canvas.infoBarSizeReference: "longEdge"`
to resolve structural InfoBar thickness against `max(source.width, source.height)`.
Omitted/null values or `"imageAxis"` preserve the placement's physical image
axis. The optional field is omitted during serialization when null, preserving
existing preset and user-snapshot hashes. Fixed layouts and v5 templates cannot
declare this field. Both template thickness and runtime thickness use the same
reference when calculating local content scale.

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

Template Text uses `font.fontId` and `font.fontSizePt`. `fontId` remains required.
A complete font ID (for example, `font.montserrat.bold`) overrides the InfoBar's
`defaultFontId` and can select a different font family for each Text item or
Combination Text leaf. A variant key such as `regular`, `medium`, `bold`, or
`bold-italic` inherits the family from the enclosing InfoBar's complete
`defaultFontId`: `font.source-han-sans-sc.regular` plus `bold` resolves to
`font.source-han-sans-sc.bold`. Variant keys require a complete default ID;
changing that default family updates inherited Text faces while leaving
complete Text IDs unchanged. Effective templates and typography capability
defaults expand variant keys to complete IDs; saved template definitions retain
the declared keys, and runtime font selections still use complete IDs.

Optional `font.bold`
(default false) requests additional bold styling: regular resources receive
synthetic bold, while already bold resources are not emboldened twice. Runtime
item and Combination leaf overrides use nullable `bold` (null inherits, false
explicitly disables the additional style). The toolbar prefers native bold
and otherwise stores the allowed regular font ID with bold true. Both default
template bold false and runtime bold null are omitted from JSON.

Optional `font.italic`
(default false) requests additional italic styling independently of the
resource ID. Upright resources receive a synthetic oblique; an already italic
resource is not slanted twice. Text-item and Combination-leaf runtime patches
use nullable `italic` (null inherits, false explicitly disables the additional
style). The registered face's inherent italic style still comes from fontId.
The toolbar chooses native italic first and otherwise stores an upright fontId
with italic true. `FontRegistry` reads manifest version 2 from the explicit
`assets/fonts/fonts.json` registry. Family definitions contain `name`, shared
resource defaults, and weight `variants`; their keys generate stable IDs as
`font.{familyKey}.{variantKey}`. Static variants can supply individual files;
variable fonts share `file`, with optional `italicFile` expanding native italic
variants. Version 1 manifests are no longer supported, while existing template
and saved-text font IDs remain unchanged. Optional `faceIndex` selects a
zero-based collection member and variant `namedInstanceIndex` selects a
one-based variable-font named instance. Both default to zero. Files can be
organized in family subdirectories; directory names do not register fonts.
See [font-assets.md](font-assets.md) for inheritance and italic-ID rules.

For ordinary Text, an unavailable requested font produces a diagnostic and
uses the configured registry default (or the first usable registered font).
Glyph Connectors use the InfoBar's explicitly configured `defaultFontId` and
must not silently fall back. Managed resolves every selected font to an
absolute `fontPath` and a FreeType `fontFaceIndex` only after content is
resolved, so Native never receives a logical font lookup request. Measurement
and rasterization receive the same member and instance selection.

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

`camera.make` may use `valueFormat: "friendlyName"` to render the shared
manufacturer display name, such as `NIKON CORPORATION` to `Nikon`. Unknown
manufacturers retain their trimmed source text; missing values retain normal
hide/fallback behavior. Re-selecting this metadata field in a template that
declares the format preserves its friendly-name policy in runtime content edits.
Other fields reject this format, and unformatted camera.make remains unchanged.

`exposure.iso` and `exposure.aperture` may use `valueFormat: "labelWithSpace"`
to display `ISO 400` and `F 8.0`. Re-selecting the field preserves this template
policy; the defaults remain `ISO400` and `f/8.0`.

Shooting parameters share invariant numeric display rules across templates and
the Image Data panel. Focal length (including 35mm equivalent) is rounded to an
integer, aperture always has one decimal place (also with `valueOnly`), and ISO
remains an integer. Shutter speeds below one second use `1/N` when the reciprocal
is within 0.5% of an integer; a reciprocal of one displays as `1`. Other fractional
second values keep decimal notation with exactly one decimal place, such as
`0.4` and `2.5`; exact whole seconds remain integers. Rounding uses midpoint away
from zero.
Labels, units, spacing, and explicit affixes remain presentation-specific;
the typed source metadata retains its original precision.

Templates use logical logo IDs, never paths, formats, or `intrinsicSize`.
`LogoRegistry` owns physical logo metadata, and its registered dimensions must
match the actual source asset; it is not a layout-aspect-ratio override. Native
v8 receives the resolved absolute resource path, format, intrinsic metadata,
and Managed-calculated final display bounds. Font resources are the explicit
exception at the managed-to-Native boundary: Native receives an absolute,
already-resolved `fontPath`, never a template path or lookup ID. Colors use
#AARRGGBB.

## Content-sized frames and v6 additions

Templates use `canvas.visualReference: "longEdge"`. `canvas.fixedLayout` and
`canvasLongEdge` are no longer supported; deserialization rejects the old format.
The photo keeps its oriented source dimensions. Optional
`canvas.photoCornerRadiusLogical` controls its corner radius independently of
layout. All visual units, including icons and text, use the source long edge.

A left or right InfoBar may declare `sizing: "content"` on its frame side.
Its percentage is a minimum thickness (null/zero is allowed), and measured
content can expand that side and, when needed, the top/bottom space. The local
scale stays one while the canvas grows. Optional `canvas.minimumAspectRatio`
adds width to the content side; if both sides use content sizing, extra width
is added to the left. Geometry-only sizing returns the configured minimum;
Preview, Export, thumbnails, and viewport sizing also measure content.

`infoBars[].layout.type: "labelValue"` declares an optional two-column layout.
`headerItemId` identifies its header independently from item type. Remaining
items use `column: "left"` or `"right"`, one item per column per row, with
`rowSpan: 1`. This layout accepts Logo, Icon, and Text; ordinary Grid layouts
continue to support the other existing item types. The layout must have one
structural left/right placement with content sizing, and cannot be an overlay.

`itemGapLogical` and `rowGapLogical` control actual column and row gaps.
The layout adds `paddingLogical` and `headerGapLogical`; its optional
`headerAlignment`, `labelAlignment`, and `valueAlignment` use start/center/end,
with defaults center/start/center. Parameter value ink is centered vertically,
with the header above. Measured content controls minimum width and height.

`autoForeground: true` enables automatic text colors when a font has no explicit
color. Runtime colors precede template colors, and either precedes automatic
color. Built-in information templates omit fixed font colors and use this mode;
older saved snapshots with explicit colors retain them. The inspector shows
Auto and allows a manual color or a return to Auto.

One rendered image is one automatic color group, spanning every visible
information placement, row, text leaf, monochrome Logo, and parameter label or
frame. Each image in a batch chooses independently. Explicit colors and colored
brand Logos retain their declared appearance; photo borders and decorative
dividers retain their template colors.

Native samples each visible automatic item's actual background after the photo,
blur, frame and shadow have been rendered, before painting any information
content. An 8×8 grid is converted from the image ICC profile to sRGB. For each
candidate, each item's 10th-percentile sample contrast is its score; the weakest
item decides the group score. The candidate with the greater group score wins.
Ties use the total item scores, then black, so item order cannot change the result.
`AutoForegroundPalette.Default` defines the shared `#000000` / `#FFFFFF` palette.
This applies to transparent photo overlays and solid/blurred frame backgrounds.
No outline or backdrop is added. One color cannot guarantee high contrast at
every point of a mixed background.

Logo-to-Logo connectors may omit `color` when their InfoBar enables automatic
foreground; they then share the group color. Explicit connector colors remain
fixed, including those in existing saved templates. Without automatic mode,
connector color is still required.

Logo items without an explicit `tintColor` also participate in automatic mode.
Only grayscale logos vote in selection and are recolored; colored brands retain
their original pixels and do not influence the automatic candidate.
Transparent logos retain their alpha contour. Opaque monochrome logos with a
uniform white or black backing use the luminance difference from that backing
as coverage, avoiding a solid tinted rectangle. `tintWithForeground` remains
supported and explicit `tintColor` wins. Icon labels and their parameter frames
inherit both automatic intent and manual color from their source Text item.

Version 6 also adds:

- `icon` InfoBar items backed by stable IDs from `assets/icons/icons.json`;
- optional `logo.tintColor` for sRGB `#AARRGGBB` recoloring after rasterization;
- metadata `valueFormat: "valueOnly"` for aperture, shutter speed, and ISO, so
  templates can display `2.8`, `1/125`, and `400` without the usual labels.

Icons are template decoration rather than editable Logo slots. An icon may
optionally contain a dynamic text label over a registered frame-only asset:

```json
"assetId": "icon.camera.parameter-frame",
"heightLogical": 80,
"label": {
  "text": "F",
  "fontSourceItemId": "aperture-value",
  "fontSizeScale": 0.8
}
```

`label.text` must be non-empty single-line text. `fontSourceItemId` references an
independent Text item in the same InfoBar; it cannot reference another InfoBar,
an icon, a Logo, or a Combination leaf. The final effective font identity, bold,
italic, and color come from that Text item, including runtime overrides. The
label point size is the source point size multiplied by `fontSizeScale`, which
defaults to `0.8` and must be greater than zero and at most `2`. There is no
separate runtime typography override for the label.

Label ink is centered inside the frame. Labelled icons sharing an asset within
one InfoBar use the same required frame size, preserving the asset aspect ratio;
`heightLogical` is a minimum and measured label ink may expand it. This also
accounts for italic overhang and synthetic bold. Native receives the resolved
frame and a normal Text item with generated ID `<icon-id>.label`, so preview and
export reuse the same text renderer. This ID is reserved within the InfoBar.
Omitting `label` preserves the existing static icon behavior and serialization.
The former `icon.camera.aperture`, `icon.camera.shutter`, and `icon.camera.iso`
assets remain registered for saved templates.

A tinted template Logo is treated as an explicitly selected registered asset
unless a runtime Logo source override is supplied; image camera metadata cannot
replace that template default.

## Phase boundary

Native Contract v8 consumes final Managed plans rather than Grid inputs. It
rasterizes registry-resolved PNG/JPEG Logos through the existing decoder chain
and SVG Logos through LunaSVG 3.5.0. It does not add an Avalonia Multi-Logo
switch, nested Combinations, font fallback, system fonts, word wrapping,
automatic fitting, or a generic 2D graphics layer.
