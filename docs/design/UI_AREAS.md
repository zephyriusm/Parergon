# UI Areas

**Version:** v2
**Status:** Approved baseline
**Scope:** Application-level UI area responsibilities and layout relationships.

> `UI_FOUNDATION.md` defines how the application looks.
> This document defines where major UI areas exist, what they are responsible for, and their relationships.
>
> Shared tokens belong to `UI_FOUNDATION.md`; detailed component states belong to `UI_COMPONENTS.md`.
> This document also defines the approved application layout dimensions.

---

# 1. Application Structure

The application is divided into three primary horizontal layers:

```text
┌──────────────┬────────────────────────────┬──────────────┐
│ Logo + Name  │                            │              │
├──────────────┤                            │              │
│              │                            │              │
│   Template   │     Preview Workspace      │  Inspector   │
│   Browser    │                            │              │
│              │                            │              │
│              │                            │              │
├──────────────┴────────────────────────────┴──────────────┤
│ [ Import ] [img] [img] [img] [img] [img] ...              │
├─────────────────────────────────────────────────────────┤
│ Count  Select All  Remove Selected     Summary   Export  │
└─────────────────────────────────────────────────────────┘
```

Logical hierarchy:

```text
Application
│
├── Editing Workspace
│   ├── Template Browser
│   ├── Preview Workspace
│   └── Inspector
│
├── Image Collection
│   └── Filmstrip
│
└── Bottom Bar
    ├── Collection Count / Collection Commands
    └── Export Summary or Progress / Export or Cancel
```

The Preview Workspace is the primary visual area.

The surrounding areas support the workflow without competing with the image for visual attention.

---

# 2. Editing Workspace

The Editing Workspace occupies the primary application area.

It contains:

```text
Template Browser | Preview Workspace | Inspector
```

Responsibilities follow the workflow:

```text
Template Browser
       ↓
Choose presentation

Preview Workspace
       ↓
Observe result

Inspector
       ↓
Adjust presentation
```

The three areas have distinct responsibilities and should not duplicate each other's functionality.

The Template Browser is 232px wide and the Inspector is 350px wide. The Preview
Workspace receives the remaining width and height. The template list and
Inspector content scroll independently when needed.

---

# 3. Template Browser

## 3.1 Role

The Template Browser is responsible only for:

* Product identity.
* Template discovery.
* Template selection.
* Current-template save and restore actions.

It is not a general-purpose navigation sidebar.

Application settings, image operations, export controls, and template parameter editing should not be placed here.

---

## 3.2 Product Identity

The upper area displays:

```text
[ Logo ] Product Name
```

Current placeholder:

```text
Watermark Tools
```

The product name is not part of the UI design contract and may change later.

The layout should therefore support a normal single-line product name without depending on the current placeholder length.

---

## 3.3 Template Collection

Below the product identity is the template collection.

Its responsibility is:

```text
Browse Template
      ↓
Select Template
      ↓
Update Preview + Inspector
```

Template items should emphasize visual identification and selection rather than detailed configuration.

Template parameters belong to the Inspector.

Current-template actions remain beneath the scrolling template list. Save as
child template uses a Secondary button so that Export remains the primary action.

---

# 4. Preview Workspace

## 4.1 Role

The Preview Workspace displays the currently selected image and the rendered result of the active template.

It is the primary visual content of the application.

---

## 4.2 Priority

Visual priority:

```text
Preview Workspace
        ↓
Inspector / Template Browser
        ↓
Image Collection
        ↓
Bottom Bar
```

The Preview should receive the majority of flexible workspace space.

---

## 4.3 Principles

* Image content has the highest visual priority.
* Avoid unnecessary decoration around the image.
* Do not use the Preview as a container for unrelated application commands.
* UI elements should not occupy Preview space unless directly related to viewing or manipulating the preview.
* Preview background should remain visually distinct from tool surfaces.
* Zoom / Pan are direct interactions and must prioritize immediate response over decorative motion.

The former dedicated top Toolbar is not required.

