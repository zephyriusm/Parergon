# Font menu previews

These ASCII-only static Regular (400) subsets render the font family names in
the Content font menu. Skia otherwise loads these variable fonts at their
Thin/ExtraLight file defaults. Watermark text continues using the original
registered fonts and named instances; these files are not registered fonts.

| Preview | Bundled source | Face | Named instance | Private family |
|---|---|---:|---:|---|
| `Montserrat-Regular.ttf` | `../Montserrat-VariableFont_wght.ttf` | 0 | 4 | Watermark Menu Montserrat |
| `SourceHanSansSC-Regular.otf` | `../SourceHanSans-VF.otf.ttc` | 2 (SC) | 4 | Watermark Menu Han Sans SC |
| `SourceHanSerifSC-Regular.otf` | `../SourceHanSerif-VF.otf.ttc` | 2 (SC) | 3 | Watermark Menu Han Serif SC |

Generated offline with fonttools 4.66.1 by
`scripts/generate-font-menu-previews.py`. The generator retains U+0020–U+007E,
Latin shaping dependencies, original attribution and license metadata. It
pins the named Regular instance and converts CFF2 to static CFF for Skia.
Vertical metrics are omitted because these assets only render horizontal menu
labels. Private family names distinguish the derivatives and avoid Adobe's
Reserved Font Name "Source"; the menu's displayed labels still identify the
original registered families.

Regenerate into a new directory for comparison; existing files are never
overwritten by the generator:

```text
python scripts/generate-font-menu-previews.py --output-directory artifacts/font-menu-previews
```

## Source attribution and license

All three derivatives are distributed under the [SIL Open Font License 1.1](OFL.txt).
Copyright and license records are also retained in each font's `name` table.

- Montserrat: Copyright 2011 The Montserrat Project Authors
  (<https://github.com/JulietaUla/Montserrat>). Bundled source version 9.000;
  [upstream license](https://github.com/google/fonts/blob/main/ofl/montserrat/OFL.txt).
- Source Han Sans: Copyright 2014–2025 Adobe (<http://www.adobe.com/>), with
  Reserved Font Name 'Source'. Bundled source version 2.005;
  [upstream license](https://github.com/adobe-fonts/source-han-sans/blob/master/LICENSE.txt).
- Source Han Serif: Copyright 2017–2024 Adobe (<http://www.adobe.com/>), with
  Reserved Font Name 'Source'. Bundled source version 2.003;
  [upstream license](https://github.com/adobe-fonts/source-han-serif/blob/master/LICENSE.txt).

SHA-256 of the exact bundled inputs:

```text
Montserrat-VariableFont_wght.ttf  498dc34d0fa45288e0ac5345bd385c98bf81c56ee70209aacfb4a22a6510697c
SourceHanSans-VF.otf.ttc         ad5be44dcfb9728bf99ce6813f6f137d0695b28523eba5322ea16d5eb459819c
SourceHanSerif-VF.otf.ttc        7cc8506bec282fb58858c201c2d6e1935a52954dfff045daf065f1347ca6a13e
```
