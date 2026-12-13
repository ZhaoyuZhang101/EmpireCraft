using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.Terminal;

// 扮演官员的规矩与数值(配置见 Scripts/Regimes/Configs/OfficialSeatRules.json，用在 TerminalHost.Official)
public sealed class OfficialActRule
{
    public int money;
    public float city_money_per_pop;
    public float stability;
    public float corruption;
    public float repute;
    public int school_months;
    public float need_favor;
    public float landlord_grievance;
    public int heat;
    public float rival_chance;
}

public sealed class OfficialSeatConfig
{
    // 世家子弟弹劾成了，积弊过这个数的同僚才交部议罪(见 TerminalHost.OfficialCareer)
    public double gentry_impeach_venal = 0.3;
    public int term_years = 3, tokens = 3, stipend_city = 40, stipend_court = 60;
    public float favor_start = 30f, repute_start = 40f;
    public int roster_per_empire = 10, roster_empires = 6;
    public float pop_scale = 250f, remit_scale = 100f;
    public int[] grades = { 70, 58, 45, 33 };
    public Dictionary<string, OfficialActRule> acts = new();
    public float school_bonus = 0.3f;
    public float case_chance = 0.45f;
    public int case_max = 3, case_expire_months = 6;
    public float up_base = 0.15f, up_per_grade = 0.14f, up_per_favor = 0.003f, up_per_patron = 0.08f;
    public int grease_cost = 1500, grease_heat = 2;
    public float grease_up = 0.2f, move_base = 0.3f, plea_shift = 0.25f;
    public int demote_grade = 4;
    public float demote_chance = 0.35f;
    public int probe_base = 1, probe_venal = 3, clean_cap = 3, need_evidence = 3;
    public float impeach_base = 0.1f, impeach_per_evidence = 0.07f, impeach_per_repute = 0.0025f, impeach_per_favor = 0.0025f;
    public float impeach_win_repute = 8f, impeach_win_favor = 5f, impeach_lose_repute = 6f, impeach_lose_favor = 5f, impeach_exile_chance = 0.3f;
    public int secret_need = 2;
    public float secret_chance_per_evidence = 0.08f;
    public float voice_court = 0.05f, voice_city = 0.02f, voice_per_repute = 0.0004f;
    public float recommend_favor = 40f, recommend_base = 0.35f, recommend_per_favor = 0.005f;
    public int patron_cost = 500;
    public float patron_base = 0.3f, patron_per_repute = 0.006f, found_repute = 70f;
    public int restore_cost = 800;
    public float restore_base = 0.4f;
}

public static class OfficialSeatRules
{
    public static readonly string[] Acts = { "farm", "school", "road", "judge", "relief", "survey" };
    private static OfficialSeatConfig _config;

    public static OfficialSeatConfig Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Regimes", "Configs", "OfficialSeatRules.json");
                _config = JsonConvert.DeserializeObject<OfficialSeatConfig>(File.ReadAllText(path)) ?? new OfficialSeatConfig();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][官员席位] OfficialSeatRules.json 读取失败，照默认数值：{exception.Message}");
                _config = new OfficialSeatConfig();
            }
            _config.acts ??= new Dictionary<string, OfficialActRule>();
            if (_config.grades == null || _config.grades.Length < 4) _config.grades = new[] { 70, 58, 45, 33 };
            return _config;
        }
    }

    public static OfficialActRule Act(string kind) =>
        Config.acts.TryGetValue(kind, out OfficialActRule rule) && rule != null ? rule : new OfficialActRule();

    // 考等：0 上、1 中上、2 中、3 中下、4 下(均分对着 grades 四道线)
    public static int Grade(float average, int[] lines)
    {
        for (int i = 0; i < 4; i++)
            if (average >= lines[i]) return i;
        return 4;
    }

    // 任内增减折成 0~100 的分：持平 50，每增减一成加减 scale/10
    public static int Growth(double now, double basis, float scale)
    {
        if (basis <= 0d) return 50;
        return (int)Math.Round(Math.Max(0d, Math.Min(100d, 50d + (now - basis) / basis * scale)));
    }

    // 任满三条去向的机会(升、调、留，合计 1)。grade 0 上 … 4 下；plea: "stay" 请留任、"move" 请调、其余不请
    public static (float up, float move, float stay) Outcome(OfficialSeatConfig c, int grade, float favor, int patrons, bool greased, string plea)
    {
        float up = c.up_base + (2 - grade) * c.up_per_grade + favor * c.up_per_favor + patrons * c.up_per_patron + (greased ? c.grease_up : 0f);
        up = Math.Max(0.02f, Math.Min(0.9f, up));
        float move = c.move_base, stay = Math.Max(0.05f, 1f - up - move);
        if (plea == "stay")
        {
            float shift = Math.Min(move, c.plea_shift);
            move -= shift;
            stay += shift;
            up *= 0.6f;
        }
        else if (plea == "move")
        {
            float shift = Math.Min(stay, c.plea_shift);
            stay -= shift;
            move += shift;
        }
        float total = up + move + stay;
        return (up / total, move / total, stay / total);
    }

    // 弹劾的胜算
    public static float ImpeachOdds(OfficialSeatConfig c, int evidence, float repute, float favor) =>
        Math.Max(0.05f, Math.Min(0.95f, c.impeach_base + evidence * c.impeach_per_evidence + repute * c.impeach_per_repute + favor * c.impeach_per_favor));
}
