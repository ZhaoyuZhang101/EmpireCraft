using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 质子(群友 2026-11-22 "某国闻大军压境，惊惧不已……朝贡/附庸/送质子，质子为继承人，居住在都城")：
//   · 兵临城下称臣的(见 WarMuster)、打输了被迫称臣纳贡或收作附庸的(见 WarGoalSystem 和约)，把储君送到宗主都城为质；
//     没立储的送君主最年长的儿女，膝下无人就不送；
//   · 质子在一天，这一国不求独立(FeudalVassalService.CanSeekIndependence)、不自行退出朝贡(KingdomBehCheckEmpire)；
//   · 质子回国即位：久居上国，在位头 AmityYears 年照旧不求独立、不退出朝贡；
//   · 质子身故、宗属关系没了(宗主亡国、被放、改换门庭)：质约作废，不再补送——质子只管得住一代人。
//   质子只是记在这一国的数据里(谁、在谁那里、哪年送的)，人不搬家：纯净地图下人物本来就不在地图上，
//   搬了反倒牵动继承(储君要在本国才立得上)。
//   质子按人认(2026-12-01 第 5 期，用户定)：记族谱身份(hostage_identity)，送质不落成——没有实体的储君、子女照样入质，
//   人并回人口(转成虚拟族人)不作废，质子身故才作废；名字、生平按人物视图(PersonView)读写。
//   旧档只记了单位编号的按编号认回族谱身份补上
public static class HostageSystem
{
    public const int AmityYears = 10;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    // 眼下的宗主：封建附庸的领主，或朝贡的那个帝国的中央
    private static Kingdom Lord(Kingdom subject) =>
        FeudalVassalService.GetOverlord(subject) ?? subject.GetTakenAllianceEmpire()?.CoreKingdom;

    // 质子(人物视图，没有实体的也算)：族谱身份优先；旧档只记了单位编号的按编号认回，补记族谱身份。
    // 人不在世了返回的视图 Alive 为假
    private static PersonView Hostage(KingdomExtension.KingdomExtraData data)
    {
        if (data.hostage_identity <= 0 && data.hostage_actor_id < 0) return default;
        PersonView person = PersonView.Of(data.hostage_actor_id, data.hostage_identity);
        if (data.hostage_identity <= 0 && person.Identity != null) data.hostage_identity = person.Identity.id;
        return person;
    }

    // 在世：有实体的，或族谱里的虚拟族人；族谱记着在世、实体却没了又不是虚拟族人的(悬空)不算。没有族谱身份的看人物表
    private static bool Living(PersonView person) =>
        person.Identity != null ? person.Body != null || KinRoster.Virtual(person.Identity) : person.Alive;

    // 是不是这个人：有族谱身份的比族谱身份(落成、并回人口换了单位编号还是这个人)，没有的比实体
    // 同上，另一个也按人给(君主按人认：纯数据君主没有实体，见 KingdomRulers)
    private static bool Same(PersonView person, PersonView other) =>
        other.Exists && (person.Identity != null
            ? other.Identity?.id == person.Identity.id
            : person.Body != null && person.Body == other.Body);

    private static bool Same(PersonView person, Actor actor) =>
        actor?.data != null && (person.Identity != null
            ? actor.GetPersonalIdentity()?.id == person.Identity.id
            : person.Body != null && person.Body == actor);

    // 在别国为质的这个人是谁的质子(界面、个人提示用)；没有或已不在世为空的视图(Alive 为假)
    public static PersonView HostageOf(Kingdom subject)
    {
        if (!Alive(subject)) return default;
        PersonView person = Hostage(subject.GetOrCreate());
        return Living(person) ? person : default;
    }

    // 质约还管着这一国：质子在宗主那里，或质子回国即位不满 AmityYears 年
    public static bool Binds(Kingdom subject)
    {
        if (!Alive(subject) || World.world == null) return false;
        var data = subject.GetOrCreate();
        if (data.hostage_holder_id < 0L || Lord(subject)?.id != data.hostage_holder_id) return false;
        PersonView hostage = Hostage(data);
        if (Living(hostage) && !Same(hostage, subject.RulerPerson())) return true;
        double crowned = data.hostage_crowned_at;
        return crowned >= 0d && World.world.getCurWorldTime() >= crowned && Date.getYearsSince(crowned) < AmityYears;
    }

