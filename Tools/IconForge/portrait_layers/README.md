# 可配置的分层立绘

当前像素画版本为 [`pixel/`](pixel/README.md)：64×160 原生网格、24 色固定色板，保留衣服、发型和面部独立配置。双击 `pixel/build/preview.html` 预览，`portrait_layers.cmd` 默认打开该版本。下面的 `anime` 保留为早期风格对照。

`anime` 是第一套成年日漫像素素材，包含 12 张独立透明图层：3 张脸、3 张前发、1 张后发、1 顶冠帽和 4 套衣装。内置图像生成工具绘制原稿；打包脚本只裁切、按标点放置到统一画布、登记肤色和瞳色标记并输出图集。

双击 `anime/build/preview.html` 即可离线选择衣服、发型、面部、冠帽和颜色，或点击「查看独立图层」检查。`Tools/IconForge/portrait_layers.cmd` 会先重新打包，再启动本地预览。预览复用 `Terminal/index.html` 的实际立绘渲染代码。

## 配置一个角色

编辑 `anime/characters.json`。衣装、脸、发型、帽子分别存储；更换 `body` 不会重新随机生成 `head` 或 `hair`：

```json
{
  "name": "我的角色",
  "sex": "m",
  "body": "anime_plain",
  "head": "anime_young",
  "hair": "anime_topknot",
  "hat": "none",
  "skin": 0,
  "hairColor": 0,
  "eye": 0
}
```

当前衣装：男版 `anime_dragon`（龙袍）、`anime_plain`（常服）、`anime_armor`（札甲）；女版 `anime_court`（女官服）。面部：男版 `anime_young`、`anime_mature`；女版 `anime_woman`。发型：男版 `anime_topknot`、`anime_short`；女版 `anime_bun`，或通用 `bald`（剃发）。`hat` 可选 `none` 或男版 `anime_yishan`。

## 新增部件

在 `anime/pack.json` 的 `layers` 登记部件，不需要修改打包代码：

| 字段 | 用途 |
| --- | --- |
| `id` | 衣装为 `body:装备ID:m/f`；脸为 `head:ID`；前后发为 `hair:ID`、`back:同一ID`；帽子为 `hat:ID` |
| `name`、`sex` | 显示名，以及 `m`、`f` 或 `any` 的兼容版型 |
| `source`、`crop` | 原稿文件和 `[左, 上, 右, 下]` 裁切框；可以引用单独的透明 PNG |
| `sourceAnchor`、`targetAnchor` | 原稿上的锚点，以及统一画布上的目标位置 |
| `scale` | 原稿像素到逻辑画布像素的等比缩放；使用最近邻保持像素边缘 |
| `skin` | 脸层用 `warm` 标记肤色；发层和帽层不设此字段 |
| `skinRegions` | 衣装里双手等露肤区域，在原稿坐标下登记矩形 |
| `eyes` | 脸层的眼睛区域；只将区域内较暗的瞳孔像素登记为瞳色标记 |
| `clip` | 帽子压住前发的逻辑高度；`all` 会同时隐藏前后发 |

原稿透明度会先归一化，之后才写入 254（肤色）和 253（瞳孔），避免生成图的普通透明像素被误识别为瞳孔。衣装里只有服装、姿势所需的手和鞋；脸与颈部独立。前发需留透明面部开口，后发独立画在衣身后面。新增长发时，`back:ID` 与 `hair:ID` 使用相同 ID。

画布为 112×256，导出透明 PNG 为四倍大小 448×1024。中轴 x=56，颅顶 y=32，下巴 y=60，颈根 y=66，肩部约 y=70，脚底 y=244。成年约 7～7.5 头身。发髻和冠帽在颅顶上方留空间。所有部件先在原始标点上对齐，整张画布导出，保留透明留白。

执行：

```powershell
python Tools/IconForge/portrait_layer_pack.py anime
```

产物在 `anime/build/`：`layers/*.png` 独立图层、`parts.json` 部件配置、`portraits.png` 小图集、内容哈希命名的高清分片及 `preview.html`。高清分片保留颜色标记，并逐片检查 900 KiB 中继限制。角色引用缺失、男女版不兼容、ID 重复或裁切越界都会中止打包。

这套素材包用于新画风的分层制作和配装验证，当前没有覆盖游戏现用的整套立绘图集。源图、对位配置与独立 PNG 均保留在项目中，后续可继续增加不同文化、时期和衣冠。
