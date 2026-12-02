using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 历代教首(用户 2026-10-27 选"历代教首"：宗教窗口教廷页列出)：教宗、哈里发每换一任记一笔——
// 何时即位、怎么选立(枢机推举、世俗强立，其余算继位)、何时、怎么结束(去世、被废、教廷失陷)。
// 现任教首就是据有圣地之国的君主(PapacySystem.Pope)，换人不一定走推举(战乱易手、继位)，所以按"现任是否变了"核：
// 推举新教宗时、每年宗教结算时、打开宗教窗口时各核一次。本功能之前的教首不补记
public static class ReligionHeads
{
    public const int MaxHeads = 60;

    public static void Note(Religion religion)
    {
        if (religion?.data == null || religion.isRekt() || World.world == null || !ReligionFaith.HasHierarchy(religion)) return;
        ReligionExtension.ReligionExtraData data = religion.GetOrCreate();
        data.Heads ??= new List<ReligionExtension.ReligionHeadRecord>();
        // 教首按人认(教廷之主多半没有实体，见 KingdomRulers)
        PersonView pontiff = PapacySystem.PopePerson(religion);
        bool seated = pontiff.Alive;
        ReligionExtension.ReligionHeadRecord last = data.Heads.Count > 0 ? data.Heads[data.Heads.Count - 1] : null;
        bool reigning = last != null && last.to < 0d;
        long headIdentity = pontiff.Identity?.id ?? pontiff.Body?.GetPersonalIdentity()?.id ?? -1L;
        // 同一人(落成换了编号的按族谱身份认)
        if (reigning && seated && (last.actor_id == pontiff.Id || headIdentity > 0 && last.identity_id == headIdentity)) return;
        if (!reigning && !seated) return;
        double now = World.world.getCurWorldTime();
        if (reigning)
        {
            // 前任在不在世按族谱判(2026-12-01 第 6 期)：以前实体一没就记"去世"，被废、失位后并回人口的还活着
            PersonView former = Person(last);
            bool alive = Alive(former);
            if (alive) last.name = former.Name;
            last.to = now;
            last.end = !alive ? "religion_head_end_died" : !seated ? "religion_head_end_see_lost" : "religion_head_end_deposed";
        }
        if (!seated) return;
        data.Heads.Add(new ReligionExtension.ReligionHeadRecord
        {
            actor_id = pontiff.Id,
            identity_id = headIdentity,
            name = pontiff.Name,
            from = now,
            chosen_by = RulerKeys.Is(PapacySystem.Papacy(religion), pontiff, data.LeaderID) ? data.PopeChosenBy : 0
        });
        if (data.Heads.Count > MaxHeads) data.Heads.RemoveRange(0, data.Heads.Count - MaxHeads);
    }

    // 记着的这位教首在世的人物视图(按族谱身份认，旧档按单位编号；不落成)。故去的为 default；族谱判不在世时再看记着的
    // 编号上的实体(见 Empire.LivingPerson)
    public static PersonView Person(ReligionExtension.ReligionHeadRecord record) =>
        record == null ? default : EmpireCraft.Scripts.Layer.Empire.LivingPerson(record.actor_id, record.identity_id);

    // 在世：地图上有实体，或族谱里在世的虚拟族人(Person 取来的就是在世的)；故去的、"悬空"的不算
    public static bool Alive(PersonView person) => person.Body != null || KinRoster.Virtual(person.Identity);

    public static void YearlyPass()
    {
        if (World.world?.religions == null) return;
        foreach (Religion religion in World.world.religions.list)
            Note(religion);
    }

    public static List<ReligionExtension.ReligionHeadRecord> Of(Religion religion) =>
        religion?.data == null ? new List<ReligionExtension.ReligionHeadRecord>()
            : religion.GetOrCreate().Heads ?? new List<ReligionExtension.ReligionHeadRecord>();
}
