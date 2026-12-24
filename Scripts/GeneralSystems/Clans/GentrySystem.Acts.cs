using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 对一家大族施加影响(宗族窗口总览)，世家豪族都能用；郡望归帝国或独立王国都行(见 CompanyRealm)。共同的检查与日志在基类，子类各管各的：何时办不了、怎么办。
// 新加一条：写一个子类、登记到 GentrySystem.Acts、补文案 gentry_act_<Id>、_title、_hint
public abstract class GentryAct
{
    public abstract string Id { get; }
    public abstract string Icon { get; }

    // 得罪这一家的(按钮用红的)
    public virtual bool Harsh => false;

    // 按钮上的字、名目、一句后果
    public string Label => LM.Get("gentry_act_" + Id);
    public string Title => LM.Get($"gentry_act_{Id}_title");
    public virtual string Hint => LM.Get($"gentry_act_{Id}_hint");

    // 办不了的缘由(文案键)；空 = 能办
    public string Blocked(SpecificClan clan)
    {
        if (!GentrySystem.IsLanded(clan)) return "gentry_act_not_gentry";
        CompanyRealm realm = GentrySystem.RealmOf(clan);
        return realm?.Core == null ? "gentry_act_no_realm" : GentrySystem.IsRoyal(clan, realm) ? "gentry_act_royal" : Refuse(clan, realm);
    }

    // 办一次；返回办不成的缘由
    public string Act(SpecificClan clan)
    {
        string blocked = Blocked(clan);
        if (blocked != null) return blocked;
        string failed = Perform(clan, GentrySystem.RealmOf(clan));
        if (failed == null) LogService.LogInfo($"[EmpireCraft][世家] 施加影响 {Id}：{GentrySystem.JunWang(clan)}");
        return failed;
    }

    protected virtual string Refuse(SpecificClan clan, CompanyRealm realm) => null;
    protected abstract string Perform(SpecificClan clan, CompanyRealm realm);
}

public static partial class GentrySystem
{
    public static readonly IReadOnlyList<GentryAct> Acts = new GentryAct[]
    {
        new RecommendAct(), new BetrothAct(), new EnnobleAct(), new SurnameAct(), new EndowAct(), new SuppressAct(), new InciteAct()
    };

    private const int EndowMoney = 200;

    // 举荐：族中一人补空缺(帝国中枢、王国城守)
    private sealed class RecommendAct : GentryAct
    {
        public override string Id => "recommend";
        public override string Icon => "ui/icons/godpowers/bestow_famous_minister";

        protected override string Refuse(SpecificClan clan, CompanyRealm realm) =>
            AnyOpening(realm, clan) ? null : "gentry_act_no_vacancy";

        protected override string Perform(SpecificClan clan, CompanyRealm realm) => Court(clan);
    }

    // 赐婚：族女嫁给皇帝、储君或皇子
    private sealed class BetrothAct : GentryAct
    {
        public override string Id => "betroth";
        public override string Icon => "ui/icons/iconFamily";

        protected override string Refuse(SpecificClan clan, CompanyRealm realm) =>
            !Grooms(realm, princes: true).Any() ? "gentry_act_no_groom" : !Brides(clan).Any() ? "gentry_act_no_bride" : null;

        protected override string Perform(SpecificClan clan, CompanyRealm realm)
        {
            var family = new List<SpecificClan> { clan };
            return Grooms(realm, princes: true).ToList().Any(entry => Marry(realm, family, entry.groom, entry.key)) ? null : "gentry_act_no_match";
        }
    }

    // 加封：没有世爵的封爵，有的晋一等
    private sealed class EnnobleAct : GentryAct
    {
        public override string Id => "ennoble";
        public override string Icon => "ui/icons/godpowers/famous_talents";

        private static bool Held(SpecificClan clan, CompanyRealm realm) => HoldsPeerage(clan) && GrantedBy(clan.house.peerage, realm);

        // 帝国封到公爵上等，王国只到侯爵
        private static int TopRank(CompanyRealm realm) => realm.IsEmpire ? GentryHouseRules.StepsPerRank : GentryHouseRules.StepsPerRank * 2;

        private static PersonalClanIdentity Holder(SpecificClan clan) =>
            SpecificClanManager.getPerson(HeadOf(clan)?.identity ?? -1L) is { is_alive: true } head ? head : clan.LivingPeople.FirstOrDefault(CanLead);

