using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NCMS.Extensions;
using NeoModLoader.General;
using NeoModLoader.General.Game.extensions;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using UnityEngine;
using static EmpireCraft.Scripts.HelperFunc.OverallHelperFunc;
using static System.Collections.Specialized.BitVector32;
using Random = System.Random;

namespace EmpireCraft.Scripts.AI
{
    public static class EmpireCraftPlotsAddition
    {
        // 派系首领插手地方、国君邀别国入派花的名望(以前 50，邀人门槛 300；名望开销按身份年入的新名望重定(用户 2026-11-10 "名望开销也可以调整"；稳态皇帝八九百、一品大员五百上下、封君五百、五品一两百))
        private const int FactionLeaderLocalInfluenceCost = 30;
        private const int InviteToFactionCost = 30;
        private const int InviteToFactionMinRenown = 200;
        private static readonly HashSet<string> FailedPlotExecutions = new();
        public static PlotAsset Rebellion;
        private static readonly HashSet<string> s_guardedPlotIds = new HashSet<string>();

        // 国君邀别国入派(kingdom_start_invite_to_faction)的对象：本帝国的核心国(发起人是成员国之主、在本帝国的派系里、名望够)
        private static Kingdom FindLocalFactionInfluenceTarget(SchemeContext ctx)
        {
            if (!ctx.RulesRealm || ctx.Person.Renown < InviteToFactionCost) return null;
            Kingdom source = ctx.Realm;
            Empire empire = source.GetEmpire();
            FixedFaction faction = FactionPeople.FactionOf(ctx.Person);
            if (empire == null || empire.IsArchived() || source == empire.CoreKingdom || faction == null ||
                faction.Empire != empire) return null;
            Kingdom core = empire.CoreKingdom;
            return core != null && !core.isRekt() && core.GetEmpire() == empire ? core : null;
        }

        // 这人领着的派系(是派系首领才有；纯净地图下首领可以没有实体)
        private static FixedFaction GetLeadingFaction(PersonView person)
        {
            if (!person.Alive) return null;
            FixedFaction faction = FactionPeople.FactionOf(person);
            return faction != null && faction.GetLeaderPerson().Id == person.Id ? faction : null;
        }

        private static bool CanFactionLeaderInfluenceLocalKingdom(PersonView person, Kingdom target)
        {
            FixedFaction faction = GetLeadingFaction(person);
            Empire empire = faction?.Empire;
            return person.Renown >= FactionLeaderLocalInfluenceCost &&
                   empire != null && !empire.isRekt() && !empire.IsArchived() &&
                   target != null && !target.isRekt() && target != empire.CoreKingdom &&
                   target.GetEmpire() == empire && target.GetFactionRatioValue(faction) < 100;
        }

        private static Kingdom FindFactionLeaderLocalInfluenceTarget(PersonView person)
        {
            FixedFaction faction = GetLeadingFaction(person);
            Empire empire = faction?.Empire;
            if (empire?.kingdoms_list == null || person.Renown < FactionLeaderLocalInfluenceCost) return null;
            return empire.kingdoms_list
                .Where(target => CanFactionLeaderInfluenceLocalKingdom(person, target))
                .OrderBy(target => target.GetFactionRatioValue(faction))
                .ThenByDescending(target => target.getPopulationPeople())
                .FirstOrDefault();
        }

        private static bool FindIndependentTitleCultureConversion(SchemeContext ctx, out KingdomTitle title,
            out string candidate)
        {
            title = null;
            candidate = null;
            if (!ctx.RulesRealm) return false;
            Kingdom kingdom = ctx.Realm;
            if (kingdom.IsInEmpire()) return false;

            title = kingdom.GetMainTitle();
            if (title?.data == null || title.isRekt() || title.title_capital == null ||
                title.title_capital.isRekt() || title.title_capital.kingdom != kingdom ||
                kingdom.cities?.Contains(title.title_capital) != true)
            {
                title = null;
                return false;
            }

            return CultureService.FindTitleCultureConversionCandidate(title, out candidate);
        }

        private static bool FindCultureRestorationCity(SchemeContext ctx, out City city, out string culture)
        {
            city = null;
            culture = null;
            if (!ctx.RulesRealm) return false;
            Kingdom kingdom = ctx.Realm;
            if (kingdom.cities == null) return false;

            foreach (City candidateCity in kingdom.cities
                         .Where(item => item?.data != null && !item.isRekt())
                         .OrderBy(item => item == kingdom.capital ? 0 : 1)
                         .ThenBy(item => item.id))
            {
                if (!CultureService.FindCultureRestorationCandidate(candidateCity, kingdom,
                        out string candidateCulture)) continue;
                city = candidateCity;
                culture = candidateCulture;
                return true;
            }
            return false;
        }

        // 世界规则"禁止原版结盟"(默认开启)：原版的建盟/入盟决议不再发起，也不再继续推进。
        // 模组自己建的同盟(共主联盟、城邦同盟、反帝同盟等)直接调用接口，不受影响。
        private static void BlockVanillaAlliancePlots()
        {
            foreach (PlotAsset plot in new[]
                     { PlotsLibrary.alliance_create, AssetManager.plots_library.get("alliance_join") })
            {
                if (plot == null) continue;
                var possible = plot.check_is_possible;
                plot.check_is_possible = pActor =>
                    !IsVanillaAllianceBlocked() && (possible == null || possible(pActor));
                var shouldContinue = plot.check_should_continue;
                plot.check_should_continue = pActor =>
                    !IsVanillaAllianceBlocked() && (shouldContinue == null || shouldContinue(pActor));
                var canBeForced = plot.check_can_be_forced;
                if (canBeForced != null)
                    plot.check_can_be_forced = pActor =>
                        !IsVanillaAllianceBlocked() && canBeForced(pActor);
                var tryToStart = plot.try_to_start_advanced;
                if (tryToStart != null)
                    plot.try_to_start_advanced = (pActor, pPlotAsset, pForced) =>
                        !IsVanillaAllianceBlocked() && tryToStart(pActor, pPlotAsset, pForced);
                var action = plot.action;
                if (action != null)
                    plot.action = pActor => !IsVanillaAllianceBlocked() && action(pActor);
            }
        }

        private static bool IsVanillaAllianceBlocked() => ModAllianceService.IsVanillaAllianceBanned();

        private static void GuardAllPlotAssets()
        {
            foreach (var asset in AssetManager.plots_library.getList())
            {
                var plotAsset = (PlotAsset)asset;
                GuardPlotAsset(plotAsset);
            }

            GuardPlotAsset(PlotsLibrary.alliance_create);
        }

        private static void GuardPlotAsset(PlotAsset plotAsset)
        {
            if (plotAsset == null || string.IsNullOrWhiteSpace(plotAsset.id))
            {
                return;
            }

            if (!s_guardedPlotIds.Add(plotAsset.id))
            {
                return;
            }

            string plotId = plotAsset.id;

            if (plotAsset.check_is_possible != null)
            {
                var original = plotAsset.check_is_possible;
                plotAsset.check_is_possible = pActor => SafePlotBoolCall(plotId, "check_is_possible", pActor, () => original(pActor));
            }

            if (plotAsset.check_should_continue != null)
            {
                var original = plotAsset.check_should_continue;
                plotAsset.check_should_continue = pActor => SafePlotBoolCall(plotId, "check_should_continue", pActor, () => original(pActor));
            }

            if (plotAsset.check_can_be_forced != null)
            {
                var original = plotAsset.check_can_be_forced;
                plotAsset.check_can_be_forced = pActor => SafePlotBoolCall(plotId, "check_can_be_forced", pActor, () => original(pActor));
            }

            if (plotAsset.try_to_start_advanced != null)
            {
                var original = plotAsset.try_to_start_advanced;
                plotAsset.try_to_start_advanced = (pActor, pPlotAsset, pForced) =>
                    SafePlotStartCall(plotId, pActor, pPlotAsset, pForced, () => original(pActor, pPlotAsset, pForced));
            }

            if (plotAsset.action != null)
            {
                var original = plotAsset.action;
                plotAsset.action = pActor => SafePlotBoolCall(plotId, "action", pActor, () => original(pActor));
            }
        }

        private static bool SafePlotBoolCall(string plotId, string stage, Actor actor, Func<bool> callback)
        {
            if (actor == null || callback == null)
            {
                return false;
            }

            try
            {
                return callback();
            }
            catch (Exception ex)
            {
                LogPlotGuardException(plotId, stage, actor, ex);
                return false;
            }
        }

        private static bool SafePlotStartCall(string plotId, Actor actor, PlotAsset plotAsset, bool forced, Func<bool> callback)
        {
            if (actor == null || plotAsset == null || callback == null)
            {
                return false;
            }

            try
            {
                return callback();
            }
            catch (Exception ex)
            {
                LogPlotGuardException(plotId, $"try_to_start_advanced(forced={forced})", actor, ex);
                return false;
            }
        }

        private static void LogPlotGuardException(string plotId, string stage, Actor actor, Exception ex)
        {
            string actorName = actor?.data?.name ?? "unknown_actor";
            // A failed plot may already have changed state; stop it instead of retrying it every AI tick.
            if (actor?.plot?.name == plotId)
            {
                actor.plot.setAlive(false);
            }

            string errorKey = $"{plotId}:{stage}";
            if (FailedPlotExecutions.Add(errorKey))
            {
                Debug.LogWarning($"[EmpireCraftPlotsAddition] plot '{plotId}' {stage} was stopped for actor '{actorName}': {ex}");
            }
        }

        // 便宜的先查(在不在打仗、能不能求法理)，可取的头衔(要逐个法理算)放最后
        private static bool CanRunKingdomGetTitlePlot(SchemeContext ctx) => ctx.Realm != null &&
            ctx.Realm.GetWarsCached(false).Count == 0 && CanContinueKingdomGetTitlePlot(ctx);

        private static bool CanContinueKingdomGetTitlePlot(SchemeContext ctx)
        {
            // 头衔按人(见 TitleHolders)：君主没有实体也判得了
            PersonView king = RulerOf(ctx);
            if (!king.Exists || !ctx.Realm.CanPursueDeJureTitle()) return false;
            return TitleHolders.CanTake(king);
        }

        private static Kingdom FindTitleReclamationTarget(Empire empire) => empire?.kingdoms_list.Find(kingdom =>
            empire.CanReclaimTitlesFrom(kingdom));

        private static Kingdom FindCrimeExposureTarget(SchemeContext ctx)
        {
            if (!ctx.RulesRealm) return null;
            Kingdom source = ctx.Realm;
            Empire empire = source.GetEmpire();
            FixedFaction faction = FactionPeople.FactionOf(ctx.Person);
            if (empire == null || empire.isRekt() || empire.IsArchived() || faction == null) return null;
            int renown = ctx.Person.Renown;
            return empire.kingdoms_list?.Find(target => target != null && !target.isRekt() &&
                target != source && target.GetEmpire() == empire && Exposable(target.RulerPerson(), source, empire, faction, renown));
        }

        // 被举发的别国之主按人认(君主改纯数据后没有实体：派系、名望、违法值读人物表与扩展数据)
        private static bool Exposable(PersonView accused, Kingdom source, Empire empire, FixedFaction faction, int renown)
        {
            if (!accused.Alive) return false;
            if (accused.Body is Actor body)
                return EmpireLawSystem.CanEnforceLawInEmpireScope(body, source) && body.GetFaction() != faction &&
                       body.renown / 2 < renown && body.GetViolateValue() >= 0;
            return EmpireLawSystem.CanEnforceLawInEmpireScope(accused, source) &&
                   FactionPeople.FactionOf(accused, empire) != faction && accused.Renown / 2 < renown &&
                   (accused.GetIdentity()?.ViolateLevel ?? -1) >= 0;
        }

        private static bool CanRunTributaryTitlePetition(SchemeContext ctx)
        {
            if (!ctx.RulesRealm) return false;
            Empire empire = ctx.Realm.GetTakenAllianceEmpire();
            return empire?.GetTributaryPetitionTitle(ctx.Realm) != null;
        }

        // 这人当着君主的各国(共主一身兼领几国)
        private static List<Kingdom> GetKingdomsRuledBy(PersonView person)
        {
            // 按人认(纯数据君主兼领的国也算，见 KingdomRulers.RealmsOf)
            if (!person.Alive || World.world?.kingdoms == null) return new List<Kingdom>();
            return KingdomRulers.RealmsOf(person);
        }

        private static Empire FindTakenAllianceEmpireCandidate(Kingdom kingdom, bool requireGoodOpinion)
        {
            if (kingdom == null)
            {
                return null;
            }

            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            {
                // 接壤之外还要宗主直辖之地够得着(封国、附庸挨着的远国不来朝，见 TributaryRelations.InReach)
                if (empire == null || empire.IsArchived() || !empire.IsNeighbourWith(kingdom) || !TributaryRelations.InReach(kingdom, empire) ||
                    kingdom.IsEmpire() && !JapanCourt.WillingToSubmit(kingdom, empire))
                {
                    continue;
                }

                if (!FeudalConquestService.HasTributeInstitution(empire))
                {
                    continue;
                }

                if (!empire.CanAcceptVoluntarySubmission() || kingdom.HasRebelledAgainst(empire) ||
                    !kingdom.CanVoluntarilyBecomeTributaryOf(empire) ||
                    !empire.MeetsTributaryPowerThreshold(kingdom))
                {
                    continue;
                }

                if (requireGoodOpinion && !kingdom.isOpinionTowardsKingdomGood(empire.CoreKingdom))
                {
                    continue;
                }

                return empire;
            }

            return null;
        }

