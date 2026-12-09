# 原生像素立绘

本版是按小尺寸游戏精灵重新绘制的分层素材。逻辑画布为 **64×160**，所有部件共用 **24 色固定色板**，导出的独立 PNG 为最近邻四倍放大的 **256×640**。没有平滑插值或抖动补色。实际配装预览同样限制在这张色板上，避免换肤色或浏览器读取透明标记时产生额外的细碎颜色。

双击 [`build/preview.html`](build/preview.html) 直接离线预览。可以独立选择衣服、发型、面部、冠帽及颜色，也可以导出当前角色的配置。

勾选「显示面部中轴、眼线与颈口」可检查 x=32 的中轴、y=37.5 的双眼中心与 y=47 的颈口。前发在眼线以下留出明确的面部开口，眉毛保持普通像素，只有两个瞳孔使用换色标记。

- [`characters.json`](characters.json)：配装配置。修改 `body`、`hair` 或 `head` 时，其余部件保持不变。
- [`pack.json`](pack.json)：12 个部件的原稿裁切、对位锚点、版型、露肤区域和固定色板。
- [`build/layers/`](build/layers/)：3 张面部、3 张前发、1 张后发、1 顶冠帽、4 套衣装，均为独立透明 PNG。
- [`source.png`](source.png)、[`source.prompt.txt`](source.prompt.txt)：内置图像生成工具绘制的分层原稿及完整提示词。

面部与衣装统一对位后再导出。渲染时不额外缩放头部。原生中轴 x=32，颅顶约 y=27，下巴约 y=44，颈根 y=47，肩部约 y=46，脚底 y=150；冠帽和发髻使用颅顶以上的留白。

`pack.json` 中的 `pupils` 是最终原生画布上的瞳孔坐标；`faceOpening` 是前发的透明开口多边形；`widthScale` 用于调整发围宽度。打包会检查双眼中心是否落在面部中轴上，以及所有兼容前发和冠帽是否遮住瞳孔，检查失败时停止生成。

在模组根目录重新打包：

```powershell
python Tools/IconForge/portrait_layer_pack.py pixel
```

双击 `Tools/IconForge/portrait_layers.cmd` 也会重新打包并打开本地预览。当前主游戏现用图集尚未被本素材包覆盖。
