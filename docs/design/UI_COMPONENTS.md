# UI Components

**Version:** v2
**Status:** Approved baseline
**Scope:** Shared UI component geometry, visual states, and interaction conventions.

> `UI_FOUNDATION.md` defines global visual tokens.
> `UI_AREAS.md` defines application area responsibilities.
> This document defines how reusable UI components should look and behave.
>
> Component implementations must reuse Foundation tokens rather than introducing local colors, spacing values, radii, control heights, font sizes, or motion durations.

---

# 1. General Component Rules

All interactive components must support the states applicable to them:

```text
Default
PointerOver
Pressed
Focused
Disabled
Selected
```

Additional states such as:

```text
Loading
Error
Expanded
Collapsed
```

are defined only where semantically required.

General rules:

* Use semantic color resources.
* Use Foundation spacing tokens.
* Use Foundation radius tokens.
* Use Compact Desktop density.
* Do not introduce decorative shadows for normal controls.
* Do not use scale, ripple, bounce, or decorative glow interactions.
* State changes should remain subtle and immediate.
* Equivalent controls must not receive different visual treatments in different application areas.
* Apply shared input styles and typography globally, including dialogs and settings.
* Use shared vector icons rather than text glyphs for interface actions.
* Use Semi.Avalonia's native control templates and state resources. Keep custom
  styling scoped to application layout and specialized editing controls.

---

# 2. Standard Control Geometry

Three semantic height roles use Semi's compact and default sizes:

```text
Control.Small       24px
Control.Standard    32px
Control.Primary     32px
```

Default usage:

```text
Inspector inputs       Standard
Toolbar-like actions   Standard
Inline actions         Small
Primary actions        Primary
```

Standard interactive control radius:

```text
Radius.Control = 6px (SemiBorderRadiusMedium)
```

Native dropdown surfaces and application navigation items may use:

```text
Radius.Medium = 6px (SemiBorderRadiusMedium)
```

---

# 3. Button

## Role

Execute an explicit user action.

Variants:

```text
Primary
Secondary
Ghost
```

## Geometry

```text
Standard Height     32px
Primary Height      32px
Radius              Control / 6px
Horizontal Padding  Spacing.M / 12px
```

## Primary

Used only for the strongest action in the current context.

Typical example:

```text
Export
```

States:

```text
Default
    Accent.Default background
    high-contrast foreground

PointerOver
    Accent.Hover background

Pressed
    Accent.Pressed background

Focused
    Accent border / focus indication

Disabled
    reduced visual emphasis
```

The application should avoid displaying several competing Primary buttons in the same area.

---

## Secondary

Used for normal explicit actions.

Examples:

```text
Remove Selected
Select All
Save as child template
```

Uses Semi's default Light button with neutral foreground and fill. Primary
actions use SolidButton, and Ghost actions use BorderlessButton.

---

## Ghost

Used for lightweight actions where a permanent border or background would create unnecessary visual weight.

---

# 4. IconButton

## Role

Execute a compact action whose icon meaning is sufficiently clear.

Geometry:

```text
Small       24 × 24
Standard    32 × 32

Icon.Small      14px
Icon.Standard   16px

Radius          Control / 6px
```

Rules:

* Do not use an icon without a Tooltip when meaning may be ambiguous.
* PointerOver should provide a subtle background response.
* Pressed should use color/background change rather than scale.
* Avoid using IconButton for destructive actions without sufficient context.
* Supply an accessible name and use a shared vector icon.

---

# 5. TextBox

## Geometry

```text
Height       32px
Radius       Control / 6px
Padding      Foundation spacing tokens
```

States:

```text
Default
    Semi neutral fill
    Border.Default outline

PointerOver
    Semi pointer-over fill and Border.Strong outline

Focused
    Accent.Default border
    Semi focus surface

Disabled
    reduced foreground emphasis
    muted surface

Error
    Status.Error border
```

TextBox geometry must remain consistent inside and outside the Inspector.

---

# 6. ComboBox

Uses the same basic geometry and state language as TextBox.

```text
Height       32px
Radius       Control / 6px
```

Rules:

