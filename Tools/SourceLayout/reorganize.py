"""源码目录归类(2026-12-12)：把平铺的系统、窗口、组件按功能搬进子目录，并改掉各处写死的旧路径。

  python Tools/SourceLayout/reorganize.py [--root 仓库] [--check]

只搬文件、改路径文字，不改命名空间、类名和代码。
Scripts/GamePatches 不分目录：ModClass.OnLoad 按类型在程序集里的先后装补丁，搬动会改变安装顺序。表里没写到的文件会报错退出，什么都不动。
搬过以后再跑一次，只处理又冒出来的旧路径(别的分支合进来的文件)。搬动清单写在同目录 moves.json。
"""
import argparse, json, os, re, sys

G, W, C = "Scripts/GeneralSystems", "Scripts/UI/Windows", "Scripts/UI/Components"

# 左边是目标子目录，右边是文件(不带 .cs)。"Name" 连同它的分部文件 Name.*；"Name*" 按前缀
TABLE = {
G: {
 "Core": "EmpireCraftStrategicScheduler StableFrameRate GcPacing SaveBackups EntitySpawnStats FmodBridge CivMusic FavouriteSystem VanillaIdentitySystem RealmPriority PureMapMode",
 "History": "EventRecorder HistoryRecordSystem ReignRecordSystem BiographySystem NationWiki WorldChronicle LandmarkBookSystem",
 "Naming": "AncestralNameRule FallenDynastySystem CapitalLossNamingSystem DynastyNaming EmpireCoreNamingSystem RealmNamingSystem RegnalNameService NameCultureRepair TemplateNameRepair SettlementNaming UrbanLabelNaming WildernessNaming BookNamingSystem",
 "People": "People PersonDeath PersonExtras PersonRecruit PersonRef PersonView PersonalTieSystem KinRoster RoleRecruit DormantActorAI RealisticAgeSystem FamousTalentSystem AmbitionSystem RenownSystem",
 "Clans": "ClanBranchSystem ClanSystem GentrySystem GentryRules GentryHouseRules GentryBondRules LineageKinship KinshipRules PrehistoricClanSystem SurnameInheritanceSystem VirtualGenealogySystem",
 "Rulers": "KingdomRulers KingdomRulerBonus KingdomRulerSummon RulerKeys RulerPersonText RulerQualitySystem RulerTraitSystem ImperialSealSystem EmperorTourSystem PrivyPurse HarshRuleSystem MaladySystem GraceEdictService GraceEdictRules RitesSystem CorveeSystem ImperialAuthorityRules RealmAuthority RealmAuthorityRules",
 "Succession": "ConsortKinSystem HaremSuccessionSystem SuccessionCouncilSystem SuccessionLawSystem ConstitutionalSuccessionSystem InterregnumSystem PrinceLineage PrinceStruggleSystem ImperialElectionRules RoyalHouseSystem RoyalMarriageSystem PersonalUnionService MonarchyLegitimacy MonarchyLegitimacyRules ThroneSuspicion ShanrangSystem",
 "Court": "CourtActions CourtBodies CourtCrisisRules CourtCustoms CourtDoctrine CourtIssues CourtSystem QingyiSystem CliqueRules CliqueSystem OfficialRankRules OfficialRankSystem OfficeBans ExamSystem KejuSystem PerformanceSystem PopulationJurenRanking LateImperialSystem MilitaryRegency CorruptionRules CorruptionSystem",
 "EmpireLaw": "LawEvents",
 "Factions": "FactionBalanceSystem FactionClassSystem FactionEditor FactionPurgeSystem FactionRebelNaming FactionStanceSystem FactionStrengthSystem ClaimAgendaSystem ClaimPolicySystem ClaimRules ClaimTargetRules ClaimTuning",
 "Empires": "CompositeEmpireService CoreCapitalRestorationSystem DynasticCycleRules DynasticCycleSystem EmpireCoreControl EmpireFormationRules EmpireFormationService EmpirePartitionSystem FormationDiagnostics ImperialLegitimacyChallengeService KingdomFounding KingdomIdentityEvents LeftEmpireRepair MembershipCooldown MultiCapitalSystem MultiethnicTitleRules SmallStateSubmissionSystem SouthernRetreatRules SouthernRetreatSystem SouthernGarrisonSystem TianxiaSystem UnificationDrive UnificationSystem DeJureAgenda DeJureShareSystem TitleClaims HuaxiaClaims TitleHolders",
 "Vassals": "CityPeerageSystem VassalInvestitureService VassalReduction VassalReductionRules FeudalConquestService FeudalVassalService FeudalPosthumousSystem PartialEnfeoffment SubjectChain SubjectRules JimiSystem JimiTributeSystem TributaryAbolitionService TributaryRelations",
 "Administration": "AdministrationReorganizationSystem AdministrativeControlSystem InternalBoundarySystem ExclaveMaintenanceRules ExclaveMaintenanceSystem ForeignLandSystem",
 "Diplomacy": "DiplomacyActions DiplomacyLaws DiplomacyLedger RealmDiplomacySystem GreatPowerDiplomacy ModAllianceService HostageSystem MigrationRelations FrontierRelations WorldOrderSystem ResourceTributeSystem",
 "Dependencies": "ColonySystem DecolonizationSystem PuppetStateSystem OccupationPuppetSystem ExileGovernmentSystem ExileRules",
 "WarGoals": "WarCatalog WarChronicle WarGate WarGoalSystem WarObjective WarPeaceRules WarReparationsSystem WarSituation PeaceTable PeaceTermRules WartimeCustodySystem MemberWarAid WorldWarSystem",
 "Warfare": "AirPowerSystem MassacreSystem ScorchedEarthSystem OccupationReadIndex LegionStatisticsReadCache NativeDefenseSystem",
 "Rebellion": "RebellionRules RebellionSnowballSystem RebellionStartupService RebellionSystem PettyRebellion PopularGrievance SecessionGate SecessionSpread UpheavalGuard FamineUnrestSystem SectUprisingSystem MilitaryCoupSystem RevolutionSystem RestorationSystem SocialCrisisSystem WarlordEraSystem WarlordUnificationSystem ProvincialCollapseSystem",
 "Polities/Western": "HolyRomanSystem WesternRealm WesternTerms WesternTitles SenateSystem CityStateService",
 "Polities/Huaxia": "ZhouEraSystem ZhouSuccession GuoyeSystem SlaverySystem",
 "Polities/Nomads": "NomadAppanageSystem NomadCycleSystem NomadFeudalismSystem NomadRaidSystem SteppeOrderSystem SteppeRules ShuiTuSystem",
 "Polities/Banners": "BannerRules BannerSystem EthnicRankRules EthnicRankSystem",
 "Polities/Japan": "BakufuSystem ShogunateDramaSystem",
 "Polities/Arab": "CaliphateFaith EmirateSystem",
 "Polities/Aosong": "TransmigrantSystem AosongFiscalRules NaturalizationSystem",
 "Polities/Tribal": "TribalAssemblySystem TribalCouncilSystem TribalFissionService TribalWarSystem",
 "Finance": "ActorMoneyTransfers WalletReserveTransfers FiscalAdjustment FiscalBudgetPlanner FiscalBudgetRules FiscalDiagnostics TreasuryHoardSystem TreasuryRules TreasurySystem SectorTaxRules TaxErosionSystem StateDebtRules StateDebtSystem EmpireBankruptcySystem",
 "Trade": "CommodityMarketSystem GoodsLedger MarketSystem StockMarketSystem TradeRouteSystem TradeWarSystem EconomicCircleSystem EconomicCycleSystem BoatFunding BoatLedger",
 "Companies": "CompanyMoneyRules CompanyNaming CompanyRealm CompanyRules CompanySystem ConglomerateSystem EnterpriseSystem",
 "Livelihood": "AnimalHusbandrySystem FarmlandSystem GranarySystem LandEconomySystem LandKinds LivelihoodSystem MineralResourceSystem VirtualFarmScan VirtualIndustrySystem IndustryBuildingSystem FactorySystem DisasterSystem",
 "Population": "CityPopulationSystem PopulationEconomyAccounts PopulationEconomySystem PopulationParallelSystem PopulationRuntimeDiagnostics ClassSystem UrbanCitizenSystem UrbanEmploymentSystem StateSettlementRules StateSettlementSystem SettlementSeaSearch",
 "Cities": "CityAssetSettlement CityConstructionSystem CityDissolution CityFragmentSystem CityGeographySystem CityLeaderBonus CityLeaderChecks CityLeaderSummon CityLeaders CityLedger CityLedgerSupply CityPlacementSystem CityPlanEditing CityPlanWorks CityRelocationSystem CityResettlementSystem CityResourceTransferSystem CityStabilityMath CityStabilityRules CityStabilitySystem CityStyleSystem CityTerritoryProtection CityZoningSystem RuralSettlementSystem WallGateSystem",
 "Terrain": "PlateauGenerator PlateauPaintLedger PlateauShaper PlateauSides PlateauTerrain BarrenLandSystem WildernessDevelopmentSystem WildernessPassage WildernessPlotSystem WildernessSystem TerrainResistance TerritoryGrain ConnectivityJob ConnectivityRules ConnectivitySystem WallPassage NativeVegetationScheduler",
 "MapView": "SmoothBorders LayerDiagnostics LayerHooks EnclaveFill KingdomColorService VassalColorService CustomColorSystem MapWallSystem",
 "Flags": "KingdomFlagSystem",
 "Culture": "CultureDoctrines CultureModernizationSystem CultureRadiation CultureReformSystem CultureService CultureShareRules RealmCultureSystem",
 "Religion": "ReligionChronicle ReligionConversionSystem ReligionDiagnostics ReligionFaith ReligionHeads ReligionReachRules ReligionSchismSystem ReligionSphere ReligionTenets ReligiousPersecution ReligiousTension BackgroundReligionSystem NativeFaithSystem SyncretismSystem SchismSystem IslamicSchismSystem",
 "Religion/Papacy": "PapacySystem PapalElection PopeLegitimacy",
 "Ideology": "IdeologyDynamicsSystem IdeologyEducationSystem IdeologyFamilies IdeologyInstitutionPaths IdeologyParallelContact IdeologyPopulationSystem IdeologySpreadSystem AncientSchoolsSystem NationalSentimentSystem MediaSystem PublicOpinionSystem SpeechFreedomSystem",
 "Institutions": "InstitutionDefinitionRegistry InstitutionRealm InstitutionRules InstitutionSystem LegacyInstitutionSystem ProductionInstitutionPaths",
 "Technology": "TechCalendarRules TechDriveSystem TechRollbackSystem TechnologyContentRules TechnologyStateRules TechnologySystem",
 "Modern": "ConstitutionSystem ConstitutionalEconomySystem RepublicSystem ModernAutonomySystem ModernLegitimacy ModernPolicySystem ModernStability ModernStateFormationSystem ModernTitleCentralization ModernWording StateModernization ProvincialPoliticsSystem LabourSystem SpaceRaceSystem NationalUnificationSystem",
 "Modern/Parties": "PartyBanSystem PartyFinanceSystem PartyInnerSystem PartyOpeningRules PartyPeople PartyRelations PartySystem ParliamentBillSystem ParliamentSystem",
},
W: {
 "Empire": "EmpireBeaurauWindow EmpireCoreWindow EmpireHistoryWindow EmpireListWindow EmpireSettingWindow EmpireWindow TianxiaWindow SenateWindow NationWikiWindow",
 "Kingdom": "KingdomAffairsWindow KingdomClaimsWindow KingdomLawWindow KingdomMilitaryWindow KingdomOverviewWindow KingdomTitleWindow FiefWindow RegimeWindow",
 "Factions": "AddFactionMemberWindow AddFactionWindow FactionDetailWindow ClaimTargetWindow",
 "People": "DynastyLineageWindow LineageChartWindow GentryLineageWindow SpecificClanListWindow SpecificClanWindow FamousTalentWindow ChangeUnitWindow TraitsSelectWindow",
 "Cities": "CityNameHistoryWindow CityPlanScreen CityStyleWindow FactoryWindow SettlementWindow WildernessWindow",
 "Economy": "CompanyWindow MarketWindow",
 "Culture": "CultureBooksWindow CultureInfoWindow CultureSpeciesPairWindow IdeologyInfoWindow InstitutionCultureWindow InstitutionWindow TechWindow ReligionDisplay ReligionInfoWindow WorldReligionsWindow",
 "War": "DiplomacyWindow WarDisplay WarInfoWindow",
 "Scenario": "ScenarioEditorScreen WorldMapWindow",
 "System": "BugReportWindow GuideWindow MetaColorWindow ModSettingsWindow OnlineUpdateWindow PureMapNoticeWindow TerminalWindow TerritoryFontWindow",
},
C: {
 "Kit": "AdvancedButton FillToWindowBottom HistoryEventRow HoverMarqueeText HoverVerticalScrollText RailScroller RailNav RailSettler SimpleText SimpleToggle SimpleWindowTab TabColumns UIHelper UpdateBadge WideKit WideScrollWindow WideStatsField WideWindowScrollArea WindowBackState HiResIconFilter CultureIcons FlagPlate TerminalConnectCard WorldMapLoadingScreen",
 "Graphs": "GraphLayout GraphView InstitutionGraphView TechGraphView SpecificClanGraphView FactionPieChart HemicycleChart LegislatureCharts TreasuryChart",
 "Panels": "ClaimScalePanel CourtActionsPanel CourtPanel DecisionScalePanel GoodsCard LawPanel MaladyPanel MarketCard PartyAffairsPanel SchismPanel SteppePanel ZhouPanel WarBadge",
 "People": "CityLeaderViews KingdomRulerViews PersonAvatar SelectedPersonBar TraitButtonInset TraitTooltipRow",
 "Map": "BoatMarkerRenderer CityDetailOverlay CityPlanOverlay ClaimTargetMap RealmMapPanel CorpsMapRenderer EmperorMarkerRenderer MapLabelOverlay MapOverlayCanvas MapWallOverlay MapZoomTier RealmMiniMap RoadOverlay WildernessOverlay WildernessShape WildernessTerritory ZoneFlipOverlay",
 "MapLabels": "BakedGlyphFont BundledTerritoryFonts TerritoryFontSettings TerritoryLabelProjection TerritoryLabelRenderer",
},
}

