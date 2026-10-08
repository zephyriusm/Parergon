# Font assets

`assets/fonts/fonts.json` uses manifest version 2. Eight family definitions expand
into 49 stable font IDs backed by thirteen physical files. Family keys and variant
keys define identity; shared files and collection indices avoid repeating the
same resource details for every weight. Version 1 manifests are rejected.
The font manifest accepts `//` and `/* ... */` comments (JSON with comments),
including the weight/variant guide before the first family. Consumers reading
this file must also enable comment handling.

| Family | Files | Registered weights | Native italic |
| --- | ---: | --- | --- |
| Alibaba PuHuiTi 3.0 | 2 OTF | 400, 700 | No |
| PingFang SC | 2 TTF | Legacy 400, 500 | No |
| EB Garamond | 2 variable TTF | 400, 500, 600, 700, 800 | Yes |
| Montserrat | 2 variable TTF | 100 through 900 in steps of 100 | Yes |
| Source Han Sans SC | 1 variable collection | 250, 300, 350, 400, 500, 600, 700, 900 | No |
| Source Han Serif SC | 1 variable collection | 250, 300, 400, 500, 600, 700, 900 | No |
| Italianno | 1 TTF | 400 | No |
| Oxanium | 2 TTF | 400, 700 | No |

The Source Han collections contain five regional members. The manifest selects
member 2, Simplified Chinese, rather than member 0, Japanese. Alibaba PuHuiTi,
Source Han Sans, and Source Han Serif support I and B + I through a render-time
synthetic oblique of approximately 12 degrees, without additional font files
or virtual registry IDs. The toolbar prefers EB Garamond and Montserrat's
native italic faces. The toolbar also prefers a registered bold face; if the
family has none in the allowed font list, it stores the regular font ID with
`bold: true` and applies light synthetic bold. Italianno is registered as
`font.italianno.regular` and supports both synthetic styles. Measurement,
preview, and export share the same glyph transform and ink bounds. No system-font
substitution is applied.

## File and instance selection

The root requires `version: 2` and a `families` object. `defaultFontId` retains
the existing fallback policy. Each family requires `name` and a non-empty
`variants` object; each variant requires a positive `weight` and an effective
file path. For example:

```json
{
  "version": 2,
  "defaultFontId": "font.alibaba-puhuiti-3.regular",
  "families": {
    "alibaba-puhuiti-3": {
      "name": "Alibaba PuHuiTi 3.0",
      "variants": {
        "regular": { "weight": 400, "file": "AlibabaPuHuiTi-3-55-Regular.otf" },
        "bold": { "weight": 700, "file": "AlibabaPuHuiTi-3-85-Bold.otf" }
      }
    },
    "source-han-sans-sc": {
      "name": "Source Han Sans SC VF",
      "file": "SourceHanSans-VF.otf.ttc",
      "faceIndex": 2,
      "variants": {
        "regular": { "weight": 400, "namedInstanceIndex": 4 },
        "bold": { "weight": 700, "namedInstanceIndex": 6 }
      }
    }
  }
}
```

Generated IDs follow `font.{familyKey}.{variantKey}`. Keys contain lowercase
letters or digits separated by single hyphens. The family `name` becomes the
resource's `Family`; variant keys produce styles such as `Regular`, `SemiBold`,
and `ExtraLight`. `DisplayName` defaults to the family name plus style. A variant
can override `style` and `displayName` for unusual naming without changing its ID.

| Field | Family default | Variant override |
| --- | --- | --- |
| `file` | Shared upright font file | Separate static file or exceptional source |
| `faceIndex` | Collection member; default 0 | Overrides the family value, including explicit 0 |
| `namedInstanceIndex` | Not shared | One-based `fvar` instance; default 0 |
| `italicFile` | Shared native italic font file | Separate native italic file for this variant |
| `italicFaceIndex` | Defaults to the effective upright member | Overrides the italic family/member selection |
| `italicNamedInstanceIndex` | Not shared | Defaults to the upright named instance |

