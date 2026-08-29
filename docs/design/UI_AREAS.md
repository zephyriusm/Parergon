# UI Areas

**Version:** v1
**Status:** Baseline
**Scope:** Application-level UI area responsibilities and layout relationships.

> `UI_FOUNDATION.md` defines how the application looks.
> This document defines where major UI areas exist, what they are responsible for, and their relationships.
>
> Component geometry and detailed interaction states are outside the scope of this document and should be defined separately when required.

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
│ Image Collection                                        │
│                                      Select All   Clear │
│ [ Import ] [img] [img] [img] [img] [img] ...           │
├─────────────────────────────────────────────────────────┤
│ Status / Progress       Export Summary          Export  │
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
│   ├── Collection Commands
│   └── Filmstrip
│
└── Bottom Bar
    ├── Status / Progress
    └── Export Summary / Export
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

---

# 3. Template Browser

## 3.1 Role

The Template Browser is responsible only for:

* Product identity.
* Template discovery.
* Template selection.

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

Inspector Sections use:

* Flat layout.
* Typography.
* Spacing.
* Dividers.

They should not normally use independent Card-style containers.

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
├── Collection Commands
│
└── Filmstrip
    ├── Import
    └── Thumbnails
```

This area is responsible for collection-level operations rather than image editing.

---

# 9. Collection Commands

Collection-level commands are positioned with the Filmstrip rather than in a global Toolbar.

v1 provides:

```text
Select All / Deselect All
Clear Selected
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

## Clear

Clear removes only currently selected items from the application image collection.

It does not imply deletion of the source files.

Collection commands belong visually and semantically to the Filmstrip area.

---

# 10. Filmstrip

## 10.1 Role

The Filmstrip provides rapid image collection browsing and selection.

It is not intended to become a full file manager or Metadata viewer.

---

## 10.2 Structure

The Filmstrip begins with a prominent Import entry followed by image thumbnails:

```text
[       ] [img] [img] [img] [img] [img] ...
[Import ]
[       ]
```

The Import entry is intentionally larger and more visually identifiable than ordinary collection commands because importing images is the entry point into the image workflow.

After import, thumbnails form the primary Filmstrip content.

---

## 10.3 Filmstrip Principles

* Thumbnail-first.
* Compact.
* Horizontal collection flow.
* Support horizontal scrolling when required.
* Selection state must be clearly identifiable.
* Loading and failure states must be representable.
* Detailed Metadata does not belong in the Filmstrip.
* Template configuration does not belong in the Filmstrip.

The selected image drives both:

```text
Filmstrip Selection
        │
        ├──→ Preview
        │
        └──→ Inspector Metadata
```

---

# 11. Bottom Bar

## 11.1 Role

The Bottom Bar combines application status information and export context into one compact horizontal area.

It replaces the need for a dedicated Toolbar and a separate Status Bar.

Structure:

```text
┌────────────────────────────────────────────────────────┐
│ Status / Progress       Export Summary        [Export] │
└────────────────────────────────────────────────────────┘
```

The Bottom Bar spans the application width.

---

# 12. Status / Progress

The left side of the Bottom Bar communicates current application state.

Possible information includes:

```text
Ready
12 images · 3 selected
Rendering preview…
Exporting · 7 / 20
```

Status information should remain concise.

Progress information may temporarily replace or extend normal status information during long-running operations.

Normal state changes should not produce intrusive notifications.

---

# 13. Export Summary

The right side of the Bottom Bar communicates the effective export configuration immediately before the Export action.

Conceptually:

```text
Status / Progress        Export Configuration       Export
```

Example:

```text
12 images · 3 selected    Quality 95 · 8-bit        [Export]
```

Export configuration is primarily informational rather than a collection of independent controls.

It should be presented as a readable summary.

---

## 13.1 JPEG

For JPEG output, display JPEG quality:

```text
Quality 95
```

Example:

```text
Ready · 4 selected        Quality 95 · 8-bit (Default)    [Export]
```

---

## 13.2 PNG

PNG has no JPEG quality value.

The quality item is omitted entirely rather than displayed as unavailable.

Example:

```text
Ready · 4 selected                   8-bit (Default)       [Export]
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

Status / Progress
→ Understand current application state

Export Summary
→ Understand effective output configuration

Export
→ Execute output
```

Avoid duplicating the same responsibility across multiple areas unless a specific workflow requirement justifies it.

---

# 16. Layout Authority

This document defines logical area relationships, not final pixel geometry.

It intentionally does not define:

* Template Browser width.
* Inspector width.
* Filmstrip height.
* Thumbnail dimensions.
* Import entry dimensions.
* Inspector Section height.
* Bottom Bar height.
* Exact margins or padding.

Those values must follow `UI_FOUNDATION.md` and should be determined when the corresponding area/component is formally designed.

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

# 17. v1 Baseline

The v1 area architecture is therefore:

```text
Application
│
├── Editing Workspace
│   │
│   ├── Template Browser
│   │   ├── Product Identity
│   │   └── Template Collection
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
│   ├── Collection Commands
│   │   ├── Select All / Deselect All
│   │   └── Clear Selected
│   │
│   └── Filmstrip
│       ├── Import
│       └── Image Thumbnails
│
└── Bottom Bar
    │
    ├── Status / Progress
    │
    └── Export
        ├── Export Summary
        │   ├── JPEG Quality (JPEG only)
        │   └── Bit Depth / Policy
        │
        └── Export Action
```

This structure is the **UI Areas v1 baseline** for subsequent UI design and implementation work.
