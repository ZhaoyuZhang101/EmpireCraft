using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 手改一个人的姓名(人物窗口左栏、原版人物窗口共用)：有实体的改实体与族谱，虚拟族人、故人改族谱与人物表。
// 改过的记在族谱上：起名修复不再重起(见 TemplateNameRepair)；连姓也改了的不再按本族的姓改回(见 SurnameInheritanceSystem)。史书里的旧名不动
public static class PersonRename
{
    // 返回有没有改动
    public static bool Apply(PersonView person, string typed)
    {
        Actor body = person.Body;
        PersonalClanIdentity identity = person.Identity;
        string shown = person.Name?.Trim() ?? "";
        if (body == null && identity == null || string.IsNullOrWhiteSpace(typed) || typed.Trim() == shown) return false;
        body?.initializeActorName();
        Name name = body?.GetModName();
        string culture = name != null ? name.cultureName : identity?.culture;
        bool ruled = OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture ?? "", out Setting rule);
        bool invert = name?.is_invert ?? rule?.Unit?.is_invert == true;
        string regnal = body != null ? body.GetOrCreate()?.regnal_suffix : PersonExtras.Get(person.Id)?.regnal_suffix;
        string tail = RegnalNameService.Display(regnal);
        string[] parts = shown.SplitNameParts();
        string written = tail.Length > 0 || parts.Length < 2 ? "" : invert ? parts[parts.Length - 1] : parts[0];
        ICollection<string> known = ruled && !invert ? PartySystem.GetCultureWordPool(culture, "FamilyNames") : Array.Empty<string>();
        (string surname, string given) = TypedName.Edit(typed, written, tail, invert, known);
        if (surname.Length == 0 && given.Length == 0) return false;

        if (identity != null)
        {
            identity.custom_name = true;
            if (surname.Length > 0) identity.custom_surname = true;
        }
        if (body != null)
        {
            body.data.custom_name = true;
            body.SetFamilyName(surname);
            body.SetFirstName(given);
            name.SetName(body);
            if (identity != null)
            {
                identity.name = body.getName();
                identity.given_name = name.firstName ?? "";
                identity.surname = name.familyName ?? "";
            }
        }
        else
        {
            if (given.Length > 0) identity.given_name = given;
            else if (string.IsNullOrWhiteSpace(identity.given_name)) identity.given_name = parts.Length < 2 ? shown : invert ? parts[0] : parts[parts.Length - 1];
            given = identity.given_name;
            if (surname.Length > 0) person.SetSurname(surname);
            else
                identity.name = tail.Length > 0 ? OverallHelperFunc.JoinNameParts(given, tail)
                    : written.Length == 0 ? given
                    : invert ? OverallHelperFunc.JoinNameParts(given, written) : OverallHelperFunc.JoinNameParts(written, given);
        }
        string now = body != null ? body.getName() : identity.name;
        if (person.Record != null)
        {
            person.Record.name = now;
            if (!string.IsNullOrEmpty(identity?.given_name)) person.Record.given = identity.given_name;
        }
        SyncReigns(person.Id, now);
        return true;
    }

    // 各国历代国君、各城历任守臣里记的名字跟着改(原版只照实体改，纯数据的人改不到)；宗族改姓也走这里(见 ClanRename)
    internal static void SyncReigns(long id, string name)
    {
        if (id <= 0 || World.world == null) return;
        foreach (Kingdom kingdom in World.world.kingdoms) Sync(kingdom?.data?.past_rulers, id, name);
        foreach (City city in World.world.cities) Sync(city?.data?.past_rulers, id, name);
    }

    private static void Sync(List<LeaderEntry> reigns, long id, string name)
    {
        if (reigns == null) return;
        foreach (LeaderEntry entry in reigns)
            if (entry != null && entry.id == id) entry.name = name;
    }
}
