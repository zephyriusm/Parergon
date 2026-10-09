# JPEG decoder — Phase 8.3

## Scope

Phase 8.3 introduces `watermark::core::JpegDecoder`, a direct implementation
of `ImageDecoder` backed by the static libjpeg API from libjpeg-turbo 3.2.0.
It reads a file path and returns an owned `DecodedImage`; it does not write a
file.

```text
JPEG file
    |
    v
JpegDecoder
    |
    +-- libjpeg-turbo → tightly packed Rgb8 PixelBuffer
    |
    +-- JPEG APP2 ICC → optional validated RGB ColorProfile bytes
    |
    +-- no EXIF/IPTC/XMP extraction → empty MetadataBundle
    v
DecodedImage
```

## Supported input

- Standard 8-bit grayscale, RGB, and YCbCr JPEG images.
- Baseline and progressive JPEGs accepted by libjpeg-turbo.
- Output is always interleaved, tightly packed `PixelFormat::Rgb8`.
- Embedded RGB ICC data is validated, then copied into `ColorProfile`. No color
  conversion takes place, so the decoded samples remain in their declared
  source color space rather than being implicitly treated as sRGB.

## Explicitly deferred or rejected

- PNG decoding is implemented separately in Phase 8.4; see
  [png-decoder.md](png-decoder.md).
- JPEG encoding belongs to Phase 8.5.
- Native EXIF, IPTC, and XMP extraction remains deferred; managed ExifTool
  metadata binding is a separate Phase 8.6.5-C path.
- CMYK, YCCK, unknown color models, and JPEG data precision other than 8-bit
  return a structured failure rather than undergoing an unverified conversion.
- ICC color transforms and rendering/compositing remain out of scope here; the
  Phase 8.6.1 color-management foundation performs transforms separately.
- There is no global codec registry or P/Invoke adapter yet.

## Failure boundary

The libjpeg API uses C `setjmp` / `longjmp` to report malformed image errors.
The internal C bridge contains that control flow entirely in C and returns a
status plus message to C++. Therefore no C++ destructor is crossed by a JPEG
library error. The public `JpegDecoder` converts the result to `ImageResult`.

The regression test uses the project's `DSC_0411-3.jpg` as a read-only fixture
(3712 × 5568, 8-bit) and verifies that an existing PNG is rejected by the JPEG
decoder rather than silently accepted.

## Build integration

The upstream build system explicitly requires `ExternalProject_Add()` rather
than `add_subdirectory()`. CMake uses the locally supplied
`third_party/libjpeg-turbo-3.2.0` source directory without a download step,
builds only the static `jpeg-static` target below `build/cmake/<configuration>/third_party`, and
links it into `watermark_core`.

For reproducibility in the current environment, `WITH_SIMD=OFF`. NASM is not
installed, and Phase 8.3 does not introduce another build tool. A future,
separately approved optimization change can enable SIMD without changing this
decoder API.
