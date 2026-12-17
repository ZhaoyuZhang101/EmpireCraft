#if !EC_SERVER
using System;
using System.Globalization;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主定名号(用户 2026-12-17 "可以允许ai改国号什么的")：国号、国体称呼、年号、城名、国旗，都由它自己起。
// 落地照各处亲手改名的办法；各样名号隔几年才改一回(见 AiRuler.json 的 freedoms)，免得年年换
public static class AiRulerNames
{
    private const double Year = 60d;

    private static AiRulerRules Rules => AiRulerBook.Rules;
    private static Empire Own(Kingdom self) => self.IsEmpire() ? self.GetEmpire() : null;

    private static string Key(string id, long city) => id + (id == "city_name" ? city.ToString() : "");

    public static string Why(AiRulerSeat seat, string id, Kingdom self, string value, long city)
    {
        if (id == "surname")
        {
            // 游牧出身的王族入主之后可以改姓(拓跋改元)；别的王族守着祖宗的姓
            if (!CultureReformSystem.NomadHouse(self)) return "ai_ruler_why_surname";
            if (!CultureReformSystem.RoyalAtHome(self)) return "ai_ruler_why_spread";
            if (value.Length > 0 && value == HouseOf(self)) return "ai_ruler_why_same";
        }
        // 帝国里的成员国、属地的名字由宗主那头定
        else if (Own(self) == null && self.IsInEmpire() && id != "city_name") return "ai_ruler_why_subject";
        bool asked = !string.IsNullOrEmpty(value);
        Empire empire = Own(self);
        if (id == "era_name")
        {
            if (empire == null || !empire.IsAllowToMakeYearName()) return "ai_ruler_why_era_name";
            if (!empire.CanChangeYearName()) return "ai_ruler_why_lately";
            return asked && value == empire.data.year_name ? "ai_ruler_why_same" : null;
        }
        if ((id != "city_name" || city >= 0L) && seat.last.TryGetValue(Key(id, city), out double at) && World.world.getCurWorldTime() - at < Rules.Freedom(seat.freedom).name_years * Year)
            return "ai_ruler_why_lately";
        // 天皇的朝廷国号只写天下的名字(见 JapanCourt)
        if (id is "realm_name" or "realm_suffix" && empire != null && JapanCourt.IsCourt(empire)) return "ai_ruler_why_era";
        switch (id)
        {
            case "realm_name":
                if (!asked) return null;
                if (Current(self) == value) return "ai_ruler_why_same";
                return World.world.kingdoms.Any(other => other?.data != null && other != self && !other.isRekt() && !other.IsInSameEmpire(self) && Current(other) == value)
                    ? "ai_ruler_why_taken" : null;
            case "realm_suffix":
            case "surname": return null;
            case "city_name":
                if (!asked || city < 0L) return null;
                return self.cities.Any(other => other?.data != null && other.GetCityName() == value) ? "ai_ruler_why_taken" : null;
            case "flag":
                if (KingdomFlagSystem.EditSpec(self) == null) return "ai_ruler_why_flag";
                return !asked || Design(value) != null ? null : "diplomacy_reason_invalid";
        }
        return "diplomacy_reason_invalid";
    }

    private static string HouseOf(Kingdom self) => self.RulerPerson().Identity?._specificClan?.name ?? "";

    private static string Current(Kingdom self) => (Own(self) is { } empire ? empire.GetEmpireName() : self.GetKingdomName()) ?? "";

