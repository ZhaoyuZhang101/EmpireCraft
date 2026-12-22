using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 殉国与不仕新朝(用户 2026-12-22 "继续做剩下几条末年设定")：
//   · 殉国：一朝亡了(帝国解散，或被篡易姓，见 EmpireFormationService.OnEmpireDissolving、Empire 的篡位那段)，
//     朝中正直之臣几成、宽厚之臣少几成殉国，写进生平(列传)，史书记一笔；
//   · 不仕新朝：那时的城都记作前朝故地。此后若干年(逐年淡去)：在别家手里的故地忠诚扣几分；故地的官缺推不出新人的机会
//     (名士不肯出仕，见 OfficeSelector)。前朝一脉复国、回到同宗手里的不算。
// 算法的数在 LateDynastyRules.json 的 loyalist 一节
public static class LoyalistSystem
{
    private const string Tag = "[EmpireCraft][遗民]";
    private static LateDynastyRules.LoyalistRules Rules => LateDynastyRules.Config.loyalist;

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    #region 亡国之时

    // 一朝亡了：clan 是亡了的皇族；usurper 是篡位的新君(不殉，没有为空)
    public static void OnFall(Empire empire, SpecificClan clan, Actor usurper = null)
    {
        if (!Rules.enabled || empire?.data == null || clan == null || World.world == null || !DynasticCycleSystem.Applies(empire)) return;
        try
        {
            string dynasty = empire.GetEmpireName();
            Martyrs(empire, dynasty, usurper);
            Remember(empire, clan);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} {empire.GetEmpireName()} 亡国记事失败: {exception.Message}");
        }
    }

    private static void Martyrs(Empire empire, string dynasty, Actor usurper)
    {
        var seen = new HashSet<long>();
        var people = new List<PersonView>();
        void Consider(PersonView person)
        {
            if (!person.Alive || !person.Adult || person.IsKing || usurper != null && person.Body == usurper) return;
            long key = person.Identity?.id ?? person.Id;
            if (seen.Add(key)) people.Add(person);
        }
        foreach (OfficeObject office in empire.data.centerOffice?.GetAllOffices(empire) ?? new List<OfficeObject>())
            if (office != null) Consider(office.GetHolder());
        foreach (PersonView person in CourtSystem.CouncilPeople(empire)) Consider(person);
        var martyrs = new List<string>();
        string cause = string.Format(LM.Get("death_cause_martyr"), dynasty);
        foreach (PersonView person in people)
        {
            if (martyrs.Count >= Rules.martyr_max) break;
            float chance = person.HasTrait("honest") ? Rules.martyr : person.HasTrait("kind") ? Rules.martyr_kind : 0f;
            if (chance <= 0f || UnityEngine.Random.value >= chance) continue;
            string name = person.Name;
            FactionPeople.Bio(person, string.Format(LM.Get("bio_martyr"), dynasty));
            if (person.Body != null) BiographySystem.Kill(person.Body, cause, default(PersonView));
            else if (KinRoster.Virtual(person.Identity)) VirtualGenealogySystem.Kill(person.Identity, cause, true);
            else continue;
            martyrs.Add(name);
        }
        if (martyrs.Count == 0) return;
        string text = string.Format(LM.Get("martyr_history"), dynasty,
            string.Join(LM.Get("list_separator"), martyrs.Take(4)), martyrs.Count);
        EventRecorder.Record(empire, text, default(PersonView), empire.CoreKingdom);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
        LogService.LogInfo($"{Tag} {text}");
    }

    // 那时的城都记作前朝故地
    private static void Remember(Empire empire, SpecificClan clan)
    {
        double now = World.world.getCurWorldTime();
        foreach (Kingdom kingdom in empire.kingdoms_list ?? new List<Kingdom>())
        {
            if (kingdom?.cities == null) continue;
            foreach (City city in kingdom.cities)
            {
                if (!Alive(city)) continue;
                var data = city.GetOrCreate();
                data.loyalist_clan = clan.id;
                data.loyalist_since = now;
            }
        }
    }

    #endregion

    #region 故地

    // 前朝故地亡了几年；不是故地、已过了年限、回到前朝同宗手里的为 -1
    private static float Years(City city)
    {
        if (!Rules.enabled || !Alive(city) || World.world == null) return -1f;
        var data = city.GetOrCreate();
        if (data.loyalist_clan < 0L || data.loyalist_since < 0d || World.world.getCurWorldTime() < data.loyalist_since) return -1f;
        float years = Date.getYearsSince(data.loyalist_since);
        if (years >= Rules.years) return -1f;
        SpecificClan ruling = city.kingdom?.GetEmpire()?.EmpireSpecificClan;
        SpecificClan fallen = SpecificClanManager.Get(data.loyalist_clan);
        if (ruling != null && fallen != null && SpecificClanManager.SameLineage(ruling, fallen)) return -1f;
        return years;
    }

    // 忠诚惩罚(见 EmpireCraftLoyaltyLibrary)
    public static int LoyaltyPenalty(City city)
    {
        float years = Years(city);
        return years < 0f ? 0 : -UnityEngine.Mathf.RoundToInt(Rules.LoyaltyPenalty(years));
    }

    // 故地的官缺推不出新人(见 OfficeSelector)：官职所在的城(军职看军队驻城)，否则本国都城
    public static bool Refuses(OfficeObject office, Kingdom kingdom)
    {
        if (!Rules.enabled || office == null) return false;
        City city = office.meta_object as City ?? (office.meta_object as Army)?._city ?? kingdom?.capital;
        float years = Years(city);
        return years >= 0f && UnityEngine.Random.value < Rules.RefuseChance(years);
    }

    #endregion
}
