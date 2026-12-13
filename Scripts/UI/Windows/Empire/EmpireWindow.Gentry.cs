using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 世家页(见 GentrySystem)：主指标 → 世家名录(郡望、门第、族人(族众)、势力、出仕、田产、立场，点一行打开那一族) → 规则说明
    public partial class EmpireWindow
    {
        private const int GentryRows = 30;

        public void ShowGentry(WindowMetaTab pArg0)
        {
            Clear();
            List<SpecificClan> clans = GentrySystem.Of(_empire);
            if (clans.Count == 0)
            {
                var none = BeginPage(GentrySystem.Term("empire_gentry", _empire));
                none.AddEmptyCard(MainWidth, GentrySystem.Term("gentry_page_none_title", _empire), GentrySystem.Term("gentry_page_none_hint", _empire));
                StartCoroutine(RefreshScrollLayout(resetToTop: true));
                return;
            }
            var stats = clans.Select(clan => (clan, row: Stats(clan))).ToList();
            List<Actor> officials = _empire.getUnits().Where(actor => actor?.data != null && !actor.isRekt() && actor.isAlive() &&
                                                                      actor.IsOnOffice() && actor.id != _empire.EmperorPerson.Id).ToList();
            int fromGentry = officials.Count(GentrySystem.IsGentry);
            float officialShare = officials.Count == 0 ? 0f : fromGentry / (float)officials.Count;
            var page = BeginPage(GentrySystem.Term("empire_gentry", _empire), string.Format(GentrySystem.Term("gentry_chip_local", _empire), clans.Count, GentrySystem.LocalCount(_empire)));
            page.AddKpiRow(MainWidth,
                (GentrySystem.Term("gentry_kpi_count", _empire), clans.Count.ToString(), WideKit.Gold),
                (GentrySystem.Term("gentry_kpi_first", _empire), clans.Count(clan => GentrySystem.Grade(clan.gentry_pedigree) == 1).ToString(), WideKit.Orange),
                (GentrySystem.Term("gentry_kpi_officials", _empire), $"{officialShare * 100f:0}%", WideKit.Grade(officialShare * 100f, 60, 30, higherIsBetter: false)),
                (LM.Get("gentry_kpi_kin"), UIHelper.ShortCount(stats.Sum(entry => entry.row.members)), WideKit.Cyan),
                (LM.Get("gentry_kpi_favor"), FavorLabel(GentrySystem.Favor(_empire)), FavorHex(GentrySystem.Favor(_empire))));

            AddGentryCourt(page, _empire);
            var table = page.BeginCard(MainWidth, GentrySystem.Term("gentry_table_title", _empire), WideKit.Gold, clans.Count.ToString(), "TabGentry");
            const float NameWidth = 104f;
            table.AddTableRow(MainWidth, -1, null, LM.Get("gentry_col_name"), NameWidth,
                (GentrySystem.Term("gentry_col_grade", _empire), null), (LM.Get("gentry_col_members"), null), (LM.Get("gentry_col_influence"), null),
                (LM.Get("gentry_col_office"), null), (LM.Get("gentry_col_land"), null), (LM.Get("gentry_col_wealth"), null),
                (LM.Get("gentry_col_stance"), null));
            for (int i = 0; i < stats.Count && i < GentryRows; i++)
            {
                (SpecificClan clan, (int members, int office, int titles, float land) row) = stats[i];
                int grade = GentrySystem.Grade(clan.gentry_pedigree);
                string gradeHex = grade == 1 ? WideKit.Orange : grade == 2 ? WideKit.Gold : grade == 3 ? WideKit.Value : WideKit.Muted;
                var line = table.AddTableRow(MainWidth, i, null, GentrySystem.JunWang(clan), NameWidth,
                    ($"{GentrySystem.GradeName(clan)} {Mathf.RoundToInt(clan.gentry_pedigree)}", gradeHex),
                    (UIHelper.ShortCount(row.members), row.members >= 1000 ? WideKit.Orange : row.members >= 100 ? WideKit.Gold : null),
                    (Mathf.RoundToInt(GentrySystem.Influence(clan)).ToString(), WideKit.Gold),
                    (row.office.ToString(), row.office > 0 ? WideKit.Green : WideKit.Muted), ($"{row.land:0.#}", null),
                    WealthCell(clan), StanceCell(clan));
                SpecificClan target = clan;
                UIHelper.MakeClickable(line.gameObject, () => OpenClan(target));
            }
            if (stats.Count > GentryRows)
                table.AddTextIntoVertLayout(string.Format(LM.Get("gentry_table_more"), stats.Count - GentryRows).ColorString(WideKit.Muted),
                    true, TextAnchor.MiddleLeft, new Vector2(MainWidth - 12f, 10f)).UseFixedFontSize(6, HorizontalWrapMode.Overflow);

            AddGentryPeerages(page, clans);
            AddGentryLegs(page, clans);
            AddGentryCauses(page, clans);
            page.AddTextIntoVertLayout(GentrySystem.Term("gentry_rules_hint", _empire).ColorString(WideKit.Muted), true, TextAnchor.UpperLeft,
                new Vector2(MainWidth - 4f, 30f)).UseFixedFontSize(6, HorizontalWrapMode.Wrap);
            page.AddTextIntoVertLayout(GentrySystem.Term("gentry_rules_hint_more", _empire).ColorString(WideKit.Muted), true, TextAnchor.UpperLeft,
                new Vector2(MainWidth - 4f, 30f)).UseFixedFontSize(6, HorizontalWrapMode.Wrap);
            // 官·田·商相连、兴衰与天下(见 GentrySystem.Commerce)
            page.AddParagraph(MainWidth, LM.Get("gentry_rules_hint_trade"), 6, WideKit.Muted);
            StartCoroutine(RefreshScrollLayout(resetToTop: true));
        }

        // 世爵：爵名、持爵人、传了几代(见 GentrySystem.Peerage)；点一行看那一家的世系表
        private void AddGentryPeerages(AutoVertLayoutGroup page, List<SpecificClan> clans)
        {
            List<SpecificClan> held = clans.Where(GentrySystem.HoldsPeerage).OrderBy(clan => clan.house.peerage.step)
                .ThenByDescending(clan => clan.gentry_pedigree).ToList();
            var card = page.BeginCard(MainWidth, "gentry_peerage_card", WideKit.Gold, held.Count.ToString(), "TabGentry");
            for (int i = 0; i < held.Count; i++)
            {
                SpecificClan target = held[i];
                card.AddValueRow(MainWidth, i, GentrySystem.JunWang(target),
                    string.Format(LM.Get(target.house.peerage.perpetual ? "gentry_peerage_row_perpetual" : "gentry_peerage_row"),
                        GentrySystem.PeerageName(target), GentrySystem.HeadOf(target)?.name, target.house.peerage.generation),
                    target.house.peerage.step <= 4 ? WideKit.Orange : WideKit.Gold, () => GentryLineageWindow.Open(target));
            }
            card.AddParagraph(MainWidth, LM.Get("gentry_peerage_hint"), 6, WideKit.Muted);
        }

        // 名录一行：族人(族众与谱上在世的取大)、在任官员(含城主)、爵位与头衔、田产(各城所占分数之和)
        private static (int members, int office, int titles, float land) Stats(SpecificClan clan)
        {
            List<PersonalClanIdentity> living = clan.LivingPeople;
            int office = 0, titles = 0;
            foreach (PersonalClanIdentity person in living)
            {
                Actor actor = person.is_virtual ? null : person._actor;
                if (actor?.data != null && !actor.isRekt())
                {
                    if (actor.IsOnOffice() || actor.isCityLeader() || actor.IsRulerPerson()) office++;
                    titles += (actor.GetOwnedTitle()?.Count ?? 0) + (actor.HasHonoraryPeerage() ? 1 : 0);
                }
                else
                {
                    if (!string.IsNullOrEmpty(person.officeName)) office++;
                    titles += person.ownedTitleNames?.Count ?? 0;
                }
            }
            float land = LandEconomySystem.GetSpecificClanHoldings(clan).Sum(holding => holding.Share);
            return (GentrySystem.Members(clan, living.Count), office, titles, land);
        }

        // 朝堂(见 GentrySystem.Politics)：门阀的势头、中枢席位、议程官、正在议的奏议世家怎么看；在朝各家的官、依附派系、立场
        private void AddGentryCourt(AutoVertLayoutGroup page, Empire empire)
        {
            GentrySystem.CourtPicture picture = GentrySystem.Picture(empire);
            int level = GentrySystem.GripLevel(empire);
            string levelHex = level == 2 ? WideKit.Red : level == 1 ? WideKit.Orange : WideKit.Green;
            var card = page.BeginCard(MainWidth, "gentry_court_title", WideKit.Gold,
                LM.Get("gentry_grip_" + level).ColorString(levelHex), "ui/icons/company/patron");
            // 议程官按人认(纯净地图下多半没有实体，宗族看族谱)
            PersonView setter = CourtSystem.AgendaSetterPerson(empire);
            bool setterGentry = setter.Alive && (setter.Body != null ? GentrySystem.IsGentry(setter.Body)
                : GentrySystem.OfHouse(EmpireCraft.Scripts.Regimes.FactionPeople.ClanOf(setter)));
            string setterText = !setter.Alive ? "—" : setter.Name + (setterGentry ? LM.Get("gentry_setter_gentry") : "");
            card.AddMetricRow(MainWidth,
                (LM.Get("gentry_court_seats"), $"{picture.gentrySeats}/{picture.seats}", levelHex),
                (LM.Get("gentry_court_grip"), Mathf.RoundToInt(GentrySystem.Grip(empire) * 100f) + "%", levelHex),
                (LM.Get("gentry_court_setter"), setterText, setterGentry ? WideKit.Orange : WideKit.Value),
                (LM.Get("gentry_kpi_favor"), FavorLabel(GentrySystem.Favor(empire)), FavorHex(GentrySystem.Favor(empire))));
            // 正在议的奏议：大家族的利害
            CourtState state = CourtSystem.State(empire);
            TemporaryFaction claim = state?.memorial == null ? null : CourtSystem.FindClaim(empire, state.memorial);
            if (claim != null)
            {
                float lean = GentrySystem.CourtLean(empire, claim.type, out _) + GentrySystem.GripPullOn(empire, claim.type, out _);
                string issue = CourtSystem.IssueName(claim.type, empire);
                card.AddParagraph(MainWidth, lean == 0f ? string.Format(LM.Get("gentry_court_memorial_none"), issue)
                    : string.Format(LM.Get(lean > 0f ? "gentry_court_memorial_for" : "gentry_court_memorial_against"), issue,
                        Mathf.RoundToInt(Mathf.Abs(lean) * 100f)), 6, lean > 0f ? WideKit.Green : lean < 0f ? WideKit.Red : WideKit.Muted);
            }
            List<SpecificClan> inCourt = GentrySystem.InCourt(empire);
            if (inCourt.Count == 0)
                card.AddParagraph(MainWidth, LM.Get("gentry_court_none"), 6, WideKit.Muted);
            else
            {
                const float NameWidth = 92f;
                card.AddTableRow(MainWidth, -1, null, LM.Get("gentry_col_name"), NameWidth, (LM.Get("gentry_court_col_office"), null),
                    (LM.Get("gentry_court_col_faction"), null), (LM.Get("gentry_col_stance"), null));
                int row = 0;
                foreach (SpecificClan clan in inCourt.Take(8))
                {
                    var held = picture.byClan[clan.id];
                    string offices = string.Join("、", held.Take(2).Select(entry => entry.office)) + (held.Count > 2 ? $" 等{held.Count}" : "");
                    var line = card.AddTableRow(MainWidth, row++, null, GentrySystem.JunWang(clan), NameWidth, (offices, WideKit.Gold),
                        (GentrySystem.Faction(clan)?.Name ?? "—", WideKit.Soft), StanceCell(clan));
                    SpecificClan target = clan;
                    UIHelper.MakeClickable(line.gameObject, () => OpenClan(target));
                }
            }
            card.AddParagraph(MainWidth, LM.Get("gentry_court_hint"), 6, WideKit.Muted);
        }

        // 家资：本族商号、公司的身价(见 GentrySystem 家资)
        private static (string, string) WealthCell(SpecificClan clan)
        {
            float worth = GentrySystem.Wealth(clan);
            return worth <= 0f ? ("—", WideKit.Muted) : (UIHelper.ShortCount((long)worth), WideKit.Cyan);
        }

        // 官·田·商三足：门第最高的几家各一条叠色条(官爵与先世 金、田产 绿、家资 青)，看哪一足撑着门第
        private static void AddGentryLegs(AutoVertLayoutGroup page, List<SpecificClan> clans)
        {
            List<SpecificClan> top = clans.Where(clan => clan.gentry_parts != null).Take(8).ToList();
            if (top.Count == 0) return;
            var card = page.BeginCard(MainWidth, "gentry_legs_title", WideKit.Gold, LM.Get("gentry_legs_hint"), "ui/icons/company/owner");
            const float label = 104f;
            float bar = MainWidth - 12f - label - 6f;
            foreach (SpecificClan clan in top)
            {
                (float office, float land, float wealth) = GentrySystem.Legs(clan);
                float total = Mathf.Max(1f, office + land + wealth);
                var row = card.BeginHoriGroup(new Vector2(MainWidth - 12f, 12f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
                row.AddTextIntoHoriLayout(GentrySystem.JunWang(clan).ColorString(WideKit.Soft), true, TextAnchor.MiddleLeft, new Vector2(label, 11f))
                    .UseFixedFontSize(7, HorizontalWrapMode.Overflow);
                var holder = row.BeginVertGroup(new Vector2(bar, 8f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft, pPadding: new RectOffset(0, 0, 0, 0));
                holder.AddStackBar(bar + 12f, new List<(float, string)> { (office / total, WideKit.Gold), (land / total, WideKit.Green), (wealth / total, WideKit.Cyan) }, 6f);
                UIHelper.AttachTextTooltip(row.gameObject, "gentry_legs_" + clan.id, GentrySystem.JunWang(clan),
                    string.Format(LM.Get("gentry_legs_tip"), office.ToString("0"), land.ToString("0"), wealth.ToString("0"),
                        Mathf.RoundToInt(clan.gentry_pedigree)));
            }
            card.AddParagraph(MainWidth, LM.Get("gentry_legs_legend"), 6, WideKit.Muted);
        }

        // 近年兴衰：各家大事记里的缘由(门第分项涨落、分家、抄没、中第、南渡、从龙……)按时间排，最近八条
        private static void AddGentryCauses(AutoVertLayoutGroup page, List<SpecificClan> clans)
        {
            var notes = clans.SelectMany(clan => (clan.clan_history ?? new List<PersonalHistoryRecord>())
                    .Where(record => GentrySystem.IsCause(record)).Select(record => (clan, record)))
                .OrderByDescending(entry => entry.record.timestamp).Take(8).ToList();
            if (notes.Count == 0) return;
            var card = page.BeginCard(MainWidth, "gentry_causes_title", WideKit.Gold, LM.Get("gentry_causes_hint"), "TabGentry");
            int index = 0;
            foreach ((SpecificClan clan, PersonalHistoryRecord record) in notes)
            {
                SpecificClan target = clan;
                card.AddTimelineRow(MainWidth, index++, record.date ?? "", record.content, WideKit.Soft, () => OpenClan(target));
            }
        }

        // 朝廷与世家：亲睦(40 以上)、猜忌(-40 以下)、平平
        private static string FavorLabel(float favor) => string.Format(LM.Get(favor >= GentrySystem.FavorHigh ? "gentry_favor_close"
            : favor <= GentrySystem.FavorLow ? "gentry_favor_tense" : "gentry_favor_neutral"), Mathf.RoundToInt(favor));

        private static string FavorHex(float favor) =>
            favor >= GentrySystem.FavorHigh ? WideKit.Green : favor <= GentrySystem.FavorLow ? WideKit.Orange : WideKit.Value;

        // 立场(亲附、中立、离心)，筑了坞堡的标出
        private (string, string) StanceCell(SpecificClan clan)
        {
            int stance = GentrySystem.Stance(clan, CompanyRealm.Of(_empire));
            string text = LM.Get(stance > 0 ? "gentry_stance_loyal" : stance < 0 ? "gentry_stance_estranged" : "gentry_stance_neutral");
            City seat = GentrySystem.Seat(clan);
            if (seat != null && GentrySystem.FortressOf(seat) == clan) text += "·" + LM.Get("gentry_fortress_mark");
            return (text, stance > 0 ? WideKit.Green : stance < 0 ? WideKit.Orange : null);
        }

        private static void OpenClan(SpecificClan clan)
        {
            SpecificClanWindow.ShowClan(clan);
        }
    }
}
