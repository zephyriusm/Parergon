# JPEG encoder — Phase 8.5

## Scope

Phase 8.5 adds `watermark::core::JpegEncoder`, which converts prepared
`DecodedImage` pixels to an in-memory `EncodedImage` using libjpeg-turbo 3.2.0.
It has no file-path, render, or alpha-compositing responsibility. Phase 8.6.1
adds validated RGB ICC embedding at this output boundary.

```text
DecodedImage (Rgb8 PixelBuffer)
    |
    v
JpegEncoder + JpegEncodeOptions + resolved RGB ICC profile
    |
    +-- libjpeg-turbo memory destination
    v
EncodedImage { ImageFormat::Jpeg, bytes }
```

## Supported pixels and options

- `PixelFormat::Rgb8` is supported, including padded row strides.
- `Rgba8` is rejected with `UnsupportedPixelFormat`; the encoder never drops
  alpha or composites it against an implicit background.
- `Rgb16` and `Rgba16` are rejected. JPEG output in this phase is 8-bit RGB
  input only.
- `JpegEncodeOptions::quality` defaults to `95` and accepts `0` through `100`.
  The zero lower bound intentionally matches the existing native render and
  managed contracts; libjpeg-turbo owns the quantization semantics at that
  value.

The encoder consumes only the sample bytes in each effective pixel row. It does
not inspect `DecodedImage::source_format()` or preserve unrelated metadata. It
validates the image's RGB ICC profile and writes it as JPEG APP2 ICC data; when
the image has no declaration, it writes canonical sRGB. The encoder does not
transform the samples: its caller must ensure the embedded profile describes
the prepared pixels.

## Failure and ownership boundary

The internal C bridge contains libjpeg's `setjmp` / `longjmp` error mechanism
entirely in C. Its memory destination accumulates bytes in C-owned storage and
is released on every failed path. C++ adopts the successful buffer with RAII
and copies it into `EncodedImage::data`, so a C++ allocation failure cannot leak
the libjpeg result.

Invalid options and invalid accessible pixel storage map to `InvalidInput`;
unsupported layouts map to `UnsupportedPixelFormat`; native-library and memory
failures map to `EncodeFailed`.

## Regression coverage

The synthetic encoder test verifies memory output markers, JPEG decoder
round-trip dimensions and a tolerant pixel-error bound, padded input stride,
quality boundaries `0` and `100`, invalid qualities, RGBA rejection, and a
moved-from image failure. Temporary files exist only in test code because the
existing decoder API is path-based; `JpegEncoder` itself performs no file I/O.