        public static void init()
        {
            s_guardedPlotIds.Clear();
            AssetManager.plot_category_library.add(new PlotCategoryAsset()
            {
                id = "empirecraft_diplomacy",
                name = "plot_group_empirecraft_diplomacy",
                color = "#5EFFFF",
                show_counter = true,
                plot_retry_action = new PlotRetryAction(PlotCategoryLibrary.diplomacyRetryAction)
            });
            // 封建外交四项：上下文版定义的样板(2026-12-02 谋划框架，见 DecisionSystem.Schemes.cs)。只读发起人的国：
            // 条件结果收 SchemeContext，ctx.RulesRealm 即以前的 actor.kingdom.king == actor，ctx.Realm 即 actor.kingdom；
            // 目标记进 ctx.TargetKingdom，还合适就一直是它，不合适再另找(亲自发起的可以点，见 SchemeDef.Aims)
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "feudal_offer_vassalage",
                path_icon = "ui/icons/plots/plot_feudal_offer_vassalage",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                can_be_done_by_king = true,
                progress_needed = 15f
            }), new SchemeDef
            {
                Aims = ctx => World.world.kingdoms.list.Where(k => FeudalVassalService.WouldSubmit(ctx.Realm, k)),
                Possible = ctx => ctx.RulesRealm && ctx.Aimed(k => FeudalVassalService.WouldSubmit(ctx.Realm, k), () => FeudalVassalService.FindPeacefulSubmissionTarget(ctx.Realm)) != null,
                Continue = ctx => ctx.RulesRealm && ctx.Aimed(k => FeudalVassalService.WouldSubmit(ctx.Realm, k), () => FeudalVassalService.FindPeacefulSubmissionTarget(ctx.Realm)) != null,
                Execute = ctx => ctx.RulesRealm && FeudalVassalService.Bind(ctx.Realm, ctx.Aimed(k => FeudalVassalService.WouldSubmit(ctx.Realm, k), () => FeudalVassalService.FindPeacefulSubmissionTarget(ctx.Realm)))
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "feudal_tighten_vassalage",
                path_icon = "ui/icons/plots/plot_feudal_tighten_vassalage",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                can_be_done_by_king = true,
                progress_needed = 10f
            }), new SchemeDef
            {
                Aims = ctx => FeudalVassalService.GetDirectVassals(ctx.Realm).Where(k => FeudalVassalService.CanIncreaseControl(ctx.Realm, k)),
                Possible = ctx => ctx.RulesRealm && ctx.Aimed(k => FeudalVassalService.CanIncreaseControl(ctx.Realm, k), () => FeudalVassalService.FindControlTarget(ctx.Realm)) != null,
                Continue = ctx => ctx.RulesRealm && ctx.Aimed(k => FeudalVassalService.CanIncreaseControl(ctx.Realm, k), () => FeudalVassalService.FindControlTarget(ctx.Realm)) != null,
                Execute = ctx => ctx.RulesRealm && FeudalVassalService.IncreaseControl(ctx.Realm, ctx.Aimed(k => FeudalVassalService.CanIncreaseControl(ctx.Realm, k), () => FeudalVassalService.FindControlTarget(ctx.Realm)))
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "feudal_annex_vassal",
                path_icon = "ui/icons/plots/plot_feudal_annex_vassal",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                can_be_done_by_king = true,
                progress_needed = 25f
            }), new SchemeDef
            {
                Aims = ctx => FeudalVassalService.GetDirectVassals(ctx.Realm).Where(k => FeudalVassalService.CanAnnex(ctx.Realm, k)),
                Possible = ctx => ctx.RulesRealm && ctx.Aimed(k => FeudalVassalService.CanAnnex(ctx.Realm, k), () => FeudalVassalService.FindAnnexTarget(ctx.Realm)) != null,
                Continue = ctx => ctx.RulesRealm && ctx.Aimed(k => FeudalVassalService.CanAnnex(ctx.Realm, k), () => FeudalVassalService.FindAnnexTarget(ctx.Realm)) != null,
                Execute = ctx => ctx.RulesRealm && FeudalVassalService.Annex(ctx.Realm, ctx.Aimed(k => FeudalVassalService.CanAnnex(ctx.Realm, k), () => FeudalVassalService.FindAnnexTarget(ctx.Realm)))
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "feudal_independence_war",
                path_icon = "ui/icons/plots/plot_feudal_independence_war",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                can_be_done_by_king = true,
                progress_needed = 20f
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && FeudalVassalService.CanSeekIndependence(ctx.Realm),
                Continue = ctx => ctx.RulesRealm && FeudalVassalService.CanSeekIndependence(ctx.Realm),
                Execute = ctx => ctx.RulesRealm && FeudalVassalService.StartIndependenceWar(ctx.Realm)
            });
            // 以下各项同样是上下文版(2026-12-02 谋划改上下文版)：ctx.Realm 即以前的 pActor.kingdom、ctx.City 即 pActor.city、
            // ctx.RulesRealm 即 pActor.isKing()；名望、派系、特质按人物视图(ctx.Person)读写；目标记在 ctx.Target*(谋划数据与牌子上看得到)。
            // 只有实体版、又是君主本人的事(头衔、宗族、资质、纪事署名)取本国之主的实体(Ruler：君主眼下仍是实体，第 5 步改纯数据时一并换)；
            // 结果真要本人实体、发起人又可能没有实体的(谋叛)只在 Execute 里落成(Embody)，没办成并回人口(Release)
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "become_empire",
                path_icon = "ui/icons/plots/plot_become_empire",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 0,
                money_cost = 0,
                progress_needed = 60f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                // 只由王国 AI 点名发起(见 EmpireCraftKingdomBehCheckEmpire)
                Possible = ctx => false,
                // 西方封建制国家开国只称王(见 WesternTitles)：谋划名写"称王"
                Begin = ctx =>
                {
                    if (WesternTitles.WouldFoundAsKingdom(ctx.Realm)) ctx.Label = LM.Get("plot_become_empire_king");
                    // 日本、子天下之国(见 SubTianxia)写"立朝廷"
                    else if (JapanCourt.FoundsCourt(ctx.Realm) || SubTianxia.StyledAsKing(ctx.Realm)) ctx.Label = LM.Get("plot_become_empire_tenno");
                    return true;
                },
                // 上帝强制也要本文化已推行称帝制度(见 EmpireFormationService.HasImperialRule)
                Forcible = ctx => !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.BlocksEmpireFormation(ctx.Realm) &&
                                  EmpireFormationService.HasImperialRule(ctx.Realm),
                // 筹备期：打败仗、国库转负、被同文化别国超过、不再满足路线都会让称帝失败(进入冷却)
                Continue = ctx => ctx.RulesRealm && EmpireFormationService.ShouldContinuePreparation(ctx.Realm),
                Execute = ctx => ByRuler(ctx, BecomeEmpireAndStartEnfeoff)
            });
#if !EC_SERVER
            // 谋划说明：西方封建制国家写"筹备称王"
            PlotAsset becomeEmpire = AssetManager.plots_library.get("become_empire");
            PlotDescription genericDescription = becomeEmpire.get_formatted_description;
            becomeEmpire.get_formatted_description = plot =>
            {
                Kingdom realm = plot?.getAuthor()?.kingdom ??
                                (plot?.data != null ? World.world.kingdoms.get(plot.data.id_initiator_kingdom) : null);
                if (JapanCourt.FoundsCourt(realm) || SubTianxia.StyledAsKing(realm))
                    return LM.Get("plot_become_empire_info_tenno").Replace("$initiator_kingdom$", realm.name ?? "");
                if (!WesternTitles.WouldFoundAsKingdom(realm)) return genericDescription?.Invoke(plot) ?? "";
                return LM.Get("plot_become_empire_info_king").Replace("$initiator_kingdom$", realm.name ?? "");
            };
