using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 君主子女的名分(用户 2026-12-23 "为什么皇帝的子嗣没有太子这个职位""还有公主""以及皇子""藩王也不存在世子")。
// 以前只有继承顺序，界面上一律写"储君"，皇子、公主看不出来。名分照父(母)君现在的地位现算，不另存：
//   · 皇帝：册立过的储君是太子，其余是第几皇子、公主。没册立的不叫太子；秘密立储的不露名；
//   · 帝国里的封国：受朝廷册封的嗣子是世子(见 FiefHeirSystem)，其余是第几王子、郡主；周制诸侯的是公子、女公子；
//   · 藩国的朝堂(见 VassalCourt)：对外称王，照独立王国；有宗主的要受过册封才是世子；
//   · 独立王国：继承人是世子，其余是第几王子、公主。
// 叫法按文化换(见 CultureDoctrines.Key)。行政区主官、共和国、推举君主的国没有这些名分。
// 公主到了年纪另有封号(PersonalClanIdentity.princess_place，见 PrinceLineage.GrantPrincesses)，父亲不在位了也留着
public static class RoyalStyle
{
    // 名分；没有为空
    public static string Of(PersonalClanIdentity person) => Resolve(person, out _);

    // 正式的储君名分(太子、世子)；不是为空
    public static string HeirOf(PersonalClanIdentity person)
    {
        string text = Resolve(person, out bool heir);
        return heir ? text : "";
    }

    // 公主的封号("某某公主")；没封过为空
    public static string PrincessTitle(PersonalClanIdentity person) => string.IsNullOrWhiteSpace(person?.princess_place)
        ? "" : string.Format(LM.Get("royal_style_princess_titled"), person.princess_place);

    // 官职栏里没做过皇帝的人写什么：故人的谥号、太子世子、王号、公主封号、官职、皇子公主、所持的爵、世家豪族的出身，都没有写"白身"
    public static string PostOf(PersonalClanIdentity person)
    {
        if (person == null) return LM.Get("clan_no_post");
        if (!person.is_alive && !string.IsNullOrWhiteSpace(person.posthumous_name)) return person.posthumous_name;
        string style = Resolve(person, out bool heir);
        if (heir) return style;
        if (person.is_alive && HeldPeerages.DecreedOf(person) is { Length: > 0 } decreed) return decreed;
        if (HeldPeerages.PrinceTitle(person) is { Length: > 0 } prince) return prince;
        string princess = PrincessTitle(person);
        if (princess.Length > 0) return princess;
        if (!string.IsNullOrWhiteSpace(person.officeName)) return person.officeName;
        if (style.Length > 0) return style;
        // 有爵无官的写爵(衍圣公、世家的世爵、食邑)
        string held = person.is_alive ? HeldPeerages.NameOf(person) : GentrySystem.RecordedPeerage(person);
        if (!string.IsNullOrWhiteSpace(held)) return held;
        // 无官无爵的世家、豪族写出身
        string birth = GentrySystem.BirthOf(person);
        return birth.Length > 0 ? birth : LM.Get("clan_no_post");
    }

    // 帝国里世袭的封国(行政区、羁縻之地不算)
    public static bool IsFief(Empire empire, Kingdom realm) =>
        empire?.data != null && !empire.isRekt() && !empire.IsArchived() && realm?.data != null && !realm.isRekt() &&
        realm != empire.CoreKingdom && !realm.IsEmpire() && realm.GetEmpire() == empire &&
        !realm.IsAdministrativeKingdomType() && !JimiSystem.IsJimiAdministration(realm) && Hereditary(realm);

    private static bool Hereditary(Kingdom realm) =>
        realm.GetRegime()?.GetLeaderSelectMethod() == LeaderSelectMethod.Succession &&
        !TransmigrantSystem.IsTransmigrant(realm) && !PapacySystem.ElectsRuler(realm);

    private static string Resolve(PersonalClanIdentity person, out bool heir)
    {
        heir = false;
        if (person == null || !person.is_alive || person.stripped_royal) return "";
        Kingdom realm = RealmOfParent(person.father) ?? RealmOfParent(person.mother);
        // 自己已经是君主的不再论子女名分
        if (realm == null || KingdomRulers.IsRuler(PersonView.Of(person))) return "";
        Empire empire = realm.GetEmpire();
        bool imperial = realm.IsEmpire() && empire?.CoreKingdom == realm;
        bool fief = !imperial && IsFief(empire, realm);
        if (imperial)
        {
            if (RepublicSystem.IsRepublic(empire) || !Hereditary(realm) && !ConstitutionalSuccessionSystem.ThroneBound(empire)) return "";
            // 藩国的朝堂称王不称帝：没有太子、皇子(用户 2026-12-23 "朝鲜子天下不是藩王规则吗")
            if (VassalCourt.StyledAsKing(realm)) imperial = false;
        }
        else if (!fief && (empire?.data != null && !empire.isRekt() && !empire.IsArchived() || !Hereditary(realm))) return "";

        string culture = imperial || fief ? CultureDoctrines.CultureOf(empire) : CultureDoctrines.CultureOf(realm);
        bool male = person.sex == ActorSex.Male;
        string Say(string key) => LM.Get(CultureDoctrines.Key(key, culture));

        if (realm.IsHeir(person) && Proclaimed(realm, empire, person, imperial, fief))
        {
            heir = true;
            return Say((imperial ? "royal_style_crown" : fief ? "royal_style_heir_fief" : "royal_style_heir_realm") + (male ? "" : "_female"));
        }
        bool zhou = ZhouSuccession.Applies(realm);
        if (male)
        {
            if (fief) return zhou ? LM.Get("royal_style_son_zhou") : string.Format(Say("royal_style_son_fief"), person.rank);
            return string.Format(LM.Get(imperial && !zhou ? "rank_child_empire_male" : "rank_child_kingdom_male"), person.rank);
        }
        if (zhou) return LM.Get(imperial ? "royal_style_daughter_king_zhou" : "royal_style_daughter_zhou");
        return Say(imperial ? "royal_style_daughter_empire" : fief ? "royal_style_daughter_fief" : "royal_style_daughter_realm");
    }

    // 有没有正式定下来：皇帝要册立过(秘密立储的不公布)，封国要受过朝廷册封，独立王国照继承法就算
    private static bool Proclaimed(Kingdom realm, Empire empire, PersonalClanIdentity person, bool imperial, bool fief)
    {
        if (imperial) return realm.IsDesignatedHeir(person) && !LateImperialSystem.SecretSuccession(realm);
        if (!fief && VassalCourt.LordOf(realm) is Empire lord)
            return !FiefHeirSystem.NeedsPatent(lord, realm) || FiefHeirSystem.Invested(realm, person);
        return !fief || !FiefHeirSystem.NeedsPatent(empire, realm) || FiefHeirSystem.Invested(realm, person);
    }

    private static Kingdom RealmOfParent(long id)
    {
        PersonalClanIdentity parent = id > 0 ? SpecificClanManager.getPerson(id) : null;
        return parent?.is_alive == true ? KingdomRulers.RealmOf(PersonView.Of(parent)) : null;
    }
}
