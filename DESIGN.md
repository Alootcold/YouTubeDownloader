# VideoKeep 设计规范

## 设计语言

WinUI 3 原生外观：只使用系统 `ThemeResource`（画刷、圆角、字号），不自定义控件模板、不改系统控件外观。

## 令牌来源

| 用途 | 资源键 |
|---|---|
| 卡片底 / 描边 | `CardBackgroundFillColorDefaultBrush` / `CardStrokeColorDefaultBrush` |
| 主文字 / 次文字 / 三级文字 | `TextFillColorPrimaryBrush` / `SecondaryBrush` / `TertiaryBrush` |
| 强调色底 / 强调色字 | `AccentFillColorDefaultBrush` / `AccentTextFillColorPrimaryBrush` |
| 成功状态 | `SystemFillColorSuccessBrush` |
| 分隔线 | `DividerStrokeColorDefaultBrush` |

## 组件规范（`Theme/Styles.xaml`）

- 面板 `PanelStyle`：圆角 8，内边距 20
- 标题 `SectionTitleStyle` 16/SemiBold；正文 `BodyStyle` 14；说明 `CaptionStyle` 12
- 按钮 Primary / Secondary / Danger：高度 36，最小宽 96 / 88
- 状态点 `StatusDotStyle`：8px 圆点，必须与文字说明同时出现
- 图标块：36×36，圆角 10，强调色底 + 反白图标

## 页面骨架

左侧 `NavigationView` 图标栏 + 右侧内容 `Frame`。内容页统一节奏：
标题区（标题 + 副标题）→ 分节卡片 → 底部说明。

## 新增：登录 Cookies 面板

位置在「下载流程」与「内置引擎」之间，与下载能力同属一组。

```
┌──────────────────────────────────────────────┐
│ [锁图标]  登录 Cookies                         │
│           导入浏览器导出的 cookies.txt，…      │
│ ────────────────────────────────────────────  │
│ ● 已导入 128 个 Cookie · 2026-12-31 19:20     │
│                                    [导入][清除]│
└──────────────────────────────────────────────┘
```

- 状态点：已导入用 `SystemFillColorSuccessBrush`，未导入用 `TextFillColorTertiaryBrush`
- 状态点始终与状态文字成对出现，不单独承载信息
- 「清除」用 `DangerButtonStyle`，未导入时置灰
- 复用现有 `PanelStyle` / `SectionTitleStyle` / `CaptionStyle` / `SecondaryButtonStyle` / `DangerButtonStyle`，不新增样式

## 动效

只保留 WinUI 原生控件动效，不自定义过渡、缩放或位移；状态变化即时切色。

## 可访问性

- 文本按钮的可访问名来自 `Content`，不另设冗余标签
- 图标一律用 `FontIcon` 字形，不用 Emoji
- 对比度沿用系统配对，不自定义低对比灰