Global image collection and export commands are placed in their corresponding functional areas instead.

When the first images are imported, the first added or refreshed image becomes
the current image and starts rendering in the Preview. The empty-state Import
button is available only while the collection is empty. Further images can be
added from the fixed Filmstrip Import item.

---

# 5. Inspector

## 5.1 Role

The Inspector provides contextual controls for the active template and auxiliary information about the selected image.

Its logical content is:

```text
Inspector
│
└── Scrollable Content
    │
    ├── Template Controls
    │   ├── InspectorSection
    │   ├── InspectorSection
    │   └── ...
    │
    └── Metadata
        └── Always Last
```

The Inspector is vertically scrollable.

---

# 6. Template Controls

## 6.1 Responsibility Boundary

Templates determine:

* Which editing components are available.
* Which components are enabled.
* Component configuration and initial values where applicable.

The Design System determines:

* Component appearance.
* Typography.
* Spacing.
* Density.
* Interaction states.
* Collapsible behavior.

Therefore:

> **Template determines what exists.
> Design System determines how it looks and behaves visually.**

Individual templates must not introduce independent visual styles for equivalent Inspector controls.

The Watermark Position editor is a standard dropdown. Its options come from
the active template's resolved `infoBar.position` or `overlay.position`
capability; unsupported positions are omitted, and the control is hidden when
the template exposes neither capability. Selection reflects the effective
position and changes the preview immediately.

When both logo slots are available, arrange their pickers and the editable
logo delimiter on one line in this order: Logo 1, Delimiter, Logo 2. The
delimiter is specific to the logo pair, separate from Content's text-item
delimiter.

Watermark, Content, and Output expose section-level Reset actions in their
headers. Content edits update the preview after a short typing pause, so the
Content footer does not contain Apply or Cancel actions.
Watermark Reset clears the current watermark overrides; Content Reset affects
only Content overrides; Output Reset clears the destination and restores Auto
format and the default JPEG quality.

---

## 6.2 Inspector Sections

Template editing components are organized into collapsible `InspectorSection` units.

Every Inspector Section must support:

```text
Expanded
Collapsed
```

Conceptual structure:

```text
▼ BORDER

   Width
   [ Control ]

   Color
   [ Control ]

────────────────────────

▶ INFO BAR

────────────────────────

▼ LOGO

   Scale
   [ Control ]
```

Top-level Watermark, Content, and Output sections share Image Data's Surface
container, 1 px border, 8 px radius, and 12 px inner padding. Their titles
align left, and header summaries align right before Reset and the chevron.

Nested Inspector groups use:

* Flat layout.
* Typography.
* Spacing.
* Dividers.

Nested groups do not use additional Card-style containers.

Collapsibility is part of the standard Inspector component model rather than a template-specific behavior.

---

# 7. Metadata

## 7.1 Role

Metadata provides auxiliary read-only information about the currently selected image.

Possible information includes:

* Camera.
* Lens.
* Focal length.
* Aperture.
* Shutter speed.
* ISO.
* Capture time.
* Image dimensions.
* Bit depth.
* Color profile.

Exact fields are not defined by this document.

---

## 7.2 Position

Metadata is always the final item in the Inspector content flow:

```text
Inspector
│
├── Template Control
├── Template Control
├── Template Control
├── ...
│
└── Metadata
```

Metadata is **not fixed** to the bottom of the visible Inspector.

It scrolls together with the Inspector content.

As a result, Metadata may not always be visible.

This is acceptable because template editing controls have higher operational priority and watermark templates commonly expose part of the relevant photographic metadata directly in the rendered image.

Metadata must not permanently reserve vertical space at the expense of template controls.

---

# 8. Image Collection

## 8.1 Role

The Image Collection area manages the current collection of imported images.

It spans horizontally across the application beneath the Editing Workspace.

It consists of:

```text
Image Collection
│
└── Filmstrip
    ├── Fixed Import
    └── Horizontally Scrolling Thumbnails
```

This 128px-high area contains one row of import/thumbnail items. It has no title
or separate command row. Collection counts and commands are placed in the
BottomBar directly below it.

