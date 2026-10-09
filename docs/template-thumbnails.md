# Template thumbnails

The browser first loads a registered PNG for an unchanged preset (or an identical
saved copy). A missing, outdated, or invalid registration falls back to the same
composition builder and Native rasterizer used by the main preview. Presets use
their original definitions and application defaults. Children use their captured
base definition, defaults, and saved overrides. Unsaved edits remain visible in
the main preview and dirty indicator; the card changes only after a successful save.

## Registered previews

`assets/template-previews/previews.json` follows the explicit registry pattern of
`logos.json`. Its `version` is `1`; `previews` contains one entry per template:

```json
{
  "id": "classic-camera",
  "file": "classic_camera.png",
  "thumbnailKey": "<generated SHA-256 configuration key>",
  "width": 768,
  "height": 619
}
```

- `id` matches `template.json`'s stable ID, not its localized display name or directory.
- `file` is a PNG path relative to the registry directory. Absolute and parent paths are rejected.
- `thumbnailKey` must match the current saved configuration request. Generate it with the command below; do not copy an old key to a changed template.
- `width` and `height` must match the decoded PNG; undersized assets do not get enlarged.

The shipped six previews use `_DSC6697.png`, its real Sony camera and exposure
metadata, and each template's defaults. `source` in the manifest records the
master filename, SHA-256, dimensions and metadata for provenance. Automatic
generation also consumes this snapshot through `--source-manifest`; thumbnail
loading does not read the master or its metadata. Generated images have a
768-pixel long edge and retain the whole frame. The browser downsizes to its
configured 384-pixel long edge.

`RegisteredTemplateThumbnailRenderer` checks the registry before calling the
existing renderer. A registered hit performs PNG decoding and scaling, with no
Native composition, text measurement, or font/logo rasterization. Duplicate IDs
keep the first valid registration. Missing/corrupt assets and invalid manifest
entries produce diagnostic warnings and fall back without breaking the browser.

### Automatic build generation

The root CMake `parergon_template_previews` target waits for the peer managed and
Native modules to finish compiling, then runs the generation command in an
isolated cache runner. Application assembly, publish assembly and managed-test
preparation depend on this target and copy the validated generated registry and
PNGs last, with `previews.json` copied after its images. Building or publishing
never replaces the source assets under `assets/template-previews/`.

Each preset stores immutable batches under
`build/cmake/<preset>/generated/template-previews/<configuration>/<input-sha>-<nonce>/`.
The corresponding runner lives under that cache's
`preview-runner/<configuration>/<input-sha>-<nonce>/`. It uses the current managed
runtime dependencies and Native ABI libraries, plus source fonts, logos and
icons. Existing asset copies from an earlier managed output do not become inputs.

The input fingerprint includes sorted relative paths and content SHA-256 values
for the complete template JSON set, master image, source manifest and metadata,
all font/logo/icon files, generation script, managed generator runtime files and
Native libraries. The master basename also enters the fingerprint. A cache hit
requires the same input fingerprint and a matching aggregate content SHA-256 for
the entire manifest and its listed PNGs. Validation checks manifest version 1,
unique IDs/filenames, thumbnail-key format, and PNG signatures/dimensions. A hit
skips rendering and runner copying. Changed inputs, missing files or corrupt
outputs regenerate the entire current preset batch, currently six previews.
Fresh C# generation validates the full source snapshot and current template batch.

Generation writes a new batch instead of overwriting the last successful one.
The build rechecks the inputs after rendering and validates the output before
writing `state.json`. A rendering, input or output validation failure before
commit leaves the previous successful state and batch intact, returns a nonzero
build result and prevents deployment of the failed batch. State is written under
a process lock; a failed or interrupted state write can invalidate the state
file. The next build rejects incomplete state and regenerates. Old batches and
runners are retained; cache directories are not deleted automatically. This
build state is separate from the version 1 preview registry, which retains its
full `source` provenance and `previews`.

Default CMake inputs are `PARERGON_TEMPLATE_PREVIEW_SOURCE`, pointing at
`assets/template-previews/_DSC6697.png`, and
`PARERGON_TEMPLATE_PREVIEW_SOURCE_MANIFEST`, pointing at
`assets/template-previews/previews.json`. Both are `FILEPATH` cache options. The
command uses the manifest's metadata snapshot and verifies its version, exact
master filename, SHA-256 and decoded dimensions before rendering. It does not
start ExifTool on this path. Replacing the master requires a matching manifest
with valid camera/lens names, positive focal length, aperture, shutter speed and
ISO, and a valid shooting date; orientation is optional and defaults to 1.
Mismatched inputs fail the build.

The CLI initializes `Avalonia.Headless` with real Skia bitmap codecs and uses the
same Native composition renderer. It requires the Native and Skia runtime
libraries but no desktop display service. The .NET SDK's actual Host Architecture
must match the Native target architecture, and the target OS must match the build
host; CMake checks these at configuration time. Cross-OS or cross-architecture
build/generation is unsupported. Linux/macOS execution has not been
verified on those hosts; this removes display and ExifTool requirements from the
automatic generation path without establishing complete application support.
See [building.md](building.md) for presets, cache options and target commands.

