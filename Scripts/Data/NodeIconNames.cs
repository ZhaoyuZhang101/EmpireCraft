using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 制度、科技节点用哪张图标(只管名字，图都在 ui/shell 那一套)：先认节点名里的字眼(各文化线的同类制度字眼相同)，认不出的用分支图标。
// 游戏窗口见 UI/Shell/NodeIcons，手机网页照名字取图(见 TerminalHost.Reform)，独立核心不编界面，所以单放在这里
public static class NodeIconNames
{
    // 次序要紧：前面的先认
    private static readonly (string word, string icon)[] Institutions =
    {
        ("lift_party_ban", "party_affairs"), ("abolish_monarchy", "broken_chain"), ("universal_suffrage", "people"), ("abolish_slavery", "broken_chain"),
        ("abolish_serfdom", "broken_chain"), ("slavery", "chain"), ("constitutional", "diet"), ("great_charter", "edict"), ("parliament", "diet"),
        // 宋制(见 SongStatecraft)：更戍要排在 garrison 前，糊名排在 examination 前
        ("two_bureaus", "two_bureaus"), ("censorate", "censor"), ("circuit_intendants", "road_connect"), ("garrison_rotation", "banners"),
        ("sealed_exam", "sealed_exam"), ("paper_money", "paper_money"), ("maritime", "sailboat"),
        ("grand_council", "brush"), ("grand_secretariat", "edict"), ("secret_succession", "keys"), ("three_departments", "hu"), ("three_teachings", "temple"),
        ("enfeoffment", "token"), ("vassal_self", "heat_flag"), ("reduce_vassals", "broken_chain"), ("commandery", "ding"), ("county", "governance"),
        ("grace_edict", "edict"), ("tributary", "envoy"), ("jimi", "compass"), ("tusi", "city"), ("imperial_rule", "crown"), ("absolutism", "crown"),
        ("centralized", "imperial_seal"), ("principate", "ding"), ("feudal", "token"), ("theocra", "staff"), ("caliph", "staff"), ("clerical", "staff"),
        ("sultanate", "crown"), ("restoration", "sun"), ("regency", "hall_seat"), ("bakufu", "helmet"), ("sankin", "banners"), ("provincial_tax", "ingots"),
        ("provincial", "city"), ("ritsuryo", "bamboo"), ("kingship", "crown"), ("royal", "crown"), ("cabinet", "minister"), ("senate", "hall_stone"),
        ("committee", "party_affairs"), ("common_program", "edict"), ("security", "keys"), ("intelligence", "lock"), ("great_song", "phoenix"),
        ("private_wars", "shield"), ("merit_ranks", "swords"), ("border_garrison", "tower"), ("border_relief", "banners"), ("garrison", "helmet"), ("recruit", "banners"), ("conscription", "people"),
        ("warlord", "wall"), ("new_army", "rifle_shells"), ("drilling", "banners"), ("gunpowder", "rifle_shells"), ("firearms", "rifle_shells"),
        ("mamluk", "sword"), ("samurai", "sword"), ("knight", "helmet"), ("military_revolution", "rifle_shells"), ("legion", "shield"), ("decimal", "list"),
        ("banners", "banners"), ("horse_archer", "swords"), ("keshig", "shield"), ("guard", "shield"), ("army", "military"), ("fubo", "sailboat"),
        ("examination", "open_book"), ("recommend", "hu"), ("nine_rank", "gentry"), ("yangban", "gentry"), ("orthodoxy", "book"), ("registered", "list"), ("register", "list"),
        ("patriarchal", "tablet"), ("patrilineal", "people"), ("hereditary", "gentry"), ("sacrifice", "ding"), ("guoye", "farmland"),
        ("kabane", "gentry"), ("shinbutsu", "temple"), ("sakoku", "lock"), ("religio", "temple"), ("reformation", "book"), ("concordat", "envoy"),
        ("secular", "flask"), ("enlightenment", "bulb"), ("roman_law", "sentencing"), ("steppe_law", "sentencing"), ("jurisprudence", "sentencing"),
        ("madrasa", "open_book"), ("estates", "diet"), ("caste", "gentry"), ("four_classes", "gentry"), ("city_republic", "hall_stone"), ("city_state", "city"),
        ("publishing", "open_book"), ("tribal_meeting", "people"), ("shura", "people"), ("khuriltai", "people"), ("confederation", "banners"),
        ("alliance", "banners"), ("union", "banners"), ("clans", "houses"), ("tribe", "houses"), ("band", "houses"), ("sedentar", "houses"), ("settled", "brush"),
        ("well_field", "farmland"), ("land_equal", "bamboo"), ("handen", "bamboo"), ("salt_iron", "salt_pile"), ("two_tax", "cash_coins"),
        ("single_whip", "ingots"), ("poll_merger", "houses"), ("land_tax", "ingots"), ("land_sale", "title"), ("self_strength", "factory"),
        ("industrial", "factory"), ("planning", "factory"), ("mercantil", "market"), ("caravan", "market"), ("burgher", "market"), ("manor", "farmland"),
        ("shoen", "farmland"), ("iqta", "title"), ("jizya", "people"), ("bayt_al_mal", "money_bag"), ("waqf", "temple"), ("tax", "cash_coins"),
        ("post_relay", "road_connect"), ("water_conservancy", "water_wheel"), ("private_ownership", "keys"), ("diwan", "brush"), ("bureaucra", "brush"),
        ("fugitive", "chain"), ("dual_admin", "seal"), ("ulus", "token"), ("reform", "edict")
    };