Collection member indices are 0..65535; named instance indices are 0..32767.
Instance 0 selects a file's default face; static fonts use 0. A variant's file
or member override takes precedence over the family default. The registry
validates relative paths within the font directory and supports `.ttf`, `.otf`,
`.ttc`, and `.otc` files. Invalid families or variants produce diagnostics while
other valid entries remain usable. Duplicate keys/IDs keep the first declaration.

## Shared native italic definitions

EB Garamond and Montserrat share their upright/italic instance mapping:

```json
"eb-garamond": {
  "name": "EB Garamond",
  "file": "EBGaramond-VariableFont_wght.ttf",
  "italicFile": "EBGaramond-Italic-VariableFont_wght.ttf",
  "variants": {
    "regular": { "weight": 400, "namedInstanceIndex": 1 },
    "bold": { "weight": 700, "namedInstanceIndex": 4 }
  }
}
```

An effective `italicFile` expands each upright variant into a second native
italic resource with the same weight and, unless overridden, named instance.
`regular` produces `font.eb-garamond.italic`; other variants append `-italic`,
such as `font.eb-garamond.bold-italic`. This preserves existing saved font IDs.
Upright variants retain declaration order, followed by their italic variants.
Explicit variants whose style is already Italic/Oblique do not expand again.
When native files have different members or instance orders, configure the
italic index overrides instead of assuming matching indices. Without an
`italicFile`, the manifest creates no additional resources; synthetic italic
continues to use the text's `italic` setting.

Instance indices are specific to the actual file. For example, Montserrat
Regular is instance 4 and Bold is instance 7; its default instance is Thin.
Source Han Serif Regular is instance 3, unlike Source Han Sans Regular at 4.
Check the font's internal member names and `fvar` instances when replacing a
file. Changing only the manifest's `weight` does not change its rendered glyphs.

Managed measurement and Native rendering use the same FreeType face index
(`faceIndex | namedInstanceIndex << 16`). Cached faces are keyed by both path
and index. Template and saved-text formats still store a stable `fontId`, not
these physical file details. Arbitrary variation-axis editing is not exposed.

## Directory organization

Family subdirectories already work through relative paths such as
`Montserrat/Montserrat-VariableFont_wght.ttf`. When moving a font, update its
`file` path while preserving its font ID. The current files remain in place.
App and test packaging copy subdirectories recursively.

Directory names are organizational labels. They cannot determine collection
member, variable-font instance, available styles, or stable IDs, so automatic
registration based on directory name is not used. Keep the single explicit
registry instead.

## Menu previews

The font-family menu uses small static ASCII Regular 400 derivatives for
Montserrat, Source Han Sans SC, and Source Han Serif SC. Avalonia's stream
loader otherwise reads their variable-font defaults at weights 100/250.
These assets live in `assets/fonts/previews/`, use private family names, and
retain the source attribution and OFL license. The explicit font registry
continues to select the original files and instances for watermark text.

Regenerate into a new directory with fonttools 4.66.1:

```powershell
python scripts/generate-font-menu-previews.py --output-directory artifacts/font-menu-previews
```

The converter falls back to the original bundled face when a menu preview
asset is unavailable. The converter tests check Regular 400 and coverage of
every character displayed in the menu label.

## Existing references

The card template now uses `font.alibaba-puhuiti-3.bold`. Removed Alibaba 2
and Roboto IDs are no longer registered; older saved selections continue to
use the existing unavailable-font diagnostic and fallback policy. Existing
Source Han Sans SC regular/medium IDs resolve to their new variable instances.
PingFang files, IDs, and legacy 400/500 settings remain for existing presets.
Both current files report OS/2 weight 400, while their typographic styles are
Medium and Bold respectively, despite their Regular/Medium filenames. This
metadata discrepancy is preserved during the manifest migration; declaring a
different weight alone would not select different glyphs.