### Manual generation

For an explicit offline export, first build the complete app with CMake, then run
from the repository root:

```powershell
dotnet build/debug/Parergon.dll generate-template-previews --source assets/template-previews/_DSC6697.png --source-manifest assets/template-previews/previews.json --templates templates --output artifacts/template-previews/manual
```

`--source-manifest` is optional for standalone CLI use. Providing it uses the
validated version 1 source snapshot and avoids ExifTool. Omitting it preserves
the configured image metadata backend, currently Windows ExifTool. The command
validates every immediate template directory, decodes a shared 1536-pixel source
proxy and renders through `NativePreviewBitmapRenderer`. It finishes rendering
the batch before writing generated PNGs and writes `previews.json` last. Rerunning
the standalone CLI replaces its named outputs; unrelated files are not removed. The master cannot be an output
path. Filenames come from template directory names, while registry IDs come from
template definitions.

The generated manifest keeps `version: 1`, full source filename/hash/dimensions
and metadata, and the preview entries shown above. Source metadata is not
replaced by thumbnail keys. A new template is discovered automatically by the
command and build fingerprint; configurations with different keys still fall
back to live rendering. Font/logo/icon contents and rendering dependencies are
checked by the build cache, while application startup continues to use request
keys without hashing those resource contents. The registry is loaded once per
application lifetime; restart after replacing deployed files.

Unified automatic foreground uses preview renderer key version 3, so images
generated with the older foreground behavior cannot be reused by the browser.
The assembled application and publish package contain the generated registry and
PNGs. The 36 MB `_DSC6697.png` master remains a build input and is excluded from
application and publish output.

## Fallback sample

`TemplateThumbnailSample` generates a fixed 768 × 512 mountain/lake scene directly
in memory and supplies fixed Nikon camera, lens, exposure, and date metadata.
It does not read a user's photo, bundled test photo, or temporary image file.
It remains the fallback for modified saved templates and unregistered presets,
including metadata-driven text and Auto Logo. These fallback cards use the
mountain/lake scene rather than the bundled master photo. The rendered canvas is scaled proportionally to a
maximum long edge of 384 pixels and displayed with `Stretch="Uniform"`.

## Requests and cache

`TemplateThumbnailRequestFactory` validates and detaches a saved configuration
before handing it to the worker. Its SHA-256 key includes the preview renderer
version, sample version, target size, baseline snapshot revision, and saved
overrides. Names, child IDs, timestamps, application language, current photos,
and working drafts do not enter the key. Renaming or copying an identical saved
configuration can reuse the same image. Changed saved parameters use a new key.

`TemplateThumbnailService` owns an independent, memory-only LRU cache, with
defaults of 32 MiB and 128 entries. Rendering runs on a background worker, one
composition at a time. Waiting requests recheck the cache after acquiring the
worker gate, so concurrent requests with the same key share an image. Cache
ownership and UI leases are separate: eviction disposes a bitmap only after its
last lease is released. Registered files use this same ownership and cache path;
there is no persistent cache of user-generated thumbnails.

## Visibility, refresh, and failures

The shared thumbnail view reports effective viewport and ancestor visibility.
Only visible cards request images; scrolling offscreen, collapsing a group,
detaching the view, deleting an entry, or disposing the browser cancels pending
requests and releases its UI lease. A cached image remains available until LRU
eviction. Requests canceled before their turn do not render. Native work already
running finishes, but canceled or obsolete results cannot replace current UI
state. Each entry checks a generation number before publishing its image.

After persistence succeeds, the entry receives the saved document and refreshes
its thumbnail if its key changed. Thumbnail failures do not undo a successful
save or prevent selecting a template. A neutral placeholder and localized retry
action remain available. Retry is a separate button and does not select a card
or expand a group. Detailed rendering errors go to diagnostic tracing.

## Validation

Registry tests verify all six shipped assets against current request keys, PNG
dimensions and size bounds, malformed/missing assets, duplicate IDs, and unsafe
paths. An application-service test proves registered hits avoid text layout and
reuse leases; edited saved configurations exercise Native fallback. Generation
tests cover command validation, master overwrite protection and source provenance.

Renderer tests exercise real Native output for presets, sample metadata and
Auto Logo, changed positions/backgrounds, deterministic output, worker execution,
size bounds, and bitmap independence. Factory, cache, and entry tests cover key
identity, detached snapshots, deduplication, eviction/leases, cancellation,
visibility, saved-state refresh, retry, and obsolete work. Existing catalog,
storage, and editing-session tests remain part of the regression suite.

Phase 4 verification: all 472 contract tests passed, including 38 thumbnail tests.
An offscreen native window check also exercised both preset images, distinct
saved child effects, ancestor collapse/re-expansion, scrolling, detach/reattach,
closing, and Chinese/English layouts at 1280 × 900 and 980 × 620. The Native
libraries were reused from the existing build; no Native source changes were
required.
