using System.Collections.Generic;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 船队账的船标(纯净地图，见 BoatLedger)：照原版船的样子画，只是没有原版船实体——
//   · 近景：原版船身贴图(母港文化的船型，ActorAnimationLoader.loadAnimationBoat)，按航向挑朝向、两帧摇晃、上母港国色，
//     大小同原版船(船资产的 scale)，画在 Objects 层；在港、到港、打鱼时停着，船头朝最后那一段的方向；
//   · 远景：同原版小地图的船标记(商船小标，国色)，跟原版"船只标记"选项走；原版渔船远景不画，这里也不画；
//   · 只画镜头里的(地块 visible)；位置每帧按世界时间沿路线插值，连续滑动，暂停时不动。
public static class BoatMarkerRenderer
{
    public const string GameplayId = "ec_virtual_boats", MapId = "ec_virtual_boat_marks";
    private static Sprite _markSmall;
    // 上了国色的船身(同原版 DynamicSpriteCreator.createNewSpriteUnit，按原图与国色缓存)。不清空：每生成一张都往原版船图集里
    // 追加像素，清了再生成图集只会越长越大；组合本来有限(船型 × 朝向 × 两帧 × 国色)
    private static readonly Dictionary<(Sprite, int), Sprite> Colored = new();

    public static void Init()
    {
        foreach (string id in new[] { GameplayId, MapId })
        {
            AssetManager.quantum_sprites.dict.Remove(id);
            AssetManager.quantum_sprites.list.RemoveAll(asset => asset.id == id);
        }
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = GameplayId,
            id_prefab = "p_mapSprite",
            add_camera_zoom_multiplier = false,
            render_gameplay = true,
            draw_call = DrawBoats,
            create_object = delegate (QuantumSpriteAsset _, QuantumSprite pQSprite)
            {
                pQSprite.sprite_renderer.sortingLayerID = SortingLayer.NameToID("Objects");
                pQSprite.setSharedMat(LibraryMaterials.instance.mat_world_object);
            },
            default_amount = 100
        });
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = MapId,
            id_prefab = "p_mapSprite",
            render_map = true,
            selected_city_scale = true,
            draw_call = DrawMarks,
            create_object = delegate (QuantumSpriteAsset _, QuantumSprite pQSprite)
            {
                pQSprite.setSharedMat(LibraryMaterials.instance.mat_minis);
            },
            default_amount = 20
        });
    }

    // AI 势力图层上船都收起
    private static bool Quiet => EmpireCraft.Scripts.Layer.AiRealmMap.Active;

    private static bool Visible(Vector2 at)
    {
        WorldTile tile = World.world.GetTile((int)at.x, (int)at.y);
        return tile?.zone != null && tile.zone.visible;
    }

    private static void DrawBoats(QuantumSpriteAsset pAsset)
    {
        if (!BoatLedger.Active || Quiet || World.world == null || BoatLedger.All.Count == 0) return;
        double now = World.world.getCurWorldTime();
        Vector3 rotation = Vector3.zero;
        Color white = Color.white;
        foreach (BoatLedger.Voyage voyage in BoatLedger.All)
        {
            if (voyage.home == null || voyage.home.isRekt() || voyage.asset_id == null) continue;
            Vector2 at = BoatLedger.Position(voyage, now, out Vector2 dir, out _);
            if (at == Vector2.zero || !Visible(at)) continue;
            ActorAsset asset = AssetManager.actor_library.get(voyage.asset_id);
            Sprite sprite = asset == null ? null : Body(asset, dir, voyage.home.kingdom?.getColor(), voyage.slot * 7 + (voyage.trading ? 0 : 3));
            if (sprite == null) continue;
            float size = asset.base_stats["scale"];
            Vector3 position = at;
            Vector3 scale = new Vector3(size, size, 1f);
            QuantumSprite quantum = pAsset.group_system.getNext();
            quantum.setSprite(sprite);
            quantum.setPosOnly(ref position);
            quantum.setScale(ref scale);
            quantum.setRotation(ref rotation);
            quantum.setColor(ref white);
        }
    }

    // 贴图缺切片的船型(原版加载时直接抛异常)：记下来不再画，免得每帧在画图回调里抛
    private static readonly HashSet<string> Broken = new();

    // 船身：同原版 Boat 的画法——按航向角挑最近的朝向，两帧按游动速度轮换；要上色的(原版船都要)上国色
    private static Sprite Body(ActorAsset asset, Vector2 dir, ColorAsset color, int phase)
    {
        if (Broken.Contains(asset.id)) return null;
        try { return BodyOf(asset, dir, color, phase); }
        catch (global::System.Exception exception)
        {
            Broken.Add(asset.id);
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][船标] {asset.id} 画不出来，不再画: {exception.Message}");
            return null;
        }
    }

    private static Sprite BodyOf(ActorAsset asset, Vector2 dir, ColorAsset color, int phase)
    {
        AnimationDataBoat data = ActorAnimationLoader.loadAnimationBoat(asset.boat_texture_id);
        if (data == null) return null;
        ActorAnimation animation = data.normal;
        if (dir.sqrMagnitude > 0f && data.dict.Count > 0)
        {
            int angle = (int)Toolbox.getAngleDegrees(0f, 0f, dir.x, dir.y);
            if (!data.dict.TryGetValue(angle, out animation))
                data.dict.TryGetValue(Toolbox.getClosestAngle(angle, data), out animation);
            animation ??= data.normal;
        }
        if (animation?.frames == null || animation.frames.Length == 0) return null;
        Sprite main = animation.frames.Length > 1
            ? AnimationHelper.getSpriteFromList(phase, animation.frames, asset.animation_swim_speed)
            : animation.frames[0];
        if (main == null || !asset.need_colored_sprite || color == null) return main;
        var key = (main, color.index_id);
        if (Colored.TryGetValue(key, out Sprite colored) && colored != null) return colored;
        colored = DynamicSpriteCreator.createNewSpriteUnit(null, main, null, color, asset, 0, 0, asset.texture_atlas);
        Colored[key] = colored;
        return colored ?? main;
    }

    // 远景：商船画原版小船标记(同原版 QuantumSpriteLibrary.drawBoatIcons)
    private static void DrawMarks(QuantumSpriteAsset pAsset)
    {
        if (!BoatLedger.Active || Quiet || World.world == null || BoatLedger.All.Count == 0 ||
            !PlayerConfig.optionBoolEnabled("marks_boats")) return;
        _markSmall ??= SpriteTextureLoader.getSprite("civ/icons/minimap_boat_small");
        if (_markSmall == null) return;
        double now = World.world.getCurWorldTime();
        int created = 0;
        foreach (BoatLedger.Voyage voyage in BoatLedger.All)
        {
            if (!voyage.trading || voyage.home == null || voyage.home.isRekt() || voyage.home.kingdom == null) continue;
            Vector2 at = BoatLedger.Position(voyage, now, out _, out _);
            if (at == Vector2.zero || !Visible(at)) continue;
            // 同原版：池子里现成的用完后，一帧至多新建三个
            if (!pAsset.group_system.is_within_active_index && ++created > 3) break;
            Kingdom kingdom = voyage.home.kingdom;
            QuantumSprite quantum = QuantumSpriteLibrary.drawQuantumSprite(pAsset, at, null, kingdom, voyage.home);
            quantum.setSprite(DynamicSprites.getIcon(_markSmall, kingdom?.getColor()));
        }
    }
}