---

# 9. Collection Commands

Collection-level commands are positioned in the BottomBar left group, after
collection and selection counts. Their semantic responsibility remains the image
collection; they do not occupy Filmstrip space.

v2 provides:

```text
Select All / Deselect All
Remove Selected
```

## Select All

The command automatically switches between:

```text
Select All
↕
Deselect All
```

according to the current selection state.

It is a single contextual command rather than two permanent commands.

## Remove Selected

Remove Selected removes only currently selected items from the application image collection.

It does not imply deletion of the source files.

Disable commands when there is no applicable collection or selection. Keep the
existing image selection and double-click behavior.

---

# 10. Filmstrip

## 10.1 Role

The Filmstrip provides rapid image collection browsing and selection.

It is not intended to become a full file manager or Metadata viewer.

---

## 10.2 Structure

The Filmstrip begins with a fixed Import entry followed by a separate,
horizontally scrolling thumbnail viewport:

```text
[ Import ] | [img] [img] [img] [img] [img] ...
   Fixed   |          Horizontal scroll
```

Import and image items share a 136 × 104 outer frame. Import remains visible
when the collection scrolls. Image frames contain the thumbnail and filename.

After import, thumbnails form the primary Filmstrip content.

---

## 10.3 Filmstrip Principles

* Thumbnail-first.
* Compact.
* Horizontal collection flow.
* Support horizontal scrolling when required.
* Reserve scrollbar space within the 128px Filmstrip height; do not clip or
  obscure the 104px-high items.
* Selection state must be clearly identifiable.
* Loading and failure states must be representable.
* Detailed Metadata does not belong in the Filmstrip.
* Template configuration does not belong in the Filmstrip.

The current image drives both:

```text
Current Image
        │
        ├──→ Preview
        │
        └──→ Inspector Metadata
```

The selected collection determines batch removal/export and the selected count.
Importing a batch or clicking a thumbnail sets the current preview image.
Multi-selection changes do not clear the preview. Double-clicking a thumbnail
also ensures that image is selected for the batch.

---

# 11. Bottom Bar

## 11.1 Role

The Bottom Bar combines collection context/actions and export context/actions
into one persistent, 48px-high horizontal area.

It replaces the need for a dedicated Toolbar and a separate Status Bar.

Structure:

```text
┌─────────────────────────────────────────────────────────────────────────┐
│ Count  [Select All] [Remove Selected]           Summary       [Export] │
└─────────────────────────────────────────────────────────────────────────┘
```

The Bottom Bar spans the application width.

Count and collection commands stay left aligned. Export context and Export or
Cancel stay right aligned, with flexible space between the groups. It never
gains an additional row during export or when the window is narrowed.

---

# 12. Status / Progress

The left side of the Bottom Bar persistently communicates collection and
selection counts, including when importing, previewing, or exporting.

Possible information includes:

```text
0 images · 0 selected
12 images · 3 selected
```

Status information should remain concise.

Export progress and completed/total counts replace the right Export Summary.
Cancel replaces Export in place. A brief completion/failure result may use the
same right summary area. These states never replace the left collection count.

Normal state changes should not produce intrusive notifications.

---

# 13. Export Summary

The right side of the Bottom Bar communicates the output destination and the
effective export configuration immediately before the Export action. Show a
choose-output-folder prompt when no destination is configured.

Conceptually:

```text
Collection Context / Commands        Output Summary       Export
```

Example:

```text
12 images · 3 selected  [Commands]    Folder · JPEG · Quality 95 · 8-bit   [Export]
```

Export configuration is primarily informational rather than a collection of independent controls.

It should be presented as a readable summary.

Give the output destination priority. At narrow widths, truncate secondary
configuration and long paths with ellipsis; expose the complete destination and
configuration in a Tooltip. Collection count, collection commands, and the
Export/Cancel action remain visible. Detailed settings stay in the Inspector.

---

## 13.1 JPEG

For JPEG output, display JPEG quality:

