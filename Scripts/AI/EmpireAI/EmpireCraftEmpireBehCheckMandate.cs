using System;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using System.Linq;
using ai.behaviours;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.AI.EmpireAI;

public class EmpireCraftEmpireBehCheckMandate : GameAIEmpireBase
{
    public override Type OriginalBeh => GetType();

    public override BehResult execute(Kingdom pKingdom)
    {
        pKingdom.CheckEmpire();
        if (!pKingdom.IsEmpire()) return BehResult.Continue;
        Empire empire = pKingdom.GetEmpire();
        if (empire?.CoreKingdom == null) return BehResult.Continue;
        RulerTraitSystem.CheckRestorer(empire);
        ReignRecordSystem.OnYear(empire);
        RitesSystem.Yearly(empire);
        GuoyeSystem.Yearly(empire);
        BannerSystem.Yearly(empire);
        EthnicRankSystem.Yearly(empire);
        LateImperialSystem.Yearly(empire);
        SongStatecraft.Yearly(empire);
        ImperialSealSystem.Yearly(empire);
        // 朋党结算、补录还没入派的官员：排队分帧做
        CliqueSystem.Yearly(empire);
        AncientSchoolsSystem.Yearly(empire);
        JimiTributeSystem.Yearly(empire);
        // 建国时没年号、后来改制汉化到了该有年号的，补开年号并改元(见 Empire.AdoptCourtNames)
        empire.AdoptCourtNames();
        // 不用年号庙号谥号的帝国撤掉误记的年号(旧档里西方皇帝即位也起过年号)；以前只在定谥时查，西方不定谥就一直没撤
        empire.DropCourtNames();
        // 旧档的帝王纪、开国之君、王号序数、前朝遗老按单位编号补上族谱身份(定谥按族谱判先帝在不在世，见 Empire.ReignAlive)
        empire.BackfillPersonIdentities();
        // 旧档里早已离任的省道长官身上还留着的国公
        GovernorPeerageCleanup.Once(empire);
        // 旧档里同一国号有两位先帝谥号相同的，后一位改成双字(只理一次)
        if (empire.AllowsPosthumousNames()) EmpireCraft.Scripts.HelperFunc.PosthumousNameGenerator.Distinguish(empire);
        // 今上为还没定谥的先帝定谥号、庙号(见 Empire.ConferPosthumousNames)；退位、被废后并回人口的还活着，不定谥
        // 定谥要今上本人出面(ConferPosthumousNames 只收实体)：纯数据的皇帝这时才落成，定完并回(见 KingdomRulerSummon)
        if (empire.HasEmperorPerson() && empire.IsNeedToSetPosthumous())
        {
            Actor conferrer = KingdomRulerSummon.Take(empire, null, out bool freshConferrer);
            if (conferrer != null)
            {
                empire.ConferPosthumousNames(conferrer);
                KingdomRulerSummon.Release(conferrer, freshConferrer);
            }
        }
        // 开国之君、旁支入继之君追尊没做过皇帝的父祖
        PosthumousCourt.HonorAncestors(empire);
        // 义帝的朝廷不收各国的法理(见 RighteousEmperor)
        if (!RighteousEmperor.Active(empire) && empire.HasEmperorPerson() && empire.IsNeedToIncreaseMandate())
        {
            empire.AddMandate(1);
            empire.data.last_increase_mandate_timestamp = world.getCurWorldTime();
            foreach (var memberKingdom in empire.kingdoms_list.ToList())
            {
                if (memberKingdom == null || memberKingdom.isRekt()) continue;
                foreach (var title in memberKingdom.GetControlledTitle())
                {
                    if (title == null || title.isRekt()) continue;
                    EmpireCoreManager.TryAbsorbTitle(empire, title);
                }
            }
            // 不再用国库购买 99999 好感；成员态度由实际正统、政体与政治关系决定。
            foreach (var member in empire.kingdoms_list)
                if (member != null && !member.isRekt()) member.EndMaintainGoodOpinion();
        }

        return BehResult.Continue;
    }
}
