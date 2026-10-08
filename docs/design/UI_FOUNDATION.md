# UI Foundation v2

## Theme
Professional Light Desktop

The v2 baseline keeps the approved three-column workspace, full-width Filmstrip,
and persistent collection/export BottomBar. Semi.Avalonia 12.1.0.1 supplies the
standard control templates, colors, typography, and interaction states on
Avalonia 12.1. Application styles adapt layout and specialized editing controls.
This release defines one light theme; theme switching is outside this baseline.

Character:
- Neutral-cool
- Clean
- Precise
- Compact
- Content-first
- Restrained
- Micro-interaction inspired

Hierarchy priority:
Background → Divider/Border → Spacing → Typography → Shadow

Shadow only for:
- Popup
- Dialog
- Floating surfaces

Avoid:
- mobile-style UI
- large dashboard cards
- excessive rounded containers
- heavy shadows
- gradients
- decorative animation


## Color

Application brush roles alias Semi brushes directly, preserving their opacity.
Do not duplicate the Semi palette as application hex colors.

| Application role | Semi resource |
| --- | --- |
| Background.Window / Panel | SemiColorTertiaryLight |
| Background.Surface | SemiColorBackground0 |
| Background.Muted | SemiColorFill0 |
| Background.Overlay | SemiColorOverlayBackground |
| Text.Primary / Secondary / Tertiary | SemiColorText0 / Text1 / Text2 |
| Text.Disabled | SemiColorDisabledText |
| Border.Default / Divider | SemiGrey2 |
| Border.Strong | SemiGrey3 |
| Border.Window | SemiColorBorder (custom-frame fallback only) |
| Border.Emphasis | SemiGrey4 |
| Accent.Default | SemiColorPrimary |
| Accent.Hover / Pressed | SemiColorPrimaryPointerover / PrimaryActive |
| Accent.Soft | SemiColorPrimaryLight |
| Status.Success / Warning / Error | SemiColorSuccess / Warning / Danger |

The photo workspace retains its dedicated neutral backdrops:
- Workspace           #D9DEE5
- WorkspaceStage      #CDD3DB

Selection:
- Border              Accent.Default
- Surface             Accent.Soft

Rules:
- View 中禁止直接写 Hex Color。
- 必须优先使用 semantic color token。
- Preview Workspace 必须比工具区域具有更明显的视觉分离。


## Radius

- None                0
- Small               3 (SemiBorderRadiusSmall)
- Medium              6
- Control             6 (SemiBorderRadiusMedium)
- Large               8
- Window             System-owned on Windows; 12 for the custom-frame fallback

Usage:
- 0: Section / structural container
- 3: Small embedded elements / thumbnail details
- 6: Standard Button / TextBox / ComboBox / NumericUpDown / popup / navigation item
- 8: Application popup / top-level Inspector and Metadata containers / major independent surface
- 12: Custom-frame fallback; use square corners without an outer border when maximized/fullscreen

On Windows the main window retains the native border and shadow with BorderOnly
decorations and an extended client area. It requests no window transparency and
uses an opaque, rectangular application frame with no duplicate outer outline.
Windows 11 receives the framework's Round corner preference; the system owns
corner clipping and state changes. Windows 10 retains its native square frame.
The existing custom caption buttons remain in the client area.
Other platforms retain the transparent custom-frame configuration, 12px rounded
corners, and a light 1px SemiColorBorder outline. Standard controls keep Semi
templates and state feedback, with visible neutral borders and Accent
focus/selection borders. Layout dividers use the same neutral border palette.

禁止未经规范定义自行使用：
10 / 16 等应用自定义 CornerRadius；Semi 自带控件保留其原生几何形状。


## Spacing

Base Unit = 4px

Tokens:
- XS                  4
- S                   8
- M                  12
- L                  16
- XL                  24
- XXL                 32

Typical usage:
- Internal small gap       4
- Field / control gap      8
- Compact panel padding   12
- Standard panel padding  16
- Section gap             16
- Major group gap         24

1–2px 只允许用于 optical alignment 或描边防裁切内缩，
不作为正常布局 spacing。


