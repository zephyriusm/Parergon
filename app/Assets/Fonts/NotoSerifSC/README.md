# Noto Serif SC 展示衬线中文字体（静态 TrueType 子集）

- 版本：Noto Serif SC `2.003-H1`（Google Fonts 官方真 TrueType 版本，思源宋体同源，无 Reserved Font Name）。
- 上游仓库：https://github.com/google/fonts
- 固定提交：`2e61f4355afd22b801791b0df176065082423b87`
- 源文件：`https://raw.githubusercontent.com/google/fonts/2e61f4355afd22b801791b0df176065082423b87/ofl/notoserifsc/NotoSerifSC%5Bwght%5D.ttf`
- 仅用于 Parergon 软件界面白名单展示标题的中文衬线回退（`Font.DisplaySerif`，单字重 `SemiBold 600`）；水印模板字体独立维护。
- 许可证：SIL Open Font License 1.1，完整原文见 `LICENSE.txt`（来自同一上游提交的 `ofl/notoserifsc/OFL.txt`）。

## 可复现构建说明

使用 `fonttools 4.69.1`（`fontTools.varLib.instancer` + `pyftsubset`）从官方真 TrueType 可变字体实例化 `SemiBold (600)` 静态 TTF 并执行子集化：

1. **静态实例化**：对 `NotoSerifSC[wght].ttf` 按 `wght=600` 调用 `instantiateVariableFont(font, {"wght": 600}, updateFontNames=True)`，确认 `OS/2.usWeightClass` 精确为 `600`、`name` 表主族名统一为 `Noto Serif SC`、保留完整 `glyf` 与 `gasp` 表（`{65535: 15}`）。
2. **目标字符集（8,409 码位，实际命中 8,393 字形）**：
   - 《通用规范汉字表》全部 **8,105** 个汉字（100% 命中）；
   - CJK 符号与标点 `U+3000–U+303F`、全角 ASCII 与标点 `U+FF00–U+FFEF`；
   - 全仓五类 UI 数据源实出汉字并集（扫描 `app/**/*.axaml`、`app/**/*.resx`、`app/**/*.cs`、`templates/**/*.json`、`assets/**/*.json`，实出 939 个唯一汉字，100% 命中）；
   - **显式排除**：ASCII 基础区 `U+0020–U+007F` 及西文/摄影/数学符号 `U+00A9`、`U+00B0`、`U+00B2`、`U+00B3`、`U+00B9`、`U+00D7`、`U+00F7`、`U+0192`、`U+2190–U+2193`、`U+2212`、`U+2713`（在中文子集中 0 命中，保证由 `Source Serif 4` 独占渲染）。
3. **`pyftsubset` 参数**：
   ```text
   pyftsubset <static-ttf> \
     --unicodes-file=target_unicodes.txt \
     --output-file=NotoSerifSC-SemiBold.ttf \
     --name-IDs=* --name-legacy --name-languages=* \
     --layout-features=ccmp,locl,kern,mark,mkmk,halt,palt \
     --notdef-glyph --notdef-outline --glyph-names \
     --symbol-cmap --legacy-cmap --drop-tables+=DSIG
   ```

## SHA-256

上游源文件 `NotoSerifSC[wght].ttf`：`050080d9255a86808f2945bffac582b31ef32bc36411ce29563b4961670c66f9`

| 文件 | 字重 (`usWeightClass`) | 大小 | SHA-256 |
| --- | --- | --- | --- |
| `NotoSerifSC-SemiBold.ttf` | 600 | 3,691,268 B | `4be9b382a83e0f44ba99a4ab7afa3bd166237dc59e3e2bfeb3620d0fcc5d19a2` |
| `LICENSE.txt` | — | 4,350 B | `5e0da210fb04058a8c0087985d2d456b931c2579811a49655721d3cf0c36b6d6` |
