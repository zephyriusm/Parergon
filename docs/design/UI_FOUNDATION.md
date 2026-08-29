# UI Foundation v1

## Theme
Professional Light Desktop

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

Background:
- Window              #F1F5F9
- Panel               #F8FAFC
- Surface             #FFFFFF
- SurfaceMuted        #F1F5F9
- Workspace           #D9DEE5
- WorkspaceStage      #CDD3DB

Text:
- Primary             #0F172A
- Secondary           #475569
- Tertiary            #94A3B8
- Disabled            #CBD5E1

Border:
- Default             #E2E8F0
- Strong              #CBD5E1
- Divider             #E2E8F0

Accent:
- Default             #3B82F6
- Hover               #2563EB
- Pressed             #1D4ED8
- Soft                #DBEAFE

Selection:
- Border              Accent.Default
- Surface             Accent.Soft

Status:
- Success             #22C55E
- Warning             #F59E0B
- Error               #EF4444

Rules:
- View 中禁止直接写 Hex Color。
- 必须优先使用 semantic color token。
- Preview Workspace 必须比工具区域具有更明显的视觉分离。


## Radius

- None                0
- Small               4
- Medium              6
- Large               8

Usage:
- 0: Section / structural container
- 4: Thumbnail / status / small elements
- 6: Button / TextBox / ComboBox / navigation item
- 8: Popup / Metadata Card / major independent surface

禁止未经规范定义自行使用：
10 / 12 / 16 等 CornerRadius。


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

1–2px 只允许用于 optical alignment，
不作为正常布局 spacing。


## Typography

Font abstraction:
- Font.UI
- Font.Monospace

Windows default:
- Font.UI → Segoe UI

Hierarchy:
- Brand
  16px / SemiBold

- PanelTitle
  15px / SemiBold

- SectionTitle
  12px / SemiBold

- Body
  12px / Regular

- Value
  12px / Medium

- Label
  11px / Regular

- Caption
  11px / Regular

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
- Control.Standard       28px
- Control.Primary        32px

Application:
- Toolbar                40px
- StatusBar              26px

Icons:
- Small                  14px
- Standard               16px
- Large                  20px

Typical usage:
- Inspector input        28px
- Standard button        28px
- Toolbar button         28px
- Small inline action    24px
- Primary action         32px

禁止任意产生 27 / 30 / 34px 等独立控件高度。


## Motion

Motion exists only to communicate state change.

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