using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
#if !EC_SERVER
using UnityEngine;
#endif

namespace EmpireCraft.Scripts.Terminal;

// 手机上的特质格(同游戏里的特质格：内凹小方格 + 原版特质图标)：人物 JSON 只带特质编号(traits)，
// 主线程备状态时把用到的特质图标拷成 PNG、名字说明加成写成一小段 JSON 存着；网络线程从存着的里取：
// GET /trait/<编号>.png、GET /trait/<编号>.json。图标不涉机密，同国旗不验令牌。
// 独立服务器没有贴图，只给名字说明(手机拿不到图就写字)。
public static partial class TerminalHost
{
    private const int MaxPersonTraits = 24;
    private static readonly ConcurrentDictionary<string, byte[]> TraitPngs = new();
    private static readonly ConcurrentDictionary<string, string> TraitInfos = new();

    // 一个人的特质编号：lead(资质、名将名臣、科名)在前，其余照身上的次序；没有的、重复的不算
    internal static JArray TraitIds(PersonView person, IEnumerable<string> lead = null)
    {
        var ids = new JArray();
        var seen = new HashSet<string>();
        IEnumerable<string> all = (lead ?? Enumerable.Empty<string>()).Concat(person.Exists ? person.Traits() : Enumerable.Empty<string>());
        foreach (string id in all)
        {
            if (string.IsNullOrEmpty(id) || !seen.Add(id) || !PrepareTrait(id)) continue;
            ids.Add(id);
            if (ids.Count >= MaxPersonTraits) break;
        }
        return ids;
    }

    // 君主资质对应的特质(中平、冲龄没有)
    internal static string GradeTrait(PersonView ruler) => RulerQualitySystem.Of(ruler) switch
    {
        RulerQualitySystem.Grade.Wise => RulerQualitySystem.Wise,
        RulerQualitySystem.Grade.Weak => RulerQualitySystem.Weak,
        RulerQualitySystem.Grade.Fatuous => RulerQualitySystem.Fatuous,
        RulerQualitySystem.Grade.Dissolute => RulerQualitySystem.Dissolute,
        RulerQualitySystem.Grade.Tyrant => RulerQualitySystem.Tyrant,
        _ => null
    };

    // 名字旁的特质格：名将名臣(按档位)、最高科名。游戏里同宗族窗(SpecificClanWindow.BadgeTraits)；独立服务器没有窗口，照它的取法
    internal static List<string> BadgeTraitIds(PersonalClanIdentity person, PersonView view)
    {
#if EC_SERVER
        var traits = new List<string>();
        TalentRecord talent = person != null && person.actor_id > 0 ? FamousTalentSystem.OfActorId(person.actor_id) : null;
        if (talent != null && talent.rank != TalentRank.None) traits.Add(FamousTalentSystem.TraitOf(talent.kind, talent.rank));
        if (person != null)
            foreach (string id in new[] { "jingshi", "gongshi", "juren" })
                if (view.HasTrait(id) || (person.educationLevel ?? "").Contains("trait_" + id))
                {
                    traits.Add(id);
                    break;
                }
        return traits;
#else
        return EmpireCraft.Scripts.UI.Windows.SpecificClanWindow.BadgeTraits(person, view);
#endif
    }

