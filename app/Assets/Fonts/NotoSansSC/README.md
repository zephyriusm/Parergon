# Noto Sans SC 界面中文字体（静态 TrueType 子集）

- 版本：Noto Sans SC `2.004-H2`（Google Fonts 官方真 TrueType 版本，思源黑体同源，无 Reserved Font Name）。
- 上游仓库：https://github.com/google/fonts
- 固定提交：`2894aab31764f10f29c421bdfd2340d3b382d384`
- 源文件：`https://raw.githubusercontent.com/google/fonts/2894aab31764f10f29c421bdfd2340d3b382d384/ofl/notosanssc/NotoSansSC%5Bwght%5D.ttf`
- 仅用于 Parergon 软件界面主无衬线字体回退（`Font.UI` 与 `Font.Monospace` 中文回退）；水印模板字体独立维护。
- 许可证：SIL Open Font License 1.1，完整原文见 `LICENSE.txt`（来自同一上游提交的 `ofl/notosanssc/OFL.txt`）。

## 可复现构建说明

使用 `fonttools 4.69.1`（`fontTools.varLib.instancer` + `pyftsubset`）从官方真 TrueType 可变字体按实际 UI 使用字重（`400 / 500 / 600 / 700`）实例化静态 TTF 并执行子集化：

1. **静态实例化**：对 `NotoSansSC[wght].ttf` 分别按 `wght=400 / 500 / 600 / 700` 调用 `instantiateVariableFont(font, {"wght": weight}, updateFontNames=True)`，确认 `OS/2.usWeightClass` 精确为 `400 / 500 / 600 / 700`、`name` 表主族名统一为 `Noto Sans SC`、保留完整 `glyf` 与 `gasp` 表（`{65535: 15}`）。
2. **目标字符集（8,409 码位，实际命中 8,393 字形）**：
   - 《通用规范汉字表》全部 **8,105** 个汉字（100% 命中）；
   - CJK 符号与标点 `U+3000–U+303F`、全角 ASCII 与标点 `U+FF00–U+FFEF`；
   - 全仓五类 UI 数据源实出汉字并集（扫描 `app/**/*.axaml`、`app/**/*.resx`、`app/**/*.cs`、`templates/**/*.json`、`assets/**/*.json`，实出 939 个唯一汉字，100% 命中）；
   - **显式排除**：ASCII 基础区 `U+0020–U+007F` 及西文/摄影/数学符号 `U+00A9`、`U+00B0`、`U+00B2`、`U+00B3`、`U+00B9`、`U+00D7`、`U+00F7`、`U+0192`、`U+2190–U+2193`、`U+2212`、`U+2713`（在中文子集中 0 命中，保证由 `Inter 4.1` 独占渲染）。
3. **`pyftsubset` 参数**：
   ```text
   pyftsubset <static-ttf> \
     --unicodes-file=target_unicodes.txt \
     --output-file=<output-ttf> \
     --name-IDs=* --name-legacy --name-languages=* \
     --layout-features=ccmp,locl,kern,mark,mkmk,halt,palt \
     --notdef-glyph --notdef-outline --glyph-names \
     --symbol-cmap --legacy-cmap --drop-tables+=DSIG
   ```

## SHA-256

上游源文件 `NotoSansSC[wght].ttf`：`a3041811a78c361b1de50f953c805e0244951c21c5bd412f7232ef0d899af0da`

| 文件 | 字重 (`usWeightClass`) | 大小 | SHA-256 |
| --- | --- | --- | --- |
| `NotoSansSC-Regular.ttf` | 400 | 2,668,308 B | `5bf7ada3b342182b49e58a1d9574f0ef8f89fbd90390b757bdf82577ff46839f` |
| `NotoSansSC-Medium.ttf` | 500 | 2,666,936 B | `3fb66a71b15417bbdfb7ffc5ccf85c85fa6fea3048aa8ebfe44bfe131ffdaae3` |
| `NotoSansSC-SemiBold.ttf` | 600 | 2,666,164 B | `2076bc08f5db46a752b8c18f328db77d8a71a7291fb90b39a5d5bf87306234eb` |
| `NotoSansSC-Bold.ttf` | 700 | 2,665,976 B | `771e278c28ef37d19c974dbe8a97d48281d2334ae6175d8b3f36b6bddf9ee3c1` |
| `LICENSE.txt` | — | 4,388 B | `1c05c68c34f9708415aada51f17e1b0092d2cea709bf4a94cd38114f9e73d7d9` |