## Typography

Font abstraction:
- Font.UI
- Font.Monospace

Font.UI uses an explicit fallback sequence:
- Bundled Inter for Latin UI text.
- Microsoft YaHei UI, then Microsoft YaHei for Chinese on Windows. These fonts
  provide hinted strokes at the application's 12–14px label sizes.
- PingFang SC and Noto Sans CJK SC where available on other platforms.

The content font selector continues to preview the selected watermark fonts.
UI font fallback changes must not override those previews or exported text.

Apply the UI font to all controls, including editable inputs, menus, and dialogs.
Text is horizontally centered within its existing control or text area; keep
the surrounding grid, column, and control placement. Separator selections center
within the full rectangle, including the dropdown arrow column. Image Data uses left-aligned
field labels and right-aligned values, preserving the prefix when trimming.
Inspector section titles are left-aligned; header summaries are right-aligned
before their Reset and collapse controls. These text areas remain vertically centered.
Use centered vector icons
for close/remove actions. Windows, popup roots, and UI text controls share
grayscale antialiasing, strong text hinting, pixel-aligned baselines, and
antialiased vector edges, with native per-monitor DPI scaling. Apply this policy
directly to UI text controls so detached or cached rendering keeps the same
clarity. Watermark font-menu previews retain light hinting for their thin strokes.
The expanded font-family menu uses bundled-font previews at 20px, 22px for
EB Garamond, and 26px for Italianno/Tangerine; its collapsed label uses Font.UI.
Allow standard control content to inherit its native foreground and font weight,
so selected toggles and primary buttons keep their high-contrast text. Native
editing menus follow the application's English/Chinese language selection.

Hierarchy:
- Brand
  16px / SemiBold

- PanelTitle
  16px / SemiBold

- SectionTitle
  14px / SemiBold

- Body
  14px / Regular

- Value
  14px / Medium

- Label
  12px / Regular

- Caption
  12px / Regular

Color:
- Title / Body / Value → Text.Primary
- Label → Text.Secondary
- Caption → Text.Tertiary

Rules:
- 优先通过 Weight、Color、Spacing 建立层级。
- 不随意新增字号。
- 摄影参数、尺寸、百分比等数值允许使用
  tabular / monospace-like number presentation。


## Density

Density = Compact Desktop

Heights:
- Control.Small          24px
- Control.Standard       32px
- Control.Primary        32px

Application:
- Toolbar                40px
- Filmstrip             128px
- BottomBar              48px

The BottomBar contains collection context/actions and export context/actions.
Do not add a separate persistent StatusBar or Filmstrip command row.

Icons:
- Small                  14px
- Standard               16px
- Large                  20px

Use shared vector geometry for interface icons rather than font-dependent symbol
characters. Icon-only actions require accessible names and contextual tooltips.

Typical usage:
- Inspector input        32px
- Standard button        32px
- Toolbar button         32px
- Small inline action    24px
- Primary action         32px

禁止任意产生 27 / 30 / 34px 等独立控件高度。
Watermark Background Mode keeps a 32px row with 30px buttons inset 1px vertically
and 2px horizontally; this reserves space for complete rounded outlines.


## Motion

Motion exists only to communicate state change. Standard controls retain Semi's
native transitions: 200ms for ToggleSwitch and 250ms for the Expander chevron.
The following durations apply to application-specific interactions.

Duration:
- Fast                  80ms
- Normal               120ms
- Slow                 160ms
- Max                  200ms

Typical:
- Pressed                80ms
- Hover                 120ms
- Focus                 120ms
- Selection             120ms
- Toggle                160ms
- Popup               160–200ms

Allowed:
- Color
- Background
- Border
- Opacity
- Chevron rotation
- Small translate

Avoid layout animation:
- Width
- Height
- Margin
- Padding

Forbidden for normal controls:
- Scale animation
- Ripple
- Bounce
- Decorative glow
- Continuous decorative animation

Preview Zoom / Pan 不受装饰性 Motion 规则影响：
直接交互必须优先保证即时响应。
