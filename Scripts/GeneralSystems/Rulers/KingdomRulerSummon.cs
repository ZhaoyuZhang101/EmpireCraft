using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 要君主本人出面的事(禅让、称帝、亲征、受降、分封时的"封君"、立国、问罪……，2026-12-02 朝堂人物纯数据化第 7 期第 5 步)：
// 君主改纯数据的国(KingdomRulers.DataMode)里君主多是没有实体的纯数据人(国官职的任上者)，列候选、判身份按人认，
// 真要他办事那一刻才落成，没办成并回人口；有小人模式、古战的国照旧是原版 king 实体(Take 直接返回那个实体，fresh 为假)。写法同城主的 CityLeaderSummon
public static class KingdomRulerSummon
{
    // 君主出面：有实体的照 fit 判；纯数据的这时落成在都城(照 fit 复核，不合格的当场并回，同一件事 6 个月内不再为他落成，
    // 见 CityLeaderSummon 的冷却)。落成换了编号，国官职(连兼领的君位)、派系名单跟到新编号(见 PersonExtras.Inherit、KingdomRulers.OnRekeyed)。
    // fresh 为真表示实体是为这件事刚落成的，事办没办成都可以交给 Release 并回(并回后他照旧是君主)
    // file、line 由编译器填调用点(别手传)：fit 传空的冷却按调用点分，见下面 _rejectedBare
    public static Actor Take(Kingdom kingdom, Func<Actor, bool> fit, out bool fresh,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        fresh = false;
        PersonView ruler = kingdom.RulerPerson();
        if (!ruler.Alive) return null;
        if (ruler.Body != null) return fit == null || fit(ruler.Body) ? ruler.Body : null;
        long identityId = ruler.Identity?.id ?? -1L;
        if (identityId > 0 && Rejected(identityId, fit, file, line)) return null;
        City capital = kingdom.capital;
        Actor actor = PartyPeople.Embody(ruler, fit, out fresh, capital?.data != null && !capital.isRekt() ? capital : null);
        if (actor == null && identityId > 0) Reject(identityId, fit, file, line);
        return actor;
    }

    // 皇帝出面(帝国核心国的君主)
    public static Actor Take(EmpireCraft.Scripts.Layer.Empire empire, Func<Actor, bool> fit, out bool fresh,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        fresh = false;
        return empire?.CoreKingdom == null ? null : Take(empire.CoreKingdom, fit, out fresh, file, line);
    }

    // fit 传空的调用点(补登记、立帝国、谋划、废立……四十来处)在 CityLeaderSummon 那张表里共用(身份, 空)一个键：
    // 某位君主有一回落不成，六个月内所有传空的事一起停。这里另记一张，键里带调用点(文件、行)，这件事落不成不耽误别的事请他。
    // 带 fit 的照旧用共用的那张(键里已有 fit 是哪段判断)。月数、作废、清表同 CityLeaderSummon；不存档
    private const int RejectMonths = 6;
    private static readonly Dictionary<(long identity, string file, int line), double> _rejectedBare =
        new Dictionary<(long identity, string file, int line), double>();

    private static bool Rejected(long identityId, Func<Actor, bool> fit, string file, int line)
    {
        if (fit != null) return CityLeaderSummon.Rejected(identityId, fit);
        if (_rejectedBare.Count == 0) return false;
        var key = (identityId, file ?? "", line);
        if (!_rejectedBare.TryGetValue(key, out double at)) return false;
        // 记下的时刻比现在还晚：换了世界或读了更早的档，作废
        if (at <= World.world.getCurWorldTime() && Date.getMonthsSince(at) < RejectMonths) return true;
        _rejectedBare.Remove(key);
        return false;
    }

    private static void Reject(long identityId, Func<Actor, bool> fit, string file, int line)
    {
        if (fit != null)
        {
            CityLeaderSummon.Reject(identityId, fit);
            return;
        }
        if (_rejectedBare.Count >= 512) _rejectedBare.Clear();
        _rejectedBare[(identityId, file ?? "", line)] = World.world.getCurWorldTime();
    }

    // 为办事刚落成的君主并回人口(地图上本来就有的不动)。并回时国官职照旧留着(DataMode 下君位不要实体，见 PersonExtras)，
    // 名下的头衔本国的记回国里(见 KingdomRulers.ParkTitles)
    public static void Release(Actor actor, bool fresh) => PartyPeople.Release(actor, fresh);

    // 这人原是君主的(入继别国、被废、禅让、出奔……)，君位空出来：他君临的各国都出缺(原版 king 照原版 removeKing，走离位入口)。
    // 只想让出某一国的用 KingdomRulers.Vacate(那国)
    public static void StepDown(Actor actor)
    {
        foreach (Kingdom realm in KingdomRulers.RealmsOf(actor)) KingdomRulers.Vacate(realm);
    }
}

// 君主改纯数据以后各处要的判断(见 KingdomRulers)，同城主的 CityLeaderChecks
public static class KingdomRulerChecks
{
    // 这个实体是不是君主：原版 king 实体，或君主改纯数据的国里国官职任上者的实体(为办事落成的、读档转换时留在地图上的)——
    // 后一种 actor.isKing() 是假，"排除君主"(不拉去当兵、不任别的官、不并回……)的地方要用这个。
    // 没在任的(绝大多数人)查一次扩展数据就返回，逐人筛的地方也用得起；不新建扩展数据
    public static bool IsRulerPerson(this Actor actor)
    {
        if (actor?.data == null) return false;
        if (actor.isKing()) return true;
        if (!KingdomRulers.Active) return false;
        ActorExtension.ActorExtraData data = PersonExtras.Get(actor.data.id);
        return data != null && data.is_on_office && data.OfficeId > 0 && KingdomRulers.RealmOf(actor) != null;
    }

    // 这个实体是不是皇帝(帝国核心国的君主)：同上，认纯数据皇帝落成的实体
    public static bool IsEmperorPerson(this Actor actor)
    {
        if (actor?.data == null) return false;
        if (actor.IsEmperor()) return true;
        if (!KingdomRulers.Active) return false;
        Kingdom realm = KingdomRulers.RealmOf(actor);
        return realm != null && realm.IsEmpire() && realm.GetEmpire()?.CoreKingdom == realm;
    }
}
