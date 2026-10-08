# Template browser — phase 3

## Scope and ownership

Phase 3 connects the [editing sessions](template-edit-sessions.md) and
[user-template storage](user-template-storage.md) to the desktop UI.
`TemplateBrowserViewModel` owns the catalog, selection commands, operation
feedback, and confirmation dialogs. `MainViewModel` continues to own editing
sessions and the existing Inspector/preview pipeline. `UserTemplateService`
and the repository own persisted documents.

`TemplateBrowserView` replaces the hardcoded preset cards with bound groups.
The current-template name, unsaved state, save actions, and restore action are
shown at the bottom of the browser. Users can apply a preset, adjust the existing
Inspector controls, and export without creating a user template.

## Catalog and initialization

The catalog has exactly two levels: a preset group and its saved user entries.
Every user entry retains its original `presetId`; saving a child as another
entry creates a sibling, never a grandchild. Presets are not overwritten by
editing or saving.

`MainWindow.Opened` calls `TemplateBrowserViewModel.InitializeAsync`. The default
preset root is `templates` below the application directory; the constructor
accepts a separate root for hosts and tests. Initialization loads each immediate
preset directory's `template.json` and capabilities, then reads user documents
through `UserTemplateService`. Preset groups use application-level display order
values, with smaller values listed first:

| Preset | ID | Display order |
| --- | --- | --- |
| Classic Camera | `classic-camera` | 1000 |
| Impression Frame | `impression-frame` | 2000 |
| Blurry Frame | `bury-frame` | 3000 |
| Card Frame | `card-frame` | 4000 |
| Overlay Frame | `overlay-frame` | 5000 |
| Minimal | `minimal` | 6000 |

The interval of 1000 leaves room for new presets; for example, 1500 inserts a
preset between Classic Camera and Impression Frame without renumbering existing
presets. Unregistered presets follow all registered presets. Equal order values
use preset ID with `StringComparer.Ordinal` as a deterministic fallback. These
values do not change the template JSON format or the existing parent/child
grouping and child order.

Malformed presets, duplicate preset IDs, individual damaged user files, and
directory-access errors are reported in the browser while available entries
remain usable. If an installed preset is missing, its valid saved children
remain accessible under a named group using their captured snapshots. There is
no recursive child structure or automatic repair of files.

Initialization selects the first available preset if no template is already
active, making Classic Camera the default when all built-in presets are available,
and falls back to a saved entry when only user templates are available.
Selecting that fallback also expands its group. Successful initialization is
performed once per browser instance. A canceled initialization can be retried;
the browser is not a filesystem watcher or an automatic catalog refresh service.

## Interaction

| Action | Behavior |
| --- | --- |
| Click a preset card | Apply/resume its session immediately without expanding its children |
| Click the versions arrow | Expand/collapse that group without changing the active template |
| Click a saved child | Apply/resume that child's independent editing session |
| Adjust Inspector parameters | Update the existing preview and current working configuration |
| Save a preset as a child | Ask for a name, persist a new entry, expand its group, and select it |
| Save an edited child | Update that child's document and saved baseline |
| Save a child as another entry | Create a sibling under the original preset |
| Rename a child | Change its display name and persisted version while retaining working edits |
| Delete a child | Ask for confirmation, then remove its file, catalog entry, and cached session |
| Restore saved settings | Restore the current session's saved parameters and discard its Content draft |

The versions arrow appears only when a group has saved children. Selection and
dirty indicators are tracked by entry ID, independently of the underlying preset
definition. Preset labels follow the selected application language; user names
and custom content remain literal user data.

The Inspector presents only controls supported by the active template. Its
Position dropdown lists only the positions allowed by that template's resolved
capability; templates without a position capability do not show it. Content
changes auto-commit after a short typing pause, while invalid drafts remain
available for correction. Watermark, Content, and Output each have a header
Reset action for their respective settings.

After importing images, the first imported or refreshed image becomes the
current preview automatically. The preview's empty-state Import button is
available only while the image collection is empty; the Filmstrip Import item
remains available for adding more images.

Names are trimmed and must contain 1–80 characters without control characters.
They do not determine file paths. Rename uses the document version shown by the
browser, updates an already cached session's name and timestamp, and does not
apply or discard its Content draft. A subsequent save uses the new name and
version.

After deleting the active child, the browser selects its parent preset. If that
preset is unavailable, it selects another available preset or saved entry.
Deleting an inactive child leaves the current selection unchanged. Empty groups
with no installed preset are removed. Canceling deletion keeps the saved file,
selection, cached parameters, and draft intact.

## Save, dirty state, and failures

Saving first applies a valid Content draft. Invalid content prevents writing and
remains available for correction. Storage succeeds before a session's saved
baseline is advanced. A failed save leaves the previously saved document and
baseline intact, and the working configuration remains available.

Save As preserves the original preset or user session rather than resetting it
or marking it saved. Its working configuration remains available when the user
returns to that source entry. A valid Content draft is applied as part of saving;
newer edits or drafts made while writing remain in the source session. The new
entry is selected only if the source is still active and has no newer edits.
Consequently, saving a new child can leave its source session dirty even though
the newly selected child is clean.

Saving an existing child accepts exactly the configuration written to disk.
Newer edits made during an asynchronous save are not incorrectly marked saved.
The browser updates the entry's document after save or rename so later actions
use the new persisted version.

Browser selection and template-management commands are disabled while an
operation or dialog is active. Ordinary saves can finish while the Inspector
continues editing; the session rules above preserve those later edits. Operation
errors are shown in the browser or active dialog. Failed dialog operations keep
the dialog open so the user can correct the input, retry, or cancel. Cancellation
does not advance a saved baseline before a successful atomic commit.

## Closing and keyboard behavior

Closing checks every cached session, including inactive presets and children.
If all are clean, the window closes directly. Otherwise, the dialog lists all
dirty template names and offers continuing to edit or discarding unsaved changes
and exiting. This includes a dirty source session retained after Save As.
Continuing to edit preserves selection, parameters, and Content drafts. Exiting
does not delete saved template files; in-memory drafts end with the process.

An operation in progress blocks closing until it finishes. An open template
dialog must be handled before the window can close. `RequestClose` coordinates
the decision, and `CloseConfirmed` allows the window to complete a confirmed exit
without asking again.

The modal layer disables the underlying UI and keeps Tab navigation inside the
dialog. Naming dialogs focus and select the name field and allow Enter to submit.
Delete and discard-on-exit dialogs initially focus the cancel/continue action;
their destructive confirmation is not the default Enter action. Escape cancels
when no operation is running. On dismissal, focus returns to the prior control
when available, with a focusable-control fallback. Long dialog content scrolls
while the action buttons remain visible.

## Phase boundary and tests

Phase 3 implements the catalog, direct preset selection, independent expansion,
save/save-as/rename/delete controls, restore, error feedback, localization, and
close-time confirmation. `TemplateBrowserTests` covers these state transitions
using temporary preset and user-template directories, including isolated load
errors and failed writes. Persistence and session tests cover the underlying
storage and editing contracts separately.

Phase 4 replaces the static illustrations with real preset and child thumbnails
against a shared sample. See [template thumbnails](template-thumbnails.md) for
saved-state rendering, cache ownership, visibility, refresh, and retry behavior.