    private static readonly Dictionary<string, string> Techs = new(StringComparer.Ordinal)
    {
        ["stoneworking"] = "axe", ["carpentry"] = "axe", ["tanning"] = "cocoons", ["writing"] = "bamboo", ["copper_smelting"] = "furnace", ["masonry"] = "wall",
        ["rammed_earth_housing"] = "houses", ["tiled_housing"] = "houses", ["courtyard_housing"] = "gentry", ["storied_housing"] = "tower",
        ["ward_housing"] = "market", ["bronze_casting"] = "ding", ["deep_mining"] = "peaks", ["silversmithing"] = "ingots", ["mathematics"] = "compass",
        ["ironworking"] = "furnace", ["crossbow"] = "swords", ["architecture"] = "city", ["steelmaking"] = "sword", ["alchemy"] = "flask",
        ["printing"] = "calligraphy", ["movable_type"] = "seal", ["steam_press"] = "book", ["telegraph"] = "envoy", ["radio"] = "bulb", ["internet"] = "compass",
        ["coastal_pilotage"] = "sailboat", ["ocean_navigation"] = "compass", ["gunpowder"] = "flask", ["matchlock"] = "rifle_shells",
        ["hongyi_cannon"] = "rifle_shells", ["urban_housing"] = "city", ["mythril_forging"] = "sword", ["scientific_method"] = "bulb",
        ["industrialization"] = "factory", ["banking"] = "cash_coins", ["rifling"] = "rifle_shells", ["electricity"] = "bulb", ["automatic_weapons"] = "rifle_shells",
        ["explosives"] = "heat_flag", ["motorization"] = "locomotive", ["petrochemistry"] = "flask", ["assault_rifles"] = "rifle_shells",
        ["armored_warfare"] = "ui/icons/corps/arm_tank", ["aviation"] = "ui/icons/corps/arm_fighter", ["modern_armor"] = "shield", ["skyscrapers"] = "tower",
        ["modern_urban_planning"] = "road_connect", ["computing"] = "list", ["nuclear_fission"] = "ui/icons/resources/iconRes_uranium",
        ["strategic_aviation"] = "ui/icons/corps/arm_bomber", ["adamantine_forging"] = "sword", ["arcology"] = "city", ["jet_engines"] = "ui/icons/corps/arm_fighter",
        ["rocketry"] = "heat_flag", ["nuclear_power"] = "ui/icons/resources/iconRes_uranium", ["satellites"] = "sun", ["space_program"] = "sun",
        ["automation"] = "factory", ["icbm"] = "heat_flag", ["energy_weapons"] = "rifle_shells", ["naval_artillery"] = "ui/icons/corps/ship_1",
        ["steam_ironclads"] = "ui/icons/corps/ship_2", ["coaling_stations"] = "ui/icons/resources/iconRes_coal", ["modern_warships"] = "ui/icons/corps/ship_3",
        ["naval_aviation"] = "ui/icons/corps/arm_fighter", ["naval_radar"] = "tower", ["nuclear_navy"] = "ui/icons/corps/ship_3", ["law_code"] = "sentencing",
        ["census"] = "list", ["ritual_rites"] = "hu", ["currency"] = "cash_coins", ["military_register"] = "banners", ["bureaucracy"] = "brush",
        ["taxation"] = "ingots", ["paper"] = "edict", ["canon_law"] = "temple", ["postal_roads"] = "road_connect", ["charter_towns"] = "market",
        ["standing_army"] = "helmet", ["civil_examination"] = "open_book", ["estates_assembly"] = "diet", ["fiscal_reform"] = "money_bag",
        ["secular_philosophy"] = "bulb", ["political_economy"] = "market", ["republicanism"] = "hall_stone", ["mass_politics"] = "party_affairs",
        ["social_theory"] = "book", ["nationalism"] = "flag"
    };

    private static readonly Dictionary<string, (string icon, int color)> Branches = new(StringComparer.Ordinal)
    {
        ["administration"] = ("palace", 0x8D3526), ["finance"] = ("cash_coins", 0x8A7434), ["military"] = ("swords", 0x56616E), ["society"] = ("people", 0x4F7A45),
        ["production"] = ("water_wheel", 0x3F6F7A), ["ideology"] = ("book", 0x6D4A7C), ["material"] = ("peaks", 0x6B6A52), ["metallurgy"] = ("furnace", 0x8A7434),
        ["construction"] = ("houses", 0x4F7A45), ["science"] = ("flask", 0x3F6F7A), ["naval"] = ("anchor", 0x3F5A86), ["civics"] = ("bamboo", 0x6D4A7C),
        ["foreign"] = ("envoy", 0x6D4A7C)
    };

    public static string Institution(string id, string branch)
    {
        if (!string.IsNullOrEmpty(id))
            foreach ((string word, string icon) in Institutions)
                if (id.IndexOf(word, StringComparison.Ordinal) >= 0) return icon;
        return Branch(branch);
    }

    // 有几样借的是别处的图标(ui/icons/…)；网页只有 ui/shell 那一套，shellOnly 时用分支的代替
    public static string Tech(string id, string branch, bool shellOnly = false) =>
        id != null && Techs.TryGetValue(id, out string icon) && !(shellOnly && icon.IndexOf('/') >= 0) ? icon : Branch(branch);

    public static string Branch(string branch) => Branches.TryGetValue(branch ?? "", out var known) ? known.icon : "bamboo";

    public static int Color(string branch) => Branches.TryGetValue(branch ?? "", out var known) ? known.color : 0x5C6157;
}
