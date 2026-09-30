# ExifTool metadata / MetadataField v2

Phase 8.6.5-C uses the bundled Windows x64 ExifTool 13.59 runtime as the
managed metadata backend for file-backed JPEG and PNG input. It is never part
of `native/watermark_core`; Native receives only already-resolved UTF-8 text.

```text
image file → ExifTool JSON → ExifToolMetadataMapper → ImageMetadata
           → MetadataFormatter / MetadataTextResolver → Native Contract v8
```

## Runtime and path boundary

The application deploys the complete `tools/exiftool-13.59/win_x64` directory,
including `exiftool.exe`, `exiftool_files`, and the upstream redistribution
files. It never searches `PATH` or uses a shell/current working directory.

The image path is made absolute and written as UTF-8 to ExifTool standard input
via `-@ -`; stdout, stderr, and `filename=UTF8` are also UTF-8. The JSON
`SourceFile` and `System:FileName` are checked against the requested path, so a
successful read with mojibake is rejected. Anonymous `Stream` requests and
ExifTool failures return empty metadata plus a warning. They do not fall back
to MetadataExtractor and do not prevent the image pixel pipeline from running.

## Canonical template fields

Only these MetadataField v2 sources are valid in a template:

```text
camera.make, camera.model
lens.make, lens.model
exposure.focalLength, exposure.focalLength35mm, exposure.aperture
exposure.shutterSpeed, exposure.iso, exposure.compensation, exposure.mode
exposure.program, exposure.meteringMode, exposure.flash
color.whiteBalance, color.colorSpace
capture.dateTimeOriginal, capture.offsetTimeOriginal, capture.subSecTimeOriginal
gps.latitude, gps.longitude, gps.altitude, gps.direction
image.orientation, software.name, author.artist, author.copyright
```

`ExifIFD:*`, `XMP-*`, `Composite:*`, MakerNotes, image dimensions, and prior
`capture.*` v1 names are not valid template sources. The mapper internally
accepts only documented, semantically equivalent direct EXIF/XMP alternatives;
it does not derive camera make, lens model, equivalent focal length, capture
time, GPS, or color values. A missing or unsupported source becomes `null`.

ISO is the sole specialized rule: direct `ISO` wins; otherwise SensitivityType
selects exactly one of StandardOutputSensitivity, RecommendedExposureIndex, or
ISOSpeed. Combined or unknown SensitivityType values resolve to `null`.

## Display boundary

`ImageMetadata` keeps numeric, enum, date, and string values typed. The
managed `MetadataFormatter` produces invariant text such as `70mm`, `f/2.8`,
`1/160s`, `ISO 100`, and `+0.7 EV`; it also maps known EXIF enum values to
stable English labels. Unknown enum values produce no text. Template
prefix/suffix and missing-value policy are applied afterwards by
`MetadataTextResolver`.