#endif
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "usurp_imperial_legitimacy",
                path_icon = "ui/icons/plots/plot_usurp_imperial_legitimacy",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 5,
                money_cost = 0,
                progress_needed = 60f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && ImperialLegitimacyChallengeService.TryFindTarget(ctx.Realm, out _),
                Continue = ctx => ctx.RulesRealm && ImperialLegitimacyChallengeService.TryFindTarget(ctx.Realm, out _),
                Execute = ctx => ByRuler(ctx, ImperialLegitimacyChallengeService.StartChallenge)
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "adopt_central_plains_institutions",
                path_icon = "ui/icons/plots/plot_adopt_central_plains_institutions",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 5,
                money_cost = 0,
                progress_needed = 30f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = CanAdoptCentralInstitutions,
                Continue = CanAdoptCentralInstitutions,
                Execute = ctx => ByRuler(ctx, CompositeEmpireService.AdoptCentralInstitutions)
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "combine_kingdom",
                path_icon = "ui/icons/plots/plot_combine_kingdom",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 5,
                money_cost = 0,
                progress_needed = 60f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => CanCombineKingdoms(ctx, requireCapitalTitle: true),
                Continue = ctx => CanCombineKingdoms(ctx, requireCapitalTitle: false),
                Execute = ctx =>
                {
                    PersonView king = RulerOf(ctx);
                    if (!king.Exists) return false;
                    List<Kingdom> allKingdoms = GetKingdomsRuledBy(ctx.Person);
                    if (allKingdoms.Count < 2) return false;

                    // 1. 帝国核心优先
                    Kingdom mainKingdom = allKingdoms.Find(k => k.IsInEmpire() && k.GetEmpire()?.CoreKingdom == k);
                    // 2. 其次主头衔首府所在的国
                    if (mainKingdom == null && TitleHolders.MainTitle(king) is KingdomTitle title)
                    {
                        if (title.title_capital?.kingdom is Kingdom seat && KingdomRulers.IsRulerOf(ctx.Person, seat)) mainKingdom = seat;
                    }
                    // 3. 再次本国
                    mainKingdom ??= ctx.Realm;
                    if (mainKingdom == null) return false;

                    foreach (var kingdom in allKingdoms)
                    {
                        if (kingdom == mainKingdom) continue;
                        List<City> citiesSnapshot = new List<City>(kingdom.cities);
                        for (int i = 0; i < citiesSnapshot.Count; i++)
                        {
                            citiesSnapshot[i]?.joinAnotherKingdom(mainKingdom);
                        }
                    }
                    // 日志要本人的实体(没有实体的这时落成、记完并回)
                    ByRuler(ctx, body =>
                    {
                        TranslateHelper.LogCombineKingdom(body);
                        return true;
                    });
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empire_plots",
                path_icon = "ui/icons/plots/plot_empire_plots",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 5,
                money_cost = 0,
                progress_needed = 60f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                // 朝堂诉求(临时派系)记在皇帝名下：只由诉求点名发起(见 TemporaryFaction)
                Possible = ctx => false,
                Forcible = ctx => true,
                // 工期照诉求的进度上限；名字记诉求类别(派系 AI 按名字认是哪件诉求，见 EmpireCraftKingdomBehCheckTemporaryFaction)
                Begin = ctx =>
                {
                    var run = ctx.Realm?.GetRegime() != null ? ctx.Realm.GetEmpire()?.RunningTemporaryFaction : null;
                    if (run == null) return false;
                    ctx.Asset.progress_needed = run.progressMax - run.acceleration;
                    ctx.Label = run.type.ToString();
                    return true;
                },
                Continue = ctx =>
                {
                    var kingdom = ctx.Realm;
                    var regime = kingdom?.GetRegime();
                    if (regime == null) return false;
                    var run = kingdom.GetEmpire()?.RunningTemporaryFaction;
                    if (run == null) return false;
                    if (!run.CheckContinue()) return false;
                    if (run.IsLocallyPushed && !run.CheckLocalContinue(run.GetKingdom())) return false;
                    if (!run.IsStarted()) return false;
                    if (!run.CheckTarget()) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    var run = ctx.Realm?.GetEmpire()?.RunningTemporaryFaction;
                    if (run == null) return false;
                    if (!run.CheckContinue() || !run.CheckTarget() ||
                        (run.IsLocallyPushed && !run.CheckLocalContinue(run.GetKingdom())))
                    {
                        run.End();
                        return false;
                    }
                    // 推动类决议(见 ClaimRules)：执行前取好目标制度，执行后对它发起改革
                    Empire runEmpire = run.GetEmpire();
                    var pushTarget = ClaimRules.FindPushTarget(runEmpire, run.type);
                    string runFaction = run.factionID;
                    run.RunExecute();
                    ClaimRules.AfterExecute(runEmpire, run.type, pushTarget, runFaction);
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "force_stop_war",
                is_basic_plot = true,
                path_icon = "ui/icons/plots/plot_force_stop_war",
                group_id = "empirecraft_diplomacy",
                min_level = 4,
                money_cost = 0,
                min_diplomacy = 8,
                show_for_unlockables_ui = false,
                can_be_done_by_king = true,
                check_target_war = true,
                requires_diplomacy = false
            }), new SchemeDef
            {
                // 打满年限的仗由战争月结点名双方君主议和(见 WarPatch)
                Possible = ctx => false,
                Forcible = ctx => ctx.Realm?.hasEnemies() == true,
                // 本国攻打满年限的仗(开国雄主的统一战争除外)；已有人在为这场仗议和的就附议，不另起
                Begin = ctx =>
                {
                    // 点名时已写好的那场仗(WarPatch 的超期议和经 aim 预写)照用，够格才算；没写的现找
                    War war = ctx.TargetWar != null
                        ? ForceStoppable(ctx.TargetWar, ctx.Realm) ? ctx.TargetWar : null
                        : FindWarToStop(ctx.Realm);
                    if (war == null) return false;
                    foreach (DecisionCase other in Schemes.All())
                    {
                        if (other.def != ctx.Id || Schemes.TargetWar(other) != war) continue;
                        // 附议进那件(点名发起时把那件交回调用方，见 SchemeContext.Join)
                        ctx.Join(other);
                        return false;
                    }
                    ctx.TargetWar = war;
                    return true;
                },
                Continue = ctx => ctx.TargetWar != null && !ctx.TargetWar.isRekt() && !ctx.TargetWar.hasEnded(),
                Execute = ctx =>
                {
                    War war = ctx.TargetWar;
                    if (war == null || war.hasEnded()) return false;
                    World.world.wars.endWar(war, WarWinner.Peace);
                    return true;
                }
            });
            // "还于旧都"：回到本朝建国时的旧都；或者延续政权(帝国核心历代里有同一宗族的前朝)、
            // 复国之君(中兴/复国特质)迁往核心首都。其余为"迁都"
            static bool IsReturningCapital(Empire empire, City target, PersonView ruler)
            {
                if (target == empire.OriginalCapital) return true;
                if (RulerTraitSystem.HasActiveTrait(ruler, RulerTraitSystem.Restorer)) return true;
                EmpireCore core = EmpireCoreManager.Get(empire);
                long clan = empire.data?.empire_specific_clan ?? -1L;
                if (core?.empire_history_ids == null || clan <= 0) return false;
                foreach (long id in core.empire_history_ids)
                {
                    if (id == empire.id) continue;
                    Empire previous = ModClass.EMPIRE_MANAGER.get(id);
                    if (previous?.data != null && previous.data.empire_specific_clan == clan) return true;
                }
                return false;
            }
            static City CapitalToMoveTo(Kingdom kingdom)
            {
                Empire empire = kingdom?.GetEmpire();
                if (empire == null || !kingdom.IsEmpire()) return null;
                City core = EmpireCoreManager.Get(empire)?.GetCoreCapital();
                if (core != null && !core.isRekt() && core.kingdom == kingdom)
                    return core == kingdom.capital ? null : core;
                City original = empire.OriginalCapital;
                if (original == null || original.isRekt() || original.kingdom != kingdom || original == kingdom.capital)
                    return null;
                return original;
            }
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empire_move_back_to_capital",
                path_icon = "ui/icons/plots/plot_empire_move_back_to_capital",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 5,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                // 迁都：建国后优先迁往帝国核心的核心首都(历代定都之地)，本国没占着核心首都时迁回建国时的旧都
                Possible = ctx => RulesEmpire(ctx) && ctx.Realm.IsEmpire() &&
                                  CapitalToMoveTo(ctx.Realm) != null,
                Continue = ctx => RulesEmpire(ctx) && CapitalToMoveTo(ctx.Realm) != null,
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    Empire empire = kingdom?.GetEmpire();
                    City target = CapitalToMoveTo(kingdom);
                    if (empire == null || target == null) return false;
                    // 复国之君的特质、纪事署名按人(皇帝多半没有实体)
                    PersonView ruler = ctx.RulesRealm ? ctx.Person : default;
                    bool returning = IsReturningCapital(empire, target, ruler);
                    kingdom.setCapital(target);
                    // 迁都营建宫室、官署，征发民力：记工役，算大兴土木；还于旧都宫室尚在，减半(见 CorveeSystem)
                    CorveeSystem.Add(kingdom, returning ? CorveeSystem.CapitalMove * 0.5f : CorveeSystem.CapitalMove, true);
                    EventRecorder.Record(empire, string.Format(LM.Get(returning ? "empire_return_capital_history"
                        : "empire_move_capital_history"), empire.GetEmpireFullName(), target.GetCityName()), ruler);
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_petition_title",
                path_icon = "ui/icons/plots/plot_kingdom_petition_title",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = CanRunTributaryTitlePetition,
                Continue = CanRunTributaryTitlePetition,
                Execute = ctx =>
                {
                    if (!CanRunTributaryTitlePetition(ctx)) return false;
                    Kingdom kingdom = ctx.Realm;
                    Empire empire = kingdom.GetTakenAllianceEmpire();
                    KingdomTitle title = empire?.GetTributaryPetitionTitle(kingdom);
                    return empire?.GrantTributaryPetitionTitle(kingdom, title) == true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_start_join_taken_alliance",
                path_icon = "ui/icons/plots/plot_kingdom_start_join_taken_alliance",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 5,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (kingdom.IsInEmpire() && !JapanCourt.IsCourt(kingdom)) return false;
                    if (kingdom.HasTakenAlliance()) return false;
                    return FindTakenAllianceEmpireCandidate(kingdom, true) != null;
                },
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    Empire empire = FindTakenAllianceEmpireCandidate(kingdom, false);
                    if (empire == null)
                    {
                        return false;
                    }
                    kingdom.JoinTakenAlliance(empire);
                    if (kingdom.GetTakenAllianceEmpire() != empire) return false;
                    TranslateHelper.LogJoinTakenAlliance(kingdom, empire);
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_start_invite_to_faction",
                path_icon = "ui/icons/plots/plot_kingdom_start_invite_to_faction",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 5,
                progress_needed = 15f,
                min_renown_actor = InviteToFactionMinRenown,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && ctx.Realm.IsInEmpire() && ctx.Realm.GetEmpire() != null &&
                                  FindLocalFactionInfluenceTarget(ctx) != null,
                Continue = ctx => FindLocalFactionInfluenceTarget(ctx) != null,
                Execute = ctx =>
                {
                    Kingdom target = FindLocalFactionInfluenceTarget(ctx);
                    FixedFaction faction = FactionPeople.FactionOf(ctx.Person);
                    if (target == null || faction == null || !target.TryIncreaseFactionRatio(faction, 1)) return false;
                    ctx.Person.AddRenown(-InviteToFactionCost);
                    TranslateHelper.LogInviteIntoFaction(ctx.Realm, target, faction);
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "faction_leader_influence_local_kingdom",
                path_icon = "ui/icons/plots/plot_faction_leader_influence_local_kingdom",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                min_renown_actor = FactionLeaderLocalInfluenceCost,
                can_be_done_by_king = true,
                can_be_done_by_leader = true,
                check_target_kingdom = true
            }), new SchemeDef
            {
                // 派系首领(纯净地图下可以没有实体)
                Roles = SchemeRole.FactionLeader,
                Aims = ctx => FactionPeople.EmpireOf(ctx.Person)?.kingdoms_list.Where(target =>
                    CanFactionLeaderInfluenceLocalKingdom(ctx.Person, target)) ?? Enumerable.Empty<Kingdom>(),
                Possible = ctx => ctx.Aimed(k => CanFactionLeaderInfluenceLocalKingdom(ctx.Person, k),
                    () => FindFactionLeaderLocalInfluenceTarget(ctx.Person)) != null,
                Begin = ctx =>
                {
                    Kingdom target = ctx.Aimed(k => CanFactionLeaderInfluenceLocalKingdom(ctx.Person, k),
                        () => FindFactionLeaderLocalInfluenceTarget(ctx.Person));
                    if (target == null) return false;
                    ctx.Label = string.Format(LM.Get("scheme_label_faction_influence"), ctx.Person.Name, target.name);
                    return true;
                },
                Continue = ctx => CanFactionLeaderInfluenceLocalKingdom(ctx.Person, ctx.TargetKingdom),
                Execute = ctx =>
                {
                    Kingdom target = ctx.TargetKingdom;
                    FixedFaction faction = GetLeadingFaction(ctx.Person);
                    if (faction == null || !CanFactionLeaderInfluenceLocalKingdom(ctx.Person, target) ||
                        !target.TryIncreaseFactionRatio(faction, 1)) return false;
                    ctx.Person.AddRenown(-FactionLeaderLocalInfluenceCost);
                    TranslateHelper.LogFactionLeaderInfluenceLocalKingdom(ctx.Person, target, faction);
                    return true;
                }
            });
            // 城市主流文化不再随占比自动切换：占比超过阈值后，由城主（或没有单独领主时的国王）
            // 发起这条决议来正式把挑战文化定为城市主流文化。
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empirecraft_city_culture_shift",
                path_icon = "ui/icons/plots/plot_empirecraft_city_culture_shift",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_leader = true
            }), new SchemeDef
            {
                Possible = ctx => LeadsCity(ctx) && CultureService.FindCityCultureShiftCandidate(ctx.City, out _),
                Continue = ctx => LeadsCity(ctx) && CultureService.FindCityCultureShiftCandidate(ctx.City, out _),
                Execute = ctx =>
                {
                    City city = ctx.City;
                    if (!LeadsCity(ctx)) return false;
                    if (!CultureService.FindCityCultureShiftCandidate(city, out string candidate)) return false;
                    string previous = CultureService.GetMainCulture(city);
                    if (!CultureService.SetCityMainCulture(city, candidate)) return false;
                    TranslateHelper.LogCityCultureShift(city, previous, candidate);
                    return true;
                }
            });
            // 帝国内的法理文化转换由“文治”派系推动；独立国家没有帝国临时派系实例，
            // 因而由实际控制法理首都的国王自行发起同等条件的国家决议。
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empirecraft_independent_title_culture_conversion",
                path_icon = "ui/icons/plots/plot_empirecraft_independent_title_culture_conversion",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => FindIndependentTitleCultureConversion(ctx, out _, out _),
                Continue = ctx => FindIndependentTitleCultureConversion(ctx, out _, out _),
                Execute = ctx => FindIndependentTitleCultureConversion(ctx, out KingdomTitle title, out string candidate) &&
                                 CultureService.ConvertTitleCulture(title, candidate)
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empirecraft_restore_native_culture",
                path_icon = "ui/icons/plots/plot_empirecraft_restore_native_culture",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => FindCultureRestorationCity(ctx, out _, out _),
                Continue = ctx => FindCultureRestorationCity(ctx, out _, out _),
                Execute = ctx => FindCultureRestorationCity(ctx, out City city, out _) &&
                                 CultureService.RestoreCityCulture(city, ctx.Realm)
            });
            // 通路之约(见 RoadTreatySystem)：与有过友好时期的邻国议定修通两国之间的道路，造价各出一半
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empirecraft_road_treaty",
                path_icon = "ui/icons/plots/plot_empirecraft_road_treaty",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && RoadTreatySystem.Partner(ctx.Realm) != null,
                Continue = ctx => ctx.RulesRealm && RoadTreatySystem.Partner(ctx.Realm) != null,
                Execute = ctx => ctx.RulesRealm && RoadTreatySystem.Sign(ctx.Realm)
            });
            // 行政区（道/军/都护府，见 KingdomExtension.GetAdministrativeTitle）长官
            // 无法走"文治"派系的法理文化转化决议，但如果"文化同化"决议已经指定本行政区
            // 承担同化职责（cultural_assimilation_duty），长官可以自行发起这条决议。
            // 任务目标文化在皇帝发布时固定；每座城市每年最多推进一次，达到人口优势
            // 门槛后停止行政推动并进入自然巩固，最终由城市主流文化 Plot 正式承认。
            // 原本这里专指都护府（culture_explicit 判定），现已合并为通用的
            // "同化职责"逻辑，覆盖所有行政区类型，见 CultureService.
            // FindCulturalAssimilationDutyCandidate/ApplyCulturalAssimilationDuty。
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empirecraft_cultural_assimilation_duty",
                path_icon = "ui/icons/plots/plot_empirecraft_cultural_assimilation_duty",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_leader = true
            }), new SchemeDef
            {
                Possible = ctx => CanRunAssimilationDuty(ctx, out _),
                Continue = ctx => CanRunAssimilationDuty(ctx, out _),
                Execute = ctx =>
                {
                    if (!CanRunAssimilationDuty(ctx, out string candidate)) return false;
                    City city = ctx.City;
                    if (!CultureService.ApplyCulturalAssimilationDuty(city, candidate)) return false;
                    ctx.Person.AddRenown(-CultureService.CulturalAssimilationDutyInfluenceCost);
                    TranslateHelper.LogCulturalAssimilationDuty(city, candidate, CultureService.CulturalAssimilationDutyInfluenceCost);
                    return true;
                }
            });
            // 政体归化：政体类型（游牧/华夏等）目前只在建国时由开国者的文化决定一次，
            // 不会随着"文化同化"决议自动更新——那条决议只推高城市文化占比。
            // 这里补上后续的手动转变路径：当一个帝国成员国的王城和至少 2/3 的城市
            // 主流文化都已经变成帝国官方文化后，该国国王可以发起这条决议，
            // 正式把国家政体（以及 realm_culture）转变为帝国官方文化对应的政体。
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empirecraft_kingdom_regime_conversion",
                path_icon = "ui/icons/plots/plot_empirecraft_kingdom_regime_conversion",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && CultureService.FindRegimeConversionCandidate(ctx.Realm, out _, out _),
                Continue = ctx => ctx.RulesRealm && CultureService.FindRegimeConversionCandidate(ctx.Realm, out _, out _),
                Execute = ctx => ctx.RulesRealm &&
                                 CultureService.FindRegimeConversionCandidate(ctx.Realm, out string culture, out RegimeType regimeType) &&
                                 CultureService.ConvertKingdomRegime(ctx.Realm, culture, regimeType)
            });
            // 易俗改制(如北魏孝文帝改革)：君主改从治下多数百姓之俗，王族改姓，政体随之更易(见 CultureReformSystem)
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = CultureReformSystem.Plot,
                path_icon = "ui/icons/plots/plot_" + CultureReformSystem.Plot,
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 30f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && CultureReformSystem.FindCandidate(ctx.Realm, out _, out _),
                Continue = ctx => ctx.RulesRealm && CultureReformSystem.FindCandidate(ctx.Realm, out _, out _),
                // 王族改姓看君主本人的宗族出身
                Execute = ctx => ByRuler(ctx, CultureReformSystem.Enact)
            });
            // 改建城池：文化变了，城市照旧按原风格建；君主下令出钱，各城才按现文化风格逐年拆旧建新(见 CityStyleSystem)
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = CityStyleSystem.Plot,
                path_icon = "ui/icons/plots/plot_" + CityStyleSystem.Plot,
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 30f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && CityStyleSystem.CanRebuild(ctx.Realm),
                Continue = ctx => ctx.RulesRealm && CityStyleSystem.CanRebuild(ctx.Realm),
                Execute = ctx => ByRuler(ctx, CityStyleSystem.Enact)
            });
            // 开发边地(秦戍五岭、汉魏屯田)：国君对一片本国前沿的雨林、大泽下诏，每年出钱，这一片开发加快(见 WildernessDevelopmentSystem)；
            // AI 在国库宽裕、前沿的城人多地少、科技够时下诏，玩家可从原版谋划强行发起(只看有没有够格的前沿、国库够不够一年)
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = WildernessDevelopmentSystem.Plot,
                path_icon = "ui/icons/plots/plot_" + WildernessDevelopmentSystem.Plot,
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 20f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && WildernessDevelopmentSystem.WantsDecree(ctx.Realm),
                Forcible = ctx => ctx.RulesRealm && WildernessDevelopmentSystem.CanDecree(ctx.Realm),
                Continue = ctx => ctx.RulesRealm && WildernessDevelopmentSystem.CanDecree(ctx.Realm),
                Execute = ctx => ByRuler(ctx, WildernessDevelopmentSystem.Decree)
            });
            // 成员向中央求援、驰援邻近成员、发兵勤王(member_request_aid / member_aid_neighbour / member_aid_center)：
            // 定义连同条件结果都在 MemberWarAid.cs(上下文版)
            // 就地征粮：战时统帅的决议(见 LogisticsSystem)，由后勤月结在缺粮或大军深入敌境时发起；统帅按记下的编号认
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = LogisticsSystem.ForagePlot,
                path_icon = "ui/icons/plots/plot_" + LogisticsSystem.ForagePlot,
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                progress_needed = 10f,
                can_be_done_by_king = true,
                can_be_done_by_leader = true,
                can_be_done_by_clan_member = true
            }), new SchemeDef
            {
                Possible = ctx => LogisticsSystem.CanForage(ctx.Person, ctx.Realm, needy: true),
                Forcible = ctx => LogisticsSystem.CanForage(ctx.Person, ctx.Realm, needy: false),
                Continue = ctx => LogisticsSystem.CanForage(ctx.Person, ctx.Realm, needy: false),
                Execute = ctx => LogisticsSystem.Forage(ctx.Person, ctx.Realm)
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_expose_crime",
                path_icon = "ui/icons/plots/plot_kingdom_expose_crime",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 5,
                money_cost = 5,
                min_renown_actor = 200,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                // 世界法则「律法」关着不举发(2026-12-08 用户：世界法则不生效)
                Possible = ctx => EmpireLawSystem.Enabled && FindCrimeExposureTarget(ctx) != null,
                Continue = ctx => EmpireLawSystem.Enabled && FindCrimeExposureTarget(ctx) != null,
                Execute = ExposeCrime
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_start_religion_war",
                path_icon = "ui/icons/plots/plot_kingdom_start_religion_war",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 5,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    Regime regime = kingdom.GetRegime();
                    if (regime == null) return false;
                    if (kingdom.GetKingdomType() != KingdomType.Feudalism_papal_state) return false;
                    if (regime.religion_point<1000) return false;
                    if (kingdom.hasEnemies()) return false;
                    var warsList2 = KingdomExtension.GetWarsCached(kingdom, false);
                    for (int wi = 0; wi < warsList2.Count; wi++)
                    {
                        if (warsList2[wi].GetEmpireWarType() == EmpireWarType.神圣) return false;
                    }
                    if (regime.type != RegimeType.Feudalism || regime.GetReligionLevel() != ReligionLevel.High)
                        return false;
                    if (kingdom.hasReligion() && PapacySystem.HolyCity(kingdom.religion) == kingdom.capital &&
                        (!ReligionSphere.IsBranch(kingdom.religion) || PapacySystem.HoldsHolySite(kingdom.religion)))
                    {
                        Religion religion = kingdom.religion;

                        // 圣战对象要与本国(或本国所在帝国)接壤：以前只要与任一同教国家接壤就行，会隔着半张地图开战
                        if (World.world.kingdoms.ToList().Any(k =>
                                !religion.kingdoms.Contains(k) && HolyWarNeighbour(kingdom, k))) return true;
                    }
                    return false;
                },
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    Regime regime = kingdom.GetRegime();
                    if (regime == null) return false;
                    if (regime.type != RegimeType.Feudalism || regime.GetReligionLevel() != ReligionLevel.High)
                        return false;
                    if (kingdom.hasReligion() && PapacySystem.HolyCity(kingdom.religion) == kingdom.capital &&
                        (!ReligionSphere.IsBranch(kingdom.religion) || PapacySystem.HoldsHolySite(kingdom.religion)))
                    {
                        Religion religion = kingdom.religion;

                        var target = World.world.kingdoms.ToList().Find(k =>
                            !religion.kingdoms.Contains(k) && HolyWarNeighbour(kingdom, k));
                        if (target == null) return false;
                        // 先集结再开战(见 WarMuster)
                        string faith = religion.name;
                        if (!WarMuster.Declare(kingdom, target, EmpireWarType.神圣, announce: false, gate: WarMuster.Gate.Law, deter: false,
                                after: war => war.SetEmpireWarType(EmpireWarType.神圣, pre: faith))) return false;
                        regime.religion_point -= 1000;
                        return true;
                    }
                    return false;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "new_empire_royal",
                path_icon = "ui/icons/plots/plot_new_empire_royal",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 5,
                money_cost = 30,
                progress_needed = 60f
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (!kingdom.IsInEmpire()) return false;
                    // 有没有宗族按人认(没有实体的看族谱身份)
                    if (!(ctx.Body != null ? ctx.Body.HasSpecificClan() : ctx.Person.Identity?._specificClan != null)) return false;
                    if (!kingdom.IsEmpire()) return false;
                    if (kingdom.hasEnemies()) return false;
                    if (ConstitutionalSuccessionSystem.ThroneBound(kingdom.GetEmpire())) return false;
                    if (!kingdom.GetEmpire().IsRoyalBeenChanged()) return false;
                    if (Date.getYearsSince(kingdom.GetEmpire().data.original_royal_been_changed_timestamp)<=5) return false;
                    return true;
                },
                Execute = NewEmpireRoyal
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "emperor_year_name",
                path_icon = "ui/icons/plots/plot_emperor_year_name",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (!kingdom.IsEmpire()) return false;
                    if (!kingdom.IsInEmpire()) return false;
                    if (!kingdom.GetEmpire().IsAllowToMakeYearName()) return false;
                    // 已有年号的：距上次定年号满五年才能再改(见 Empire.CanChangeYearName)
                    if (!kingdom.GetEmpire().CanChangeYearName()) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    // 经原版谋划窗口、谕令探针走桥直接调的：发起人已不是君主就不办
                    if (!ctx.RulesRealm) return false;
                    Empire empire = ctx.Realm.GetEmpire();
                    if (empire == null) return false;

                    if (!empire.CanChangeYearName()) return false;
                    // 改元的日志署今上的名(按人记，皇帝没有实体也不用落成)
                    empire.ChangeYearName();
                    TranslateHelper.LogEmperorNewYearName(ctx.Person, empire);
                    EmpireLawSystem.OnEraNameChanged(empire); // 改元大赦
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_allow_army",
                path_icon = "ui/icons/plots/plot_kingdom_allow_army",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (kingdom.IsCountingSelfPlot()) return false;
                    if (kingdom.IsEmpire()) return false;
                    if (!kingdom.IsInEmpire()) return false;
                    Empire empire = kingdom.GetEmpire();
                    Regime regime = kingdom.GetRegime();
                    if (empire.Legitimacy > 60) return false;
                    if (regime == null) return false;
                    if (regime.IsAllowArmy()) return false;
                    if (!HegemonCourt.Estranged(kingdom, empire)) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    Regime regime = kingdom?.GetRegime();
                    if (regime == null) return false;
                    kingdom.FinishedSelfPlot(HegemonCourt.StepYears(kingdom.GetEmpire()));
                    regime.SetAllowArmy(true);
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_allow_diplomacy",
                path_icon = "ui/icons/plots/plot_kingdom_allow_diplomacy",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (kingdom.IsCountingSelfPlot()) return false;
                    if (kingdom.IsEmpire()) return false;
                    if (!kingdom.IsInEmpire()) return false;
                    Empire empire = kingdom.GetEmpire();
                    Regime regime = kingdom.GetRegime();
                    if (empire.Legitimacy > 60) return false;
                    if (regime == null) return false;
                    if (!regime.IsAllowArmy()) return false;
                    if (regime.IsAllowDiplomacy()) return false;
                    // 律令制看去掉名分的向背，边镇早些(见 HegemonCourt.Estranged；用户 2026-10-21 选"华夏有真乱世")
                    if (!HegemonCourt.Estranged(kingdom, empire)) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    Regime regime = kingdom?.GetRegime();
                    if (regime == null) return false;
                    kingdom.FinishedSelfPlot(HegemonCourt.StepYears(kingdom.GetEmpire()));
                    regime.SetAllowDiplomacy(true);
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_allow_succession",
                path_icon = "ui/icons/plots/plot_kingdom_allow_succession",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (kingdom.IsEmpire()) return false;
                    if (kingdom.IsCountingSelfPlot()) return false;
                    if (!kingdom.IsInEmpire()) return false;
                    Empire empire = kingdom.GetEmpire();
                    Regime regime = kingdom.GetRegime();
                    if (regime == null) return false;
                    if (!regime.IsAllowArmy()) return false;
                    if (!regime.IsAllowDiplomacy()) return false;
                    if (regime.GetLeaderSelectMethod() == LeaderSelectMethod.Succession) return false;
                    if (!HegemonCourt.Estranged(kingdom, empire)) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    Regime regime = kingdom?.GetRegime();
                    if (regime == null) return false;
                    kingdom.FinishedSelfPlot(HegemonCourt.StepYears(kingdom.GetEmpire()));
                    regime.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_allow_self_army",
                path_icon = "ui/icons/plots/plot_kingdom_allow_self_army",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (kingdom.IsEmpire()) return false;
                    if (kingdom.IsCountingSelfPlot()) return false;
                    if (!kingdom.IsInEmpire()) return false;
                    Empire empire = kingdom.GetEmpire();
                    Regime regime = kingdom.GetRegime();
                    if (regime == null) return false;
                    if (!regime.IsAllowArmy()) return false;
                    if (!regime.IsAllowDiplomacy()) return false;
                    if (regime.GetLeaderSelectMethod() != LeaderSelectMethod.Succession) return false;
                    if (!regime.IsAllowSupportCenterArmy()) return false;
                    if (!HegemonCourt.Estranged(kingdom, empire)) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    Regime regime = kingdom?.GetRegime();
                    if (regime == null) return false;
                    kingdom.FinishedSelfPlot(HegemonCourt.StepYears(kingdom.GetEmpire()));
                    regime.SetAllowSupportCenterArmy(false);
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_allow_independent",
                path_icon = "ui/icons/plots/plot_kingdom_allow_independent",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (kingdom.IsEmpire()) return false;
                    if (kingdom.IsCountingSelfPlot()) return false;
                    if (!kingdom.IsInEmpire()) return false;
                    Empire empire = kingdom.GetEmpire();
                    Regime regime = kingdom.GetRegime();
                    // 正统门槛 40；汗国连吃败仗时抬高(兵败离心，见 NomadCycleSystem.SecessionGate)
                    if (empire.Legitimacy > NomadCycleSystem.SecessionGate(kingdom) || !RebellionSystem.CanAttempt(kingdom) ||
                        !CityStabilitySystem.CanRise(kingdom.capital)) return false;
                    // 外藩有姻亲、或八旗战力尚在，不自立(见 BannerSystem.Frontier)
                    if (BannerSystem.LeagueRestrains(kingdom)) return false;
                    if (regime == null) return false;
                    // 哪些政体、哪类成员能拥兵自立读政体配置(members_can_secede 等，见 Scripts/Regimes/Configs/README.md)：
                    // 封建、阿拉伯的成员；律令制的藩镇(世袭节度使、都护)；游牧的兀鲁思(大汗弱时自立为汗国，各有自己的军队，
                    // 不受"支援中央军"所限，见 EnfeoffmentHelper.UlusPartition)
                    Regime template = RegimeManager.GetTemplate(regime.type);
                    if (template?.members_can_secede != true) return false;
                    if (template.secede_member_types?.Count > 0 &&
                        !template.secede_member_types.Contains(kingdom.GetKingdomType())) return false;
                    if (!regime.IsAllowDiplomacy()) return false;
                    if (!regime.IsAllowArmy()) return false;
                    if (regime.GetLeaderSelectMethod() != LeaderSelectMethod.Succession) return false;
                    if (regime.IsAllowSupportCenterArmy() && !template.secede_ignores_central_army) return false;
                    // 向背：去掉同帝国、受封两项名分好感，正统按离自立门槛远近算，明显离心才自立(见 RebellionSystem.SecessionAllegiance)；
                    // 以前看整个好感，名分两项 +200 压着，正统掉到个位数也自立不了
                    if (RebellionSystem.SecessionAllegiance(kingdom, empire) >= RebellionSystem.SecessionThresholdFor(kingdom, empire)) return false;
                    return true;
                },
                Continue = ctx => ctx.RulesRealm &&
                    ctx.Realm.GetEmpire() is Empire current && current.Legitimacy <= NomadCycleSystem.SecessionGate(ctx.Realm) &&
                    RebellionSystem.CanAttempt(ctx.Realm) && CityStabilitySystem.CanRise(ctx.Realm.capital),
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    Empire empire = kingdom?.GetEmpire();
                    if (empire == null || empire.isRekt() || empire.Legitimacy > NomadCycleSystem.SecessionGate(kingdom) ||
                        !RebellionSystem.CanAttempt(kingdom) || !CityStabilitySystem.CanRise(kingdom.capital)) return false;
                    // 退出帝国、与中央开战(与汗位更替之乱共用，见 NomadCycleSystem.DeclareIndependence)
                    return NomadCycleSystem.DeclareIndependence(kingdom, empire, "rebellion_reason_secession");
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empire_take_back_title",
                path_icon = "ui/icons/plots/plot_empire_take_back_title",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.Realm?.IsEmpire() == true && ctx.Realm.GetEmpire() is Empire empire &&
                                  FindTitleReclamationTarget(empire) != null,
                Continue = ctx => ctx.RulesRealm && ctx.Realm.IsEmpire() &&
                                  FindTitleReclamationTarget(ctx.Realm.GetEmpire()) != null,
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (kingdom?.IsEmpire() != true) return false;
                    var empire = kingdom.GetEmpire();
                    if (empire==null) return false;
                    var k = FindTitleReclamationTarget(empire);
                    if (k == null) return false;
                    var crime = k.GetMainCrime().ToString();
                    // 头衔按人(见 TitleHolders)：诸侯没有实体也收得回
                    PersonView formerLord = k.RulerPerson();
                    if (!formerLord.Exists) return false;
                    var kingdomTitles = TitleHolders.Titles(formerLord).Select(t => ModClass.KINGDOM_TITLE_MANAGER.get(t)).ToList()
                        .FindAll(kt => kt != null && !kt.isRekt() && TitleHolders.Owns(formerLord, kt));
                    if (kingdomTitles == null || kingdomTitles.Count == 0) return false;
                    string titleText = string.Join(",", kingdomTitles.Select(kt=>kt.name));
                    if (empire.ReclaimTitles(k, kingdomTitles) <= 0) return false;
                    // 日志要诸侯本人的实体(没有实体的这时落成、记完并回)
                    Actor formerHolder = KingdomRulerSummon.Take(k, null, out bool freshHolder);
                    if (formerHolder != null)
                    {
                        try { TranslateHelper.LogEmpireTakeBackTitle(formerHolder, titleText, crime); }
                        finally { KingdomRulerSummon.Release(formerHolder, freshHolder); }
                    }
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "emperor_posthumous_name",
                path_icon = "ui/icons/plots/plot_emperor_posthumous_name",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (!kingdom.IsEmpire()) return false;
                    if (!kingdom.IsInEmpire()) return false;
                    if (!kingdom.GetEmpire().IsNeedToSetPosthumous()) return false;
                    return true;
                },
                Continue = ctx =>
                {
                    if (!ctx.RulesRealm) return false;
                    Kingdom kingdom = ctx.Realm;
                    if (!kingdom.isAlive()) return false;
                    if (!kingdom.IsEmpire()) return false;
                    if (!kingdom.IsInEmpire()) return false;
                    if (!kingdom.GetEmpire().HasEmperorPerson()) return false;
                    // 剧情进行中改制为共和或现代政体：不再追封
                    if (!kingdom.GetEmpire().AllowsPosthumousNames()) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    // 谥法：按先帝生平定庙号谥号(见 Empire.ConferPosthumousNames、PosthumousNameGenerator)，定谥的今上署名；
                    // 经原版谋划窗口、谕令探针走桥直接调的：发起人已不是君主就不办
                    if (!ctx.RulesRealm) return false;
                    Empire empire = ctx.Realm.GetEmpire();
                    if (empire == null) return false;
                    return ByRuler(ctx, king =>
                    {
                        empire.ConferPosthumousNames(king, announceAll: true);
                        return true;
                    });
                }
            });
            // 增广尊谥(皇帝个人的决议)：本朝此后有庙号的先帝都得明式长谥，并为已有庙号的列祖列宗追加尊谥
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "emperor_extend_posthumous",
                path_icon = "ui/icons/plots/plot_emperor_extend_posthumous",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 30f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                // 看皇帝本人的资质、年岁(见 PosthumousNameGenerator.CanDecide)
                Possible = ctx => ctx.RulesRealm && PosthumousNameGenerator.CanExtend(ctx.Realm),
                Continue = ctx => ctx.RulesRealm && PosthumousNameGenerator.CanExtend(ctx.Realm),
                Execute = ctx => ByRuler(ctx, king => PosthumousNameGenerator.Extend(ctx.Realm?.GetEmpire(), king))
            });
            // 谥法从简(皇帝个人的决议)：此后先帝只用简谥；与增广尊谥二选一，一个帝国只定一次
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "emperor_simplify_posthumous",
                path_icon = "ui/icons/plots/plot_emperor_simplify_posthumous",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 30f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && PosthumousNameGenerator.CanSimplify(ctx.Realm),
                Continue = ctx => ctx.RulesRealm && PosthumousNameGenerator.CanSimplify(ctx.Realm),
                Execute = ctx => ByRuler(ctx, king => PosthumousNameGenerator.Simplify(ctx.Realm?.GetEmpire(), king))
            });
            // 为先帝改谥(皇帝个人的决议)：谥号与一生功过颠倒的，平反改谥，或追夺庙号(见 PosthumousCourt.Revise)
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "emperor_revise_posthumous",
                path_icon = "ui/icons/plots/plot_emperor_revise_posthumous",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 30f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && PosthumousCourt.CanRevise(ctx.Realm),
                Continue = ctx => ctx.RulesRealm && PosthumousCourt.CanRevise(ctx.Realm),
                Execute = ctx => ByRuler(ctx, king => PosthumousCourt.Revise(ctx.Realm?.GetEmpire(), king))
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "king_acquire_title",
                path_icon = "ui/icons/plots/plot_king_acquire_title",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true,
                check_target_kingdom = true
            }), new SchemeDef
            {
                Aims = ctx => RulerOf(ctx) is { Exists: true } claimant
                    ? TitleHolders.Acquirable(claimant).Where(title => !title.isRekt()).Select(title => (title, holder: title.FindRealmTitleHolder()))
                        .Where(item => ctx.Realm.CanDeclareDeJureTitleWar(item.holder, item.title)).Select(item => item.holder)
                    : Enumerable.Empty<Kingdom>(),
                // 头衔记在君主本人身上
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    PersonView king = RulerOf(ctx);
                    if (!king.Exists) return false;
                    if (!TitleHolders.CanAcquire(king)) return false;
                    var warsList3 = kingdom.GetWarsCached(false);
                    if (warsList3.Count > 0) return false;
                    if (!kingdom.CanPursueDeJureTitle()) return false;
                    if (kingdom.IsEmpire()) return false;
                    return true;
                },
                // 挑头一个能开法理之战、关系又不好的头衔持有国
                Begin = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    PersonView king = RulerOf(ctx);
                    if (!king.Exists) return false;
                    foreach (KingdomTitle title in TitleHolders.Acquirable(king))
                    {
                        if (title.isRekt()) continue;
                        Kingdom targetKingdom = title.FindRealmTitleHolder();
                        if (!kingdom.CanDeclareDeJureTitleWar(targetKingdom, title)) continue;
                        // 点了对象的只认那一国，关系好坏由点的人自己掂量
                        if (ctx.TargetKingdom != null ? targetKingdom != ctx.TargetKingdom
                                : kingdom.isOpinionTowardsKingdomGood(targetKingdom)) continue;
                        ctx.TargetKingdom = targetKingdom;
                        ctx.Label = string.Format(LM.Get("scheme_label_claim_title"), kingdom.name, targetKingdom.name, title.name);
                        return true;
                    }
                    return false;
                },
                Continue = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (kingdom == null || kingdom.HasTakenAlliance()) return false;
                    var targetKingdom = ctx.TargetKingdom;
                    if (targetKingdom == null || targetKingdom.isRekt()) return false;
                    if (!targetKingdom.HasRulerPerson()) return false;
                    return RulerOf(ctx) is { Exists: true } king && TitleHolders.Acquirable(king).Any(title =>
                        kingdom.CanDeclareDeJureTitleWar(targetKingdom, title));
                },
                Execute = ctx =>
                {
                    var kingdom = ctx.Realm;
                    if (kingdom == null || kingdom.HasTakenAlliance()) return false;
                    PersonView king = RulerOf(ctx);
                    if (!king.Exists) return false;
                    var targetKingdom = ctx.TargetKingdom;
                    List<KingdomTitle> titles = TitleHolders.Acquirable(king);
                    var finalTitle = titles.FirstOrDefault(title => !title.isRekt() &&
                        kingdom.CanDeclareDeJureTitleWar(targetKingdom, title));
                    if (finalTitle == null || CorpsSystem.CannotFundWar(kingdom)) return false;
                    War war = World.world.diplomacy.startWar(kingdom, targetKingdom, WarTypeLibrary.normal);
                    if (war == null) return false;
                    war.SetEmpireWarType(EmpireWarType.索取法理, nanoObject:finalTitle);
                    TranslateHelper.LogKingdomAcquireTitle(kingdom, targetKingdom, finalTitle);
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_destroy_title",
                path_icon = "ui/icons/plots/plot_kingdom_destroy_title",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    PersonView king = RulerOf(ctx);
                    if (!king.Exists) return false;
                    if (kingdom.IsDeJureTitleAcquisitionBlocked()) return false;
                    if (ModClass.KINGDOM_TITLE_FREEZE) return false;
                    if (!kingdom.HasMainTitle()) return false;
                    if (!TitleHolders.Destroyable(king).Any()) return false;
                    return true;
                },
                Continue = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (kingdom == null || !kingdom.isAlive()) return false;
                    if (!kingdom.HasMainTitle()) return false;
                    // 谋划半途开了冻结法理
                    if (ModClass.KINGDOM_TITLE_FREEZE) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    PersonView king = RulerOf(ctx);
                    if (!king.Exists) return false;
                    List<KingdomTitle> titles = TitleHolders.Destroyable(king);
                    foreach(KingdomTitle title in titles)
                    {

                        ModClass.KINGDOM_TITLE_MANAGER.dissolveTitle(title);
                        TitleHolders.Drop(king, title);
                        if (kingdom.GetMainTitle()==title)
                        {
                            kingdom.RemoveMainTitle();
                        }
                        TranslateHelper.LogDestroyTitle(kingdom, title);
                    }
                    if (kingdom.HasMainTitle())
                    {
                        KingdomTitle title = kingdom.GetMainTitle();
                        foreach(City city in kingdom.cities.ToList())
                        {
                            if (city.GetTitle()!=kingdom.GetMainTitle())
                            {
                                if (!KingdomTitleManager.HasRoomFor(title)) break;
                                title.addCity(city);
                                TranslateHelper.LogCityAddToTitle(city, title);
                            }
                        }
                    }else
                    {
                        KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.newKingdomTitle(kingdom.capital);
                        if (title == null) return false;
                        kingdom.SetMainTitle(title);
                        foreach (City city in kingdom.cities.ToList())
                        {
                            if (city!=kingdom.capital)
                            {
                                if (!KingdomTitleManager.HasRoomFor(title)) break;
                                title.addCity(city);
                                TranslateHelper.LogCityAddToTitle(city, title);
                            }
                        }
                    }
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "emperor_reorganize_administration",
                path_icon = "ui/icons/plots/plot_empire_take_back_title",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx => ctx.RulesRealm && AdministrationReorganizationSystem.ShouldPropose(ctx.Realm),
                Forcible = ctx => ctx.RulesRealm && AdministrationReorganizationSystem.CanPropose(ctx.Realm),
                Continue = ctx => ctx.RulesRealm && AdministrationReorganizationSystem.CanPropose(ctx.Realm),
                Execute = ctx => ByRuler(ctx, AdministrationReorganizationSystem.Begin)
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_get_title",
                path_icon = "ui/icons/plots/plot_kingdom_get_title",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = CanRunKingdomGetTitlePlot,
                Continue = CanContinueKingdomGetTitlePlot,
                Execute = ctx =>
                {
                    if (!CanContinueKingdomGetTitlePlot(ctx)) return false;
                    Kingdom kingdom = ctx.Realm;
                    List<KingdomTitle> titles = TitleHolders.Take(RulerOf(ctx));
                    foreach(KingdomTitle title in titles)
                    {
                        if (!title.isRekt())
                        {
                            TranslateHelper.LogKingTakeTitle(kingdom, title);
                        }
                    }
                    kingdom.ReconcileMainTitle(titles);
                    kingdom.GetEmpire()?.SynchronizeLandedLegalTitles(kingdom);
                    return titles.Count > 0;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_change_capital_title",
                path_icon = "ui/icons/plots/plot_kingdom_change_capital_title",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (kingdom.IsEmpire()) return false;
                    if (!kingdom.HasMainTitle()) return false;
                    if (kingdom.GetMainTitle()==null) return false;
                    if (kingdom.GetMainTitle().title_capital==null) return false;
                    if (kingdom.capital == null) return false;
                    if (kingdom.GetMainTitle().title_capital==kingdom.capital) return false;
                    if (!kingdom.cities.Contains(kingdom.GetMainTitle().title_capital)) return false;
                    // 还于旧都后的首都锚定：不再迁回封号首府
                    if (EmpireCraft.Scripts.GeneralSystems.CoreCapitalRestorationSystem.IsAnchored(kingdom)) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (kingdom?.GetMainTitle()?.title_capital == null) return false;
                    if (EmpireCraft.Scripts.GeneralSystems.CoreCapitalRestorationSystem.IsAnchored(kingdom)) return true;
                    kingdom.setCapital(kingdom.GetMainTitle().title_capital);
                    // 迁都封号首府：记工役，算大兴土木(见 CorveeSystem)
                    CorveeSystem.Add(kingdom, CorveeSystem.CapitalMove, true);
                    TranslateHelper.LogKingdomChangeCapitalToTitle(kingdom, kingdom.GetMainTitle());
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_join_empire",
                path_icon = "ui/icons/plots/plot_kingdom_join_empire",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (kingdom == null) return false;
                    if (!ctx.RulesRealm) return false;
                    if (kingdom.IsEmpire()) return false;
                    if (kingdom.IsInEmpire()) return false;
                    if (!kingdom.GetEmpiresCanBeJoined().Any()) return false;
                    return true;
                },
                Continue = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (kingdom == null) return false;
                    if (kingdom.IsInEmpire()) return false;
                    if (!kingdom.GetEmpiresCanBeJoined().Any()) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm || kingdom.IsInEmpire() || !RealmDiplomacySystem.CanChooseOverlord(kingdom)) return false;
                    Empire destination = kingdom.GetEmpiresCanBeJoined().FirstOrDefault();
                    if (destination == null) return false;
                    destination.join(kingdom);
                    if (kingdom.GetEmpire() != destination) return false;
                    var warsList5 = KingdomExtension.GetWarsCached(kingdom, false);
                    for (int wi = 0; wi < warsList5.Count; wi++)
                    {
                        warsList5[wi].lostWar(kingdom);
                    }
                    TranslateHelper.LogKingdomJoinEmpire(kingdom, kingdom.GetEmpire());
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_create_title",
                path_icon = "ui/icons/plots/plot_kingdom_create_title",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (kingdom.capital==null) return false;
                    if (kingdom.HasTakenAlliance()) return false;
                    if (kingdom.IsDeJureTitleAcquisitionBlocked()) return false;
                    if (kingdom.capital.hasTitle()) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    // 新头衔记在君主本人名下(按人，没有实体也记，见 TitleHolders)
                    PersonView king = RulerOf(ctx);
                    if (!king.Exists || kingdom.HasTakenAlliance()) return false;
                    KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.newKingdomTitle(kingdom.capital);
                    if (title == null) return false;
                    TranslateHelper.LogCreateTitle(kingdom, title);
                    TitleHolders.Grant(king, title);
                    KingdomTitleManager.AddUntitledCities(title, kingdom);
                    return true;
                }
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "kingdom_add_city_into_title",
                path_icon = "ui/icons/plots/plot_kingdom_add_city_into_title",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 15f,
                can_be_done_by_king = true
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (!ctx.RulesRealm) return false;
                    if (kingdom.capital==null) return false;
                    if (!kingdom.HasMainTitle()) return false;
                    if (kingdom.cities.All(c=>c.hasTitle())) return false;
                    if (!KingdomTitleManager.HasRoomFor(kingdom.GetMainTitle())) return false;
                    return true;
                },
                Execute = ctx =>
                {
                    var mainTitle = ctx.Realm?.GetMainTitle();
                    if (mainTitle == null) return false;
                    KingdomTitleManager.AddUntitledCities(mainTitle, ctx.Realm);
                    return true;
                }
            });
            // 权臣四谋(太后立子、篡位、求封国公、受九锡)：上下文版，权臣按人认、可以没有实体(纯净地图下多半没有)。
            // 条件按人物视图判(Empire 的 PersonView 版)；办成那一刻才落成并迁到京城(见 MinisterAct)，没办成并回人口。
            // 由王国 AI 每月点名发起(EmpireCraftKingdomBehCheckPlots.CheckPowerfulMinisterPlot)，也进天平名单(SchemeRole.Minister)
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empress_dowager_install_son",
                path_icon = "ui/icons/plots/plot_empress_dowager_install_son",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 30f,
                can_be_done_by_leader = true,
                can_be_done_by_king = true,
                can_be_done_by_clan_member = true,
                requires_diplomacy = true
            }), new SchemeDef
            {
                Roles = SchemeRole.Minister,
                Possible = ctx => ctx.Empire?.CanEmpressDowagerInstallSon(ctx.Person) == true,
                Continue = ctx => ctx.Empire?.CanEmpressDowagerInstallSon(ctx.Person) == true,
                Execute = ctx => MinisterAct(ctx, (empire, body) => empire.CompleteEmpressDowagerInstallSon(body))
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "minister_acquire_empire",
                path_icon = "ui/icons/plots/plot_minister_acquire_empire",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                money_cost = 30,
                progress_needed = 30f,
                can_be_done_by_leader = true,
                can_be_done_by_king = true,
                can_be_done_by_clan_member = true,
                requires_diplomacy = true
            }), new SchemeDef
            {
                Roles = SchemeRole.Minister,
                Possible = ctx => ctx.Empire?.CanPowerfulMinisterUsurp(ctx.Person) == true,
                Continue = ctx => ctx.Empire?.CanPowerfulMinisterUsurp(ctx.Person) == true,
                Execute = ctx => MinisterAct(ctx, (empire, body) => empire.CompletePowerfulMinisterUsurpation(body))
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "minister_acquire_title",
                path_icon = "ui/icons/plots/plot_minister_acquire_title",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 30f,
                can_be_done_by_leader = true,
                can_be_done_by_king = true,
                can_be_done_by_clan_member = true,
                requires_diplomacy = true
            }), new SchemeDef
            {
                Roles = SchemeRole.Minister,
                Possible = ctx => ctx.Empire?.CanPowerfulMinisterSeekDukedom(ctx.Person) == true,
                Continue = ctx => ctx.Empire?.CanPowerfulMinisterSeekDukedom(ctx.Person) == true,
                Execute = ctx => MinisterAct(ctx, (empire, body) => empire.TryGrantPowerfulMinisterDukedom(body))
            });
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "minister_receive_nine_bestowments",
                path_icon = "ui/icons/plots/plot_minister_receive_nine_bestowments",
                group_id = "empirecraft_diplomacy",
                is_basic_plot = true,
                min_level = 1,
                progress_needed = 30f,
                can_be_done_by_leader = true,
                can_be_done_by_king = true,
                can_be_done_by_clan_member = true,
                requires_diplomacy = true
            }), new SchemeDef
            {
                Roles = SchemeRole.Minister,
                Possible = ctx => ctx.Empire?.CanPowerfulMinisterReceiveNineBestowments(ctx.Person) == true,
                Continue = ctx => ctx.Empire?.CanPowerfulMinisterReceiveNineBestowments(ctx.Person) == true,
                Execute = ctx => MinisterAct(ctx, (empire, body) => empire.GrantPowerfulMinisterNineBestowments(body))
            });
            AssetManager.plots_library.list.RemoveAll(a => a.id == "rebellion");
            AssetManager.plots_library.basic_plots.RemoveAll(a=>a.id=="rebellion");
            // 字典里的旧条目也要拿掉，否则 add 会在日志里报一条"duplicate asset"错误
            AssetManager.plots_library.dict.Remove("rebellion");
            // 谋叛(城市起事)：城主、族人、官员发起(纯净地图下的数据官员没有实体)；起事那一刻要本人的实体(原版 makeOwnKingdom 立他为君)，
            // 没有实体的这时落成，没起成并回人口(见 StartCityRebellion)
            Rebellion = AssetManager.plots_library.add(new PlotAsset
		    {
			    id = "rebellion",
			    is_basic_plot = true,
			    path_icon = "plots/icons/plot_rebellion",
			    group_id = "empirecraft_diplomacy",
			    min_level = 2,
			    money_cost = 15,
			    min_stewardship = 6,
			    min_warfare = 5,
			    can_be_done_by_clan_member = true,
			    can_be_done_by_leader = true,
			    check_target_kingdom = true,
			    requires_diplomacy = true,
			    requires_rebellion = true,
                unlocked_with_achievement = false,
			    check_other_plots = (pActor, pPlot) => (pActor.kingdom == pPlot.target_kingdom)
		    });
            DecisionSystem.Define(Rebellion, new SchemeDef
            {
                Possible = CanPlotRebellion,
                Forcible = CanForceRebellion,
                // 律令制的成员起事冲着帝国核心，别的冲着本国
                Begin = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (kingdom == null) return false;
                    Empire empire = kingdom.GetEmpire();
                    ctx.TargetKingdom = empire != null && kingdom.GetRegime()?.type == RegimeType.LvLing ? empire.CoreKingdom : kingdom;
                    return true;
                },
                Continue = RebellionContinues,
                Execute = StartCityRebellion
            });
            // 停战保护期(用户 2026-11-09 选"最短战期 3 年·停战保护期 5 年")：同一对国家议和后五年内不得再战。
            // 以前这里把原版的 5 年压到 3 年求"开战更频繁"，和"一开打就收岁币白和"叠在一起就成了几年一轮的空转
            // (华章 11-09："天下统一战争一开打就收岁币强制和平，然后代码限制接着开打，又接着白和了")。
            // 全仓的停战判定都读这一个值——WarGate.CanDeclare、WarlordUnificationSystem.InTruce(开国雄主的统一战争)、
            // WarTargetPatch、SteppeOrderSystem.Feuds、DiplomacyActions 与 DiplomacyLedger 的提示——改这一处即可覆盖。
            // 上帝视角不受此限：外交面板的宣战只提醒、不拦(见 DiplomacyActions.DeclareWarning)
            if (SimGlobals.m != null)
            {
                SimGlobals.m.diplomacy_years_war_timeout = 3;
                SimGlobals.m.minimum_years_between_wars = 5;
            }
            // 原版"开战"(独立王国)、"攻方议和"、"退盟"三项不再照跑(所有模式，2026-12-02 谋划改上下文版)：
            // 改由模组谋划办——独立国宣战、攻方议和、退盟(见 EmpireCraftPlotsAddition.Diplomacy.cs)。
            // 原版这三项的条件、强令、发起、结果一律不放行(同 VanillaIdentitySystem.ApplyPlotPolicy 的关法)；仍留在谋划库里，
            // 古战争兼容模组接管的国家照原版(AncientWarfareIsolation 对它们换回原委托)
            foreach (string vanillaId in new[] { "new_war", "attacker_stop_war", "alliance_destroy" })
                BlockVanillaPlot(AssetManager.plots_library.get(vanillaId));
            // 模组开战：帝国、成员、附庸、周室诸侯(独立王国走独立国宣战)
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "empirecraft_war",
                is_basic_plot = true,
                path_icon = "plots/icons/plot_new_war",
                group_id = "empirecraft_diplomacy",
                min_level = 3,
                min_warfare = 6,
                money_cost = 10,
                min_renown_kingdom = 50,
                can_be_done_by_king = true,
                check_target_kingdom = true,
                requires_diplomacy = true,
                unlocked_with_achievement = false
            }), new SchemeDef
            {
                Aims = ModWarAims,
                Possible = CanStartModWar,
                Begin = BeginModWar,
                Continue = ShouldContinueModWar,
                Execute = ActModWar
            });

            PlotsLibrary.alliance_create.check_is_possible = delegate (Actor pActor)
            {
                Kingdom kingdom = pActor.kingdom;
                // 世界法则「禁止AI结盟」：原版建盟是强制加入、不经 Alliance.canJoin，在这里拦(用户 2026-12-08"世界法则不生效")
                if (!FeudalVassalService.CanJoinAlliance(kingdom, null) || DiplomacyLaws.AllianceBlocked) return false;
                if (kingdom.hasAlliance())
                {
                    return false;
                }
                if (kingdom.IsInEmpire())
                {
                    return false;
                }
                if (kingdom.hasEnemies())
                {
                    return false;
                }
                if (kingdom.isSupreme())
                {
                    return false;
                }
                if (Date.getYearsSince(kingdom.data.timestamp_alliance) < SimGlobals.m.alliance_timeout)
                {
                    return false;
                }
                return !World.world.plots.isPlotTypeAlreadyRunning(pActor, PlotsLibrary.alliance_create);
            };
            AssetManager.plots_library.list.RemoveAll(a => a.id == "alliance_join");
            AssetManager.plots_library.basic_plots.RemoveAll(a => a.id == "alliance_join");
            AssetManager.plots_library.dict.Remove("alliance_join");
            DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
            {
                id = "alliance_join",
                is_basic_plot = true,
                path_icon = "plots/icons/plot_alliance_create",
                group_id = "empirecraft_diplomacy",
                min_level = 2,
                money_cost = 5,
                min_diplomacy = 5,
                min_renown_kingdom = 50,
                can_be_done_by_king = true,
                check_target_alliance = true,
                requires_diplomacy = true,
                check_other_plots = PlotsLibrary.alliance_create.check_other_plots
            }), new SchemeDef
            {
                Possible = ctx =>
                {
                    if (IsVanillaAllianceBlocked()) return false;
                    Kingdom kingdom = ctx.Realm;
                    if (kingdom == null || !FeudalVassalService.CanJoinAlliance(kingdom, null)) return false;
                    Regime regime = kingdom.GetRegime();
                    if (regime == null) return false;
                    if (!regime.IsAllowDiplomacy()) return false;
                    if (kingdom.isSupreme())
                    {
                        return false;
                    }
                    if (kingdom.hasAlliance())
                    {
                        return false;
                    }
                    if (kingdom.IsInEmpire())
                    {
                        return false;
                    }
                    if (kingdom.hasEnemies())
                    {
                        return false;
                    }
                    if (Date.getYearsSince(kingdom.data.timestamp_alliance) < SimGlobals.m.alliance_timeout)
                    {
                        return false;
                    }
                    return World.world.alliances.anyAlliances() ? true : false;
                },
                Forcible = ctx =>
                    !IsVanillaAllianceBlocked() && ctx.Realm != null && !ctx.Realm.hasAlliance() && !ctx.Realm.IsInEmpire() &&
                    FeudalVassalService.CanJoinAlliance(ctx.Realm, null),
                // 挑一个没在打仗、接壤(或本国小、四邻无国)的同盟；强令的不挑
                Begin = ctx =>
                {
                    Kingdom kingdom = ctx.Realm;
                    if (IsVanillaAllianceBlocked() || kingdom == null || kingdom.IsInEmpire() || kingdom.hasAlliance() ||
                        !FeudalVassalService.CanJoinAlliance(kingdom, null)) return false;
                    _ = kingdom.power;
                    Alliance alliance = null;
                    foreach (var item3 in World.world.alliances.list.LoopRandom())
                    {
                        if (!item3.hasWars())
                        {
                            if (ctx.Forced)
                            {
                                if (!FeudalVassalService.CanJoinAlliance(kingdom, item3)) continue;
                                alliance = item3;
                                break;
                            }

                            if (!FeudalVassalService.CanJoinAlliance(kingdom, item3) ||
                                !item3.canJoin(kingdom) || item3.hasSupremeKingdom()) continue;
                            _ = item3.power;
                            var flag = kingdom.cities.Count <= 2 && !kingdom.hasNearbyKingdoms();
                            if (!flag && item3.hasSharedBordersWithKingdom(kingdom))
                            {
                                flag = true;
                            }
                            if (flag)
                            {
                                alliance = item3;
                            }
                        }
                    }
                    if (alliance == null || !alliance.isAlive()) return false;
                    ctx.TargetAlliance = alliance;
                    return true;
                },
                Continue = ctx =>
                {
                    if (IsVanillaAllianceBlocked()) return false;
                    Kingdom kingdom = ctx.Realm;
                    Alliance alliance = ctx.TargetAlliance;
                    if (kingdom == null || kingdom.hasAlliance() || kingdom.IsInEmpire())
                    {
                        return false;
                    }
                    if (alliance?.isAlive() != true)
                    {
                        return false;
                    }
                    if (!FeudalVassalService.CanJoinAlliance(kingdom, alliance)) return false;
                    if (!alliance.canJoin(kingdom))
                    {
                        return false;
                    }
                    if (kingdom.hasEnemies())
                    {
                        return false;
                    }
                    return !alliance.hasWars();
                },
                Execute = ctx =>
                {
                    if (IsVanillaAllianceBlocked()) return false;
                    Kingdom kingdom = ctx.Realm;
                    Alliance alliance = ctx.TargetAlliance;
                    if (kingdom == null || kingdom.hasAlliance() || kingdom.IsInEmpire())
                    {
                        return false;
                    }
                    if (alliance?.isAlive() != true)
                    {
                        return false;
                    }
                    if (!FeudalVassalService.CanJoinAlliance(kingdom, alliance)) return false;
                    alliance.join(kingdom);
                    return true;
                }
            });
            // 君主的大政：迁都、多京直隶、改制(只由人亲自发起、走决议天平，见 RulerDecrees)
            EmpireCraft.Scripts.GeneralSystems.Decisions.RulerDecrees.Register();
            PrinceStruggleSystem.Register();
            BlockVanillaAlliancePlots();
            foreach (var asset in AssetManager.plots_library.getList())
                VanillaIdentitySystem.ApplyPlotPolicy((PlotAsset)asset);
            GuardAllPlotAssets();
            LogService.LogInfo($"Currently loaded{AssetManager.plots_library.getList().Count().ToString()} plots");
            AssetManager.plots_library.linkAssets();
        }

        // 权臣的谋划办成那一刻要本人的实体(封爵、九锡、即位都记在实体上)：没有实体的这时落成并迁到京城(Empire.TakePowerfulMinister)，
        // 没办成的当场并回人口
        private static bool MinisterAct(SchemeContext ctx, Func<Empire, Actor, bool> act)
        {
            Empire empire = ctx.Empire;
            if (empire?.data == null || empire.isRekt()) return false;
            bool fresh = ctx.Body == null;
            Actor body = ctx.Body ?? empire.TakePowerfulMinister();
            if (body?.data == null) return false;
            bool done = act(empire, body);
            // 并回时派系名单跟回去(见 PartyPeople.Release)
            if (!done && fresh) Release(body, true);
            return done;
        }

        // ───────── 谋划上下文的小工具(2026-12-02 谋划改上下文版) ─────────
        // 本国之主本人(以前 pActor.isKing() 时的 pActor)：发起人眼下当着本国君主时取君主的实体，不是为空。
        // 君主改纯数据(第 5 步)以后这是"君主眼下的实体"：原版 king，或纯数据君主为办事落成的实体；纯数据君主平时为空。
        // 只剩头衔(还记在实体上，头衔按人另做)和下游只收实体的几个条件在用；判"是不是本国之主"用 ctx.RulesRealm，
        // 结果要君主本人出面的用 ByRuler
        private static Actor Ruler(SchemeContext ctx) => ctx.RulesRealm ? ctx.Realm.RulerBody() : null;

        // 本国之主这个人(没有实体也有；发起人不是本国之主为 default)：头衔这类按人认的事用它(见 TitleHolders)
        private static PersonView RulerOf(SchemeContext ctx) => ctx.RulesRealm ? ctx.Realm.RulerPerson() : default;

        // 结果要本国之主本人出面办(称帝、改制、定谥……下游只收实体)：有实体的照用，纯数据的君主这时才落成在都城，
        // 办完并回(办没办成他都照旧是君主，见 KingdomRulerSummon)
        private static bool ByRuler(SchemeContext ctx, Func<Actor, bool> act)
        {
            if (!ctx.RulesRealm) return false;
            Actor king = KingdomRulerSummon.Take(ctx.Realm, null, out bool fresh);
            if (king == null) return false;
            try
            {
                return act(king);
            }
            finally
            {
                if (!king.isRekt() && king.isAlive()) KingdomRulerSummon.Release(king, fresh);
            }
        }

        // 发起人是皇帝(帝国核心国之主)：有实体的照实体判，纯数据的看他的国是不是帝国核心
        private static bool RulesEmpire(SchemeContext ctx) => ctx.RulesRealm &&
            (ctx.Body != null ? ctx.Body.IsEmperorPerson() : ctx.Realm.GetEmpire()?.CoreKingdom == ctx.Realm);

        // 发起人是所在城的主事人(城主；没有单独城主的看国君)：以前的 (city.leader ?? city.kingdom?.king) == pActor。
        // 城主按人认(纯净地图下多是纯数据人，见 CityLeaders)
        private static bool LeadsCity(SchemeContext ctx)
        {
            City city = ctx.City;
            if (city?.data == null || city.isRekt()) return false;
            PersonView leader = city.LeaderPerson();
            if (leader.Alive) return leader.Id == ctx.Person.Id;
            PersonView king = city.kingdom == null ? default : city.kingdom.RulerPerson();
            return king.Exists && king.Id > 0 && king.Id == ctx.Person.Id;
        }

        // 结果真要本人的实体时才取(谋叛起事、换皇族)：有实体的照用(fit 复核)；没有的这时落成(纯净地图下派系名单跟到新编号，
        // 见 PartyPeople.Embody)。fresh 为真表示实体是为这件事刚落成的，没办成交给 Release 并回人口
        private static Actor Embody(SchemeContext ctx, Func<Actor, bool> fit, out bool fresh)
        {
            fresh = false;
            PersonView person = ctx.Person;
            if (!person.Alive) return null;
            if (person.Body != null) return fit == null || fit(person.Body) ? person.Body : null;
            if (PureMapMode.Enabled) return PartyPeople.Embody(person, fit, out fresh);
            return person.Identity != null ? PersonRef.Take(person.Identity, fit, out fresh) : null;
        }

        private static void Release(Actor body, bool fresh) => PartyPeople.Release(body, fresh);

        // 关掉原版谋划(同 VanillaIdentitySystem.ApplyPlotPolicy)：条件、强令、发起、结果一律不放行
        private static void BlockVanillaPlot(PlotAsset plot)
        {
            if (plot == null) return;
            plot.check_is_possible = _ => false;
            plot.check_should_continue = _ => false;
            plot.check_can_be_forced = _ => false;
            plot.try_to_start_advanced = (_, _, _) => false;
            plot.action = _ => false;
            plot.post_action = null;
        }

        // 采用中原制度(adopt_central_plains_institutions)：帝国核心之主、够格
        private static bool CanAdoptCentralInstitutions(SchemeContext ctx) =>
            ctx.RulesRealm && ctx.Realm.IsEmpire() &&
            CompositeEmpireService.GetAdoptionStatus(ctx.Realm.GetEmpire()).IsEligible;

        // 统合封国(combine_kingdom)：一人兼领的几国并成一国
        private static bool CanCombineKingdoms(SchemeContext ctx, bool requireCapitalTitle)
        {
            PersonView king = RulerOf(ctx);
            if (!king.Exists) return false;
            List<Kingdom> allKingdoms = GetKingdomsRuledBy(ctx.Person);
            // 推恩令下不允许统合封国(一人本就不得兼领两国)
            if (allKingdoms.Any(k => GraceEdictService.IsActive(k.GetEmpire()))) return false;
            // 盟旗分治：外藩不许统合成大国(见 BannerSystem.Frontier)
            if (allKingdoms.Any(BannerSystem.LeagueBound)) return false;
            // 西方封建制与城邦无法整合土地，施行中央集权(直辖治理)后可以
            // 西方共主日久(同奉一君满两代或五十年)、同文化、彼此接壤的，不必先行中央集权也能统合(见 WesternRealm.UnionMayMerge)
            if (allKingdoms.Any(k => PersonalUnionService.IsUnionRegime(k) && !FeudalVassalService.HasDirectAdministration(k)) &&
                !WesternRealm.UnionMayMerge(allKingdoms))
                return false;
            if (!TitleHolders.HasAny(king)) return false;
            if (requireCapitalTitle &&
                !(TitleHolders.MainTitle(king)?.title_capital?.kingdom is Kingdom seat &&
                  KingdomRulers.IsRulerOf(ctx.Person, seat))) return false;
            return allKingdoms.Count > 1;
        }

        // 攻方议和(force_stop_war)的仗：本国攻打、打满年限的；同一法统内部的内战、开国雄主之战、统一战争打到底
        // (同 WarPatch 的超期议和、DiplomacySchemes.Stoppable)
        private static War FindWarToStop(Kingdom kingdom)
        {
            if (kingdom == null) return null;
            var wars = KingdomExtension.GetWarsCached(kingdom, true);
            for (int i = 0; i < wars.Count; i++)
            {
                War war = wars[i];
                if (ForceStoppable(war, kingdom)) return war;
            }
            return null;
        }

        private static bool ForceStoppable(War war, Kingdom kingdom) =>
            war?.data != null && kingdom != null && war.isAlive() && !war.hasEnded() && war.isAttacker(kingdom) &&
            war.getDuration() >= ModClass.WAR_END_YEAR && !WarlordEraSystem.IsCivilWar(war) &&
            !RulerTraitSystem.IsFounderUnificationWar(war) && !UnificationSystem.IsUnificationWar(war);

        // 同化职责(empirecraft_cultural_assimilation_duty)：发起人是所在城的主事人、名望付得起
        private static bool CanRunAssimilationDuty(SchemeContext ctx, out string candidate)
        {
            candidate = null;
            return LeadsCity(ctx) && ctx.Person.Renown >= CultureService.CulturalAssimilationDutyInfluenceCost &&
                   CultureService.FindCulturalAssimilationDutyCandidate(ctx.City, out candidate);
        }

        // 举发罪状(kingdom_expose_crime)：揭发本帝国别国之主。罪状坐实时对方或起兵叛离，或按律论处
        // (走 EmpireLawSystem.Prosecute：同一罪名的未发旧案一并了结，告发者记进卷宗与天平，定罪还是开释由量刑定)
        private static bool ExposeCrime(SchemeContext ctx)
        {
            Kingdom kingdom = ctx.Realm;
            Empire empire = kingdom?.GetEmpire();
            if (kingdom == null || empire == null || FactionPeople.FactionOf(ctx.Person) == null) return false;
            Kingdom target = FindCrimeExposureTarget(ctx);
            if (target == null)
            {
                return false;
            }
            // 对方之主要本人到案(违法值、论处、脱罪都记在实体上)：纯数据的君主这时落成，案子了结并回(他若没被废，照旧是君主)
            Actor targetKing = KingdomRulerSummon.Take(target, null, out bool freshKing);
            if (targetKing == null) return false;
            try
            {
                return ExposeCrime(ctx, kingdom, empire, target, targetKing);
            }
            finally
            {
                // 论处时被处死的不并回
                if (!targetKing.isRekt() && targetKing.isAlive()) KingdomRulerSummon.Release(targetKing, freshKing);
            }
        }

        private static bool ExposeCrime(SchemeContext ctx, Kingdom kingdom, Empire empire, Kingdom target, Actor targetKing)
        {
            ctx.Person.AddRenown(-(targetKing.renown / 2));
            targetKing.AddTyrantValue(30);
            if (targetKing.GetViolateValue() < 100)
            {
                TranslateHelper.LogExposeCrime(kingdom, target, "");
                return true;
            }
            var potentialCrimes = new List<LawType>()
            {
                LawType.叛国,
                LawType.伪造货币,
                LawType.滥用职权,
                LawType.私通敌国,
                LawType.玩忽职守,
                LawType.走私
            };
            var applicableCrimes = potentialCrimes.FindAll(c => target.HasLaw(c));
            if (applicableCrimes.Count == 0) return false;
            var crime = applicableCrimes.GetRandom();
            if (!targetKing.TryTriggerProbabilisticLaw(crime, 1f, _ => { })) return false;
            bool crimeConfirmed = false;
            double rebellingPossibility = 0.2f;
            if (!target.isOpinionTowardsKingdomGood(empire.CoreKingdom))
            {
                rebellingPossibility = Math.Min(1d, target.countTotalWarriors() /
                    (double)Math.Max(1, empire.countWarriors())) * 0.5d +
                    Math.Max(0d, 100d - empire.Legitimacy) / 200d;
            }
            Random rand = new Random();
            rebellingPossibility *= RebellionSystem.ChanceFactor(target);
            if (RebellionSystem.CanAttempt(target) && CityStabilitySystem.CanRise(target.capital) &&
                rand.NextDouble() < rebellingPossibility)
            {
                RebellionCauseData cause = RebellionSystem.Capture(target, target.capital,
                    "rebellion_reason_crime", crime.ToString());
                var war = DiplomacyHelpers.wars.newWar(target, kingdom, WarTypeLibrary.normal);
                if (war == null) return false;
                war.SetEmpireWarType(EmpireWarType.地方叛乱, pre: kingdom.name, nanoObject:empire, belongingFaction:targetKing.GetFaction());
                // 先起事再离开：名号照在朝时的官爵定(见 FactionRebelNaming)
                target.StartLocalRebelling(EmpireWarType.地方叛乱);
                empire.leave(target, true, true);
                RebellionSystem.Record(target, war, cause);
                // 郡县多不许养兵，起兵时就地武装义军(见 RebellionStartupService)
                RebellionStartupService.RaiseUprisingMilitia(target, 0.4f);
            }
            else
            {
                // 量刑门槛照旧：名望不高(200 以下)、又已脱罪满两次的才按律论处；名望高的、脱罪不满两次的开释
                bool tried = targetKing.renown <= 200 && targetKing.EscapeFromPunishment(true);
                LawEnforcementContext context;
                if (tried)
                {
                    // 按律论处(走量刑天平)：案由"被人告发"，告发者是发起人(没有实体的记人物)；只有监禁以上的实刑才算坐实
                    context = EmpireLawSystem.Prosecute(PersonView.Of(targetKing), crime, kingdom,
                        "law_reason_accused", ctx.Body, ctx.Person);
                    if (context == null) return false;
                    crimeConfirmed = context.AppliedPunishments?.Any(p => p >= PunishmentLevel.监禁) == true;
                }
                else
                {
                    // 开释：只立案不施刑，照旧记卷宗与日志
                    context = EmpireLawSystem.PrepareEnforcement(targetKing, crime, kingdom);
                    if (context == null) return false;
                    EmpireLawSystem.ApplyPunishment(context, PunishmentLevel.无罪);
                    context.AppliedPunishments = new List<PunishmentLevel>() {PunishmentLevel.无罪};
                    TranslateHelper.LogLawEnforcement(context);
                }
                // 开释(或只判了罚金笞杖)：对方名望扣 200、违法值回落 30(抵掉举发时加的)、记一次脱罪
                if (!crimeConfirmed && targetKing.isAlive())
                {
                    targetKing.addRenown(-200);
                    targetKing.AddTyrantValue(-30);
                    targetKing.EscapeFromPunishment();
                }
            }
            TranslateHelper.LogExposeCrime(kingdom, target, crime.ToString());
            // Attach a confirmed offence to its ruler, not to the accuser; acquittal is not a conviction.
            bool stillRules = KingdomRulers.IsRulerOf(PersonView.Of(targetKing), target);
            if (crimeConfirmed && stillRules && target.GetEmpire() == empire)
                target.SetMainCrime(crime);
            else if (!crimeConfirmed && stillRules && target.HasMainCrime() &&
                     target.GetMainCrime() == crime)
                target.RemoveMainCrime();
            return true;
        }

        // 换立皇族(new_empire_royal)：本人的宗族立为皇族、他即位——要本人的实体(setKing)，没有实体的这时落成，没办成并回人口
        private static bool NewEmpireRoyal(SchemeContext ctx)
        {
            if (ConstitutionalSuccessionSystem.ThroneBound(ctx.Realm?.GetEmpire())) return false;
            Actor pActor = Embody(ctx, null, out bool fresh);
            if (pActor?.kingdom?.GetEmpire() == null)
            {
                Release(pActor, fresh);
                return false;
            }
            pActor.CheckSpecificClan();
            Kingdom kingdom = pActor.kingdom;
            Empire empire = kingdom.GetEmpire();
            empire.data.original_royal_been_changed = false;
            empire.data.empire_specific_clan = pActor.GetSpecificClan().id;
            string culture = kingdom.GetEmpireCraftCulture();
            if (!string.IsNullOrWhiteSpace(culture))
            {
                // 华夏一系(华夏、中国、山海，同一天下标识)
                if (CultureService.SameKin(culture, "Huaxia"))
                {
                    // 帝国内改朝换代：用新皇族之主的封国名，没有封国用美号(见 RealmNamingSystem.Founding)；天下之名关着时照旧随机起名
                    if (!RealmNamingSystem.NameUsurper(empire, pActor))
                    {
                        string new_name = pActor.generateName(MetaType.Kingdom, IdGenerator.NextId());
                        LogService.LogInfo($"New Empire Name：{new_name}，Original Empire Name：{empire.GetEmpireName()}");
                        string[] nameParts = new_name.SplitNameParts();
                        empire.SetEmpireName(nameParts.Length > 0 ? nameParts[0] : new_name);
                    }
                    LogService.LogInfo($"Empire Name has been changed to：{empire.GetEmpireName()}");
                    empire.SetDynastyFounder(pActor.id, pActor.GetPersonalIdentity()?.id ?? -1L);
                    empire.data.currentHistory.is_first = true;
                    empire.data.currentHistory.empire_name = empire.GetEmpireName();
                }
            }
            pActor.GetSpecificClan()?.RecordHistoryEmpire(empire, empire.CoreKingdom.capital);
            empire.data.created_time = World.world.getCurWorldTime();
            KingdomRulers.Appoint(empire.CoreKingdom, pActor);
            if (empire.HasYearName())
            {
                empire.RecordHistory(EmpireHistoryType.new_empire_history, new Dictionary<string, string>()
                {
                    ["actor"] = pActor.getName(),
                    ["place"] = empire.CoreKingdom.capital.GetCityName(),
                    ["name"] = empire.GetEmpireName(),
                });
            }
            else
            {
                empire.RecordHistory(WesternTitles.StyledAsKingdom(empire)
                    ? EmpireHistoryType.new_kingdom_history_west : EmpireHistoryType.new_empire_history_west, new Dictionary<string, string>()
                {
                    ["actor"] = pActor.getName(),
                    ["place"] = empire.CoreKingdom.capital.GetCityName(),
                    ["name"] = empire.GetEmpireName(),
                });
            }
            return true;
        }

        // 谋叛的发起条件(以前的 check_is_possible)：发起人不是本国之主，所在城够格起事，本国没人在谋叛
        private static bool CanPlotRebellion(SchemeContext ctx)
        {
            Kingdom kingdom = ctx.Realm;
            if (kingdom == null || ctx.RulesRealm)
            {
                return false;
            }
            if (kingdom.countCities() == 1&&!kingdom.IsInEmpire())
            {
                return false;
            }
            if (!kingdom.hasCapital())
            {
                return false;
            }
            if (kingdom.getAge() <= SimGlobals.m.rebellions_min_age)
            {
                return false;
            }
            if (ctx.Person.HasTrait("pacifist"))
            {
                return false;
            }
            // 现代国家治理能力：大部分叛乱图谋起不来(见 ModernStability)
            if (!ModernStability.PassRebellionGate(kingdom)) return false;
            City city = ctx.City;
            // 不在任何城里的人(流民、行军在外)起不了事
            if (city?.data == null || city.isRekt() || city.kingdom == null) return false;
            if (city.isCapitalCity()&&!city.kingdom.IsInEmpire())
            {
                return false;
            }

            if (city.kingdom.IsEmpire() && city.isCapitalCity())
            {
                return false;
            }
            CityValueSnapshot cityValue = city.GetCityStrategicValue();
            if (city.isHappy() && (!CityValueRules.CanRebelWhileContent(cityValue) ||
                city.getLoyalty() > CityValueRules.GetIsolationRebellionLoyaltyThreshold(cityValue)))
            {
                return false;
            }
            if (!kingdom.IsInEmpire())
            {
                float num = city.countWarriors();
                float num2 = kingdom.capital.countWarriors();
                if (num < (float)SimGlobals.m.rebellions_min_warriors)
                {
                    return false;
                }
                float num3 = (float)kingdom.countUnhappyCities() * SimGlobals.m.rebellions_unhappy_multiplier;
                float num4 = num2 - num2 * num3;
                if (!(num >= num4))
                {
                    return false;
                }
            }
            foreach (War war2 in kingdom.getWars())
            {
                // 城市自立之仗现在叛军在攻(见 RebellionStartupService.PutRebelsOnAttack)：照旧拦正在自立的叛军、不拦被叛的原国；
                // 别的起事之仗本来就是叛军攻，照旧拦守方
                bool secession = war2.GetEmpireWarType() == EmpireWarType.地方独立;
                if (war2.getAsset() == WarTypeLibrary.rebellion &&
                    (secession ? war2.isMainAttacker(kingdom) : war2.isMainDefender(kingdom)))
                {
                    return false;
                }
            }
            int num5 = kingdom.countCities();
            if (!kingdom.IsInEmpire())
            {
                int maxCities = kingdom.getMaxCities();
                if (num5 <= maxCities)
                {
                    return false;
                }
            }
            // 已有人在谋叛本国：不另起
            foreach (DecisionCase other in Schemes.All())
            {
                if (other.def == ctx.Id && Schemes.TargetKingdom(other) == kingdom)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool CanForceRebellion(SchemeContext ctx)
        {
            Kingdom kingdom = ctx.Realm;
            City city = ctx.City;
            if (kingdom == null || ctx.RulesRealm || city?.kingdom == null)
            {
                return false;
            }
            if (city.isCapitalCity()&&!city.kingdom.IsInEmpire())
            {
                return false;
            }

            if (city.kingdom.IsEmpire() && city.isCapitalCity())
            {
                return false;
            }
            return kingdom.countCities() != 1&&!kingdom.IsInEmpire();
        }

        private static bool RebellionContinues(SchemeContext ctx)
        {
            City city = ctx.City;
            if (city?.kingdom == null || ctx.RulesRealm)
            {
                return false;
            }
            // 族人(没有实体的看有没有族谱身份)
            if (ctx.Body != null ? !ctx.Body.hasClan() : ctx.Person.Identity == null)
            {
                return false;
            }
            if (city.isCapitalCity()&&!city.kingdom.IsInEmpire())
            {
                return false;
            }

            if (city.kingdom.IsEmpire() && city.isCapitalCity())
            {
                return false;
            }
            return RebellionSystem.CanContinueCityPlot(city, ctx.Realm, ctx.RulesRealm, ctx.Forced);
        }

        // 起事：要本人的实体(原版 makeOwnKingdom 立他为君)，没有实体的这时在所在城落成，落成复核同上；
        // 原版起事流程还要谋划的牌子(读牌子上附议的人)，刚落成的这时挂一块(DecisionSystem.PlateFor)。没起成的并回人口
        private static bool StartCityRebellion(SchemeContext ctx)
        {
            if (!RebellionSystem.CanContinueCityPlot(ctx.City, ctx.Realm, ctx.RulesRealm, ctx.Forced)) return false;
            bool forced = ctx.Forced;
            Actor pActor = Embody(ctx, actor => RebellionSystem.CanContinueCityPlot(actor, forced), out bool fresh);
            if (pActor == null) return false;
            // 没起成(条件不合、独立核心开战不成回滚、中途出错)的：为这件事刚落成的并回人口
            bool done = false;
            try
            {
                done = RaiseRebellion(ctx, pActor, forced);
                return done;
            }
            finally
            {
                if (!done) Release(pActor, fresh);
            }
        }

        private static bool RaiseRebellion(SchemeContext ctx, Actor pActor, bool forced)
        {
            Plot plot = DecisionSystem.PlateFor(ctx, pActor);
            if (plot == null) return false;
            Kingdom origin = pActor.kingdom;
            City originCity = pActor.city;
            RebellionCauseData cause = RebellionSystem.Capture(origin, originCity,
                originCity.isHappy() ? "rebellion_reason_exclave" : "rebellion_reason_city_loyalty",
                RebellionSystem.CityLoyaltyCauses(originCity));
            bool pCheckForHappiness = !forced;
            // 带头的是本城长官：以官称相称(立国时城主要让位，先取)
            string official = FactionRebelNaming.CityOfficialName(originCity, PersonView.Of(pActor));
            DiplomacyHelpersRebellion.startRebellion(pActor, plot, pCheckForHappiness);
            if (pActor.kingdom == null || pActor.kingdom == origin) return false;
            Kingdom target = ctx.TargetKingdom;
#if EC_SERVER
            // 旗下的单城行政区失去治所后已无城可守，由原帝国核心应战。
            if (target?.hasCities() != true) target = origin.GetEmpire()?.CoreKingdom;
#endif
            War war = null;
            if (pActor.kingdom.hasEnemies())
            {
                war = pActor.kingdom.getWars()?.FirstOrDefault(w => !w.hasEnded() &&
                    (w.isAttacker(origin) || w.isDefender(origin) ||
                     w.isAttacker(target) || w.isDefender(target)));
            }
            else
            {
                war = World.world.diplomacy.startWar(pActor.kingdom, target, WarTypeLibrary.rebellion);
            }
#if EC_SERVER
            if (war == null)
            {
                Kingdom rebel = pActor.kingdom;
                foreach (City city in rebel.cities.ToArray())
                    if (city != originCity) city.joinAnotherKingdom(origin);
                RebellionStartupService.RollbackCitySplit(originCity, origin, rebel);
                return false;
            }
#endif
            if (war != null)
            {
                // 原版开的这场仗原国在攻、起事的城在守，对调成叛军攻(以前平叛一方反被叫成"某某自立之战")
                RebellionStartupService.PutRebelsOnAttack(war, pActor.kingdom);
                war.SetEmpireWarType(EmpireWarType.地方独立);
                pActor.kingdom.StartLocalRebelling(EmpireWarType.地方独立, pre: pActor.city.GetCityName(), official: official);
                RebellionSystem.Record(pActor.kingdom, war, cause);
                // 就地武装义军：以前城市起事走原版起义流程，无小人模式下城里几乎没有实体兵，
                // 叛军一冒头手里没兵，集结期一过本省军府开到就收复了。民心越背离(忠诚越低)武装越多
                float fervor = Mathf.Clamp(0.3f + Mathf.Max(0f, -(cause.loyalty ?? 0)) / 100f, 0.3f, 1f);
                RebellionStartupService.RaiseUprisingMilitia(pActor.kingdom, fervor);
                // 成员的城市独立：中央不自动出兵，由成员长官求援(见 MemberWarAid)
            }
            return true;
        }
        public static bool BecomeEmpireAndStartEnfeoff(Actor pActor)
        {
            if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.BlocksEmpireFormation(pActor?.kingdom))
            {
                return false;
            }
            Kingdom kingdom = pActor?.kingdom;
            if (kingdom == null || !kingdom.isAlive())
            {
                return false;
            }
            if (!KingdomRulers.IsRulerOf(PersonView.Of(pActor), kingdom) ||
                !EmpireCraftKingdomBehCheckEmpire.CanStartEmpireFormation(kingdom, true))
            {
                return false;
            }

            return EmpireFormationService.Proclaim(kingdom) != null;
        }

        // 独立王国走独立国宣战(DiplomacySchemes.DeclareWar，见 EmpireCraftPlotsAddition.Diplomacy.cs)；
        // 独立核心没有原版挑宣战对象，独立王国也由 empirecraft_war 接(见 DiplomacySchemes.Independent)
        private static bool DeclaresWarElsewhere(Kingdom kingdom) =>
#if EC_SERVER
            false;
#else
            IsIndependentWarRealm(kingdom);
#endif

        // 模组开战(empirecraft_war)的发起条件：帝国、成员、附庸、周室诸侯之主(独立王国见 DeclaresWarElsewhere)
        private static bool CanStartModWar(SchemeContext ctx)
        {
            Kingdom kingdom = ctx.Realm;
            // 本国之主按人认(君主改纯数据后多半没有实体)
            // 春秋战国：周室诸侯也可以自己开战(见 ZhouEraSystem)
            if (!ctx.RulesRealm || DeclaresWarElsewhere(kingdom) ||
                !CanInitiateNormalWar(kingdom.IsEmpire(), kingdom.IsInEmpire()) && !ZhouEraSystem.VassalMayWage(kingdom) ||
                DiplomacyLaws.WarBlocked || CorpsSystem.CannotFundWar(kingdom) || !IsWarNeededForPlot(kingdom)) return false;
            // 帝国开战看皇帝的资质(见 RulerQualitySystem.WillsWarThisYear)；诸侯、附庸的君主不定资质，不在此列
            // (皇帝按人认，没有实体的照人物版判)
            // 今年本来无意用兵的，只打得动心的那种空子(见 WarOpening.Tempts)
            bool wills = !kingdom.IsEmpire() || RulerQualitySystem.WillsWarThisYear(ctx.Person);
            if (!wills && !OpeningRules.Config.use_opening) return false;
            Regime regime = kingdom.GetRegime();
            if (regime == null || !regime.IsAllowDiplomacy()) return false;
            Culture rulerCulture = ctx.Body != null ? ctx.Body.culture : kingdom.culture;
            if (rulerCulture != null && rulerCulture.hasTrait("serenity_now") ||
                ctx.Person.HasTrait("pacifist")) return false;
            // 盟友之主已在谋划开战的(这一项或独立国宣战)，同盟一回只起一场
            if (kingdom.hasAlliance())
            {
                foreach (Kingdom ally in kingdom.getAlliance().kingdoms_hashset)
                {
                    PersonView allyKing = ally == kingdom || ally == null ? default : ally.RulerPerson();
                    if (allyKing.Exists && (Schemes.Running(allyKing, ctx.Id) || Schemes.Running(allyKing, DiplomacySchemes.DeclareWar)))
                        return false;
                }
            }
            // 挑好的目标发起时沿用(见 BeginModWar)
            return ctx.Aimed(target => IsValidModWarTarget(kingdom, target) && (wills || WarOpening.Tempts(kingdom, target)),
                () => GetWarTarget(kingdom, !wills)) != null;
        }

        // 趁虚动手(见 WarOpening.MonthTick)：不等君主议事，别的条件同谋划开战。有人亲自掌着的国不替它动手
        internal static bool MayStrike(Kingdom kingdom, Kingdom target)
        {
            PersonView ruler = kingdom.RulerPerson();
            if (!ruler.Alive || !CanInitiateNormalWar(kingdom.IsEmpire(), kingdom.IsInEmpire()) && !ZhouEraSystem.VassalMayWage(kingdom) ||
                (DecisionSystem.SteeredPerson?.Invoke(ruler) ?? false) ||
                EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom) ||
                EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(target)) return false;
            Culture culture = ruler.Body != null ? ruler.Body.culture : kingdom.culture;
            if (culture != null && culture.hasTrait("serenity_now") || ruler.HasTrait("pacifist") ||
                kingdom.GetRegime()?.IsAllowDiplomacy() != true) return false;
            return !WarSituation.TooBusyForWar(kingdom) && !CorpsSystem.CannotFundWar(kingdom) && IsWarNeededForPlot(kingdom) &&
                   IsValidModWarTarget(kingdom, target);
        }

        // 能对谁开战(亲自发起时点对象)
        private static IEnumerable<Kingdom> ModWarAims(SchemeContext ctx)
        {
            Kingdom kingdom = ctx.Realm;
            if (kingdom?.data == null || World.world?.wars == null) return Enumerable.Empty<Kingdom>();
            using ListPool<Kingdom> neutral = DiplomacyHelpers.wars.getNeutralKingdoms(kingdom, false, false);
            return neutral.Where(target => IsValidModWarTarget(kingdom, target))
                .OrderBy(target => Kingdom.distanceBetweenKingdom(kingdom, target)).ToList();
        }

        private static bool BeginModWar(SchemeContext ctx)
        {
            Kingdom kingdom = ctx.Realm;
            if (kingdom == null ||
                !CanInitiateNormalWar(kingdom.IsEmpire(), kingdom.IsInEmpire()) &&
                !ZhouEraSystem.VassalMayWage(kingdom)) return false;
            if (ctx.TargetKingdom == null || !ctx.TargetKingdom.isAlive()) ctx.TargetKingdom = GetWarTarget(kingdom);
            return ctx.TargetKingdom != null;
        }

        private static bool ShouldContinueModWar(SchemeContext ctx)
        {
            Kingdom kingdom = ctx.Realm;
            Kingdom target = ctx.TargetKingdom;
            return kingdom != null && target != null && ctx.Asset?.isAllowedByWorldLaws() == true &&
                   !DiplomacyLaws.WarBlocked && IsWarNeededForPlot(kingdom) &&
                   IsValidModWarTarget(kingdom, target);
        }

        private static bool ActModWar(SchemeContext ctx)
        {
            Kingdom kingdom = ctx.Realm;
            Kingdom target = ctx.TargetKingdom;
            if (kingdom == null || target == null || !IsWarNeededForPlot(kingdom) || CorpsSystem.CannotFundWar(kingdom) ||
                !IsValidModWarTarget(kingdom, target) || World.world?.diplomacy == null) return false;
            War war = World.world.diplomacy.startWar(kingdom, target, WarTypeLibrary.normal);
            return war != null;
        }

        private static bool IsIndependentWarRealm(Kingdom kingdom) =>
            kingdom != null && UsesVanillaWarPlot(kingdom.IsEmpire(), kingdom.IsInEmpire(),
                FeudalVassalService.GetOverlord(kingdom) != null);

        // 开战谋划对君主本人的门槛(原版 PlotAsset.checkIsPossible 先查：等级 3、武略 6、本人的钱、国家声望 50)。
        // 这几项都靠原版小人的日常攒：打仗、读书、逐年长进涨等级武略，城主向君主上贡攒钱，人丁出生涨国家声望。
        // 无小人模式把这些都抽象掉了——君主多是从人口里新补出来的(武略只有天生的三四点、等级一二级)，城主也不再上贡，
        // 部落、小国的君主几十年过不了门槛，独立王国一直没有开战的谋划([开战诊断]："君主武略 3 < 6"、"君主的钱不够")。
        // 无小人模式下独立王国不看君主本人这几项(见 PlotAssetPatch.checkIsPossible)，照原版看国家要不要打(isWarNeeded)、
        // 打不打得起(CorpsSystem.CannotFundWar)、有没有对象(getWarTarget)；好和平的君主与文化照旧不打。
        // 帝国、附庸、周室诸侯也一样免(用户 2026-10-30 转群友"外部帝国占了西南，华夏帝国几十年没有收复意图""分裂后周围好多
        // 比他弱的小国，基本就是不打"：以前只免独立王国，帝国照旧看君主本人，几乎从不谋划开战，只剩朝堂奏议这一条路)；
        // 帝国成员本来就不自己对外开战；兼容模组接管的国家照原版
        internal static bool SkipsWarPlotRulerGate(Actor actor) =>
            actor?.kingdom != null && CityPopulationSystem.AbstractPopulationEnabled &&
            !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(actor) &&
            (CanInitiateNormalWar(actor.kingdom.IsEmpire(), actor.kingdom.IsInEmpire()) || ZhouEraSystem.VassalMayWage(actor.kingdom));

        // 宗教战争的对象：与发起国(或其所在帝国)接壤的异教国家，不是本帝国的成员
        private static bool HolyWarNeighbour(Kingdom kingdom, Kingdom target) =>
            target != null && target != kingdom && !target.isRekt() && !target.IsInSameEmpire(kingdom) &&
            (kingdom.IsNeighbourWith(target) || kingdom.GetEmpire()?.IsNeighbourWith(target) == true);

        internal static bool UsesVanillaWarPlot(bool isEmpire, bool inEmpire, bool hasOverlord) =>
            !isEmpire && !inEmpire && !hasOverlord;

        internal static bool CanInitiateNormalWar(bool isEmpire, bool inEmpire) =>
            isEmpire || !inEmpire;

        // temptedOnly：只挑有空子可乘、君主动了心的(见 WarOpening)
        public static Kingdom GetWarTarget(Kingdom pInitiatorKingdom, bool temptedOnly = false)
        {
            if (pInitiatorKingdom == null || !pInitiatorKingdom.isAlive() ||
                World.world?.wars == null) return null;
            using ListPool<Kingdom> neutral = DiplomacyHelpers.wars.getNeutralKingdoms(
                pInitiatorKingdom, false, false);
            return neutral.Where(target => IsValidModWarTarget(pInitiatorKingdom, target) &&
                                           (!temptedOnly || WarOpening.Tempts(pInitiatorKingdom, target)))
                // AI 执政的方略里先打的那国排最前(见 AiRulerBook.Aims)
                .OrderByDescending(target => AiRulerBook.Aims(pInitiatorKingdom, target))
                // 先收法理：占着本国法理城的邻国排在前面(见 DeJureAgenda)
                .ThenByDescending(target => DeJureAgenda.HasClaimOn(pInitiatorKingdom, target))
                // 其次占着本国所在帝国法理里城的
                .ThenByDescending(target => DeJureAgenda.HoldsCoreOf(pInitiatorKingdom, target))
                // 有统一倾向的文化先打同一天下的(见 UnificationDrive)
                .ThenByDescending(target => UnificationDrive.Prefers(pInitiatorKingdom, target))
                // 再就近：通达层算好后按人员走过去的成本(翻山越岭的算远)，没算好时照旧量直线(见 ConnectivitySystem.WarTargetOrder)；
                // 主力在外、边境空着的看着近些(见 WarOpening)
                .ThenBy(target => WarOpening.Order(pInitiatorKingdom, target, ConnectivitySystem.WarTargetOrder(pInitiatorKingdom, target,
                    Kingdom.distanceBetweenKingdom(pInitiatorKingdom, target))))
                .ThenBy(target => World.world.diplomacy?.getOpinion(pInitiatorKingdom, target)?.total ?? 0)
                .ThenBy(target => target.id)
                .FirstOrDefault();
        }

        private static bool IsValidModWarTarget(Kingdom initiator, Kingdom target)
        {
            // 民族统一战线期间，同一核心的各政府互不宣战(见 NationalSentimentSystem)
            if (NationalSentimentSystem.InSameUnitedFront(initiator, target)) return false;
            // 遗诏分治的兄弟之国互不征伐(见 EmpirePartitionSystem)
            if (EmpirePartitionSystem.InAmity(initiator, target)) return false;
            // 共主与共事它的部落互不征伐，共主只打不服的、脱离的(见 TribalFissionService.Bound)
            if (TribalFissionService.Bound(initiator, target)) return false;
            if (initiator?.capital == null || target?.capital == null || initiator == target ||
                !target.isAlive() ||
                !target.hasCities() || target.getAge() < SimGlobals.m.minimum_kingdom_age_for_attack ||
                !initiator.capital.reachableFrom(target.capital) && !StraitReach.Across(initiator, target))
                return false;
            double lastWarEnded = DiplomacyHelpers.diplomacy?.getRelation(initiator, target)
                ?.data?.timestamp_last_war_ended ?? -1d;
            if (lastWarEnded >= 0 &&
                Date.getYearsSince(lastWarEnded) < SimGlobals.m.minimum_years_between_wars)
                return false;
            // 草原常态：没有雄主在位的游牧政权平时只打两城以内的小国(见 SteppeOrderSystem)
            if (!SteppeOrderSystem.PeacetimeWarAllowed(initiator, target)) return false;
            // 春秋战国：周室诸侯之间可以互相征伐(春秋不得攻王畿)
            bool zhouValid = ZhouEraSystem.IsValidVassalWarTarget(initiator, target, out bool zhouHandled);
            if (zhouHandled) return zhouValid;
            if (initiator.IsEmpire()) return IsValidImperialWarTarget(initiator, target);
            Empire empire = initiator.IsInEmpire() ? initiator.GetEmpire() : null;
            if (empire != null && (target.GetGivenAllianceEmpire() == empire ||
                                   target.GetTakenAllianceEmpire() == empire)) return false;
            if (initiator.HasGivenAlliance() &&
                target == initiator.GetGivenAllianceEmpire()?.CoreKingdom &&
                !initiator.NeedToRemoveGivenAlliance()) return false;
            // 法理相连且走得通，或隔海相望(见 WarReach.WarNear)；附庸同样只打比自己弱的
            bool neighbours = WarReach.WarNear(initiator, target);
            return neighbours && WarOpening.Stronger(initiator, target, WarSituation.Power(initiator), WarSituation.Power(target)) &&
                   WarGate.CanDeclare(initiator, target);
        }

        private static bool IsValidImperialWarTarget(Kingdom initiator, Kingdom target)
        {
            if (NationalSentimentSystem.InSameUnitedFront(initiator, target)) return false;
            if (EmpirePartitionSystem.InAmity(initiator, target)) return false;
            if (TribalFissionService.Bound(initiator, target)) return false;
            if (initiator == null || target == null || initiator == target || !initiator.IsEmpire() ||
                !target.isAlive() || target.IsInSameEmpire(initiator)) return false;
            Empire empire = initiator.GetEmpire();
            if (empire == null || empire.IsArchived() || empire.isRekt() ||
                !WarReach.WarNear(initiator, target)) return false;
            if (target.GetGivenAllianceEmpire() == empire || target.GetTakenAllianceEmpire() == empire)
                return false;
            // 只打比自己弱的(国力连同各成员国比，见 WarSituation.Power)：帝国开战不再先看君主本人(见 SkipsWarPlotRulerGate)，
            // 原版挑目标那道"找比自己弱的"帝国这条路以前没有
            if (!WarOpening.Stronger(initiator, target, WarSituation.Power(initiator), WarSituation.Power(target))) return false;
            // 岁币、朝贡反方向(本帝国给对方送岁币、称臣)也不打，同盟不打(见 WarGate)
            return WarGate.CanDeclare(initiator, target);
        }

        private static bool IsWarNeededForPlot(Kingdom kingdom)
        {
            if (kingdom == null) return false;
            if (!kingdom.IsEmpire()) return DiplomacyHelpers.isWarNeeded(kingdom);
            Empire empire = kingdom.GetEmpire();
            if (empire == null || empire.IsArchived() || empire.isRekt() ||
                !kingdom.hasCities() || !kingdom.hasCapital()) return false;
            if (kingdom.data.timestamp_last_war != -1d &&
                Date.getYearsSince(kingdom.data.timestamp_last_war) <= SimGlobals.m.diplomacy_years_war_timeout)
                return false;
            // 帝国本身(核心)手上不到两场仗、没被全面侵略就可以对外开战(以前在打任何一场仗——平叛也算——都不行)；
            // 成员国各自的战事不再拖住整个帝国
            if (WarSituation.TooBusyForWar(kingdom)) return false;
            // 兵力按战时能动员的算(帝国连同各成员国)：军团模式下兵都在军团里，原版数实体士兵总是零，帝国从不谋划开战
            int warriors = empire.countWarriors();
            if (CityPopulationSystem.AbstractPopulationEnabled && empire.kingdoms_list != null)
                warriors = Math.Max(warriors, empire.kingdoms_list.Where(member => member != null && !member.isRekt())
                    .Sum(member => CityPopulationSystem.WarPotential(member)));
            return warriors > SimGlobals.m.diplomacy_years_war_min_warriors;
        }

    }
}
