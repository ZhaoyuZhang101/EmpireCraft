# 当前底身

`bodies/male.png` 与 `bodies/female.png` 为 1254×1254 原生透明 PNG，仅穿贴身衣，正面站立，使用同一头部和四肢注册基准。脸底故意不含五官与头发，需叠加 `items/` 中对应部件。默认效果见 `preview_faces.png` 和 `preview_outfits.png`。

`male-roman-skin.png`、`female-roman-skin.png` 是低领服装所需的身体遮挡补片，由所选袍服的 `body_overlay` 元数据决定；不会把皮肤存进衣物部件。两张主底身不因配装改变。

锚点在 `catalog.json`：中轴 x627.5、颅顶 y64、下巴 y267、眼线约 y181、眉线约 y150、手腕约 y650、裆约 y663、脚底约 y1214。服饰采用常腰/高腰偏移，腰带自动贴合，不改变底身比例。

历史 64 格稿说明已移至 `sources/history/BODIES-v2.md`，其脚本不再默认覆盖生产底身。
