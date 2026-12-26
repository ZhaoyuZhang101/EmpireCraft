using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.System;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 照原版画人物表里的人(没有实体的虚拟族人、故人，见 GeneralSystems/People/People)：原版头像只吃一份纯数据(ActorAvatarData)——
// 种族资产、亚种变异皮、性别、头型(-1 时按编号散列)、表型与肤色深浅、国色、君主冠、智者……原版调试头像窗口就是凭空这样画的。
// 国已经没了的(故人)用一种中性的国色；做过君主的戴冠
public static class PersonAvatar
{
    private const int AdultAge = 16;
    private static bool _warned;

    public static bool Load(UnitAvatarLoader loader, Person person)
    {
        if (loader == null || string.IsNullOrEmpty(person?.species)) return false;
        ActorAsset asset = AssetManager.actor_library.get(person.species);
        if (asset == null) return false;
        try
        {
            SubspeciesTrait skin = string.IsNullOrEmpty(person.skin) ? null : AssetManager.subspecies_traits.get(person.skin);
            // 衣服：记下的国色(国亡了也还在)，其次现在所属的国，都没有用最素的那种国色
            ColorAsset color = (!string.IsNullOrEmpty(person.color) ? AssetManager.kingdom_colors_library?.get(person.color) : null) ??
                               (person.kingdom > 0 ? World.world?.kingdoms?.get(person.kingdom)?.getColor() : null) ?? Neutral();
            var data = new ActorAvatarData();
            data.setData(asset, skin, person.sex, person.Seed, person.head, null, person.phenotype, person.shade, color,
                pIsEgg: false, pIsKing: person.ruled, pIsWarrior: false, pIsWise: person.traits?.Contains("wise") == true,
                pEggAsset: null, pIsAdult: Adult(person), pIsLying: false, pIsTouchingLiquid: false, pIsInsideBoat: false,
                pIsHovering: false, pIsImmovable: false, pIsUnconscious: false, pIsStopIdleAnimation: false, pItemPath: null,
                pActorHash: (int)(person.id ^ (person.id >> 32)), pStatuses: Array.Empty<string>(), pGameplayStatuses: null);
            loader.load(data);
            RealFaces.Show(loader, person);
            return true;
        }
        catch (Exception exception)
        {
            // 载到一半抛的：原版每帧按动画帧数取模，帧表空着会除零——当成静止图
            loader._animated = false;
            loader._show_item = false;
            if (!_warned)
            {
                _warned = true;
                NeoModLoader.services.LogService.LogWarning(
                    $"[EmpireCraft][头像] 人物表里的 {person.name}(种族 {person.species})画不出来，改用通用图标(本局只记一次): {exception.Message}");
            }
            return false;
        }
    }

    // 人物表里没有这个人(或记的长相画不出来)时凭族谱身份临时拼一份长相：种族按族谱记的，没记的按所在城、本族祖籍城的国，
    // 都没有当人族；脸按编号散列(同一个人每回一样)。只用来画头像，不进人物表
    public static Person Synth(long actorId, PersonalClanIdentity identity, bool alive)
    {
        string species = identity?.species;
        if (string.IsNullOrEmpty(species) || AssetManager.actor_library.get(species) == null)
        {
            City city = null;
            if (identity != null && identity.virtual_city_id > 0) city = World.world?.cities?.get(identity.virtual_city_id);
            SpecificClan clan = identity?._specificClan;
            if (city == null && clan != null && clan.ancestral_city_id > 0) city = World.world?.cities?.get(clan.ancestral_city_id);
            species = city?.kingdom?.getSpecies();
        }
        if (string.IsNullOrEmpty(species) || AssetManager.actor_library.get(species) == null) species = "human";
        long id = actorId > 0 ? actorId : identity?.id ?? 1L;
        return new Person
        {
            id = id, seed = id, species = species, sex = identity?.sex ?? ActorSex.Male, identity = identity?.id ?? -1L,
            death = alive ? -1d : 0d
        };
    }

    // 成年没有：按生年算到今天(故人算到卒年)；不知道生年的当成年人
    private static bool Adult(Person person)
    {
        if (person.birth < 0d || World.world == null) return true;
        double end = person.death >= 0d ? person.death : World.world.getCurWorldTime();
        return (end - person.birth) / 60d >= AdultAge;
    }

    private static ColorAsset _neutral;

    // 最素的国色：饱和度最低的那种(以前取表里头一种，是红色，故人一律穿红)
    private static ColorAsset Neutral()
    {
        if (_neutral != null) return _neutral;
        var colors = AssetManager.kingdom_colors_library?.list;
        if (colors == null || colors.Count == 0) return null;
        float best = float.MaxValue;
        foreach (ColorAsset color in colors)
        {
            if (color == null || string.IsNullOrEmpty(color.color_main)) continue;
            if (!ColorUtility.TryParseHtmlString(color.color_main, out Color main)) continue;
            Color.RGBToHSV(main, out _, out float saturation, out _);
            if (saturation >= best) continue;
            best = saturation;
            _neutral = color;
        }
        return _neutral ??= colors[0];
    }
}