```text
Quality 95
```

Example:

```text
Folder · JPEG · Quality 95 · 8-bit (Default)    [Export]
```

---

## 13.2 PNG

PNG has no JPEG quality value.

The quality item is omitted entirely rather than displayed as unavailable.

Example:

```text
Folder · PNG · 8-bit (Default)    [Export]
```

---

## 13.3 Bit Depth

The effective output bit depth and policy are displayed when relevant.

Examples:

```text
8-bit (Default)

16-bit (Follow Source)
```

The summary should communicate the effective output behavior without requiring the user to open another panel before export.

---

# 14. Export

Export is the primary action in the Bottom Bar.

It appears after the Export Summary:

```text
Quality 95 · 8-bit (Default)    [ Export ]
```

The Export button remains visually distinguishable from the informational summary preceding it.

Detailed Export button states and interaction behavior belong to the component specification rather than this document.

During export, progress occupies the same summary region and Cancel occupies
the same action position. Preserve stable geometry when cancellation is pending.

---

# 15. Area Responsibility Boundaries

The following responsibility boundaries should remain stable:

```text
Template Browser
→ Choose template

Preview Workspace
→ Observe rendered result

Inspector
→ Configure active template

Metadata
→ Inspect selected image information

Filmstrip
→ Browse / select image collection

Collection Commands
→ Operate on image collection

Collection Count
→ Understand collection and selection size

Export Progress / Result
→ Understand the active or completed export

Export Summary
→ Understand effective output configuration

Export
→ Execute output
```

Avoid duplicating the same responsibility across multiple areas unless a specific workflow requirement justifies it.

---

# 16. Layout Authority

This document defines logical area relationships and the approved v2 layout
dimensions, in Avalonia logical pixels:

| Element | Dimension |
|---|---:|
| Reference window | 1280 × 780 |
| Minimum window | 980 × 620 |
| Template Browser | 232 wide |
| Preview Workspace | Remaining width and height |
| Inspector | 350 wide |
| Filmstrip | 128 high, including scrollbar space |
| Import / Filmstrip item | 136 × 104 |
| BottomBar | 48 high |

Use shared resources for these values. Spacing, typography, and control heights
follow `UI_FOUNDATION.md`; component geometry follows `UI_COMPONENTS.md`.

At minimum window size, preserve one Filmstrip row and one BottomBar row. The
workspace content scrolls internally; export summary text yields space before
counts or action buttons. Verify Chinese/English labels, long output paths,
empty/multi-selection states, export progress, and high DPI before acceptance.

The application-level hierarchy for UI decisions is:

```text
UI_FOUNDATION.md
        ↓
UI_AREAS.md
        ↓
UI_COMPONENTS.md
        ↓
Colors.axaml
Typography.axaml
Controls.axaml
        ↓
View-specific AXAML
```

If an implementation conflicts with an established higher-level UI specification, the conflict should be identified explicitly rather than silently introducing a new local design rule.

---

# 17. v2 Baseline

The v2 area architecture is therefore:

```text
Application
│
├── Editing Workspace
│   │
│   ├── Template Browser
│   │   ├── Product Identity
│   │   ├── Template Collection
│   │   └── Current Template Actions
│   │
│   ├── Preview Workspace
│   │
│   └── Inspector
│       └── Scrollable Content
│           ├── Template Controls
│           │   └── Collapsible InspectorSections
│           │
│           └── Metadata
│               └── Always Last
│
├── Image Collection
│   │
│   └── Filmstrip
│       ├── Fixed Import
│       └── Horizontally Scrolling Image Thumbnails
│
└── Bottom Bar
    │
    ├── Collection Context
    │   ├── Collection / Selection Count
    │   ├── Select All / Deselect All
    │   └── Remove Selected
    │
    └── Export
        ├── Export Summary or Progress / Result
        │   ├── Output Destination
        │   └── Format / JPEG Quality / Bit Depth / Policy
        │
        └── Export or Cancel Action
```

This structure is the **UI Areas v2 baseline** for implementation and acceptance.