TEXT = (".cs", ".csproj", ".ps1", ".py", ".js", ".html", ".json", ".jsonc", ".md", ".txt", ".bat", ".cmd", ".xml", ".sh", ".csv")
SKIP = {".git", "bin", "obj", "dist", "node_modules", "publish", ".claude", ".idea", ".mapshader", "core", "GameResources", "SourceLayout"}

# git show 提交号:Scripts/……：取的是旧提交里的文件，路径不能改
AT_COMMIT = re.compile(r"[\w^~]:Scripts[\\/]+$")

# 几个回归脚本把目录和文件名分开拼：改成按文件名找
SPECIAL = [
    ("'UI', 'Windows', 'ClaimTargetWindow.cs'", "'UI', 'Windows', 'Factions', 'ClaimTargetWindow.cs'"),
    ("""(Join-Path $root ('Scripts/GeneralSystems/'+$file+'.cs'))""",
     """(Get-ChildItem (Join-Path $root 'Scripts/GeneralSystems') -Recurse -Filter ($file+'.cs')).FullName"""),
    (""" $path='Scripts/GeneralSystems/'+$file
 $current=Get-Content (Join-Path $root $path) -Raw""",
     """ $path='Scripts/GeneralSystems/'+$file
 $current=Get-Content (Join-Path $root ('Scripts/GeneralSystems/MapView/'+$file)) -Raw"""),
]

