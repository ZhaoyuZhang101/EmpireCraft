# PixelFolk 正常比例立绘母版

用户最新要求：取消 Q 版，改用正常青年立绘比例，保留日式二次元像素风、正面站姿及后续自由换装。

**用户已选定 v2（`normal/ming-master-v2-source.png`）为后续制作母版。** 对应整理后的透明原图为 `normal/ming-master.png`。后续底身、服饰和装饰均按此版本的人物比例、画风及正面朝向制作，不再沿用旧 Q 版锚点。

成年换装包位于 `normal/`。打开 `normal/wardrobe.html` 可离线试穿，导出 1024×1536 透明 PNG 或配装 JSON。母版、底身与各部件都用同一画布。配装包含唐、明、清、罗马男女服饰，明帝衮冕、教皇礼服、蒙古袍服、阿拔斯长衣、维京和阿散蒂服饰，以及东坡帽配道袍、唐巾配大氅、四方平定巾配便服。

支持独立更换发型、眼型、眉形和瞳色。便服配色面板提供本色、靛蓝、松绿、栗红、烟灰，按布料遮罩染色。牙牌、香囊、铜披扣和玉簪的原型加成写在 `normal/accessory_stats.json`，衣橱按当前可见装备累加展示。

`bodies/`、`items/`、`outfits.json`、`wardrobe.html`、`preview_outfits.png` 等仍为上一轮的旧比例分层包；用户已否定其人物比例和部分形制，旧包不能当作通过验收的正式素材。保留它们供脚本与图层机制参考。旧说明已留存于 `sources/history/README-legacy-pack-before-normal.md`。

新母版的参考依据见 `normal/manifest.json`，换装素材使用内置 image_gen，原图和提示词保存在 `normal/sources/` 和 `normal/production_prompts.json`。预览在 `normal/preview_outfits.png`、`normal/preview_bodies.png`、`normal/preview_casual_colors.png` 和 `normal/preview_mixes.png`。

重建与验证：

```powershell
python Tools/PixelFolk/normal/build_layers.py
python Tools/PixelFolk/normal/verify_layers.py
```

所有改动仅在 `Tools/PixelFolk/`，未改游戏代码、未提交。
