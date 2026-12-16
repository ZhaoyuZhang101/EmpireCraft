#if !EC_SERVER
using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 原版每种书都有动笔的条件：本国有国王、国王有氏族、本城有城主，或作者有家庭——认的都是地图上的人。
// 纯净地图里君主、城主是纯数据，又没有家庭，于是没有一种书够条件，天下一本书都写不出来(2026-12-16)。
// 这里在原条件之外另开一条：君主是纯数据的国，按人认君主、城主，家庭、兵器不问。有小人的模式照原版
public static class BookTypeRules
{
    // 写人情世故的：有人就能写
    private static readonly HashSet<string> Stories = new(StringComparer.Ordinal) { "family_story", "love_story", "friendship_story", "fable" };
    private static readonly HashSet<string> Done = new(StringComparer.Ordinal);

    public static void Register()
    {
        if (AssetManager.book_types?.list == null) return;
        foreach (BookTypeAsset type in AssetManager.book_types.list)
        {
            BookRequirementCheck vanilla = type?.requirement_check;
            if (vanilla == null || !Done.Add(type.id)) continue;
            type.requirement_check = (author, asset) => vanilla(author, asset) || FitsData(author, asset);
        }
        LogService.LogInfo($"[EmpireCraft][藏书] {Done.Count} 种书改按人认君主城主");
    }

    private static bool FitsData(Actor author, BookTypeAsset type)
    {
        if (author?.kingdom == null || author.city == null || author.culture == null || !KingdomRulers.DataMode(author.kingdom)) return false;
        if (Stories.Contains(type.id)) return true;
        PersonView ruler = author.kingdom.RulerPerson();
        if (!ruler.Alive) return false;
        return type.id == "bad_story_about_king" ? ruler.Body != author : author.city.LeaderPerson().Alive;
    }
}
#endif
