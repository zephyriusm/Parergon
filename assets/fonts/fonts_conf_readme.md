# fonts.json 配置指南

## 在fonts下新增字体时必看

## 配置字体详细指南
### fallbackQueues 缺字回退队列

在根对象与 `families` 并列声明两个按优先级排序的字体族键数组。主字体能绘制的字形保持原字体；缺字时按对应队列逐项尝试，文件缺失、加载失败或仍缺字都会继续，耗尽后报错。

```json
"fallbackQueues": {
  "chinese": ["source-han-sans-sc", "pingfang-sc", "alibaba-puhuiti-3", "source-han-serif-sc"],
  "latin": ["montserrat", "source-han-sans-sc", "pingfang-sc", "alibaba-puhuiti-3", "source-han-serif-sc", "noto-sans-math"]
}
```

数组中的值是 `families` 的键，不是完整 `fontId`、展示名称或文件路径。保持声明顺序；重复、无效或未注册族键会产生诊断并忽略。托管选择同样式下最接近目标字重的成员/实例，缺少真实粗体或斜体时沿用合成样式。省略整个配置时保留旧清单行为；声明空队列表示该类文字缺字后没有可用回退。

`NotoSansMath-Regular.ttf` 用于补充 `ℤ` 等现有字体缺失的数学符号，放在拉丁回退队列末尾。文件未经修改，来自 [Google Fonts 固定快照](https://github.com/google/fonts/tree/823468bd7825152bce2b8fd2cf740432ad2fce8d/ofl/notosansmath)，SHA-256 为 `3f495fe933c06786e4d5f6d86b8ee70b6753a68ee3b9d87528726de0f6e2c47d`，版权与 OFL 1.1 原文保留于同目录的 `NotoSansMath-OFL.txt`。

### variants 字重配置指南：只注册已有字体文件或可变字体中的真实字形。

文字只使用四个档位：`light`、`regular`、`semibold`、`bold`。每个字体族必须有 `regular`，其余三个有对应字形才注册。变体键用这四个名字时不必写 `weight`。没有注册的档位在出图时自动处理：缺 `semibold` 或 `bold` 时互相替代，两者都没有则把 `regular` 加粗；缺 `light` 时用 `regular`；没有斜体文件时把正体倾斜。因此新字体最少只需一个 `regular` 文件。
配置格式示例
```json
    "source-han-sans-sc": {
      "name": "Source Han Sans SC VF",
      "file": "SourceHanSans-VF.otf.ttc",
      "faceIndex": 2,
      "variants": {
        "light": {"namedInstanceIndex": 2},
        "regular": {"namedInstanceIndex": 4},
        "bold": {"namedInstanceIndex": 6}
      }
    },
```
以下为静态字体的格式示例；`Family-*.otf` 是占位文件名，需替换为实际相对路径：

```json
"light":    {"file": "Family-Light.otf"}       // 细 Light，可选
"regular":  {"file": "Family-Regular.otf"}     // 常规 Regular，必需
"semibold": {"file": "Family-SemiBold.otf"}    // 半粗 SemiBold，可选
"bold":     {"file": "Family-Bold.otf"}        // 粗 Bold，可选
```

- 如需同时配置多项，将其放入 `variants` 对象，并在各项之间添加逗号。字体只有 Medium、ExtraBold 等其他等级时，把最适合的一个填到最接近的档位即可（例如只有 SemiBold 就只注册 `semibold`）。档位名不能推导可变字体的实例序号，须按实际字体核对。

**参数：**

1. `weight`：变体键是四个档位名之一时省略；使用其他键时必填且为正整数，并按 <350、<550、<650 归入 light、regular、semibold、bold。它只记录分级，不会改变文件的实际字形。
file：静态字形通常逐项指定；可继承字体族的共享 file，也可在单项中覆盖。路径相对 `assets/fonts`，支持 `.ttf、.otf、.ttc、.otc`，也支持字体族子文件夹。
2. `faceIndex`：集合成员的从零起序号，范围 0..65535；继承字体族配置，未配置时为 `0`。`namedInstanceIndex`：可变字体 `fvar` 实例的从一起序号，范围 `0..32767`；`0` 表示默认实例。可变字体示例：字体族配置共享 `file` 后，`"regular": {"namedInstanceIndex": 4}`。
3. `style / displayName`：可选覆盖项；默认由等级名与字体族 `name` 生成。`fontId` 自动生成为 `font.{字体族键}.{等级键}`；更改这些键会改变已有引用。
4. 上例的实例 4 仅适用于当前 M`ontserrat Regular`；各文件须核对自己的实例映射。静态字体可省略 `namedInstanceIndex`；档位名不会自动选择对应可变实例。`italicFile`：原生斜体文件，可在字体族共享或逐项覆盖，自动展开相应斜体 `fontId`。`italicFaceIndex / italicNamedInstanceIndex`：可覆盖斜体成员/实例；默认继承直立字形的选择，其中 `italicFaceIndex` 优先继承字体族显式配置的 `italicFaceIndex`。
5. 没有原生斜体文件时，文本 `italic=true` 使用已有合成倾斜，不需新增虚拟字形。

