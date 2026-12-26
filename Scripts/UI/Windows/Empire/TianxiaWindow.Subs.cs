using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using Standing = EmpireCraft.Scripts.GeneralSystems.SubTianxia.Standing;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 天下窗口「子天下」页(见 SubTianxia.Standing)：版图、各子天下之国的名分与国力，下面是选中那国的五种名分、条件和眼下的规矩
    public partial class TianxiaWindow
    {
        private const string Subs = "subs";
        private const float SubRow = 84f;
        private static readonly string[] StandingIcons = { "envoy", "envoy", "eye", "swords", "chain", "crown" };
        private static readonly Color32[] StandingColors =
        {
            new(0x8D, 0x96, 0x90, 255), new(0xC6, 0x6E, 0x3A, 255), new(0x8D, 0x96, 0x90, 255), new(0xD0, 0x60, 0x4C, 255), new(0x8A, 0x6A, 0xA8, 255), new(0xE8, 0xBC, 0x55, 255)
        };

        private List<Kingdom> _subs = new();
        private Kingdom _sub;

        internal static string StandingName(Standing standing) => LM.Get("tianxia_sub_state_" + (int)standing);
        internal static string TierName(int tier) => LM.Get("tianxia_sub_tier_" + tier);
        internal static string TierTip(int tier) => LM.Get("tianxia_sub_tier_tip_" + tier);

        private void DrawSubs(Pane page, float top, float height)
        {
            if (_subs.Count == 0)
            {
                page.Card(0f, top, page.W, height, LM.Get("tianxia_nav_subs"), "envoy").Empty("envoy", LM.Get("tianxia_sub_none"));
                return;
            }
            if (_sub?.data == null || !_subs.Contains(_sub)) _sub = _subs[0];
            const float left = 470f, lower = 340f;
            float upper = height - lower - 8f;
            SubMap(page.Card(0f, top, left, upper, LM.Get("empire_rail_territory"), "title"));
            SubList(page.Card(left + 8f, top, page.W - left - 8f, upper, LM.Get("tianxia_nav_subs"), "envoy", _subs.Count.ToString()));
            SubLadder(page.Card(0f, top + upper + 8f, page.W, lower, string.Format(LM.Get("tianxia_sub_standing_of"), _sub.GetKingdomName()), "governance"), _sub);
        }

        // 主天下一色，各子天下之国各用本国的颜色
        private void SubMap(Pane card)
        {
            var main = new HashSet<City>(TianxiaSystem.Cities(_selected));
            var owners = new Dictionary<Kingdom, Kingdom>();
            Kingdom Owner(City city)
            {
                if (city?.kingdom == null) return null;
                if (!owners.TryGetValue(city.kingdom, out Kingdom owner))
                    owners[city.kingdom] = owner = (EmpireCoreControl.Sovereign(city.kingdom) ?? city.kingdom) is Kingdom sovereign && _subs.Contains(sovereign) ? sovereign : null;
                return owner;
            }
            Color32 ground = ShellColors.Neutral;
            float map = card.H - 28f;
            ShellMap.Cities(card, 0f, 0f, card.W, map, "tianxia_subs:" + _selected.id + ":" + _sub.id, _held.Keys.Concat(_subs).Distinct().ToList(), LM.Get("mini_map_zoom_hint"),
                city => Owner(city) is Kingdom owner ? ShellMap.Tone(owner, false) : main.Contains(city) ? ground : (Color32?)null,
                city => (object)Owner(city) ?? (main.Contains(city) ? _selected : null),
                city => Owner(city) == _sub,
                city => Owner(city) is Kingdom owner && owner.capital == city ? KingdomFlagSystem.FlagPicture(owner) : null,
                city => Owner(city) is Kingdom owner ? $"{owner.GetKingdomFullName()} · {city.name}" : city.name,
                city =>
                {
                    if (Owner(city) is Kingdom owner) PickSub(owner);
                });
            float x = 0f;
            void Legend(string name, Color32 color)
            {
                float width = Pane.TextWidth(name, 14f) + 28f;
                if (x + width > card.W) return;
                card.Fill(x, map + 10f, 12f, 12f, color);
                card.Text(name, x + 18f, map + 4f, width - 18f, 24f, ShellColors.Muted, 14f);
                x += width + 8f;
            }
            Legend(TianxiaSystem.Name(_selected), ground);
            foreach (Kingdom kingdom in _subs) Legend(kingdom.GetKingdomName(), ShellMap.Tone(kingdom, false));
        }

        private void PickSub(Kingdom kingdom)
        {
            _sub = kingdom;
            Refresh();
        }

        private static string SubNote(Kingdom kingdom, Standing standing) => standing switch
        {
            Standing.Vassal => string.Format(LM.Get("tianxia_sub_note_vassal"), SubTianxia.Suzerain(kingdom)?.GetKingdomName()),
            Standing.Foreign => string.Format(LM.Get(SubTianxia.Sponsor(kingdom) != null ? "tianxia_sub_note_sponsor" : "tianxia_sub_note_foreign"), SubTianxia.OutsideLord(kingdom)?.GetKingdomName()),
            Standing.Defiant => LM.Get("tianxia_sub_note_defiant"),
            Standing.Entered => string.Format(LM.Get("tianxia_sub_note_entered"), kingdom.capital?.GetCityName() ?? "—"),
            _ => LM.Get("tianxia_sub_note_aloof")
        };

        private void SubList(Pane card)
        {
            Pane list = card.Scroll(0f, 0f, card.W, card.H, _subs.Count * SubRow - 6f, "tianxia_subs");
            for (int i = 0; i < _subs.Count; i++)
            {
                Kingdom kingdom = _subs[i];
                Standing standing = SubTianxia.StandingOf(kingdom);
                PersonView ruler = MilitaryRegency.LeaderOf(kingdom);
                int tier = SubTianxia.TierOf(kingdom);
                Pane cell = list.Cell(0f, i * SubRow, list.W, SubRow - 6f, kingdom == _sub);
                float half = (cell.W - 84f) / 2f, chip = Mathf.Max(84f, Pane.TextWidth(StandingName(standing), 15f) + 40f);
                cell.Flag(kingdom, 8f, 19f, 56f);
                cell.Text(kingdom.GetKingdomName(), 76f, 6f, cell.W - chip - 92f, 24f, ShellColors.Text, 17f);
                cell.Text($"{(ruler.Alive ? ruler.Name : LM.Get("office_vacant"))} · {string.Format(LM.Get("empire_cities_value"), SubTianxia.CityCount(kingdom))}",
                    76f, 29f, half, 20f, ShellColors.Muted, 14f);
                cell.Text($"{TierName(tier)} · {SubNote(kingdom, standing)}", 76f, 50f, half, 20f, ShellColors.Muted, 14f);
                cell.Fill(cell.W - chip - 8f, 7f, chip, 28f, ShellColors.Shade(StandingColors[(int)standing], 0.45f));
                cell.Icon(StandingIcons[(int)standing], cell.W - chip - 3f, 11f, 20f);
                cell.Text(StandingName(standing), cell.W - chip + 22f, 7f, chip - 32f, 28f, ShellColors.Text, 15f);
                float share = SubTianxia.PowerShare(kingdom), x = 76f + half + 8f, wide = cell.W - x - 62f;
                if (share >= 0f)
                {
                    cell.Icon("scales", x - 2f, 46f, 22f);
                    cell.Bar(x + 24f, 53f, wide - 24f, 9f, (Mathf.Clamp01(share), StandingColors[(int)standing]));
                    cell.Fill(x + 24f + (wide - 24f) / 2f - 1f, 49f, 3f, 17f, ShellColors.Text);
                    cell.Text($"{share:P0}", cell.W - 58f, 46f, 50f, 22f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
                }
                cell.Hit(0f, 0f, cell.W, SubRow - 6f, () => PickSub(kingdom), kingdom.GetKingdomFullName(),
                    TierName(tier) + LM.Get("punct_colon") + TierTip(tier) + "\n" + LM.Get("tianxia_sub_power_tip"));
                // 点旗开国家窗口
                cell.Hit(8f, 19f, 56f, 40f, () => OpenHouse(kingdom), kingdom.GetKingdomFullName());
            }
        }

        // 五种名分各一格：绿点是眼下已满足的条件；最底一排是当前名分的规矩
        private static void SubLadder(Pane card, Kingdom kingdom)
        {
            Standing now = SubTianxia.StandingOf(kingdom);
            int tier = SubTianxia.TierOf(kingdom);
            bool entered = now == Standing.Entered;
            Kingdom holder = SubTianxia.HolderOf(entered ? kingdom.GetOrCreate().sub_tianxia_entered : SubTianxia.MainOf(kingdom));
            if (holder == kingdom) holder = null;
            float share = SubTianxia.PowerShare(kingdom);
            bool strong = share > SubTianxia.DefyPower;
            string T(string key) => LM.Get("tianxia_sub_if_" + key);
            var conditions = new Dictionary<Standing, (bool met, string text)[]>
            {
                [Standing.Vassal] = new[] { (holder != null, T("holder")), (holder != null && !strong, T("weak")), (holder != null && SubTianxia.Reaches(kingdom, holder), T("reach")) },
                [Standing.Aloof] = new[] { (holder == null, T("vacant")), (now == Standing.Aloof && holder != null, T("away")) },
                [Standing.Defiant] = tier == SubTianxia.Far ? new[] { (false, T("far")) } : new[] { (strong, T("strong")), (now == Standing.Defiant && !strong, T("broke")) },
                [Standing.Foreign] = new[] { (now == Standing.Foreign, T("foreign")) },
                [Standing.Entered] = new[]
                {
                    (entered, T("title")), (entered, entered ? string.Format(T("main_is"), kingdom.GetMainTitle()?.data?.name ?? "—") : T("main")),
                    (entered, entered ? string.Format(T("seat_is"), kingdom.capital?.GetCityName() ?? "—") : T("seat"))
                }
            };
            const float gap = 10f, tall = 196f;
            float width = (card.W - 4f * gap) / 5f;
            for (int i = 0; i < SubTianxia.Standings.Length; i++)
            {
                Standing standing = SubTianxia.Standings[i];
                bool on = standing == now;
                Pane cell = card.Cell(i * (width + gap), 0f, width, tall, on);
                cell.Icon(StandingIcons[(int)standing], (width - 52f) / 2f, 10f, 52f, !on);
                cell.Text(StandingName(standing), 0f, 64f, width, 28f, on ? StandingColors[(int)standing] : ShellColors.Text, on ? 19f : 17f, TextAnchor.MiddleCenter);
                float y = 98f;
                foreach ((bool met, string text) in conditions[standing])
                {
                    cell.Fill(12f, y + 8f, 9f, 9f, met ? ShellColors.Green : ShellColors.Locked);
                    cell.Text(text, 28f, y, width - 34f, 26f, met ? ShellColors.Text : ShellColors.Muted, 14f);
                    y += 30f;
                }
                cell.Hit(0f, 0f, width, tall, null, StandingName(standing), string.Join("\n", conditions[standing].Select(item => item.text).Append("")
                    .Concat(Rules(standing, tier).Select(rule => LM.Get("tianxia_sub_rule_" + rule.key)))));
            }
            (string key, string icon, bool good)[] rules = Rules(now, tier);
            float part = (card.W - (rules.Length - 1) * 8f) / Mathf.Max(1, rules.Length), below = tall + 8f;
            for (int i = 0; i < rules.Length; i++)
            {
                Pane cell = card.Cell(i * (part + 8f), below, part, 42f);
                cell.Icon(rules[i].icon, 8f, 7f);
                string text = LM.Get("tianxia_sub_rule_" + rules[i].key);
                cell.Text(text, 42f, 0f, part - 48f, 42f, rules[i].good ? ShellColors.Green : ShellColors.Red, 14f);
                cell.Hit(0f, 0f, part, 42f, null, text);
            }
            card.Text(LM.Get(entered ? "tianxia_sub_foot_entered" : "tianxia_sub_foot"), 0f, below + 44f, card.W, Mathf.Max(20f, card.H - below - 44f), ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        }

        private static (string key, string icon, bool good)[] Rules(Standing standing, int tier)
        {
            bool inner = tier == SubTianxia.Inner;
            return standing switch
            {
                Standing.Vassal => new[] { inner ? ("merge", "swords", false) : ("peace", "shield", true), ("rescue", "helmet", true), ("grant", "edict", true), ("king", "crown", false) },
                Standing.Aloof => new[] { inner ? ("merge", "swords", false) : ("peace", "shield", true), ("choose", "envoy", true), ("king", "crown", false) },
                Standing.Defiant => new[] { inner ? ("merge", "swords", false) : ("punish", "swords", false), ("strike", "sword", true), ("king", "crown", false) },
                Standing.Foreign when tier == SubTianxia.Outer => new[] { ("puppet", "crown", false), ("swallow", "chain", false), ("retake", "swords", false), ("free", "broken_chain", true) },
                Standing.Foreign => new[] { ("puppet", "crown", false), inner ? ("merge", "swords", false) : ("leave", "eye", true), ("free", "broken_chain", true) },
                _ => new[] { ("war", "swords", true), ("emperor", "crown", true), ("mandate", "sun", true), ("count", "city", true) }
            };
        }
    }
}