* Default, PointerOver, Focused and Disabled states should visually match TextBox.
* Dropdown indication should remain low-weight.
* Popup elevation is allowed because the dropdown is a floating surface.
* The native popup uses Semi's medium / 6px radius and elevation.
* Separator dropdowns center their selected text within the entire rectangle,
  including the arrow column. Use a compact 20px arrow column and 24px left / 4px
  right padding to balance it. Narrow selections keep trailing ellipsis and a
  tooltip for the full label.
* The Watermark Position dropdown contains only values allowed by the active
  template capability. Show the current effective position as its selection.

---

# 7. NumericUpDown

NumericUpDown follows standard input geometry:

```text
Height       32px
Radius       Control / 6px
```

Rules:

* Numeric value remains visually dominant.
* Increment/decrement controls should remain compact.
* Do not create a visually separate card around the numeric field.
* Photographic values should use stable numeric presentation where practical.

Examples:

```text
2.0 %
95
+0.33
```

---

# 8. Slider

## Role

Adjust continuous or bounded numeric values.

Typical structure:

```text
Label
Slider                      Value
```

or:

```text
Label
Slider
Numeric Value
```

Rules:

* Slider must use Accent for the active portion.
* Track remains visually subtle.
* Thumb must have clear PointerOver and Focused feedback.
* Dragging should update immediately.
* Do not apply decorative animation during drag.
* Slider motion must not delay value updates.
* Double-click the Inspector value to edit it directly. The input contains
  only the numeric value, without `%` or other units. Enter or focus loss
  commits; Escape cancels. A submitted decimal is truncated toward zero and
  clamped to the Slider's integer range.

Inspector sliders use Semi's 4 px rounded track and 16 px white circular thumb
with a 2 px Accent border. The interaction area is 32 px high.
Show shallow gray tick marks below the track, using about ten intervals
across the parameter range and aligning them to the existing step. Visual
tick frequency is independent of Slider snap frequency, so fine adjustment
remains available. PointerOver and Pressed use the corresponding Accent
state for the filled track; keyboard focus gives the thumb a 2 px Accent
border. Disabled sliders use muted neutral colors. These styles reuse the
Semi Slider template and its interaction behavior.

---

# 9. CheckBox and Toggle

Use CheckBox when selecting an independent option.

Use Toggle only where the semantic meaning is clearly:

```text
On / Off
Enabled / Disabled
```

Toggle transition:

```text
Semi ToggleSwitch transition = 200ms
```

Allowed motion:

* background transition;
* thumb translation.

Do not use bounce or spring-like motion.

Content's Bold and Italic controls are independent 32px rectangular
ToggleButtons. Both may be selected together; Semi supplies their hover,
pressed, checked, and disabled states.

Inspector segmented choices, including Watermark's Background Mode and Output's
format selector, use 1px Border.Strong outlines and 6px corners when unselected.
Hover strengthens the outline; selected/focused choices retain the Accent border
and light selection fill. Adjacent choices must remain individually distinguishable.
Watermark Background Mode reserves a 32px row and insets each 30px button by 2px
horizontally and 1px vertically. The resulting 4px gaps keep rounded outlines
complete even when UniformGrid layout rounding extends the last cell.

---

# 10. ScrollBar

ScrollBars are supporting controls and should have low visual priority.

Rules:

* Compact geometry.
* Neutral default appearance.
* Stronger visibility on PointerOver or active scrolling.
* Do not compete with content.
* No heavy border or shadow.

Inspector and Filmstrip scrolling may use different orientations but must share the same visual language.

---

# 11. Tooltip

Tooltips provide short explanations for compact or icon-only actions.

Rules:

* Short text only.
* Floating Surface.
* `Radius.Large` allowed.
* Subtle shadow allowed.
* Do not use Tooltip as a replacement for persistent essential information.

---

# 12. TemplateItem

## Role

Represent one selectable template inside the Template Browser.

States:

```text
Default
PointerOver
Selected
Disabled / Unavailable
```

Rules:

* Visual identification is primary.
* Template name is secondary.
* Detailed template configuration does not belong inside TemplateItem.
* Selected state uses Accent.Border and Accent.Soft rather than a strong filled Accent block.
* Avoid heavy Card presentation.
* Avoid decorative shadow.

Detailed dimensions are determined when the Template Browser is implemented.

---

# 13. InspectorSection

## Role

Provide a standard collapsible container for one template-editing component group.

Structure:

```text
InspectorSection
│
├── Header
│   ├── Section Title (left)
│   ├── Summary (right, flexible width)
│   ├── Reset
│   └── Chevron
│
└── Content
    └── Controls
```