    // 入质的人：储君(没有实体的也算，不落成)；没立储的送君主最年长的子女(连族谱里的虚拟族人一起挑，不看成年——
    // 人不搬家、不落成，同储君一样不论年岁)；都不是君主本人
    private static PersonView Candidate(Kingdom subject)
    {
        PersonView king = subject.RulerPerson();
        PersonView heir = subject.GetHeirPerson();
        if (Living(heir) && !Same(heir, king)) return heir;
        if (!king.Exists) return default;
        IEnumerable<PersonView> children = KinRoster.Children(king.Identity, king.Body).Select(PersonView.Of)
            // 地图上没有族谱身份的子女(旧档)照原版亲子关系补上
            .Concat((king.Body?.getChildren(false) ?? Enumerable.Empty<Actor>())
                .Where(child => child?.data != null && !child.isRekt() && child.isAlive() && child.GetPersonalIdentity() == null)
                .Select(PersonView.Of));
        return children.Where(child => Living(child) && !Same(child, king))
            .OrderByDescending(child => child.Age).FirstOrDefault();
    }

    // 称臣时送质子；送成了返回 true
    public static bool Send(Kingdom lord, Kingdom subject)
    {
        if (!Alive(lord) || !Alive(subject) || lord == subject || World.world == null) return false;
        var data = subject.GetOrCreate();
        if (Living(Hostage(data)) && data.hostage_holder_id == lord.id) return false;
        // 储君、子女按人认，不落成(人不搬家，只记名字与生平)
        PersonView hostage = Candidate(subject);
        if (!Living(hostage)) return false;
        data.hostage_identity = hostage.Identity?.id ?? -1L;
        data.hostage_actor_id = hostage.Body?.data != null ? hostage.Body.id : -1L;
        data.hostage_holder_id = lord.id;
        data.hostage_since = World.world.getCurWorldTime();
        data.hostage_crowned_at = -1d;
        string lordName = lord.GetEmpire()?.GetEmpireName() ?? lord.GetKingdomName();
        string seat = lord.capital?.GetCityName() ?? lordName;
        string text = string.Format(LM.Get("hostage_sent_history"), subject.GetKingdomName(), hostage.Name, lordName, seat);
        EventRecorder.Record(lord, text);
        hostage.Note(string.Format(LM.Get("personal_history_hostage_sent"), lordName, seat));
        LogService.LogInfo($"[EmpireCraft][质子] {subject.GetKingdomName()} 送 {hostage.Name}{(hostage.OnMap ? "" : "(族谱)")} 入质 {lordName}");
        return true;
    }

    private static void Clear(KingdomExtension.KingdomExtraData data)
    {
        data.hostage_actor_id = -1L;
        data.hostage_identity = -1L;
        data.hostage_holder_id = -1L;
        data.hostage_since = -1d;
        data.hostage_crowned_at = -1d;
    }

    // 每年(见 RoyalHouseSystem.Tick)：质子即位、身故、宗属关系没了
    public static void Yearly()
    {
        if (World.world?.kingdoms == null) return;
        foreach (Kingdom subject in World.world.kingdoms.list.ToList())
        {
            if (!Alive(subject)) continue;
            var data = subject.GetOrCreate();
            if (data.hostage_holder_id < 0L) continue;
            try
            {
                Kingdom lord = Lord(subject);
                PersonView hostage = Hostage(data);
                if (lord == null || lord.id != data.hostage_holder_id)
                {
                    // 宗属关系没了：放归
                    if (Living(hostage)) hostage.Note(LM.Get("personal_history_hostage_released"));
                    Clear(data);
                    continue;
                }
                if (data.hostage_crowned_at >= 0d)
                {
                    if (World.world.getCurWorldTime() < data.hostage_crowned_at || Date.getYearsSince(data.hostage_crowned_at) >= AmityYears)
                        Clear(data);
                    continue;
                }
                // 质子身故才作废(并回人口、转成虚拟族人的照样在质；族谱悬空的算不在了)
                if (!Living(hostage))
                {
                    Clear(data);
                    continue;
                }
                if (!Same(hostage, subject.RulerPerson())) continue;
                // 质子回国即位
                data.hostage_crowned_at = World.world.getCurWorldTime();
                string lordName = lord.GetEmpire()?.GetEmpireName() ?? lord.GetKingdomName();
                EventRecorder.Record(lord, string.Format(LM.Get("hostage_crowned_history"), hostage.Name, lordName, subject.GetKingdomName()));
                hostage.Note(string.Format(LM.Get("personal_history_hostage_crowned"), lordName));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][质子] {subject.GetKingdomName()} 年度结算失败: {exception.Message}");
            }
        }
    }
}
