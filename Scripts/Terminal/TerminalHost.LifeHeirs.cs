using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 身份玩法的家业传承(用户 2026-12-16 "我可以接替, 比如把家产继承给自己的子嗣, 死后直接跳转到子嗣的身份去"，底子见 TerminalHost.Life)：
//   · 生前：立继承人、教养、先交割一份家财；也可以就此传家，席位当下就转给他；
//   · 死后：先给一屏功过(Elegy)，席位自己跳到子嗣身上——立了谁就是谁；没立的，子在君位的先认，再按长幼，子女都没有看孙辈；
//   · 家财、部曲、党羽、人望、仇怨人情照 LifeStories.json 的成数留给他；皇子、世家、边将的家财由各自的接班办过了，不重复给；
//   · 丢了君位、人还在的，接着做这个人(闲居)，不用重新挑人；绝嗣的回选人页，同族先列出来。
public static partial class TerminalHost
{
    private static List<PersonView> LifeChildren(PersonalClanIdentity self) =>
        KinRoster.Children(self).Where(child => child is { is_alive: true }).Select(PersonView.Of).Where(child => child.Alive)
            .OrderByDescending(child => child.Male).ThenByDescending(child => child.Age).ToList();

    // 各席位自己也记着立的嗣子：这边没立就认那边的
    private static long LifeNamedHeir(long kin) =>
        LifeBook.Records.TryGetValue(kin, out LifeRecord record) && record.heir > 0 ? record.heir
            : PrinceBook.Records.TryGetValue(kin, out PrinceRecord p) && p.successor > 0 ? p.successor
            : GentryBook.Records.TryGetValue(kin, out GentryRecord g) && g.successor > 0 ? g.successor
            : GeneralBook.Records.TryGetValue(kin, out GeneralRecord j) ? j.successor : -1L;

    private static PersonView LifeHeirOf(PersonalClanIdentity dead, Seat seat)
    {
        bool Free(PersonView person) => person.Alive && person.Identity != null && !LifeTaken(person.Identity.id, seat);
        PersonView named = LifeOf(LifeNamedHeir(dead.id));
        if (Free(named)) return named;
        List<PersonView> children = LifeChildren(dead);
        PersonView throned = children.FirstOrDefault(child => Free(child) && RulingRealm(child) != null);
        if (throned.Exists) return throned;
        PersonView child = children.FirstOrDefault(Free);
        if (child.Exists) return child;
        // 子女都不在了：孙辈
        return KinRoster.Children(dead).SelectMany(son => LifeChildren(son)).FirstOrDefault(Free);
    }

    // 席位上的人换了(身故、失位、接班)：该传的传，该接着做的接着做
    private static void LifePassed(Seat seat, long now)
    {
        long old = seat.LifeSeen;
        if (old <= 0)
        {
            seat.LifeSeen = now;
            return;
        }
        PersonalClanIdentity gone = SpecificClanManager.getPerson(old);
        if (gone == null)
        {
            seat.LifeSeen = now;
            return;
        }
        if (now > 0)
        {
            // 席位自己的接班办过了(皇子、世家、边将的嗣子)：补上人情、部曲与功过
            if (!gone.is_alive && LifeKinship(gone, now)) LifeInherit(seat, gone, LifeOf(now), seat.LifeSeenSeat != "own");
            seat.LifeSeen = now;
            return;
        }
        if (gone.is_alive)
        {
            // 流官离任等改派：等着
            if (seat.VacantReason == "transfer") return;
            PersonView me = PersonView.Of(gone);
            // 丢了位子、亡了国，人还在：接着做他。自己退席的(none)不跟
            if (seat.VacantReason is "deposed" or "fallen" && LifeRoute(seat, me))
            {
                seat.LifeWait = int.MinValue;
                string text = string.Format(LM.Get("life_log_fallen"), me.Name);
                if (LifeBook.Of(me) is { } record) LifeLog(record, text);
                Notify(seat, text, "court");
                seat.LifeSeen = LifeKinOf(seat);
                return;
            }
            seat.LifeSeen = -1;
            return;
        }
        if (seat.VacantReason != "dead")
        {
            seat.LifeSeen = -1;
            return;
        }
        PersonView heir = LifeHeirOf(gone, seat);
        // 君主刚驾崩、新君还没立：等几个月，儿子坐上了就跟着坐上
        if (seat.LifeSeenSeat == "ruler" && heir.Exists && RulingRealm(heir) == null)
        {
            int month = MonthNow();
            if (seat.LifeWait == int.MinValue) seat.LifeWait = month;
            Kingdom realm = World.world.kingdoms.get(Legacies.TryGetValue(seat, out Legacy legacy) ? legacy.RealmId : -1L);
            if (realm?.data != null && !realm.isRekt() && !realm.HasRulerPerson() && month - seat.LifeWait < LifeStoryRules.Config.wait_heir_months) return;
        }
        seat.LifeWait = int.MinValue;
        if (heir.Exists && LifeRoute(seat, heir))
        {
            LifeInherit(seat, gone, LifeOf(heir.Identity.id), seat.LifeSeenSeat != "own");
            seat.LifeSeen = LifeKinOf(seat);
            return;
        }
        // 绝嗣：功过照样给一屏，同族列在选人页最上头
        seat.Elegy = LifeElegy(gone, default, 0);
        seat.LifeKindred.Clear();
        seat.LifeKindred.AddRange(KinRoster.Siblings(gone).Concat(KinRoster.Lineage(gone._specificClan)).Where(kin => kin is { is_alive: true } && kin.id != old)
            .Select(kin => kin.id).Distinct().Take(6));
        seat.LifeSeen = -1;
    }

