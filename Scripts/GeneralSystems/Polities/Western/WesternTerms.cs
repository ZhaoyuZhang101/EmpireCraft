using System.Collections.Generic;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方的法理叫法(用户 2026-12-10 "把西方的王国法理、帝国法理改叫公爵领、王国")：
//   王国法理 → 公爵领，帝国法理 → 王国(爵级四层见 WesternTitles)。语言文件只有一套通用说法，
//   界面上认得出是哪块法理、哪国的地方，按它的文化线(Roma)当场换词；编辑器、神力这些通用工具照旧说法理。
public static class WesternTerms
{
    // 先换王国法理(占位)，再换帝国法理，免得"帝国法理→王国"又被当成王国法理换掉
    private const string Slot = "\u0001";
    private static readonly (string from, string to)[] First =
    {
        ("王国法理", Slot + "zh"), ("王國法理", Slot + "zt"),
        ("Kingdom titles", Slot + "EN2"), ("kingdom titles", Slot + "en2"),
        ("Kingdom title", Slot + "EN1"), ("kingdom title", Slot + "en1"),
        ("Royal titles", Slot + "EN2"),
    };
    private static readonly (string from, string to)[] Second =
    {
        ("帝国法理", "王国"), ("帝國法理", "王國"),
        ("Imperial titles", "Kingdoms"), ("imperial titles", "kingdoms"),
        ("Imperial title", "Kingdom"), ("imperial title", "kingdom"),
        ("Imperial cores", "Kingdoms"), ("imperial cores", "kingdoms"),
        ("Imperial core", "Kingdom"), ("imperial core", "kingdom"),
    };
    private static readonly (string from, string to)[] Third =
    {
        (Slot + "zh", "公爵领"), (Slot + "zt", "公爵領"),
        (Slot + "EN2", "Duchies"), (Slot + "en2", "duchies"),
        (Slot + "EN1", "Duchy"), (Slot + "en1", "duchy"),
    };

    public static string Text(string text, bool western)
    {
        if (!western || string.IsNullOrEmpty(text)) return text;
        foreach (var (from, to) in First) text = text.Replace(from, to);
        foreach (var (from, to) in Second) text = text.Replace(from, to);
        foreach (var (from, to) in Third) text = text.Replace(from, to);
        return text;
    }

    public static string Get(string key, bool western) => Text(LM.Get(key), western);

    // 只收文本键的地方(提示框的行名、标题小字)：登记一个西方说法的键
    public static string Key(string key, bool western)
    {
        if (!western) return key;
        string text = Get(key, true);
        if (text == LM.Get(key)) return key;
        string westKey = key + "__west";
        if (!LM.Has(westKey) || LM.Get(westKey) != text) LM.AddToCurrentLocale(westKey, text);
        return westKey;
    }

    public static bool IsWesternCulture(string culture) =>
        !string.IsNullOrWhiteSpace(culture) && InstitutionSystem.GetCultureLine(culture) == RealmNamingSystem.WesternLine;

    public static bool Western(KingdomTitle title) =>
        title?.data != null && IsWesternCulture(CultureService.GetEffectiveTitleCulture(title));

    public static bool Western(EmpireCore core) => core != null && IsWesternCulture(core.default_culture);

    public static bool Western(Kingdom kingdom) => RealmNamingSystem.IsWestern(kingdom);

    public static bool Western(Empire empire) => empire?.CoreKingdom != null && RealmNamingSystem.IsWestern(empire.CoreKingdom);

    public static bool Western(City city) => city?.data != null && IsWesternCulture(CultureService.GetMainCulture(city, false));
}
