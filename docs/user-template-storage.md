# User template storage — phase 2

## Document contract

`UserTemplateDocument` is a separate, versioned wrapper around the existing
template contract. `schemaVersion: 1` contains:

| Field | Meaning |
| --- | --- |
| `id` | Nonempty lowercase GUID in N format; also the filename stem |
| `name` | Trimmed display name, 1–80 characters, without control characters |
| `presetId` | Original preset identity, equal to the base definition's ID |
| `presetRevision` | SHA-256 of the normalized base, capability, and default snapshots |
| `baseTemplateSnapshot` | Original template definition, `formatVersion: 5` or `6` |
| `capabilitiesSnapshot` | Matching editor declarations, `formatVersion: 1` |
| `defaultsSnapshot` | Explicit application defaults used by this baseline |
| `savedOverrides` | Complete saved user parameters relative to the original baseline |
| `createdAt`, `updatedAt` | Creation and monotonically increasing update timestamps |

The wrapper contains no parent-child chain. Saving a user entry as another entry
keeps the original `presetId` and baseline, with a new GUID and name.

Keep the original frame percentages intact. They remain geometry reference
values even when overrides move or resize an information bar. Effective render
objects are not flattened back into template definitions.

Logo sources explicitly encode `auto`, `none`, or `registered` with an `assetId`.
Logo slots are numbers 1 or 2; normalized intensity values are numbers in 0–1.
Text retains metadata bindings, literal text, content modes, optional activity,
and separator inheritance, including Combination leaves. No resolved values from
the current source photograph are saved.

`UserTemplateSerializer` validates both in-memory writes and disk reads. It
rejects unsupported versions, unknown/duplicate JSON fields, invalid identities,
null collection entries, invalid targets/values, paths used as resource IDs,
and baseline hash mismatches. Unsupported versions are not silently migrated.
Default snapshots must explicitly contain every required default field.

## Storage and failure handling

The default directory is the platform LocalApplicationData directory followed
by `Parergon/user-templates`. `UserTemplateStoreOptions.DirectoryPath` allows
tests or a host to supply another dedicated directory. Explicitly supplied
directories do not trigger migration of the user's default application data.

On the default repository's first operation, a one-time migration copies saved
templates from the former `WatermarkTools/user-templates` directory. Only
documents that pass `UserTemplateSerializer` validation and have a GUID filename
matching their document ID are copied. Existing target files take precedence and
are never overwritten; the old files and directory remain intact. Template and
language-preference migrations track completion independently. The language
preference is migrated when the default `LocalizationService` is constructed,
and only a valid saved language is copied.

An I/O failure leaves migration incomplete so a later initialization can retry.
Configuration and reading an absent store do not create directories when no
legacy data is available.

Migration I/O or permission failures do not hide templates already stored in
`Parergon`: `LoadAllAsync` returns the migration failure as a
`UserTemplateLoadResult` alongside readable current entries, or returns that
failure alone when the current store does not yet exist. `LoadAsync` can still
read an existing current file and traces the migration failure. Cancellation
continues to propagate. Create, update, rename, and delete require migration to
finish first; this prevents a failed migration retry from restoring a template
the user deleted before completion. No completion marker is written after an
unfinished read or write, and a subsequent operation retries the migration.

Each entry is stored in `<id>.json`; names never determine filesystem paths.
Create does not overwrite an existing entry. Update requires an existing entry,
retains its creation time and original baseline, and advances `updatedAt`.
Rename changes the document name without renaming or moving its file. Delete
addresses only the requested user-template ID.

Writes validate and serialize first, write a unique temporary file in the same
directory, flush it to disk, then atomically move or replace it. A failed commit
leaves the previous document intact. Cancellation is checked before commit;
once the commit succeeds the write reports success. Temporary files are not
catalog entries and are cleaned up after an operation when possible.

`LoadAllAsync` reports individual file errors through `UserTemplateLoadResult`
while continuing to load valid entries. Errors accessing the store itself are
reported to the caller. There is no automatic repair or destructive fallback.

Repository operations are serialized within one repository instance. Updates
can check the expected `updatedAt` under that same gate. This detects stale
sessions and protects concurrent operations through the application's singleton
repository; it is not a cross-process file-locking protocol.

## Editing integration

`UserTemplateService` captures detached snapshots before asynchronous writes and
opens saved documents as isolated `TemplateEditSession` instances.

The MainViewModel exposes `SetActiveUserTemplate`, `SaveActiveTemplateAsAsync`,
and `SaveActiveTemplateAsync` to the template browser. Saving first applies
a valid Content draft. Invalid drafts stay visible and prevent writing. A failed
write leaves the session's saved baseline unchanged.

After an update succeeds, `AcceptPersistedOverrides` accepts exactly the
parameters written, rather than the possibly newer working configuration.
Parameters or drafts edited while saving therefore remain unsaved. Saving a new
entry selects it only when the source is still active and has no newer edits;
it does not interrupt a later selection.

Loaded default snapshots are passed through preview construction, parameter
editing, content application, and both reset paths. Capabilities are resolved
against the same defaults. Installed preset or application-default changes do
not replace saved snapshots. Font and Logo resources still resolve by stable
registry IDs; this format does not embed assets or freeze future renderer code.

## Phase boundary

Phase 2 supplies persistence APIs, dependency injection, and regression tests.
Phase 3 is implemented in [template-browser.md](template-browser.md): it connects
the two-level catalog, save/rename/delete controls, error presentation, and
close-time prompts to these APIs. Save As retains the source preset or user
session's working state without marking it saved, so closing checks dirty source
sessions as well as the selected entry. Phase 4 adds generated thumbnails of
saved configurations without changing the document schema; see
[template thumbnails](template-thumbnails.md).
