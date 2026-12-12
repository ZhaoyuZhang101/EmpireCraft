using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 封国国君的谥号(仿春秋诸侯：国名 + 谥 + 爵，如湘文侯、湘桓公、梁孝王)：
//   帝国内世袭封国(周制、律令制等华夏政体)的国君去世时，按其一生定一个单字谥，
//   用字与帝王谥法同一套(rule_shihao_*)，同一封国内尽量不重复；实在重了加“后”(湘后文侯，仿卫后庄公)；
//   记入人物档案、个人史与事件日志。
//   谥号不补“国”字(魏文侯、齐桓公)；共和与现代政体不授谥。
public static class FeudalPosthumousSystem
{
    public static void OnRulerDied(Actor ruler, Kingdom realm, AttackType cause)
    {
        // 在位的认法：原版 king；君主改纯数据的国原版 king 是空的，看国官职上记的是不是他(见 KingdomRulers)
        if (ruler?.data == null || realm?.data == null || realm.isRekt() ||
            realm.king != ruler && !(KingdomRulers.DataMode(realm) && realm.GetOffice()?.actor_id == ruler.data.id)) return;
        try
        {
            Empire empire = realm.GetEmpire();
            if (empire == null || empire.isRekt() || realm.IsEmpire() || !empire.AllowsPosthumousNames()) return;
            if (realm.king == ruler ? string.IsNullOrEmpty(ActorExtension.HereditaryRealmRank(ruler)) : !HereditaryFief(realm)) return;
            Confer(realm, ruler.getName(), ruler.getAge(), ruler.GetPersonalIdentity(), cause);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][谥号] 封国国君定谥失败: {exception.Message}");
        }
    }

    // 没有实体的国君身故(族谱寿终、病故……，君主身故入口见 KingdomRulers.Dying)：同上，按人定谥
    public static void OnRulerDied(PersonView ruler, Kingdom realm, AttackType cause)
    {
        if (ruler.Body != null)
        {
            OnRulerDied(ruler.Body, realm, cause);
            return;
        }
        if (!ruler.Exists || realm?.data == null || realm.isRekt() || !KingdomRulers.IsRulerOf(ruler, realm)) return;
        try
        {
            Empire empire = realm.GetEmpire();
            if (empire == null || empire.isRekt() || realm.IsEmpire() || !empire.AllowsPosthumousNames()) return;
            if (!HereditaryFief(realm)) return;
            Confer(realm, ruler.Name, ruler.Age, ruler.Identity, cause);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][谥号] 封国国君定谥失败: {exception.Message}");
        }
    }

    // 世袭的封国(同 ActorExtension.HereditaryRealmRank 的口径，按国判)：帝国里的非行政区、世袭(含原版默认继承)、君位有名号
    private static bool HereditaryFief(Kingdom realm)
    {
        if (realm.IsEmpire() || !realm.IsInEmpire() || realm.IsAdministrativeKingdomType()) return false;
        LeaderSelectMethod? method = realm.GetRegime()?.GetLeaderSelectMethod();
        if (method != LeaderSelectMethod.Succession && method != LeaderSelectMethod.Default) return false;
        return !string.IsNullOrEmpty(realm.GetOffice()?.GetName(realm));
    }

    private static void Confer(Kingdom realm, string rulerName, int rulerAge, EmpireCraft.Scripts.System.PersonalClanIdentity identity, AttackType cause)
    {
        OfficeObject office = realm.GetOffice();
        if (office == null || office.regimeType != RegimeType.ZhouFeudalism && office.regimeType != RegimeType.LvLing) return;
        string rank = LM.Get(DynastyNaming.RankKey(office.regimeType, office.officeType, realm));
        string realmName = realm.GetKingdomName();
        if (string.IsNullOrWhiteSpace(rank) || string.IsNullOrWhiteSpace(realmName)) return;

        var realmData = realm.GetOrCreate();
        var used = new HashSet<string>(realmData.posthumous_used ??= new List<string>());
        int years = realm.data.timestamp_king_rule >= 0d ? Date.getYearsSince(realm.data.timestamp_king_rule) : -1;
        bool killed = cause is AttackType.Weapon or AttackType.Explosion or AttackType.Poison;
        int cities = realm.cities?.Count ?? 0;
        var decision = PosthumousNameGenerator.DecideVassal(years, rulerAge, killed, cities, used);
        string shi = LM.Get(decision.shi);
        if (string.IsNullOrWhiteSpace(shi)) return;
        // 本国先君已用过这个谥：加“后”以示区别(卫后庄公、秦后昭公)
        bool repeated = realmData.posthumous_used.Contains(shi);
        realmData.posthumous_used.Add(shi);
        string title = realmName + (repeated ? LM.Get("posthumous_later_prefix") : "") + shi + rank;

        if (identity != null)
        {
            identity.posthumous_name = title;
            identity.RecordPersonalHistory(string.Format(LM.Get("feudal_posthumous_history"), title, LM.Get(decision.reason)));
        }
        TranslateHelper.LogEventMessage(string.Format(LM.Get("feudal_posthumous_log"),
            rulerName, title, LM.Get(decision.reason)), realm);
    }
}