    private static bool LifeKinship(PersonalClanIdentity gone, long kin) =>
        LifeNamedHeir(gone.id) == kin || KinRoster.Children(gone).Any(child => child.id == kin || KinRoster.Children(child).Any(grand => grand.id == kin));

    // 家业过手。money：家财还没办过(君主、官员、后宫、城主)
    private static void LifeInherit(Seat seat, PersonalClanIdentity gone, PersonView heir, bool money)
    {
        LifeStoryConfig c = LifeStoryRules.Config;
        LifeRecord kid = LifeBook.Of(heir);
        if (kid == null) return;
        PersonView dead = PersonView.Of(gone);
        int left = money ? LifeStoryRules.Keep(Math.Max(0L, dead.Money), c.estate_keep) : 0;
        if (left > 0) heir.AddMoney(left);
        if (LifeBook.Records.TryGetValue(gone.id, out LifeRecord old))
        {
            kid.retinue += LifeStoryRules.Keep(old.retinue, c.retinue_keep);
            kid.estate += old.estate;
            kid.allies = Mathf.Clamp(kid.allies + old.allies * c.allies_keep, 0f, 100f);
            kid.fame = Mathf.Clamp(kid.fame + old.fame * c.fame_keep, 0f, 100f);
            foreach (KeyValuePair<long, float> pair in old.feel)
                if (pair.Key != heir.Identity.id && LifeOf(pair.Key).Alive)
                    kid.feel[pair.Key] = Mathf.Clamp(LifeFeeling(kid, pair.Key) + pair.Value * c.feeling_keep, -100f, 100f);
            // 上一辈的恩怨记得的也接过来(写明是先人的事)
            foreach (LifeMemory memory in old.memories.Where(memory => Math.Abs(memory.delta) >= 10 && memory.who != heir.Identity.id).Take(6))
                kid.memories.Add(new LifeMemory { who = memory.who, text = string.Format(LM.Get("life_mem_elder"), dead.Name, memory.text), delta = memory.delta / 2, year = memory.year });
            old.retinue = old.estate = 0;
        }
        string text = string.Format(LM.Get("life_log_inherit"), dead.Name);
        LifeLog(kid, text);
        Notify(seat, text, "court");
        seat.Elegy = LifeElegy(gone, heir, left);
    }

    // 身后那一屏：是谁、活了多少岁、走过哪些身份、做过几件事、留给谁多少
    private static JObject LifeElegy(PersonalClanIdentity gone, PersonView heir, int money)
    {
        PersonView dead = PersonView.Of(gone);
        LifeBook.Records.TryGetValue(gone.id, out LifeRecord record);
        var json = new JObject
        {
            ["kin"] = gone.id.ToString(), ["name"] = dead.Name, ["age"] = Math.Max(0, dead.Age),
            ["look"] = LookText(dead.Male, Math.Max(16, dead.Age), record?.role is "emperor" or "king" ? record.role : record?.role == "general" ? "general" : "commoner", dead.Kingdom),
            ["renown"] = dead.Renown, ["fame"] = Mathf.RoundToInt(record?.fame ?? 0f), ["deeds"] = record?.deeds ?? 0, ["money"] = money,
            ["walks"] = new JArray((record?.walks ?? new List<string>()).Select(role => (object)LM.Get("life_role_" + role)).ToArray()),
            ["log"] = new JArray((record?.log ?? new List<string>()).Take(6).Cast<object>().ToArray())
        };
        if (heir.Exists)
            json["heir"] = new JObject { ["kin"] = heir.Identity.id.ToString(), ["name"] = heir.Name, ["age"] = Math.Max(0, heir.Age), ["look"] = Look(heir, heir.Kingdom) };
        return json;
    }