States:

```text
Expanded
Collapsed
PointerOver Header
Disabled
```

Rules:

* Every template editing section must support collapse.
* Watermark, Content, and Output each use the same Surface container as
  Image Data: a 1 px Border.Default border, Large / 8 px radius, and 12 px
  inner padding around both header and controls.
* Nested editing groups use typography, spacing, and Divider without
  additional cards.
* Equivalent sections must look identical regardless of template.
* Reuse the native Semi Expander within the shared application card. Keep the
  whole header toggle interaction and Semi's chevron behavior.
* Watermark, Content, and Output place their Reset action in the section
  header. Reset affects that section's settings; an unavailable action is
  disabled.
* Section titles are left-aligned and vertically centered. Watermark's
  template name and Output's summary are right-aligned in a flexible column
  before Reset and the collapse control. Long summaries use a trailing
  ellipsis without overlapping either action.
* Content changes auto-commit after a short typing pause. Do not add Apply or
  Cancel buttons to the Content section footer.

Conceptual presentation:

```text
▼ BORDER

   Width
   [ 2.0 % ]

   Color
   [ Control ]

────────────────────────

▶ INFO BAR
```

Do not use:

```text
rounded card
inside another rounded card
```

for standard Inspector hierarchy.

## Collapse Interaction

Chevron:

```text
Collapsed → Expanded
Semi Expander transition / 250ms
```

Content may appear/disappear immediately or with a subtle opacity transition.

Avoid animated layout height unless implementation testing demonstrates clear benefit without layout instability.

---

# 14. Metadata

## Role

Display read-only information about the selected image.

Metadata is always the final item in Inspector content.

Rules:

* Read-only.
* Image Data is always expanded, with no collapse control.
* The title area has a static appearance, without hover highlights or transitions.
* Scrolls with Inspector.
* Does not permanently reserve visible Inspector height.
* May be outside the visible Inspector viewport.
* Missing values should not create meaningless empty rows.

Metadata shares the Surface grouping used by the three top-level editable
Inspector sections.

The filename sits at the far right of the title row, aligned with the data values.
Labels are left-aligned and values are right-aligned inside their existing
columns, with both vertically centered within each row. Long values and
filenames preserve the beginning and use a trailing ellipsis. Values remain
selectable; tooltips and double-click copying expose the complete value.
Multi-line values such as Shooting share one hover and focus background
across their full combined height.

Image Data uses one Surface container around both its title and data rows:

```text
Radius       Large / 8px
Background   Surface
Border       Border.Default
```

Avoid creating separate cards for every Metadata field.

Preferred information hierarchy:

```text
Label             Value
Camera            ...
Lens              ...
ISO               ...
Dimensions        ...
```

---

# 15. FilmstripItem

## Role

Represent one imported image in the Filmstrip.

States:

```text
Default
PointerOver
Selected
Loading
Failed
```

Rules:

* Thumbnail is the primary visual content.
* Selected state must remain immediately identifiable.
* Selected state uses Accent border.
* Background selection treatment should remain subtle.
* No heavy shadow.
* No large-radius Card presentation.

Geometry:

```text
Outer Size           136 × 104
Thumbnail Radius     Small / 4px
```

The outer frame includes the thumbnail and filename. Keep filenames to one line
with ellipsis and expose the full name in a Tooltip. Reserve Filmstrip space for
the horizontal ScrollBar so that the 104px item height is never clipped.

---

# 16. ImportItem

## Role

Primary entry point for adding images to the collection.

ImportItem is fixed at the left of the Filmstrip, outside the horizontally
scrolling thumbnail viewport.

It uses the same 136 × 104 outer frame as FilmstripItem. Its icon and label make
the entry action identifiable without competing with the Export Primary button.

Structure may contain:

```text
Import Icon
Import Label
```

Rules:

* Must clearly communicate that it is an action rather than an image.
* Must remain visually compatible with Filmstrip items.
* Should not appear as an unrelated large Primary Button.
* Uses the standard interaction state language.

ImportItem remains visible when the thumbnail collection scrolls horizontally.
It remains available after images are loaded, when the Preview empty-state
Import button is no longer available.

---

# 17. Collection Commands

Current collection commands:

```text
Select All / Deselect All
Remove Selected
```

