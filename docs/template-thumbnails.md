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
master filename, SHA-256, dimensions and metadata for provenance; it is not read
to load thumbnails. Generated images have a 768-pixel long edge and retain the
whole frame. The browser downsizes to its configured 384-pixel long edge.

`RegisteredTemplateThumbnailRenderer` checks the registry before calling the
existing renderer. A registered hit performs PNG decoding and scaling, with no
Native composition, text measurement, or font/logo rasterization. Duplicate IDs
keep the first valid registration. Missing/corrupt assets and invalid manifest
entries produce diagnostic warnings and fall back without breaking the browser.

### Generate or refresh

Run from the repository root after building the app and Native libraries:

```powershell
dotnet run --project app/Watermark.App.csproj --no-build -- generate-template-previews --source assets/template-previews/_DSC6697.png --templates templates --output assets/template-previews
```

The offline command validates every immediate template directory, reads EXIF
once, decodes a shared 1536-pixel source proxy, and renders through
`NativePreviewBitmapRenderer`. It finishes rendering the batch before replacing
generated PNGs and writes `previews.json` last. The master cannot be an output
path. Generated PNGs and the registry are replaced on reruns; unrelated files
are not removed. File names are derived from template directory names, while the
registry IDs come from template definitions.

Regenerate after changing a template, defaults, the master, fonts, logos, icons,
or rendering code, then build/publish again to copy the new assets. Configurations
with different keys automatically fall back to live rendering. Font/logo/icon
file contents are not hashed during application startup; refreshing these
resources or rendering code therefore requires this explicit regeneration step.
The registry is loaded once per application lifetime; restart after replacing it.

Unified automatic foreground uses preview renderer key version 3, so images generated
with the older foreground behavior cannot be reused by the current browser.

Build and publish include `previews.json` and generated PNGs. The 36 MB
`_DSC6697.png` master stays in the repository and is excluded from application
output. A new template is included automatically by the generation command;
the JSON registry can also map it to another compatible preview filename.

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
