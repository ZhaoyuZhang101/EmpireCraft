namespace EmpireCraft.Scripts.UI.Shell;

// 由 Tools/IconForge/emblem_anim_forge.py 生成，不要手改：ui/shell/anim/sheets/<组>.png 里一行一枚图标，行序就是这里的次序
internal static class IconReelSheets
{
    internal const int Frames = 10, Rate = 9;

    internal sealed class Sheet
    {
        internal readonly string Name, Folder;
        internal readonly string[] Icons;

        internal Sheet(string name, string folder, string[] icons)
        {
            Name = name;
            Folder = folder;
            Icons = icons;
        }
    }

    internal static readonly Sheet[] All =
    {
        new("powers", "ui/icons/godpowers/", new[]
        {
            "actor_create_kingdom", "assign_settlement", "battle_sound", "bestow_famous_general", "bestow_famous_minister", "build_palace",
            "city_flourish", "city_view", "civ_music", "companies", "corps_command", "create_empire", "deposit_clear", "diplomacy", "dissolve_city",
            "edification_layer", "empire_form", "empire_layer", "empire_list", "factory_large", "factory_medium", "factory_small", "famous_talents",
            "fief_layer", "flag_layer", "flag_layer_labels", "force_vassal", "gentry_layer", "governance_layer", "institution_browse_culture",
            "institution_convert_culture", "jimi_policy", "market_layer", "place_city", "place_fort", "place_town", "place_village", "population_add",
            "population_remove", "raze_settlement", "realm_culture_empire", "realm_culture_kingdom", "release_vassal", "relocate_city",
            "remove_empire", "restore_title_culture", "restyle_city", "road_connect", "road_erase", "road_paint", "tech_rollback",
            "tech_rollback_world", "territory_font", "tianxia_layer", "transmigrant_landing", "transmigrant_senate", "wealth_layer", "wild_develop",
            "wild_neutral", "wild_title", "wild_title_clear", "wild_window", "world_library", "zhou_advance", "zhou_bestow", "zhou_conference"
        }),
        new("plots", "ui/icons/plots/", new[]
        {
            "plot_adopt_central_plains_institutions", "plot_become_empire", "plot_combine_kingdom", "plot_develop_wilderness",
            "plot_emperor_extend_posthumous", "plot_emperor_posthumous_name", "plot_emperor_revise_posthumous", "plot_emperor_simplify_posthumous",
            "plot_emperor_year_name", "plot_empire_move_back_to_capital", "plot_empire_plots", "plot_empire_take_back_title",
            "plot_empirecraft_city_culture_shift", "plot_empirecraft_cultural_assimilation_duty",
            "plot_empirecraft_independent_title_culture_conversion", "plot_empirecraft_kingdom_regime_conversion",
            "plot_empirecraft_restore_native_culture", "plot_empirecraft_road_treaty", "plot_empress_dowager_install_son",
            "plot_faction_leader_influence_local_kingdom", "plot_feudal_annex_vassal", "plot_feudal_independence_war", "plot_feudal_offer_vassalage",
            "plot_feudal_tighten_vassalage", "plot_force_stop_war", "plot_king_acquire_title", "plot_kingdom_add_city_into_title",
            "plot_kingdom_allow_army", "plot_kingdom_allow_diplomacy", "plot_kingdom_allow_independent", "plot_kingdom_allow_self_army",
            "plot_kingdom_allow_succession", "plot_kingdom_change_capital_title", "plot_kingdom_create_title", "plot_kingdom_culture_reform",
            "plot_kingdom_destroy_title", "plot_kingdom_expose_crime", "plot_kingdom_get_title", "plot_kingdom_join_empire",
            "plot_kingdom_petition_title", "plot_kingdom_start_invite_to_faction", "plot_kingdom_start_join_taken_alliance",
            "plot_kingdom_start_religion_war", "plot_member_aid_center", "plot_member_aid_neighbour", "plot_member_request_aid",
            "plot_minister_acquire_empire", "plot_minister_acquire_title", "plot_minister_receive_nine_bestowments", "plot_new_empire_royal",
            "plot_rebuild_city_style", "plot_usurp_imperial_legitimacy", "plot_war_forage"
        }),
        new("traits", "ui/icons/actor_traits/", new[]
        {
            "iconDissoluteRuler", "iconEmpireArmy", "iconEmpireEliteArmy", "iconEmpireOfficer", "iconFatuousRuler", "iconFounderRuler", "iconGongshi",
            "iconGreatRestorerRuler", "iconJingshi", "iconJuren", "iconOfficerLeave", "iconRestorerRuler", "iconTalentGeneralFamous",
            "iconTalentGeneralFine", "iconTalentGeneralPillar", "iconTalentMinisterFamous", "iconTalentMinisterFine", "iconTalentMinisterPillar",
            "iconTyrantRuler", "iconWeakRuler", "iconWiseRuler", "ideology_Agrarianism", "ideology_Agrarianism_arabic", "ideology_Agrarianism_aztec",
            "ideology_Agrarianism_india", "ideology_Agrarianism_japan", "ideology_Agrarianism_ojibwe", "ideology_Agrarianism_roma",
            "ideology_Agrarianism_youmu", "ideology_Anarchism", "ideology_Animism", "ideology_Authoritarianism", "ideology_Capitalism",
            "ideology_Centrism", "ideology_Communism", "ideology_Confucianism", "ideology_Confucianism_arabic", "ideology_Confucianism_aztec",
            "ideology_Confucianism_india", "ideology_Confucianism_japan", "ideology_Confucianism_kosher", "ideology_Confucianism_ojibwe",
            "ideology_Confucianism_roma", "ideology_Confucianism_viking", "ideology_Confucianism_youmu", "ideology_Conservatism",
            "ideology_ConservativeLiberalism", "ideology_ConsortKin", "ideology_ConsortKin_arabic", "ideology_ConsortKin_aztec",
            "ideology_ConsortKin_india", "ideology_ConsortKin_roma", "ideology_ConsortKin_youmu", "ideology_Diplomatists",
            "ideology_Diplomatists_arabic", "ideology_Diplomatists_aztec", "ideology_Diplomatists_india", "ideology_Diplomatists_japan",
            "ideology_Diplomatists_ojibwe", "ideology_Diplomatists_roma", "ideology_Diplomatists_youmu", "ideology_Eunuchs",
            "ideology_Eunuchs_arabic", "ideology_Fascism", "ideology_GreatClans", "ideology_GreatClans_arabic", "ideology_GreatClans_aztec",
            "ideology_GreatClans_india", "ideology_GreatClans_japan", "ideology_GreatClans_ojibwe", "ideology_GreatClans_roma",
            "ideology_GreatClans_youmu", "ideology_HuangLao", "ideology_HuangLao_arabic", "ideology_HuangLao_aztec", "ideology_HuangLao_india",
            "ideology_HuangLao_japan", "ideology_HuangLao_ojibwe", "ideology_HuangLao_roma", "ideology_HuangLao_youmu", "ideology_ImperialPower",
            "ideology_ImperialPower_arabic", "ideology_ImperialPower_aztec", "ideology_ImperialPower_india", "ideology_ImperialPower_japan",
            "ideology_ImperialPower_ojibwe", "ideology_ImperialPower_roma", "ideology_ImperialPower_youmu", "ideology_Legalism",
            "ideology_Legalism_arabic", "ideology_Legalism_aztec", "ideology_Legalism_india", "ideology_Legalism_japan", "ideology_Legalism_roma",
            "ideology_Legalism_youmu", "ideology_Libertarianism", "ideology_MilitaryMerit", "ideology_MilitaryMerit_arabic",
            "ideology_MilitaryMerit_aztec", "ideology_MilitaryMerit_india", "ideology_MilitaryMerit_japan", "ideology_MilitaryMerit_ojibwe",
            "ideology_MilitaryMerit_roma", "ideology_MilitaryMerit_youmu", "ideology_Mohism", "ideology_Mohism_arabic", "ideology_Mohism_aztec",
            "ideology_Mohism_india", "ideology_Mohism_japan", "ideology_Mohism_roma", "ideology_Mohism_youmu", "ideology_ReligiousDemocracy",
            "ideology_RoyalKin", "ideology_RoyalKin_arabic", "ideology_RoyalKin_aztec", "ideology_RoyalKin_india", "ideology_RoyalKin_japan",
            "ideology_RoyalKin_roma", "ideology_RoyalKin_youmu", "ideology_SocialDemocracy", "ideology_SocialLiberalism", "ideology_Socialism",
            "ideology_Strategists", "ideology_Strategists_arabic", "ideology_Strategists_aztec", "ideology_Strategists_india",
            "ideology_Strategists_japan", "ideology_Strategists_ojibwe", "ideology_Strategists_roma", "ideology_Strategists_viking",
            "ideology_Strategists_youmu", "ideology_YinYang", "ideology_YinYang_arabic", "ideology_YinYang_aztec", "ideology_YinYang_egypt",
            "ideology_YinYang_india", "ideology_YinYang_japan", "ideology_YinYang_kosher", "ideology_YinYang_ojibwe", "ideology_YinYang_persepolis",
            "ideology_YinYang_roma", "ideology_YinYang_viking", "ideology_YinYang_youmu", "warbox_cosmopolite", "warbox_generous", "warbox_hoarder",
            "warbox_loyal", "warbox_peacemaker", "warbox_treacherous", "warbox_xenophobe"
        }),
        new("tools", "ui/icons/", new[]
        {
            "iconLock", "iconNationLayer", "iconToolCoreAddTitle", "iconToolCoreCreate", "iconToolCoreDestroy", "iconToolCoreLayer",
            "iconToolCoreRemoveTitle", "iconToolCoreShare", "iconToolDeJureDesk", "iconToolHolyCity", "iconToolProvinceAdd", "iconToolProvinceCreate",
            "iconToolProvinceRemove", "iconToolTianxiaJoin", "iconToolTianxiaLeave", "iconToolTianxiaShare", "iconToolTitleAdd",
            "iconToolTitleCreate", "iconToolTitleLayer", "iconToolTitleRemove", "iconToolTitleShare"
        })
    };
}