def plan(root):
    moves, errors, stems = {}, [], {}
    for base, groups in TABLE.items():
        owner = {}
        for folder, names in groups.items():
            for name in names.split():
                if name in owner: errors.append(f"写了两遍: {base}/{name}")
                owner[name] = folder
        for file in sorted(os.listdir(os.path.join(root, base))):
            if not file.endswith(".cs"): continue
            folder = owner.get(file[:-3]) or owner.get(file.split(".")[0])
            if folder is None: errors.append(f"没归类: {base}/{file}"); continue
            moves[f"{base}/{file}"] = f"{base}/{folder}/{file}"
        stems[base] = owner
    return moves, errors, stems

def rewriter(root, moves):
    """改旧路径文字。搬过的文件按表认，分部文件跟着主文件走"""
    known = dict(moves)
    log = os.path.join(root, "Tools/SourceLayout/moves.json")
    if os.path.exists(log): known = {**json.load(open(log, encoding="utf8")), **known}
    by = {}
    for old, new in known.items():
        base, file = old.rsplit("/", 1)
        by.setdefault(base[len("Scripts/"):], {})[file[:-3]] = new[len(base) + 1:].rsplit("/", 1)[0]
    parts = []
    for base, files in by.items():
        names = "|".join(re.escape(n) for n in sorted(files, key=len, reverse=True))
        parts.append((re.compile(r"(?<![\w])(" + base.replace("/", r"[\\/]+") + r")([\\/]+)(" + names + r")(?![\w])"), files))
    def run(text):
        for pattern, files in parts:
            text = pattern.sub(lambda m: m[0] if AT_COMMIT.search(m.string, max(0, m.start() - 60), m.start())
                               else m[1] + m[2] + files[m[3]].replace("/", m[2]) + m[2] + m[3], text)
        # Python 里分段拼的路径：'GeneralSystems', 'X.cs'
        files = by.get("GeneralSystems", {})
        text = re.sub(r"'GeneralSystems', '([\w.]+)\.cs'", lambda m: m[0] if m[1] not in files else
                      "'GeneralSystems', " + "".join(f"'{d}', " for d in files[m[1]].split("/")) + f"'{m[1]}.cs'", text)
        for old, new in SPECIAL:
            text = text.replace(old, new)
        return text
    return run, known

