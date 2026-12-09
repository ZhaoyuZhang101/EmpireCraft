# 原生分层接口

公共画布 1254×1254 RGBA；各源部件使用同一画布，运行图集保存有效区域及左上偏移。完整数据见 `catalog.json` 与 `packed/atlas.json`。

图层基本顺序为 back → body → eyes/nose/mouth/brows → legs → shoes → robe → outer → belt → neck → hair → hat → hand。长裙由 `over_shoes` 指定盖过鞋的上缘；普通裤层仍位于鞋后。`tuck_under_skirt` 的唐襦在选中裙子时隐藏裙腰下重叠区域，袖子保持完整。

`belt_anchor_y` / `belt_span` 指定袍服腰线；扎进裙内时改用裙的 `waist_y` / `waist_span`。只调整配件的贴合位置与宽度，不拉伸底身或修改源 PNG。

`palette_role` 指定 hair / brows。虹膜另有 alpha 调色遮罩；眼白、瞳孔、睫毛和高光不染色。`iris_palette` 与 `hair_palette` 可用预设 ID 或 `#RRGGBB`，从单一选色生成有明暗的色板。眉色支持 `follow_hair`。

长发前后分层。`hair_mode=covered` 时共用贴合原始头部轮廓的前发与两鬓片，由冠帽遮住发顶，抑制披发后层；保留帽檐下的发际线，避免出现光头横带；`crown` 保留完整发型；`liangbatou` 处理发髻顶层。各发型取帽后恢复原样。

手部始终由底身提供，衣服、裙和外衣均清除手掌遮挡区。`body_overlay` 指定低领服装对应的身体补片；`hide_feet_y` 用于闭口靴遮住原裸脚，避免脚趾从鞋边露出。完整袖子、裙子和斯托拉有各自单独生成的原图，不依赖被披帛、上衣遮住后的残片。

图集验证会按 rect + offset 还原全部 65 张图片并逐字节比较。浏览器操作验证覆盖五官、眉形、发型、预设/自选配色、八套服饰和八组混搭。当前未接入游戏代码。

资源设计参考：[Unity 图集](https://docs.unity.com/en-us/engine/6000.0/manual/unity2d/sprite/atlas/atlas-introduction)、[纹理 CPU 可读副本](https://docs.unity.com/en-us/engine/6000.7/script-reference/unityengine/texture/isreadable)。
