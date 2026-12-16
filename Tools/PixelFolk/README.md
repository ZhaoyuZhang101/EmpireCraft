# PixelFolk 正面赛璐璐立绘

现行画风采用正面、正常人体比例的日式赛璐璐立绘。立绘、独立发型、五官和透明预览集中在 `normal/reference_style/`。打开 [新版分层衣橱](normal/reference_style/wardrobe/wardrobe.html) 可试换发型与五官，也可以查看 [发型对照](normal/reference_style/preview_hair_styles.png)。

V2 立绘母版为 `normal/ming-master-v2-source.png`，整理后的透明原图为 `normal/ming-master.png`。终端已有分层装备使用 V2 的底身坐标。

打开 `normal/wardrobe.html` 可离线测试终端 V2 装备，导出 1024×1536 透明 PNG 或配装 JSON。母版、底身与部件共用画布。配装包含唐、明、清、罗马男女服饰，明帝衮冕、教皇礼服、蒙古袍服、阿拔斯长衣、维京和阿散蒂服饰，以及东坡帽配道袍、唐巾配大氅、四方平定巾配便服。

支持独立更换发型、眼型、眉形、瞳色、妆容、年龄外观和胡须。女脸有端雅与甜美两款。便服配色按布料遮罩切换，现代造型可用试用金币染发。新增明代布面甲、现代军装、西装、夹克和三套现代裙装。娇小与高挑的成年女身各有一套独立试装，见 `normal/body_types/`。

牙牌、香囊、铜披扣和玉簪的原型加成写在 `normal/accessory_stats.json`，衣橱按当前可见装备累加展示。现有游戏代码入口、文化选择规则和单张立绘导出命令见 `normal/INTEGRATION.md`。

`bodies/`、`items/`、`outfits.json`、`wardrobe.html`、`preview_outfits.png` 等仍为上一轮的旧比例分层包；用户已否定其人物比例和部分形制，旧包不能当作通过验收的正式素材。保留它们供脚本与图层机制参考。旧说明已留存于 `sources/history/README-legacy-pack-before-normal.md`。

新母版的参考依据见 `normal/manifest.json`，换装素材使用内置 image_gen，原图和提示词保存在 `normal/sources/` 和 `normal/production_prompts.json`。预览在 `normal/preview_outfits.png`、`normal/preview_bodies.png`、`normal/preview_casual_colors.png` 和 `normal/preview_mixes.png`。

重建与验证：

```powershell
python Tools/PixelFolk/normal/build_layers.py
python Tools/PixelFolk/normal/verify_layers.py
```

所有改动仅在 `Tools/PixelFolk/`，未改游戏代码、未提交。
