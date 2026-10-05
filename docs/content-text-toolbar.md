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

Typography retains the existing immediate preview behavior. Content and
delimiter changes remain in the Content draft until Apply, and Discard
restores that draft without changing applied typography. A pending valid
font size is committed to its original target before selection changes.
