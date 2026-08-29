# Third-party notices

## ExifTool 13.59 Windows x64 runtime

The managed application invokes the locally supplied
`third_party/exiftool-13.59/win_x64` runtime only for read-only metadata
extraction. Distribution copies the complete runtime directory unchanged,
including `exiftool.exe`, `exiftool_files`, its `LICENSE`, and
`Licenses_Strawberry_Perl.zip`; it must never distribute the launcher alone.

The supplied runtime's authoritative license and redistribution materials are
inside `exiftool_files/`. In particular, its bundled `LICENSE` contains GNU
GPL version 3 terms and the package README identifies ExifTool, Strawberry
Perl, and its CC0 launcher. Product distribution must retain and review those
upstream materials and their applicable obligations.

## nlohmann/json 3.12.0

`native/watermark_core` uses [nlohmann/json](https://github.com/nlohmann/json)
only to parse the versioned UTF-8 native render request. The locally supplied
source directory is `third_party/json-3.12.0`; CMake does not download or modify
that source.

Upstream project: [nlohmann/json](https://github.com/nlohmann/json)  
Release archive: `v3.12.0`  
Source integrity: SHA-256 `42f6e95cad6ec532fd372391373363b62a14af6d771056dbfc86160e6dfff7aa`  
Primary license: MIT

Copyright (c) 2013-2026 Niels Lohmann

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

## LunaSVG 3.5.0 and bundled PlutoVG

`native/watermark_core` uses the locally vendored `third_party/lunasvg-3.5.0`
source to rasterize SVG Logo resources in Native Contract v6. CMake builds the
library and its bundled PlutoVG raster backend statically in-tree; examples and
system-font support are disabled, and no source is downloaded during builds.

Upstream project: [LunaSVG](https://github.com/sammycage/lunasvg)  
Release: `v3.5.0`  
Applicable license: MIT (`third_party/lunasvg-3.5.0/LICENSE`)

LunaSVG and its bundled PlutoVG source each retain their upstream license and
copyright notices in the vendored tree. Product distribution must retain those
authoritative notices and comply with their terms.

The upstream project also documents notices for bundled components under MIT,
CC0-1.0, and Apache-2.0. Any distributed product that contains this dependency
must retain the applicable upstream notices from its release archive's
`LICENSES` directory.

## FreeType 2.13.3

`native/watermark_core` uses FreeType only for final pixel-size font metrics,
glyph lookup, and grayscale glyph-alpha rasterization. CMake builds the locally
supplied `third_party/freetype-2.13.3` as a static in-tree target; it does not
download sources or use a system-installed font engine. Optional compression,
bitmap, and HarfBuzz integration paths are disabled for this phase.

Upstream project: [FreeType](https://freetype.org/)  
Release: `2.13.3` (`VER-2-13-3`)  
Source archive SHA-256: `bc5c898e4756d373e0d991bab053036c5eb2aa7c0d5c67e8662ddc6da40c4103`  
Licensing: FreeType License (`docs/FTL.TXT`) or GNU GPL v2 or later
(`docs/GPLv2.TXT`), at the distributor's election

The vendored source tree contains the authoritative `LICENSE.TXT` and both
license texts. Product distribution must retain the selected license's notice
and comply with its terms.

## HarfBuzz 14.3.1

`native/watermark_core` uses HarfBuzz only for UTF-8 shaping over the
FreeType-owned face. CMake builds the locally supplied
`third_party/harfbuzz-14.3.1` as a static in-tree target; system shapers,
platform font APIs, utilities, subsetters, and optional dependencies are
disabled. No build step fetches a dynamic or `latest` version.

Upstream project: [HarfBuzz](https://github.com/harfbuzz/harfbuzz)  
Release: `14.3.1`  
Source archive SHA-256: `9dae9538aae2ffdf70cec31f2c27bf68e2aaeeae3112688467697d5faf6194f7`  
Primary license: Old MIT (`COPYING`)

The vendored source tree is the authoritative record for component-level
copyright notices and any subdirectory-specific license notices. Product
distribution must retain the applicable upstream materials.

## libjpeg-turbo 3.2.0

`native/watermark_core` uses the libjpeg API from
[libjpeg-turbo](https://github.com/libjpeg-turbo/libjpeg-turbo) to decode JPEG
files. CMake builds the locally supplied `third_party/libjpeg-turbo-3.2.0`
source without downloading or modifying it.

Upstream project: [libjpeg-turbo](https://github.com/libjpeg-turbo/libjpeg-turbo)  
Release archive: `libjpeg-turbo-3.2.0.tar.gz`  
Source integrity: SHA-256 `6f30092cef9fb839779646608f4ee14ae3cbac989c47fa05e841b0841f09878e`  
Enabled component: static libjpeg API only (`TurboJPEG`, tools, tests, and SIMD
are disabled for this phase)  
Applicable license: IJG (Independent JPEG Group) License

This software is based in part on the work of the Independent JPEG Group.

The upstream [license document](https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.2.0/LICENSE.md)
describes the component-specific licensing and distribution obligations. Future
distribution packaging must retain the applicable upstream notices.

## zlib 1.3.2

`native/watermark_core` builds the locally supplied `third_party/zlib-1.3.2`
source as a static dependency of libpng. It is not downloaded or modified by
CMake.

Upstream project: [zlib](https://zlib.net/)  
Release: `1.3.2`  
Applicable license: zlib License

The distributed source tree contains the authoritative `LICENSE` file. Future
distribution packaging must retain the applicable upstream notice.

## libpng 1.6.58

`native/watermark_core` uses [libpng](http://www.libpng.org/pub/png/libpng.html)
to decode PNG files. CMake builds the locally supplied
`third_party/libpng-1.6.58` source as a static target, linked with local zlib;
neither source tree is downloaded or modified.

Upstream project: [libpng](http://www.libpng.org/pub/png/libpng.html)  
Release: `1.6.58`  
Applicable license: libpng License

The distributed source tree contains the authoritative `LICENSE` file. Future
distribution packaging must retain the applicable upstream notice.

## Little CMS 2.19.1

`native/watermark_core` uses [Little CMS](https://littlecms.com/) for ICC
profile validation and RGB color transforms. CMake builds only its locally
supplied static core library from `third_party/lcms2-2.19.1`; tools, tests,
shared binaries, and optional GPL plugins are disabled.

Upstream project: [mm2/Little-CMS](https://github.com/mm2/Little-CMS)  
Release tag: `lcms2.19.1`  
Source revision: `21c582a594fe5279f90c0b93437c398f93bf62b0`  
Source archive SHA-256: `267705e278e2f7c2fb886c259dadcbaeb2be52748bcbc71c79f08aacacb7a709`  
Applicable license: MIT License

Copyright (c) 1998-2026 Marti Maria Saguar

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
