# Content text toolbar

The Content section has one shared toolbar above its text items:

```text
Font family | Font size | Text color
Bold | Italic | Delimiter
```

The toolbar edits the currently selected Text item or Combination Text leaf.
Clicking an item's header, opening its content picker, or focusing an editor
selects that item. Switching items restores their independent settings.
The previous inline style editors, per-item delimiter controls, and InfoBar
default delimiter controls are no longer displayed.

Font family choices are grouped using the explicit font registry. Bold selects
a real available weight; italic prefers a real italic face in that family.
When none is available among the target's allowed font IDs, italic retains an
allowed upright face and applies a synthetic right oblique of approximately
12 degrees. Its tooltip identifies synthetic styling. Fixed, hidden, or
unavailable fonts remain uneditable. Synthetic bold and system-font lookup
are not used.

The expanded font menu previews the actual bundled face at 20 px, with
EB Garamond at 22 px and Italianno/Tangerine at 26 px so their fine strokes
remain legible. Montserrat and the two Source Han families use small static
Regular 400 subsets derived from the registered files, since the UI loader
otherwise opens their variable-font default Thin/ExtraLight outlines.
The collapsed selector uses the UI font to keep its family
name readable within the compact toolbar. Bold and Italic have independent,
always-visible rectangular surfaces matching the selected content chips;
their selected border and fill reflect each style separately.
Italic uses a centered vector I with top and bottom bars, keeping the symbol
recognizable independently of the current UI font. Its color inherits Semi's
content foreground for selected, pressed, and disabled states.
The color selector reserves at least 72px with 8px horizontal padding, allowing
both Auto and 自动 to retain whitespace around their text and dropdown arrow.
The font family selector takes the remaining flexible width and keeps trailing
ellipsis with a full-name tooltip. The editable font-size selector uses 72px and
a compact 20px arrow column, returning the extra width to the font-family field.

UI text is centered within its existing layout area, including editable
values and menu entries. Windows, popup roots, and UI text controls share grayscale
antialiasing, strong outline hinting, baseline alignment, and antialiased vector
geometry. Watermark font-menu previews retain light hinting for fine strokes.
Native per-monitor DPI scaling is retained; these settings improve rendering
without changing the display resolution or the layout scale.

Changing families preserves italic through native or synthetic styling and
preserves bold where a real weight is available. Style switches prefer weight
700 for bold and 400 for regular, choosing the closest available weight in
the requested category. The selected font ID and the additional `italic`
flag are submitted together to the existing typography.font capability.
Text items and Combination leaves save the optional flag independently;
size, color, content, and delimiter edits preserve it. Returning to the
template default removes the sparse flag, and Watermark reset clears it.
Older templates and snapshots omit the flag and retain their original style.

Measurement and rasterization apply the same outline shear before generating
ink bounds. Grid layout reserves slanted overhangs and offsets the pen without
changing shaped advances. Source-size layouts use their existing ink-based
alignment. Preview and export receive the same final `syntheticItalic` flag.

The bundled EB Garamond and Montserrat families include upright and italic
variable resources. Registered named instances provide regular, bold, italic,
and bold italic without duplicating files. Source Han Sans and Source Han Serif
use the Simplified Chinese member of their variable collections. See
[font-assets.md](font-assets.md) for the registered weights and file selection.

Delimiter edits change the selected item's existing separator override.
Default inherits the effective InfoBar delimiter, including older saved
InfoBar overrides. None and custom delimiters retain their existing meaning;
custom content continues to use its literal segments. The selector uses the
available toolbar width and shows complete option text in a tooltip.
This text-item delimiter is separate from the delimiter between Logo 1 and
Logo 2 in the Watermark section.
Both selectors share the localized preset list (including ×), Default,
Space, None, and Custom. The Logo selector remains between the two Logo
pickers in one row; Custom opens a text field below the row and previews
immediately. Its Default restores the active delimiter from the template
definition, while Content Default inherits its InfoBar delimiter.
Logo Space reserves a glyph-space gap; None removes the connector entirely.

Typography retains immediate preview behavior. Content and delimiter edits
auto-commit after a short typing pause (75 ms) and update the preview; invalid
edits keep their draft and show an error for correction. The Content footer no
longer has Apply or Cancel buttons. Its header Reset restores the Content
section defaults, while Watermark Reset also clears content and typography
overrides. A pending valid font size is committed to its original target
before selection changes.
