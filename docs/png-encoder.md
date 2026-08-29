# PNG encoder — Phase 8.5

## Scope

Phase 8.5 adds `watermark::core::PngEncoder`, which converts prepared
`DecodedImage` pixels to an in-memory `EncodedImage` using libpng 1.6.58. It
does not write files or preserve unrelated container metadata. Phase 8.6.1
adds validated RGB ICC embedding at this output boundary.

```text
DecodedImage (RGB/RGBA PixelBuffer)
    |
    v
PngEncoder + PngEncodeOptions + resolved RGB ICC profile
    |
    +-- libpng memory write callback
    v
EncodedImage { ImageFormat::Png, bytes }
```

## Supported pixels and options

- `Rgb8`, `Rgba8`, `Rgb16`, and `Rgba16` are supported, including padded row
  strides.
- RGBA input remains straight and unmodified; alpha is neither premultiplied
  nor composited.
- 16-bit `PixelBuffer` samples are host byte order. On little-endian systems
  the encoder asks libpng to write PNG's required big-endian sample order.
- `PngEncodeOptions::compression_level` defaults to `6` and accepts `0`–`9`.
  It affects speed and byte size, not decoded pixel values.

There is no `Gray8` core layout in the current pixel model, so this phase does
not introduce one solely for encoding.

The encoder validates the image's RGB ICC profile and writes it as a PNG
`iCCP` chunk. When no declaration is present it writes canonical sRGB as an
`iCCP` profile. It does not transform pixel samples, so the caller must supply
pixels encoded in the profile being embedded.

## Failure and ownership boundary

libpng's `setjmp` / `longjmp` flow, write callback, checked output growth, and
cleanup all remain in a C bridge. The callback never calls into a C++ vector or
allows a C++ exception to cross a libpng frame. Successful C memory is adopted
by a C++ RAII wrapper before it is copied into `EncodedImage::data`.

Invalid compression levels and invalid accessible pixel storage map to
`InvalidInput`; unsupported layouts map to `UnsupportedPixelFormat`; libpng or
allocation failures map to `EncodeFailed`.

## Regression coverage

Synthetic tests validate the PNG signature and exact decoder round-trips for
RGB8, RGBA8 alpha values, RGB16, and RGBA16. They also cover padded stride,
compression levels `0`, `6`, and `9`, invalid levels, and a moved-from image
failure. Test-only temporary files bridge the existing path-based decoder API;
`PngEncoder` performs no file I/O.