        protected override string Refuse(SpecificClan clan, CompanyRealm realm) =>
            !GrantsPeerage(realm) ? "gentry_act_no_peerage"
            : Held(clan, realm) && clan.house.peerage.step <= TopRank(realm) ? "gentry_act_top_peerage"
            : Holder(clan) == null ? "gentry_act_no_candidate"
            : Succession.HeldPeerages.OverHouse(Holder(clan)).Length > 0 ? "gentry_act_top_peerage" : null;

        protected override string Perform(SpecificClan clan, CompanyRealm realm)
        {
            PersonalClanIdentity holder = Holder(clan);
            if (Held(clan, realm))
            {
                PromotePeerage(realm, clan, holder);
                return null;
            }
            if (clan.house == null)
            {
                clan.house = new GentryHouse();
                RecordAncestors(clan);
            }
            Invest(realm, clan, holder, GentryHouseRules.FirstStep(false, clan.gentry_pedigree, SeatsOf(realm, clan).Count), false,
                "gentry_peerage_grant", Seat(clan)?.GetCityName() ?? "", herald: true);
            return null;
        }
    }

    // 赐姓：整支改从国姓(见 SurnameGrantSystem)
    private sealed class SurnameAct : GentryAct
    {
        public override string Id => "surname";
        public override string Icon => "ui/icons/iconBooks";

        protected override string Refuse(SpecificClan clan, CompanyRealm realm) => SurnameGrantSystem.Blocked(realm.Empire, clan);

        protected override string Perform(SpecificClan clan, CompanyRealm realm) =>
            SurnameGrantSystem.GrantClan(realm.Empire, clan) ? null : "gentry_act_no_candidate";
    }

    // 资助：国库拨真钱进庄园积蓄
    private sealed class EndowAct : GentryAct
    {
        public override string Id => "endow";
        public override string Icon => "ui/icons/godpowers/wealth_layer";
        public override string Hint => string.Format(base.Hint, EndowMoney);

        protected override string Refuse(SpecificClan clan, CompanyRealm realm) =>
            StateSettlementSystem.DiscretionaryFunds(realm.Core) < EndowMoney ? "gentry_act_no_money" : null;

        protected override string Perform(SpecificClan clan, CompanyRealm realm)
        {
            if (!TreasurySystem.TrySpend(realm.Core, EndowMoney, TreasuryCategory.Gift)) return "gentry_act_no_money";
            clan.gentry_purse += EndowMoney;
            Mark(clan, realm, "endowed");
            NoteClan(clan, "gentry_cause_endowed", string.Format(LM.Get("gentry_endowed_history"), JunWang(clan), EndowMoney));
            return null;
        }
    }

    // 打压：在中枢有人的先贬斥一人，没有的抄没家产
    private sealed class SuppressAct : GentryAct
    {
        public override string Id => "suppress";
        public override string Icon => "TabSentencing";
        public override bool Harsh => true;

        protected override string Perform(SpecificClan clan, CompanyRealm realm)
        {
            if (Suppress(clan) == null) return null;
            int money = SeizeEstate(clan, realm);
            if (money > 0) realm.Core.AddMoney(money, TreasuryCategory.RecoveredFunds);
            ShiftFavor(realm.Empire, FavorCurb / CurbClans);
            realm.Record(string.Format(LM.Get("gentry_curb_history"), realm.Name, JunWang(clan)));
            return null;
        }
    }

    // 鼓动起兵：离心的据郡望自立
    private sealed class InciteAct : GentryAct
    {
        public override string Id => "incite";
        public override string Icon => "ui/icons/iconWar";
        public override bool Harsh => true;

        protected override string Refuse(SpecificClan clan, CompanyRealm realm)
        {
            int stance = Stance(clan, realm);
            if (stance >= 0) return stance > 0 ? "gentry_act_loyal" : "gentry_act_neutral";
            if (SecessionGate.Forbids()) return "gentry_act_no_secession";
            City seat = Seat(clan);
            return seat?.kingdom == null || seat.kingdom.capital == seat ? "gentry_act_capital" : null;
        }

        protected override string Perform(SpecificClan clan, CompanyRealm realm) =>
            Autonomy(clan, Seat(clan), "gentry_autonomy_history") ? null : "gentry_act_no_candidate";
    }
}