def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--root", default="."); ap.add_argument("--check", action="store_true")
    a = ap.parse_args(); sys.stdout.reconfigure(encoding="utf8")
    root = os.path.abspath(a.root)
    moves, errors, _ = plan(root)
    names = {}
    for old, new in moves.items():
        if os.path.exists(os.path.join(root, new)): errors.append(f"目标已存在: {new}")
    if errors: print("\n".join(errors)); sys.exit(1)
    run, known = rewriter(root, moves)
    edits = []
    for folder, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in SKIP and not os.path.exists(os.path.join(folder, d, ".git"))]
        for f in files:
            path = os.path.join(folder, f)
            if not f.endswith(TEXT) or os.path.getsize(path) > 20_000_000: continue
            raw = open(path, "rb").read()
            try: text = raw.decode("utf8")
            except UnicodeDecodeError: continue
            crlf = "\r\n" in text
            out = run(text.replace("\r\n", "\n")) if crlf and text.count("\n") == text.count("\r\n") else run(text)
            if crlf and "\r\n" not in out: out = out.replace("\n", "\r\n")
            if out != text: edits.append((path, out.encode("utf8")))
    print(f"要搬 {len(moves)} 个文件，改路径文字 {len(edits)} 个文件")
    if a.check: return
    for path, raw in edits: open(path, "wb").write(raw)
    for old, new in moves.items():
        target = os.path.join(root, new); os.makedirs(os.path.dirname(target), exist_ok=True)
        os.rename(os.path.join(root, old), target)
    with open(os.path.join(root, "Tools/SourceLayout/moves.json"), "w", encoding="utf8", newline="\n") as f:
        json.dump(known, f, ensure_ascii=False, indent=1, sort_keys=True); f.write("\n")
    print("完成")

main()
