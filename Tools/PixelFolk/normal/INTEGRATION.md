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

终端现有的 `TerminalHost.Look` 已输出性别、年龄、身份、文化和时代档。前端 `lookParts()` 在 `Terminal/index.html` 用这些字段和人物 ID 决定样貌。接 v2 时，把这一步的结果映射成上面的对象，再交给新图层合成器。年龄、文化和时代仍从人物状态读，玩家只保存主动修改的外观选项。示例规则是 40 岁进入中年、60 岁进入老年，可替换为项目规则。青年、中年和老年共用成人底身，儿童继续使用现有头像路径。

`TerminalHost.Wardrobe.cs` 当前的衣柜主键是 `slot:id`，只接受 `body`、`hat`、`hair`，且衣柜随本次扮演会话保存。接入鞋、裤、外套和饰品时，需要同步扩展服务端合法槽位、客户端工具和存档模型。只替换 `portraits.png` 会让旧图集坐标和新资产不匹配。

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
