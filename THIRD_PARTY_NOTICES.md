# 第三方组件声明

本项目使用以下本地第三方组件。说明以中文提供，许可证及必要声明保留原文；完整条款以随附文件为准。

## 组件与许可证

| 组件（版本） | 用途 | 许可证原文 |
| --- | --- | --- |
| [Inter](https://github.com/rsms/inter) 4.1 | 界面默认无衬线西文字体（主程序集精准嵌入 Regular / Medium / SemiBold / Bold 4 字重静态 TTF） | [SIL Open Font License 1.1](app/Assets/Fonts/Inter/LICENSE.txt) |
| [Noto Sans SC](https://github.com/google/fonts/tree/2894aab31764f10f29c421bdfd2340d3b382d384/ofl/notosanssc) 2.004-H2 | 界面主无衬线与等宽中文回退字体（400/500/600/700 静态 TrueType 子集） | [SIL Open Font License 1.1](app/Assets/Fonts/NotoSansSC/LICENSE.txt) |
| [Source Serif 4](https://github.com/adobe-fonts/source-serif/releases/tag/4.005R) 4.005R | 界面白名单展示位西文衬线字体（原版未修改 `SemiBold 600` 静态 TTF） | [SIL Open Font License 1.1](app/Assets/Fonts/SourceSerif4/LICENSE.txt) |
| [Noto Serif SC](https://github.com/google/fonts/tree/2e61f4355afd22b801791b0df176065082423b87/ofl/notoserifsc) 2.003-H1 | 界面白名单展示位中文衬线字体（`SemiBold 600` 静态 TrueType 子集） | [SIL Open Font License 1.1](app/Assets/Fonts/NotoSerifSC/LICENSE.txt) |
| [Noto Sans Math](https://github.com/notofonts/math)（Google Fonts 快照 `823468bd7825152bce2b8fd2cf740432ad2fce8d`） | 相机型号等数学符号缺字回退 | [SIL Open Font License 1.1](assets/fonts/NotoSansMath-OFL.txt) |
| [ExifTool](https://exiftool.org/) 13.59 | 只读提取图片元数据；macOS 复用纯 Perl 源码 | 随包多许可证，见 [LICENSE](third_party/exiftool-13.59/win_x64/exiftool_files/LICENSE)、[组件说明](third_party/exiftool-13.59/win_x64/exiftool_files/readme_windows.txt) 及 Windows 运行包的 `Licenses_Strawberry_Perl.zip` |
| [nlohmann/json](https://github.com/nlohmann/json) 3.12.0 | 原生 JSON 解析与序列化 | [MIT](third_party/json-3.12.0/LICENSE.MIT) |
| [LunaSVG](https://github.com/sammycage/lunasvg) 3.5.0 及随附 PlutoVG | SVG 图形栅格化 | [LunaSVG MIT](third_party/lunasvg-3.5.0/LICENSE)、[PlutoVG MIT](third_party/lunasvg-3.5.0/plutovg/LICENSE)；内含组件另有 [FTL](third_party/lunasvg-3.5.0/plutovg/source/FTL.TXT) 等声明 |
| [FreeType](https://freetype.org/) 2.13.3 | 字体度量与字形栅格化 | [FTL](third_party/freetype-2.13.3/docs/FTL.TXT) 或 [GPLv2 及以后版本](third_party/freetype-2.13.3/docs/GPLv2.TXT)，二选一 |
| [HarfBuzz](https://github.com/harfbuzz/harfbuzz) 14.3.1 | 文字塑形 | [Old MIT](third_party/harfbuzz-14.3.1/COPYING) |
| [libjpeg-turbo](https://github.com/libjpeg-turbo/libjpeg-turbo) 3.2.0 | JPEG 解码（libjpeg API） | [IJG](third_party/libjpeg-turbo-3.2.0/README.ijg)，组件说明见 [LICENSE.md](third_party/libjpeg-turbo-3.2.0/LICENSE.md) |
| [zlib](https://zlib.net/) 1.3.2 | libpng 的压缩依赖 | [zlib](third_party/zlib-1.3.2/LICENSE) |
| [libpng](https://www.libpng.org/pub/png/libpng.html) 1.6.58 | PNG 解码 | [PNG Reference Library License v2](third_party/libpng-1.6.58/LICENSE) |
| [Little CMS](https://github.com/mm2/Little-CMS) 2.19.1 | ICC 配置验证与 RGB 色彩转换 | [MIT](third_party/lcms2-2.19.1/LICENSE) |
| [Lucide](https://lucide.dev)（npm `lucide-static` 1.61.0） | 界面图标；仅取用的图标路径写入 `app/Themes/Icons.axaml` | [ISC](third_party/lucide-1.61.0/LICENSE)；源自 Feather 的图标另适用同文件内的 MIT 声明 |

## 分发说明

- 分发时保留适用的上游版权、许可证、免责声明及组件内部声明；本文件不替代完整许可证。
- Windows 的 ExifTool 必须保留完整运行时目录，包括 `exiftool.exe`、`exiftool_files/`、其 `LICENSE` 与 `Licenses_Strawberry_Perl.zip`，不能仅分发启动程序。macOS 部署同一版本的 `exiftool.pl`、`lib/Image/`、`lib/File/RandomAccess.pm` 及随附文档和 `LICENSE`，使用系统 Perl，不分发 Windows Perl 运行库。
- FreeType 需遵循所选许可；采用 FTL 时须在产品文档中注明使用 FreeType 项目。
- LunaSVG、PlutoVG 与 HarfBuzz 的源文件或子目录可能有单独声明，分发时一并保留适用内容。

本软件部分基于 FreeType 团队的工作。

libjpeg-turbo 的 IJG 许可要求保留以下致谢原文：

> This software is based in part on the work of the Independent JPEG Group.

## MIT 版权与授权原文

以下版权信息分别对应表中的 MIT 组件，共用后附授权条款：

- nlohmann/json：Copyright (c) 2013-2025 Niels Lohmann
- LunaSVG / PlutoVG：Copyright (c) 2020-2025 Samuel Ugochukwu <sammycageagle@gmail.com>
- Little CMS：Copyright (c) 2023 Marti Maria Saguer
- Feather（Lucide 中源自 Feather 的图标，如 check、chevron、info、link、search、x）：Copyright (c) 2013-present Cole Bemis

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