    public static string Run(AiRulerSeat seat, string id, Kingdom self, AiRulerDeed deed)
    {
        Empire empire = Own(self);
        string full = self.GetKingdomFullName(), value = deed.value;
        switch (id)
        {
            case "era_name":
                deed.from = empire.data.year_name ?? "";
                empire.ChangeYearName(value);
                EmpireLawSystem.OnEraNameChanged(empire);
                deed.to = value;
                Tell(self, string.Format(LM.Get("ai_ruler_log_era"), full, value));
                return null;
            case "city_name":
                City city = AiRulerWorks.CityOf(self, deed.target_id);
                deed.from = city.GetCityName();
                CityOverviewWindow.Rename(city, value);
                deed.to = value;
                seat.last[Key(id, deed.target_id)] = World.world.getCurWorldTime();
                Tell(self, string.Format(LM.Get("ai_ruler_log_city"), full, deed.from, value));
                return null;
            case "surname":
                deed.from = HouseOf(self);
                if (CultureReformSystem.RenameRoyal(self, value) == null) return "diplomacy_reason_failed";
                deed.to = value;
                seat.last[Key(id, -1L)] = World.world.getCurWorldTime();
                Tell(self, string.Format(LM.Get("ai_ruler_log_surname"), full, deed.from, value));
                return null;
            case "realm_name":
                deed.from = Current(self);
                // 同手机改国号(TerminalHost 的 rename_realm)：现代政权与王国记成自定国名，帝国改名号
                if (empire != null && self.GetRegime()?.type != RegimeType.Modern && empire.GetEmpireFullName() == empire.GetBaseEmpireFullName()) empire.SetEmpireName(value);
                else
                {
                    self.SetCustomCountryName(value);
                    if (empire == null) EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(self);
                }
                if (self.GetKingdomFullName() == full) return "diplomacy_reason_failed";
                deed.to = value;
                break;
            case "realm_suffix":
                deed.from = full;
                if (empire != null)
                {
                    empire.data.suffix_choice = value;
                    empire.SetEmpireName(empire.GetEmpireName(), true);
                }
                else
                {
                    self.SetCustomCountrySuffix(value);
                    EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(self);
                }
                deed.to = self.GetKingdomFullName();
                if (deed.to == full) return "diplomacy_reason_failed";
                break;
            case "flag":
                FlagDesign design = Design(value);
                KingdomFlagSystem.Edit(self, state => state.custom = design);
                break;
        }
        seat.last[Key(id, -1L)] = World.world.getCurWorldTime();
        if (id != "flag")
        {
            seat.name = self.GetKingdomName();
            KingdomFlagSystem.NameChanged();
        }
        Tell(self, id == "flag" ? string.Format(LM.Get("ai_ruler_log_flag"), full) : string.Format(LM.Get("ai_ruler_log_name"), full, self.GetKingdomFullName()));
        return null;
    }

    private static void Tell(Kingdom self, string text)
    {
        EventRecorder.Record(Own(self), text, default(PersonView), self);
        TranslateHelper.LogEventMessage(text, self);
    }

    // ───────── 国旗 ─────────
    // 分割,底色,第二色,第三色,图案,图案色。分割、图案认不得的不换
    private static FlagDesign Design(string value)
    {
        string[] parts = value.Split(',').Select(part => part.Trim()).ToArray();
        if (parts.Length < 5 || Array.IndexOf(FlagArt.DivisionNames, parts[0]) < 0) return null;
        if (!Hex(parts[1], out int ground)) return null;
        bool words = parts[4] == "name";
        if (!words && FlagCharges.Find(parts[4]) == null) return null;
        int second = Hex(parts[2], out int b) ? b : ground, third = Hex(parts[3], out int c) ? c : second;
        int ink = parts.Length > 5 && Hex(parts[5], out int d) ? d : third;
        var design = new FlagDesign { layout = parts[0], a = ground, b = second, c = third };
        design.items.Add(words
            ? new FlagItem { kind = FlagItem.Text, live = true, size = 22f, color = ink, back = second }
            : new FlagItem { kind = parts[4], size = 24f, color = ink, back = second, x = parts[0] == "hoist_triangle" ? 39f : 30f });
        return design;
    }

    private static bool Hex(string text, out int rgb)
    {
        rgb = 0;
        return text.Length == 7 && text[0] == '#' && int.TryParse(text.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb);
    }

    public static string Options(string id, Kingdom self) => id == "surname" ? AiRulerBrief.Say("now", HouseOf(self)) : "";

    // 国旗有哪些分割、图案可填：从不变，随嘱咐发
    public static string FlagParts() => "flag" + AiRulerBrief.Say("flag", string.Join(" ", FlagArt.DivisionNames),
        string.Join(" ", FlagCharges.All.Where(charge => !charge.Name.StartsWith("tamga_", StringComparison.Ordinal)).Select(charge => charge.Name)));
}
#endif
