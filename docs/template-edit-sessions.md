# Template editing sessions — phase 1

## Scope

Phase 1 introduces in-memory editing sessions. It does not create user-template
files or change the template browser. Existing preset selection continues to
use the same editor and rendering pipeline.

`MainViewModel.SetActiveTemplateEntry` identifies a catalog entry independently
of its underlying `WatermarkTemplate.Id`. Several entries may share one preset
definition while keeping independent parameters and Content Inspector drafts.
The existing `SetActiveTemplate` overloads use the preset ID as the entry ID.
Re-selecting an entry resumes its original session; it does not reload or replace
that session's saved baseline. Changing an entry's preset identity is rejected.

## State ownership

`TemplateEditSession` owns defensive copies of:

- `SavedOverrides`: the last accepted configuration; initially supplied by the
  caller, or empty for a preset.
- `WorkingOverrides`: the complete current override configuration relative to
  the original definition, not an additional patch over `SavedOverrides`.
- `ContentEditorState`: unapplied content input, selected target, editor state,
  and validation errors. Its `Draft` is present only while content is dirty.

The base definition follows the existing read-only loaded-template convention;
callers must not mutate it or its collections. Capabilities are copied,
including mutable default text content. Persistent template, capability, and
program-default snapshots belong to phase 2.

`MainViewModel` retains the current validated overrides, effective template, and
preview revision together. The active session is synchronized after committed
edits and before switching entries. Draft restore does not validate or apply
content and therefore cannot change the rendered configuration.

## Dirty and restore semantics

`HasUnsavedTemplateChanges` compares working parameters with the saved baseline
and includes unapplied content drafts. Saved nonempty overrides are initially
clean. Entry collections are compared by stable identity; text segment order,
explicit values, inherited values, separators, and automatic Logo sources keep
their configuration semantics. Empty override containers do not cause dirtiness.

`RestoreSavedTemplateCommand` restores the entry's saved parameters and discards
its unapplied content draft, while preserving the selected content target and
text-style editor state. The existing `ResetWatermarkCommand` still restores the
original preset defaults. For a user entry, that reset may itself be an unsaved
change relative to the entry's saved configuration.

A rejected template selection leaves the previous active entry and draft
intact. A load-failure display temporarily clears the active entry but keeps its
session available for later selection.

## Next-stage integration

`AcceptSavedOverrides()` changes only a session's in-memory baseline and rejects
unapplied content. The future save workflow must first validate/apply content,
persist the candidate successfully, and only then advance the saved baseline.
No disk save, close-time draft persistence, or new save/reset UI is implemented
in this phase. Sessions end with the process.

Phase 2 is implemented in [user-template-storage.md](user-template-storage.md).
Sessions now also carry a defaults snapshot and the last persisted timestamp.
`AcceptPersistedOverrides` advances the saved baseline after a successful write
without overwriting newer working edits. The phase 1 in-memory API remains
available. Phase 3 is implemented in [template-browser.md](template-browser.md).
It binds the browser to entry IDs and exposes the new state and commands.
Save As preserves the source preset or user session's working state without
marking it saved; close-time confirmation includes every dirty cached session,
including inactive entries. The renderer receives the original definition,
working overrides, and the matching captured defaults.