    // 绝嗣以后选人页上先列的同族
    private static JArray LifeKindredJson(Seat seat)
    {
        seat.LifeKindred.RemoveAll(kin => !LifeOf(kin).Alive);
        return new JArray(seat.LifeKindred.Select(kin =>
        {
            PersonView person = LifeOf(kin);
            return LifeRow(seat, person, "idle", person.Kingdom, NameOf(person.Kingdom), false);
        }));
    }

    // ───────── 家里 ─────────
    private static JObject LifeFamilyJson(LifeScene scene)
    {
        LifeStoryConfig c = LifeStoryRules.Config;
        LifeRecord record = scene.Record;
        PersonView next = LifeHeirOf(scene.Me.Identity, scene.Seat);
        long named = LifeNamedHeir(scene.Me.Identity.id), throne = scene.Realm?.GetHeirPerson().Identity?.id ?? -1L;
        return new JObject
        {
            ["next"] = next.Exists ? next.Identity.id.ToString() : "", ["teach"] = c.teach_money, ["give"] = LifeGift(scene), ["keep"] = Mathf.RoundToInt(c.estate_keep * 100f),
            ["kids"] = new JArray(LifeChildren(scene.Me.Identity).Take(10).Select(child =>
            {
                long kin = child.Identity.id;
                LifeBook.Records.TryGetValue(kin, out LifeRecord kid);
                return new JObject
                {
                    ["kin"] = kin.ToString(), ["name"] = child.Name, ["age"] = Math.Max(0, child.Age), ["male"] = child.Male, ["look"] = Look(child, scene.Realm),
                    ["heir"] = kin == named, ["throne"] = kin == throne, ["given"] = record.given.TryGetValue(kin, out int given) ? given : 0,
                    ["stats"] = new JArray(LifeTalents(child, kid).Cast<object>().ToArray()), ["taken"] = LifeTaken(kin, scene.Seat)
                };
            }))
        };
    }

    // 一回交割多少：私囊的四分之一，至少一百
    private static int LifeGift(LifeScene scene) => Math.Max(100, (int)Math.Min(int.MaxValue / 2, scene.Me.Money / 4));

    private static void LifeFamily(LifeScene scene, string what, long kin, string choice)
    {
        LifeStoryConfig c = LifeStoryRules.Config;
        LifeRecord record = scene.Record;
        PersonView child = LifeChildren(scene.Me.Identity).FirstOrDefault(found => found.Identity.id == kin);
        if (!child.Alive) return;
        string text;
        switch (what)
        {
            case "heir":
                record.heir = kin;
                // 各席位自己的接班也照这个人办
                if (PrinceBook.Records.TryGetValue(record.id, out PrinceRecord p)) p.successor = kin;
                if (GentryBook.Records.TryGetValue(record.id, out GentryRecord g)) g.successor = kin;
                if (GeneralBook.Records.TryGetValue(record.id, out GeneralRecord j)) j.successor = kin;
                text = string.Format(LM.Get("life_fam_heir"), child.Name);
                break;
            case "give":
                int money = LifeGift(scene);
                if (scene.Me.Money < money) return;
                scene.Me.AddMoney(-money);
                child.AddMoney(money);
                record.given[kin] = (record.given.TryGetValue(kin, out int before) ? before : 0) + money;
                text = string.Format(LM.Get("life_fam_give"), child.Name, money);
                break;
            case "teach":
                int index = Array.IndexOf(LifeStatKeys, choice);
                if (index < 0 || record.ap <= 0 || scene.Me.Money < c.teach_money) return;
                scene.Me.AddMoney(-c.teach_money);
                record.ap--;
                LifeTeach(child, LifeBook.Of(child), index, c.teach_gain);
                text = string.Format(LM.Get("life_fam_teach"), child.Name, LM.Get("life_g_" + choice));
                break;
            default:
                // 传家：人还在，席位先转给子嗣(在位之君要先退位，不走这里)
                if (scene.Seat.Held || LifeTaken(kin, scene.Seat)) return;
                int half = (int)Math.Min(int.MaxValue / 2, scene.Me.Money / 2);
                if (half > 0)
                {
                    scene.Me.AddMoney(-half);
                    child.AddMoney(half);
                }
                LifeRecord kid = LifeBook.Of(child);
                kid.retinue += record.retinue / 2;
                record.retinue -= record.retinue / 2;
                kid.estate += record.estate;
                record.estate = 0;
                text = string.Format(LM.Get("life_fam_handover"), scene.Me.Name, child.Name);
                LifeLog(record, text);
                LifeLog(kid, text);
                scene.Seat.LifeSeen = -1;
                LifeRoute(scene.Seat, child);
                Notify(scene.Seat, text, "court");
                return;
        }
        LifeLog(record, text);
        Notify(scene.Seat, text, "court");
    }
}
