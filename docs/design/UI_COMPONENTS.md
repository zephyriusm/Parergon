# UI Components

**Version:** v1
**Status:** Baseline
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

---

# 2. Standard Control Geometry

Three control heights are available:

```text
Control.Small       24px
Control.Standard    28px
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
Radius.Medium = 6px
```

Small embedded visual elements may use:

```text
Radius.Small = 4px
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
Standard Height     28px
Primary Height      32px
Radius              Medium / 6px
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
Clear
Select All
```

Uses neutral Surface / Border treatment rather than Accent-filled presentation.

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
Standard    28 × 28

Icon.Small      14px
Icon.Standard   16px

Radius          Medium / 6px
```

Rules:

* Do not use an icon without a Tooltip when meaning may be ambiguous.
* PointerOver should provide a subtle background response.
* Pressed should use color/background change rather than scale.
* Avoid using IconButton for destructive actions without sufficient context.

---

# 5. TextBox

## Geometry

```text
Height       28px
Radius       Medium / 6px
Padding      Foundation spacing tokens
```

States:

```text
Default
    Surface background
    Border.Default

PointerOver
    Border.Strong

Focused
    Accent.Default border
    Accent.Soft focus indication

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
Height       28px
Radius       Medium / 6px
```

Rules:

* Default, PointerOver, Focused and Disabled states should visually match TextBox.
* Dropdown indication should remain low-weight.
* Popup elevation is allowed because the dropdown is a floating surface.
* Popup geometry may use `Radius.Large`.

---

# 7. NumericUpDown

NumericUpDown follows standard input geometry:

```text
Height       28px
Radius       Medium / 6px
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

Detailed track and thumb geometry may be refined after implementation testing.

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
Motion.Slow = 160ms
```

Allowed motion:

* background transition;
* thumb translation.

Do not use bounce or spring-like motion.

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
│   ├── Chevron
│   └── Section Title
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
* Section itself is not a Card.
* Radius is `None`.
* No independent Surface background is required by default.
* Section hierarchy is established through typography, spacing and Divider.
* Equivalent sections must look identical regardless of template.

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
Motion.Slow / 160ms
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
* Scrolls with Inspector.
* Does not permanently reserve visible Inspector height.
* May be outside the visible Inspector viewport.
* Missing values should not create meaningless empty rows.

Metadata may use an independent visual grouping because its semantic role differs from editable Inspector Sections.

If a Surface container is used:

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
Thumbnail Radius     Small / 4px
```

Exact thumbnail dimensions are determined with the Filmstrip layout.

---

# 16. ImportItem

## Role

Primary entry point for adding images to the collection.

ImportItem is located at the beginning of the Filmstrip.

It is visually larger and more identifiable than ordinary Filmstrip items.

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

Detailed dimensions are determined with the Filmstrip layout.

---

# 17. Collection Commands

Current collection commands:

```text
Select All / Deselect All
Clear Selected
```

These use standard Button or lightweight command presentation.

## Select All / Deselect All

One contextual command automatically changes its displayed action based on current selection state.

It must not display separate permanent:

```text
Select All
Deselect All
```

controls simultaneously.

## Clear Selected

Acts only on selected collection items.

Its visual treatment should indicate a normal collection action rather than source-file deletion.

---

# 18. BottomBar

## Role

Provide a compact persistent area for:

```text
Status / Progress
Export Summary
Export Action
```

Conceptual structure:

```text
┌────────────────────────────────────────────────────────┐
│ Status / Progress       Export Summary       [Export] │
└────────────────────────────────────────────────────────┘
```

Rules:

* Compact Desktop density.
* No Card container.
* Spans the application width.
* Uses Divider/background hierarchy.
* Status remains left aligned.
* Export context remains right aligned.
* Export is the dominant interactive element.

Exact BottomBar height is derived during layout implementation using Foundation density tokens.

---

# 19. Status / Progress

Status is primarily textual.

Examples:

```text
Ready
12 images · 3 selected
Rendering preview…
Exporting · 7 / 20
```

Rules:

* Normal status uses secondary text emphasis.
* Do not wrap ordinary status text in a Chip.
* Progress may temporarily replace normal status.
* Error/Warning may use semantic status colors.
* Avoid unnecessary notification animation.

---

# 20. ExportSummary

ExportSummary is informational rather than a collection of independent controls.

Preferred structure:

```text
Quality 95 · 8-bit (Default)
```

or:

```text
16-bit (Follow Source)
```

Rules:

* Use readable text grouping.
* Do not create separate Chips for each property.
* JPEG quality appears only for JPEG output.
* PNG does not show an empty or unavailable quality field.
* Bit depth and active policy should be understandable at a glance.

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

Exporting state must remain representable without changing the fundamental BottomBar layout.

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

# 23. v1 Component Set

The v1 shared component baseline contains:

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

This document is the **UI Components v1 baseline**.
