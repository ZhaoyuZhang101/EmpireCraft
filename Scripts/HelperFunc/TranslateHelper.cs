using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.HelperFunc
{
    public static class TranslateHelper
    {
        public static string GetPeerageTranslate(PeeragesLevel pl)
        {
            return LM.Get("default_" + pl.ToString());
        }
        public static void LogNewEmpire(Empire empire)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.become_new_empire_log, empire.EmperorPerson.Name, empire.CoreKingdom.data.name)
            {
                color_special1 = empire.CoreKingdom.getColor().getColorText(),
                color_special2 = empire.CoreKingdom.getColor().getColorText(),
            }.add();
        }
        /// <summary>
        /// 检索所有输入字段的翻译并且拼接在一起
        /// </summary>
        /// <param name="args"></param>
        /// <returns>翻译完成并拼接的字段</returns>
        public static string TryTranslate(params string[] args)
        {
            string result = "";
            foreach (var text in args)
            {
                if (text == " " || text == ModClass.NARROW_SPACE)
                {
                    result += text;
                }
                else
                {
                    result += LM.Get(text);
                }
            }
            return result;
        }
        public static void LogministerTryAqcuireEmpire(Actor minister, Empire empire)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.minister_try_aqcuire_empire_log, minister.GetTitle(), minister.name, empire.name)
            {
                color_special1 = minister.getColor()._color_text,
                color_special2 = minister.getColor()._color_text,
                color_special3 = empire.getColor()._color_text,
            }.add();
        }

        /// <summary>
        /// 记录“大臣获封称号”
        ///     $empire$ → 帝国名
        ///     $minister$ → 大臣名
        ///     $title$ → 新称号
        /// </summary>
        public static void LogPowerfulMinisterAcquireTitle(Actor minister, Empire empire, string title)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.empire_powerful_minister_aquire_title,
                minister.data.name,
                empire.GetEmpireName(),
                title)
            {
                color_special1 = minister.kingdom.getColor()._color_text,
                color_special2 = empire.CoreKingdom.getColor()._color_text
            }.add();
        }

        public static void LogPowerfulMinisterControlsCourt(Actor minister, Empire empire)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.powerful_minister_controls_court_log,
                minister.getName(), empire.EmperorPerson.Name, empire.GetEmpireName())
            {
                color_special1 = minister.getColor()._color_text,
                color_special2 = empire.getColor()._color_text,
                color_special3 = empire.getColor()._color_text
            }.add();
        }

        public static void LogPowerfulMinisterNineBestowments(Actor minister, Empire empire, string title)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.powerful_minister_nine_bestowments_log,
                minister.getName(), title, empire.GetEmpireName())
            {
                color_special1 = minister.getColor()._color_text,
                color_special2 = minister.getColor()._color_text,
                color_special3 = empire.getColor()._color_text
            }.add();
        }

        public static void LogPowerfulMinisterUsurpation(Actor minister, Empire empire, string newEmpireName)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.powerful_minister_usurpation_log,
                minister.getName(), empire.GetEmpireName(), newEmpireName)
            {
                color_special1 = minister.getColor()._color_text,
                color_special2 = empire.getColor()._color_text,
                color_special3 = minister.getColor()._color_text
            }.add();
        }

        public static void LogEmpressDowagerInstallsSon(Actor dowager, Actor deposed, Actor son)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.empress_dowager_installs_son_log,
                dowager.getName(), deposed.getName(), son.getName())
            {
                color_special1 = dowager.getColor()._color_text,
                color_special2 = deposed.getColor()._color_text,
                color_special3 = son.getColor()._color_text
            }.add();
        }
        public static void LogCreateTitle(Kingdom kingdom, KingdomTitle title)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.king_create_title_log,
                kingdom.data.name,
                kingdom.RulerPerson().Name,
                title.data.name)
            {
                color_special1 = kingdom.getColor()._color_text,
                color_special2 = kingdom.getColor()._color_text,
                color_special3 = title.getColor()._color_text
            }.add();
        }
        public static void LogEmpireCoreAbsorbTitle(Empire empire, KingdomTitle title, EmpireCore core)
        {
            if (empire == null || title == null || core == null) return;
            new WorldLogMessage(
                EmpireCraftWorldLogLibrary.empire_core_absorb_title_log,
                empire.GetEmpireName(),
                title.data?.name ?? "",
                EmpireCoreManager.GetDisplayName(core))
            {
                color_special1 = empire.getColor()._color_text,
                color_special2 = title.getColor()._color_text,
                color_special3 = empire.getColor()._color_text
            }.RecordIntoEmpire(empire);
        }
        public static void LogEmpirePressureSurrender(Empire attacker, Empire defender, string targetName, bool cityOnly = false)
        {
            if (attacker == null || defender == null || string.IsNullOrWhiteSpace(targetName)) return;
            new WorldLogMessage(
                cityOnly ? EmpireCraftWorldLogLibrary.empire_pressure_surrender_city_log : EmpireCraftWorldLogLibrary.empire_pressure_surrender_log,
                attacker.GetEmpireName(),
                defender.GetEmpireName(),
                targetName)
            {
                color_special1 = attacker.getColor()._color_text,
                color_special2 = defender.getColor()._color_text,
                color_special3 = defender.getColor()._color_text
            }.RecordIntoEmpire(attacker);
        }
        
        // 选定接班人：只报帝国与五城以上的大国(小国换来换去刷屏)
        public static void LogKingChooseHeir(Kingdom kingdom,string relation, Actor pActor)
        {
            if (kingdom != null && pActor != null && (kingdom.IsEmpire() || kingdom.countCities() >= 5))
                new WorldLogMessage(EmpireCraftWorldLogLibrary.king_choose_heir_log,
                    (kingdom.GetKingdomName() ?? "") + (kingdom.GetOffice()?.GetName() ?? ""),
                    relation,
                    pActor.name)
                {
                    color_special1 = kingdom.getColor()._color_text,
                    color_special3 = pActor.getColor()._color_text
                }.RecordIntoEmpire(pActor.GetEmpire());
        }

        // 储君没有实体(虚拟族人，立储不落成)：照族谱的名字记，颜色用本国的
        public static void LogKingChooseHeir(Kingdom kingdom, string relation, PersonView heir)
        {
            if (heir.Body != null)
            {
                LogKingChooseHeir(kingdom, relation, heir.Body);
                return;
            }
            if (kingdom != null && heir.Alive && (kingdom.IsEmpire() || kingdom.countCities() >= 5))
                new WorldLogMessage(EmpireCraftWorldLogLibrary.king_choose_heir_log,
                    (kingdom.GetKingdomName() ?? "") + (kingdom.GetOffice()?.GetName() ?? ""),
                    relation,
                    heir.Name)
                {
                    color_special1 = kingdom.getColor()._color_text,
                    color_special3 = kingdom.getColor()._color_text
                }.RecordIntoEmpire(kingdom.GetEmpire());
        }

        public static void LogProvinceChangeToKingdom(Kingdom province, string name)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.province_change_to_kingdom_log,
                province.data.name,
                name
                )
            {
                color_special1 = province.getColor()._color_text,
                color_special2 = province.getColor()._color_text

            }.RecordIntoEmpire();
        }
        public static void LogMinisterSelectEmpire(Empire empire, OfficeObject office, Kingdom kingdom, Actor actor)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.minister_select_emperor_log,
                empire.data.name,
                (office?.GetOfficeName(kingdom)??"")+" "+actor.data.name
                )
            {
                color_special1 = empire.getColor()._color_text,
                color_special2 = actor.getColor()._color_text

            }.RecordIntoEmpire(empire);
        }
        public static string GetEmpireHistoryFormatedText(this WorldLogMessage pMessage)
        {
            WorldLogAsset asset = pMessage.getAsset();
            string localeId;
            if (asset.random_ids > 0)
            {
                int pIndex = pMessage.timestamp % asset.random_ids + 1;
                localeId = asset.getLocaleID(pIndex);
            }
            else
                localeId = asset.getLocaleID();
            string text = LocalizedTextManager.getText(localeId);
            if (asset.text_replacer != null)
                asset.text_replacer(pMessage, ref text);
            return text.ColorString(pColor:asset.color);
        }
        // 系统事件：发一条世界消息（不再弹屏幕中央提示）。记入史书由调用方负责——大部分调用点
        // 在此之前已经 RecordHistory 过了，这里不重复记录。
        // 世界日志里的事件也写进这国所属帝国的史书(已经写过同一句的不重复写；独立王国没有史书)
        public static void LogEventMessage(string content, Kingdom kingdom = null)
        {
            // 进史书的：屏幕提示只上帝国、大国的(见 ScreenFeedPatch)
            Log(content, kingdom, EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.Level.History);
            if (string.IsNullOrWhiteSpace(content) || kingdom?.data == null || kingdom.isRekt()) return;
            EmpireCraft.Scripts.Layer.Empire empire = kingdom.GetEmpire();
            if (empire?.data != null && !empire.isRekt()) empire.RecordHistory(directContent: content);
        }

        // 只进世界日志、不进史书：太频繁的事(市场缺货、发现矿藏、任命统帅、理念传播之类)。
        // 同一句话三年内只报一次(世界提示刷屏的多是同一件事反复报)
        private const float RepeatYears = 3f;
        private static readonly Dictionary<string, double> LastLogged = new();

        public static void LogEventOnly(string content, Kingdom kingdom = null) =>
            Log(content, kingdom, EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.Level.Minor);

        // 不论哪国都上屏的大事
        public static void LogMajor(string content, Kingdom kingdom = null) =>
            Log(content, kingdom, EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.Level.Major);

        private static void Log(string content, Kingdom kingdom, EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.Level level)
        {
            if (string.IsNullOrWhiteSpace(content)) return;
            content = GeneralSystems.KingWording.Of(kingdom, content);
            double now = World.world.getCurWorldTime();
            if (LastLogged.TryGetValue(content, out double last) && now >= last && Date.getYearsSince(last) < RepeatYears) return;
            if (LastLogged.Count > 2000) LastLogged.Clear();
            LastLogged[content] = now;
            EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.Pending = level;
            EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.PendingKingdom = kingdom;
            try
            {
                new WorldLogMessage(EmpireCraftWorldLogLibrary.empirecraft_event_log, content)
                {
                    // 记下是哪国的事：纪事页的「所在」图按它标
                    kingdom = kingdom?.data != null && !kingdom.isRekt() ? kingdom : null,
                    color_special1 = kingdom != null && !kingdom.isRekt()
                        ? kingdom.getColor()._color_text
                        : Toolbox.color_log_good
                }.add();
            }
            finally
            {
                EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.Pending = EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.Level.None;
                EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.PendingKingdom = null;
            }
        }

        public static void RecordIntoEmpire(this WorldLogMessage worldLog, Empire pEmpire = null)
        {
            // 藩国的句子要改称王的，改好了当普通大事发(见 KingWording)
            if (pEmpire?.data != null && GeneralSystems.VassalCourt.IsCourt(pEmpire))
            {
                string text = worldLog.GetEmpireHistoryFormatedText(), king = GeneralSystems.KingWording.Of(pEmpire, text);
                if (king != text)
                {
                    Log(king, pEmpire.CoreKingdom, EmpireCraft.Scripts.GamePatches.ScreenFeedPatch.Level.History);
                    return;
                }
            }
            worldLog.add();
        }
        public static void RecordNationalHistoryIntoEmpire(this WorldLogMessage worldLog, Empire empire,
            Actor actor = null, Kingdom kingdom = null)
        {
            worldLog.add();
            empire?.RecordHistory(directContent: worldLog.GetEmpireHistoryFormatedText(),
                actorId: actor?.id ?? -1L, kingdomId: kingdom?.id ?? -1L);
        }
        // 按人记(皇帝、国君可以没有实体，见 KingdomRulers)：纪事里只记这个人的编号
        public static void RecordNationalHistoryIntoEmpire(this WorldLogMessage worldLog, Empire empire,
            PersonView person, Kingdom kingdom = null)
        {
            worldLog.add();
            empire?.RecordHistory(directContent: worldLog.GetEmpireHistoryFormatedText(),
                actorId: person.Id, kingdomId: kingdom?.id ?? -1L);
        }
        // 爵位名：人物身上记的是"文化_peerages_N"，没有这个文化专门叫法的退回默认叫法(default_peerages_N)；
        // 以前直接取，没有的就在日志里报缺字(Huaxia_peerages_6)
        public static string PeerageName(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return "";
            if (LM.Has(key)) return LM.Get(key);
            int at = key.LastIndexOf("peerages_", StringComparison.Ordinal);
            string fallback = at >= 0 ? "default_" + key.Substring(at) : null;
            return fallback != null && LM.Has(fallback) ? LM.Get(fallback) : "";
        }
        public static void LogHonoraryPeerageGranted(Actor actor, Empire empire, string peerageKey)
        {
            LogPeerageGranted(actor, empire, LM.Get(peerageKey));
        }
        // 授爵、袭爵日志里的人：本帝国的封君只写人名——爵位就是他的封国，再冠上国名官称就成了"册封坚昆王某某为坚昆王"
        private static string PeerageLogName(Actor actor, Empire empire)
        {
            Kingdom realm = EmpireCraft.Scripts.GeneralSystems.KingdomRulers.RealmOf(actor);
            return realm != null && actor.IsRulerPerson() && realm.GetEmpire() == empire
                ? GetBaseActorLogName(actor)
                : GetActorFullLogName(actor);
        }
        public static void LogPeerageGranted(Actor actor, Empire empire, string titleName)
        {
            if (actor == null || empire == null) return;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.honorary_peerage_granted_log,
                empire.GetEmpireFullName(), PeerageLogName(actor, empire), titleName)
            {
                color_special1 = empire.CoreKingdom.getColor()._color_text,
                color_special2 = actor.getColor()._color_text,
                color_special3 = empire.CoreKingdom.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(empire, actor);
            actor.RecordPersonalHistory(string.Format(LM.Get("personal_history_peerage_granted"),
                empire.GetEmpireFullName(), titleName), relatedActorId: empire.EmperorPerson.Id);
            EmpireCraft.Scripts.GeneralSystems.PrinceLineage.NoteGrant(actor, titleName);
        }
        public static void LogHonoraryPeerageInherited(Actor heir, Actor predecessor, Empire empire, string peerageKey)
        {
            LogPeerageInherited(heir, empire, LM.Get(peerageKey), predecessor?.GetPersonalIdentity(),
                predecessor?.id ?? -1L, predecessor?.getName());
        }
        public static void LogPeerageInherited(Actor heir, Empire empire, string titleName,
            PersonalClanIdentity predecessor, long predecessorId, string predecessorName)
        {
            if (heir == null || empire == null) return;
            predecessorName = predecessor?.name ?? predecessorName ?? "";
            new WorldLogMessage(EmpireCraftWorldLogLibrary.honorary_peerage_inherited_log,
                PeerageLogName(heir, empire), predecessorName,
                $"{titleName} ({empire.GetEmpireFullName()})")
            {
                color_special1 = heir.getColor()._color_text,
                color_special2 = empire.CoreKingdom.getColor()._color_text,
                color_special3 = empire.CoreKingdom.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(empire, heir);
            heir.RecordPersonalHistory(string.Format(LM.Get("personal_history_peerage_inherited"),
                titleName, predecessorName), relatedActorId: predecessorId,
                relatedPersonalIdentityId: predecessor?.id ?? -1L);
        }
        // 判决上公屏(独立王国也报，2026-11 起)。犯人的名号、颜色、上不上公屏在立案时记下(施刑后罢了官、伏了诛也照原样写)；
        // 卷宗、前科在这里补记(揭发罪行的计谋自己施刑，见 EmpireLawSystem.FinishCase)
        public static void LogLawEnforcement(LawEnforcementContext context)
        {
            if (context == null) return;
            EmpireLawSystem.FinishCase(context);

            Actor actor = context.Actor;
            Kingdom kingdom = context.Kingdom;
            // 没有实体的犯人(纯净地图下的数据官员等，见 EmpireLawSystem.ExecuteVirtual)：名号、上不上公屏立案时已记下
            bool virtualSubject = actor == null && context.Virtual;
            if (actor == null && !virtualSubject || kingdom == null || kingdom.isRekt()) return;
            Empire empire = kingdom.GetEmpire();
            // 立案时没记(旧的调用方自己拼的案情)就按现在的身份判断
            bool broadcast = virtualSubject ? context.Broadcast
                : string.IsNullOrEmpty(context.ActorLogName) ? ShouldBroadcastLawActor(actor) : context.Broadcast;
            if (!broadcast) return;

            string actorName = !string.IsNullOrEmpty(context.ActorLogName) ? context.ActorLogName
                : virtualSubject ? context.ActorName ?? "" : GetActorFullLogName(actor);
            string crimeDetailText = GetLawCrimeDetailText(context.LawName, context.CrimeDate);
            string reason = EmpireLawSystem.GetReasonText(context.ReasonKey);
            if (!string.IsNullOrEmpty(reason)) crimeDetailText = string.Format(LM.Get("empire_law_crime_with_reason"), crimeDetailText, reason);
            string punishmentText = GetPunishmentText(context);
            UnityEngine.Color kingdomColor = kingdom.getColor()._color_text;
            WorldLogMessage worldLog = new WorldLogMessage(
                EmpireCraftWorldLogLibrary.empire_law_enforced_log,
                actorName,
                crimeDetailText,
                punishmentText)
            {
                color_special1 = context.ActorColorText ?? kingdomColor,
                color_special2 = kingdomColor,
                color_special3 = kingdomColor
            };

            if (empire != null && !virtualSubject && ShouldRecordLawEnforcementHistory(actor, empire))
            {
                worldLog.RecordIntoEmpire(empire);
                return;
            }

            worldLog.add();
        }

        public static void LogLawArrest(Actor actor, Kingdom kingdom, string crimeName, string crimeDate)
        {
            if (actor == null || kingdom == null) return;

            Empire empire = kingdom.GetEmpire();
            if (!ShouldBroadcastLawActor(actor)) return;

            string actorName = GetActorFullLogName(actor);

            WorldLogMessage worldLog = new WorldLogMessage(
                EmpireCraftWorldLogLibrary.empire_law_arrest_log,
                actorName,
                string.IsNullOrEmpty(crimeDate) ? Date.getDate(World.world.getCurWorldTime()) : crimeDate,
                EmpireLawSystem.LocalizeCrimeName(crimeName))
            {
                color_special1 = actor.getColor()._color_text,
                color_special2 = kingdom.getColor()._color_text,
                color_special3 = kingdom.getColor()._color_text
            };

            if (empire != null && ShouldRecordLawEnforcementHistory(actor, empire))
            {
                worldLog.RecordIntoEmpire(empire);
                return;
            }

            worldLog.add();
        }

        // 所施刑罚；减等、赎罪、开释、从重另注结果与缘由(八议、赎金、时代废刑……)
        private static string GetPunishmentText(LawEnforcementContext context)
        {
            if (context == null) return LM.Get("empire_law_default_punishment");
            List<PunishmentLevel> applied = (context.AppliedPunishments ?? new List<PunishmentLevel>())
                .Where(p => p != PunishmentLevel.无罪).ToList();
            string text = applied.Count > 0
                ? EmpireLawSystem.GetPunishmentsText(applied)
                : context.CaseRecorded ? EmpireLawSystem.GetOutcomeName(context.Outcome) : LM.Get("empire_law_default_punishment");
            if (!context.CaseRecorded || context.Outcome == LawCaseOutcome.定罪) return text;
            var notes = (context.Notes ?? new List<string>()).Select(EmpireLawSystem.FormatNote)
                .Where(note => !string.IsNullOrEmpty(note)).ToList();
            string outcome = EmpireLawSystem.GetOutcomeName(context.Outcome);
            if (notes.Count == 0) return applied.Count == 0 ? outcome : string.Format(LM.Get("empire_law_punishment_with_outcome"), text, outcome);
            string detail = string.Format(LM.Get("empire_law_outcome_detail"), outcome, string.Join(LM.Get("law_list_separator"), notes));
            return applied.Count == 0 ? detail : string.Format(LM.Get("empire_law_punishment_with_outcome"), text, detail);
        }

        private static string GetLawCrimeDetailText(string crimeName, string crimeDate)
        {
            string localizedCrimeName = GetTemporaryFactionCrimeText(crimeName);
            string templateKey = string.IsNullOrWhiteSpace(crimeDate)
                ? "empire_law_crime_detail_without_date"
                : "empire_law_crime_detail_with_date";
            string template = LM.Get(templateKey);
            if (string.IsNullOrWhiteSpace(template) || template == templateKey)
            {
                return string.IsNullOrWhiteSpace(crimeDate)
                    ? localizedCrimeName
                    : $"{crimeDate} {localizedCrimeName}";
            }

            return template
                .Replace("$date$", crimeDate ?? "")
                .Replace("$crime$", localizedCrimeName ?? "");
        }

        public static bool ShouldBroadcastLawActor(Actor actor)
        {
            if (actor == null || actor.isRekt())
            {
                return false;
            }

            if (actor.IsEmperorPerson())
            {
                return false;
            }

            return actor.isOfficer() || actor.IsOnOffice() || actor.GetOffice() != null || actor.IsRulerPerson() || actor.HasTitle() || actor.isCityLeader();
        }

        public static string GetPunishmentName(PunishmentLevel punishment) => EmpireLawSystem.GetPunishmentName(punishment);

        private static bool ShouldRecordLawEnforcementHistory(Actor actor, Empire empire)
        {
            if (actor == null || empire == null) return false;

            if (actor.isOfficer() || actor.IsOnOffice() || actor.GetOffice() != null)
            {
                return true;
            }

            if (actor.IsEmperorPerson() || actor.IsRulerPerson() || actor.HasTitle())
            {
                return true;
            }

            // 皇族按人认(没有实体的皇帝照族谱身份取宗族，见 KingdomRulers)
            SpecificClan imperialClan = empire.EmperorPerson.Identity?._specificClan;
            if (actor.HasSpecificClan() && imperialClan != null)
            {
                return actor.GetSpecificClan() == imperialClan;
            }

            return false;
        }
        public static void LogOfficerJoinFaction(OfficeObject office, Actor pActor, FixedFaction faction)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.officer_join_faction,
                office?.GetOfficeName() ?? "",
                pActor.name,
                faction.Name
            )
            {
                color_special1 = pActor.getColor()._color_text,
                color_special2 = pActor.getColor()._color_text,
                color_special3 = pActor.getColor()._color_text

            }.RecordIntoEmpire(faction.Empire);
        }

        private static WorldLogMessage CreateTemporaryFactionMessage(WorldLogAsset asset, Empire empire, string pSpecial1, string pSpecial2 = "", string pSpecial3 = "")
        {
            return new WorldLogMessage(asset, pSpecial1, pSpecial2, pSpecial3)
            {
                color_special1 = empire?.CoreKingdom?.getColor()?._color_text ?? Toolbox.color_log_good,
                color_special2 = empire?.CoreKingdom?.getColor()?._color_text ?? Toolbox.color_log_good,
                color_special3 = empire?.CoreKingdom?.getColor()?._color_text ?? Toolbox.color_log_good
            };
        }

        // 按帝国换称呼的诉求名(华夏原始政体：索取皇位 → 争为共主，见 DynastyNaming.Term)
        public static string GetTemporaryFactionClaimText(TemporaryFactionType claimType, Empire empire)
        {
            string baseKey = $"temporary_faction_claim_{(int)claimType}";
            string key = EmpireCraft.Scripts.GeneralSystems.DynastyNaming.Term(empire, baseKey);
            if (key.EndsWith("_huaxia_origin", StringComparison.Ordinal)) return LM.Get(key);
            // 诉求按帝国的文化线换说法(西方不叫推行三省六部、屯田实边……见 CultureDoctrines)，机制不变
            string cultureKey = CultureDoctrines.Key(baseKey, CultureDoctrines.CultureOf(empire));
            return cultureKey != baseKey ? LM.Get(cultureKey) : GetTemporaryFactionClaimText(claimType);
        }

        // 史书、朝局纪事里的诉求名：按帝国的文化线(诉求名记的是枚举名)
        public static string GetTemporaryFactionClaimText(string claimName, Empire empire) =>
            empire != null && Enum.TryParse(claimName, out TemporaryFactionType claimType)
                ? GetTemporaryFactionClaimText(claimType, empire)
                : GetTemporaryFactionClaimText(claimName);

        public static string GetTemporaryFactionClaimText(TemporaryFactionType claimType)
        {
            string fallback = claimType.ToString();
            string key = $"temporary_faction_claim_{(int)claimType}";
            string localized = LM.Get(key);
            if (!string.IsNullOrWhiteSpace(localized) && !string.Equals(localized, key, StringComparison.Ordinal))
            {
                return localized;
            }

            return GetTemporaryFactionClaimText(fallback);
        }

        public static string GetTemporaryFactionClaimText(string claimName)
        {
            if (string.IsNullOrWhiteSpace(claimName))
            {
                return "";
            }

            if (Enum.TryParse(claimName, out TemporaryFactionType claimType))
            {
                string key = $"temporary_faction_claim_{(int)claimType}";
                string localizedByStableKey = LM.Get(key);
                if (!string.IsNullOrWhiteSpace(localizedByStableKey) &&
                    !string.Equals(localizedByStableKey, key, StringComparison.Ordinal))
                {
                    return localizedByStableKey;
                }
            }

            string localized = LM.Get(claimName);
            return !string.IsNullOrEmpty(localized) && localized != claimName ? localized : claimName;
        }

        private static string GetTemporaryFactionCrimeText(string crimeName)
        {
            if (string.IsNullOrWhiteSpace(crimeName))
            {
                return "";
            }

            // 罪名(枚举名或律法表的中文名)换成本地化的罪名；其余照旧按本地化键查
            string lawName = EmpireLawSystem.LocalizeCrimeName(crimeName);
            if (lawName != crimeName) return lawName;
            if (!LM.Has(crimeName)) return crimeName;
            string localized = LM.Get(crimeName);
            return !string.IsNullOrEmpty(localized) && localized != crimeName ? localized : crimeName;
        }

        private static string GetBaseActorLogName(Actor actor)
        {
            if (actor == null)
            {
                return "";
            }

            string actorName = actor.getName();
            if (string.IsNullOrWhiteSpace(actorName))
            {
                actorName = actor.name;
            }

            return actorName ?? "";
        }

        private static string GetActorLogOfficeName(Actor actor)
        {
            if (actor == null)
            {
                return "";
            }

            OfficeObject office = actor.GetOffice();
            if (office != null)
            {
                // 国君、城主的 GetOfficeName 只有地名，日志里成了"复州县殳和勇"：取带官名的全称
                string officeName = office.meta_object?.meta_type is MetaType.Kingdom or MetaType.City
                    ? office.GetName(office.meta_object)
                    : office.GetOfficeName(office.meta_object);
                if (!string.IsNullOrWhiteSpace(officeName))
                {
                    return officeName;
                }
            }

            string title = actor.GetTitle();
            return string.IsNullOrWhiteSpace(title) ? "" : title;
        }

        private static string FormatActorFullLogName(string officeName, string actorName)
        {
            if (string.IsNullOrWhiteSpace(actorName))
            {
                return officeName ?? "";
            }

            if (string.IsNullOrWhiteSpace(officeName))
            {
                return actorName;
            }

            string template = LM.Get("log_actor_full_name_format");
            if (string.IsNullOrWhiteSpace(template) || template == "log_actor_full_name_format")
            {
                return officeName + " " + actorName;
            }

            return template
                .Replace("$office$", officeName)
                .Replace("$actor$", actorName);
        }

        public static string GetActorFullLogName(Actor actor)
        {
            if (actor == null)
            {
                return "";
            }

            return FormatActorFullLogName(GetActorLogOfficeName(actor), GetBaseActorLogName(actor));
        }

        public static string GetTemporaryFactionTargetText(MetaType targetType, long targetId)
        {
            if (targetId < 0)
            {
                return null;
            }

            switch (targetType)
            {
                case MetaType.Kingdom:
                    return World.world?.kingdoms?.get(targetId)?.GetKingdomName();
                case MetaType.City:
                    return World.world?.cities?.get(targetId)?.GetCityName();
                case MetaType.Religion:
                    return World.world?.religions?.get(targetId)?.data?.name;
                case MetaType.Unit:
                {
                    // 目标还没落成(族谱里的人，见 TemporaryFaction.DefersUnitTarget)：编号是人物表编号，照人物视图取名
                    Actor actor = World.world?.units?.get(targetId);
                    if (actor?.data != null && !actor.isRekt()) return GetActorFullLogName(actor);
                    PersonView person = PersonView.Of(targetId, -1L);
                    return person.Exists ? person.Name : "";
                }
                case MetaType.None:
                    return null;
                default:
                    if (targetType == MetaTypeExtension.KingdomTitle)
                    {
                        return ModClass.KINGDOM_TITLE_MANAGER.get(targetId)?.data?.name;
                    }

                    return null;
            }
        }

        public static void LogTemporaryFactionPreparing(Empire empire, string claimName, string targetName = null, string crimeName = null)
        {
            if (empire == null || string.IsNullOrWhiteSpace(claimName))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(crimeName) && !string.IsNullOrWhiteSpace(targetName))
            {
                CreateTemporaryFactionMessage(EmpireCraftWorldLogLibrary.temporary_faction_prepare_crime_log, empire,
                    targetName,
                    GetTemporaryFactionCrimeText(crimeName),
                    GetTemporaryFactionClaimText(claimName, empire)).RecordIntoEmpire(empire);
                return;
            }

            var asset = string.IsNullOrWhiteSpace(targetName)
                ? EmpireCraftWorldLogLibrary.temporary_faction_prepare_no_target_log
                : EmpireCraftWorldLogLibrary.temporary_faction_prepare_log;

            CreateTemporaryFactionMessage(asset, empire,
                empire.GetEmpireName() ?? empire.data?.name ?? "",
                GetTemporaryFactionClaimText(claimName, empire),
                targetName ?? "").RecordIntoEmpire(empire);
        }

        public static void LogTemporaryFactionSucceeded(Empire empire, string claimName, string targetName = null,
            string crimeName = null, string outcome = null)
        {
            if (empire == null || string.IsNullOrWhiteSpace(claimName))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(outcome))
            {
                CreateTemporaryFactionMessage(EmpireCraftWorldLogLibrary.temporary_faction_success_outcome_log,
                    empire, empire.GetEmpireName() ?? empire.data?.name ?? "",
                    GetTemporaryFactionClaimText(claimName, empire), outcome)
                    .RecordNationalHistoryIntoEmpire(empire, empire.EmperorPerson);
                return;
            }

            if (!string.IsNullOrWhiteSpace(crimeName) && !string.IsNullOrWhiteSpace(targetName))
            {
                CreateTemporaryFactionMessage(EmpireCraftWorldLogLibrary.temporary_faction_success_crime_log, empire,
                    targetName,
                    GetTemporaryFactionCrimeText(crimeName),
                    GetTemporaryFactionClaimText(claimName, empire)).RecordIntoEmpire(empire);
                return;
            }

            var asset = string.IsNullOrWhiteSpace(targetName)
                ? EmpireCraftWorldLogLibrary.temporary_faction_success_no_target_log
                : EmpireCraftWorldLogLibrary.temporary_faction_success_log;

            CreateTemporaryFactionMessage(asset, empire,
                empire.GetEmpireName() ?? empire.data?.name ?? "",
                GetTemporaryFactionClaimText(claimName, empire),
                targetName ?? "").RecordIntoEmpire(empire);
        }

        public static void LogTemporaryFactionFailed(Empire empire, string claimName, string targetName = null, string crimeName = null)
        {
            if (empire == null || string.IsNullOrWhiteSpace(claimName))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(crimeName) && !string.IsNullOrWhiteSpace(targetName))
            {
                CreateTemporaryFactionMessage(EmpireCraftWorldLogLibrary.temporary_faction_failed_crime_log, empire,
                    targetName,
                    GetTemporaryFactionCrimeText(crimeName),
                    GetTemporaryFactionClaimText(claimName, empire)).RecordIntoEmpire(empire);
                return;
            }

            var asset = string.IsNullOrWhiteSpace(targetName)
                ? EmpireCraftWorldLogLibrary.temporary_faction_failed_no_target_log
                : EmpireCraftWorldLogLibrary.temporary_faction_failed_log;

            CreateTemporaryFactionMessage(asset, empire,
                empire.GetEmpireName() ?? empire.data?.name ?? "",
                GetTemporaryFactionClaimText(claimName, empire),
                targetName ?? "").RecordIntoEmpire(empire);
        }

        public static void LogTemporaryFactionOfficialFall(Empire empire, Actor actor, string crimeName)
        {
            if (empire == null || actor == null || string.IsNullOrWhiteSpace(crimeName))
            {
                return;
            }

            new WorldLogMessage(EmpireCraftWorldLogLibrary.temporary_faction_official_fall_log,
                actor.getName(),
                EmpireLawSystem.LocalizeCrimeName(crimeName))
            {
                color_special1 = actor.getColor()._color_text,
                color_special2 = empire.CoreKingdom?.getColor()?._color_text ?? Toolbox.color_log_warning,
            }.RecordIntoEmpire(empire);
        }

        public static void LogTemporaryFactionReduceFeudatory(Empire empire, Kingdom kingdom)
        {
            if (empire == null || kingdom == null) return;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.temporary_faction_reduce_feudatory_log,
                kingdom.GetKingdomName())
            {
                color_special1 = kingdom.getColor()._color_text
            }.RecordIntoEmpire(empire);
        }

        public static void LogTemporaryFactionRevokeWarRight(Empire empire, Kingdom kingdom)
        {
            if (empire == null || kingdom == null) return;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.temporary_faction_revoke_war_right_log,
                kingdom.GetKingdomName())
            {
                color_special1 = kingdom.getColor()._color_text
            }.RecordIntoEmpire(empire);
        }

        public static void LogTemporaryFactionRevokeMilitaryRegion(Empire empire, Kingdom kingdom)
        {
            if (empire == null || kingdom == null) return;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.temporary_faction_revoke_military_region_log,
                kingdom.GetKingdomName())
            {
                color_special1 = kingdom.getColor()._color_text
            }.RecordIntoEmpire(empire);
        }

        public static void LogTemporaryFactionRaiseTax(Empire empire)
        {
            if (empire == null) return;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.temporary_faction_raise_tax_log,
                empire.GetEmpireName() ?? empire.data?.name ?? "")
            {
                color_special1 = empire.CoreKingdom?.getColor()?._color_text ?? Toolbox.color_log_warning,
            }.RecordIntoEmpire(empire);
        }

        public static void LogOccupationCaptureEvent(Actor capturer, Actor victim, string resultLocaleKey, Empire empire = null)
        {
            if (victim == null) return;
            string capturerName = GetActorFullLogName(capturer);
            if (string.IsNullOrWhiteSpace(capturerName))
            {
                capturerName = capturer?.getName() ?? "";
            }

            string victimName = GetActorFullLogName(victim);
            string resultText = LM.Get(resultLocaleKey);
            if (string.IsNullOrWhiteSpace(resultText) || resultText == resultLocaleKey)
            {
                resultText = resultLocaleKey;
            }

            new WorldLogMessage(EmpireCraftWorldLogLibrary.occupation_capture_event_log,
                capturerName,
                victimName,
                resultText)
            {
                color_special1 = capturer?.getColor()._color_text ?? Toolbox.color_log_good,
                color_special2 = victim.getColor()._color_text,
                color_special3 = victim.kingdom?.getColor()._color_text ?? Toolbox.color_log_warning
            }.RecordIntoEmpire(empire);
        }
        
        public static void LogOfficerBecomeFactionLeader(Actor pActor, FixedFaction faction) =>
            LogOfficerBecomeFactionLeader(pActor.getName(), faction);

        // 按名字记(纯净地图下首领可以没有实体，见 FixedFaction.SetLeader(PersonView))
        public static void LogOfficerBecomeFactionLeader(string name, FixedFaction faction)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.officer_become_faction_leader,
                name,
                faction.Name
            )
            {
                color_special1 = new Color(1f, 0, 0.5f),
                color_special2 = new Color(0.7f, 0.0f, 0.9f),

            }.RecordIntoEmpire(faction.Empire);
        }
        public static void LogNewJingShi(Empire empire, Actor pActor)
        {
            // 近代国家(连同立宪君主国)的科举就是常规的公务员考试：照常选拔官员，但不再发"殿试已毕、授进士第"的世界提示
            // 没有科举的文化(暹罗、波斯……)也只按常规选拔官员，不说"殿试"
            if (pActor == null || !EmpireCraft.Scripts.GeneralSystems.ExamSystem.HasPalaceExam(empire)) return;

            new WorldLogMessage(EmpireCraftWorldLogLibrary.new_jingshi_log,
                empire.data.name,
                pActor.data.name
                )
            {
                color_special1 = empire.CoreKingdom.getColor()._color_text,
                color_special2 = empire.CoreKingdom.getColor()._color_text

                }.RecordNationalHistoryIntoEmpire(pActor.GetEmpire(), pActor);
        }
        public static void LogDestroyTitle(Kingdom kingdom, KingdomTitle title)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.destroy_title_log,
                kingdom.RulerPerson().Name,
                title.data.name)
            {
                color_special1 = kingdom.getColor()._color_text,
                color_special2 = title.getColor()._color_text

            }.add();
        }
        public static void LogKingdomAcquireTitle(Kingdom attacker, Kingdom defender, KingdomTitle title)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.history_kingdom_attack_for_title,
                attacker.data.name,
                defender.data.name,
                title.data.name)
            {
                color_special1 = attacker.getColor()._color_text,
                color_special2 = defender.getColor()._color_text,
                color_special3 = title.getColor()._color_text

            }.RecordIntoEmpire(attacker.GetEmpire());
        }
        public static void LogReligionWarTransfer(City city, Religion religion)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.religion_war_transfer_log,
                city.data.name,religion.data.name
                )
            {
                color_special1 = city.getColor()._color_text,
                color_special2 = religion.getColor()._color_text

            }.add();
        }
        public static void LogOfficeMove(Actor actor, PeerageType type, int officeLevel)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.官员品级调动,
                actor.data.name, LM.Get($"Huaxia_honoraryofficial_{type.ToString()}_{officeLevel}"), ""+(officeLevel+1)
                )
            {
                color_special1 = actor.getColor()._color_text,
                color_special2 = actor.getColor()._color_text,
                color_special3 = actor.getColor()._color_text

            }.RecordIntoEmpire();
        }
        public static void LogControlledEmpire(Actor actor, Empire empire)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.cotrolled_country_log,
                actor.data.name,
                empire.data.name
                )
            {
                color_special1 = empire.getColor()._color_text,
                color_special2 = empire.getColor()._color_text

            }.add();
        }
        public static void LogJoinEmpireWar(Kingdom kingdom, Empire empire)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.join_empire_war_log,
                kingdom.data.name,
                empire.data.name
                )
            {
                color_special1 = kingdom.getColor()._color_text,
                color_special2 = empire.getColor()._color_text

            }.RecordNationalHistoryIntoEmpire(empire);
        }
        public static void LogEmpireJoinWar(Empire empire, Kingdom kingdom)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.join_empire_war_log,
                empire.data.name,
                kingdom.data.name
                )
            {
                color_special1 = empire.getColor()._color_text,
                color_special2 = kingdom.getColor()._color_text

            }.RecordNationalHistoryIntoEmpire(empire);
        }
        public static void LogJoinReligionWar(Kingdom kingdom, Religion religion)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.join_religion_war_log,
                kingdom.data.name,
                religion.data.name
                )
            {
                color_special1 = kingdom.getColor()._color_text,
                color_special2 = religion.getColor()._color_text

            }.RecordIntoEmpire(kingdom.GetEmpire());
        }
        public static void LogJoinRebellionWar(Kingdom joiner, Kingdom beginner, Empire empire)
        {
            if (joiner?.data == null || beginner?.data == null || empire == null ||
                EmpireCraftWorldLogLibrary.join_rebellion_war_log == null) return;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.join_rebellion_war_log,
                joiner.data.name,
                beginner.data.name
                )
            {
                color_special1 = joiner.getColor()._color_text,
                color_special2 = beginner.getColor()._color_text

            }.RecordNationalHistoryIntoEmpire(empire);
        }
        public static void LogOfficerBuildSpecificClan(Actor actor, SpecificClan sc)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.officer_build_specific_clan,
                actor.name,
                sc.name
                )
            {
                location = actor.current_position,
                color_special1 = actor.kingdom.getColor()._color_text,
                color_special2 = actor.clan.getColor()._color_text

            }.add();
        }
        public static void LogKingdomChangeCapitalToTitle(Kingdom kingdom,KingdomTitle title)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.history_kingdom_change_capital_to_title,
                kingdom.data.name,
                title.data.name,
                kingdom.capital.data.name)
            {
                color_special1 = kingdom.getColor()._color_text,
                color_special2 = title.getColor()._color_text,
                color_special3 = kingdom.getColor()._color_text

            }.RecordIntoEmpire(kingdom.GetEmpire());
        }
        public static void LogKingdomJoinEmpire(Kingdom kingdom,Empire empire)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.history_kingdom_join_empire,
                kingdom.data.name,
                empire.data.name)
            {
                color_special1 = kingdom.getColor()._color_text,
                color_special2 = empire.getColor()._color_text

            }.RecordNationalHistoryIntoEmpire(empire);
        }
        public static void LogNewEmperor(Actor emperor, City city, string year_name, bool isNew = false)
        {
            if (emperor == null || emperor.data == null || emperor.kingdom == null || city == null) return;
            var empire = emperor.GetEmpire();
            if (empire?.data == null) return;
            if (LogNewHeadOfState(emperor, city, empire, isNew)) return;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.history_new_emperor,
                emperor.data.name,
                city.GetCityName(),
                year_name)
            {
                color_special1 = emperor.kingdom.getColor()._color_text,
                color_special2 = emperor.kingdom.getColor()._color_text,
                color_special3 = emperor.kingdom.getColor()._color_text

            }.RecordIntoEmpire(empire);
            if (empire.data.currentHistory != null)
            {
                empire.data.currentHistory.is_first = isNew;
            }
            if (!string.IsNullOrWhiteSpace(year_name))
            {
                emperor.RecordPersonalHistory(string.Format(LM.Get("personal_history_new_year_name"), year_name),
                    "personal_history_new_year_name");
            }
        }
        // 按人(皇帝多半没有实体，见 KingdomRulers)：有实体的同下；没有的照名字记，生平记进族谱
        public static void LogEmperorNewYearName(GeneralSystems.PersonView emperor, Empire empire)
        {
            if (emperor.Body != null)
            {
                LogEmperorNewYearName(emperor.Body, empire);
                return;
            }
            if (!emperor.Exists || empire == null || !empire.HasYearName()) return;
            var message = new WorldLogMessage(EmpireCraftWorldLogLibrary.history_emperor_new_year_name,
                empire.GetEmpireName(),
                empire.data.year_name,
                emperor.Name)
            {
                color_special1 = empire.getColor()._color_text,
                color_special2 = empire.getColor()._color_text,
                color_special3 = empire.getColor()._color_text
            };
            if (empire.CoreKingdom != null) message.location = empire.CoreKingdom.location;
            message.RecordIntoEmpire(empire);
            emperor.Note(string.Format(LM.Get("personal_history_new_year_name"), empire.data.year_name),
                "personal_history_new_year_name");
        }

        public static void LogEmperorNewYearName(Actor emperor, Empire empire)
        {
            if (emperor == null || empire == null || !empire.HasYearName()) return;

            new WorldLogMessage(EmpireCraftWorldLogLibrary.history_emperor_new_year_name,
                empire.GetEmpireName(),
                empire.data.year_name,
                emperor.getName())
            {
                location = empire.CoreKingdom != null ? empire.CoreKingdom.location : emperor.current_position,
                color_special1 = empire.getColor()._color_text,
                color_special2 = empire.getColor()._color_text,
                color_special3 = emperor.getColor()._color_text
            }.RecordIntoEmpire(empire);

            emperor.RecordPersonalHistory(string.Format(LM.Get("personal_history_new_year_name"), empire.data.year_name),
                "personal_history_new_year_name");
        }
        // 废了君主制的国家换元首：写"就任总统/主席……"，不写登基、加冕为皇帝
        private static bool LogNewHeadOfState(Actor leader, City city, Empire empire, bool isNew)
        {
            if (!HistoryRecordSystem.WritesAsHeadOfState(empire)) return false;
            string cityName = city?.data != null && !city.isRekt()
                ? city.GetCityName()
                : leader.kingdom.capital?.GetCityName() ?? "";
            new WorldLogMessage(EmpireCraftWorldLogLibrary.history_new_head_of_state,
                leader.data.name,
                cityName,
                HistoryRecordSystem.HeadOfStateTitle(empire))
            {
                color_special1 = leader.kingdom.getColor()._color_text,
                color_special2 = leader.kingdom.getColor()._color_text,
                color_special3 = leader.kingdom.getColor()._color_text
            }.RecordIntoEmpire(empire);
            if (empire.data.currentHistory != null) empire.data.currentHistory.is_first = isNew;
            return true;
        }

        public static void LogNewEmperorWest(Actor emperor, City city, bool isNew = false)
        {
            if (emperor?.data == null || emperor.isRekt() || emperor.kingdom?.data == null) return;
            var empire = emperor.GetEmpire();
            if (empire == null || empire.data == null || empire.IsArchived()) return;
            if (LogNewHeadOfState(emperor, city, empire, isNew)) return;
            string cityName = city?.data != null && !city.isRekt()
                ? city.GetCityName()
                : emperor.kingdom.capital?.GetCityName() ?? "";
            new WorldLogMessage(EmpireCraft.Scripts.GeneralSystems.WesternTitles.FoundsAsKingdom(empire, empire.CoreKingdom ?? emperor.kingdom) ||
                    GeneralSystems.VassalCourt.IsCourt(empire)
                    ? EmpireCraftWorldLogLibrary.history_new_king_west : EmpireCraftWorldLogLibrary.history_new_emperor_west,
                emperor.data.name,
                cityName)
            {
                color_special1 = emperor.kingdom.getColor()._color_text,
                color_special2 = emperor.kingdom.getColor()._color_text

            }.RecordIntoEmpire(empire);
            if (empire.data.currentHistory != null)
            {
                empire.data.currentHistory.is_first = isNew;
            }
        }

        /// <summary>
        /// 加入朝贡国的提示
        /// </summary>
        /// <param name="kingdom">朝贡国</param>
        /// <param name="empire">宗主国</param>
        public static void LogJoinTakenAlliance(Kingdom kingdom, Empire empire)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.成为朝贡国,
                kingdom.name,
                empire.name)
            {
                color_special1 = kingdom.getColor()._color_text,
                color_special2 = empire.CoreKingdom.getColor()._color_text

            }.add();
        }

        /// <summary>
        /// 增加派系影响力
        /// </summary>
        /// <param name="invitor">邀请者</param>
        /// <param name="target">目标</param>
        /// <param name="faction">派系</param>
        public static void LogInviteIntoFaction(Kingdom invitor, Kingdom target, FixedFaction faction)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.邀请入派系,
                invitor.name,
                target.name,
                faction.Name)
            {
                color_special1 = invitor.getColor()._color_text,
                color_special2 = target.getColor()._color_text,
                color_special3 = invitor.getColor()._color_text,

            }.add();
        }

        public static void LogFactionLeaderInfluenceLocalKingdom(Actor actor, Kingdom target, FixedFaction faction)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.faction_leader_influence_local_kingdom_log,
                actor.getName(),
                target.name,
                faction.Name)
            {
                color_special1 = actor.kingdom?.getColor()._color_text ?? Toolbox.color_log_good,
                color_special2 = target.getColor()._color_text,
                color_special3 = faction.Empire?.CoreKingdom?.getColor()._color_text ?? Toolbox.color_log_good
            }.RecordIntoEmpire(faction.Empire);
        }

        // 按人(派系首领可以没有实体，见 EmpireCraftPlotsAddition 的派系首领插手地方)：有实体的同上
        public static void LogFactionLeaderInfluenceLocalKingdom(PersonView person, Kingdom target, FixedFaction faction)
        {
            if (person.Body != null)
            {
                LogFactionLeaderInfluenceLocalKingdom(person.Body, target, faction);
                return;
            }
            new WorldLogMessage(EmpireCraftWorldLogLibrary.faction_leader_influence_local_kingdom_log,
                person.Name,
                target.name,
                faction.Name)
            {
                color_special1 = FactionPeople.KingdomOf(person)?.getColor()._color_text ?? Toolbox.color_log_good,
                color_special2 = target.getColor()._color_text,
                color_special3 = faction.Empire?.CoreKingdom?.getColor()._color_text ?? Toolbox.color_log_good
            }.RecordIntoEmpire(faction.Empire);
        }

        /// <summary>
        /// 罪加罪行
        /// </summary>
        /// <param name="actor">执行者</param>
        /// <param name="victim">受害者</param>
        /// <param name="crime">罪行</param>
        public static void LogExposeCrime(Kingdom actor, Kingdom victim, string crime)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.追加罪行,
                actor.name,
                victim.name,
                EmpireLawSystem.LocalizeCrimeName(crime))
            {
                color_special1 = actor.getColor()._color_text,
                color_special2 = victim.getColor()._color_text,
                color_special3 = victim.getColor()._color_text,

            }.RecordIntoEmpire();
        }
        public static void LogCityAddToTitle(City city, KingdomTitle title)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.city_add_to_title_log,
                city.data.name,
                title.data.name)
            {
                color_special1 = city.getColor()._color_text,
                color_special2 = title.getColor()._color_text

            }.add();
        }

        public static void LogKingTakeTitle(Kingdom kingdom,KingdomTitle title)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.king_take_title_log,
                kingdom.data.name,
                kingdom.RulerPerson().Name,
                title.data.name)
                {
                    color_special1 = kingdom.getColor()._color_text,
                    color_special2 = kingdom.getColor()._color_text,
                    color_special3 = title.getColor()._color_text

                }.add();
        }

        public static void LogTributaryTitleGranted(Kingdom kingdom, Empire empire, KingdomTitle title)
        {
            if (kingdom == null || empire == null || title == null) return;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.tributary_title_granted_log,
                empire.GetEmpireFullName(), kingdom.GetKingdomFullName(), title.data.name)
            {
                color_special1 = empire.CoreKingdom.getColor()._color_text,
                color_special2 = kingdom.getColor()._color_text,
                color_special3 = title.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(empire, MilitaryRegency.LeaderOf(kingdom), kingdom);
            MilitaryRegency.LeaderOf(kingdom).Note(string.Format(LM.Get("personal_history_tributary_title_granted"),
                empire.GetEmpireFullName(), title.data.name), relatedActorId: empire.EmperorPerson.Id);
        }

        public static void LogKingdomChangeMainTitle(Kingdom kingdom, KingdomTitle newTitle)
        {
            if (kingdom == null || newTitle == null) return;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.kingdom_change_main_title_log,
                kingdom.data.name,
                newTitle.data.name)
            {
                color_special1 = kingdom.getColor()._color_text,
                color_special2 = kingdom.getColor()._color_text,

            }.RecordIntoEmpire(kingdom.GetEmpire());
        }

        public static void LogBecomeKingdom(Kingdom kingdom,string title)
        {
            if (kingdom != null&&title!=null) 
            {
                new WorldLogMessage(EmpireCraftWorldLogLibrary.become_kingdom_log,
                kingdom.RulerPerson().Name,
                title,
                kingdom.data.name)
                {
                    color_special1 = kingdom.getColor()._color_text,
                    color_special2 = kingdom.getColor()._color_text,
                    color_special3 = kingdom.getColor()._color_text

                }.RecordIntoEmpire(kingdom.GetEmpire());
            }
        }

        public static void LogRoyalKingBecomeEmperor(Empire empire,KingdomTitle title, Actor actor)
        {
            var text = "";
            if (OverallHelperFunc.IsEnglishLanguage())
            {
                text = $"{LM.Get("default_" + actor.GetPeeragesLevel())} of {title?.name??actor.kingdom.capital.GetCityName()}" + " " + actor.name;
            }
            else
            {
                text = (title?.name??actor.kingdom.capital.GetCityName())+""+LM.Get("King") + " " + actor.name;
            }
            new WorldLogMessage(EmpireCraftWorldLogLibrary.royal_king_become_emperor_log,
                text,
                empire.data.name)
            {
                color_special1 = actor.getColor()._color_text,
                color_special2 = empire.getColor()._color_text

            }.RecordIntoEmpire(empire);
        }

        public static void LogEmpireTakeBackTitle(Actor a, string titles, string crime)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.empire_take_back_title_log,
                a.data.name,
                EmpireLawSystem.LocalizeCrimeName(crime),
                titles)
            {
                color_special1 = a.getColor()._color_text,
                color_special2 = a.getColor()._color_text,
                color_special3 = a.getColor()._color_text

            }.RecordIntoEmpire(a.GetEmpire());
        }
        public static void LogChangeCityName(Actor pActor, City pCity, string beforeName, string afterName)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.change_city_name_log,
                pActor.data.name,
                beforeName,
                afterName)
            {
                color_special1 = pActor.getColor()._color_text,
                color_special2 = pCity.getColor()._color_text,
                color_special3 = pCity.getColor()._color_text

            }.RecordIntoEmpire();
        }
        public static void LogChangeKingdomName(Actor pActor, Kingdom pKingdom, string beforeName, string afterName)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.change_kingdom_name_log,
                pActor.data.name,
                beforeName,
                afterName)
            {
                color_special1 = pActor.getColor()._color_text,
                color_special2 = pKingdom.getColor()._color_text,
                color_special3 = pKingdom.getColor()._color_text

            }.RecordIntoEmpire();
        }

        public static void LogCombineKingdom(Actor pActor)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.combine_kingdom_log,
                pActor.name)
            {
                color_special1 = pActor.getColor()._color_text

            }.RecordIntoEmpire(pActor.GetEmpire());
        }
        /// <summary>
        /// 新年号
        ///     $empire$ → 帝国名
        ///     $emperor$ → 皇帝名
        ///     $year_name$ → 年号
        /// </summary>
        public static void LogEmperorCreateNewYearName(Actor minister, Empire empire, string title)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.empire_powerful_minister_aquire_title,
                minister.data.name,
                empire.GetEmpireName(),
                title)
            {
                color_special1 = minister.kingdom.getColor()._color_text,
                color_special2 = empire.CoreKingdom.getColor()._color_text

            }.RecordIntoEmpire(empire);
        }

        /// <summary>
        /// 记录“大臣获取了天命”
        ///     $title$ → 称号
        ///     $minister$ → 大臣名
        ///     $empire$ → 新帝国名
        /// </summary>
        // 按人(得国的那位君主多半没有实体)：头衔处写他的国名
        public static void LogministerAqcuireEmpire(GeneralSystems.PersonView minister, Empire new_empire)
        {
            if (minister.Body != null)
            {
                LogministerAqcuireEmpire(minister.Body, new_empire);
                return;
            }
            if (!minister.Exists || new_empire?.CoreKingdom == null) return;
            Kingdom realm = GeneralSystems.KingdomRulers.RealmOf(minister) ?? new_empire.CoreKingdom;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.minister_aqcuire_empire_log,
                realm.GetKingdomName(),
                minister.Name,
                new_empire.GetEmpireName())
            {
                color_special1 = realm.getColor()._color_text,
                color_special2 = new_empire.CoreKingdom.getColor()._color_text,
            }.RecordIntoEmpire(new_empire);
        }

        public static void LogministerAqcuireEmpire(Actor minister, Empire new_empire)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.minister_aqcuire_empire_log,
                minister.GetTitle(),
                minister.name,
                new_empire.GetEmpireName())
            {
                color_special1 = minister.kingdom.getColor()._color_text,
                color_special2 = new_empire.CoreKingdom.getColor()._color_text,
            }.RecordIntoEmpire(new_empire);
        }
        /// <summary>
        /// 记录“恢复历史帝国”
        ///     $clan$ -> 家族
        ///     $empire$ → 帝国名
        /// </summary>
        public static void LogRestoreHistoricalEmpire(Clan clan, Empire empire)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.restore_historcial_empire,
                empire.name)
            {
                color_special1 = clan.getColor()._color_text,
                color_special2 = empire.CoreKingdom.getColor()._color_text
            }.RecordIntoEmpire(empire);
        }
        /// <summary>
        /// 记录“追封先帝”
        ///     $actor$ -> 在任皇帝
        ///     $name$ → 被追封人姓名
        /// </summary>
        public static void LogEmpeorNamingPreviousEmperor(Actor actor, string name)
        {
            new WorldLogMessage(EmpireCraftWorldLogLibrary.emperor_posthumous_name,
                actor.data.name, name)
            {
                color_special1 = actor.kingdom.getColor()._color_text,
                color_special2 = actor.kingdom.getColor()._color_text
            }.RecordIntoEmpire(actor.GetEmpire());
        }

        public static void LogDeJureCultureChanged(KingdomTitle title, string oldCulture, string newCulture)
        {
            if (title?.data == null) return;
            string oldName = CultureService.IsValidCulture(oldCulture) ? oldCulture.GetCultureTranslate() : LM.Get("label_none");
            string newName = CultureService.IsValidCulture(newCulture) ? newCulture.GetCultureTranslate() : newCulture;
            EmpireCore core = CultureService.GetInheritedEmpireCore(title);
            Empire empire = EmpireCoreManager.GetEmpires(core).FirstOrDefault();
            WorldLogMessage message = new WorldLogMessage(EmpireCraftWorldLogLibrary.de_jure_culture_changed_log,
                title.data.name, oldName, newName)
            {
                color_special1 = title.getColor()._color_text,
                color_special2 = title.getColor()._color_text,
                color_special3 = title.getColor()._color_text
            };
            if (empire != null)
                message.RecordNationalHistoryIntoEmpire(empire, TitleHolders.Owner(title), title.main_kingdom);
            else
                message.add();
        }

        public static void LogCityCultureShift(City city, string oldCulture, string newCulture)
        {
            if (city?.data == null) return;
            string oldName = CultureService.IsValidCulture(oldCulture) ? oldCulture.GetCultureTranslate() : LM.Get("label_none");
            string newName = CultureService.IsValidCulture(newCulture) ? newCulture.GetCultureTranslate() : newCulture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.city_culture_shift_log,
                city.data.name, oldName, newName)
            {
                color_special1 = city.getColor()._color_text,
                color_special2 = city.getColor()._color_text,
                color_special3 = city.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(city.kingdom?.GetEmpire(), kingdom: city.kingdom);
        }

        public static void LogForeignCultureOccupation(City city, string oldCulture, string newCulture)
        {
            if (city?.data == null) return;
            string oldName = CultureService.IsValidCulture(oldCulture) ? oldCulture.GetCultureTranslate() : LM.Get("label_none");
            string newName = CultureService.IsValidCulture(newCulture) ? newCulture.GetCultureTranslate() : newCulture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.foreign_culture_occupation_log,
                city.data.name, oldName, newName)
            {
                color_special1 = city.getColor()._color_text,
                color_special2 = city.getColor()._color_text,
                color_special3 = city.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(city.kingdom?.GetEmpire(), kingdom: city.kingdom);
        }

        public static void LogCultureRestorationAvailable(City city, string culture)
        {
            if (city?.data == null) return;
            string cultureName = CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : culture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.culture_restoration_available_log,
                city.data.name, cultureName)
            {
                color_special1 = city.getColor()._color_text,
                color_special2 = city.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(city.kingdom?.GetEmpire(), kingdom: city.kingdom);
        }

        public static void LogCityCultureRestored(City city, string oldCulture, string newCulture)
        {
            if (city?.data == null) return;
            string oldName = CultureService.IsValidCulture(oldCulture) ? oldCulture.GetCultureTranslate() : LM.Get("label_none");
            string newName = CultureService.IsValidCulture(newCulture) ? newCulture.GetCultureTranslate() : newCulture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.city_culture_restored_log,
                city.data.name, oldName, newName)
            {
                color_special1 = city.getColor()._color_text,
                color_special2 = city.getColor()._color_text,
                color_special3 = city.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(city.kingdom?.GetEmpire(), kingdom: city.kingdom);
        }

        /// <summary>
        /// 城市因为文化转变而改名（这个文化以前在这座城市上没有出现过，现生成了一个新名字）。
        /// </summary>
        public static void LogCityNameChanged(City city, string oldName, string newName, string culture)
        {
            if (city?.data == null) return;
            string cultureName = CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : culture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.cultural_name_changed_log,
                oldName, newName, cultureName)
            {
                color_special1 = city.getColor()._color_text,
                color_special2 = city.getColor()._color_text,
                color_special3 = city.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(city.kingdom?.GetEmpire(), kingdom: city.kingdom);
        }

        /// <summary>
        /// 城市因为文化转变，恢复了这个文化以前在这座城市上用过、被永久记录下来的历史名字。
        /// </summary>
        public static void LogCityNameRestored(City city, string oldName, string newName, string culture)
        {
            if (city?.data == null) return;
            string cultureName = CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : culture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.cultural_name_restored_log,
                oldName, newName, cultureName)
            {
                color_special1 = city.getColor()._color_text,
                color_special2 = city.getColor()._color_text,
                color_special3 = city.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(city.kingdom?.GetEmpire(), kingdom: city.kingdom);
        }

        /// <summary>
        /// 法理头衔名 / 省份名因为文化转变而改名（isProvince 区分是头衔名还是省份名）。
        /// </summary>
        public static void LogTitleNameChanged(KingdomTitle title, string oldName, string newName, string culture,
            bool isProvince)
        {
            if (title?.data == null) return;
            string cultureName = CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : culture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.cultural_name_changed_log,
                oldName, newName, cultureName)
            {
                color_special1 = title.getColor()._color_text,
                color_special2 = title.getColor()._color_text,
                color_special3 = title.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(title.main_kingdom?.GetEmpire(), TitleHolders.Owner(title), title.main_kingdom);
        }

        /// <summary>
        /// 法理头衔名 / 省份名因为文化转变，恢复了这个文化以前用过、被永久记录下来的历史名字。
        /// </summary>
        public static void LogTitleNameRestored(KingdomTitle title, string oldName, string newName, string culture,
            bool isProvince)
        {
            if (title?.data == null) return;
            string cultureName = CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : culture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.cultural_name_restored_log,
                oldName, newName, cultureName)
            {
                color_special1 = title.getColor()._color_text,
                color_special2 = title.getColor()._color_text,
                color_special3 = title.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(title.main_kingdom?.GetEmpire(), TitleHolders.Owner(title), title.main_kingdom);
        }

        public static void LogCulturalAssimilationDuty(City city, string targetCulture, int influenceCost)
        {
            if (city?.data == null) return;
            string cultureName = CultureService.IsValidCulture(targetCulture) ? targetCulture.GetCultureTranslate() : targetCulture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.cultural_assimilation_duty_log,
                city.data.name, cultureName, "" + influenceCost)
            {
                color_special1 = city.getColor()._color_text,
                color_special2 = city.getColor()._color_text,
                color_special3 = city.getColor()._color_text
            }.add();
        }

        public static void LogCulturalAssimilationDutyAssigned(Kingdom kingdom, string targetCulture)
        {
            if (kingdom?.data == null) return;
            string cultureName = CultureService.IsValidCulture(targetCulture) ? targetCulture.GetCultureTranslate() : targetCulture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.cultural_assimilation_duty_assigned_log,
                kingdom.GetKingdomName(), cultureName)
            {
                color_special1 = kingdom.getColor()._color_text,
                color_special2 = kingdom.getColor()._color_text
            }.add();
        }

        // "文化同化"决议指定帝国直辖城市（而非整个行政区）时记录，与上面按
        // 行政区指定的版本是同一事件的两种触发路径，只是主体从王国换成了城市。
        public static void LogCulturalAssimilationDutyAssignedCity(City city, string targetCulture)
        {
            if (city?.data == null) return;
            string cultureName = CultureService.IsValidCulture(targetCulture) ? targetCulture.GetCultureTranslate() : targetCulture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.cultural_assimilation_duty_assigned_city_log,
                city.data.name, cultureName)
            {
                color_special1 = city.getColor()._color_text,
                color_special2 = city.getColor()._color_text
            }.add();
        }

        public static void LogCulturalAssimilationDutyCompleted(Kingdom kingdom, string targetCulture)
        {
            if (kingdom?.data == null) return;
            LogCulturalAssimilationDutyCompleted(kingdom.GetKingdomName(),
                kingdom.getColor()._color_text, targetCulture);
        }

        public static void LogCulturalAssimilationDutyCompleted(City city, string targetCulture)
        {
            if (city?.data == null) return;
            LogCulturalAssimilationDutyCompleted(city.data.name, city.getColor()._color_text, targetCulture);
        }

        private static void LogCulturalAssimilationDutyCompleted(string targetName, Color color,
            string targetCulture)
        {
            string cultureName = CultureService.IsValidCulture(targetCulture) ? targetCulture.GetCultureTranslate() : targetCulture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.cultural_assimilation_duty_completed_log,
                targetName, cultureName)
            {
                color_special1 = color,
                color_special2 = color
            }.add();
        }

        // 按人(主持改制的君主多半没有实体)
        public static void LogCultureReform(Kingdom kingdom, Empire empire, GeneralSystems.PersonView king, string culture, string surname)
        {
            if (king.Body != null || !king.Exists)
            {
                LogCultureReform(kingdom, empire, king.Body, culture, surname);
                return;
            }
            if (kingdom?.data == null) return;
            string cultureName = CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : culture;
            bool renamed = !string.IsNullOrWhiteSpace(surname);
            var message = renamed
                ? new WorldLogMessage(EmpireCraftWorldLogLibrary.culture_reform_surname_log, kingdom.GetKingdomName(), cultureName, surname)
                : new WorldLogMessage(EmpireCraftWorldLogLibrary.culture_reform_log, kingdom.GetKingdomName(), cultureName);
            message.color_special1 = kingdom.getColor()._color_text;
            message.color_special2 = kingdom.getColor()._color_text;
            message.color_special3 = kingdom.getColor()._color_text;
            if (empire != null) message.RecordNationalHistoryIntoEmpire(empire, king, kingdom);
            else message.add();
            king.Note(renamed
                ? string.Format(LM.Get("personal_history_culture_reform_surname"), cultureName, surname)
                : string.Format(LM.Get("personal_history_culture_reform"), cultureName));
        }

        public static void LogCultureReform(Kingdom kingdom, Empire empire, Actor king, string culture, string surname)
        {
            if (kingdom?.data == null) return;
            string cultureName = CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : culture;
            bool renamed = !string.IsNullOrWhiteSpace(surname);
            var message = renamed
                ? new WorldLogMessage(EmpireCraftWorldLogLibrary.culture_reform_surname_log, kingdom.GetKingdomName(), cultureName, surname)
                : new WorldLogMessage(EmpireCraftWorldLogLibrary.culture_reform_log, kingdom.GetKingdomName(), cultureName);
            message.color_special1 = kingdom.getColor()._color_text;
            message.color_special2 = kingdom.getColor()._color_text;
            message.color_special3 = kingdom.getColor()._color_text;
            if (empire != null) message.RecordNationalHistoryIntoEmpire(empire, king, kingdom);
            else message.add();
            king?.RecordPersonalHistory(renamed
                ? string.Format(LM.Get("personal_history_culture_reform_surname"), cultureName, surname)
                : string.Format(LM.Get("personal_history_culture_reform"), cultureName));
        }

        public static void LogKingdomRegimeConversion(Kingdom kingdom, RegimeType? oldRegime, RegimeType newRegime)
        {
            if (kingdom?.data == null) return;
            string oldName = GetRegimeDisplayName(oldRegime);
            string newName = GetRegimeDisplayName(newRegime);
            new WorldLogMessage(EmpireCraftWorldLogLibrary.kingdom_regime_conversion_log,
                kingdom.GetKingdomName(), oldName, newName)
            {
                color_special1 = kingdom.getColor()._color_text,
                color_special2 = kingdom.getColor()._color_text,
                color_special3 = kingdom.getColor()._color_text
            }.add();
        }

        public static void LogCompositeEmpireAdoptionStarted(Empire empire,
            CompositeEmpireService.AdoptionStatus status)
        {
            if (empire?.CoreKingdom == null || status == null) return;
            string rulingName = CultureService.IsValidCulture(status.RulingCulture)
                ? status.RulingCulture.GetCultureTranslate()
                : status.RulingCulture;
            string institutionalName = CultureService.IsValidCulture(status.InstitutionalCulture)
                ? status.InstitutionalCulture.GetCultureTranslate()
                : status.InstitutionalCulture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.composite_empire_adoption_started_log,
                empire.GetEmpireFullName(), rulingName, institutionalName)
            {
                color_special1 = empire.getColor()._color_text,
                color_special2 = empire.getColor()._color_text,
                color_special3 = empire.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(empire, empire.EmperorPerson, empire.CoreKingdom);
        }

        public static void LogCompositeEmpireAdopted(Empire empire, string rulingCulture,
            string institutionalCulture)
        {
            if (empire?.CoreKingdom == null) return;
            string rulingName = CultureService.IsValidCulture(rulingCulture)
                ? rulingCulture.GetCultureTranslate()
                : rulingCulture;
            string institutionalName = CultureService.IsValidCulture(institutionalCulture)
                ? institutionalCulture.GetCultureTranslate()
                : institutionalCulture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.composite_empire_adopted_log,
                empire.GetEmpireFullName(), rulingName, institutionalName)
            {
                color_special1 = empire.getColor()._color_text,
                color_special2 = empire.getColor()._color_text,
                color_special3 = empire.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(empire, empire.EmperorPerson, empire.CoreKingdom);
        }

        public static void LogCompositeEmpireStageChanged(Empire empire,
            CompositeEmpireIntegrationStage oldStage, CompositeEmpireIntegrationStage newStage)
        {
            if (empire?.CoreKingdom == null) return;
            string oldName = LM.Get($"composite_empire_stage_{oldStage}");
            string newName = LM.Get($"composite_empire_stage_{newStage}");
            new WorldLogMessage(EmpireCraftWorldLogLibrary.composite_empire_stage_changed_log,
                empire.GetEmpireFullName(), oldName, newName)
            {
                color_special1 = empire.getColor()._color_text,
                color_special2 = empire.getColor()._color_text,
                color_special3 = empire.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(empire, empire.EmperorPerson, empire.CoreKingdom);
        }

        public static void LogCompositeEmpireCulturalNameAdopted(Empire empire, string newName, string culture)
        {
            if (empire?.CoreKingdom == null || string.IsNullOrWhiteSpace(newName)) return;
            string cultureName = CultureService.IsValidCulture(culture)
                ? culture.GetCultureTranslate()
                : culture;
            new WorldLogMessage(EmpireCraftWorldLogLibrary.composite_empire_cultural_name_adopted_log,
                empire.GetEmpireFullName(), newName, cultureName)
            {
                color_special1 = empire.getColor()._color_text,
                color_special2 = empire.getColor()._color_text,
                color_special3 = empire.getColor()._color_text
            }.RecordNationalHistoryIntoEmpire(empire, empire.EmperorPerson, empire.CoreKingdom);
        }

        private static string GetRegimeDisplayName(RegimeType? regimeType)
        {
            if (!regimeType.HasValue) return LM.Get("label_none");
            string key = $"regime_type_{regimeType.Value}";
            string localized = LM.Get(key);
            return string.IsNullOrWhiteSpace(localized) || string.Equals(localized, key, StringComparison.Ordinal)
                ? regimeType.Value.ToString()
                : localized;
        }
    }
}
