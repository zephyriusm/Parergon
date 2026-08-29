# Template JSON contract v5

## Scope and migration

Template JSON describes renderer-independent watermark intent. It contains no
UI state, source-image metadata values, pixel buffers, or filesystem paths.

New and serialized templates use formatVersion: 5. Versions 1 through 4 are
rejected: their InfoBar models cannot be migrated to Grid, Combination, and
registry-owned logo resources without making visual choices, so they require
explicit manual migration.

Structural frame semantics remain unchanged. frame.top, right, bottom, and
left each describe exactly one border, infoBar, or none region. The native
LayoutResolver remains the sole authority for structural and Overlay pixel
bounds.

## InfoBar Grid

An InfoBar is reusable content. A structural side or a template Overlay
references it by infoBarId; neither placement changes its internal grid.
There is no flow, slot, or primary-axis padding field in v5. `rowGapLogical`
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

Top-level item types are `text`, `logo`, `divider`, `connector`, and
`combination`. A Combination is non-recursive and currently contains only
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

The native content resolver derives:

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
physical bounds to Native v6. Each item is independent. Neither Managed nor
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
not change the v5 InfoBar or Native v6 render-contract shape.

Templates use logical logo IDs, never paths, formats, or `intrinsicSize`.
`LogoRegistry` owns physical logo metadata, and its registered dimensions must
match the actual source asset; it is not a layout-aspect-ratio override. Native
v6 receives the resolved absolute resource path, format, intrinsic metadata,
and Managed-calculated final display bounds. Font resources are the explicit
exception at the managed-to-Native boundary: Native receives an absolute,
already-resolved `fontPath`, never a template path or lookup ID. Colors use
#AARRGGBB.

## Phase boundary

Native Contract v6 consumes final Managed plans rather than Grid inputs. It
rasterizes registry-resolved PNG/JPEG Logos through the existing decoder chain
and SVG Logos through LunaSVG 3.5.0. It does not add an Avalonia Multi-Logo
switch, nested Combinations, font fallback, system fonts, word wrapping,
automatic fitting, or a generic 2D graphics layer.