    // 主线程：这个特质的图标与说明备好没有，没备的现在备；特质不存在给 false
    private static bool PrepareTrait(string id)
    {
        if (TraitInfos.ContainsKey(id)) return true;
        ActorTrait trait = AssetManager.traits?.get(id);
        if (trait == null) return false;
#if EC_SERVER
        // 独立核心没有原版的语言文件：叫不出名字的原版特质不显示，免得露出编号
        if (!LM.Has("trait_" + id)) return false;
#endif
        var info = new JObject
        {
#if EC_SERVER
            ["n"] = TerminalIntel.Strip(LM.Has("trait_" + id) ? LM.Get("trait_" + id) : id),
            ["d"] = TerminalIntel.Strip(LM.Has("trait_" + id + "_info") ? LM.Get("trait_" + id + "_info") : ""),
#else
            ["n"] = TerminalIntel.Strip(trait.getTranslatedName() ?? id),
            ["d"] = TerminalIntel.Strip(trait.getTranslatedDescription() ?? ""),
#endif
            ["tone"] = trait.type == TraitType.Positive ? "g" : trait.type == TraitType.Negative ? "b" : "n"
        };
#if !EC_SERVER
        string bonus = TraitBonus(trait);
        if (!string.IsNullOrEmpty(bonus)) info["bon"] = bonus;
        try
        {
            if (TraitIconPng(trait.getSprite()) is byte[] png)
            {
                TraitPngs[id] = png;
                info["img"] = true;
            }
        }
        catch (Exception)
        {
            // 拷不出图就只写字
        }
#endif
        TraitInfos[id] = info.ToString(Formatting.None);
        return true;
    }

#if !EC_SERVER
    // 加成一行：寿命 +10 · 寿命倍率 +30%(不显示的属性不写)
    private static string TraitBonus(ActorTrait trait)
    {
        List<BaseStatsContainer> list = trait.base_stats?.getList();
        if (list == null) return null;
        var parts = new List<string>();
        foreach (BaseStatsContainer stat in list)
        {
            if (stat == null || Math.Abs(stat.value) < 0.0001f) continue;
            BaseStatAsset asset = AssetManager.base_stats_library?.get(stat.id);
            if (asset == null || asset.hidden) continue;
            float value = stat.value * asset.tooltip_multiply_for_visual_number;
            bool percent = asset.show_as_percents;
            if (percent) value *= 100f;
            string number = (value > 0 ? "+" : "") + (Math.Abs(value - Math.Round(value)) < 0.05f ? ((int)Math.Round(value)).ToString() : value.ToString("0.#"));
            parts.Add(TerminalIntel.Strip(LocalizedTextManager.getText(asset.getLocaleID())) + " " + number + (percent ? "%" : ""));
        }
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    // 特质图标拷成 PNG(原版贴图多半不可读：先拷到渲染贴图上再读回，同 KingdomFlagSystem.ReadSprite)
    private static byte[] TraitIconPng(Sprite sprite)
    {
        if (sprite == null || sprite.texture == null) return null;
        Rect rect = sprite.textureRect;
        int width = Mathf.RoundToInt(rect.width), height = Mathf.RoundToInt(rect.height);
        if (width <= 0 || height <= 0) return null;
        Texture2D source = sprite.texture;
        RenderTexture target = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture before = RenderTexture.active;
        Texture2D copy = null;
        try
        {
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(Mathf.RoundToInt(rect.x), Mathf.RoundToInt(rect.y), width, height), 0, 0);
            copy.Apply(false);
            return ImageConversion.EncodeToPNG(copy);
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
            if (copy != null) UnityEngine.Object.Destroy(copy);
        }
    }
#endif

    // 网络线程：GET /trait/<编号>.png | .json
    private static TerminalServer.Reply? TraitReply(string method, string path)
    {
        if (method != "GET" || !path.StartsWith("/trait/", StringComparison.Ordinal)) return null;
        if (path.EndsWith(".png", StringComparison.Ordinal))
            return TraitPngs.TryGetValue(path.Substring(7, path.Length - 11), out byte[] png)
                ? new TerminalServer.Reply { Status = 200, Type = "image/png", Body = png, MaxAge = 86400 }
                : TerminalServer.Reply.Error(404, "no_trait");
        if (path.EndsWith(".json", StringComparison.Ordinal))
            return TraitInfos.TryGetValue(path.Substring(7, path.Length - 12), out string info)
                ? TerminalServer.Reply.Json(info)
                : TerminalServer.Reply.Error(404, "no_trait");
        return null;
    }
}
