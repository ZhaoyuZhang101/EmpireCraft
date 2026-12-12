using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 君主按人认以后(见 KingdomRulers)各处写史、显示、随国改奉要的几样小取法：以前写 kingdom.king?.getName() ?? 某某、king?.GetSpecificClan()、king.setReligion 的地方用
public static class RulerPersonText
{
    // 这个人的名字；没有这个人(空位)用 fallback
    public static string NameOr(PersonView person, string fallback) => person.Exists ? person.Name : fallback;

    // 这个人的宗族(族谱身份上记的；有没有实体都一样)
    public static SpecificClan ClanOf(PersonView person) => person.Identity?._specificClan;

    // 君主随国改奉 faith：有实体的照原版 setReligion；纯数据君主记进人物表(见 CityLeaderBonus.SetReligion)。
    // only 不为空时只在他原奉 only(或没记过)时才改
    public static void SetReligion(PersonView ruler, Religion faith, Religion only = null)
    {
        if (faith?.data == null || !ruler.Alive) return;
        if (ruler.Body != null)
        {
            if ((only == null || ruler.Body.religion == only) && ruler.Body.religion != faith) ruler.Body.setReligion(faith);
            return;
        }
        Religion current = CityLeaderBonus.VanillaReligion(ruler);
        if (only == null || current == null || current == only) CityLeaderBonus.SetReligion(ruler, faith);
    }

    // 两国是不是同一位君主(共主兼领)；都空着也算同(同以前拿两个 king 引用相比)
    public static bool SameRuler(Kingdom a, Kingdom b) => a.RulerPerson().Id == b.RulerPerson().Id;

    // 这个人在族谱上的子女(有实体的照实体查，同 KinRoster.Children(Actor))
    public static global::System.Collections.Generic.List<PersonalClanIdentity> Children(PersonView person) =>
        person.Body != null ? KinRoster.Children(person.Body)
        : person.Identity != null ? KinRoster.Children(person.Identity)
        : new global::System.Collections.Generic.List<PersonalClanIdentity>();

    // 这个人的立场：有实体的看实体；纯数据人记在扩展数据里(见 FactionPeople.Ideology)；没有这个人照 IdeologyPopulationSystem.Get(null)
    public static PartyIdeology IdeologyOf(PersonView person) =>
        person.Body == null && person.Alive ? PartyPeople.IdeologyOf(person) : IdeologyPopulationSystem.Get(person.Body);
}
