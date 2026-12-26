# PixelFolk v2 接入

先用同一份配装 JSON 跑一次导出，确认界面使用的构图和透明边距。

```powershell
python Tools/PixelFolk/normal/export_portrait.py --preset ming-m --years 62 --beard goatee --beard-color silver --output Tools/PixelFolk/normal/composed/example-elder.png
```

离线衣橱导出的 JSON 也可以直接交给 `--look-json`。程序内选装时存部件 ID 和外观选项即可。示例使用明代官服，年龄由游戏人物年龄传入。

```json
{
  "body": "male",
  "age_years": 62,
  "beard": "goatee",
  "beard_palette": "silver",
  "mark": "mole",
  "hair": "tied",
  "face_preset": "clear",
  "iris_palette": "blue",
  "items": ["robe-ming-bufu-red-m", "hat-ming-wusha", "shoes-ming-zao", "charm-ming-yapai"]
}
```

## 游戏中的对应入口

终端协议 39 支持在君主头像的「衣冠 → 发式」购买和换用赛璐璐发型。重启游戏加载 C# 后，刷新终端页面。`TerminalHost.Look` 提供年龄、性别、身份、文化和时代档，最后一列标记是否儿童。实体读取 `Actor.isAdult()`，虚拟人物按 `KinRoster.AdultAge` 判定。成年后不再套用童装、儿童发饰和儿童发式。

服饰文化取 `CultureService.GetRealmCulture(kingdom)`。华夏历史时期的儿童默认穿交领，现代和其他文明默认穿圆领。男童可选束髻、短发，女童可选双丫髻、齐耳短发。青罗发饰根据发型自动换位置。儿童可选童装、发饰和发式。

`TerminalHost.Wardrobe.cs` 按 `slot:id` 记录本次扮演会话内的衣柜。发式使用 `hair:<id>`，商店、购买和穿戴均校验 `Terminal/wardrobe.json` 的 `sex`、`fit`。成人发型男女各五款，另保留五款通用基础发型。新发型的前后层共用发色，五官按人物编号选择。主动戴上的冠帽优先，摘帽后还原选中的发型。

在「衣冠 → 容貌」可免费切换成年男女各五种、儿童男女各两种五官组合，点击默认恢复人物编号所选的预设。手动选择走 `wear_put`，主键为 `face:<id>`，随本次扮演会话保存。容貌按性别和年龄校验，不改变服装、发型和佩饰。新素材来源见 `reference_style/sources/face-options-soft.png`，预览见 [终端容貌](preview_terminal_faces.png)。分层立绘使用独立头部，固定服饰的整身和头像共用一张局部五官图集，保留原有脸型、胡须和冠帽。

重建新版衣橱、终端图集并用 Chromium 核对实际合成效果，依次运行以下命令。预览见 [终端发型与童装](preview_terminal_hair.png)。

```powershell
python Tools/PixelFolk/normal/reference_style/build_wardrobe.py
python Tools/PixelFolk/normal/reference_style/verify_wardrobe.py
python Tools/PixelFolk/normal/terminal_pack.py
python Tools/PixelFolk/normal/reference_style/terminal_pack.py
python Tools/PixelFolk/normal/game_pack.py
python Tools/PixelFolk/normal/verify_terminal_wardrobe.py
```

## 绘制和资源

`catalog.json` 提供图层顺序、槽位、遮挡和染色遮罩，`packed/atlas.json` 提供各部件的页号、裁剪矩形和画布偏移。Canvas 2D 按以下方式画每一层，逻辑画布固定为 1024×1536。

```javascript
const [sx, sy, width, height] = asset.rect;
const [x, y] = asset.offset;
ctx.imageSmoothingEnabled = false;
ctx.drawImage(page, sx, sy, width, height, x, y, width, height);
```

这是单层绘制。帽子遮发、腰带锚点、鞋覆盖以及染色规则可以从 `wardrobe.html` 或 `native_layers.py` 的合成逻辑移植。图集坐标从左上角起算。Unity `Sprite.Create` 若直接取图集矩形，源矩形的 y 要换成 `texture.height - sy - height`，画面中的部件位置仍按统一锚点换算。

人物详情和少量官员卡片按需加载各层或相应图集页，只在人物外观变化时重合成。用配装内容、显示尺寸和资源版本生成缓存键。小头像裁剪 `face_preview_crop`。图集索引的 `rgba32_bytes` 是全量展开的纹理字节数。

## 饰品属性

`accessory_stats.json` 的值是原型加成。服务端先根据人物所属权和装备槽校验佩戴项，再按实际装备 ID 求和，映射到项目认可的属性。换装时重算派生值，避免每次打开界面或反复穿脱都向基础属性永久加点。当前衣橱已经按可见佩戴项做加成预览。

## 发色与染发

`hair_rules.json` 定义文化默认发色和现代染发价格。华夏自然发色默认墨黑，西方从金发、铜红、墨黑里用人物 ID 稳定选色，老年可用银灰。历史阶段的自由配装仍可换衣冠，付费染发只对现代外观开放。真实购买必须由服务端核对时代、人物权限、余额和色值，原子扣减私财并记录染发色。衣橱里的金币只是试用余额。价格 24 金、自选色 36 金是当前试用值。

## 脸型、妆容与体型

主衣橱的成年女身可选 `face_preset: gentle`（端雅）或 `cute`（甜美）。`makeup` 独立存 `none`、`soft`、`red`、`eye`。

`body_types/body_types.json` 是娇小、高挑两种体型的试装索引。两人共享 1024×1536 画布和脚底基准，各自记录肩、腰、腕、眼的位置。穿衣时部件的 `fit` 必须与体型相符。每种体型现有独立发型、上衣、裙和鞋的一套示范，主衣橱的历史衣物需制作对应版型后再扩进去。重建可运行 `python Tools/PixelFolk/normal/build_body_types.py`。

标准女性版型的肩、上臂和侧腰已用同一坐标修订。带 `fit_profile: female-shoulders-v2` 的部件已按新版底身烘焙，图集和导出 PNG 可直接按各自像素偏移合成。肩腰前后对照见 `preview_female_shoulders.png`。

发型存档使用 `hair` 字段。根据 `hair-common-<id>` 查找前发，按其可选的 `back_layer` 字段查找后发，两层使用同一个 `hair_palette`。`hair=long` 的既有存档继续使用 `back-common-long-hair`。新版赛璐璐发型可在 `reference_style/wardrobe/wardrobe.html` 试装，对照见 `reference_style/preview_hair_styles.png`。

头像视图按 `catalog.json` 的 `avatar_crop` 取头肩。服装若有 `attached_layer`，合成时一同绘制。所选部件的 `covers_attachments` 列表可隐藏冲突的附层。搭开衫时晚礼裙会隐藏自己的短袖层，存档仍保存晚礼裙和开衫两个普通部件。

## 确认画风的资源

`reference_style/redraws/catalog.json` 列出画风重绘的 1024×1536 透明立绘。宫廷男女及汉代男女已另提供可换装分层，入口为 `reference_style/wardrobe/wardrobe.html`。分层清单 `reference_style/wardrobe/catalog.json` 中的 `offset` 是裁切 PNG 在同一原始画布上的放置坐标，`fit` 是版型，`slots` 是叠放顺序。换发型时跟随其 `back_layer`，然后按同一 `hair_colors` 色阶为前发和后发上色。华夏预设的发色为墨黑，脸部选择按眼形、眉形和嘴形分别保存。
