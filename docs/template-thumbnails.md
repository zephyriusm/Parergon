# Template thumbnails — phase 4

The browser renders both presets and saved children through the same composition
builder and Native rasterizer used by the main preview. Presets use their original
definitions and application defaults. Children use their captured base definition,
defaults, and saved overrides, keeping percentage geometry and dynamic metadata
intact. Unsaved edits remain visible in the main preview and dirty indicator;
the card changes only after a successful save.

## Shared sample

`TemplateThumbnailSample` generates a fixed 768 × 512 mountain/lake scene directly
in memory and supplies fixed Nikon camera, lens, exposure, and date metadata.
It does not read a user's photo, bundled test photo, or temporary image file.
All cards therefore provide a consistent comparison, including metadata-driven
text and Auto Logo. The complete rendered canvas is scaled proportionally to a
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
last lease is released. No thumbnail files or schema changes are introduced.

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

Renderer tests exercise real Native output for both presets, sample metadata and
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
