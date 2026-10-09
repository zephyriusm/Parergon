# PNG decoder — Phase 8.4

## Scope

Phase 8.4 introduces `watermark::core::PngDecoder`, a direct implementation
of `ImageDecoder` backed by the static libpng 1.6.58 target built from the
project's local `third_party` source tree. It reads a file path and returns an
owned `DecodedImage`; it does not write a file.

```text
PNG file
    |
    v
PngDecoder
    |
    +-- libpng transforms --> tightly packed RGB8 / RGBA8 / RGB16 / RGBA16 PixelBuffer
    |
    +-- PNG iCCP / sRGB / gAMA+cHRM --> optional validated RGB ColorProfile bytes
    |
    +-- no EXIF/IPTC/XMP extraction --> empty MetadataBundle
    v
DecodedImage
```

## Supported input and normalized output

- PNG grayscale, grayscale-plus-alpha, RGB, RGBA, and palette input.
- 1/2/4-bit grayscale is expanded to 8-bit; palette input is expanded to RGB.
- A valid `tRNS` chunk becomes a straight alpha channel.
- Grayscale samples are replicated into RGB channels.
- 8-bit data becomes tightly packed `Rgb8` or `Rgba8`; 16-bit data becomes
  tightly packed `Rgb16` or `Rgba16`.
- PNG 16-bit samples are converted from PNG's big-endian file order to the
  host byte order required by `PixelBuffer`.
- Adam7 interlaced PNG is decoded through libpng's standard interlace handling.
- A valid `iCCP` profile is validated and copied when present. With no `iCCP`,
  an `sRGB` declaration resolves to canonical sRGB; a complete `gAMA+cHRM`
  declaration is converted to an owned RGB ICC profile. No color conversion
  occurs during decoding, so output pixels remain in their declared source
  color space.

## Explicitly deferred

- PNG encoding belongs to Phase 8.5.
- Native EXIF, IPTC, and XMP extraction remains deferred; managed ExifTool
  metadata binding is a separate Phase 8.6.5-C path.
- Color transforms and rendering/compositing remain separate from decoding.
  A partial standalone `gAMA` or `cHRM` declaration is rejected as
  `InvalidColorProfile`, rather than silently assigning the samples an
  inaccurate RGB color space.
- There is no global codec registry or P/Invoke adapter yet.

## Failure boundary

libpng reports malformed-input errors through C `setjmp` / `longjmp`. The
internal C bridge contains that control flow and its temporary row-pointer
storage entirely in C, then returns a status plus message to C++. No C++
destructor is crossed by a libpng error. `PngDecoder` maps the result to
`ImageResult`.

## Build integration and regression coverage

CMake builds local `third_party/zlib-1.3.2` and
`third_party/libpng-1.6.58` as static in-tree targets. Generated dependency
outputs are written beneath `build/cmake/<configuration>/third_party`; source directories are
not downloaded or modified.

The normal regression test uses the two normal-sized project PNG fixtures,
along with palette/transparency, gray-alpha, Adam7, `sRGB`, and complete
`gAMA+cHRM` fixtures already contained in the local libpng source. It also
verifies missing-file and non-PNG failure paths. The large Unicode-path
`_DSC8013-编辑.png` is available as an opt-in stress test through
`-DWATERMARK_ENABLE_LARGE_PNG_DECODER_TEST=ON`, which prevents ordinary
parallel regression runs from consuming several hundred MB at once. That test
uses a Windows wide-character entry point so the Unicode path reaches
`PngDecoder` without a narrow-command-line encoding conversion, and is marked
serial when explicitly enabled.