These use 32px Secondary buttons in the left group of the 48px BottomBar, after
the persistent collection count. They do not occupy a Filmstrip command row.

## Select All / Deselect All

One contextual command automatically changes its displayed action based on current selection state.

It must not display separate permanent:

```text
Select All
Deselect All
```

controls simultaneously.

## Remove Selected

Acts only on selected collection items.

Its visual treatment should indicate a normal collection action rather than source-file deletion.
The Tooltip must clarify that source files are retained. Disable commands when
they have no applicable collection or selection.

---

# 18. BottomBar

## Role

Provide a compact persistent area for:

```text
Collection Count / Collection Commands
Export Summary
Export Action
```

Conceptual structure:

```text
┌─────────────────────────────────────────────────────────────────────────┐
│ Count  [Select All] [Remove Selected]           Summary       [Export] │
└─────────────────────────────────────────────────────────────────────────┘
```

Rules:

* Compact Desktop density.
* No Card container.
* Spans the application width.
* Uses Divider/background hierarchy.
* Collection count and commands remain left aligned and visible.
* Export context remains right aligned.
* Export is the dominant interactive element.
* Height is 48px; vertically center all controls.
* Keep one row at the 980px minimum window width in both Chinese and English.
* The right summary may shrink and use ellipsis; count and action buttons must
  remain visible. Provide complete export context in a Tooltip.
* Export progress replaces the right summary; Cancel replaces Export in place.

No ordinary state change may add a second row or change the BottomBar height.

---

# 19. Status / Progress

Collection status is primarily textual and persists on the left:

Examples:

```text
12 images · 3 selected
```

Rules:

* Normal status uses secondary text emphasis.
* Do not wrap ordinary status text in a Chip.
* Never replace the left collection count with export or preview progress.
* Show export progress and completed/total counts in the right summary area.
* On completion or failure, the same right summary area may show a concise
  result; preserve access to the effective configuration in a Tooltip.
* Error/Warning may use semantic status colors.
* Avoid unnecessary notification animation.

---

# 20. ExportSummary

ExportSummary is informational rather than a collection of independent controls.

Preferred structure:

```text
Output Folder · JPEG · Quality 95 · 8-bit (Default)
```

or:

```text
Output Folder · PNG · 16-bit (Follow Source)
```

Rules:

* Use readable text grouping.
* Do not create separate Chips for each property.
* JPEG quality appears only for JPEG output.
* PNG does not show an empty or unavailable quality field.
* Bit depth and active policy should be understandable at a glance.
* Give the output destination first priority; prompt for an output folder when
  none is configured.
* Use ellipsis for long paths, with the complete destination and configuration
  in a Tooltip. Detailed editing stays in the Inspector.
* During export, show progress in this same region without changing its layout.

---

# 21. ExportButton

Export is the BottomBar Primary action.

```text
Height    Control.Primary / 32px
Variant   Primary
```

The button is positioned after ExportSummary.

Typical layout:

```text
Quality 95 · 8-bit (Default)    [ Export ]
```

During export, Cancel replaces Export at the same location and control height.
Use a stable minimum width for both labels. Show a neutral Cancel treatment and
disable it when cancellation has already been requested. Collection counts stay
visible while command availability follows the existing export business rules.

---

# 22. Component Authority

Component design authority:

```text
UI_FOUNDATION.md
        ↓
UI_AREAS.md
        ↓
UI_COMPONENTS.md
        ↓
Shared AXAML Styles
        ↓
View-specific AXAML
```

A View must not create an independent visual variant simply because an existing shared component does not perfectly match a local preference.

If a genuinely reusable new requirement appears, update the component specification and shared style instead.

---

# 23. v2 Component Set

The v2 shared component baseline contains:

```text
Generic Controls
├── Button
├── IconButton
├── TextBox
├── ComboBox
├── NumericUpDown
├── Slider
├── CheckBox / Toggle
├── ScrollBar
└── Tooltip

Application Components
├── TemplateItem
├── InspectorSection
├── Metadata
├── FilmstripItem
├── ImportItem
├── Collection Commands
├── BottomBar
├── Status / Progress
├── ExportSummary
└── ExportButton
```

Components not listed here may be added incrementally when an actual UI requirement appears.

Do not pre-design unused component families.

This document is the **UI Components v2 baseline**.
