using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.UI.Windows;

// 给一个人增删特质(档案页「特质」卡的「编辑」)。地图上的人改实体，没有实体的改人物表；故人不能改
public class PersonTraitWindow : TraitEditWindow<PersonTraitWindow, ActorTrait>
{
    private const string ExamGroup = "EmpireExam";
    private static PersonalClanIdentity _asked;

    // 随官职、军籍、功业自己得失的，改了下个月又回来
    private static readonly HashSet<string> Automatic = new(StringComparer.Ordinal)
    {
        "officer", "officerLeave", "empireSoldier", "empireArmedProvinceSoldier",
        FamousTalentSystem.GeneralFine, FamousTalentSystem.GeneralFamous, FamousTalentSystem.GeneralPillar,
        FamousTalentSystem.MinisterFine, FamousTalentSystem.MinisterFamous, FamousTalentSystem.MinisterPillar
    };

    private static readonly Dictionary<string, PartyIdeology> Ideologies =
        Enum.GetValues(typeof(PartyIdeology)).Cast<PartyIdeology>().ToDictionary(IdeologyPopulationSystem.TraitId, ideology => ideology);

    private PersonalClanIdentity _identity;

    private PersonView Person => PersonView.Of(_identity);

    public static bool CanEdit(PersonView person) =>
        person.Alive && person.Identity != null && (person.Body != null ? person.Body.asset.can_edit_traits : person.Record != null);

    public static void Open(PersonalClanIdentity identity) => Enter(() => _asked = identity);

    protected override void OnOpen()
    {
        base.OnOpen();
        _identity = _asked;
    }

    protected override bool Ready => _identity != null && CanEdit(Person);
    protected override AssetLibrary<ActorTrait> Library => AssetManager.traits;
    protected override ITraitsOwner<ActorTrait> Owner => Person.Body;
    protected override IReadOnlyCollection<string> Owned => Person.Traits().Where(id => AssetManager.traits.get(id) != null).Distinct().ToList();

    protected override RealmShell.RailHead Head()
    {
        PersonView person = Person;
        return new RealmShell.RailHead
        {
            Centered = true, Portrait = true, Person = person, Name = person.Name, Line = OwnedLine, Nation = ShellArt.Nation(person.Kingdom)
        };
    }

    protected override void DrawLarge(Pane card, ActorTrait trait, float x, float y, float size) => card.Trait(trait.id, x, y, size);

    protected override string Blocked(ActorTrait trait, bool owned)
    {
        if (Automatic.Contains(trait.id)) return LM.Get("trait_edit_auto");
        if (Ideologies.ContainsKey(trait.id)) return owned ? LM.Get("trait_edit_ideology") : null;
        // 心志坚定的人改不了性情(addTrait 会拦)：先说明，免得相冲的已经除了、新的又没添上
        if (!owned && trait.affects_mind && Person.Body?.hasTag("strong_mind") == true) return LM.Get("trait_edit_failed");
        // 模组自己的特质不用先发现
        if (trait.group_id != null && trait.group_id.StartsWith("Empire", StringComparison.Ordinal)) return null;
        return base.Blocked(trait, owned);
    }

    protected override void Put(ActorTrait trait)
    {
        PersonView person = Person;
        if (Ideologies.TryGetValue(trait.id, out PartyIdeology ideology))
        {
            FactionPeople.SetIdeology(person, ideology);
            foreach (string other in Ideologies.Keys)
                if (other != trait.id) person.RemoveTrait(other);
        }
        // 相冲的先除去(实体的 addTrait 碰上相冲的会直接不加；人物表不管这些，得自己除)
        foreach (ActorTrait other in (trait.opposite_traits ?? new HashSet<ActorTrait>()).Concat(trait.traits_to_remove ?? Array.Empty<ActorTrait>()))
            person.RemoveTrait(other.id);
        person.AddTrait(trait.id);
        person.Body?.updateStats();
    }

    protected override void Take(ActorTrait trait)
    {
        PersonView person = Person;
        person.RemoveTrait(trait.id);
        person.Body?.updateStats();
        // 没有实体的人，科名另外还看族谱记的那一笔
        if (trait.group_id == ExamGroup && person.Body == null && !string.IsNullOrEmpty(_identity.educationLevel))
            _identity.educationLevel = _identity.educationLevel.Replace("trait_" + trait.id, "");
    }
}
