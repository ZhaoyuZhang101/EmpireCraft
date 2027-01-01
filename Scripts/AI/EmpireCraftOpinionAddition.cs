using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;

namespace EmpireCraft.Scripts.AI;
public static class EmpireCraftOpinionAddition
{
    //被劫掠
    public static void init()
    {
        OpinionLibrary opl = AssetManager.opinion_library;
        // 原版按君主算的七项好感(对方君主外交、我方君主脾性、同种异种、特质相性、亚种、同族、幼主)：君主改纯数据的国
        // Kingdom.king 空着，按君主这个人照原版算法补(见 KingdomRulerBonus)
        EmpireCraft.Scripts.GeneralSystems.KingdomRulerBonus.WrapVanillaOpinion();
        // 「实力」：原版按(对方人口 − 本国人口)÷10、不封顶，人口记账后动辄几十万，这一项就上万(群友 2026-12-14 法蒂玛对拜占庭 +20448)，
        // 弱国对强国永远亲善。改按两国国力之比：强一倍 +20、封顶 +40(数值见 ConnectivityConfig.PowerRespect)
        OpinionAsset power = opl.get("opinion_power");
        if (power != null)
            power.calc = (main, target) => EmpireCraft.Scripts.GeneralSystems.ConnectivitySystem.Config.PowerRespect(
                main.GetNationalPower(), target.GetNationalPower());
        // 神力修正的好感(外交界面，见 DiplomacyActions.GodOpinion)
        opl.add(new OpinionAsset
        {
            id = "opinion_god_favor",
            translation_key = "opinion_god_favor",
            translation_key_negative = "opinion_god_disfavor",
            calc = EmpireCraft.Scripts.GeneralSystems.DiplomacyActions.GodOpinion
        });
        // 使节往来的情面(手机外交：来使答话、遣使修好，见 EnvoyBook)，随年月淡去
        opl.add(new OpinionAsset
        {
            id = "opinion_envoy_ties",
            translation_key = "opinion_envoy_ties",
            translation_key_negative = "opinion_envoy_feud",
            calc = EmpireCraft.Scripts.Terminal.EnvoyBook.Opinion
        });
        // 交给 AI 执政的国遣使馈赠(见 AiRulerBook)，随年月淡去
        opl.add(new OpinionAsset
        {
            id = "opinion_ai_gift",
            translation_key = "opinion_ai_gift",
            translation_key_negative = "opinion_ai_gift",
            calc = EmpireCraft.Scripts.GeneralSystems.AiRulerBook.GiftOpinion
        });
        // 交给 AI 执政的国离间、资助、调停留下的好恶(见 AiRulerReach)，随年月淡去
        opl.add(new OpinionAsset
        {
            id = "opinion_ai_rift",
            translation_key = "opinion_ai_favor",
            translation_key_negative = "opinion_ai_rift",
            calc = EmpireCraft.Scripts.GeneralSystems.AiRulerBook.RiftOpinion
        });
        // 来使在殿上受的待遇(见 AudienceBook)，随年月淡去
        opl.add(new OpinionAsset
        {
            id = "opinion_audience",
            translation_key = "opinion_audience",
            translation_key_negative = "opinion_audience_cold",
            calc = EmpireCraft.Scripts.GeneralSystems.AudienceBook.Opinion
        });
        // 剧本开局的旧谊、宿怨(世界地图剧本按史实设，六十年内淡去)
        opl.add(new OpinionAsset
        {
            id = "opinion_history_ties",
            translation_key = "opinion_history_ties",
            translation_key_negative = "opinion_history_feud",
            calc = EmpireCraft.Scripts.GeneralSystems.DiplomacyActions.HistoryOpinion
        });
        // 对某国称帝不服：对其帝国核心王国好感大降，二十年内逐渐恢复(武力霸权称帝降得更多)
        opl.add(new OpinionAsset
        {
            id = "opinion_empire_proclamation_grudge",
            translation_key = "opinion_empire_proclamation_grudge",
            calc = EmpireCraft.Scripts.GeneralSystems.EmpireFormationService.GetGrudgeOpinion
        });
        // 挟冕之辱：教廷对施压、开战逼冕的帝国好感下降，二十年回复(见 RealmNamingSystem.Universal)
        opl.add(new OpinionAsset
        {
            id = "opinion_coerced_coronation",
            translation_key = "opinion_coerced_coronation",
            calc = EmpireCraft.Scripts.GeneralSystems.RealmNamingSystem.CoercionOpinion
        });
        // 核威慑：对方有核则不敢轻易开战，自己有核则有恃无恐(见 NuclearDoctrineSystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_nuclear_deterrence",
            translation_key = "opinion_nuclear_deterrence",
            translation_key_negative = "opinion_nuclear_superiority",
            calc = EmpireCraft.Scripts.Compatibility.NuclearDoctrineSystem.DeterrenceOpinion
        });
        // 理念定亲疏：近代国家之间立国理念相近的亲善、相去甚远的提防、截然对立的敌视；还在激进期的革命政权，君主国都防着(见 WorldOrderSystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_ideology",
            translation_key = "opinion_ideology_kin",
            translation_key_negative = "opinion_ideology_foe",
            calc = EmpireCraft.Scripts.GeneralSystems.WorldOrderSystem.IdeologyOpinion
        });
        // 阵营：同阵营 +40，冷战的对面 −40；万国公会会员对受制裁之国 −20(见 WorldOrderSystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_world_bloc",
            translation_key = "opinion_world_bloc_ally",
            translation_key_negative = "opinion_world_bloc_rival",
            calc = EmpireCraft.Scripts.GeneralSystems.WorldOrderSystem.BlocOpinionOf
        });
        // 近代的邦交、条约、承认与旧怨(见 ModernDiplomacySystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_modern_diplomacy",
            translation_key = "opinion_modern_diplomacy_good",
            translation_key_negative = "opinion_modern_diplomacy_bad",
            calc = EmpireCraft.Scripts.GeneralSystems.ModernDiplomacySystem.OpinionOf
        });
        // 关税战：互加关税 −15，断绝通商 −25(见 TradeWarSystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_trade_war",
            translation_key_negative = "opinion_trade_war",
            calc = EmpireCraft.Scripts.GeneralSystems.TradeWarSystem.OpinionOf
        });
        // 外国资本：关键行业三成以上操在对方手里 +20；自己的产业被对方没收过(二十年内) −40(见 CompanySystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_foreign_capital",
            translation_key = "opinion_foreign_capital",
            translation_key_negative = "opinion_foreign_capital_seized",
            calc = EmpireCraft.Scripts.GeneralSystems.CompanySystem.OpinionOf
        });
        // 大家族的跨国联姻、跨境分号：联姻每对 +5、分号每家 +3，至多 +15(见 GentrySystem.OpinionOf)
        opl.add(new OpinionAsset
        {
            id = "opinion_gentry_ties",
            translation_key = "opinion_gentry_ties",
            translation_key_negative = "opinion_gentry_ties",
            calc = EmpireCraft.Scripts.GeneralSystems.GentrySystem.OpinionOf
        });
        // 移民积怨：抽走本国人口 −25、往本国驱逐人口 −40，十年(见 MigrationRelations)
        opl.add(new OpinionAsset
        {
            id = "opinion_migration_grievance",
            translation_key_negative = "opinion_migration_grievance",
            calc = EmpireCraft.Scripts.GeneralSystems.MigrationRelations.Opinion
        });
        // 本家女子被判婚姻无效，记恨二十年(见 WedlockSystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_wedlock_grievance",
            translation_key_negative = "opinion_wedlock_grievance",
            calc = EmpireCraft.Scripts.GeneralSystems.WedlockSystem.Opinion
        });
        // 比武场上结交的几国(见 ChivalrySystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_tourney",
            translation_key = "opinion_tourney",
            calc = EmpireCraft.Scripts.GeneralSystems.ChivalrySystem.Opinion
        });
        // 希腊的母邦与子邦(见 PolisSystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_mother_city",
            translation_key = "opinion_mother_city",
            calc = EmpireCraft.Scripts.GeneralSystems.PolisSystem.KinOpinion
        });
        // 东罗马禁圣像，与奉教宗的各国交恶(见 ThemeSystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_icons",
            translation_key = "opinion_icons",
            calc = EmpireCraft.Scripts.GeneralSystems.ThemeSystem.Opinion
        });
        // 纵船抢掠、争商路(见 PrivateerSystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_privateer",
            translation_key = "opinion_privateer",
            calc = EmpireCraft.Scripts.GeneralSystems.PrivateerSystem.Opinion
        });
        // 废了国王的共和国，各国君主都看不惯(见 EstatesSystem.Showdown)
        opl.add(new OpinionAsset
        {
            id = "opinion_regicide",
            translation_key = "opinion_regicide",
            calc = EmpireCraft.Scripts.GeneralSystems.EstatesSystem.Opinion
        });
        // 跨文明通好：互认称号、互不侵犯的帝国好感 +40(见 GreatPowerDiplomacy)
        opl.add(new OpinionAsset
        {
            id = "opinion_great_power_pact",
            translation_key = "opinion_great_power_pact",
            calc = EmpireCraft.Scripts.GeneralSystems.GreatPowerDiplomacy.PactOpinionOf
        });
        // 受胙：天子赐胙之国十年内对王室好感 +40(见 ZhouEraSystem.GrantZuo)
        opl.add(new OpinionAsset
        {
            id = "opinion_zhou_zuo",
            translation_key = "opinion_zhou_zuo",
            calc = EmpireCraft.Scripts.GeneralSystems.ZhouEraSystem.ZuoOpinionOf
        });
        // 会盟：当年来朝的部落与共主彼此好感 +10；屡次不朝、记为不臣的，共主对它好感 -25(见 TribalAssemblySystem)
        opl.add(new OpinionAsset
        {
            id = "opinion_tribal_assembly",
            translation_key = "opinion_tribal_assembly",
            translation_key_negative = "opinion_tribal_defiance",
            calc = EmpireCraft.Scripts.GeneralSystems.TribalAssemblySystem.OpinionOf
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_false_empire_core",
            translation_key_negative = "opinion_false_empire_core",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                if (pMain == null || pTarget == null) return 0;
                Empire claimant = pMain.GetEmpire();
                Empire legitimate = EmpireCoreManager.GetLegitimateEmpire(EmpireCoreManager.Get(claimant));
                return legitimate != null && legitimate != claimant && pTarget.GetEmpire() == legitimate
                    ? -1200 : 0;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_empire_loyalty",
            translation_key = "opinion_empire_loyalty",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (pMain.IsInSameEmpire(pTarget))
                {
                    if (!pMain.IsEmpire()&&pTarget.IsEmpire())
                    {
                        var mandate = pTarget.GetEmpire().Legitimacy;
                        result = (mandate-50)*5;
                    }
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_empire_polite",
            translation_key = "opinion_empire_polite",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (!pMain.IsInSameEmpire(pTarget))
                {
                    if (!pMain.IsInEmpire() && pTarget.IsEmpire()&&pMain.countTotalWarriors()*2<=pTarget.GetEmpire().countWarriors())
                    {
                        result = pTarget.GetEmpire().Additions.addition[OfficerPowerType.礼仪] * 5;
                    }
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_occupied_title",
            translation_key = "opinion_occupied_title",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (!pMain.IsInSameEmpire(pTarget))
                {
                    if (pMain.HasMainTitle())
                    {
                        var title = pMain.GetMainTitle();
                        var value = pTarget.cities.Intersect(title.getCities()).Count();
                        result = -(value*100);
                    }
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_different_faction",
            translation_key = "opinion_different_faction",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (pMain.IsInSameEmpire(pTarget))
                {
                    // 两国君主各自的派系按人认(君主改纯数据后 king 留空，见 KingdomRulers)
                    PersonView mainRuler = pMain.RulerPerson(), targetRuler = pTarget.RulerPerson();
                    Empire shared = pMain.GetEmpire();
                    if (RulerViews.HasFaction(mainRuler, shared) && RulerViews.HasFaction(targetRuler, shared))
                    {
                        if (RulerViews.FactionOf(mainRuler, shared) != RulerViews.FactionOf(targetRuler, shared))
                        {
                            // 前现代分封的不同派系是有限的政见分歧，不能单项压过全部正统贡献。
                            result = EmpireCraft.Scripts.GeneralSystems.ModernLegitimacy.Applies(pMain.GetEmpire()) ? -300 : -30;
                        }
                    }
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_empire_maintained",
            translation_key = "opinion_empire_maintained",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                // 保留资产 ID 以兼容旧档；旧维持标记不再提供异常的免叛好感。
                return 0;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_religion_place",
            translation_key = "opinion_religion_place",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                // 圣地只让外国景仰；同一帝国的成员对坐拥圣地的朝廷不另加(以前另加 200~300，成员永远自立不了)
                if (pMain.IsInSameEmpire(pTarget)) return result;
                if (pMain.hasReligion()&&pMain.GetRegime()!=null)
                {
                    Religion religion = pMain.religion;
                    // 教派那座城只是中心，不算圣地(见 ReligionSphere"教派与圣地")；教派占着圣地的算(见 PapacySystem.Seats)
                    if (pTarget.religion == religion && GeneralSystems.PapacySystem.HolyCity(religion) == pTarget.capital &&
                        (!GeneralSystems.ReligionSphere.IsBranch(religion) || GeneralSystems.PapacySystem.HoldsHolySite(religion)))
                    {
                        result = 100*(int)pMain.GetRegime().GetReligionLevel();
                    }
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_empire_powerful_minister`",
            translation_key_negative = "opinion_empire_powerful_minister",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (pMain.IsInSameEmpire(pTarget))
                {
                    if (!pMain.IsEmpire()&&pTarget.IsEmpire()&&(pMain.countTotalWarriors()>pMain.GetEmpire().countWarriors()- pMain.countTotalWarriors()))
                    {
                        result = -50;
                    }
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_tianming_aquire",
            translation_key_negative = "opinion_tianming_aquire",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (pMain.IsInSameEmpire(pTarget))
                {
                    if (!pMain.IsEmpire()&&pTarget.IsEmpire())
                    {
                        if (pMain.GetCorruptionRate()>0.8f&&pMain.countTotalWarriors()>=pTarget.countTotalWarriors())
                            result = -999;
                    }
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_in_same_empire",
            translation_key = "opinion_in_same_empire",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (pMain.IsInSameEmpire(pTarget))
                {
                    result = 100;
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_empire_clan_been_changed",
            translation_key = "opinion_empire_clan_been_changed",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if ( pMain.IsInEmpire()&&pTarget.IsInEmpire())
                {
                    if (!pMain.IsEmpire()&&pTarget.IsEmpire())
                    {
                        if (pMain.GetEmpire().data.original_royal_been_changed)
                        {
                            result = -200;
                        }
                    }
                }

                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_different_empire_with_other_subspecies",
            translation_key_negative = "opinion_different_empire_with_other_subspecies",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (!pMain.IsInSameEmpire(pTarget)&&pMain.IsEmpire()&&pTarget.IsEmpire()&&pMain.getSpecies()==pTarget.getSpecies()&&RulerViews.RulerId(pMain)!=RulerViews.RulerId(pTarget))
                {
                    // 同一文明势不两立；不同文明按远近相忌、通好的不忌(见 GreatPowerDiplomacy)
                    result = EmpireCraft.Scripts.GeneralSystems.GreatPowerDiplomacy.EmperorRivalry(pMain, pTarget);
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_same_empire_core",
            translation_key_negative = "opinion_same_empire_core",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (pMain == null || pTarget == null) return result;
                if (!pMain.IsEmpire() || !pTarget.IsEmpire()) return result;
                if (pMain.IsInSameEmpire(pTarget) || EmpireCraft.Scripts.GeneralSystems.VassalCourt.Tied(pMain, pTarget)) return result;
                EmpireCore mainCore = EmpireCoreManager.GetRiseCandidateCore(pMain);
                EmpireCore targetCore = EmpireCoreManager.GetRiseCandidateCore(pTarget);
                if (mainCore == null || targetCore == null) return result;
                if (mainCore.id == targetCore.id)
                {
                    result = -1200;
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_just_enfeoff",
            translation_key = "opinion_just_enfeoff",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (pMain.IsInSameEmpire(pTarget))
                {
                    if (Date.getYearsSince(pMain.GetFiedTimestamp())<=50)
                        result = 100;
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_same_ruler",
            translation_key = "opinion_same_ruler",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                long sameRulerId = RulerViews.RulerId(pMain);
                if (sameRulerId > 0 && sameRulerId == RulerViews.RulerId(pTarget))
                {
                    result = 999;
                }
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_minister_usurpation",
            translation_key_negative = "opinion_minister_usurpation",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                if (pMain == null || pTarget == null || pMain == pTarget ||
                    !pMain.IsInSameEmpire(pTarget) || !pTarget.IsEmpire()) return 0;
                return pTarget.GetEmpire()?.GetMinisterOppositionPenalty() ?? 0;
            }
        });
        // 血亲之国、被宣称(见 WesternRealm)
        opl.add(new OpinionAsset
        {
            id = "opinion_blood_kin",
            translation_key = "opinion_blood_kin",
            calc = (pMain, pTarget) => EmpireCraft.Scripts.GeneralSystems.WesternRealm.KinOpinionOf(pMain, pTarget)
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_title_claimed",
            translation_key_negative = "opinion_title_claimed",
            calc = (pMain, pTarget) => EmpireCraft.Scripts.GeneralSystems.WesternRealm.ClaimOpinionOf(pMain, pTarget)
        });
        // 宗藩之谊：宗主与称藩的藩国(见 VassalCourt)
        opl.add(new OpinionAsset
        {
            id = "opinion_suzerainty",
            translation_key = "opinion_suzerainty",
            calc = (pMain, pTarget) => EmpireCraft.Scripts.GeneralSystems.VassalCourt.TieOpinion(pMain, pTarget)
        });
        // 东西两位罗马皇帝互不承认(见 WesternSpheres)
        opl.add(new OpinionAsset
        {
            id = "opinion_two_romes",
            translation_key_negative = "opinion_two_romes",
            calc = EmpireCraft.Scripts.GeneralSystems.WesternSpheres.RomeOpinion
        });
        // 藩属自危：朝廷把别的藩属改设成行政区(见 VassalReduction)
        opl.add(new OpinionAsset
        {
            id = "opinion_vassal_alarm",
            translation_key_negative = "opinion_vassal_alarm",
            calc = (pMain, pTarget) => EmpireCraft.Scripts.GeneralSystems.VassalReduction.AlarmOpinion(pMain, pTarget)
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_local_claim_failed",
            translation_key_negative = "opinion_local_claim_failed",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                int result = 0;
                if (pMain == null || pTarget == null) return result;
                if (!pMain.IsInSameEmpire(pTarget)) return result;
                if (pMain.IsEmpire() || !pTarget.IsEmpire()) return result;
                Empire empire = pTarget.GetEmpire();
                if (empire == null) return result;
                result = -(pMain.GetLocalClaimFailedOpinion(empire) * 20);
                return result;
            }
        });
        opl.add(new OpinionAsset
        {
            id = "opinion_rebel_against_empire",
            translation_key_negative = "opinion_rebel_against_empire",
            calc = delegate (Kingdom pMain, Kingdom pTarget)
            {
                if (pMain == null || pTarget == null || pMain == pTarget || !pMain.IsEmpire()) return 0;
                Empire empire = pMain.GetEmpire();
                return pTarget.HasRebelledAgainst(empire)
                    ? EmpireSubmissionRules.RebellionOpinionPenalty
                    : 0;
            }
        });

    }
}
