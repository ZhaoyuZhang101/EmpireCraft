using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.Diagnostics;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using NCMS;
using UnityEngine;
using Random = System.Random;

namespace EmpireCraft.Scripts.Layer;
// Token: 0x0200023B RID: 571
public class Empire : MetaObject<EmpireData>
{
    public const int PowerfulMinisterStageNone = 0;
    public const int PowerfulMinisterStageDominant = 1;
    public const int PowerfulMinisterStageDuke = 2;
    public const int PowerfulMinisterStageKing = 3;

    public BannerAsset BannerAsset;
    private Vector3 _lastEmpireCenter;
    private Vector3 _empireCenter;
    private bool _updatingHonoraryPeerages;
    private bool _completingMinisterUsurpation;
    // 中央正移交给这一国(见 TransferCoreTo)：它的主法理是篡位者自己的封国，定号时不当京畿跳过(见 RealmNamingSystem.NameUsurper)
    public Kingdom CoreTransferredTo { get; private set; }
    public EmpireAddition Additions => data.additions;
    private readonly List<TileZone> _zoneScratch = new();
    private readonly int _avgCitiesPerKingdom = 3;
    public Clan EmpireClan;
    public int Mandate => MonarchyLegitimacy.Applies(this) ? MonarchyLegitimacy.Get(this) : data.Mandate;
    // 前现代正统按治理来源计算；现代国家与议会君主国按宪政合法性计算。
    // 叛乱、革命、附庸态度、城市忠诚都看它
    public int Legitimacy => EmpireCraft.Scripts.GeneralSystems.ModernLegitimacy.Applies(this)
        ? EmpireCraft.Scripts.GeneralSystems.ModernLegitimacy.Get(this)
        : Mandate;
    // 界面上统治合法性的名称：现代国家为"宪政合法性"，其余为"正统"
    public string LegitimacyLabelKey => EmpireCraft.Scripts.GeneralSystems.ModernLegitimacy.Applies(this)
        ? "label_constitutional_legitimacy"
        : "label_mandate";
    public Regime regime => CoreKingdom.GetRegime();
    public List<Kingdom> kingdoms_list = new List<Kingdom>();
    public HashSet<Kingdom> kingdoms_hashset = new HashSet<Kingdom>();
    public List<City> cities_list = new List<City>();
    
    //岁币国
    public List<Kingdom> given_Kingdoms = new List<Kingdom>();
    //朝贡国
    public List<Kingdom> taken_Kingdoms = new List<Kingdom>();
    
    public Religion Religion = null;
    private TemporaryFaction _runningTemporaryFaction;

    // 当前正在推进的派系诉求。
    //
    // 派系的诉求列表会被整体重建：制度解锁诉求(EnableClaim)、派系编辑界面、以及政体重载(LoadRegime 会
    // 从模板重新克隆派系)都会生成新的诉求对象。旧对象不再被调度器更新，却仍然是"已开始"状态——
    // 如果这里还指着它，诉求进度会永远冻结在当时的数值，而且因为它看起来一直在推进，别的诉求也
    // 都无法发起。所以每次读取都校验一次：引用已经不在任何派系的诉求列表里时，换成列表中同派系、
    // 同类型、仍在推进的新对象；找不到就换成列表里任意一个正在推进的诉求，都没有则清空。
    public TemporaryFaction RunningTemporaryFaction
    {
        get => _runningTemporaryFaction = ResolveRunningTemporaryFaction(_runningTemporaryFaction);
        set => _runningTemporaryFaction = value;
    }

    private TemporaryFaction ResolveRunningTemporaryFaction(TemporaryFaction current)
    {
        if (current == null) return null;
        List<FixedFaction> factions = CoreKingdom?.GetRegime()?.PlayerFactions;
        if (factions == null) return current;
        TemporaryFaction replacement = null;
        TemporaryFaction anyStarted = null;
        foreach (FixedFaction faction in factions)
        {
            if (faction?.TemporaryFactions == null) continue;
            foreach (TemporaryFaction claim in faction.TemporaryFactions)
            {
                if (claim == null) continue;
                if (ReferenceEquals(claim, current)) return current;
                if (!claim.IsStarted()) continue;
                anyStarted ??= claim;
                if (replacement == null && claim.type == current.type && claim.factionID == current.factionID)
                    replacement = claim;
            }
        }
        return replacement ?? anyStarted;
    }

    public Kingdom CoreKingdom;
    public Actor Emperor => CoreKingdom?.king;
    // 皇帝这个人(2026-12-02 第 7 期第 5 步，见 KingdomRulers)：核心国的君主——原版 king 实体，或君主改纯数据的国里国官职的任上者
    // (没有实体也认)。读名字、判身份、按人算数用它；Emperor 只在原版 king 实体在时有值
    public PersonView EmperorPerson => CoreKingdom == null ? default : CoreKingdom.RulerPerson();
    // 皇帝眼下的实体(原版 king，或纯数据皇帝为办事落成的实体)；要他本人出面的用 KingdomRulerSummon.Take(empire, …)
    public Actor EmperorBody => EmperorPerson.Body;
    public bool HasEmperorPerson() => EmperorPerson.Exists;
    // 这个实体是不是当今皇帝(按人认：君主改纯数据的国里皇帝为办事落成的实体 isKing() 是假、Emperor 为空，见 KingdomRulers)
    private bool IsEmperorBody(Actor actor) =>
        actor?.data != null && CoreKingdom != null && KingdomRulers.IsRulerOf(PersonView.Of(actor), CoreKingdom);
    public int CurrentMoney => CoreKingdom?.GetMoney() ?? 0;
    private Vector3 _capitalCenter;
    public City OriginalCapital;
    public　SpecificClan EmpireSpecificClan => SpecificClanManager.Get(data.empire_specific_clan);
    
    public override MetaType meta_type => MetaTypeExtension.Empire;

    public bool HasEmperor()
    {
        return !Emperor.isRekt();
    }
    /// <summary>
    /// 增加或减少帝国正统值
    /// </summary>
    /// <param name="change">增加的数值</param>
    /// <returns></returns>
    // 开国气象：立国头 FoundingGraceYears 年人心思定，正统的损失减半(至少仍减 1)，
    // 免得新帝国刚称帝就被战争、罢工、民怨磨到叛乱门槛以下，永远统一不了；开国雄主在位期间一直有效
    public const int FoundingGraceYears = 10;

    // 统一战争期间、统一天下后三十年同样是开国气象(历史周期律，见 UnificationSystem)
    public bool InFoundingGrace => data != null &&
                                   // 剧本开局的老王朝(国祚按史实接着算，见 ConstitutionalEconomyState.dynastic_age_offset)不算新开国
                                   (data.created_time > 0d && Date.getYearsSince(data.created_time) +
                                    (data.constitutional_economy?.dynastic_age_offset ?? 0) < FoundingGraceYears ||
                                    FounderGrace() ||
                                    EmpireCraft.Scripts.GeneralSystems.UnificationSystem.InGrace(CoreKingdom));

    // 开国雄主(或中兴雄主)在位的开国气象：只到登基后 FounderGraceYears 年；朝廷里篡位上来的(本帝国不是他开的)、
    // 绝嗣裂土时据地称帝承接旧朝廷的(inherited_decline)没有——积弊原样留着
    // (用户 2026-10-21 选"收窄开国气象"：以前雄主在位一直算，每个新开国之君都完整重置，积弊不长、乱世一转眼就过去)
    public const int FounderGraceYears = 25;

    private bool FounderGrace()
    {
        if (!RulerTraitSystem.FounderReigns(CoreKingdom)) return false;
        PersonView emperor = EmperorPerson;
        if (!emperor.Exists) return false;
        bool greatRestorer = emperor.HasTrait(RulerTraitSystem.GreatRestorer);
        if (!greatRestorer && (data.inherited_decline ||
                               !SamePerson(emperor.Id, emperor.Identity?.id ?? -1L, data.founder_actor_id,
                                   data.founder_identity_id))) return false;
        double since = data.newEmperor_timestamp;
        return since < 0d || World.world == null || World.world.getCurWorldTime() < since ||
               Date.getYearsSince(since) < FounderGraceYears;
    }

    public void AddMandate(int change)
    {
        if (change < 0 && InFoundingGrace) change = Math.Min(-1, change / 2);
        // 存档中的旧值保留为事件法统，不能拿综合正统来判断它是否越界。
        data.Mandate = (int)Math.Max(0L, Math.Min(100L, (long)data.Mandate + change));
        MonarchyLegitimacy.Invalidate(this);
        ModernLegitimacy.Invalidate(this);
    }

    public bool IsNeedToIncreaseMandate()
    {
        return data.last_increase_mandate_timestamp<0||Date.getYearsSince(data.last_increase_mandate_timestamp)>=1;
    }
    public bool IsArchived()
    {
        return this.data?.archived ?? false;
    }
    public void Archive()
    {
        if (this.data != null) this.data.archived = true;
    }

    // 基础税率一档 1%(用户 2026-12-07 "税率可以多改几个档"：以前各处一回 5%、朝议一回一成，调不到想要的数)；
    // 加减完落在整百分点上，免得一档一档加出零头
    public const float TaxStep = 0.01f;

    public void AddTaxRate(float addition = 0.1f)
    {
        if (!ConstitutionalEconomySystem.CanChangeTax(this)) return;
        float before = data.TaxRate;
        if (data.TaxRate < 1.0f)
        {
            data.TaxRate = (float)Math.Round(Math.Min(1.0f, data.TaxRate + addition) * 100f) / 100f;
        }
        //增加税收减少正统性
        AddMandate(-(int)Math.Round((data.TaxRate - before) * 100f));
    }

    // 基础税率的下限：地方实际税率 = 基础税率 + 政体税级加成，税级为"低"时没有加成，
    // 基础税率减到 0 就整个帝国一分税都收不上。亲手调能低到 1%；朝议、度支、街头让步这些自动减税只减到 AutoMinimumTaxRate
    public const float MinimumTaxRate = 0.01f;
    public const float AutoMinimumTaxRate = 0.05f;

    public void SubTaxRate(float substraction = 0.1f, float floor = MinimumTaxRate)
    {
        if (!ConstitutionalEconomySystem.CanChangeTax(this)) return;
        float before = data.TaxRate;
        if (data.TaxRate > floor)
        {
            data.TaxRate = Math.Max(floor, (float)Math.Round((data.TaxRate - substraction) * 100f) / 100f);
        }
        //减少税收增加正统性
        AddMandate((int)Math.Round((before - data.TaxRate) * 100f));
    }

    public List<Kingdom> GetKingdomNeighbours()
    {
        List<Kingdom> neighbours = new();
        foreach (var kingdom in World.world.kingdoms)
        {
            if (kingdom.IsInSameEmpire(CoreKingdom))continue;
            if (IsNeighbourWith(kingdom))
            {
                if (!neighbours.Contains(kingdom))
                {
                    neighbours.Add(kingdom);
                }
            }
        }

        return neighbours;
    }
    
    public List<Actor> GetMembersWithTrait(string trait)
    {
        List<Actor>  list = new List<Actor>();
        foreach (Actor actor in EmpirePopulation.Enumerate(kingdoms_hashset))
        {
            if (actor.hasTrait(trait))
            {
                list.Add(actor);
            }
        }
        return list;
    }

    public override IEnumerable<City> getCities()
    {
        return EmpireMembershipService.EnumerateCities(this);
    }

    public bool IsNeedToExam()
    {
        if (data.last_exam_timestamp <= 0) 
        {
            return true;
        }

        if (Date.getYearsSince(data.last_exam_timestamp)>=4)
        {
            return true;
        }
        return false;
    }

    public new void AddRenown(int value)
    {
        this.CoreKingdom.data.renown += value;
        if (this.CoreKingdom.data.renown<=0)
        {
            this.CoreKingdom.data.renown = 0;
        }
    }

    public bool IsNeedToOfficeExam()
    {
        if (data.last_office_exam_timestamp == -1L) return true;
        if (Date.getYearsSince(data.last_office_exam_timestamp)>=1)
        {
            return true;
        }
        return false;
    }

    public new long getTotalDeaths()
    {
        long deaths = 0;
        foreach(Kingdom kingdom in kingdoms_hashset)
        {
            deaths += kingdom.getTotalDeaths();
        }
        return deaths;
    }

    public void StartEmpireExam()
    {
        this.data.last_exam_timestamp = World.world.getCurWorldTime();
    }

    public int GetLastExamYear()
    {
        return Date.getYearsSince(this.data.last_exam_timestamp);
    }

    public string GetCulture()
    {
        return CultureService.GetEmpireDefaultCulture(this);
    }

    private string GetNamingCulture()
    {
        string cultureName = GetCulture();
        return !string.IsNullOrWhiteSpace(cultureName) || CoreKingdom == null
            ? cultureName
            : CultureService.GetRealmCulture(CoreKingdom);
    }
    public bool IsAllowToMakeWar()
    {
        if (CurrentMoney<0)
        {
            return true;
        }
        return false;
    }

    // 开国条写下的国号(建国提示同用)：挂上中央国之后取国号会读中央国的自定国号，那时还带着旧爵号(如"某某 边疆伯爵领")
    private string _foundingName;

    public string FoundingName() => string.IsNullOrWhiteSpace(_foundingName) ? GetEmpireName() : _foundingName;

    public string EnsureEmpireCoreName()
    {
        if (data == null) return "";
        if (!string.IsNullOrWhiteSpace(data.core_name)) return data.core_name;
        string coreName = "";
        try
        {
            coreName = ExtractEmpireCoreName();
            if (string.IsNullOrWhiteSpace(coreName)) coreName = EmpireCraft.Scripts.GeneralSystems.ColonySystem.SovereignName(CoreKingdom);
        }
        catch
        {
            coreName = "";
        }
        if (string.IsNullOrWhiteSpace(coreName)) coreName = data.name ?? "";
        if (!string.IsNullOrWhiteSpace(coreName))
        {
            try { data.core_name = coreName; } catch { }
        }
        return coreName;
    }

    private string ExtractEmpireCoreName()
    {
        if (string.IsNullOrWhiteSpace(data.name)) return "";
        if (OverallHelperFunc.TryExtractEnglishPrefixedCountryName(data.name, out string prefixedName))
        {
            string localizedPrefix = OverallHelperFunc.LocalizeDirectPrefix(data);
            string[] coreParts = prefixedName.SplitNameParts();
            if (!string.IsNullOrWhiteSpace(localizedPrefix) && coreParts.Length > 1 &&
                string.Equals(coreParts[0], localizedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return OverallHelperFunc.JoinNameParts(coreParts.Skip(1).ToArray());
            }
            return prefixedName;
        }

        string typeKey = string.IsNullOrWhiteSpace(data.empire_type_key)
            ? OverallHelperFunc.ResolveEmpireTypeKey(CoreKingdom?.GetRegime(), CoreKingdom)
            : data.empire_type_key;
        string typeName = string.IsNullOrWhiteSpace(typeKey) ? "" : LM.Get(typeKey);
        if (ShowsWesternOrdinal())
        {
            string ordinalName = OverallHelperFunc.StripLocalizedTypeSuffix(data.name,
                GetOrdinalText(data.western_ordinal) + typeName);
            if (!string.Equals(ordinalName, data.name.Trim(), StringComparison.Ordinal))
                return ordinalName.UseLocalizedNameSeparator();
        }
        string strippedName = OverallHelperFunc.StripLocalizedTypeSuffix(data.name, typeName);
        if (!string.Equals(strippedName, data.name.Trim(), StringComparison.Ordinal))
        {
            string localizedPrefix = OverallHelperFunc.LocalizeDirectPrefix(data);
            if (!string.IsNullOrWhiteSpace(localizedPrefix))
            {
                string[] separators = { ModClass.NARROW_SPACE + ModClass.NARROW_SPACE, ModClass.NARROW_SPACE, " " };
                foreach (string separator in separators)
                {
                    string prefix = localizedPrefix + separator;
                    if (!strippedName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    strippedName = strippedName.Substring(prefix.Length).Trim();
                    break;
                }
            }
            return strippedName.UseLocalizedNameSeparator();
        }

        string[] nameParts = data.name.SplitNameParts();
        return nameParts.Length > 0 ? nameParts[0] : "";
    }

    public string GetEmpireName()
    {
        if (CoreKingdom?.HasCustomCountryNaming() == true)
        {
            string customName = CoreKingdom.GetCustomCountryShortName();
            if (!string.IsNullOrWhiteSpace(customName)) return customName;
        }
        if (data == null) return CoreKingdom?.GetKingdomName() ?? "";
        // 藩国受赐的国号(见 SubTianxia.Bestow)
        if (SubTianxia.BestowedName(CoreKingdom) is { Length: > 0 } bestowed) return bestowed;
        if (!string.IsNullOrWhiteSpace(data.core_name)) return data.core_name;
        if (string.IsNullOrWhiteSpace(data.name)) return CoreKingdom?.GetKingdomName() ?? "";
        return EnsureEmpireCoreName();
    }

    // 军阀时期(见 WarlordEraSystem)：帝国核心范围内的国家按中央/临时政府/军阀改称
    public string GetEmpireFullName()
    {
        // 复辟帝制期间(见 RestorationSystem)：国号改为"某某帝国"
        if (RestorationSystem.IsProclaimed(this)) return RestorationSystem.ImperialName(this);
        string baseName = GetBaseEmpireFullName();
        return WarlordEraSystem.DecorateName(this, baseName);
    }

    // 国号后缀词库的版本：词库内容有调整时加一，旧国号会按新词库核对一次
    private const int SuffixPoolVersion = 1;

    public string GetBaseEmpireFullName()
    {
        if (data == null) return "";
        try
        {
            if (CoreKingdom?.HasCustomCountryNaming() == true)
            {
                if (ModernEmpires.CustomName(this) is { Length: > 0 } imperial) return imperial;
                return CoreKingdom.GetCustomCountryFullName(GetEmpireName());
            }
            string coreName = SubTianxia.BestowedName(CoreKingdom) is { Length: > 0 } bestowed ? bestowed : EnsureEmpireCoreName();
            if (string.IsNullOrWhiteSpace(coreName)) return data.name ?? "";
            // "有明朝鲜国"(见 VassalCourt.Bind)
            coreName = VassalCourt.FormalName(CoreKingdom, coreName);
            // 二元帝国合称"某某-某某帝国"
            coreName = ModernEmpires.DualName(this, coreName);
            // 改制共和后国号后缀按执政理念取
            string ideologySuffix = CoreKingdom?.GetOrCreate().ideology_country_suffix;
            // 没经过改制就成了共和国的(直接组建政府、旧存档)补一个后缀，免得国号只剩核心名
            // 现代政体在年度结算把它标成共和国以前(SyncWithRegime 一年一次)也照此补，不落到政体帝国类别"现代国家"上
            if (string.IsNullOrWhiteSpace(ideologySuffix) && CoreKingdom != null &&
                (IsRepublicState || CoreKingdom.GetRegime()?.type == RegimeType.Modern))
                ideologySuffix = CoreKingdom.GetOrCreate().ideology_country_suffix =
                    PartySystem.PickCountrySuffix(this, IdeologyFamilies.StateIdeology(this));
            // 国号后缀词库更新后(如华夏补了"民国"等后缀)：旧国号的后缀不在本文化、本理念的现行词库里，重新挑一次
            if (!string.IsNullOrWhiteSpace(ideologySuffix) && CoreKingdom != null &&
                CoreKingdom.GetOrCreate().ideology_suffix_pool_version < SuffixPoolVersion)
            {
                var extra = CoreKingdom.GetOrCreate();
                extra.ideology_suffix_pool_version = SuffixPoolVersion;
                PartyIdeology stateIdeology = IdeologyFamilies.StateIdeology(this);
                List<string> pool = PartySystem.CountrySuffixPool(InstitutionSystem.GetCustomsCulture(this), stateIdeology);
                if (pool.Count > 0 && !pool.Contains(ideologySuffix))
                    ideologySuffix = extra.ideology_country_suffix = PartySystem.PickCountrySuffix(this, stateIdeology);
            }
            if (!string.IsNullOrWhiteSpace(ideologySuffix))
            {
                // 国名已带国体字样的不叠(见 OverallHelperFunc.MergeStateSuffix)
                string ideologyName = coreName, ideologyTail = ideologySuffix;
                OverallHelperFunc.MergeStateSuffix(ref ideologyName, ref ideologyTail);
                return OverallHelperFunc.JoinNameParts(ideologyName, ideologyTail);
            }
            // 从属之国不用帝号：全称只称"某国"，不带帝国、朝的后缀与序数、美号(见 EmpireFormationService.StyledAsSubject)
            if (EmpireFormationService.StyledAsSubject(CoreKingdom))
                return OverallHelperFunc.FormatEmpireFullName(coreName, LM.Get("subject_realm_suffix"), "", GetNamingCulture());

            if (string.IsNullOrWhiteSpace(data.empire_type_key))
                data.empire_type_key = OverallHelperFunc.ResolveEmpireTypeKey(CoreKingdom?.GetRegime(), CoreKingdom);

            string typeKey = data.empire_type_key;
            string typeName = string.IsNullOrWhiteSpace(typeKey) ? "" : LM.Get(typeKey);
            if (string.IsNullOrWhiteSpace(typeName) || string.Equals(typeName, typeKey, StringComparison.Ordinal))
                typeName = "";

            // 手选的后缀顶替政体给的那个(EmpireData.suffix_choice)
            if (!string.IsNullOrWhiteSpace(data.suffix_choice)) typeName = data.suffix_choice.Trim();
            // 日本的朝廷没有后缀(见 JapanCourt)
            else if (JapanCourt.IsCourt(this)) typeName = "";
            // 国名已带国体字样的不叠(见 OverallHelperFunc.MergeStateSuffix)
            OverallHelperFunc.MergeStateSuffix(ref coreName, ref typeName);

            string localizedPrefix = OverallHelperFunc.LocalizeDirectPrefix(data);
            if (ShowsWesternOrdinal())
            {
                if (!OverallHelperFunc.IsHolyPrefix(data)) localizedPrefix = "";
            }
            return OverallHelperFunc.FormatEmpireFullName(coreName, typeName, localizedPrefix, GetNamingCulture()) +
                   OverallHelperFunc.SurnameSuffix(data);
        }
        catch
        {
            return data.name ?? "";
        }
    }

    // 剧本的国号(见 WorldMapScenario.BuildEmpires)，下一个立的帝国从头就用它、用完清空。以前先按法理定国号再改回剧本的，
    // 第一位皇帝的在位记录、即位记载都写成法理名，世系里李隆基是"雍"、李亨才是"唐"，同一家族像是改了国号
    // (用户 2026-11-04 转玩家"国号也给换了""哪怕是同一个家族的也会有问题")。分立沿用原朝国号的也走这里(见 EmpirePartitionSystem.Split)
    internal static string ScriptedFoundingName;
    // 分立另立的帝国法理仍按选号规则起的名命名(见 EmpireManager.BindFoundingCore)：国号沿用原朝，法理不跟原朝的同名
    internal string SplitCoreName { get; private set; }

    private EmpireFoundingNameChoice SelectFoundingEmpireName(Kingdom kingdom, EmpireCore riseCore)
    {
        KingdomTitle mainTitle = kingdom?.GetMainTitle();
        SpecificClan clan = kingdom.RulerPerson().Identity?._specificClan;
        string ancestralEmpireName = "";
        Vector2 ancestralEmpirePosition = default;
        if (clan?.HasHistoryEmpire() == true)
        {
            var historyRecord = clan.GetHistoryEmpire();
            ancestralEmpireName = historyRecord.name;
            ancestralEmpirePosition = historyRecord.pos;
        }

        KingdomTitle ancestralTitle = kingdom?.GetAncestralMainTitleCandidate();
        // 君主名下的主头衔(按人，没有实体也取得到，见 TitleHolders)
        KingdomTitle ownedTitle = TitleHolders.MainTitle(kingdom.RulerPerson());
        string coreName = EmpireCoreManager.GetFoundingEmpireName(riseCore);
        if (string.IsNullOrWhiteSpace(coreName)) coreName = riseCore?.name;

        // 按称帝路线定国号：宗室复国沿用前朝国号(加方位)；承续法统而非前朝血脉的，用家族发迹地的
        // 法理，其次都城所在的法理；其余路线(及非剧情称帝)仍按原规则，主法理优先。
        EmpireFormationRoute route = kingdom?.GetOrCreate().empire_formation_route ?? EmpireFormationRoute.None;
        // 天下之名(华夏据有法理、复国，西方用本帝国法理名)：有就照它，没有照旧规则(见 RealmNamingSystem)
        EmpireFoundingNameChoice realmChoice = RealmNamingSystem.SelectFoundingName(this, kingdom, riseCore, route);
        if (realmChoice != null) return realmChoice;
        EmpireFoundingNameChoice choice = null;
        if (route == EmpireFormationRoute.Restoration && !string.IsNullOrWhiteSpace(ancestralEmpireName))
        {
            choice = new EmpireFoundingNameChoice(ancestralEmpireName, EmpireFoundingNameSource.AncestralEmpire);
        }
        else if (route == EmpireFormationRoute.Legitimacy)
        {
            string originTitleName = clan?.GetAncestralCity()?.GetTitle()?.data?.name;
            string capitalTitleName = kingdom?.capital?.GetTitle()?.data?.name;
            if (!string.IsNullOrWhiteSpace(originTitleName))
                choice = new EmpireFoundingNameChoice(originTitleName, EmpireFoundingNameSource.ClanOriginTitle);
            else if (!string.IsNullOrWhiteSpace(capitalTitleName))
                choice = new EmpireFoundingNameChoice(capitalTitleName, EmpireFoundingNameSource.CapitalTitle);
        }
        choice ??= EmpireFoundingNameRules.Select(mainTitle?.data?.name,
            ancestralEmpireName, ancestralTitle?.data?.name, ownedTitle?.data?.name, coreName,
            EmpireCraft.Scripts.GeneralSystems.ColonySystem.SovereignName(kingdom));
        // 子天下的法理不作帝号，没有别的可取就用美号(见 SubTianxia.NameBarred)
        if (SubTianxia.NameBarred(choice.Name, kingdom) && RealmNamingSystem.PickGrandName(CultureService.GetRealmCulture(kingdom),
                TianxiaSystem.LeadOf(kingdom.capital), kingdom.id, out string grandPrefix) is { Length: > 0 } grand)
        {
            data.directPre = grandPrefix;
            return new EmpireFoundingNameChoice(grand, EmpireFoundingNameSource.GrandName);
        }
        if (choice.Source == EmpireFoundingNameSource.AncestralEmpire)
        {
            data.directPre = GetDir(ancestralEmpirePosition);
        }
        return choice;
    }

    private void RecordFoundingNameHistory(EmpireFoundingNameChoice choice, Actor founder)
    {
        if (choice == null || founder == null) return;
        // 华夏照史书口吻写为什么叫这个名字(用户 2026-12-12 "给世界提示，比如为什么叫这个名字")，并上世界提示
        string reason = EmpireCraft.Scripts.GeneralSystems.RealmNamingSystem.FoundingNameReason(this, choice, founder.getName());
        string content = !string.IsNullOrWhiteSpace(reason)
            ? reason
            : string.Format(LM.Get("history_empire_name_selected"), founder.getName(),
                string.Format(LM.Get(choice.SourceLocalizationKey), choice.SourceName), GetEmpireName());
        this.RecordHistory(directContent: content, actorId: founder.id,
            kingdomId: CoreKingdom?.id ?? -1L, prepend: true);
        if (!string.IsNullOrWhiteSpace(reason)) TranslateHelper.LogEventMessage(reason, CoreKingdom);
    }

    private void MoveToEmpireCapital(Actor actor)
    {
        if (CoreKingdom?.capital?._city_tile==null) return;
        actor.joinCity(this.CoreKingdom.capital);
        actor.goTo(this.CoreKingdom.capital._city_tile);
    }

    private void SyncCoreKingdomReference()
    {
        if (data == null) return;
        data.empire = CoreKingdom?.id ?? -1L;
        data.last_core_kingdom_id = CoreKingdom?.id ?? data.last_core_kingdom_id;
    }
    //提供岁币
    public void StartToGive()
    {
        if (TreasurySystem.Enabled(CoreKingdom))
        {
            if (!IsNeedToGive()) return;
            data.timestamp_given_time = World.world.getCurWorldTime();
            // 先勾掉到期、失效的，不多付一笔
            foreach (Kingdom lapsed in given_Kingdoms.Where(k => k != null && k.NeedToRemoveGivenAlliance()).ToArray()) lapsed.RemoveGivenAlliance();
            var recipients = given_Kingdoms.Where(k => k != CoreKingdom && TreasurySystem.Enabled(k)).Distinct().ToArray();
            int available = StateSettlementSystem.DiscretionaryFunds(CoreKingdom);
            var report = TreasurySystem.Report(CoreKingdom);
            long incomeLimit = report.months > 0 ? report.stable_income / 10 : available / 10;
            int totalBudget = (int)Math.Min(available / 10, incomeLimit);
            data.given_annual_quotes ??= new Dictionary<long, int>();
            foreach (long id in data.given_annual_quotes.Keys.Where(id => !recipients.Any(k => k.id == id)).ToArray())
                data.given_annual_quotes.Remove(id);
            foreach (Kingdom recipient in recipients)
                if (!data.given_annual_quotes.ContainsKey(recipient.id))
                    data.given_annual_quotes[recipient.id] = Math.Max(1, CityPopulationSystem.FiscalHouseholds(recipient) / 20);
            // 先覆盖能完整履约的协定，避免把预算分成所有协定都不够的碎款。
            foreach (Kingdom recipient in recipients.OrderBy(k => data.given_annual_quotes[k.id]).ThenBy(k => k.id))
            {
                int quote = Math.Max(1, data.given_annual_quotes[recipient.id]);
                if (quote > totalBudget || !TreasurySystem.TrySpend(CoreKingdom, quote, TreasuryCategory.Gift))
                { recipient.RemoveGivenAlliance(); continue; }
                totalBudget -= quote;
                recipient.AddMoney(quote, TreasuryCategory.Gift);
            }
            return;
        }
        data.timestamp_given_time = World.world.getCurWorldTime();
        var tempGiven = given_Kingdoms.ToList();
        foreach (var kingdom in tempGiven)
        {
            if (AncientWarfareCompatibility.Owns(kingdom)) continue;
            if (CoreKingdom.GetMoney() <= 0 || kingdom.NeedToRemoveGivenAlliance())
            {
                kingdom.RemoveGivenAlliance();
                continue;
            }
            // 岁赐按人口(无小人模式按户，和单位个数同一量级)
            int gift = (CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Households(this) : countUnits()) / 2;
            CoreKingdom.SubMoney(gift);
            kingdom.AddMoney(gift);
        }
    }
    public bool IsNeedToGive()
    {
        return Date.getYearsSince(data.timestamp_given_time) >= 1;
    }
    
    //新皇登基
    private long _unregisteredEmperorRepairAttempt = -1L;

    // 自愈：皇帝在位，但当前这一朝的历史记录属于别人（空位期留下的记录，或即位登记中途失败），
    // 或即位时间记的是别人(reign_emperor_id)，说明这位皇帝从未完成即位登记——皇室、年号、在位历史都还停在上一任，
    // 年号、在位年数会从上一任起一直累加。后一种：继承人本是别国(兀鲁思、封国)君主时中央直接改成他的国
    // (EmpireCraftKingdomBehCheckKing.ChooseKingFromHeir)、中央灭亡改立别的成员国(TryRepairState)，都不经 setKing，
    // 当前这一朝的记录又是记事时按当今补开的，以前看不出来(用户 2026-10-21 截图：游牧汗国一位先汗"在位 136 年"，
    // 是几位汗的在位年数连在一起)。这里补做一次完整的即位处理。每位皇帝只尝试一次，避免即位处理本身出错时每帧重试。
    private void RepairUnregisteredEmperor()
    {
        // 要不要补按人判(君主改纯数据的国里皇帝没有实体，见 KingdomRulers)；真要补做即位处理才请皇帝本人出面，办完并回
        PersonView reigning = EmperorPerson;
        long reigningId = reigning.Id;
        if (!reigning.Alive || reigningId <= 0) return;
        FollowEmperorRekey(reigning);
        // 旧档没记即位登记的是谁：校正一次旧的在位年数(见 ReignRecordSystem.RepairLegacyTenure)，当今算已登记
        if (data.reign_emperor_id < 0)
        {
            ReignRecordSystem.RepairLegacyTenure(this);
            data.reign_emperor_id = reigningId;
        }
        bool foreignPage = data.currentHistory != null && data.currentHistory.id != reigningId;
        if (!foreignPage && data.reign_emperor_id == reigningId) return;
        if (_unregisteredEmperorRepairAttempt == reigningId) return;
        Actor emperor = KingdomRulerSummon.Take(this, null, out bool fresh);
        // 落成不了(进了落成的冷却表)：不记"试过了"，冷却过了下个月再请(冷却期内 Take 只是查一次表)。
        // 以前这时已记上，本局不再试，年号、本朝记录一直停在上一任，读档才重试
        if (emperor?.data == null) return;
        LogService.LogWarning($"帝国 {GetEmpireName()} 的皇帝 {reigning.Name} 未完成即位登记，补做即位处理。");
        // 为这件事落成的换了编号：这一位照新编号记"试过了"，并回后不再重试
        _unregisteredEmperorRepairAttempt = emperor.data.id;
        try
        {
            // 登记过、本朝记录却是别人的(旧有的那种)：照旧只补登记。拿落成后眼下的编号比：为这件事落成的换了编号，
            // 登记的编号已跟到新编号(见 OnEmperorRekeyed)，再拿落成前的旧编号比恒不相等，这一种永远补不上
            if (data.reign_emperor_id == emperor.data.id)
            {
                NewEmperor(emperor);
                return;
            }
            // 上一位登记过的君主的本朝记录还开着(没经 EmperorLeft 收进史书)：按他的即位时间收起，不随新开的一页丢掉
            if (foreignPage && data.currentHistory != null && data.currentHistory.id > 0 &&
                data.currentHistory.id == data.reign_emperor_id)
            {
                data.currentHistory.total_time = Date.getYearsSince(data.newEmperor_timestamp);
                data.history.Add(data.currentHistory);
                data.currentHistory = null;
            }
            CompleteSuccession(emperor);
        }
        finally { KingdomRulerSummon.Release(emperor, fresh); }
    }

    // 没有实体的皇帝为办事落成会换单位编号(人物编号跟着换)，而即位登记、本朝记录、权臣记的"哪位皇帝"、篡位者都按编号记：
    // 本朝记录按族谱身份还是他，就把这几处编号跟到现在的编号，不当成换了人(否则每落成一回就补做一次即位、扣一次正统)。
    // 皇帝一直是实体的(有小人的模式、古战)编号不变，这里什么都不做
    private void FollowEmperorRekey(PersonView reigning)
    {
        long now = reigning.Id, identityId = reigning.Identity?.id ?? -1L;
        EmpireCraftHistory page = data?.currentHistory;
        if (now <= 0 || identityId <= 0 || page == null || page.identity_id != identityId || page.id == now) return;
        long before = page.id;
        page.id = now;
        OnEmperorRekeyed(before, now);
    }

    // 皇帝换了单位编号(落成、并回)：帝国层按编号记的几处跟到新编号。上面是事后按族谱身份补认；
    // 换编号那一刻就知道新旧编号的(KingdomRulers.OnRekeyed)可以直接调这里，不必等到下个月补认
    internal void OnEmperorRekeyed(long before, long now)
    {
        if (data == null || before <= 0 || now <= 0 || before == now) return;
        if (data.currentHistory != null && data.currentHistory.id == before) data.currentHistory.id = now;
        if (data.reign_emperor_id == before) data.reign_emperor_id = now;
        if (data.powerful_minister_emperor_id == before) data.powerful_minister_emperor_id = now;
        if (data.minister_usurper_id == before) data.minister_usurper_id = now;
        if (_unregisteredEmperorRepairAttempt == before) _unregisteredEmperorRepairAttempt = now;
        // 诸部议事会的名单也按编号记(不止皇帝，议事的各部首领落成、并回都经这里)：一并跟上，免得下个月当成新人再记一遍"入议事会"
        TribalCouncilSystem.Rekeyed(this, before, now);
    }

    // 没有实体的先帝离位收页(君主改纯数据的国里皇帝多是纯数据人，寿终、病故、被废都没有实体，见 KingdomRulers.Left)：
    // 同 EmperorLeft(Actor)，名字、宗族、年纪照族谱身份读。identity 是先帝的族谱身份(身故的也还在族谱里)，id 是他在位时的人物编号
    internal void EmperorLeftData(PersonalClanIdentity identity, long id)
    {
        if (identity == null && id <= 0) return;
        EmperorLeft(null, identity, id);
    }

    // 即位后续：帝国核心换了君主之后的整套处理——即位登记(NewEmperor)、记入个人经历、重立储君、汗位更替之乱、
    // 哈里发更替之乱、水土(改从游牧的成员逢乱自立)、即位分封(兀鲁思、分割继承)。setKing(KingdomPatch.new_emperor)、
    // 继承人带着自己的国入继(EmpireCraftKingdomBehCheckKing.ChooseKingFromHeir，中央直接改成他的国)、中央灭亡改立别国后的
    // 月度补登记(RepairUnregisteredEmperor)都走这里。以前后两条路只换了人：汗国的新汗多是兀鲁思的汗(上一位分封出去的兄弟、
    // 儿子)，换汗走的正是中央改国这条路，不乱、不分封，和"大汗死后会分裂"的基调相反。
    // 同一次换君只走一遍：这位已经即位登记过(reign_emperor_id)就不再走(同一位皇帝挪到新中央也不算换君)；
    // 即位被拒(宪制不许、建不起宗族)、没登记上的没有后续
    public void CompleteSuccession(Actor emperor)
    {
        if (emperor?.data == null || data == null || data.reign_emperor_id == emperor.data.id) return;
        NewEmperor(emperor);
        if (data.reign_emperor_id != emperor.data.id) return;
        // 兼领的称号随人不随位：新君要重新获认(见 CoTitleSystem)
        CoTitleSystem.OnSucceeded(this, emperor);
        if (!RepublicSystem.IsRepublic(this))
            emperor.RecordPersonalHistory(string.Format(LM.Get("personal_history_became_emperor"), GetEmpireName()),
                "personal_history_became_emperor", major: true);
        CoreKingdom?.RemoveHeir();
        // 雄主之后第一次换汗：先按法理分兀鲁思给新汗的兄弟，再判汗位更替之乱——雄主一死，诸子各据一方
        // (用户 2026-10-21 选"游牧雄主死后真分裂"：以前先判后分，新分的兀鲁思不在其列，雄主死了只丢一成)
        bool heroSplit = UnificationSystem.HeroTurmoilPending(this);
        // 汗国崩解：正统太低的汗国大汗一死，同样先分兀鲁思，再让诸部(连同新分的)当场各自为汗，代替汗位更替之乱
        // (见 NomadCycleSystem.KhanateCollapse)。正统在分封之前看，分封论功给的天命不算
        int legitimacy = Legitimacy;
        bool collapse = NomadCycleSystem.CollapseDue(this);
        if (heroSplit || collapse)
        {
            EnfeoffmentHelper.OnEmperorSucceeded(this);
            // 原版各国的城市名单要到下一帧才重排：先排好，新分的兀鲁思才数得出城、算得进下面的自立与崩解
            World.world?.kingdoms?.beginChecksCities();
        }
        // 汗国新汗即位：积弊深重或正统低落时各兀鲁思可能据地自立(雄主之后第一次换汗必乱，见 NomadCycleSystem)，
        // 平常先于即位分封——这一回新分出去的兄弟不在其列。
        // 汗位更替之乱、哈里发更替之乱各自查大分裂冷却(见 UpheavalGuard，用户 2026-10-21 选)：前一路开了分裂进程(预警，
        // 见 SchismSystem)，后一路随即被"已有分裂进程"挡住，同一次即位不再叠加；土崩瓦解收束期内两路都不判。
        // 水土(ShuiTuSystem)不算大分裂，不在此列
        if (collapse) NomadCycleSystem.KhanateCollapse(this, legitimacy);
        else NomadCycleSystem.OnKhanSucceeded(this);
        // 新哈里发即位：积弊深重或正统低落时世袭的埃米尔可能举兵自立(哈里发更替之乱，见 NomadCycleSystem)
        NomadCycleSystem.OnCaliphSucceeded(this);
        // 定居帝国换了君主：改从游牧的成员逢乱可能据地自立(见 ShuiTuSystem)
        ShuiTuSystem.OnSuzerainSucceeded(this);
        // 即位分封(按法理把土地封给新君的兄弟)；雄主之后的那一次已在上面分过
        if (!heroSplit && !collapse) EnfeoffmentHelper.OnEmperorSucceeded(this);
    }

    // 共和国元首更替、复辟迎回旧君：不是篡位，不触发分裂、内战、改国号那一套
    public bool InstallHeadOfState(Actor actor)
    {
        Kingdom core = CoreKingdom;
        City capital = core?.capital;
        if (actor == null || actor.isRekt() || !actor.isAlive() || core == null || capital == null) return false;
        if (ConstitutionalSuccessionSystem.ThroneBound(this) &&
            !ConstitutionalSuccessionSystem.CanInherit(this, actor)) return false;
        if (IsEmperorBody(actor)) return true;
        // 前任元首名下的头衔按人取(没有实体的前任也取得到，见 TitleHolders)
        Actor previousHead = EmperorBody;
        List<long> stateTitleIds = SnapshotSovereignTitles(previousHead, core);
        if (previousHead == null)
            foreach (long titleId in TitleHolders.Titles(EmperorPerson))
                if (!stateTitleIds.Contains(titleId)) stateTitleIds.Add(titleId);
        // 任免按人走(见 KingdomRulers)：他在别国的君位、本国前任的君位都出缺，再坐上
        Kingdom formerRealm = KingdomRulers.RealmOf(actor);
        if (formerRealm != null && formerRealm != core) KingdomRulers.Vacate(formerRealm);
        KingdomRulers.Vacate(core);
        actor.joinCity(capital);
        actor.setKingdom(core);
        _completingMinisterUsurpation = true;
        try { KingdomRulers.Appoint(core, actor); }
        finally { _completingMinisterUsurpation = false; }
        bool installed = IsEmperorBody(actor);
        if (installed) TransferSovereignTitles(previousHead, actor, core, stateTitleIds);
        return installed;
    }

    private static List<long> SnapshotSovereignTitles(Actor head, Kingdom core)
    {
        HashSet<long> titleIds = new HashSet<long>(head?.GetOwnedTitle() ?? new List<long>());
        if (core != null)
        {
            foreach (long titleId in core.GetRealmTitleIds()) titleIds.Add(titleId);
        }
        return titleIds.Where(titleId => titleId > 0 &&
            ModClass.KINGDOM_TITLE_MANAGER.get(titleId) != null).ToList();
    }

    private static void TransferSovereignTitles(Actor previousHead, Actor newHead, Kingdom core,
        IEnumerable<long> titleIds)
    {
        if (newHead == null || core == null || titleIds == null) return;
        foreach (long titleId in titleIds.Distinct())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(titleId);
            if (title == null || title.isRekt()) continue;
            if (previousHead != null && previousHead != newHead)
                previousHead.GetOwnedTitle()?.Remove(title.id);
            if (title.owner != null && title.owner != newHead)
                title.owner.GetOwnedTitle()?.Remove(title.id);
            newHead.AddOwnedTitle(title);
            title.owner = newHead;
            if (title.main_kingdom == core || core.IsTitleWithinRealm(title))
                core.RegisterRealmTitle(title);
        }
        core.TransferRealmTitlesToRuler(newHead);
    }

    private bool IsRepublicState => data?.constitutional_economy?.is_republic == true;
    // 没有王朝的国家：共和国，以及穿越政权(元老院选主席，见 TransmigrantSystem.Governs)——不定年号、不算篡位改朝、不改国号
    private bool NoDynasty => IsRepublicState || TransmigrantSystem.Governs(this);

    public void NewEmperor(Actor actor, bool isNew = false)
    {
        if (actor == null) return;
        if (ConstitutionalSuccessionSystem.ThroneBound(this) &&
            !ConstitutionalSuccessionSystem.CanInherit(this, actor)) return;
        actor.SetEmpire(this);
        if (!NoDynasty) RegnalNameService.OnEmperorCrowned(this, actor);
        // 共和国元首、穿越政权的主席按选举更替，不扣正统
        if (NoDynasty) isNew = true;
        // 选帝侯推举的皇帝(选帝制)是正常换届，不吃普通即位的 -20；篡位、政变、权臣代立不走选举，照旧扣
        if (!isNew && !HolyRomanSystem.Electing)
        {
            AddMandate(-20);
        }
        string nameEmpire = "";
        SpecificClan previousRoyalClan = EmpireSpecificClan;
        Clan previousEmpireClan = EmpireClan;
        actor.CheckSpecificClan();
        //检查帝国分裂
        var currentSpecificClan = actor.GetSpecificClan();
        if (currentSpecificClan != previousRoyalClan && data.empire_specific_clan != -1L &&
            IsDynasticSuccessor(actor, previousRoyalClan, previousEmpireClan))
        {
            currentSpecificClan = RestoreDynasticSuccessorClan(actor, previousRoyalClan, previousEmpireClan);
            LogService.LogInfo($"修复皇位继承宗族：{actor.getName()} 继承原皇族，不更改国号");
        }
        if (currentSpecificClan == null)
        {
            LogService.LogError($"新皇 {actor.getName()} 无法建立宗族身份，取消帝国继承处理");
            return;
        }
        // 有些继位直接换了中央或君主，没有调用旧君退位；在开新页前保留上一位的记录。
        if (data.currentHistory is { id: > 0 } previous && previous.id != actor.id)
            CloseCurrentReignRecord();
        // 篡位的连带后果（分裂、内战、改国号、清空帝系）牵涉大量外部状态，任何一步抛异常都不能
        // 打断下面的即位登记——否则皇室、年号、历史都停留在上一任，年号会一直累加下去。
        // 选帝制(神圣罗马式)换了家族是正常换届，不算篡位
        // 华夏原始政体推举共主(禅让，见 ShanrangSystem)：换了氏族也是正常换届
        // 希腊的将军入主、罗马的军团拥立：换了皇家，国号、颜色、成员国照旧(见 WesternThrones)
        bool keepsRealm = WesternThrones.KeepsRealm(CoreKingdom, actor.GetPersonalIdentity());
        bool usurpation = !keepsRealm && currentSpecificClan != previousRoyalClan && data.empire_specific_clan != -1L &&
                          !NoDynasty && !HolyRomanSystem.IsElective(this) && !ShanrangSystem.Elective(this);
        try
        {
            if (usurpation)
            {
                LogService.LogInfo("篡位逻辑");
                LogService.LogInfo($"上一任皇室: {EmpireSpecificClan?.name??"None"}");
                LogService.LogInfo($"皇室活人: {EmpireSpecificClan?.Count??0}");
                LogService.LogInfo($"合法继承人: {EmpireSpecificClan?.all_valid_members.Count??0}");
                // 被篡也算前朝亡了：同一个帝国换了姓，不走解散，亡国时间要在这里记，宗室才打得了旧号(见 RealmNamingSystem.OldDynastyHeir)
                if (previousRoyalClan != null) previousRoyalClan.empire_fall_timestamp = World.world.getCurWorldTime();
                // 换了一家，王朝出身重记
                DynastyOrigin.OnUsurped(this, previousRoyalClan, actor);
                // 忠臣殉国、前朝故地不仕新朝(见 LoyalistSystem)；改国号之前办，史书写的是旧号
                if (previousRoyalClan != null) LoyalistSystem.OnFall(this, previousRoyalClan, actor);
                // 先朝宗室可能在离篡位者都城最远的那一半另立朝廷(看原来的法统，下个月起事，见 EmpirePartitionSystem)
                if (previousRoyalClan != null)
                    EmpirePartitionSystem.QueueRestoration(this, previousRoyalClan, data.core_name, Mandate,
                        _completingMinisterUsurpation);
                // 前朝宗室：受禅的封旧君奉祀、日后看新君弑不弑，篡弑的当场弑君、诛宗室、抄家(名分由调用方声明，见 FallenDynastySystem)；
                // 改国号之前办，史书写的是旧号
                if (previousRoyalClan != null) FallenDynastySystem.OnUsurped(this, previousRoyalClan, actor);
                AddMandate(-30);
                // 世家：篡位者出自世家则多附之，起于寒门则耻之(见 GentrySystem)
                GentrySystem.OnUsurpation(this, actor);
                foreach (var k in kingdoms_list.ToList())
                {
                    if (_completingMinisterUsurpation) break;
                    if (k.IsEmpire()) continue;
                    PersonView memberRuler = k.RulerPerson();
                    if (!memberRuler.Exists) continue;
                    var clan = memberRuler.Identity?._specificClan;
                    if (clan != null && clan.id == data.empire_specific_clan)
                    {
                        leave(k);
                        DiplomacyHelpers.wars.newWar(k, CoreKingdom, WarTypeLibrary.normal);
                    }
                }
                // 宗族建过帝国、且旧帝国在本天下、亡了不太久，才算宗室复辟沿用旧号(见 AncestralNameRule)
                SpecificClan oldHouse = AncestralNameRule.House(this, currentSpecificClan);
                bool restoredHouse = oldHouse != null;
                if (restoredHouse)
                {
                    string beforeName = GetEmpireFullName();
                    var historyRecord = oldHouse.GetHistoryEmpire();
                    data.directPre = GetDir(historyRecord.pos);
                    SetEmpireName(historyRecord.name);
                    // 以前改了号史书一句不提，只能翻族谱才知道为什么叫这个名字
                    if (beforeName != GetEmpireFullName())
                        EventRecorder.Record(this, string.Format(LM.Get("realm_usurper_name_history"), actor.getName(),
                            beforeName, GetEmpireFullName()), actor);
                }
                // 华夏：宗室复辟沿用旧号；其余改朝换代用篡位者的封国名，没有封国用美号(见 RealmNamingSystem.Founding)
                if (RealmNamingSystem.Enabled && RealmNamingSystem.IsHuaxia(this))
                {
                    if (restoredHouse || RealmNamingSystem.NameUsurper(this, actor))
                        currentSpecificClan.RecordHistoryEmpire(this, CoreKingdom.capital);
                }
                else if (CoreKingdom.GetRegime().type == RegimeType.LvLing)
                {
                    data.directPre = "";
                    nameEmpire = actor.culture.getOnomasticData(MetaType.Kingdom).generateName();
                    SetEmpireName(nameEmpire);
                    currentSpecificClan.RecordHistoryEmpire(this, CoreKingdom.capital);
                }
                isNew = true;
                data.history_emperrors.Clear();
                CoreKingdom.updateColor(getColorLibrary().getNextColor(actor.getActorAsset()));
                updateColor(CoreKingdom.getColor());
                foreach (var tk in taken_Kingdoms.ToList())
                {
                    if (AncientWarfareCompatibility.Owns(tk)) continue;
                    tk.RemoveTakenAlliance();
                }

                foreach (var k in kingdoms_list.ToList())
                {
                    if (_completingMinisterUsurpation) break;
                    // 新入帝国未满十年、神力拉入未满期的不随改朝离去(见 MembershipCooldown.Settled)
                    // 不许自立时不离去(见 SecessionGate；不记叛离，leave 那道门拦不到)
                    if (!k.isOpinionTowardsKingdomGood(CoreKingdom)&&Legitimacy<20&&MembershipCooldown.Settled(k)&&
                        !SecessionGate.Forbids("改朝离心", k.data?.name))
                    {
                        this.leave(k);
                        // 不服新朝、离心而去记在各国之主身上(量刑天平的叛逆砝码)
                        if (k.GetEmpire() != this) EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.NoteSecession(k);
                    }
                }
            } 
        
        }
        catch (Exception exception)
        {
            LogService.LogError($"新皇 {actor.getName()} 即位时处理篡位后果失败，继续完成即位登记: {exception}");
            if (usurpation) isNew = true;
        }
        
        if (keepsRealm && currentSpecificClan != previousRoyalClan && data.empire_specific_clan != -1L)
        {
            // 国还是那个国，皇家换了一家：旧皇家记下失国的时候，新皇家从这位算起
            if (previousRoyalClan != null) previousRoyalClan.empire_fall_timestamp = World.world.getCurWorldTime();
            isNew = true;
        }
        data.empire_specific_clan = currentSpecificClan.id;
        if (isNew)
        {
            SetDynastyFounder(actor.id, actor.GetPersonalIdentity()?.id ?? -1L);
            // 改朝换代：前朝最后一位皇帝即末代之君(谥法另论，见 PosthumousNameGenerator)。
            // 王朝积弊按三档承接(用户 2026-10-26，见 DynasticCycleSystem.OnDynastyChanged)：权臣篡位、外戚代立、太后另立、
            // 议立外姓、争位得胜是朝廷里的易代——保留(如司马代魏)；兵变禅让(MilitaryCoupSystem 声明)——减半；其余清空
            if (!NoDynasty) ReignRecordSystem.OnDynastyChanged(this, actor, _completingMinisterUsurpation);
        }
        EmpireClan = actor.clan;
        CoreKingdom?.SetSpecificClan(currentSpecificClan);
        // 开国之君族里没有成年男丁的，补记已成年的子孙(见 VirtualGenealogySystem.EnsureFounderHouse)
        if (isNew && !NoDynasty) VirtualGenealogySystem.EnsureFounderHouse(actor);
        //设定天子身份并移居首都
        if (actor.isOfficer())
        {
            actor.RemoveIdentity();
        }
        actor.SetPeeragesLevel(VassalCourt.IsCourt(this) ? VassalCourt.RulerLevel(CoreKingdom) : PeeragesLevel.peerages_0);
        
        actor.data.renown += 20;
        MoveToEmpireCapital(actor);
        if (NoDynasty)
        {
            data.year_name = "";
            data.newEmperor_timestamp = World.world.getCurWorldTime();
        }
        // 以前一部自立的部落(帝国)换首领不刷继位提示；10-26 起单个部落不再是帝国(见 TribalFissionService)，
        // 部落换首领走原版王国的继位，这里只剩部落联盟，照常提示
        else if (data.has_year_name)
        {
            create_year_name();
            //公屏提示
            TranslateHelper.LogNewEmperor(actor, CoreKingdom.capital, data.year_name, isNew);
        }
        else
        {
            create_year_name();
            TranslateHelper.LogNewEmperorWest(actor, CoreKingdom.capital, isNew);
        }
        
        
        // 即位时间(newEmperor_timestamp，上面定年号时记下)属于这位(见 RepairUnregisteredEmperor)
        data.reign_emperor_id = actor.id;
        //记录历史
        this.RecordNewEmperorHistory(isNew);
        // 这一页记下新君的族谱身份(他日退位、被废后并回人口，或落成换了编号也认得，见 ReignPerson)
        if (data.currentHistory != null && data.currentHistory.id == actor.id)
            data.currentHistory.identity_id = actor.GetPersonalIdentity()?.id ?? -1L;
        RulerTraitSystem.OnCrowned(this, actor);
        // 新君即位大赦天下(只限君主制，见 EmpireLawSystem.OnRulerAccession)
        EmpireLawSystem.OnRulerAccession(CoreKingdom, actor);
        // 君主早逝、皇位更迭频繁推高王朝积弊(用户 2026-10-26，见 DynasticCycleSystem.OnSuccession)
        if (!NoDynasty) DynasticCycleSystem.OnSuccession(this, actor, isNew);
    }

    private bool IsDynasticSuccessor(Actor actor, SpecificClan previousRoyalClan, Clan previousEmpireClan)
    {
        if (actor == null || previousRoyalClan == null) return false;
        if (actor.GetSpecificClan() == previousRoyalClan) return true;
        // 皇族分封出去的支系(某某支)仍是宗室：以前只有立宪保护时才认，先帝之孙因父亲受封分了支，
        // 即位被当成篡位，律令制下随机改了国号，前朝宗室还另立朝廷
        if (SpecificClanManager.SameLineage(actor.GetSpecificClan(), previousRoyalClan)) return true;
        if (previousEmpireClan != null && actor.clan == previousEmpireClan) return true;

        PersonalClanIdentity successorIdentity = actor.GetPersonalIdentity();
        // 父系往上数代出自皇族的(先帝之孙、曾孙，或族谱分户后不在皇族宗族里的宗室)
        PersonalClanIdentity ancestor = successorIdentity;
        for (int generation = 0; generation < 8 && ancestor != null; generation++)
        {
            ancestor = ancestor.father > 0 ? SpecificClanManager.getPerson(ancestor.father) : null;
            if (ancestor == null) break;
            SpecificClan ancestorClan = SpecificClanManager.Get(ancestor.specific_clan_id);
            if (ancestorClan == previousRoyalClan || SpecificClanManager.SameLineage(ancestorClan, previousRoyalClan))
                return true;
        }
        EmpireCraftHistory previousReign = data.history?.LastOrDefault(history => history != null && history.id > 0);
        if (previousReign == null) return false;
        // 先帝按族谱身份认(退位后并回人口、又落成换了编号的照样认得，见 ReignPerson)
        PersonalClanIdentity previousIdentity = ReignPerson(previousReign);
        Actor previousEmperor = PersonView.Of(previousIdentity).Body ?? World.world.units.get(previousReign.id);
        previousIdentity ??= previousEmperor?.GetPersonalIdentity();
        if (previousIdentity != null && successorIdentity != null)
        {
            if (successorIdentity.father == previousIdentity.id || successorIdentity.mother == previousIdentity.id ||
                previousIdentity.children.Contains(successorIdentity.id)) return true;
        }

        long previousId = previousEmperor?.id ?? previousReign.id;
        return actor.getParents().Any(parent => parent != null && (parent.id == previousReign.id || parent.id == previousId)) ||
               (previousEmperor?.getChildren().Any(child => child != null && child.id == actor.id) ?? false);
    }

    private static SpecificClan RestoreDynasticSuccessorClan(Actor actor, SpecificClan previousRoyalClan,
        Clan previousEmpireClan)
    {
        if (actor == null || previousRoyalClan == null) return actor?.GetSpecificClan();
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        if (identity == null)
        {
            previousRoyalClan.addActor(actor);
            identity = actor.GetPersonalIdentity();
        }
        else if (identity.specific_clan_id != previousRoyalClan.id)
        {
            identity._specificClan?.TakePerson(identity.id);
            identity.specific_clan_id = previousRoyalClan.id;
            previousRoyalClan.Upsert(identity);
            actor.SetPersonalIdentity(identity);
        }

        if (previousEmpireClan != null)
        {
            if (actor.clan != previousEmpireClan) actor.setClan(previousEmpireClan);
            previousEmpireClan.SetSpecificClan(previousRoyalClan);
        }
        // 归回皇族也随皇族的姓(以前只改了宗族，名字还是母亲的姓)
        string royalSurname = previousRoyalClan.AllAliveMembers.Where(member => member != actor)
            .Select(member => member.GetPersonalIdentity()?.surname).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));
        royalSurname ??= SpecificClanManager.getPerson(identity?.father ?? -1L)?.surname;
        if (string.IsNullOrWhiteSpace(royalSurname)) royalSurname = previousRoyalClan.name;
        // 以前只有华夏一系(宗法父系)改姓：别的文化入了皇族、名字却还挂着母亲的姓，帝王表上一代一个姓
        // (用户 2026-10-28 问"为什么皇帝会换姓")。名字里本来有姓的都改随皇族；本来不带姓的文化不硬加
        if (previousRoyalClan.Patrilineal() || !string.IsNullOrWhiteSpace(actor.GetModName()?.familyName))
            SurnameInheritanceSystem.ApplySurname(identity, royalSurname);
        return previousRoyalClan;
    }
    public bool IsNeedToChooseLovers()
    {
        if (Date.getYearsSince(data.last_select_lovers_timestamp) >= 3)
        {
            data.last_select_lovers_timestamp = World.world.getCurWorldTime();
            return true;
        }
        else
        {
            return false;
        }
    }
    public void UpdateCapital(City capital)
    {
        this.OriginalCapital = capital;
        this._capitalCenter = capital.city_center;
    }

    public bool IsNeighbourWith(Kingdom kingdom)
    {
        foreach (Kingdom kingdom1 in this.kingdoms_list)
        {
            foreach(City city in kingdom1.cities)
            {
                if (city.neighbours_kingdoms.Count > 0)
                {
                    foreach(Kingdom kingdom2 in city.neighbours_kingdoms)
                    {
                        if (kingdom2 == kingdom) 
                        {
                            return true;
                        }
                    }
                }
            }
        }
        return false;
    }

    // 帝国解散：末代君主的在位记录还挂在 currentHistory 上，收进史书再随帝国归档(见 Dispose、EmpireManager.dissolveEmpire)
    // fallen：国亡于此(不是换了中央接着做)，记成末代之君，后来者定谥时按亡国之君议
    public void CloseCurrentReignRecord(bool fallen = false)
    {
        if (data?.currentHistory == null) return;
        data.history ??= new List<EmpireCraftHistory>();
        if (!data.history.Contains(data.currentHistory))
        {
            if (data.newEmperor_timestamp > 0d)
                data.currentHistory.total_time = Date.getYearsSince(data.newEmperor_timestamp);
            // 不经离位入口收页的也记下身后的城数、享年、资质(以前空着，亡国之君被当成守成之主立了庙号)
            if (data.currentHistory.start_cities >= 0 && data.currentHistory.end_cities < 0)
            {
                PersonView last = ReignView(data.currentHistory);
                ReignRecordSystem.OnReignEnd(this, last, last.Alive);
            }
            if (fallen && !data.currentHistory.is_republic) data.currentHistory.ended_dynasty = true;
            data.history.Add(data.currentHistory);
        }
        data.currentHistory = null;
    }

    // 原版 king 的皇帝照实体收页；君主改纯数据的国里皇帝按人认——眼下有实体的照实体，没有的照族谱身份(见 EmperorLeftData)
    public void EmperorLeft()
    {
        if (Emperor != null)
        {
            EmperorLeft(Emperor);
            return;
        }
        PersonView reigning = EmperorPerson;
        if (!reigning.Exists) return;
        if (reigning.Body != null) EmperorLeft(reigning.Body);
        else EmperorLeftData(reigning.Identity, reigning.Id);
    }

    // 先帝的实体由离位入口传进来(君主改纯数据的国里原版 king 是空的，见 KingdomRulers.Left)
    public void EmperorLeft(Actor emperor)
    {
        if (emperor?.data == null) return;
        EmperorLeft(emperor, emperor.GetPersonalIdentity(), emperor.data.id);
    }

    // 先帝离位收页(有实体、没有实体的同一份，2026-12-03 7.6 两份合一)：有实体的名字、宗族、生死照实体读，没有的照族谱身份读
    private void EmperorLeft(Actor emperor, PersonalClanIdentity identity, long id)
    {
        if (data == null) return;
        PersonView person = emperor != null ? PersonView.Of(emperor) : identity != null ? PersonView.Of(identity) : PersonView.Of(id, -1L);
        string name = emperor != null ? emperor.data.name : !string.IsNullOrEmpty(identity?.name) ? identity.name : person.Name;
        long identityId = identity?.id ?? -1L;
        // 地图上的人身故：身后事收尾时族谱已记死，实体这一刻还没倒下(原版随后才改)。只看实体的话寿终的先帝会记成"退位"，
        // 定谥时当成失位之君，在位三十五年的明君也得个"愍"
        bool alive = emperor != null
            ? emperor.isAlive() && !(identity is { is_alive: false, death_history_recorded: true })
            : identity?.is_alive ?? person.Alive;
        bool protectedDynasty = ConstitutionalSuccessionSystem.ThroneBound(this);
        SpecificClan previousClan = emperor != null ? emperor.GetSpecificClan() : identity?._specificClan;
        data.currentHistory ??= new EmpireCraftHistory
        {
            id = id,
            identity_id = identityId,
            year_name = data.year_name,
            emperor = name,
            empire_name = this.GetEmpireName(),
            empire_full_name = this.GetEmpireFullName(),
            dynasty_name = this.GetEmpireName(),
            royal_surname = previousClan?.name ?? "",
            miaohao_name = "",
            shihao_name = "",
            descriptions = new List<HistoryDescription>(),
            is_republic = NoDynasty,
            office_title = IsRepublicState ? RepublicSystem.GetHeadOfStateTitle(this)
                : NoDynasty ? LM.Get(DynastyNaming.RankKey(RegimeType.Transmigrant, 0, CoreKingdom)) : "",
            styled_king = VassalCourt.IsCourt(this)
        };
        RepairFoundingEmperorMarker();
        // 收进帝王纪前记下族谱身份(退位、被废后并回人口也认得是他，见 ReignPerson)
        if (data.currentHistory.identity_id <= 0 && data.currentHistory.id == id)
            data.currentHistory.identity_id = identityId;
        if (!NoDynasty)
            this.RecordHistory(
                alive ? EmpireHistoryType.emperor_left_history : EmpireHistoryType.emperor_die_history,
                new Dictionary<string, string>()
                {
                    ["year_name"] = data.year_name,
                    ["actor"] = name
                });
        data.history_emperrors.Add(emperor != null ? emperor.name : name);
        if (string.IsNullOrWhiteSpace(data.currentHistory.empire_full_name))
            data.currentHistory.empire_full_name = GetEmpireFullName();
        // "是哪朝皇帝"的记号摘掉(没有实体的按人物编号放在扩展数据里)
        if (emperor != null) emperor.RemoveEmpire();
        else if (id > 0 && PersonExtras.Get(id) is ActorExtension.ActorExtraData extra) extra.empire_id = -1L;
        if (!protectedDynasty) data.empire_specific_clan = previousClan?.id ?? -1L;
        LogService.LogInfo("上一任皇氏族记录:" + (previousClan?.name ?? "无"));
        // 没来得及补登记就走了的(见 RepairUnregisteredEmperor)：从上一位最后一条记事算起，不连上一位的年数
        data.currentHistory.total_time = Date.getYearsSince(ReignRecordSystem.ReignStart(this, id));
        ReignRecordSystem.OnReignEnd(this, person, alive);
        data.history.Add(data.currentHistory);
        data.currentHistory = null;
        // 空位：不再有登记在位的君主(0；-1 留给旧档)，同一人复位也照常即位(见 CompleteSuccession)
        data.reign_emperor_id = 0L;
    }
    // 追封先帝(谥号、庙号)是君主制的礼制：共和国与现代政体不追封，历史记录里的前朝皇帝也不例外
    public bool AllowsPosthumousNames() =>
        !RepublicSystem.IsRepublic(this) && CoreKingdom?.GetRegime()?.type != RegimeType.Modern &&
        EmpireCraft.Scripts.GeneralSystems.RealmNamingSystem.UsesCourtNames(this);

    // 不用年号、庙号、谥号的帝国(华夏、日本以外的文化线，见 RealmNamingSystem.UsesCourtNames)：关掉年号，
    // 撤掉以前按政体给先帝定的庙号谥号、记的年号(世界地图剧本写的史实称号 ScriptedTitle 留着)；每年定谥时顺带查一次
    public void DropCourtNames()
    {
        if (data == null || EmpireCraft.Scripts.GeneralSystems.RealmNamingSystem.UsesCourtNames(this)) return;
        // 帝国设置里亲手打开的年号留着：以前每年在这里又关掉，设置里怎么开都留不住
        bool keepsEra = data.year_name_on_by_player;
        if (!keepsEra)
        {
            data.has_year_name = false;
            data.year_name = "";
        }
        foreach (EmpireCraftHistory history in data.history ?? new List<EmpireCraftHistory>())
        {
            if (history == null) continue;
            if (!keepsEra) history.year_name = "";
            if (history.shihao_name == PosthumousNameGenerator.ScriptedTitle) continue;
            history.shihao_name = "";
            history.shihao_long = null;
            history.miaohao_name = "";
            history.miaohao_suffix = "";
        }
    }

    // 补开年号(用户 2026-12-01 "怎么没有年号了"：一个律令制华夏的"元"只显示"皇帝名+在位几年")：有没有年号原先只在建国那一刻
    // 定一次(政体设年号且文化用年号，见 CreateNewEmpire)，建国时还是原始政体、分封、游牧或未改从华夏的，后来改制、汉化也一直没年号，
    // "颁布年号"决议又要本来有年号才能发起。每年查一次：政体设年号、文化用年号却还关着的，开年号并改元(年号从今年起算，在位年数不动)；
    // 玩家在帝国设置里亲手关掉的不动(见 EmpireSettingWindow.ToggleYearName)
    public bool AdoptCourtNames()
    {
        if (data == null || data.has_year_name || data.year_name_off_by_player || NoDynasty || VassalCourt.StyledAsKing(CoreKingdom)) return false;
        // 按人认：君主改纯数据后原版 king 是空的，按实体认就一直补不上
        PersonView emperor = EmperorPerson;
        if (!emperor.Exists || CoreKingdom?.GetRegime()?.HasEraName() != true) return false;
        if (!EmpireCraft.Scripts.GeneralSystems.RealmNamingSystem.UsesCourtNames(this)) return false;
        data.has_year_name = true;
        ChangeYearName();
        TranslateHelper.LogEmperorNewYearName(emperor, this);
        return true;
    }

    // 为本朝还没定谥的先帝定谥号、庙号(谥法见 PosthumousNameGenerator)，conferrer 为定谥的今上；返回定了几位。
    // 用户 2026-10-17 "藩王都是有谥号的""皇帝也要显示一样的"：以前只有今上发起"追封"决议才定，无小人时这条决议
    // 几乎没人发起，历代先帝都没有谥号；现在每年由今上自动为先帝定谥(见 EmpireCraftEmpireBehCheckMandate，决议照旧可用)。
    // 自动定谥一次补了好几位(旧存档)时只为最近的一位弹提示，史册照记每一位
    public int ConferPosthumousNames(Actor conferrer, bool announceAll = false)
    {
        DropCourtNames();
        if (conferrer?.data == null || !AllowsPosthumousNames()) return 0;
        var pending = new List<EmpireCraftHistory>();
        int from = PosthumousScopeStart();
        for (int index = from; index < data.history.Count; index++)
        {
            EmpireCraftHistory cHistory = data.history[index];
            if (cHistory == null || string.IsNullOrEmpty(cHistory.emperor) || !string.IsNullOrEmpty(cHistory.shihao_name)) continue;
            // 在世的不定谥：地图上的，和退位、被废后并回人口的虚拟族人(太上皇、废帝)——以前实体一没就当死了，
            // 活着的废帝也上了谥号(见 ReignAlive)
            if (ReignAlive(cHistory)) continue;
            pending.Add(cHistory);
        }
        // 同一人几度在位(失位后复位)只定一个谥：按最后一段在位来定，前几段照抄、不另记(以前每段各定一个，
        // 同一天"追谥为怀""追谥为哀""谥号烈庙号宣宗"连出三条，用户 2026-12-13 截图)
        long PersonKey(EmpireCraftHistory item) => item.identity_id > 0 ? item.identity_id : item.id;
        var earlier = new List<(EmpireCraftHistory part, EmpireCraftHistory last)>();
        foreach (var group in pending.Where(item => PersonKey(item) > 0).GroupBy(PersonKey).Where(group => group.Count() > 1).ToList())
        {
            EmpireCraftHistory last = group.Last();
            foreach (EmpireCraftHistory part in group.Where(item => item != last))
            {
                pending.Remove(part);
                earlier.Add((part, last));
            }
        }
        // 前几段已经定过谥的(旧档)：后一段跟着用，不再另定
        foreach (EmpireCraftHistory item in pending.ToList())
        {
            long key = PersonKey(item);
            EmpireCraftHistory named = key <= 0 ? null : data.history.LastOrDefault(other => other != null && other != item &&
                PersonKey(other) == key && !string.IsNullOrEmpty(other.shihao_name));
            if (named == null) continue;
            pending.Remove(item);
            earlier.Add((item, named));
        }
        foreach (EmpireCraftHistory cHistory in pending)
        {
            if (IsFoundingEmperorHistory(cHistory)) cHistory.is_first = true;
            // 朝臣按一生功过拟谥，今上(权臣当国时是权臣)定夺，可能讳饰，也可能贬抑(见 PosthumousCourt.Debate)
            var names = EmpireCraft.Scripts.GeneralSystems.PosthumousCourt.Debate(this, cHistory, conferrer);
            PosthumousNameGenerator.Assign(this, cHistory, names);
            string template = LM.Get(names.HasTemple
                ? "history_name_previous_emperor_reason"
                : "history_name_previous_emperor_no_temple");
            this.RecordHistory(directContent: cHistory.styled_king
                    ? KingWording.PosthumousLine(conferrer.data.name, cHistory, LM.Get(names.reason), this)
                    : template
                    .Replace("$actor$", conferrer.data.name)
                    .Replace("$actor2$", cHistory.emperor)
                    .Replace("$reason$", LM.Get(names.reason))
                    .Replace("$shihao$", cHistory.shihao_long is { Count: > 0 }
                        ? PosthumousNameGenerator.ShiTitle(cHistory, this)
                        : LM.Get(cHistory.shihao_name))
                    .Replace("$miaohao$", names.HasTemple
                        ? LM.Get(cHistory.miaohao_name) + LM.Get(cHistory.miaohao_suffix)
                        : ""),
                actorId: conferrer.data.id);
            if (announceAll || cHistory == pending[pending.Count - 1])
                TranslateHelper.LogEmpeorNamingPreviousEmperor(conferrer, cHistory.emperor);
        }
        foreach ((EmpireCraftHistory part, EmpireCraftHistory last) in earlier)
        {
            part.shihao_name = last.shihao_name;
            part.shihao_long = last.shihao_long;
            part.miaohao_name = last.miaohao_name;
            part.miaohao_suffix = last.miaohao_suffix;
            part.shi_reason = last.shi_reason;
            part.shi_draft = last.shi_draft;
            part.shi_lean = last.shi_lean;
            part.shi_former = last.shi_former;
        }
        return pending.Count;
    }

    // 今上为哪些先帝定谥：本朝历代，加上前朝末代之君(新朝为亡国之君定谥，如唐为隋恭帝)。更早的前朝不归本朝定——
    // 12-12 核心存档：西齐国家文化在印度、华夏之间来回换，换成印度时 DropCourtNames 把史册上的谥号全撤了，
    // 换回华夏那年新君一口气给瞿折罗、信德、般阇罗、波罗、伐腊毗、骠国六朝五十位皇帝重定谥号庙号。
    // 改朝换代按宗族姓氏分段(同一帝国换了姓，见 NewEmperor 篡位)；记了 ended_dynasty 的那一位之后也算新朝
    private int PosthumousScopeStart()
    {
        List<EmpireCraftHistory> history = data?.history;
        if (history == null || history.Count == 0) return 0;
        for (int index = history.Count - 1; index > 0; index--)
        {
            EmpireCraftHistory previous = history[index - 1], current = history[index];
            if (previous == null || current == null) continue;
            bool newHouse = previous.ended_dynasty ||
                            !string.IsNullOrEmpty(previous.royal_surname) && !string.IsNullOrEmpty(current.royal_surname) &&
                            !string.Equals(previous.royal_surname, current.royal_surname, StringComparison.Ordinal);
            // 本朝从 index 起；前朝末代之君(index - 1)也在内
            if (newHouse) return index - 1;
        }
        return 0;
    }

    // 有没有还没定谥、已经故去的先帝。以谥号判断是否已追封：失位、早夭、末代之君按谥法不立庙号，只有谥号。
    // 在世按族谱判(见 ReignAlive)：退位、被废后并回人口的还活着，不算故去
    public bool IsNeedToSetPosthumous()
    {
        if (!AllowsPosthumousNames() || data.history == null) return false;
        for (int index = PosthumousScopeStart(); index < data.history.Count; index++)
        {
            EmpireCraftHistory cHistory = data.history[index];
            if (cHistory == null || string.IsNullOrEmpty(cHistory.emperor) || !string.IsNullOrEmpty(cHistory.shihao_name)) continue;
            if (!ReignAlive(cHistory)) return true;
        }
        return false;
    }

    // ---- 帝王纪里的人(2026-12-01 第 6 期，按族谱身份认人) ----
    // 单位编号会失效：退位的太上皇、被废的废帝并回人口成了虚拟族人，实体没了；再落成又换了编号。
    // 记着族谱身份的按身份找；旧档没记的按单位编号认回补上(读档时族谱还没读进来，补在年结里，见 BackfillPersonIdentities)

    // identity_id：-1 还没查，0 查过、族谱里认不出(剧本前史的假编号、没有族谱的君主)，以后不再查。
    // 补身份只查单位编号表(不走 PersonByActorId：未命中会整表重建，每年对认不出的条目反复重建)
    public static PersonalClanIdentity ReignPerson(EmpireCraftHistory reign)
    {
        if (reign == null) return null;
        if (reign.identity_id > 0) return SpecificClanManager.getPerson(reign.identity_id);
        if (reign.identity_id == 0 || reign.id <= 0) return null;
        PersonalClanIdentity person = LookupIdentity(reign.id);
        reign.identity_id = person?.id ?? 0L;
        return person;
    }

    // 单位编号表里的族谱身份(并回人口的虚拟族人仍记着旧编号，在表里)
    private static PersonalClanIdentity LookupIdentity(long actorId) =>
        actorId > 0 && SpecificClanManager._actorToPersonLookup.TryGetValue(actorId, out PersonalClanIdentity person) ? person : null;

    // 帝王纪里这位君主的人物视图(不落成)：族谱里找得到的按族谱，否则按单位编号找实体、人物表
    public static PersonView ReignView(EmpireCraftHistory reign)
    {
        PersonalClanIdentity person = ReignPerson(reign);
        if (person != null) return PersonView.Of(person);
        return reign != null && reign.id > 0 ? PersonView.Of(reign.id, -1L) : default;
    }

    // 这位君主眼下在世：地图上有实体，或是族谱里在世的虚拟族人(退位、被废后并回人口的)。
    // 族谱记在世、实体却没了又不是虚拟族人的("悬空")不算；族谱里查不到的(本功能之前的人)看单位编号上的实体
    public static bool ReignAlive(EmpireCraftHistory reign)
    {
        if (reign == null) return false;
        PersonalClanIdentity person = ReignPerson(reign);
        if (person != null && (KinRoster.OnMap(person) || KinRoster.Virtual(person))) return true;
        // 族谱判不在世(悬空、编号认错、并回中断)或查不到：再看记着的编号上的实体
        return RecordedBody(reign.id, person?.id ?? -1L) != null;
    }

    // 记着的单位编号上活着的实体，身份等于记着的身份(或两边有一边没身份)才算是这个人
    private static Actor RecordedBody(long actorId, long identityId)
    {
        Actor body = actorId > 0 ? World.world?.units?.get(actorId) : null;
        if (body?.data == null || body.isRekt() || !body.isAlive()) return null;
        long own = body.GetPersonalIdentity()?.id ?? -1L;
        return identityId <= 0 || own <= 0 || own == identityId ? body : null;
    }

    // 按记着的单位编号、族谱身份认在世的人(不落成，2026-12-01 第 6 期)：族谱里在世的(地图上有实体，或虚拟族人)按族谱；
    // 族谱判不在世的(悬空、编号认错、并回中断)再看记着的编号上的实体——活着、身份对得上(或没有身份)也算在世。都不是返回 default。
    // 储君(罗马人民的国王)、对立教宗、骑士团大团长、教首共用
    public static PersonView LivingPerson(long actorId, long identityId)
    {
        PersonView person = actorId > 0 || identityId > 0 ? PersonView.Of(actorId, identityId) : default;
        if (person.Body != null || KinRoster.Virtual(person.Identity)) return person;
        Actor body = RecordedBody(actorId, identityId > 0 ? identityId : person.Identity?.id ?? -1L);
        return body != null ? PersonView.Of(body) : default;
    }

    // 两处记着的人是不是同一人：单位编号相同，或两边记着的族谱身份相同(落成换了编号的照样认得)
    private static bool SamePerson(long actorA, long identityA, long actorB, long identityB) =>
        actorA > 0 && actorA == actorB || identityA > 0 && identityA == identityB;

    private static long IdentityOfActor(long actorId) => LookupIdentity(actorId)?.id ?? -1L;

    // 开国之君的身份核对(年结)：按编号认得出的以编号为准；认不出的(剧本前史的假编号、早已故去的)，记着的身份对应的人
    // 编号又对不上的清成 -1——只改了编号、身份还记着别人时，按"编号或身份相同"会把别人认成开国之君
    private static long CheckedFounderIdentity(long actorId, long identityId)
    {
        if (actorId <= 0) return -1L;
        long found = IdentityOfActor(actorId);
        if (found > 0) return found;
        if (identityId <= 0) return -1L;
        PersonalClanIdentity person = SpecificClanManager.getPerson(identityId);
        return person != null && person.actor_id == actorId ? identityId : -1L;
    }

    // 旧档补族谱身份(每年天命结算时，见 EmpireCraftEmpireBehCheckMandate)：帝王纪各页、开国之君、王号序数、前朝遗老
    // 按单位编号认回。开国之君的编号也有别处直接改写(权臣篡位、剧本)，按编号认得出的就以编号为准，免得身份还记着上一位
    public void BackfillPersonIdentities()
    {
        if (data == null || World.world == null) return;
        if (data.currentHistory != null) ReignPerson(data.currentHistory);
        foreach (EmpireCraftHistory reign in data.history ?? new List<EmpireCraftHistory>()) ReignPerson(reign);
        data.founder_identity_id = CheckedFounderIdentity(data.founder_actor_id, data.founder_identity_id);
        data.dynasty_founder_identity_id = CheckedFounderIdentity(data.dynasty_founder_actor_id, data.dynasty_founder_identity_id);
        // 王号序数、前朝遗老：-1 还没查，认不出记 0(查过，以后不再查)
        foreach (RegnalRecord record in data.regnal_records ?? new List<RegnalRecord>())
            if (record != null && record.identity_id < 0) record.identity_id = Math.Max(0L, IdentityOfActor(record.actor_id));
        foreach (DefeatedEmpireHouse house in data.defeated_empire_houses ?? new List<DefeatedEmpireHouse>())
            if (house != null && house.emperor_identity_id < 0) house.emperor_identity_id = Math.Max(0L, IdentityOfActor(house.emperor_id));
    }

    public int GetEmperorYear()
    {
        return Date.getYearsSince(this.data.newEmperor_timestamp) + 1;
    }

    public string GetYearNameWithTime()
    {
        if (IsRepublicState) return RepublicSystem.GetCalendarText(this);
        // 穿越政权用公元纪年
        if (NoDynasty) return string.Format(LM.Get("republic_common_era_format"), Date.getYearsSince(0d) + 1);
        // 藩国奉所属朝廷的年号(见 VassalCourt)
        if (VassalCourt.YearText(CoreKingdom) is { Length: > 0 } served) return served;
        if (this.data.has_year_name)
        {
            if (HasEmperorPerson())
            {
                if (this.data.year_name != "" || this.data.year_name != null)
                {
                    return OverallHelperFunc.JoinNameParts(this.data.year_name, GetYearNameYear() + LM.Get("Year"));
                }
            }
        }
        else
        {
            PersonView emperor = EmperorPerson;
            if (emperor.Exists)
            {
                if (this.data.year_name != "" || this.data.year_name != null)
                {
                    // 没有实体的皇帝：名字记在扩展数据里(按人物编号，见 PersonExtras)
                    string firstName = emperor.Body != null ? emperor.Body.GetModName()?.firstName
                        : PersonExtras.Get(emperor.Id)?.name?.firstName;
                    return OverallHelperFunc.JoinNameParts(firstName ?? emperor.Name,
                        GetEmperorYear() + LM.Get("Year"));
                }
            }
        }
        return "";
    }

    public bool CanJoinWar()
    {
        return Date.getMonthsSince(data.timestamp_invite_war_cool_down)>=3;
    }

    // continuing：同一帝国换了中央接续(皇族王国接续、派系胜方接管，见 ReplaceEmpire)
    public void CreateNewEmpire(Kingdom kingdom, bool isSplit = false, Empire continuing = null)
    {
        if (kingdom == null) return;
        if (kingdom.data == null) return;
        if (!kingdom.isAlive()) return;
        // 开国之君要本人出面(即位登记、定皇族、记史都落在他身上)：君主改纯数据的国里这时才落成，办完并回(见 KingdomRulerSummon)；
        // 没有君主的不立
        Actor founder = KingdomRulerSummon.Take(kingdom, null, out bool fresh);
        if (founder == null) return;
        try { CreateNewEmpire(kingdom, founder, isSplit, continuing); }
        finally { KingdomRulerSummon.Release(founder, fresh); }
    }

    private void CreateNewEmpire(Kingdom kingdom, Actor founder, bool isSplit, Empire continuing)
    {
        kingdom.ai.setTask("do_mod_empire_beh");
        // 帝国的文化按立国之国本身的文化，不按君主个人的(用户 2026-10-27："为什么皇帝的个人文化会直接改变政体……
        // 应该根据国家文化反向影响皇帝个人")：以前称帝、接续都改从君主个人之俗，外族出身的新君一登基，整个国家连政体都换了。
        // 接续的：新中央不是原帝国这一文化圈的，改从原帝国的文化(帝国还是那个帝国)。君主个人改从本国之俗见 CultureService.AssimilateRuler
        string founderCulture = CultureService.GetRealmCulture(kingdom);
        string kept = continuing == null ? null
            : CompositeEmpireService.IsComposite(continuing) ? CompositeEmpireService.GetRulingCulture(continuing)
            : InstitutionSystem.GetCustomsCulture(continuing);
        if (CultureService.IsValidCulture(kept) && (!CultureService.IsValidCulture(founderCulture) ||
                                                    InstitutionSystem.GetCultureLine(kept) != InstitutionSystem.GetCultureLine(founderCulture)))
        {
            CultureService.SetRealmCulture(kingdom, kept, updatePoliticalSystem: true, allowLegacyInstitutions: false);
            founderCulture = kept;
        }
        else if (CultureService.IsValidCulture(founderCulture))
            CultureService.SetRealmCulture(kingdom, founderCulture, updatePoliticalSystem: true);
        else
        {
            CultureService.ApplyFounderCulture(kingdom, founder);
            founderCulture = CultureService.GetFounderCulture(founder);
        }
        CultureService.AssimilateRuler(kingdom, founder);
        if (CultureService.IsValidCulture(founderCulture))
        {
            data.conquest_founder_culture = founderCulture;
            data.ruling_culture = founderCulture;
            data.external_identity_culture = founderCulture;
        }
        DynastyOrigin.OnFounded(this, founderCulture, continuing);
        kingdom.GetOrCreate().isEmpire = true;
        data.history_emperrors = new List<string>();
        data.heir_type = EmpireHeirLawType.eldest_child;
        data.last_exam_timestamp = World.world.getCurWorldTime();
        StartEmpireExam();
        Regime regime = kingdom.GetRegime();
        if (regime != null)
        {
            // 按立国之国判文化线：这时 CoreKingdom 还没指过来(在下面)，按帝国判一律不用年号
            // (用户 2026-12-13 "咸运霖8年"：荆、燕、越开国都没年号，界面退回写皇帝的名字)
            data.has_year_name = regime.HasEraName() && EmpireCraft.Scripts.GeneralSystems.RealmNamingSystem.UsesCourtNames(kingdom) &&
                                 // 藩国的朝堂不设年号(见 VassalCourt)
                                 !VassalCourt.StyledAsKing(kingdom);
            regime.GetPlayerFactions().ForEach(f=>
            {
                f.EmpireId = this.getID();
                f.FixMissedTemporaryFactions();
                f.TemporaryFactions.ForEach(tf=>tf.Init(f));
            });
        }
        data.timestamp_invite_war_cool_down = World.world.getCurWorldTime();
        CoreKingdom = kingdom;
        SyncCoreKingdomReference();
        data.centerOffice = new CenterOffice();
        data.centerOffice.Init(CoreKingdom);
        kingdom.SetLevel(0);
        // 君主改纯数据的国里原版 king 为空、原版取不到王族：照开国之君本人(这时有实体)的氏族
        this.EmpireClan = CoreKingdom.getKingClan() ?? (KingdomRulers.DataMode(CoreKingdom) ? founder.clan : null);
        OriginalCapital = kingdom.capital;
        data.banner_icon_id = kingdom.data.banner_icon_id;
        data.banner_background_id = kingdom.data.banner_background_id;
        data.timestamp_established_time = World.world.getCurWorldTime();
        data.kingdom_since = kingdom.data.created_time;
        data.founder_king_since = kingdom.data.timestamp_king_rule;
        // 称帝前自定过税率的接着用
        float ownTax = kingdom.GetOrCreate().own_tax_rate;
        if (ownTax > 0f) data.TaxRate = ownTax;
        try
        {
            _capitalCenter = kingdom.capital.city_center;
        } catch (Exception e)
        {
            LogService.LogError($"读取帝国首都失败: {e}");
        }
        generateNewMetaObject();
        EmpireCore riseCore = EmpireCoreManager.GetRiseCandidateCore(kingdom);
        EmpireFoundingNameChoice foundingName = SelectFoundingEmpireName(kingdom, riseCore);
        string scriptedName = ScriptedFoundingName;
        ScriptedFoundingName = null;
        bool scripted = !string.IsNullOrWhiteSpace(scriptedName);
        if (isSplit && scripted) SplitCoreName = foundingName?.Name;
        SetEmpireName(scripted ? scriptedName : foundingName.Name);
        try
        {
            NewEmperor(founder, !isSplit);
            if (!scripted) RecordFoundingNameHistory(foundingName, founder);
            // 藩国设朝堂另记(见 VassalCourt.Open)
            if (VassalCourt.StyledAsKing(kingdom))
            {
                if (!scripted) this.RecordHistory(directContent: string.Format(LM.Get("vassal_court_founded"), founder.getName(),
                    kingdom.capital.GetCityName(), GetEmpireName()), actorId: founder.id, kingdomId: kingdom.id, prepend: true);
            }
            else if (JapanCourt.IsCourt(this))
                this.RecordHistory(directContent: string.Format(LM.Get("history_new_empire_tenno"), founder.getName(),
                    kingdom.capital.GetCityName(), GetEmpireName()), actorId: founder.id, kingdomId: kingdom.id, prepend: true);
            else if (data.has_year_name)
            {
                this.RecordHistory(EmpireHistoryType.new_empire_history, new Dictionary<string, string>()
                {
                    ["actor"] = founder?.getName()??"",
                    ["place"] = kingdom.capital.GetCityName(),
                    ["name"] = GetEmpireName(),
                }, actorId: founder.id, kingdomId: kingdom.id, prepend: true);
            }
            else
            {
                _foundingName = GetEmpireName();
                this.RecordHistory(WesternTitles.FoundsAsKingdom(this, kingdom)
                    ? EmpireHistoryType.new_kingdom_history_west : EmpireHistoryType.new_empire_history_west, new Dictionary<string, string>()
                {
                    ["actor"] = founder?.getName()??"",
                    ["place"] = kingdom.capital.GetCityName(),
                    ["name"] = _foundingName,
                }, actorId: founder.id, kingdomId: kingdom.id, prepend: true);
            }
            founder?.GetSpecificClan()?.RecordHistoryEmpire(this, CoreKingdom.capital);

        } catch (Exception e)
        {
            LogService.LogError($"继承帝国信息失败: {e}");
        }

        kingdom.data.name = this.data.name;
        World.world.zone_calculator.dirtyAndClear();
    }
    public bool CanSetTitleToPreviousEmperor()
    {
        if (this.data.history.Count > 0)
        {
            foreach(EmpireCraftHistory cHistory in this.data.history)
            {
                if (cHistory is { emperor: not null } && cHistory.emperor != "" && !ReignAlive(cHistory))
                {
                    return true;
                }
            }
        }
        return false;
    }

    public bool IsAllowToMakeYearName ()
    {
        return !NoDynasty && this.data.has_year_name;
    }
    public bool HasYearName()
    {
        return !NoDynasty && !string.IsNullOrEmpty(this.data.year_name);
    }

    // 不用年号的帝国(西方等，has_year_name 关着)只记即位时间、不起年号：以前新君即位不论有没有年号都起一个，
    // 西方皇帝的帝王纪、族谱里都成了"波兰某某皇帝"(用户 2026-12-07 "为什么西方有年号")
    public void create_year_name()
    {
        this.data.year_name = data.has_year_name ? YearNameHelper.generateName() : "";
        this.data.newEmperor_timestamp = World.world.getCurWorldTime();
        this.data.year_name_timestamp = -1d;
    }

    // ───── 在位中途改元(用户 2026-11-12："改年号的决议为啥一直是灰色的"——那条决议原先要帝国没有年号才能发起，
    // 而新君一即位就定了年号，所以永远用不了；用户定："加个5年年限") ─────
    // 距上次定年号(即位，或上回改元)满这么多年才能再改
    public const int YearNameIntervalYears = 5;

    // 眼下这个年号从哪天起算：在位中途改过元的从改元那天，否则从即位那天
    public double YearNameSince =>
        data.year_name_timestamp >= 0d && data.year_name_timestamp >= data.newEmperor_timestamp ? data.year_name_timestamp : data.newEmperor_timestamp;

    // 年号纪年(某某几年)：从这个年号起算。在位几年另看 GetEmperorYear
    public int GetYearNameYear() => Date.getYearsSince(YearNameSince) + 1;

    // 还要等几年才能再改元(0 = 眼下就能改)
    public int YearsUntilYearName()
    {
        if (!HasYearName()) return 0;
        double since = YearNameSince;
        if (since < 0d || World.world == null || World.world.getCurWorldTime() < since) return 0;
        return Math.Max(0, YearNameIntervalYears - Date.getYearsSince(since));
    }

    public bool CanChangeYearName() => IsAllowToMakeYearName() && YearsUntilYearName() == 0;

    // 改元：只换年号、年号纪年从头数。即位时间不动——在位几年、各处按"新君即位多久"算的事都不受影响
    // name：自己拟好的年号，空 = 照字表取一个
    public void ChangeYearName(string name = null)
    {
        string before = data.year_name;
        if (!string.IsNullOrEmpty(name)) data.year_name = name;
        for (int attempt = 0; attempt < 8 && string.IsNullOrEmpty(name); attempt++)
        {
            data.year_name = YearNameHelper.generateName();
            if (data.year_name != before) break;
        }
        data.year_name_timestamp = World.world.getCurWorldTime();
        if (data.currentHistory != null) data.currentHistory.year_name = data.year_name;
    }

    // 内阁成员按人认(2026-12-01 朝堂人物纯数据化第 7 期第 1 步，见 Docs/virtual-people-phase7-2026-12-01.md)：
    // CabinetMembers 记的是人物编号(有实体的就是单位编号)。纯净地图下阁员可以没有实体，只剔死人与不能任官的人(族谱判在世)；
    // 有小人的模式照旧只认地图上的人(见 CourtSystem.Present)。官身(阁员标记)按人物编号存在扩展数据里(PersonExtras)。
    // 封建内阁(选帝侯)是君主城主，照旧是实体
    public bool AddCabinetMember(Actor actor) => actor != null && AddCabinetMember(PersonView.Of(actor));

    public bool AddCabinetMember(PersonView person)
    {
        if (!CabinetFit(person)) return false;
        OfficeIdentity identity = person.GetIdentity();
        if (identity == null || identity.IsCabinet()) return false;
        if (data.CabinetMembers.Contains(person.Id)) return false;
        identity.EnterCabinet();
        data.CabinetMembers.Add(person.Id);
        person.Note(LM.Get("personal_history_joined_cabinet"));
        return true;
    }

    public bool SetCabinetLeader(Actor actor) => actor != null && SetCabinetLeader(PersonView.Of(actor));

    public bool SetCabinetLeader(PersonView person)
    {
        if (!CabinetFit(person)) return false;
        OfficeIdentity identity = person.GetIdentity();
        if (identity == null) return false;
        if (GetCabinetLeaderPerson().Id == person.Id) return false;
        bool wasCabinetMember = data.CabinetMembers.Contains(person.Id);
        RemoveCabinetMember(person);
        data.CabinetMembers.Insert(0, person.Id);
        identity.EnterCabinet();
        if (!wasCabinetMember)
        {
            person.Note(LM.Get("personal_history_joined_cabinet"));
        }
        person.Note(LM.Get("personal_history_became_cabinet_leader"));
        return true;
    }

    // 能不能在阁：在朝(纯净地图下没有实体的也算)、能任官，不是内廷的人(后宫位号也算官身，以前妃嫔凭它入阁、当首辅)
    private bool CabinetFit(PersonView person) =>
        person.Alive && person.Id > 0 && CourtSystem.Present(person) && person.CanServeOffice(CoreKingdom) &&
        !EmpireCraft.Scripts.HelperFunc.OfficeSelector.InnerPalace(person);

    // 首辅的实体(首辅没有实体时为空，要名字、派系的用 GetCabinetLeaderPerson)
    public Actor GetCabinetLeader() => GetCabinetLeaderPerson().Body;

    public PersonView GetCabinetLeaderPerson() => GetCabinetPeople().FirstOrDefault();

    // 首辅所属派系(按人认)
    public FixedFaction GetCabinetLeaderFaction() => CourtSystem.FactionOf(this, GetCabinetLeaderPerson());

    // 地图上有实体的阁员(选帝侯、元老都是实体；律令内阁纯净地图下多半没有实体，要全体的用 GetCabinetPeople)
    public List<Actor> GetCabinetMembers() =>
        GetCabinetPeople().Where(person => person.Body != null).Select(person => person.Body).ToList();

    // 全体阁员(人物视图，首辅在前)：顺手剔掉死了、不能任官的人；落成换了编号的改记新编号
    public List<PersonView> GetCabinetPeople()
    {
        List<long> validIds = new List<long>();
        List<PersonView> members = new List<PersonView>();
        foreach (long storedId in data.CabinetMembers ?? new List<long>())
        {
            PersonView person = storedId > 0 ? PersonView.Of(storedId, -1L) : default;
            if (!CabinetFit(person))
            {
                if (storedId > 0) PersonExtras.Get(storedId)?.officeIdentity?.ExitCabinet();
                continue;
            }
            long id = person.Id;
            if (validIds.Contains(id)) continue;
            validIds.Add(id);
            members.Add(person);
        }
        if (data.CabinetMembers == null || !data.CabinetMembers.SequenceEqual(validIds))
            data.CabinetMembers = validIds;
        return members;
    }

    public bool RemoveCabinetMember(Actor actor)
    {
        if (actor == null) return false;
        if (actor.HasOfficeIdentity())
        {
            OfficeIdentity identity = actor.GetIdentity();
            identity.ExitCabinet();
        }
        data.CabinetMembers.Remove(actor.id);
        return true;
    }

    public bool RemoveCabinetMember(PersonView person)
    {
        if (person.Body != null) return RemoveCabinetMember(person.Body);
        return RemoveCabinetMember(person.Id);
    }

    // 按人物编号出阁(没有实体的阁员；官身里的阁员标记一并去掉)
    public bool RemoveCabinetMember(long personId)
    {
        if (personId <= 0) return false;
        PersonExtras.Get(personId)?.officeIdentity?.ExitCabinet();
        data.CabinetMembers.Remove(personId);
        return true;
    }

    // 人物身故(统一入口 PersonDeath 调，地图上有没有实体都一样；读档补扫也调)：出阁、法定爵位重议(下回帝国更新就补，不等一年)、
    // 宠臣置空、权臣置空(专权进度一并清掉)。内阁(选帝侯、元老、宗教领袖)、法定爵位里的人不一定是本帝国的，逐个帝国查。
    // 幕府将军、苏丹(武家执政，见 MilitaryRegency)身故不清：权臣编号清掉在那边算"被拉下马"(清君侧、天皇反杀)，
    // 会另择一家、另开幕府；病死老死战死留着记号，月结见执政者没了照家族承袭
    // personId 人物编号，identityId 族谱身份(没有为 -1；权臣按两样认)
    public static void OnPersonGone(long personId, long identityId)
    {
        if (ModClass.EMPIRE_MANAGER == null || personId <= 0 && identityId <= 0) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            EmpireData state = empire?.data;
            if (state == null || empire.IsArchived()) continue;
            if (personId > 0)
            {
                if (state.CabinetMembers != null && state.CabinetMembers.Contains(personId)) empire.RemoveCabinetMember(personId);
                if (state.legal_peerage_holders?.ContainsValue(personId) == true) state.last_legal_peerage_timestamp = -1L;
                if (state.favourite_id == personId) state.favourite_id = -1L;
            }
            if ((personId > 0 && state.powerful_minister_id == personId ||
                 identityId > 0 && state.powerful_minister_identity_id == identityId) && !MilitaryRegency.Active(empire))
                empire.ClearPowerfulMinister();
        }
    }

    // 本朝都城相对 v(祖上帝国所在地)的方位，冠在国号前。
    // 以前 |dx| == |dy| 一律冠"后"，而两者都是 0 也算相等——祖上帝国的记录没记位置、或帝国刚 new 出来
    // _capitalCenter 还是默认值(0,0,0)时就是 0 对 0，于是剧本建国、宗室复辟成片冠"后"，
    // 冒出"后罗马帝国""后清朝"(玩家 2026-11-07"能不能把这个后字去掉，改成东西也行")。
    // 改为与 RealmNameRules.Direction4 同一套算法：算得出方位就用方位，两点重合(含位置未知)不冠前缀，不再退回"后"。
    // 真正该冠"后"的同号同都由 RealmNamingSystem 自己判(见 ReusePrefix、RestorationPrefix)
    private string GetDir(Vector2 v)
    {
        return RealmNameRules.Direction4(v.x, v.y, _capitalCenter.x, _capitalCenter.y) ?? "";
    }

    public bool IsRoyalBeenChanged()
    {
        return data.original_royal_been_changed;
    }

    public void SetEmpireName(string name, bool preserveEmpireType = false)
    {
        var core = CoreKingdom;
        if (core == null) return;
        name = name?.Trim() ?? "";
        if (!preserveEmpireType || string.IsNullOrWhiteSpace(data.empire_type_key))
            data.empire_type_key = OverallHelperFunc.ResolveEmpireTypeKey(core.GetRegime(), core);
        string typeKey = data.empire_type_key;
        string typeName = string.IsNullOrWhiteSpace(typeKey) ? "" : LM.Get(typeKey);
        if (string.IsNullOrWhiteSpace(typeName) || string.Equals(typeName, typeKey, StringComparison.Ordinal))
            typeName = "";
        if (OverallHelperFunc.TryExtractEnglishPrefixedCountryName(name, out string extractedName))
            name = extractedName;
        else
            name = OverallHelperFunc.StripLocalizedTypeSuffix(name, typeName);
        if (JapanCourt.IsCourt(this)) typeName = "";
        string localizedPrefix = OverallHelperFunc.LocalizeDirectPrefix(data);
        // 西方封建帝国的第二、第三代：不用方位前缀，国号照写"某某帝国"，第几代只写进史书(见 AssignWesternOrdinal)；教宗授的"神圣"不是方位，照旧保留
        if (ShowsWesternOrdinal())
        {
            name = OverallHelperFunc.StripLocalizedTypeSuffix(name, GetOrdinalText(data.western_ordinal) + typeName);
            if (!OverallHelperFunc.IsHolyPrefix(data)) localizedPrefix = "";
        }
        if (!string.IsNullOrWhiteSpace(localizedPrefix))
        {
            string[] separators = { ModClass.NARROW_SPACE + ModClass.NARROW_SPACE, ModClass.NARROW_SPACE, " " };
            foreach (string separator in separators)
            {
                string prefix = localizedPrefix + separator;
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                name = name.Substring(prefix.Length).Trim();
                break;
            }
        }
        data.core_name = name;
        data.name = OverallHelperFunc.FormatEmpireFullName(name, typeName, localizedPrefix, GetNamingCulture()) +
                    OverallHelperFunc.SurnameSuffix(data);
        if (core.data != null) core.SetKingdomCoreName(name, data.name);
        if (data.currentHistory != null && EmperorPerson.Id > 0 && data.currentHistory.id == EmperorPerson.Id)
            data.currentHistory.empire_full_name = GetEmpireFullName();
    }

    // 帝国换了核心王国(选帝换家族、储君带着封国入继、中央丢光城池就地改立)：国号照旧。
    // 国号存在核心王国的核心名上，每月 SyncKingdomStatus 按核心王国的名字重设国号；不先把帝国的名字写到新核心上，
    // 下个月国号就成了新核心自己的法理名(西方选帝制每换一家就改一次国号)
    // 定死的国号(剧本给的、手改的)记在中央王国身上：换了中央跟着帝国走，接任的不再用自己原来的名号。
    // (1937 剧本南京陷落后由山东接任中央，中华民国就叫了六十多年"鲁系军阀"，办大选、当盟主都是这个名)
    private void CarryStateName(Kingdom old)
    {
        Kingdom core = CoreKingdom;
        if (old?.data == null || core?.data == null || old == core) return;
        KingdomExtension.KingdomExtraData from = old.GetOrCreate(), to = core.GetOrCreate();
        to.custom_country_name = from.custom_country_name ?? "";
        to.custom_country_prefix = from.custom_country_prefix ?? "";
        to.custom_country_suffix = from.custom_country_suffix ?? "";
        to.custom_country_short_name = from.custom_country_short_name ?? "";
        if (!string.IsNullOrWhiteSpace(from.ideology_country_suffix)) to.ideology_country_suffix = from.ideology_country_suffix;
        if (old.isRekt()) return;
        // 原中央还在的降为普通成员：不再顶着国家的名字
        from.custom_country_name = from.custom_country_prefix = from.custom_country_suffix = from.custom_country_short_name = "";
        from.ideology_country_suffix = "";
    }

    public void KeepNameOnNewCore()
    {
        if (CoreKingdom?.data == null || CoreKingdom.isRekt() || string.IsNullOrWhiteSpace(data?.core_name)) return;
        CoreKingdom.GetOrCreate().isEmpire = true;
        SetEmpireName(data.core_name, preserveEmpireType: true);
    }

    // 西方封建帝国排到第二代以后的；以天下之名(普世之名)为号时不排代数(见 RealmNamingSystem)
    public bool ShowsWesternOrdinal() =>
        data != null && data.western_ordinal >= 2 && data.name_source != RealmNamingSystem.SourceTianxia &&
        CoreKingdom?.GetRegime()?.type == RegimeType.Feudalism && !WesternTitles.StyledAsKingdom(this);

    internal static string GetOrdinalText(int ordinal)
    {
        string key = $"empire_ordinal_{ordinal}";
        string text = LM.Get(key);
        return string.IsNullOrWhiteSpace(text) || text == key
            ? string.Format(LM.Get("empire_ordinal_generic"), ordinal)
            : text;
    }

    // 称帝那一刻定代数：同一文化、占着同一片帝国法理，真称过皇帝且已经亡了的有几家，这就是第几+1代；不看名字。
    // 换皇室、迁都、分裂又合并都是同一个帝国，不加一代；只称王的不算。东方的罗马名号另排(见 WesternTitles.RomeLine)
    internal void AssignWesternOrdinal()
    {
        string culture = CultureService.GetRealmCulture(CoreKingdom);
        // 近代帝国不分东西都排
        if (CoreKingdom?.GetRegime()?.type != RegimeType.Feudalism || ModernEmpires.KindOf(this) == ModernEmpireRules.Kind.None &&
            WesternThroneRules.SideOf(culture) == WesternThroneRules.Side.East) return;
        var cores = kingdoms_list.Where(kingdom => kingdom?.cities != null).SelectMany(kingdom => kingdom.cities)
            .Select(city => city?.data == null ? -1L : city.GetEmpireCoreID()).Where(core => core >= 0).Distinct().ToList();
        long seat = CoreKingdom.capital?.GetEmpireCoreID() ?? -1L;
        List<long> before = seat >= 0 && ModClass.FEUDAL_EMPIRE_LINEAGE.TryGetValue(culture + "#" + seat, out List<long> line)
            ? line.Where(id => id != data.id && ModClass.EMPIRE_MANAGER.get(id) == null).Distinct().ToList() : new List<long>();
        foreach (long core in cores)
        {
            string key = culture + "#" + core;
            if (!ModClass.FEUDAL_EMPIRE_LINEAGE.TryGetValue(key, out List<long> held)) ModClass.FEUDAL_EMPIRE_LINEAGE[key] = held = new List<long>();
            if (!held.Contains(data.id)) held.Add(data.id);
        }
        // 同一国自己从前称过帝、中间改了共和或退位的也各算一代
        int own = data.modern_empire?.past_reigns ?? 0, ordinal = before.Count + own + 1;
        if (data.western_ordinal == ordinal) return;
        data.western_ordinal = ordinal;
        if (ordinal < 2) return;
        string former = own > 0 ? data.modern_empire.past_name
            : FallenEmpireRecords.Records.FirstOrDefault(record => record.id == before[before.Count - 1])?.name;
        // 前几代在史书里补称第几帝国
        for (int i = 0; i < before.Count; i++)
            if (FallenEmpireRecords.Records.FirstOrDefault(record => record.id == before[i]) is { } old) old.ordinal = i + 1;
        this.RecordHistory(directContent: string.Format(LM.Get("west_ordinal_history"), GetEmpireFullName(), GetOrdinalText(ordinal),
            former ?? LM.Get("label_none"), GetOrdinalText(ordinal - 1)), kingdomId: CoreKingdom.id);
    }

    public void CheckDissolve(Kingdom mainKingdom)
    {
        // 核心王国没了(比如最后一座城被叛军攻下)：先把它移出成员，再从剩下的成员里找皇族当国王的
        // 王国来延续帝国，找不到才解散。之前这里先无条件解散，解散会清空成员列表，导致后面永远找
        // 不到皇族王国，只要核心王国一亡，帝国就整个没了。
        // 现代国家(共和国)没有皇族：省州长官多是考选的，按皇族找接续者总是落空，首都一失整个国家就解散，
        // 各省散成一地"某某自治军"。现代国家的中央王国真没了(城都丢光)时，改由状态修复从剩下的成员里另选中央
        // (同 checkActive 换核心)；神力移除帝国等核心王国还在的情形照旧解散
        bool modernState = !ModClass.IS_CLEAR && mainKingdom != null && (mainKingdom.cities?.Count ?? 0) == 0 &&
                           (mainKingdom.GetRegime()?.type == RegimeType.Modern || RepublicSystem.IsRepublic(this));
        if (mainKingdom != null)
        {
            this.kingdoms_hashset.Remove(mainKingdom);
            mainKingdom.EmpireLeave(false);
            recalculate();
        }
        // 日本的朝廷不亡：天皇迁到接手的一国，换一家幕府(见 JapanCourt)
        if (JapanCourt.TryRehouse(this)) return;
        Kingdom heirEmpire = null;
        if (EmpireSpecificClan != null)
        {
            foreach (Kingdom kingdom in kingdoms_list)
            {
                // 接续的皇族王国必须还有城市（有都城），否则新帝国一建立就没有领土
                if (kingdom == null || kingdom.isRekt() || kingdom == mainKingdom || !kingdom.HasRulerPerson() ||
                    !kingdom.hasCapital() || kingdom.cities.Count <= 0) continue;
                SpecificClan memberClan = kingdom.RulerPerson().Identity?._specificClan;
                if (memberClan != null)
                    if (SpecificClanManager.SameLineage(memberClan, EmpireSpecificClan))
                    {
                        if (heirEmpire == null || heirEmpire.isRekt() ||
                            kingdom.countTotalWarriors() > heirEmpire.countTotalWarriors())
                        {
                            heirEmpire = kingdom;
                        }
                    }
            }
        }
        if (heirEmpire == null && modernState && TryRepairState("modern core kingdom lost") &&
            CoreKingdom != null && CoreKingdom != mainKingdom && !CoreKingdom.isRekt())
        {
            LogService.LogInfo($"现代国家的中央王国灭亡，由{CoreKingdom.GetKingdomName()}接任中央");
            return;
        }
        if (heirEmpire == null)
        {
            ModClass.EMPIRE_MANAGER.dissolveEmpire(this);
            LogService.LogInfo("核心王国灭亡且没有皇族王国可以延续，解散帝国");
            return;
        }
        LogService.LogInfo("核心王国灭亡，由皇族王国" + heirEmpire.GetKingdomName() + "延续帝国");
        if (!ReplaceEmpire(heirEmpire))
        {
            // 接续失败时不能让帝国停留在"核心已移出成员列表"的状态：否则状态修复会重新选出核心、
            // 随后又被判定核心缺失，陷入每帧 接续→修复 的死循环。
            LogService.LogWarning($"皇族王国 {heirEmpire.GetKingdomName()} 无法接续帝国，解散帝国");
            ModClass.EMPIRE_MANAGER.dissolveEmpire(this);
        }
    }

    public Kingdom GetMostPowerfulKingdom()
    {
        Kingdom kingdom = null;
        foreach(Kingdom k in kingdoms_hashset)
        {
            if (kingdom == null)
            {
                kingdom = k;
            }
            if (k.countTotalWarriors() >= kingdom.countTotalWarriors())
            {
                kingdom = k;
            }
        }
        return kingdom;
    }

    // 返回是否成功由 newKingdom 接续为新帝国（成功时本帝国会被解散）
    // 选帝制(神圣罗马式)：当选的诸侯带着自家领国成为帝国中央，帝都随之搬迁；原中央降为普通诸侯国、仍归原皇族。
    // 帝国本身(国号、历史、帝国核心)不变，只换中央与皇族(同中央丢光城池时就地改立中央，见 checkActive)。
    // keepName：国号随帝国留下(选帝制)；不传的(华夏原始政体推举共主，见 ShanrangSystem)照旧随新的共主之部改称。
    // settledContest：分裂进程的争位之战得胜、争位者的国接任中央(见 SchismSystem，用户 2026-10-21 选"争位内战代替集体出走")——
    // 争位有它自己的结局(随攻方的割据成员复奉号令、帝国仍在)，换了家族也不再走篡位那套宗室成员出走开战、成员离去
    // (同逼宫废立、太后废立)；扣正统、改朝换代的记录照旧
    public bool TransferCoreTo(Kingdom newCore, bool keepName = false, bool settledContest = false)
    {
        Kingdom old = CoreKingdom;
        if (newCore == null || newCore.isRekt() || newCore == old || !kingdoms_hashset.Contains(newCore) ||
            !newCore.hasCapital() || !newCore.HasRulerPerson()) return false;
        SwitchCore(old, newCore, old?.GetRegime()?.GetLeaderSelectMethod() ?? LeaderSelectMethod.Vote);
        // 先定国号再登基：即位的史书、世界提示用的是照旧的国号
        if (keepName)
        {
            CarryStateName(old);
            KeepNameOnNewCore();
        }
        bool completing = _completingMinisterUsurpation;
        if (settledContest) _completingMinisterUsurpation = true;
        // 即位登记要新君本人：没有实体的这时落成，登记完并回
        Actor crowned = KingdomRulerSummon.Take(newCore, null, out bool freshCrowned);
        Kingdom transferring = CoreTransferredTo;
        CoreTransferredTo = newCore;
        try { NewEmperor(crowned); }
        finally
        {
            CoreTransferredTo = transferring;
            _completingMinisterUsurpation = completing;
            KingdomRulerSummon.Release(crowned, freshCrowned);
        }
        return true;
    }

    // 朝廷迁到打下它的那一国(日本，见 JapanCourt)：国号、皇室、在位的天皇都不变，只换中央；那一国原来的君主退下来等着执政。
    // keepRuler：那一国的君主本就是皇族，由他即位(同 TransferCoreTo)
    public bool MoveCourtTo(Kingdom host, bool keepRuler)
    {
        Kingdom old = CoreKingdom;
        if (host?.data == null || host.isRekt() || host == old || !host.hasCapital()) return false;
        if (!kingdoms_hashset.Contains(host)) join(host, pForce: true, pLegitimacyTransfer: true);
        if (!kingdoms_hashset.Contains(host)) return false;
        if (keepRuler) return TransferCoreTo(host, keepName: true, settledContest: true);
        PersonView emperor = EmperorPerson;
        // 换中央以前让位：这时他还只是成员国的君主，不算皇帝离位
        if (host.HasRulerPerson()) KingdomRulers.Vacate(host);
        SwitchCore(old, host, LeaderSelectMethod.Succession);
        OriginalCapital = host.capital;
        CarryStateName(old);
        KeepNameOnNewCore();
        if (emperor.Alive)
        {
            KingdomRulers.Relocate(host, emperor);
            PersonView seated = EmperorPerson;
            if (seated.Body != null) MoveToEmpireCapital(seated.Body);
            else if (seated.Exists) seated.MoveTo(host.capital);
        }
        if (!HasEmperorPerson()) ConstitutionalSuccessionSystem.TryHandleVacancy(host);
        return true;
    }

    // 中央换成另一国：两国的身份、选君之法、文化、官署都跟着改
    private void SwitchCore(Kingdom old, Kingdom newCore, LeaderSelectMethod method)
    {
        if (old != null && !old.isRekt())
        {
            old.GetOrCreate().isEmpire = false;
            old.GetRegime()?.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
            old.SetLevel(4);
        }
        newCore.GetOrCreate().isEmpire = true;
        newCore.GetRegime()?.SetLeaderSelectMethod(method);
        newCore.ai.setTask("do_mod_empire_beh");
        newCore.SetLevel(0);
        string imperial = InstitutionSystem.GetCustomsCulture(this);
        string previousRealm = old != null && !old.isRekt() ? CultureService.GetRealmCulture(old) : null;
        CoreKingdom = newCore;
        SyncCoreKingdomReference();
        AlignCoreCulture(imperial, previousRealm);
        data.centerOffice?.Init(CoreKingdom);
        recalculate();
    }

    // 换了中央(原中央丢光城池、选帝、争位……)：新中央的国家文化不是本帝国这一文化圈的，改从帝国的文化(imperial：换中央之前取下的)——
    // 帝国还是那个帝国，不因接任中央的成员国(外族的都护府、改从游牧的成员)换文化、换政体(用户 2026-10-27："应该根据国家文化反向影响皇帝个人")；
    // 同一文化圈的(选帝制下各诸侯)不动；征服王朝另有统治文化之分(存在帝国上，不在中央的国家文化里)：改从原中央的国家文化
    // (previousRealm)。以前征服王朝整个跳过——12-12 核心存档：西齐(印度统治、华夏之地)储君在华氏城自家封国即位，
    // 封国是华夏文化，帝国就跟着变成华夏：庙号谥号重开，给六朝五十帝补谥，原始封建制没有华夏叫法，国号成了"至高王国"
    private void AlignCoreCulture(string imperial, string previousRealm = null)
    {
        Kingdom core = CoreKingdom;
        if (core?.data == null || core.isRekt()) return;
        if (CompositeEmpireService.IsComposite(this)) imperial = previousRealm;
        if (!CultureService.IsValidCulture(imperial)) return;
        string own = CultureService.GetRealmCulture(core);
        if (CultureService.IsValidCulture(own) &&
            (string.Equals(own, imperial, StringComparison.Ordinal) ||
             InstitutionSystem.GetCultureLine(own) == InstitutionSystem.GetCultureLine(imperial))) return;
        CultureService.SetRealmCulture(core, imperial, updatePoliticalSystem: false, allowLegacyInstitutions: false);
        InstitutionSystem.ResyncCulture(this);
        // 征服王朝的君主照统治族群的文化，不随中央之俗同化
        if (!CompositeEmpireService.IsComposite(this)) CultureService.AssimilateRuler(core, core.RulerBody());
        LogService.LogInfo($"[EmpireCraft][帝国文化] {GetEmpireName()} 新中央 {core.GetKingdomName()} {own} → {imperial}，改从帝国之俗");
    }

    public bool ReplaceEmpire(Kingdom newKingdom)
    {
        if (newKingdom == null || newKingdom.isRekt() || !newKingdom.hasCapital())
            return false;
        // 接续的新君要本人出面(定皇族、即位登记、记史)：没有实体的这时落成，办完并回；没有君主的不接
        Actor ruler = KingdomRulerSummon.Take(newKingdom, null, out bool fresh);
        if (ruler == null) return false;
        try { return ReplaceEmpire(newKingdom, ruler); }
        finally { KingdomRulerSummon.Release(ruler, fresh); }
    }

    private bool ReplaceEmpire(Kingdom newKingdom, Actor ruler)
    {
        Empire newEmpire = ModClass.EMPIRE_MANAGER.NewEmpire(newKingdom, replacingEmpire: this);
        if (newEmpire == null)
        {
            return false;
        }
        newEmpire.data.history.InsertRange(0, data.history);
        // 同一帝国的延续：王号序数的即位记录一并接过去
        newEmpire.data.regnal_records.InsertRange(0, data.regnal_records ?? new List<RegnalRecord>());
        RegnalNameService.OnEmperorCrowned(newEmpire, ruler, recompute: true);
        newEmpire.SetEmpireName(EmpireCraft.Scripts.GeneralSystems.ColonySystem.SovereignName(newKingdom));
        newKingdom.GetOrCreate().isEmpire = true;
        newEmpire.data.Mandate = data.Mandate - 50;
        newEmpire.data.directPre = "";
        if (newKingdom.capital.HasKingdomName()) 
        {
            newEmpire.SetEmpireName(newKingdom.capital.SelectKingdomName());
        }

        if (ruler.HasSpecificClan())
        {
            if (ruler.GetSpecificClan().HasHistoryEmpire())
            {
                var historyRecord = ruler.GetSpecificClan().GetHistoryEmpire();
                newEmpire.data.directPre = newEmpire.GetDir(historyRecord.pos);
                string empireName = historyRecord.name;
                newEmpire.SetEmpireName(empireName);
            }
        }
        KingdomTitle newMainTitle = newKingdom.GetMainTitle();
        if (!string.IsNullOrWhiteSpace(newMainTitle?.data?.name))
        {
            newEmpire.SetEmpireName(newMainTitle.data.name);
        }

        if (ruler.HasSpecificClan())
        {
            if (SpecificClanManager.SameLineage(ruler.GetSpecificClan(), EmpireSpecificClan))
            {
                // 华夏中兴沿用旧号，原朝随即解散、不并存，不加方位(见 RealmNamingSystem.Founding)
                newEmpire.data.directPre = RealmNamingSystem.Enabled && RealmNamingSystem.IsHuaxia(newKingdom)
                    ? "" : newEmpire.GetDir(this._empireCenter);
                newEmpire.SetEmpireName(GetEmpireName());
                // 皇族王国延续、中兴(南宋式)：王朝积弊、六弊减半，王朝年岁从头算(改朝换代三档之"减半"，用户 2026-10-26)。
                // 以前新帝国从零算，京城一丢积弊一笔勾销
                if (!IsRepublicState)
                    DynasticCycleSystem.Inherit(newEmpire, DynasticCycleSystem.Capture(this), DynasticCycleSystem.Transition.Halve);
            }
        }
        if (ruler.HasSpecificClan())
        {
            ruler.GetSpecificClan().RecordHistoryEmpire(this, newEmpire.CoreKingdom.capital);
            newEmpire.EmpireClan = newKingdom.getKingClan() ?? (KingdomRulers.DataMode(newKingdom) ? ruler.clan : null);
            newEmpire.data.empire_specific_clan = ruler.GetSpecificClan().id;
        }
        else
        {
            ruler.CheckSpecificClan();
            newEmpire.EmpireClan = newKingdom.getKingClan() ?? (KingdomRulers.DataMode(newKingdom) ? ruler.clan : null);
            ruler.GetSpecificClan().RecordHistoryEmpire(this, newEmpire.CoreKingdom.capital);
            newEmpire.data.empire_specific_clan = ruler.GetSpecificClan().id;
        }
        TranslateHelper.LogministerAqcuireEmpire(ruler, newEmpire);
        foreach (Kingdom kingdom in kingdoms_hashset.Where(kingdom => EmpireMembershipService.BelongsTo(this, kingdom)).ToList())
        {
            newEmpire.kingdoms_hashset.Add(kingdom);
            kingdom.EmpireJoin(newEmpire);
            newEmpire.data.timestamp_member_joined = World.world.getCurWorldTime();
            
        }
        newEmpire.create_year_name();
        newEmpire.recalculate();
        if (data.has_year_name)
        {
            TranslateHelper.LogNewEmperor(ruler, newKingdom.capital, newEmpire.data.year_name);
        }
        else
        {
            TranslateHelper.LogNewEmperorWest(ruler, newKingdom.capital);
        }
        
        newKingdom.SetKingdomCoreName(newEmpire.GetEmpireName(), newEmpire.data.name);
        // 分封制的春秋战国：时代、诸侯归属接着走(以前换一家核心就从头算起)
        ZhouEraSystem.CarryOver(data.zhou, id, newEmpire);
        ModClass.EMPIRE_MANAGER.dissolveEmpire(this, continued: true);
        return true;
    }
    public sealed override void setDefaultValues()
    {
        base.setDefaultValues();
    }
    public override int countTotalMoney()
    {
        // Base statistics dispatch through our safe getUnits; kingdom counters bypass it.
        return base.countTotalMoney();
    }
    public override int countHappyUnits()
    {
        return base.countHappyUnits();
    }
    public override int countSick()
    {
        return base.countSick();
    }
    public override int countHungry()
    {
        return base.countHungry();
    }
    public override int countStarving()
    {
        return base.countStarving();
    }
    public override int countChildren()
    {
        return base.countChildren();
    }
    public override int countAdults()
    {
        return base.countAdults();
    }
    public override int countHomeless()
    {
        return base.countHomeless();
    }
    public override IEnumerable<Family> getFamilies()
    {
        List<Kingdom> tKingdoms = this.kingdoms_list;
        int num;
        for (int i = 0; i < tKingdoms.Count; i = num + 1)
        {
            Kingdom tKingdom = tKingdoms[i];
            foreach (Family tFamily in tKingdom.getFamilies())
            {
                yield return tFamily;
            }
            IEnumerator<Family> enumerator = null;
            num = i;
        }
        yield break;
    }

    public override bool hasFamilies()
    {
        List<Kingdom> tKingdoms = this.kingdoms_list;
        for (int i = 0; i < tKingdoms.Count; i++)
        {
            if (tKingdoms[i].hasFamilies())
            {
                return true;
            }
        }
        return false;
    }

    // Token: 0x0600111A RID: 4378 RVA: 0x000C753C File Offset: 0x000C573C
    public override int countMales()
    {
        return base.countMales();
    }

    // Token: 0x0600111B RID: 4379 RVA: 0x000C7578 File Offset: 0x000C5778
    public override int countFemales()
    {
        return base.countFemales();
    }

    // Token: 0x0600111C RID: 4380 RVA: 0x000C75B4 File Offset: 0x000C57B4
    public override int countHoused()
    {
        return base.countHoused();
    }
    public override ColorLibrary getColorLibrary()
    {
        return AssetManager.kingdom_colors_library;
    }

    // 颜色编号越界(原版 updateColor 记的是颜色在色库里的位置，给的颜色不在色库里就记成 -1)：原版取色下标越界，
    // 附庸独立、同步帝国颜色等处一路报错(玩家日志 2026-10-16)。国家那边见 VanillaGuardPatch，这里是帝国：
    // 越界时用核心王国的颜色，并把编号修回色库里
    public override ColorAsset getColor()
    {
        if (_cached_color != null) return _cached_color;
        var colors = getColorLibrary()?.list;
        if (data == null || colors == null || colors.Count == 0) return null;
        if (data.color_id >= 0 && data.color_id < colors.Count) return base.getColor();
        Kingdom core = CoreKingdom;
        ColorAsset coreColor = core?.data != null && !core.isRekt() ? core.getColor() : null;
        int index = coreColor != null ? colors.IndexOf(coreColor) : -1;
        if (index < 0 && coreColor != null)
        {
            _cached_color = coreColor;
            return coreColor;
        }
        if (index < 0) index = global::System.Math.Abs(data.color_id) % colors.Count;
        LogService.LogWarning($"[EmpireCraft] 帝国 {data.name}({data.id}) 的颜色编号 {data.color_id} 超出颜色库(共 {colors.Count} 种)，改用第 {index} 种");
        data.setColorID(index);
        if (data.original_color_id < 0 || data.original_color_id >= colors.Count) data.original_color_id = index;
        return base.getColor();
    }

    public override void generateBanner()
    {
        Sprite[] tBgs = World.world.alliances.getBackgroundsList();
        this.data.banner_background_id = Randy.randomInt(0, tBgs.Length);
        Sprite[] tIcons = World.world.alliances.getIconsList();
        this.data.banner_icon_id = Randy.randomInt(0, tIcons.Length);
    }

    public void addFounder(Kingdom pKingdom)
    {
        data.founder_kingdom_name = pKingdom.data.name;
        data.founder_kingdom_id = pKingdom.getID();
        EmpireData empireData = data;
        // 开国之君按人记(没有实体的也认，见 KingdomRulers)
        PersonView founder = pKingdom.RulerPerson();
        Actor king = founder.Body;
        empireData.founder_actor_name = founder.Exists ? founder.Name : null;
        long kingId = founder.Id, kingIdentity = founder.Identity?.id ?? -1L;
        SetFounder(kingId, kingIdentity);
        if (empireData.dynasty_founder_actor_id <= 0) SetDynastyFounder(kingId, kingIdentity);
        RepairFoundingEmperorMarker();
        join(pKingdom, true, true);
        // 按人授开国之号：君主改纯数据后开国之君多没有实体(king 为空)，以前传实体，没实体就什么都不授——开国雄主从此绝迹
        RulerTraitSystem.OnCrowned(this, king != null ? PersonView.Of(king) : founder);
    }

    public bool IsFoundingEmperorHistory(EmpireCraftHistory history)
    {
        if (history == null) return false;
        long dynastyFounderId = ResolveDynastyFounderActorId();
        return history.is_first || IsFounderReign(history, dynastyFounderId);
    }

    // 改记开国之君(帝国的开国之君)、本朝开国之君(改朝换代后的第一位)：单位编号与族谱身份一起写(2026-12-01 第 6 期)——
    // 只改编号、身份还记着上一位的，按"编号或身份相同"认人(见 FounderGrace)会把今上认成开国之君。
    // 剧本中途开局(WorldMapHistory)、分立承袭(EmpirePartitionSystem)、篡位改朝(EmpireCraftPlotsAddition)都走这里
    public void SetFounder(long actorId, long identityId)
    {
        if (data == null) return;
        data.founder_actor_id = actorId;
        data.founder_identity_id = identityId > 0 ? identityId : -1L;
    }

    public void SetDynastyFounder(long actorId, long identityId)
    {
        if (data == null) return;
        data.dynasty_founder_actor_id = actorId;
        data.dynasty_founder_identity_id = identityId > 0 ? identityId : -1L;
    }

    // 这一页记的是开国之君或本朝开国之君：按单位编号比——史书页与开国之君是同一时刻从同一实体记下的，编号必然一致；
    // 族谱身份只用来认在世的今上(落成换了编号，见 FounderGrace)。读档时也调，不查族谱
    private bool IsFounderReign(EmpireCraftHistory history, long dynastyFounderId) =>
        history != null && data != null && history.id > 0 &&
        (history.id == data.founder_actor_id || history.id == dynastyFounderId);

    public void RepairFoundingEmperorMarker()
    {
        if (data == null) return;
        long dynastyFounderId = ResolveDynastyFounderActorId();
        // 在位这一页按开国之君核定，不是的清掉(开国之君改记了别人——剧本中途开局、分立承袭——旧标记不能留着)；
        // 已收进史书的各页只补不清(前几朝的开国之君不在这两个编号里)
        if (data.currentHistory != null)
        {
            data.currentHistory.is_first = IsFounderReign(data.currentHistory, dynastyFounderId);
        }
        if (data.history == null) return;
        foreach (EmpireCraftHistory history in data.history)
        {
            if (IsFounderReign(history, dynastyFounderId))
            {
                history.is_first = true;
            }
        }
    }

    private long ResolveDynastyFounderActorId()
    {
        if (data == null) return -1L;
        if (data.dynasty_founder_actor_id > 0) return data.dynasty_founder_actor_id;

        string dynastyName = data.currentHistory?.dynasty_name ?? GetEmpireName();
        string royalSurname = data.currentHistory?.royal_surname ?? EmpireSpecificClan?.name ?? "";
        bool MatchesCurrentDynasty(EmpireCraftHistory history)
        {
            if (history == null) return false;
            bool dynastyMatches = string.IsNullOrWhiteSpace(dynastyName) || history.dynasty_name == dynastyName;
            bool surnameMatches = string.IsNullOrWhiteSpace(royalSurname) || history.royal_surname == royalSurname;
            return dynastyMatches && surnameMatches;
        }

        EmpireCraftHistory founder = data.history?.LastOrDefault(history =>
            history?.is_first == true && MatchesCurrentDynasty(history));
        founder ??= data.history?.FirstOrDefault(MatchesCurrentDynasty);
        if (founder == null && MatchesCurrentDynasty(data.currentHistory))
        {
            founder = data.currentHistory;
        }

        // 族谱身份跟着记(读档时也会走到这里，族谱还没读进来：只取记着的，没有的等年结补，见 BackfillPersonIdentities)
        if (founder?.id > 0) SetDynastyFounder(founder.id, founder.identity_id);
        else if (data.founder_actor_id > 0) SetDynastyFounder(data.founder_actor_id, data.founder_identity_id);
        else SetDynastyFounder(EmperorPerson.Id, -1L);
        return data.dynasty_founder_actor_id;
    }

    public void update()
    {
        if (AncientWarfareCompatibility.Owns(CoreKingdom)) return;
        if (data == null || World.world == null || _updatingHonoraryPeerages) return;
        Kingdom coreKingdom = CoreKingdom;
        if (coreKingdom == null || coreKingdom.isRekt()) return;
        using (FrameProfiler.Measure("帝国·改划与补帝"))
        {
            AdministrationReorganizationSystem.Resume(this);
            RepairUnregisteredEmperor();
        }
        // 义帝的朝廷寄居盟主那里，没有实事可管：年结、积弊、权臣、封授都不走(每月另结，见 RighteousEmperor)
        if (RighteousEmperor.Active(this)) return;
        Regime regime = coreKingdom.GetRegime();
        using (FrameProfiler.Measure("帝国·复合帝国"))
        {
            CompositeEmpireService.Update(this);
            // 朝廷用了中原制度的外族王朝改汉名国号(复合帝国每年结算时也查；不是复合帝国的只在这里查，见 CompositeEmpireService)
            CompositeEmpireService.TryAdoptInstitutionalCultureName(this);
        }
        // 京师失守、朝廷另立都城：南渡偏安(要在积弊、民变结算之前，见 SouthernRetreatSystem)
        using (FrameProfiler.Measure("帝国·南渡")) SouthernRetreatSystem.Check(this);
        // 末世诸镇割据、争奉天子(见 HegemonCourt)
        using (FrameProfiler.Measure("帝国·霸府")) HegemonCourt.Update(this);
        // 京师粮路：漕运断了京师缺粮(见 GrainRoute)
        using (FrameProfiler.Measure("帝国·漕运")) GrainRoute.Update(this);
        using (FrameProfiler.Measure("帝国·立宪与经济")) ConstitutionalEconomySystem.Update(this);
        // 土崩瓦解收束时可能就此灭亡，后面的更新不再跑
        if (IsArchived()) return;
        using (FrameProfiler.Measure("帝国·制度")) InstitutionSystem.Update(this);
        // 科技革新：与朝议、改革线并行的第三条线(用户 2026-11-11 "还有派系会支持的科技革新""也可以并行"，见 TechDriveSystem)
        using (FrameProfiler.Measure("帝国·科技革新")) TechDriveSystem.Update(this);
        // 上面的制度更新可能在本帧直接完成改制。后续行为必须读取新政体，
        // 否则刚进入现代的国家还会按旧郡县制配置再册封一次。
        regime = coreKingdom.GetRegime();
        // 日本的朝廷：天皇家不绝嗣、只称名，亲政守不守得住(见 JapanCourt)
        using (FrameProfiler.Measure("帝国·天皇家")) JapanCourt.Tend(this);
        using (FrameProfiler.Measure("帝国·封授与权臣"))
        if (regime?.type == RegimeType.LvLing)
        {
            // 议会存续期间由议会选出的总理大臣执政，不再产生权臣
            if (ParliamentSystem.HasParliament(this) || ConstitutionalSuccessionSystem.IsProtected(this))
            {
                if (MilitaryRegency.Active(this)) MilitaryRegency.Dissolve(this, null);
                if (data.powerful_minister_id > 0) ClearPowerfulMinister();
            }
            // 日本的朝廷没有幕府时由关白执政(见 MilitaryRegency)
            else if (JapanCourt.IsCourt(this)) TendMilitaryRegency();
            else
                using (FrameProfiler.Measure("帝国·权臣")) UpdatePowerfulMinister(regime);
            ProcessTerritorialAcquisitionEnfeoff();
        }
        else
        {
            // 西方中央集权君主制、神权国家同郡县制一样，直辖的法理要划成辖区/教区
            // 阿拉伯：打下的法理设行省派埃米尔(见 EmirateSystem)
            // 元首制：核心打下的城设行省
            // 哪些政体划分打下的法理读政体配置(partition_conquests)：封建、周制、阿拉伯、幕府……
            // 穿越政体：共同纲领以后打下的法理划成大区(见 TransmigrantSystem.Partitions)
            if (IsWesternCentralized() || RegimeManager.GetTemplate(regime?.type)?.partition_conquests == true ||
                IsPrincipate() || TransmigrantSystem.Partitions(this))
                ProcessTerritorialAcquisitionEnfeoff();
            // 游牧施行行省制度后，打下的法理设行省(那一步里也补分兀鲁思)
            // 游牧入主走分治的(朝廷仍是游牧政体)：入主以后打下的地也照样设行省、分封
            else if (IsNomadProvincial() || CompositeEmpireService.NomadConquest(this)) ProcessTerritorialAcquisitionEnfeoff();
            // 游牧兀鲁思：大汗死时正在打仗没分成的，停战后补分(见 EnfeoffmentHelper.UlusPartition)
            else if (regime?.type == RegimeType.YouMu) EnfeoffmentHelper.ResumeSuccessionEnfeoff(this);
            // 汗庭直辖的法理每年至多一块分给成年宗王做兀鲁思(见 PartialEnfeoffment；以前打下的地永远留在汗庭直辖)
            if (regime?.type == RegimeType.YouMu) PartialEnfeoffment.TickUlus(this);
            // 兀鲁思渐行渐远：大汗弱时自主到顶的兀鲁思和平独立(见 NomadCycleSystem.UlusDrift)
            if (regime?.type == RegimeType.YouMu) NomadCycleSystem.UlusDrift(this);
            // 哈里发弱时埃米尔世袭坐大
            if (regime?.type == RegimeType.Arabic) EmirateSystem.Tick(this);
            // 幕府将军、苏丹以权臣执政(见 MilitaryRegency)；别的非律令政体不设权臣
            if (regime?.type is RegimeType.Bakufu or RegimeType.Arabic) TendMilitaryRegency();
            else if (regime != null && data.powerful_minister_id > 0) ClearPowerfulMinister();
        }
        // 现代国家不再运行传统封爵、恩赏爵位或爵位承袭流程。
        if (regime?.type == RegimeType.Modern || regime?.enfeoff_virtual_only != true) return;
        bool legalPeeragesDue = data.last_legal_peerage_timestamp < 0 ||
            Date.getMonthsSince(data.last_legal_peerage_timestamp) >= 1;
        bool honoraryPeeragesDue = regime.enable_auto_honorary_peerages &&
            (data.last_honorary_peerage_timestamp < 0 || Date.getYearsSince(data.last_honorary_peerage_timestamp) >= 1);
        if (!legalPeeragesDue && !honoraryPeeragesDue) return;

        using var peerageTiming = FrameProfiler.Measure("帝国·爵位");
        _updatingHonoraryPeerages = true;
        try
        {
            if (legalPeeragesDue)
            {
                data.last_legal_peerage_timestamp = World.world.getCurWorldTime();
                ProcessLegalPeerageSuccession();
                if (regime.enable_auto_honorary_peerages) ProcessHonoraryPeerageInheritance(regime);
            }
            if (!honoraryPeeragesDue) return;
            data.last_honorary_peerage_timestamp = World.world.getCurWorldTime();

            List<Actor> candidates = getUnits()
                .Where(a => a != null && !a.isRekt() && !a.IsRulerPerson() && !a.HasHonoraryPeerage() && !IsInnerPalace(a) &&
                            !EmpireCraft.Scripts.GeneralSystems.Succession.HeldPeerages.AboveHonorary(PersonView.Of(a), this))
                .ToList();
            foreach (string peerageKey in regime.virtual_honorary_peerages ?? new List<string>())
            {
                if (IsHonoraryPeerageReserved(peerageKey)) continue;
                Actor candidate = GetHonoraryPeerageCandidate(candidates, peerageKey);
                if (candidate != null && candidate.GrantHonoraryPeerage(this, peerageKey)) return;
            }
        }
        finally
        {
            _updatingHonoraryPeerages = false;
        }
    }

    // 后妃、太后不封公侯，也不袭爵：她们在后宫有位号、攒政绩，以前年年按政绩挑人就挑到了皇后(金皇后裴满氏封了怀德侯)。
    // 后族要封赏另走诉求，封的是外戚首领(见 TempFac_封赏后族)
    private bool IsInnerPalace(Actor actor)
    {
        if (actor.IsHaremOrConsort()) return true;
        PersonView dowager = EmpressDowagerPerson();
        return dowager.Exists && dowager.Body == actor;
    }

    private Actor GetHonoraryPeerageCandidate(IEnumerable<Actor> candidates, string peerageKey)
    {
        bool IsCivilMerit(Actor a) => !a.isWarrior() && (a.GetOrCreate().officeIdentity?.TotalPerformance ?? 0) >= 500 && a.renown >= 100;
        bool IsMilitaryMerit(Actor a) => a.isWarrior() && a.renown >= 120;
        return peerageKey switch
        {
            "tang_honorary_anle_gong" => candidates.Select(actor => (actor, priority: GetAnlePeeragePriority(actor)))
                .Where(item => item.priority > 0).OrderByDescending(item => item.priority)
                .ThenBy(item => item.actor.GetPersonalIdentity()?.rank ?? int.MaxValue)
                .ThenBy(item => item.actor.id).Select(item => item.actor).FirstOrDefault(),
            "tang_honorary_wenan_gong" or "tang_honorary_longxi_gong" => candidates.Where(IsCivilMerit).OrderByDescending(a => a.renown).FirstOrDefault(),
            "tang_honorary_wujun_hou" => candidates.Where(a => IsMilitaryMerit(a) && a.renown >= 250).OrderByDescending(a => a.renown).FirstOrDefault(),
            "tang_honorary_zhongyong_hou" => candidates.Where(a => IsMilitaryMerit(a) && (a.GetOrCreate().officeIdentity?.TotalPerformance ?? 0) >= 150).OrderByDescending(a => a.renown).FirstOrDefault(),
            "tang_honorary_huaide_hou" => candidates.Where(a => !a.isWarrior() && (a.GetOrCreate().officeIdentity?.TotalPerformance ?? 0) >= 350).OrderByDescending(a => a.GetOrCreate().officeIdentity.TotalPerformance).FirstOrDefault(),
            _ => null
        };
    }

    public bool IsHonoraryPeerageReserved(string peerageKey)
    {
        return PeerageSuccessionRules.IsReserved(data.honorary_peerage_holders, peerageKey) ||
            getUnits().Any(actor => actor != null && !actor.isRekt() && actor.HasHonoraryPeerage(this) &&
                actor.GetOrCreate().honorary_peerage_key == peerageKey);
    }

    public int GetAnlePeeragePriority(Actor actor)
    {
        if (actor == null || actor.isRekt()) return 0;
        return AnlePeerageRules.CandidatePriority(data.defeated_empire_houses, id, actor.id,
            actor.GetSpecificClan()?.id ?? -1L, actor.kingdom?.GetEmpire() == this, actor.IsRulerPerson(),
            actor.GetPersonalIdentity()?.id ?? -1L);
    }

    public void RememberDefeatedEmpireHouse(DefeatedEmpireHouse house)
    {
        if (house == null || house.empire_id <= 0 || house.empire_id == id) return;
        data.defeated_empire_houses ??= new List<DefeatedEmpireHouse>();
        if (data.defeated_empire_houses.Any(old => old != null && old.empire_id == house.empire_id &&
            old.emperor_id == house.emperor_id && old.royal_clan_id == house.royal_clan_id)) return;
        data.defeated_empire_houses.Add(new DefeatedEmpireHouse
        {
            empire_id = house.empire_id,
            emperor_id = house.emperor_id,
            // 废帝的族谱身份：战时记下的单位编号(他这时多半已并回人口)按族谱认回
            emperor_identity_id = house.emperor_identity_id > 0 ? house.emperor_identity_id : IdentityOfActor(house.emperor_id),
            royal_clan_id = house.royal_clan_id
        });
    }

    // 持爵人并回人口后又落成(换了编号)：爵位接回新实体(并回人口时扩展数据里的爵位已交出)。他已另持一爵的不动，名下照旧记着
    // 虚拟族人落成(见 VirtualGenealogySystem.Realize)：各帝国记着他持的恩赏爵位接回新实体。
    // 以前只在恩赏爵位年结(ProcessHonoraryPeerageInheritance)里接回，那只对施行恩赏爵位的政体跑，别的政体的名额一直空占着
    public static void ReattachHonoraryPeerages(Actor body, long identityId)
    {
        if (identityId <= 0 || body?.data == null || ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            Dictionary<string, long> holders = empire?.data?.honorary_peerage_holder_identities;
            if (holders == null || holders.Count == 0 || empire.IsArchived()) continue;
            foreach (KeyValuePair<string, long> pair in holders.ToList())
                if (pair.Value == identityId) empire.ReattachHonoraryPeerage(pair.Key, body);
        }
    }

    // 本朝的恩赏爵位有没有这一爵、有没有人管承袭(年结只对这类政体跑，见 update)：没有的不给没实体的人记名(记了没人接回、没人承袭)
    public bool KeepsHonoraryPeerage(string peerageKey)
    {
        Regime regime = CoreKingdom?.GetRegime();
        return regime != null && regime.type != RegimeType.Modern && regime.enfeoff_virtual_only &&
               regime.enable_auto_honorary_peerages && regime.virtual_honorary_peerages?.Contains(peerageKey) == true;
    }

    private void ReattachHonoraryPeerage(string peerageKey, Actor body)
    {
        if (body?.data == null || body.isRekt() || !body.isAlive()) return;
        var extra = body.GetOrCreate();
        if (body.HasHonoraryPeerage() && extra.honorary_peerage_key != peerageKey) return;
        extra.honorary_peerage_key = peerageKey;
        extra.honorary_peerage_empire_id = data.id;
        RememberHonoraryPeerageHolder(peerageKey, body);
    }

    // 没有实体的持爵人(并回人口的废帝封安乐公，见 ImperialLegitimacyChallengeService)：只记在他名下(单位编号是族谱记着的旧编号)，
    // 落成回到地图上时爵位接回他身上(见 ReattachHonoraryPeerage)
    public void RememberHonoraryPeerageHolder(string peerageKey, PersonView holder)
    {
        if (holder.Body != null)
        {
            RememberHonoraryPeerageHolder(peerageKey, holder.Body);
            return;
        }
        if (holder.Identity == null || string.IsNullOrEmpty(peerageKey)) return;
        data.honorary_peerage_holders ??= new Dictionary<string, long>();
        data.honorary_peerage_holder_identities ??= new Dictionary<string, long>();
        data.honorary_peerage_holder_names ??= new Dictionary<string, string>();
        data.honorary_peerage_holders[peerageKey] = holder.Id;
        data.honorary_peerage_holder_identities[peerageKey] = holder.Identity.id;
        data.honorary_peerage_holder_names[peerageKey] = holder.Name;
    }

    public void RememberHonoraryPeerageHolder(string peerageKey, Actor holder)
    {
        holder.CheckSpecificClan(false);
        data.honorary_peerage_holders ??= new Dictionary<string, long>();
        data.honorary_peerage_holder_identities ??= new Dictionary<string, long>();
        data.honorary_peerage_holder_names ??= new Dictionary<string, string>();
        data.honorary_peerage_holders[peerageKey] = holder.id;
        data.honorary_peerage_holder_identities[peerageKey] = holder.GetPersonalIdentity()?.id ?? -1L;
        data.honorary_peerage_holder_names[peerageKey] = holder.getName();
    }

    private static PersonalClanIdentity ResolvePeerageIdentity(long actorId, long identityId)
    {
        PersonalClanIdentity identity = SpecificClanManager.getPerson(identityId);
        if (identity != null) return identity;
        if (SpecificClanManager._actorToPersonLookup.TryGetValue(actorId, out identity)) return identity;
        return World.world.units.get(actorId)?.GetPersonalIdentity();
    }

    // fresh：挑中的嗣子是为这次承袭刚落成的(没封成要并回人口，见 PersonRef.Release)
    // nearKinSteps：没有子孙时近支往上认几代(0 = 只传子孙)。找嗣的步骤见 HereditaryLine
    private Actor FindPeerageDescendant(PersonalClanIdentity predecessor, Func<Actor, bool> isAvailable, out bool fresh,
        int nearKinSteps = 0)
    {
        fresh = false;
        if (predecessor?._specificClan == null) return null;
        // 嗣子连虚拟族人一起按长幼排(纯净地图下多不在地图上；以前只认地图上的，支系承袭几乎总落空，爵位改由朝廷另封)：
        // 挑中虚拟族人才落成，落成后不合格的并回人口、往下再找
        var rejected = new HashSet<long>();
        var line = new EmpirePeerageLine(this, predecessor, isAvailable, rejected, nearKinSteps);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            PersonalClanIdentity found = line.FindHeir(predecessor, out _);
            if (found == null) return null;
            if (!found.is_virtual) return found._actor;
            Actor realized = KinRoster.RealizeFirst(new[] { found }, isAvailable, 1);
            if (realized != null)
            {
                fresh = true;
                return realized;
            }
            rejected.Add(found.id);
        }
        return null;
    }

    // 恩赏爵位没有子孙时，近支往上认几代
    private const int HonoraryKinSteps = 2;

    // 持爵之家绝嗣：爵除，名额空出来另封(用户 2026-12-12 定；以前一直给绝了嗣的人家留着，能封的爵位越来越少)
    private void ReleaseHonoraryPeerage(string peerageKey, Actor holder, string reason = "honorary_peerage_lapsed")
    {
        data.honorary_peerage_holder_names.TryGetValue(peerageKey, out string name);
        if (holder != null)
        {
            holder.GetOrCreate().honorary_peerage_key = "";
            holder.GetOrCreate().honorary_peerage_empire_id = -1L;
        }
        data.honorary_peerage_holders.Remove(peerageKey);
        data.honorary_peerage_holder_identities.Remove(peerageKey);
        data.honorary_peerage_holder_names.Remove(peerageKey);
        if (!string.IsNullOrEmpty(name))
            this.RecordHistory(directContent: string.Format(LM.Get(reason), name, LM.Get(peerageKey)));
    }

    private void ProcessHonoraryPeerageInheritance(Regime regime)
    {
        data.honorary_peerage_holders ??= new Dictionary<string, long>();
        data.honorary_peerage_holder_identities ??= new Dictionary<string, long>();
        data.honorary_peerage_holder_names ??= new Dictionary<string, string>();
        // Backfill legacy saves without letting duplicate grants overwrite the recorded lineage.
        foreach (var group in getUnits().Where(a => a != null && !a.isRekt() && a.HasHonoraryPeerage(this))
            .GroupBy(a => a.GetOrCreate().honorary_peerage_key).ToList())
        {
            if (!data.honorary_peerage_holders.TryGetValue(group.Key, out long registeredId))
            {
                Actor first = group.OrderBy(actor => actor.id).First();
                RememberHonoraryPeerageHolder(group.Key, first);
                registeredId = first.id;
            }
            foreach (Actor actor in group)
            {
                if (actor.id == registeredId) RememberHonoraryPeerageHolder(group.Key, actor);
                else
                {
                    actor.GetOrCreate().honorary_peerage_key = "";
                    actor.GetOrCreate().honorary_peerage_empire_id = -1L;
                }
            }
        }

        foreach (string peerageKey in (regime.virtual_honorary_peerages ?? new List<string>()).ToList())
        {
            if (!data.honorary_peerage_holders.TryGetValue(peerageKey, out long holderId)) continue;
            Actor holder = World.world.units.get(holderId);
            // 已经封了王、有了封国的，不兼着公侯：收回另封。安乐公是废帝的名分，不收
            data.honorary_peerage_holder_identities.TryGetValue(peerageKey, out long styledId);
            PersonView styled = holder != null && !holder.isRekt() ? PersonView.Of(holder) : PersonView.Of(ResolvePeerageIdentity(holderId, styledId));
            if (peerageKey != "tang_honorary_anle_gong" && styled.Alive &&
                EmpireCraft.Scripts.GeneralSystems.Succession.HeldPeerages.AboveHonorary(styled, this))
            {
                ReleaseHonoraryPeerage(peerageKey, styled.Body, "honorary_peerage_outranked");
                continue;
            }
            if (holder != null && !holder.isRekt()) continue;
            data.honorary_peerage_holder_identities.TryGetValue(peerageKey, out long identityId);
            PersonalClanIdentity predecessor = ResolvePeerageIdentity(holderId, identityId);
            // 持爵人按族谱判身故(2026-12-01 第 6 期)：以前实体一没就当身故，并回人口的安乐公(废帝)、前朝遗老还活着，
            // 爵位就被子孙承袭了。虚拟族人照旧持爵；又落成回到地图上(换了编号)的，爵位接回他身上
            if (KinRoster.Virtual(predecessor)) continue;
            if (KinRoster.OnMap(predecessor))
            {
                ReattachHonoraryPeerage(peerageKey, predecessor._actor);
                continue;
            }
            Actor heir = FindPeerageDescendant(predecessor, a => a != null && !a.isRekt() && !a.IsRulerPerson() &&
                a.kingdom?.GetEmpire() == this && !a.HasHonoraryPeerage() && !IsInnerPalace(a) &&
                !EmpireCraft.Scripts.GeneralSystems.Succession.HeldPeerages.AboveHonorary(PersonView.Of(a), this), out _, HonoraryKinSteps);
            if (heir == null)
            {
                if (LivingKinLine.Extinct(predecessor, HonoraryKinSteps)) ReleaseHonoraryPeerage(peerageKey, holder);
                continue;
            }

            if (holder != null)
            {
                holder.GetOrCreate().honorary_peerage_key = "";
                holder.GetOrCreate().honorary_peerage_empire_id = -1L;
            }
            heir.GetOrCreate().honorary_peerage_key = peerageKey;
            heir.GetOrCreate().honorary_peerage_empire_id = data.id;
            data.honorary_peerage_holder_names.TryGetValue(peerageKey, out string predecessorName);
            RememberHonoraryPeerageHolder(peerageKey, heir);
            TranslateHelper.LogPeerageInherited(heir, this, LM.Get(peerageKey), predecessor,
                holderId, predecessorName ?? holder?.getName());
        }
    }

    public bool TryRepairState(string reason = "")
    {
        if (AncientWarfareCompatibility.Owns(CoreKingdom)) return true;
        if (IsArchived() || data == null || World.world == null)
        {
            return false;
        }

        kingdoms_hashset ??= new HashSet<Kingdom>();
        kingdoms_list ??= new List<Kingdom>();
        cities_list ??= new List<City>();
        given_Kingdoms ??= new List<Kingdom>();
        taken_Kingdoms ??= new List<Kingdom>();
        data.kingdoms ??= new List<long>();
        data.cities ??= new List<long>();
        data.given_Kingdoms ??= new List<long>();
        data.taken_Kingdoms ??= new List<long>();
        data.history_emperrors ??= new List<string>();
        data.PreviousYearsMoney ??= new List<int>();
        data.honorary_peerage_holders ??= new Dictionary<string, long>();

        bool repaired = false;
        HashSet<Kingdom> rebuiltKingdoms = new HashSet<Kingdom>();

        foreach (Kingdom kingdom in kingdoms_hashset)
        {
            if (EmpireMembershipService.BelongsTo(this, kingdom))
            {
                rebuiltKingdoms.Add(kingdom);
            }
        }

        foreach (Kingdom kingdom in kingdoms_list)
        {
            if (EmpireMembershipService.BelongsTo(this, kingdom))
            {
                rebuiltKingdoms.Add(kingdom);
            }
        }

        foreach (long kingdomId in data.kingdoms)
        {
            Kingdom kingdom = World.world.kingdoms.get(kingdomId);
            if (EmpireMembershipService.BelongsTo(this, kingdom))
            {
                rebuiltKingdoms.Add(kingdom);
            }
        }

        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom == null || kingdom.isRekt()) continue;
            if (kingdom.GetEmpireID() == this.id)
            {
                rebuiltKingdoms.Add(kingdom);
            }
        }

        if (!kingdoms_hashset.SetEquals(rebuiltKingdoms))
        {
            kingdoms_hashset = rebuiltKingdoms;
            repaired = true;
        }

        List<City> previousCities = cities_list;
        recalculate();

        if (previousCities.Count != cities_list.Count || previousCities.Except(cities_list).Any())
        {
            repaired = true;
        }

        Kingdom currentCore = CoreKingdom;
        bool coreInvalid = currentCore == null || currentCore.isRekt() || !kingdoms_hashset.Contains(currentCore) ||
                           // 霸府时局里天子寄居诸镇，朝廷没有城也不换中央(见 HegemonCourt.Lodged)
                           currentCore.cities.Count <= 0 && !HegemonCourt.Lodged(this);
        bool coreChanged = false;
        if (coreInvalid)
        {
            long preferredCoreId = data.last_core_kingdom_id > 0 ? data.last_core_kingdom_id : data.empire;
            Kingdom candidate = kingdoms_list
                .Where(k => k != null && !k.isRekt() && k.cities.Count > 0)
                .OrderByDescending(k => k.id == preferredCoreId)
                .ThenByDescending(k => k == currentCore)
                .ThenByDescending(k => k.IsEmpire())
                .ThenByDescending(k => k.countTotalWarriors())
                .ThenByDescending(k => k.cities.Count)
                .FirstOrDefault();

            if (candidate != null)
            {
                coreChanged = candidate != currentCore;
                string imperial = coreChanged ? InstitutionSystem.GetCustomsCulture(this) : null;
                string previousRealm = coreChanged && currentCore?.data != null ? CultureService.GetRealmCulture(currentCore) : null;
                CoreKingdom = candidate;
                SyncCoreKingdomReference();
                if (coreChanged) AlignCoreCulture(imperial, previousRealm);
                // 原中央灭亡或丢光城池、就地改立中央：同一个帝国，国号不随新中央改
                if (coreChanged && currentCore != null)
                {
                    CarryStateName(currentCore);
                    KeepNameOnNewCore();
                }
                repaired = true;
            }
        }

        if (CoreKingdom == null || CoreKingdom.isRekt() || !kingdoms_hashset.Contains(CoreKingdom))
        {
            if (!string.IsNullOrEmpty(reason))
            {
                LogService.LogInfo($"帝国 {id} 修复失败: {reason}");
            }
            return false;
        }

        // Only the actual core kingdom may retain the empire-center marker. Older
        // saves and capital transfers could leave the previous core marked as a
        // second direct domain, which also kept its stale local office/type.
        foreach (Kingdom kingdom in kingdoms_list.ToList())
        {
            if (kingdom == null || kingdom.isRekt()) continue;
            bool shouldBeCore = kingdom == CoreKingdom;
            KingdomExtension.KingdomExtraData extraData = kingdom.GetOrCreate();
            bool markerChanged = extraData.isEmpire != shouldBeCore;
            if (markerChanged)
            {
                extraData.isEmpire = shouldBeCore;
                repaired = true;
            }

            KingdomType currentType = kingdom.GetKingdomType();
            bool staleCentralType = !shouldBeCore && currentType is KingdomType.LvLing_centre or
                KingdomType.Modern_centre or KingdomType.Origin_centre or KingdomType.YouMu_centre;
            if (markerChanged || staleCentralType)
            {
                EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
            }
        }

        // 中央官署只在缺失、残缺(登记的官职不在官职表里)、政体对不上或换了核心国时重建，完好的只重新挂到核心国上。
        // 以前每次修复都整套重建，而读档、存档都会经 EmpireManager.update → checkActive 走到这里：
        // 三公卿士、三公九卿、后宫每次存读档都换成一套新的空缺官职，在任者留着指向已删官职的"在任"标记，
        // 存档里中央官职从来都是空的，读档后朝廷一片空缺，要等帝国 AI 重新选官
        bool rebuild = data.centerOffice == null || coreChanged;
        if (data.centerOffice == null)
        {
            data.centerOffice = new CenterOffice();
            repaired = true;
        }

        try
        {
            // 判断完好要取核心国的政体，读档后头一回取会现建政体(还原派系、迁移诉求清单)：放在 try 里，
            // 出错照旧按重建兜底。以前它在 try 外，一出错就从 checkActive 一路抛出读档流程，后面的帝国核心、法理、宗族都读不进来
            if (!rebuild) rebuild = !data.centerOffice.IsIntact(CoreKingdom);
            if (rebuild) data.centerOffice.Init(CoreKingdom);
            else
            {
                data.centerOffice.SyncMetaObject(CoreKingdom);
                // 不重建时也要把派系占比对回核心国的派系(以前由每次重建顺带做，见 CenterOffice.SyncFactionRatios)
                data.centerOffice.SyncFactionRatios(CoreKingdom);
            }
        }
        catch (Exception e)
        {
            LogService.LogError($"中央官署初始化失败，正在重置: {e}");
            data.centerOffice = new CenterOffice();
            data.centerOffice.Init(CoreKingdom);
            repaired = true;
        }

        if (OriginalCapital == null || OriginalCapital.isRekt() || OriginalCapital.kingdom != CoreKingdom)
        {
            // 朝廷寄居诸镇时本就没有都城，不算修复
            if (OriginalCapital != CoreKingdom.capital) repaired = true;
            OriginalCapital = CoreKingdom.capital;
        }

        if (OriginalCapital != null && !OriginalCapital.isRekt())
        {
            _capitalCenter = OriginalCapital.city_center;
            data.original_capital = OriginalCapital.id;
        }
        SyncCoreKingdomReference();

        if (EmpireClan == null || EmpireClan.isRekt())
        {
            // 君主改纯数据的国里原版 king 为空，getKingClan 恒为空：照王族的原版氏族(见 KingdomRulers.RoyalClanOf)；
            // 王族一个实体都没有时氏族本就为空，这不算修复——以前每回 checkActive 都记一次"已重置并修复"(纯净地图下几个帝国周期性刷屏)
            if (KingdomRulers.DataMode(CoreKingdom))
            {
                Clan royal = KingdomRulers.RoyalClanOf(CoreKingdom);
                long royalId = royal?.data?.id ?? -1L;
                if (royal != EmpireClan || data.empire_clan != royalId) repaired = true;
                EmpireClan = royal;
                data.empire_clan = royalId;
            }
            else
            {
                EmpireClan = CoreKingdom.getKingClan();
                data.empire_clan = EmpireClan?.data?.id ?? -1L;
                repaired = true;
            }
        }

        if (Religion == null || Religion.isRekt())
        {
            Religion = World.world.religions.get(data.Religion);
        }

        given_Kingdoms = given_Kingdoms.Where(k => k != null && !k.isRekt()).Distinct().ToList();
        taken_Kingdoms = taken_Kingdoms.Where(k => k != null && !k.isRekt()).Distinct().ToList();

        if (string.IsNullOrWhiteSpace(data.name))
        {
            string empireName = EmpireCraft.Scripts.GeneralSystems.ColonySystem.SovereignName(CoreKingdom);
            KingdomTitle mainTitle = CoreKingdom.GetMainTitle();
            if (!string.IsNullOrWhiteSpace(mainTitle?.data?.name))
            {
                empireName = mainTitle.data.name;
            }
            SetEmpireName(empireName);
            repaired = true;
        }

        data.kingdoms = kingdoms_list.Where(k => k != null && !k.isRekt()).Select(k => k.id).Distinct().ToList();
        data.cities = cities_list.Where(c => c != null && !c.isRekt()).Select(c => c.id).Distinct().ToList();
        SyncCoreKingdomReference();

        if (repaired && !string.IsNullOrEmpty(reason))
        {
            LogService.LogInfo($"帝国 {id} 已重置并修复: {reason}");
        }

        // 成员国全部失去城市（只剩流散的人口/军队）时帝国已经没有领土，不算修复成功：
        // 否则 checkActive 失败后的兜底修复永远返回 true，帝国会以无领土的"幽灵"状态一直存在，
        // 铭牌上没有国名、人口和兵力停留在旧值。
        return kingdoms_hashset.Any(kingdom => kingdom != null && !kingdom.isRekt() && kingdom.cities?.Count > 0);
    }

    public bool checkActive()
    {
        if (AncientWarfareCompatibility.Owns(CoreKingdom)) return true;
        if (IsArchived()) return false;
        // 日本的朝廷丢光了城：先看迁到谁那里(见 JapanCourt)，接不上才另选中央
        JapanCourt.TryRehouse(this);
        if (!TryRepairState("checkActive precheck"))
        {
            return false;
        }
        bool tChanged = false;
        recalculate();
        List<Kingdom> tKingdoms = this.kingdoms_list;
        if (tKingdoms.Count<=0)
        {
            return false;
        }
        if (CoreKingdom != null)
        {
            if (CoreKingdom.cities.Count <= 0 && !HegemonCourt.Lodged(this))
            {
                // 皇帝按人认(没有实体的也随朝廷迁到新中央，见 KingdomRulers)
                PersonView originalEmperor = EmperorPerson;
                var originalHasHeir = CoreKingdom.HasHeir();
                Kingdom candidate = null;
                foreach (var k in tKingdoms)
                {
                    if (k == CoreKingdom) continue;
                    if (k.isRekt()) continue;
                    if (k.cities.Count <= 0) continue;
                    if (k.GetRegime().GetLeaderSelectMethod() != LeaderSelectMethod.Succession)
                    {
                        candidate = k;
                        break;
                    }
                }
                if (candidate == null)
                {
                    int maxWarriors = -1;
                    foreach (var k in tKingdoms)
                    {
                        if (k == CoreKingdom) continue;
                        if (k.isRekt()) continue;
                        if (k.cities.Count <= 0) continue;
                        int warriors = k.countTotalWarriors();
                        if (warriors >= maxWarriors)
                        {
                            maxWarriors = warriors;
                            candidate = k;
                        }
                    }
                }
                if (candidate != null)
                {
                    // 皇帝不在、由储君入主新中央即是即位：先挑定入主的国，再落成没有实体的储君(立储不落成)并复核
                    // (以前先落成、找不到有城的成员国就作罢，储君留在地图上)
                    Actor originalHeir = originalHasHeir && !originalEmperor.Alive
                        ? EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.HeirBody(CoreKingdom)
                        : originalHasHeir ? CoreKingdom.GetHeir() : null;
                    string imperial = InstitutionSystem.GetCustomsCulture(this);
                    string previousRealm = CoreKingdom?.data != null ? CultureService.GetRealmCulture(CoreKingdom) : null;
                    CoreKingdom = candidate;
                    SyncCoreKingdomReference();
                    AlignCoreCulture(imperial, previousRealm);
                    data.centerOffice.Init(CoreKingdom);
                    KeepNameOnNewCore();
                    if (originalEmperor.Alive)
                    {
                        if (!KingdomRulers.IsRulerOf(originalEmperor, CoreKingdom))
                        {
                            // 主位挪到新中央(不是兼领：旧中央就要没了，见 KingdomRulers.Relocate)；没有实体的皇帝这时落成，按现在的人重新取
                            KingdomRulers.Relocate(CoreKingdom, originalEmperor);
                            originalEmperor = EmperorPerson.Exists ? EmperorPerson : originalEmperor;
                        }
                        if (originalEmperor.Body != null) MoveToEmpireCapital(originalEmperor.Body);
                        else originalEmperor.MoveTo(CoreKingdom.capital);
                    }
                    else
                    {
                        if (originalHeir != null && !originalHeir.isRekt())
                        {
                            if (!KingdomRulers.IsRulerOf(PersonView.Of(originalHeir), CoreKingdom))
                            {
                                KingdomRulers.Appoint(CoreKingdom, originalHeir);
                            }
                            MoveToEmpireCapital(originalHeir);
                        }
                    }
                }
                else
                {
                    return false;
                }
            }
        }
        List<Kingdom> remove_tKingdoms = new List<Kingdom>();
        foreach( Kingdom k in tKingdoms )
        {
            if (k.isRekt()||k.GetEmpire()!=this)
            {
                remove_tKingdoms.Add(k);
                tChanged = true;
            }
        }
        foreach (Kingdom k in remove_tKingdoms)
        {
            if (!k.isRekt())
            {
                leave(k);
            }
            kingdoms_hashset.Remove(k);
        }
        if (tChanged)
        {
            recalculate();
            return TryRepairState("checkActive cleanup");
        }
        return kingdoms_hashset.Count >= 1;
    }

    public int GetCapitalLostTime()
    {
        return Date.getYearsSince(data.center_loss_timestamp);
    }

    public bool IsCapitalLost()
    {
        return data.is_center_lost;
    }
    // Token: 0x06001125 RID: 4389 RVA: 0x000C77B4 File Offset: 0x000C59B4
    public void dissolve()
    {
        foreach (Kingdom kingdom in this.kingdoms_hashset)
        {
            if (EmpireMembershipService.BelongsTo(this, kingdom)) kingdom.EmpireLeave();
        }
        this.kingdoms_hashset.Clear();
        this.kingdoms_list.Clear();
        this.cities_list.Clear();
    }

    // Token: 0x06001126 RID: 4390 RVA: 0x000C7810 File Offset: 0x000C5A10
    public void RefreshCompatibilityMembership()
    {
        if (!AncientWarfareCompatibility.Loaded || AncientWarfareCompatibility.Owns(CoreKingdom)) return;
        // Filter simulation lists only. Keep saved membership so disabling AW does not erase it.
        kingdoms_list.RemoveAll(k => AncientWarfareCompatibility.Owns(k));
        cities_list.RemoveAll(c => AncientWarfareCompatibility.OwnsObject(c));
    }

    public void recalculate()
    {
        if (AncientWarfareCompatibility.Owns(CoreKingdom)) return;
        kingdoms_hashset.RemoveWhere(kingdom => !EmpireMembershipService.BelongsTo(this, kingdom));
        this.kingdoms_list.Clear();
        this.kingdoms_list.AddRange(this.kingdoms_hashset.Where(k => !AncientWarfareCompatibility.Owns(k)));
        cities_list = EmpireMembershipService.EnumerateCities(this).ToList();
        this.mergeWars();
    }

    // Token: 0x06001127 RID: 4391 RVA: 0x000C7834 File Offset: 0x000C5A34
    public bool canJoin(Kingdom pKingdom)
    {
        if (pKingdom == null || pKingdom.isRekt()) return false;
        if (AncientWarfareCompatibility.Owns(CoreKingdom) || AncientWarfareCompatibility.Owns(pKingdom)) return false;
        if (!CanAcceptVoluntarySubmission() || pKingdom.HasRebelledAgainst(this)) return false;
        // 高原之国只称臣受封，不自愿做成员国(见 PlateauTributary)
        if (GeneralSystems.PlateauTributary.Applies(CoreKingdom, pKingdom)) return false;
        // 神力放出的保护期内、自己离开不到十年的，不自愿回来(危急除外，见 MembershipCooldown)
        if (MembershipCooldown.BlocksVoluntary(pKingdom, this)) return false;
        // 已有封建宗主的国家不能再自愿加入帝国：要么先独立，要么被宗主放还(避免双重从属)
        if (GeneralSystems.FeudalVassalService.GetOverlord(pKingdom) != null) return false;
        // 殖民地只认自己的宗主国(见 ColonySystem)
        if (GeneralSystems.ColonySystem.IsColony(pKingdom)) return false;
        if (!ContainsKingdomCapitalInCore(pKingdom) || !MeetsSubmissionPowerThreshold(pKingdom)) return false;
        if (!pKingdom.isOpinionTowardsKingdomGood(CoreKingdom))
        {
            return false;
        }
        return true;
    }

    public bool CanAcceptVoluntarySubmission()
    {
        return !isRekt() && !IsArchived() && CoreKingdom != null && !CoreKingdom.isRekt() &&
               EmpireSubmissionRules.CanAcceptVoluntarySubmission(Mandate, CoreKingdom.GetMoney());
    }

    public bool ContainsKingdomCapitalInCore(Kingdom kingdom)
    {
        if (kingdom?.capital == null || kingdom.capital.isRekt()) return false;
        EmpireCore core = EmpireCoreManager.Get(this);
        return core != null && kingdom.capital.GetEmpireCore() == core;
    }

    public bool MeetsTributaryPowerThreshold(Kingdom kingdom)
    {
        return kingdom != null && NationalPowerRules.IsWithinShare(kingdom.GetNationalPower(),
            GetNationalPower(), NationalPowerRules.TributaryMaximumShare);
    }

    public bool MeetsSubmissionPowerThreshold(Kingdom kingdom)
    {
        return kingdom != null && NationalPowerRules.IsWithinShare(kingdom.GetNationalPower(),
            GetNationalPower(), NationalPowerRules.SubmissionMaximumShare);
    }
    public override void save()
    {
        if (this.data == null)
        {
            return;
        }
        if (this.CoreKingdom == null) return;
        if (this.CoreKingdom.data == null) return;
        recalculate();
        this.data.kingdoms = new List<long>();
        foreach (Kingdom tKingdom in this.kingdoms_hashset)
        {
            if (tKingdom!=null)
            {
                this.data.kingdoms.Add(tKingdom.id);
            }
        }
        this.data.cities = new List<long>();
        foreach (City tCity in this.cities_list)
        {
            if (!tCity.isRekt())
            {
                this.data.cities.Add(tCity.id);
            }
        }

        this.data.Religion = Religion?.id ?? -1L;
        foreach (var k in this.given_Kingdoms)
        {
            this.data.given_Kingdoms.Add(k.getID());
        }

        foreach (var k in this.taken_Kingdoms)
        {
            this.data.taken_Kingdoms.Add(k.getID());
        }
        SyncCoreKingdomReference();
        this.data.original_capital = !this.OriginalCapital.isRekt() ? this.OriginalCapital.data.id : -1L;
        try
        {
            this.data.empire_clan = this.EmpireClan == null ? -1L : this.EmpireClan.data.id;
        }
        catch (Exception e)
        {
            this.data.empire_clan = -1L;
            LogService.LogError($"存储帝国氏族失败: {e}");
        }

    }

    // Token: 0x0600112B RID: 4395 RVA: 0x000C7CCC File Offset: 0x000C5ECC
    public override void loadData(EmpireData pData)
    {
        base.loadData(pData);
        if (pData.archived)
        {
            this.EmpireClan = World.world.clans.get(pData.empire_clan);
            this.Religion = World.world.religions.get(pData.Religion);
            this.OriginalCapital = World.world.cities.get(pData.original_capital);
            this.CoreKingdom = World.world.kingdoms.get(pData.empire);
            if (this.CoreKingdom == null || this.CoreKingdom.isRekt())
            {
                this.CoreKingdom = World.world.kingdoms.get(pData.last_core_kingdom_id);
            }
            SyncCoreKingdomReference();
            return;
        }
        foreach (long tKingdomID in this.data.kingdoms ?? new List<long>())
        {
            Kingdom tKingdom = World.world.kingdoms.get(tKingdomID);
            if (EmpireMembershipService.BelongsTo(this, tKingdom))
            {
                kingdoms_hashset.Add(tKingdom);
            }
        }
        if (this.data.cities != null)
        {
            foreach (long tCityID in this.data.cities)
            {
                City tCity = World.world.cities.get(tCityID);
                if (tCity != null && EmpireMembershipService.BelongsTo(this, tCity.kingdom))
                {
                    cities_list.Add(tCity);
                }
            }       
        }
        else
        {
            cities_list = new List<City>();
            foreach (var kingdom in kingdoms_hashset)
            {
                cities_list = cities_list.Union(kingdom.cities).ToList();
            }
        }
        
        foreach (var k in pData.given_Kingdoms)
        {
            given_Kingdoms.Add(World.world.kingdoms.get(k));
        }

        foreach (var k in pData.taken_Kingdoms)
        {
            taken_Kingdoms.Add(World.world.kingdoms.get(k));
        }

        this.Religion = World.world.religions.get(pData.Religion);
        this.CoreKingdom = World.world.kingdoms.get(pData.empire);
        if (!EmpireMembershipService.BelongsTo(this, CoreKingdom))
        {
            this.CoreKingdom = World.world.kingdoms.get(pData.last_core_kingdom_id);
        }
        if (!EmpireMembershipService.BelongsTo(this, CoreKingdom)) CoreKingdom = null;
        if (this.CoreKingdom != null)
        {
            this.CoreKingdom.GetOrCreate().isEmpire = true;
            kingdoms_hashset.Add(CoreKingdom);
            SyncCoreKingdomReference();
        }
        this.EmpireClan = World.world.clans.get(pData.empire_clan);
        this.OriginalCapital = World.world.cities.get(pData.original_capital);
        RepairFoundingEmperorMarker();
        this.recalculate();
    }

    // Token: 0x06001128 RID: 4392 RVA: 0x000C7890 File Offset: 0x000C5A90
    public void join(Kingdom pKingdom, bool pRecalc = true, bool pForce = false,
        bool pLegitimacyTransfer = false)
    {
        if (pKingdom == null || pKingdom.isRekt()) return;
        if (AncientWarfareCompatibility.Owns(CoreKingdom) || AncientWarfareCompatibility.Owns(pKingdom)) return;
        if (hasKingdom(pKingdom))
        {
            return;
        }
        // 神力放出的国保护期内不得收回，强制的也不行；打仗打下来的、自己危急来投的照旧(见 MembershipCooldown)
        if (MembershipCooldown.BlocksJoin(pKingdom, this)) return;
        // A rebel polity can never return to an empire it previously rebelled against,
        // including through forced or scripted membership changes.
        if (!pLegitimacyTransfer && pKingdom.HasRebelledAgainst(this)) return;
        if (pLegitimacyTransfer) pKingdom.ForgiveRebellionAgainst(this);
        if (!pForce && !this.canJoin(pKingdom))
        {
            return;
        }

        if (pKingdom.IsInEmpire())
        {
            var originalEmpire = pKingdom.GetEmpire();
            originalEmpire.leave(pKingdom);
        }
        kingdoms_hashset.Add(pKingdom);
        cities_list = cities_list.Union(pKingdom.cities).ToList();
        pKingdom.EmpireJoin(this);
        // 帝国与同盟不兼容：入帝国即退出原来的同盟
        ModAllianceService.LeaveAllianceForEmpire(pKingdom);
        pKingdom.SetFiedTimestamp(World.world.getCurWorldTime());
        if (pKingdom.HasTakenAlliance())
        {
            pKingdom.RemoveTakenAlliance();
        }
        if (pKingdom.HasGivenAlliance())
        {
            pKingdom.RemoveGivenAlliance();
        }
        pKingdom.RemoveFactionRatio();
        if (pRecalc)
        {
            recalculate();
        }
        data.timestamp_member_joined = World.world.getCurWorldTime();
        // 古典共和帝国与西方封建帝国本质上是国家联盟：成员完全自治
        if (PersonalUnionService.IsUnionRegime(CoreKingdom) && pKingdom != CoreKingdom)
            CityStateService.GrantAutonomy(pKingdom);
        if (CompositeEmpireService.IsComposite(this))
            CompositeEmpireService.SynchronizeRegionalInstitution(this, pKingdom);
        // 神力拉入的记下稳定期；诊断日志(见 MembershipCooldown)
        if (pKingdom.GetEmpire() == this) MembershipCooldown.OnJoined(pKingdom, this, pForce, pLegitimacyTransfer);
    }

    public void leave(Kingdom pKingdom, bool pRecalc = true, bool isLeave = false)
    {
        if (pKingdom == null) return;
        // 旧帝国只清掉自己的残留记录，不能把已转投别国的国家清成独立，更不能解散新帝国。
        if (pKingdom.GetEmpireID() != id)
        {
            kingdoms_hashset.Remove(pKingdom);
            kingdoms_list.Remove(pKingdom);
            cities_list.RemoveAll(city => city?.kingdom == pKingdom);
            data.kingdoms?.RemoveAll(kingdomId => kingdomId == pKingdom.id);
            if (pRecalc) recalculate();
            return;
        }
        // 不许自立(见 SecessionGate)：开关开着时成员国不叛离；已经在叛乱、在跟中央打的照原规矩收尾。
        // 调用方离开后都看 GetEmpire / IsInEmpire 判成没成
        if (isLeave && pKingdom != CoreKingdom && !pKingdom.isRekt() && !pKingdom.IsLocalRebelling() &&
            !pKingdom.IsFactionRebelling() && (CoreKingdom == null || !pKingdom.isInWarWith(CoreKingdom)) &&
            SecessionGate.Forbids("叛离帝国", $"{pKingdom.data?.name}(离 {data?.name})"))
            return;
        if (isLeave)
        {
            pKingdom.RememberRebellionOrigin(this);
        }
        bool isCoreKingdom = pKingdom == CoreKingdom;
        this.kingdoms_hashset.Remove(pKingdom);
        pKingdom.EmpireLeave(isLeave);
        // 记下离开的帝国与时间(十年内不自愿回来)、神力放出的保护期；诊断日志(见 MembershipCooldown)
        if (!isCoreKingdom) MembershipCooldown.OnLeft(pKingdom, this, isLeave);
        // 走了一国，两边的版图都可能断开(见 RealmContinuity)
        RealmContinuity.Note(pKingdom);
        RealmContinuity.Note(CoreKingdom);
        cities_list = this.cities_list.Except(pKingdom?.cities??new List<City>()).ToList();
        if (isCoreKingdom)
        {
            CheckDissolve(pKingdom);
        } else
        {
            if (ShouldDissolveEmpire())
            {
                if (!TryRepairState("leave after kingdom removed"))
                {
                    ModClass.EMPIRE_MANAGER.dissolveEmpire(this);
                    LogService.LogInfo("帝国内部国家数量为0解散");
                }
            }
        }
        if (pRecalc)
        {
            this.recalculate();
        }
    }

    private bool ShouldDissolveEmpire()
    {
        // 如果没有王国剩余
        if (countKingdoms() <= 0)
        {
            return true;
        }

        return false;
    }

    public int countBuildings()
    {
        int tResult = 0;
        List<Kingdom> tKingdoms = this.kingdoms_list;
        for (int i = 0; i < tKingdoms.Count; i++)
        {
            Kingdom tKingdom = tKingdoms[i];
            tResult += tKingdom.countBuildings();
        }
        return tResult;
    }


    public int countZones()
    {
        int tResult = 0;
        List<Kingdom> tKingdoms = this.kingdoms_list;
        for (int i = 0; i < tKingdoms.Count; i++)
        {
            Kingdom tKingdom = tKingdoms[i];
            tResult += tKingdom.countZones();
        }
        return tResult;
    }

    public List<TileZone> allZones()
    {
        _zoneScratch.Clear();
        foreach (City city in EmpireMembershipService.EnumerateCities(this))
            foreach (TileZone zone in city.zones)
                if (zone?.city == city) _zoneScratch.Add(zone);
        return _zoneScratch;
    }

    public override int countUnits()
    {
        return this.CountPopulation();
    }


    public int CountPopulation()
    {
        return data.cached_population;
    }

    public void RefreshNationalPower(bool force = false)
    {
        if (data == null || isRekt() || IsArchived()) return;
        if (!force && data.last_national_power_timestamp > 0 &&
            Date.getYearsSince(data.last_national_power_timestamp) < 1)
        {
            return;
        }

        int population = 0;
        int military = 0;
        int economy = 0;
        foreach (Kingdom kingdom in kingdoms_list)
        {
            if (kingdom == null || kingdom.isRekt()) continue;
            kingdom.RefreshNationalPower(force);
            KingdomExtension.KingdomExtraData kingdomData = kingdom.GetOrCreate();
            population += kingdomData.annual_power_population;
            military += kingdomData.annual_power_military;
            economy += kingdomData.annual_power_economy;
        }

        data.annual_power_population = population;
        data.annual_power_military = military;
        data.annual_power_economy = economy;
        data.annual_power_index = NationalPowerRules.Calculate(population, military, economy);
        data.last_national_power_timestamp = World.world.getCurWorldTime();
    }

    public double GetNationalPower()
    {
        RefreshNationalPower();
        return data?.annual_power_index ?? 0d;
    }

    public string GetNationalPowerBreakdown()
    {
        RefreshNationalPower();
        return data == null
            ? "0 / 0 / 0"
            : $"{data.annual_power_population} / {data.annual_power_military} / {data.annual_power_economy}";
    }


    public int countMaxPopulation()
    {
        int tResult = 0;
        List<Kingdom> tKingdoms = this.kingdoms_list;
        foreach (var tKingdom in tKingdoms)
        {
            tResult += tKingdom.getPopulationTotalPossible();
        }
        return tResult;
    }

    public List<City> AllCities()
    {
        return EmpireMembershipService.EnumerateCities(this).ToList();
    }


    public int countCities()
    {
        int tResult = 0;
        List<Kingdom> tKingdoms = this.kingdoms_list;
        for (int i = 0; i < tKingdoms.Count; i++)
        {
            Kingdom tKingdom = tKingdoms[i];
            tResult += tKingdom.countCities();
        }
        return tResult;
    }

    // Token: 0x06001131 RID: 4401 RVA: 0x000C7E41 File Offset: 0x000C6041
    public int countKingdoms()
    {
        return this.kingdoms_hashset.Count;
    }

    // Token: 0x06001132 RID: 4402 RVA: 0x000C7E50 File Offset: 0x000C6050
    public string getMotto()
    {
        if (string.IsNullOrEmpty(this.data.motto))
        {
            this.data.motto = NameGenerator.getName("alliance_mottos", ActorSex.Male, false, null, null, false);
        }
        return this.data.motto;
    }

    // Token: 0x06001133 RID: 4403 RVA: 0x000C7E9C File Offset: 0x000C609C
    public int countWarriors()
    {
        return data.cached_warriors;
    }

    // Token: 0x06001133 RID: 4403 RVA: 0x000C7E9C File Offset: 0x000C609C
    public int countWarriorsMax()
    {
        return data.cached_warriors_max;
    }
    public void calculateDoesHaveTitle ()
    {
        foreach(KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            var title_cities = title.city_list;
        }
    }
    // Token: 0x06001134 RID: 4404 RVA: 0x000C7ED5 File Offset: 0x000C60D5
    public static bool isSame(Alliance pAlliance1, Alliance pAlliance2)
    {
        return pAlliance1 != null && pAlliance2 != null && pAlliance1 == pAlliance2;
    }

    // Token: 0x06001135 RID: 4405 RVA: 0x000C7EE4 File Offset: 0x000C60E4
    public bool hasWarsWith(Kingdom pKingdom)
    {
        List<Kingdom> tKingdoms = this.kingdoms_list;
        for (int i = 0; i < tKingdoms.Count; i++)
        {
            Kingdom tAllianceKingdom = tKingdoms[i];
            if (pKingdom.isInWarWith(tAllianceKingdom))
            {
                return true;
            }
        }
        return false;
    }

    // Token: 0x06001136 RID: 4406 RVA: 0x000C7F1D File Offset: 0x000C611D
    public bool hasSupremeKingdom()
    {
        return DiplomacyManager.kingdom_supreme != null && this.hasKingdom(DiplomacyManager.kingdom_supreme);
    }

    // Token: 0x06001137 RID: 4407 RVA: 0x000C7F33 File Offset: 0x000C6133
    public bool hasKingdom(Kingdom pKingdom)
    {
        return EmpireMembershipService.BelongsTo(this, pKingdom) && this.kingdoms_hashset.Contains(pKingdom);
    }

    // Token: 0x06001138 RID: 4408 RVA: 0x000C7F44 File Offset: 0x000C6144
    public bool hasSharedBordersWithKingdom(Kingdom pKingdom)
    {
        List<Kingdom> tKingdoms = this.kingdoms_list;
        for (int i = 0; i < tKingdoms.Count; i++)
        {
            Kingdom tKingdom = tKingdoms[i];
            if (DiplomacyHelpers.areKingdomsClose(pKingdom, tKingdom))
            {
                return true;
            }
        }
        return false;
    }

    // Token: 0x06001139 RID: 4409 RVA: 0x000C7F7D File Offset: 0x000C617D
    public bool hasWars()
    {
        return World.world.wars.hasWars(this.CoreKingdom);
    }

    // Token: 0x0600113A RID: 4410 RVA: 0x000C7F8F File Offset: 0x000C618F
    public IEnumerable<War> getWars(bool pRandom = false)
    {
        return World.world.wars.getWars(this.CoreKingdom, pRandom);
    }

    // Token: 0x0600113B RID: 4411 RVA: 0x000C7FA4 File Offset: 0x000C61A4
    public void mergeWars()
    {
        if (!this.hasWars())
        {
            return;
        }
        using (ListPool<War> tWars = new ListPool<War>(this.getWars(false)))
        {
            for (int i = 0; i < tWars.Count(); i++)
            {
                War tWar = tWars.ElementAt(i);
                if (!tWar.hasEnded())
                {
                    for (int j = i + 1; j < tWars.Count(); j++)
                    {
                        War tWar2 = tWars.ElementAt(j);
                        if (!tWar2.hasEnded() && tWar.isSameAs(tWar2))
                        {
                            if (tWar.data.created_time < tWar2.data.created_time)
                            {
                                World.world.wars.endWar(tWar2, WarWinner.Merged);
                            }
                            else
                            {
                                World.world.wars.endWar(tWar, WarWinner.Merged);
                            }
                            this.mergeWars();
                            return;
                        }
                    }
                }
            }
        }
    }

    public Vector3 GetEmpireCenter()
    {
        if (!this._units_dirty)
            return this._lastEmpireCenter;

        if (this.countZones()<=0)
        {
            this._empireCenter = Globals.POINT_IN_VOID_2;
            return this._empireCenter;
        }
        float num = 0f;
        float num2 = 0f;
        float num3 = float.MaxValue;
        TileZone tileZone = null;
        var zones = this.allZones();
        foreach (var tileZone2 in zones)
        {
            num += tileZone2.centerTile.posV3.x;
            num2 += tileZone2.centerTile.posV3.y;
        }
        this._empireCenter.x = num / (float)zones.Count;
        this._empireCenter.y = num2 / (float)zones.Count;
        for (int j = 0; j < zones.Count; j++)
        {
            TileZone tileZone3 = zones[j];
            float num4 = Toolbox.SquaredDist((float)tileZone3.centerTile.x, (float)tileZone3.centerTile.y, this._empireCenter.x, this._empireCenter.y);
            if (num4 < num3)
            {
                tileZone = tileZone3;
                num3 = num4;
            }
        }
        this._empireCenter.x = tileZone.centerTile.posV3.x;
        this._empireCenter.y = tileZone.centerTile.posV3.y + 2f;
        this._lastEmpireCenter = this._empireCenter;
        this._units_dirty = false;
        return this._lastEmpireCenter;
    }
    
    
    public override IEnumerable<Actor> getUnits()
    {
        return EmpirePopulation.Enumerate(kingdoms_list);
    }


    private List<KingdomTitle> GetLegalPeerageTitles()
    {
        EmpireCore core = EmpireCoreManager.Get(this);
        if (core == null) return new List<KingdomTitle>();
        return EmpireCoreManager.GetTitles(core)
            .Where(title => title != null && !title.isRekt() &&
                !string.Equals(title.data.name, GetEmpireName(), StringComparison.Ordinal))
            .OrderBy(title => title.data.name)
            .ToList();
    }

    public bool CanReclaimTitlesFrom(Kingdom sourceKingdom)
    {
        // 春秋战国王室衰微，收不回诸侯的法理(见 ZhouEraSystem.RoyalReclaimBlocked)
        if (ZhouEraSystem.RoyalReclaimBlocked(this)) return false;
        if (sourceKingdom == null || sourceKingdom.isRekt() || sourceKingdom.GetEmpire() != this ||
            sourceKingdom == CoreKingdom) return false;
        // 头衔按人(见 TitleHolders)：诸侯、皇帝没有实体也收得回
        PersonView lord = sourceKingdom.RulerPerson();
        PersonView emperor = EmperorPerson;
        return lord.Exists && lord.Alive && emperor.Exists && emperor.Alive && !TitleHolders.Same(lord, emperor) &&
               TitleHolders.HasAny(lord) &&
               TitleHolders.Defiance(lord) >= 90 && sourceKingdom.HasMainCrime() &&
               CoreKingdom?.HasLaw(sourceKingdom.GetMainCrime()) == true;
    }

    public int ReclaimTitles(Kingdom sourceKingdom, IEnumerable<KingdomTitle> titles)
    {
        if (sourceKingdom == null || sourceKingdom.isRekt() || sourceKingdom.GetEmpire() != this ||
            sourceKingdom == CoreKingdom) return 0;
        if (!CanReclaimTitlesFrom(sourceKingdom)) return 0;
        PersonView formerLord = sourceKingdom.RulerPerson();
        PersonView emperor = EmperorPerson;
        List<KingdomTitle> reclaimedTitles = (titles ?? Enumerable.Empty<KingdomTitle>())
            .Where(title => title != null && !title.isRekt() && title.data != null &&
                TitleHolders.Owns(formerLord, title))
            .Distinct()
            .ToList();
        if (reclaimedTitles.Count == 0) return 0;

        Actor formerHolder = formerLord.Body;
        long storedMainTitleId = sourceKingdom.GetOrCreate().MainTitle;
        if (reclaimedTitles.Any(title => title.id == storedMainTitleId))
        {
            sourceKingdom.RemoveMainTitle();
        }

        foreach (KingdomTitle title in reclaimedTitles)
        {
            title.EndJurisdiction(sourceKingdom, KingdomTitle.JurisdictionHolder);
            if (title.main_kingdom == sourceKingdom) title.main_kingdom = null;
            formerHolder?.GetOwnedTitle()?.Remove(title.id);
            sourceKingdom.UnregisterRealmTitle(title);
            title.owner = null;

            foreach (Actor virtualHolder in getUnits().Where(actor => actor != null && !actor.isRekt() &&
                         actor.HasVirtualEnfeoff(this) &&
                         actor.GetOrCreate().virtual_enfeoff_title_id == title.id).ToList())
            {
                var holderData = virtualHolder.GetOrCreate();
                holderData.virtual_enfeoff = false;
                holderData.virtual_enfeoff_empire_id = -1L;
                holderData.virtual_enfeoff_title_id = -1L;
                holderData.virtual_enfeoff_peerage_key = "";
            }

            data.legal_peerage_holders?.Remove(title.id);
            data.legal_peerage_holder_identities?.Remove(title.id);
            data.legal_peerage_types?.Remove(title.id);
            data.legal_peerage_kingdoms?.Remove(title.id);
            TitleHolders.Grant(emperor, title);
        }

        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(sourceKingdom);
        sourceKingdom.RemoveMainCrime();
        return reclaimedTitles.Count;
    }

    public KingdomTitle GetTributaryPetitionTitle(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt() || !kingdom.HasRulerPerson() || !kingdom.hasCapital()) return null;
        bool isTributary = kingdom.GetTakenAllianceEmpire() == this;
        KingdomOpinion opinion = World.world?.diplomacy?.getOpinion(CoreKingdom, kingdom);
        if (!TributaryTitlePetitionRules.CanPetition(isTributary, kingdom.HasMainTitle(),
                opinion?.total ?? int.MinValue, kingdom.RulerPerson().Renown)) return null;

        EmpireCore core = EmpireCoreManager.Get(this);
        if (core == null) return null;
        KingdomTitle capitalTitle = kingdom.capital.GetTitle();
        KingdomTitle bestTitle = null;
        int bestControlledCount = -1;
        foreach (KingdomTitle title in EmpireCoreManager.GetTitles(core))
        {
            if (title == null || title.isRekt() || title.data == null || title.title_capital == null ||
                title.title_capital.isRekt() || title.title_capital.kingdom != kingdom) continue;
            if (title.main_kingdom != null && title.main_kingdom != kingdom) continue;
            Kingdom landedHolder = GetLandedLegalTitleKingdom(title);
            if (landedHolder != null && landedHolder != kingdom) continue;
            // 别国之君名下的不求(主人按人认，见 TitleHolders)
            PersonView titleOwner = TitleHolders.Owner(title);
            if (titleOwner.Exists && !TitleHolders.Same(titleOwner, EmperorPerson) &&
                !TitleHolders.Same(titleOwner, kingdom.RulerPerson()) && KingdomRulers.IsRuler(titleOwner))
                continue;

            List<City> titleCities = title.city_list
                .Where(city => city != null && !city.isRekt())
                .ToList();
            int controlledCount = titleCities.Count(city => city.kingdom == kingdom);
            if (!TributaryTitlePetitionRules.ControlsRequiredTerritory(true, controlledCount,
                    titleCities.Count, title.data.title_controlled_rate)) continue;

            bool preferCurrentCapital = title == capitalTitle && bestTitle != capitalTitle;
            if (bestTitle == null || preferCurrentCapital ||
                bestTitle != capitalTitle && controlledCount > bestControlledCount)
            {
                bestTitle = title;
                bestControlledCount = controlledCount;
            }
        }
        return bestTitle;
    }

    public bool GrantTributaryPetitionTitle(Kingdom kingdom, KingdomTitle requestedTitle)
    {
        if (requestedTitle == null || GetTributaryPetitionTitle(kingdom) != requestedTitle) return false;
        // 头衔按人(见 TitleHolders)：求封的国君没有实体也封得下去
        PersonView ruler = kingdom.RulerPerson();
        if (!ruler.Exists) return false;
        foreach (Actor holder in getUnits().Where(actor => actor != null && !actor.isRekt() &&
                     actor.HasVirtualEnfeoff(this) &&
                     actor.GetOrCreate().virtual_enfeoff_title_id == requestedTitle.id).ToList())
        {
            var holderData = holder.GetOrCreate();
            holderData.virtual_enfeoff = false;
            holderData.virtual_enfeoff_empire_id = -1L;
            holderData.virtual_enfeoff_title_id = -1L;
            holderData.virtual_enfeoff_peerage_key = "";
            if (!holder.IsRulerPerson() && (holder.GetOwnedTitle()?.Count ?? 0) == 0)
                holder.SetPeeragesLevel(PeeragesLevel.peerages_6);
        }

        data.legal_peerage_holders?.Remove(requestedTitle.id);
        data.legal_peerage_holder_identities?.Remove(requestedTitle.id);
        data.legal_peerage_types?.Remove(requestedTitle.id);
        data.legal_peerage_kingdoms?.Remove(requestedTitle.id);
        TitleHolders.Grant(ruler, requestedTitle);
        if (!kingdom.ReconcileMainTitle(new[] { requestedTitle }) && kingdom.GetMainTitle() != requestedTitle)
            return false;
        SynchronizeLandedLegalTitle(requestedTitle, kingdom);
        if (GetLandedLegalTitleKingdom(requestedTitle) != kingdom) return false;

        ruler.AddRenown(-TributaryTitlePetitionRules.PetitionInfluenceCost);
        TranslateHelper.LogTributaryTitleGranted(kingdom, this, requestedTitle);
        return true;
    }

    public Kingdom GetLandedLegalTitleKingdom(KingdomTitle title)
    {
        if (title == null || title.isRekt()) return null;
        Kingdom landedKingdom = null;
        if (data.legal_peerage_kingdoms?.TryGetValue(title.id, out long kingdomId) == true)
        {
            Kingdom savedKingdom = World.world.kingdoms.get(kingdomId);
            bool ownsTerritory = savedKingdom?.cities != null &&
                (title.city_list_hash.Any(savedKingdom.cities.Contains) ||
                 title.city_list.Any(savedKingdom.cities.Contains));
            // 主人按人认(国君没有实体也算，见 TitleHolders)
            bool heldBySaved = savedKingdom != null && TitleHolders.HeldByRuler(savedKingdom, title);
            bool hasBinding = title.main_kingdom == savedKingdom || heldBySaved ||
                              (!KingdomRulers.IsRuler(TitleHolders.Owner(title)) &&
                               ownsTerritory);
            bool delegatedOnly = savedKingdom?.GetAdministrativeTitle() == title &&
                                 title.main_kingdom != savedKingdom && !heldBySaved;
            if (savedKingdom != null && !savedKingdom.isRekt() && savedKingdom != CoreKingdom &&
                IsLandedLegalTitleRealm(savedKingdom) && hasBinding && !delegatedOnly)
                landedKingdom = savedKingdom;
        }
        landedKingdom ??= title.main_kingdom;
        if (landedKingdom == null || landedKingdom.isRekt() || landedKingdom == CoreKingdom ||
            !IsLandedLegalTitleRealm(landedKingdom))
        {
            Kingdom ownerKingdom = KingdomRulers.RealmOf(TitleHolders.Owner(title));
            bool ownsTerritory = ownerKingdom?.cities != null &&
                (title.city_list_hash.Any(ownerKingdom.cities.Contains) ||
                 title.city_list.Any(ownerKingdom.cities.Contains));
            landedKingdom = ownerKingdom != null && ownerKingdom != CoreKingdom &&
                            IsLandedLegalTitleRealm(ownerKingdom) && ownsTerritory
                ? ownerKingdom
                : null;
        }
        return landedKingdom;
    }

    private Actor GetLivingVirtualLegalPeerageHolder(long titleId)
    {
        Actor holder = getUnits().FirstOrDefault(actor => actor != null && !actor.isRekt() &&
            actor.HasVirtualEnfeoff(this) && actor.GetOrCreate().virtual_enfeoff_title_id == titleId);
        if (holder != null) return holder;
        if (data.legal_peerage_holders?.TryGetValue(titleId, out long holderId) != true) return null;
        holder = World.world.units.get(holderId);
        return holder != null && !holder.isRekt() && holder.HasVirtualEnfeoff(this) &&
            holder.GetOrCreate().virtual_enfeoff_title_id == titleId ? holder : null;
    }

    public Actor GetLegalPeerageHolder(KingdomTitle title)
    {
        Kingdom landedKingdom = GetLandedLegalTitleKingdom(title);
        // 封国国君没有实体的(见 KingdomRulers)这里为空：要人用 GetLandedLegalTitleKingdom(title)?.RulerPerson()
        return landedKingdom != null
            ? landedKingdom.RulerBody()
            : GetLivingVirtualLegalPeerageHolder(title?.id ?? -1L);
    }

    public bool SynchronizeLandedLegalTitles(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt() || kingdom == CoreKingdom || !kingdom.HasRulerPerson()) return false;
        bool isMember = kingdom.GetEmpire() == this;
        bool isTributary = kingdom.GetTakenAllianceEmpire() == this;
        if (!isTributary && (!isMember || CoreKingdom?.GetRegime()?.type != RegimeType.LvLing)) return false;
        bool changed = false;
        foreach (KingdomTitle title in GetLegalPeerageTitles())
        {
            Kingdom landedKingdom = GetLandedLegalTitleKingdom(title);
            if (landedKingdom != kingdom) continue;
            changed |= SynchronizeLandedLegalTitle(title, kingdom);
        }
        return changed;
    }

    private bool IsLandedLegalTitleRealm(Kingdom kingdom)
    {
        return kingdom != null && (kingdom.GetEmpire() == this || kingdom.GetTakenAllianceEmpire() == this);
    }

    private bool SynchronizeLandedLegalTitle(KingdomTitle title, Kingdom kingdom)
    {
        // 封国国君按人认(没有实体的纯数据国君也同步：头衔、爵位、名册都按人记，见 KingdomRulers / TitleHolders)
        PersonView lord = kingdom == null ? default : kingdom.RulerPerson();
        if (title == null || !lord.Exists || !lord.Alive) return false;
        Actor ruler = lord.Body;
        long rulerId = lord.Id;
        bool changed = false;

        foreach (Actor duplicate in getUnits().Where(actor => actor != null && actor.id != rulerId &&
                     !actor.isRekt() && actor.HasVirtualEnfeoff(this) &&
                     actor.GetOrCreate().virtual_enfeoff_title_id == title.id).ToList())
        {
            var duplicateData = duplicate.GetOrCreate();
            duplicateData.virtual_enfeoff = false;
            duplicateData.virtual_enfeoff_empire_id = -1L;
            duplicateData.virtual_enfeoff_title_id = -1L;
            duplicateData.virtual_enfeoff_peerage_key = "";
            if (!duplicate.IsRulerPerson() && (duplicate.GetOwnedTitle()?.Count ?? 0) == 0)
                duplicate.SetPeeragesLevel(PeeragesLevel.peerages_6);
            changed = true;
        }

        if (ruler != null)
        {
            Actor previousOwner = title.owner;
            if (previousOwner != null && previousOwner.id != ruler.id)
            {
                previousOwner.GetOwnedTitle()?.Remove(title.id);
                changed = true;
            }
            if (!(ruler.GetOwnedTitle()?.Contains(title.id) ?? false))
            {
                ruler.AddOwnedTitle(title);
                changed = true;
            }
            if (title.owner != ruler) title.owner = ruler;
        }
        else if (!TitleHolders.Owns(lord, title))
        {
            TitleHolders.Grant(lord, title);
            changed = true;
        }

        // 派官治理的省、道：法理归在这一国名下，长官是流官，不因此得爵
        if (kingdom.GetEmpire() == this && kingdom.IsOfficialSeat()) return RevokeOfficialPeerage(title, kingdom) || changed;

        var rulerData = ruler != null ? ruler.GetOrCreate() : PersonExtras.Get(rulerId);
        if (rulerData != null && rulerData.virtual_enfeoff && rulerData.virtual_enfeoff_empire_id == data.id &&
            rulerData.virtual_enfeoff_title_id == title.id)
        {
            rulerData.virtual_enfeoff = false;
            rulerData.virtual_enfeoff_empire_id = -1L;
            rulerData.virtual_enfeoff_title_id = -1L;
            rulerData.virtual_enfeoff_peerage_key = "";
            changed = true;
        }

        SpecificClan lordClan = ruler != null ? ruler.GetSpecificClan() : lord.Identity?._specificClan;
        bool isImperialClan = lordClan != null && SpecificClanManager.SameLineage(lordClan, EmpireSpecificClan);
        bool isPetitionedTributaryTitle = kingdom.GetTakenAllianceEmpire() == this;
        // 直接封的照封的那一等(见 DirectPeerage)
        PeeragesLevel decreed = EmpireCraft.Scripts.GeneralSystems.Succession.HeldPeerages.DecreedLevel(lord.Identity);
        bool receivesKingPeerage = decreed != PeeragesLevel.peerages_6 ? decreed >= PeeragesLevel.peerages_2 : isImperialClan || isPetitionedTributaryTitle;
        string peerageKey = DeJureTitleBindingRules.GetLandedPeerageKey(receivesKingPeerage);
        PeeragesLevel peerageLevel = receivesKingPeerage
            ? PeeragesLevel.peerages_2
            : PeeragesLevel.peerages_3;
        if (lord.GetPeeragesLevel() != peerageLevel)
        {
            if (ruler != null) ruler.SetPeeragesLevel(peerageLevel);
            else if (rulerId > 0) PersonExtras.GetOrCreate(rulerId).peeragesLevel = peerageLevel;
            changed = true;
        }

        data.legal_peerage_holders ??= new Dictionary<long, long>();
        data.legal_peerage_holder_identities ??= new Dictionary<long, long>();
        data.legal_peerage_types ??= new Dictionary<long, string>();
        data.legal_peerage_kingdoms ??= new Dictionary<long, long>();
        long identityId = lord.Identity?.id ?? -1L;
        if (!data.legal_peerage_holders.TryGetValue(title.id, out long holderId) || holderId != rulerId ||
            !data.legal_peerage_holder_identities.TryGetValue(title.id, out long savedIdentityId) ||
            savedIdentityId != identityId || !data.legal_peerage_types.TryGetValue(title.id, out string savedType) ||
            savedType != peerageKey)
        {
            data.legal_peerage_holders[title.id] = rulerId;
            data.legal_peerage_holder_identities[title.id] = identityId;
            data.legal_peerage_types[title.id] = peerageKey;
            changed = true;
        }
        if (!data.legal_peerage_kingdoms.TryGetValue(title.id, out long savedKingdomId) ||
            savedKingdomId != kingdom.id)
        {
            data.legal_peerage_kingdoms[title.id] = kingdom.id;
            changed = true;
        }

        if (data.powerful_minister_title_id == title.id && rulerId != data.powerful_minister_id)
        {
            data.powerful_minister_title_id = -1L;
            data.powerful_minister_stage = PowerfulMinisterStageDominant;
            data.powerful_minister_stage_timestamp = World.world.getCurWorldTime();
        }
        return changed;
    }

    // 流官名下的法理不立封君。以前长官也照封君授了国公(旧档)：名册上记着的那位(已离任的也算)收回，
    // 另有世爵、食邑的退回那一等，权臣受封的公不动；名册随后销去，所以每人只收一次
    private bool RevokeOfficialPeerage(KingdomTitle title, Kingdom kingdom)
    {
        string type = null;
        long identityId = -1L, seatId = -1L;
        data.legal_peerage_types?.TryGetValue(title.id, out type);
        data.legal_peerage_holder_identities?.TryGetValue(title.id, out identityId);
        data.legal_peerage_kingdoms?.TryGetValue(title.id, out seatId);
        PersonalClanIdentity identity = identityId > 0 ? SpecificClanManager.getPerson(identityId) : null;
        // 记在这一省名下才是任上得来的；权臣受封的公另记着封地
        if (identity is { is_alive: true } && seatId == kingdom.id && type == DeJureTitleBindingRules.GetLandedPeerageKey(false) &&
            PersonExtras.Get(PersonView.Of(identity).Id)?.virtual_enfeoff != true)
        {
            PeeragesLevel own = HeldPeerages.LevelOf(identity);
            if (own < PeeragesLevel.peerages_3)
            {
                GentrySystem.SetLevel(identity, own, level => level == PeeragesLevel.peerages_3);
                if (own == PeeragesLevel.peerages_6 && identity.ambition == AmbitionSystem.Peerage) identity.ambition_done = false;
            }
        }
        bool changed = data.legal_peerage_holders?.Remove(title.id) == true;
        changed |= data.legal_peerage_holder_identities?.Remove(title.id) == true;
        changed |= data.legal_peerage_types?.Remove(title.id) == true;
        data.legal_peerage_kingdoms ??= new Dictionary<long, long>();
        if (!data.legal_peerage_kingdoms.TryGetValue(title.id, out long saved) || saved != kingdom.id)
        {
            data.legal_peerage_kingdoms[title.id] = kingdom.id;
            changed = true;
        }
        return changed;
    }

    private Actor GetLivingLegalPeerageHolder(long titleId)
    {
        Actor holder = getUnits().FirstOrDefault(actor => actor != null && !actor.isRekt() &&
            actor.HasVirtualEnfeoff(this) && actor.GetOrCreate().virtual_enfeoff_title_id == titleId);
        if (holder != null) return holder;
        if (data.legal_peerage_holders?.TryGetValue(titleId, out long holderId) != true) return null;
        holder = World.world.units.get(holderId);
        return holder != null && !holder.isRekt() && holder.HasVirtualEnfeoff(this) &&
            holder.GetOrCreate().virtual_enfeoff_title_id == titleId ? holder : null;
    }

    // 权臣(地图上的实体)：只读、不落成(2026-12-01 第 5 期)——以前一读就落成，界面、朝议、谋划一问，转成了虚拟族人的权臣
    // 就落成留在地图上。转成了虚拟族人的这里为空，月结要他本人接着专权、执政时才落成(见 UpdatePowerfulMinister、Update 里的幕府苏丹)
    public Actor GetPowerfulMinister()
    {
        Actor actor = ResolvePowerfulMinister();
        return actor != null && actor.kingdom?.GetEmpire() == this ? actor : null;
    }

    // 按族谱找回权臣(见 PersonRef)：以前只按单位编号找，权臣被并回人口、落成换了编号就当没了，专权进度无声中断。
    // realize 为真时转成了虚拟族人的落成(只给月结用)
    private Actor ResolvePowerfulMinister(bool realize = false)
    {
        if (data == null || data.powerful_minister_id <= 0 || World.world == null) return null;
        long actorId = data.powerful_minister_id, identityId = data.powerful_minister_identity_id;
        Actor actor = PersonRef.Resolve(ref actorId, ref identityId, realize);
        data.powerful_minister_id = actorId;
        data.powerful_minister_identity_id = identityId;
        return actor;
    }

    // 幕府将军、苏丹执政(见 MilitaryRegency)：在任的将军、苏丹就是在执政——记着的人转成了虚拟族人、族谱记的城还在帝国里的，
    // 先落成(读权臣不落成，见 GetPowerfulMinister)，不然 MilitaryRegency 当他下台另择一家；落成了却被换下(另择一家)的当场并回人口。
    // refresh：立即检查一次(开幕、再开幕府，见 BakufuSystem、ShogunateDramaSystem)
    public void TendMilitaryRegency(bool refresh = false)
    {
        Actor revived = null;
        if (MilitaryRegency.Active(this) && data.powerful_minister_id > 0)
        {
            PersonalClanIdentity regent = PersonRef.Person(data.powerful_minister_id, data.powerful_minister_identity_id);
            if (KinRoster.Virtual(regent) && PersonView.Of(regent).Kingdom?.GetEmpire() == this)
                revived = ResolvePowerfulMinister(realize: true);
        }
        if (refresh) MilitaryRegency.Refresh(this);
        else MilitaryRegency.Maintain(this);
        if (revived != null && data.powerful_minister_id != revived.id) VirtualGenealogySystem.Unrealize(revived);
    }

    // 权臣的人物视图(界面、终端显示用，不落成)：地图上的读实体；转成了虚拟族人的读族谱与人物表(月结前也照样显示名字、头像)。
    // 同 GetPowerfulMinister 只认帝国里的人(虚拟族人看族谱记的城归谁)，不在世、没有权臣为空
    public PersonView GetPowerfulMinisterPerson()
    {
        Actor body = GetPowerfulMinister();
        if (body != null) return PersonView.Of(body);
        if (data == null || data.powerful_minister_id <= 0 || World.world == null) return default;
        PersonalClanIdentity person = PersonRef.Person(data.powerful_minister_id, data.powerful_minister_identity_id);
        if (!KinRoster.Virtual(person)) return default;
        PersonView view = PersonView.Of(person);
        // 归哪朝按官职所属认(中枢官看所在朝廷)，不在任的(太后、外戚)看族谱记的城(见 FactionPeople.EmpireOf)
        return FactionPeople.EmpireOf(view) == this ? view : default;
    }

    public bool IsCurrentPowerfulMinister(Actor actor)
    {
        return actor != null && GetPowerfulMinister()?.id == actor.id;
    }

    // 真要权臣本人办事(挂帅出征、据京称帝)：转成了虚拟族人的这时落成，权臣记新编号(见 ResolvePowerfulMinister)；
    // 只读、判身份用 GetPowerfulMinisterPerson / CourtSystem.MinisterPerson
    public Actor TakePowerfulMinister()
    {
        bool wasVirtual = data != null && data.powerful_minister_id > 0 &&
                          KinRoster.Virtual(PersonRef.Person(data.powerful_minister_id, data.powerful_minister_identity_id));
        Actor actor = ResolvePowerfulMinister(realize: true);
        if (wasVirtual) SeatMinisterAtCourt(actor);
        if (actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.kingdom?.GetEmpire() == this) return actor;
        // 为这件事刚落成、却不算本帝国的人(迁不进京城)：当场并回人口(派系名单跟回去)，不白留一个实体
        if (wasVirtual && actor?.data != null && !actor.isRekt() && actor.isAlive()) PartyPeople.Release(actor, true);
        return null;
    }

    // 为办事刚落成的权臣落在籍贯城(见 VirtualGenealogySystem.Realize)，人不在京城就不算中枢大臣、挂不了帅：迁到核心国都城。
    // 君主、城主不动(他们本来就是实体，不会是为这件事落成的)
    public void SeatMinisterAtCourt(Actor actor)
    {
        Kingdom core = CoreKingdom;
        City capital = core?.capital;
        if (actor?.data == null || actor.isRekt() || !actor.isAlive() || actor.IsRulerPerson() || CityLeaders.CityOf(actor) != null ||
            capital?.data == null || capital.isRekt()) return;
        if (actor.city != capital) actor.joinCity(capital);
        if (actor.kingdom != core) actor.setKingdom(core);
    }

    public string GetPowerfulMinisterStatusText()
    {
        if (HegemonCourt.MinisterText(this) is string hegemon) return hegemon;
        // 按人物视图读(没有实体的权臣也显示进度)；封王封公的爵名要实体，虚拟族人只显示进度
        PersonView ministerPerson = GetPowerfulMinisterPerson();
        if (!ministerPerson.Alive) return "";
        Actor minister = ministerPerson.Body;
        string statusKey = data.powerful_minister_is_empress_dowager
            ? "powerful_minister_status_dowager"
            : data.powerful_minister_is_regent ? "powerful_minister_status_regent" : "powerful_minister_status_progress";
        string progress = string.Format(LM.Get(statusKey),
            data.powerful_minister_progress);
        return data.powerful_minister_stage switch
        {
            PowerfulMinisterStageKing or PowerfulMinisterStageDuke when minister != null => minister.GetPeerageDisplayName() + "\n" + progress,
            PowerfulMinisterStageDominant when data.is_been_controlled => LM.Get("powerful_minister_status_dominant") + "\n" + progress,
            _ => progress
        };
    }

    // 中枢大臣：在核心国中央任官、成年、不是君主、不是皇族。按人认(2026-12-01 第 7 期)：纯净地图下有没有实体同一口径——
    // 归属按官职认(中枢官职挂在核心国就是本朝中枢，见 FactionPeople.EmpireOf)，不看人住在哪(落成的人落在籍贯城，以前就此不算中枢、
    // 权臣锁定了却起不了图谋)；有小人的模式照旧还要人在核心国
    private bool IsCentralMinister(Actor actor) => IsCentralMinister(PersonView.Of(actor));

    private bool IsCentralMinister(PersonView person)
    {
        if (!person.Alive || person.IsKing || !person.Adult) return false;
        if (!PureMapMode.Enabled && (person.Body == null || person.Body.kingdom != CoreKingdom)) return false;
        if (SpecificClanManager.SameLineage(FactionPeople.ClanOf(person), EmpireSpecificClan)) return false;
        OfficeObject office = person.GetOffice();
        return office != null && !office.is_local && office.meta_object == CoreKingdom;
    }

    private bool HasCentralMinisterSupport(Actor actor, Regime currentRegime) =>
        HasCentralMinisterSupport(PersonView.Of(actor), currentRegime);

    private bool HasCentralMinisterSupport(PersonView person, Regime currentRegime)
    {
        FixedFaction dominant = currentRegime?.GetDominateFaction();
        return dominant != null && dominant.TotalPower > 0 && person.Alive && CourtSystem.FactionOf(this, person) == dominant;
    }

    // 太后与皇帝生母按人物视图认，不落成(2026-12-01)：以前转成了虚拟族人的一问就落成(每月挑权臣、每回议立、
    // 外戚撑腰、界面上看定策者都会问)，之后作太后、生母一直留在地图上。现在名字、名望、娘家、在不在世都按人物视图读，
    // 只有真要她本人出面(临朝称制做权臣)时才落成，见 PresentDowager
    private PersonView EmperorMotherPerson()
    {
        PersonView emperor = EmperorPerson;
        if (!emperor.Exists) return default;
        Actor mother = emperor.Body?.getParents()?.Where(parent => parent != null && !parent.isRekt() &&
            parent.isSexFemale()).OrderByDescending(parent => parent.renown).FirstOrDefault();
        PersonView view = PersonView.Of(mother);
        if (mother == null)
        {
            PersonalClanIdentity identity = emperor.Identity;
            view = identity?.mother > 0 ? PersonHere(SpecificClanManager.getPerson(identity.mother)) : default;
        }
        return view.Alive && view.Adult && view.Sex == ActorSex.Female && view.Kingdom?.GetEmpire() == this ? view : default;
    }

    // 族谱里在世的人：地图上的照实体；在本帝国的虚拟族人按族谱认(在别处的不算)
    private PersonView PersonHere(PersonalClanIdentity person) =>
        KinRoster.OnMap(person) ? PersonView.Of(person._actor)
            : KinRoster.Virtual(person) && KinRoster.KingdomOf(person)?.GetEmpire() == this ? PersonView.Of(person) : default;

    private PersonView PreviousEmperorWifePerson()
    {
        EmpireCraftHistory previousReign = data.history?.LastOrDefault(history => history != null && history.id > 0);
        if (previousReign == null) return default;
        // 先帝按族谱身份认(见 ReignPerson)
        PersonalClanIdentity previousIdentity = ReignPerson(previousReign);
        Actor previousEmperor = PersonView.Of(previousIdentity).Body ?? World.world.units.get(previousReign.id);
        previousIdentity ??= previousEmperor?.GetPersonalIdentity();
        PersonView wife = previousIdentity?.hasLover() == true
            ? PersonHere(SpecificClanManager.getPerson(previousIdentity.lover.identity))
            : default;
        if (!wife.Alive) wife = PersonView.Of(previousEmperor?.lover);
        return ValidRegency(wife) && wife.Sex == ActorSex.Female ? wife : default;
    }

    // 太后能不能辅政(同 IsValidRegencyCandidate；没有实体的按人物视图：成年、在本帝国)
    private bool ValidRegency(PersonView person) =>
        person.Body != null ? IsValidRegencyCandidate(person.Body)
            : person.Alive && person.Adult && FactionPeople.EmpireOf(person) == this;

    // 议立新君的定策者：皇位空缺时先帝的皇后即太后(见 SuccessionCouncilSystem)；不落成
    public PersonView EmpressDowagerForCouncil() => PreviousEmperorWifePerson();

    private PersonView PreferredEmpressDowager(out bool isFormerEmpress)
    {
        PersonView formerEmpress = PreviousEmperorWifePerson();
        if (formerEmpress.Alive)
        {
            isFormerEmpress = true;
            return formerEmpress;
        }
        isFormerEmpress = false;
        return EmperorMotherPerson();
    }

    // 太后本人出面(临朝称制做权臣)：地图上的直接用；没有实体的这时落成，落成后复核不过的当场并回人口
    // (之后作权臣、先君遗孀留在地图上，见 PersonRef.Keeps)
    private Actor PresentDowager(PersonView dowager)
    {
        if (dowager.Body != null) return dowager.Body;
        if (!dowager.Virtual || dowager.Identity == null) return null;
        return KinRoster.RealizeFirst(new[] { dowager.Identity },
            actor => IsValidRegencyCandidate(actor) && actor.isSexFemale(), 1);
    }

    private bool IsEmpressDowager(Actor actor)
    {
        return actor != null && data.powerful_minister_is_empress_dowager &&
               data.powerful_minister_id == actor.id;
    }

    private bool IsEmpressDowager(PersonView person) =>
        person.Alive && data.powerful_minister_is_empress_dowager && data.powerful_minister_id == person.Id;

    private bool IsValidRegencyCandidate(Actor actor)
    {
        return actor != null && !actor.isRekt() && actor.isAdult() && !IsEmperorBody(actor) &&
               actor.kingdom?.GetEmpire() == this;
    }

    // 记着的权臣是不是这个人：有实体的同 IsCurrentPowerfulMinister(Actor)；纯净地图下没有实体的看权臣的人物视图
    private bool IsCurrentPowerfulMinister(PersonView person)
    {
        if (!person.Alive || person.Id <= 0) return false;
        if (person.Body != null) return IsCurrentPowerfulMinister(person.Body);
        return PureMapMode.Enabled && GetPowerfulMinisterPerson().Id == person.Id;
    }

    private bool HasPowerfulMinisterSupport(Actor actor, Regime currentRegime) =>
        HasPowerfulMinisterSupport(PersonView.Of(actor), currentRegime);

    private bool HasPowerfulMinisterSupport(PersonView person, Regime currentRegime)
    {
        return IsEmpressDowager(person) ||
               (data.powerful_minister_is_consort_kin && IsCurrentPowerfulMinister(person) && ConsortKinSystem.Backed(this)) ||
               (data.powerful_minister_is_regent && RulerQualitySystem.IsMinor(EmperorPerson) &&
                IsCurrentPowerfulMinister(person)) || HasCentralMinisterSupport(person, currentRegime);
    }

    private bool IsValidPowerfulMinister(PersonView person)
    {
        if (IsCentralMinister(person)) return true;
        // 外戚专权不必身居中枢
        if (data.powerful_minister_is_consort_kin && IsCurrentPowerfulMinister(person) && ValidRegency(person) &&
            ConsortKinSystem.Backed(this)) return true;
        return data.powerful_minister_is_regent && RulerQualitySystem.IsMinor(EmperorPerson) &&
               IsCurrentPowerfulMinister(person) && ValidRegency(person);
    }

    private bool HasStrongEmperor()
    {
        PersonView emperor = EmperorPerson;
        return emperor.Exists && !RulerQualitySystem.IsMinor(emperor) && Mandate >= 80 &&
            emperor.Stat("stewardship") >= 10 && !HasVulnerableNewEmperor();
    }

    private bool HasVulnerableNewEmperor()
    {
        PersonView emperor = EmperorPerson;
        return emperor.Exists && data.newEmperor_timestamp >= 0 &&
            PowerfulMinisterRules.IsVulnerableNewEmperor(emperor.Renown,
                Date.getMonthsSince(data.newEmperor_timestamp));
    }

    private bool IsRegencyEnding()
    {
        return data.powerful_minister_regency_end_timestamp >= 0 &&
            Date.getMonthsSince(data.powerful_minister_regency_end_timestamp) < PowerfulMinisterRules.RegencyRecoveryMonths;
    }

    private bool IsEligiblePowerBase(PersonView person, Regime currentRegime, bool requireInitialInfluence,
        out bool isRegent)
    {
        isRegent = false;
        if (!IsCentralMinister(person) || currentRegime?.type != RegimeType.LvLing) return false;
        long cabinetLeader = GetCabinetLeaderPerson().Id;
        isRegent = RulerQualitySystem.IsMinor(EmperorPerson) &&
            cabinetLeader == person.Id;
        if (isRegent) return true;
        // 派系首领按人认(FixedFaction.GetLeaderPerson：纯净地图下首领可以没有实体)
        bool isFactionLeader = (CourtSystem.FactionOf(this, person)?.GetLeaderPerson() ?? default).Id == person.Id;
        bool isShangshu = person.GetOffice()?.officeType == 4;
        if (cabinetLeader != person.Id && !isFactionLeader && !isShangshu) return false;
        return !requireInitialInfluence || person.Renown >= PowerfulMinisterRules.EntryInfluence;
    }

    // 记着的权臣(不落成)：有小人的模式只认地图上的(同以前)；纯净地图下没有实体的按族谱认
    private PersonView StoredMinister()
    {
        Actor body = ResolvePowerfulMinister();
        if (body != null || !PureMapMode.Enabled) return PersonView.Of(body);
        if (data.powerful_minister_id <= 0) return default;
        PersonalClanIdentity person = PersonRef.Person(data.powerful_minister_id, data.powerful_minister_identity_id);
        return KinRoster.Virtual(person) ? PersonView.Of(person) : default;
    }

    private static List<PersonView> DistinctPeople(IEnumerable<PersonView> people)
    {
        var seen = new HashSet<long>();
        var result = new List<PersonView>();
        foreach (PersonView person in people)
            if (person.Alive && person.Id > 0 && seen.Add(person.Id)) result.Add(person);
        return result;
    }

    // 权臣人选按人认(2026-12-01 第 7 期)：纯净地图下中枢官员(官职表任上者)、太后、外戚首领、辅政大臣都可以没有实体，
    // 挑人不落成；有小人的模式同以前(太后临朝、外戚辅政时落成)
    // 中枢大臣，首辅在前、声望高的在后(关白从这里选，见 MilitaryRegency)
    public List<PersonView> CentralMinisters()
    {
        if (data?.centerOffice == null) return new List<PersonView>();
        long leader = GetCabinetLeaderPerson().Id;
        return DistinctPeople(data.centerOffice.CoreOffices.Concat(data.centerOffice.Divisions).Distinct()
                .Select(id => OfficeManager.Offices.TryGetValue(id, out var office) ? CourtSystem.HolderOf(office) : default)
                .Where(person => IsCentralMinister(person)))
            .OrderByDescending(person => person.Id == leader).ThenByDescending(person => person.Renown).ToList();
    }

    private PersonView FindPowerfulMinisterCandidate(Regime currentRegime, out bool isRegent,
        out bool isEmpressDowager, out bool isFormerEmpress)
    {
        isRegent = false;
        isEmpressDowager = false;
        isFormerEmpress = false;
        bool pure = PureMapMode.Enabled;
        PersonView current = pure ? GetPowerfulMinisterPerson() : PersonView.Of(GetPowerfulMinister());

        // Once powerful-minister progress is above 70%, the current holder is
        // protected from replacement. Resolve the stored actor directly so
        // losing an office, faction position, or other candidacy condition does
        // not replace them. Normal selection resumes only after that actor dies
        // or is otherwise removed from the world.
        if (data.powerful_minister_progress > 70 && data.powerful_minister_id > 0)
        {
            PersonView lockedCurrent = StoredMinister();
            if (lockedCurrent.Alive)
            {
                isRegent = RulerQualitySystem.IsMinor(EmperorPerson);
                isEmpressDowager = data.powerful_minister_is_empress_dowager;
                isFormerEmpress = data.powerful_minister_is_former_empress ||
                    (isEmpressDowager && PreviousEmperorWifePerson().Id == lockedCurrent.Id);
                return lockedCurrent;
            }
        }

        long cabinetLeader = GetCabinetLeaderPerson().Id;
        bool minorEmperor = RulerQualitySystem.IsMinor(EmperorPerson);
        List<PersonView> centralCandidates = data.centerOffice == null ? new List<PersonView>() :
            DistinctPeople(data.centerOffice.CoreOffices.Concat(data.centerOffice.Divisions).Concat(data.centerOffice.Harems)
                .Distinct()
                .Select(id => OfficeManager.Offices.TryGetValue(id, out var office) ? CourtSystem.HolderOf(office) : default)
                .Where(person => IsCentralMinister(person)));
        if (minorEmperor)
        {
            // A child emperor always receives an available adult regent. Office rank and the
            // ordinary 300-influence entry gate only determine preference, never eligibility.
            // 太后按人物视图认，不落成；有小人的模式真由她临朝时才落成(见 PresentDowager)，纯净地图下临朝也不落成
            PersonView dowagerPerson = PreferredEmpressDowager(out bool dowagerIsFormerEmpress);
            long dowagerId = pure ? (dowagerPerson.Alive ? dowagerPerson.Id : -1L) : (dowagerPerson.Body?.data?.id ?? -1L);
            PersonView normalCandidate = centralCandidates.Where(person => person.Id != dowagerId)
                .OrderByDescending(person => person.Id == current.Id)
                .ThenByDescending(person => person.Id == cabinetLeader)
                .ThenByDescending(person => HasCentralMinisterSupport(person, currentRegime))
                .ThenByDescending(person => person.Renown)
                .ThenByDescending(FactionPeople.Performance)
                .FirstOrDefault();
            if (!normalCandidate.Alive) normalCandidate = RegencyFallback(current, dowagerId, outsiders: true);
            if (!normalCandidate.Alive) normalCandidate = RegencyFallback(current, dowagerId, outsiders: false);
            // 外戚：外戚首领以大将军辅政，优先于朝臣与太后本人(见 ConsortKinSystem)
            PersonView consortRegent = pure ? ConsortRegentPerson(normalCandidate)
                : PersonView.Of(ConsortKinSystem.RegentFor(this, normalCandidate.Body));
            if (consortRegent.Alive)
            {
                isRegent = true;
                return consortRegent;
            }
            if (PowerfulMinisterRules.ShouldPreferEmpressDowager(true, dowagerPerson.Alive,
                    dowagerPerson.Alive ? dowagerPerson.Renown : 0, normalCandidate.Alive,
                    normalCandidate.Alive ? normalCandidate.Renown : 0))
            {
                PersonView regentDowager = pure ? dowagerPerson : PersonView.Of(PresentDowager(dowagerPerson));
                if (regentDowager.Alive)
                {
                    isRegent = true;
                    isEmpressDowager = true;
                    isFormerEmpress = dowagerIsFormerEmpress;
                    return regentDowager;
                }
            }
            if (normalCandidate.Alive)
            {
                isRegent = true;
                return normalCandidate;
            }
            return default;
        }
        if (IsCentralMinister(current)) return current;
        // 外戚专权不必身居中枢：已在专权的照旧；皇帝庸弱昏聩、或年轻而有太后撑腰时外戚首领可以专权
        if (current.Alive && data.powerful_minister_is_consort_kin && ValidRegency(current) &&
            ConsortKinSystem.Backed(this)) return current;
        PersonView consort = pure ? ConsortDominantPerson()
            : PersonView.Of(ConsortKinSystem.DominantFor(this, PowerfulMinisterRules.EntryInfluence));
        if (consort.Alive) return consort;
        return centralCandidates.Where(person => IsEligiblePowerBase(person, currentRegime, true, out _))
            .OrderByDescending(person => person.Id == cabinetLeader)
            .ThenByDescending(person => HasCentralMinisterSupport(person, currentRegime))
            .ThenByDescending(person => person.Renown)
            .ThenByDescending(FactionPeople.Performance)
            .FirstOrDefault();
    }

    // 幼主辅政的兜底人选：核心国里成年的人，outsiders 只要皇族以外的。纯净地图下另加核心国官职表上的任上者，
    // 不限皇族那一轮再加宗室里的成年男子(按人认，不落成)
    private PersonView RegencyFallback(PersonView current, long dowagerId, bool outsiders)
    {
        bool Outside(PersonView person) =>
            !outsiders || !SpecificClanManager.SameLineage(FactionPeople.ClanOf(person), EmpireSpecificClan);
        IEnumerable<PersonView> pool = getUnits()
            .Where(actor => IsValidRegencyCandidate(actor) && actor.id != dowagerId && actor.kingdom == CoreKingdom &&
                            (!outsiders || !SpecificClanManager.SameLineage(actor.GetSpecificClan(), EmpireSpecificClan)))
            .Select(actor => PersonView.Of(actor));
        if (PureMapMode.Enabled)
        {
            IEnumerable<PersonView> extra = CourtSystem.CoreOfficeHolders(CoreKingdom);
            if (!outsiders) extra = extra.Concat(VirtualDynastMen(EmperorPerson.Id).Select(person => PersonView.Of(person)));
            pool = pool.Concat(extra.Where(person => person.Body == null && person.Id != dowagerId && ValidRegency(person) &&
                                                     person.Kingdom == CoreKingdom && Outside(person)));
        }
        return pool.Where(person => person.Alive)
            .OrderByDescending(person => person.Id == current.Id)
            .ThenByDescending(person => person.Renown).ThenBy(person => person.Id).FirstOrDefault();
    }

    // 外戚首领以大将军辅政(同 ConsortKinSystem.RegentFor：名望不低于朝中辅政人选的一半)，按人物视图判，不落成
    private PersonView ConsortRegentPerson(PersonView courtCandidate)
    {
        float need = (courtCandidate.Alive ? courtCandidate.Renown : 0) * 0.5f;
        PersonView chief = ConsortKinSystem.ChiefPerson(this);
        return chief.Alive && chief.Renown >= need ? chief : default;
    }

    // 外戚首领专权(同 ConsortKinSystem.DominantFor)，按人物视图判，不落成
    private PersonView ConsortDominantPerson()
    {
        if (!ConsortKinSystem.Backed(this)) return default;
        PersonView chief = ConsortKinSystem.ChiefPerson(this);
        return chief.Alive && chief.Renown >= PowerfulMinisterRules.EntryInfluence ? chief : default;
    }

    // 封了虚封(公、王)的爵：官身、爵位按人物编号存在扩展数据里，有没有实体都这样读
    private bool HasVirtualEnfeoff(PersonView person)
    {
        ActorExtension.ActorExtraData extra = person.Alive && person.Id > 0 ? PersonExtras.Get(person.Id) : null;
        return extra != null && data != null && extra.virtual_enfeoff && extra.virtual_enfeoff_empire_id == data.id;
    }

    private long VirtualEnfeoffTitle(PersonView person) =>
        person.Id > 0 ? PersonExtras.Get(person.Id)?.virtual_enfeoff_title_id ?? -1L : -1L;

    private void UpdatePowerfulMinister(Regime currentRegime)
    {
        // 军府挟制着天子：权臣就是他，由霸府时局管(见 HegemonCourt.Sync)
        if (HegemonCourt.Seized(this)) return;
        UpdatePowerfulMinisterProgress(currentRegime);
        // 纯净地图下权臣平时是纯数据；到了要图谋(废立、篡位、加九锡、封公)时才落成，交给原版谋划(见 PresentMinisterForPlot)
        if (PureMapMode.Enabled && currentRegime?.type == RegimeType.LvLing) PresentMinisterForPlot();
    }

    private void UpdatePowerfulMinisterProgress(Regime currentRegime)
    {
        // 皇帝按人读(没有实体的皇帝照样被权臣架空，见 KingdomRulers)
        PersonView emperor = EmperorPerson;
        if (currentRegime?.type != RegimeType.LvLing) { ClearPowerfulMinister(); return; }
        // 有小人的模式：记着的权臣转成了虚拟族人(并回人口)，月结要他本人接着专权，这时落成(读权臣不落成，见 GetPowerfulMinister)；
        // 帝位虚悬时也先落成(继承廷议里权臣要出面，见 SuccessionCouncilSystem)。落成了却没再选上的，下面当场并回人口。
        // 纯净地图下不为月结落成(2026-12-01 第 7 期)：挑人、专权进度、名望、生平都按人物视图读写
        Actor revived = null;
        if (!PureMapMode.Enabled && data.powerful_minister_id > 0 &&
            KinRoster.Virtual(PersonRef.Person(data.powerful_minister_id, data.powerful_minister_identity_id)))
            revived = ResolvePowerfulMinister(realize: true);
        if (!emperor.Exists)
        {
            data.last_powerful_minister_timestamp = World.world.getCurWorldTime();
            return;
        }
        PersonView candidate = FindPowerfulMinisterCandidate(currentRegime, out bool isRegent,
            out bool isEmpressDowager, out bool isFormerEmpress);
        long candidateId = candidate.Alive ? candidate.Id : -1L;
        EmpireCraftDebugProbe.Observe("powerful_minister.candidate", id.ToString(),
            $"{emperor.Id}:{candidateId}:{isRegent}:{isEmpressDowager}:{isFormerEmpress}", () =>
                $"empire={GetEmpireFullName()}({id}), emperor={emperor.Name}({emperor.Id}), " +
                $"emperorRenown={emperor.Renown}, emperorAdult={emperor.Adult}, " +
                $"candidate={(candidate.Alive ? candidate.Name : "none")}({candidateId}), " +
                $"candidateRenown={(candidate.Alive ? candidate.Renown : 0)}, regent={isRegent}, " +
                $"empressDowager={isEmpressDowager}, formerEmpress={isFormerEmpress}, regime={currentRegime.type}");
        if (candidateId != data.powerful_minister_id && data.is_been_controlled)
        {
            PersonView previous = StoredMinister();
            if (previous.Alive) RecordMinisterTransition(previous, "history_minister_lost_control");
        }
        if (revived != null && revived.id != candidateId) VirtualGenealogySystem.Unrealize(revived);
        if (!candidate.Alive)
        {
            ClearPowerfulMinister();
            return;
        }
        if (data.powerful_minister_id != candidate.Id)
        {
            ClearPowerfulMinister();
            data.powerful_minister_id = candidate.Id;
            data.powerful_minister_identity_id = candidate.Identity?.id ?? -1L;
            data.powerful_minister_progress = 0;
            data.powerful_minister_is_regent = isRegent;
            data.powerful_minister_is_empress_dowager = isEmpressDowager;
            data.powerful_minister_is_former_empress = isFormerEmpress;
            data.powerful_minister_is_consort_kin = !isEmpressDowager && CourtSystem.IsConsortKin(this, candidate);
            data.last_powerful_minister_timestamp = World.world.getCurWorldTime();
            data.powerful_minister_emperor_id = emperor.Id;
            if (HasVirtualEnfeoff(candidate))
            {
                ActorExtension.ActorExtraData titleData = PersonExtras.Get(candidate.Id);
                data.powerful_minister_title_id = titleData.virtual_enfeoff_title_id;
                data.powerful_minister_stage = titleData.virtual_enfeoff_peerage_key == "default_peerages_2"
                    ? PowerfulMinisterStageKing : PowerfulMinisterStageDuke;
                data.powerful_minister_stage_timestamp = World.world.getCurWorldTime();
            }
            if (data.powerful_minister_is_consort_kin)
                RecordMinisterTransition(candidate, isRegent ? "history_consort_regent" : "history_consort_dominant");
            else if (isRegent) RecordMinisterTransition(candidate,
                isEmpressDowager ? "history_empress_dowager_regent" : "history_minister_regent");
            return;
        }

        isRegent = RulerQualitySystem.IsMinor(emperor);
        if (data.powerful_minister_is_regent && !isRegent)
        {
            data.powerful_minister_regency_end_timestamp = World.world.getCurWorldTime();
            data.last_powerful_minister_timestamp = World.world.getCurWorldTime();
        }
        if (isRegent)
        {
            data.powerful_minister_regency_end_timestamp = -1L;
            if (!data.powerful_minister_is_regent) RecordMinisterTransition(candidate,
                isEmpressDowager ? "history_empress_dowager_regent" : "history_minister_regent");
        }
        data.powerful_minister_is_regent = isRegent;
        data.powerful_minister_is_empress_dowager = isEmpressDowager;
        data.powerful_minister_is_former_empress = isFormerEmpress;
        if (data.powerful_minister_emperor_id != emperor.Id)
        {
            bool isNewEmperor = data.powerful_minister_emperor_id > 0;
            data.powerful_minister_emperor_id = emperor.Id;
            if (isNewEmperor)
            {
                data.is_been_controlled = false;
                data.last_powerful_minister_timestamp = World.world.getCurWorldTime();
            }
        }
        // Older saves have no stage date: begin a full cooldown rather than allowing a stage skip.
        if (data.powerful_minister_stage >= PowerfulMinisterStageDominant && data.powerful_minister_stage_timestamp < 0)
            data.powerful_minister_stage_timestamp = World.world.getCurWorldTime();
        if (data.last_powerful_minister_timestamp < 0)
        {
            data.last_powerful_minister_timestamp = World.world.getCurWorldTime();
            return;
        }
        int elapsedMonths = Date.getMonthsSince(data.last_powerful_minister_timestamp);
        if (elapsedMonths < 1) return;
        data.last_powerful_minister_timestamp = World.world.getCurWorldTime();
        bool hasSupport = HasPowerfulMinisterSupport(candidate, currentRegime);
        bool chiefAndLeader = GetCabinetLeaderPerson().Id == candidate.Id &&
            hasSupport && (CourtSystem.FactionOf(this, candidate)?.GetLeaderPerson() ?? default).Id == candidate.Id;
        int monthlyChange = PowerfulMinisterRules.MonthlyChange(isRegent, chiefAndLeader, hasSupport,
            HasStrongEmperor(), IsRegencyEnding(), HasVulnerableNewEmperor(),
            PowerfulMinisterRules.IsMandateCollapsed(Mandate));
        // 庸弱、昏聩、荒淫之君在位，权臣(外戚)坐大更快(见 RulerQualitySystem)
        if (monthlyChange > 0) monthlyChange += RulerQualitySystem.MinisterBonus(emperor);
        // 一派独大(文臣专权、外戚干政等)，这一派的人做权臣更快，强势皇帝也压不太住(见 FactionBalanceSystem)
        monthlyChange += MinisterImbalanceBonus(candidate);
        monthlyChange = PowerfulMinisterRules.ApplyMandate(monthlyChange, Mandate);
        monthlyChange = PowerfulMinisterRules.ApplyEmpressDowagerRate(monthlyChange, isEmpressDowager);
        // 军机处：成年皇帝亲裁，权臣坐大慢到三分之一(见 LateImperialSystem)
        monthlyChange = LateImperialSystem.MinisterGrowth(this, monthlyChange, isRegent || isEmpressDowager);
        int previousProgress = data.powerful_minister_progress;
        data.powerful_minister_progress = PowerfulMinisterRules.Advance(data.powerful_minister_progress,
            candidate.Renown, elapsedMonths, monthlyChange, out int cost);
        // 专权耗名望：没有实体的按人物视图记(虚拟名望)
        candidate.AddRenown(-cost);
        EmpireCraftDebugProbe.Hit("powerful_minister.progress", () =>
            $"empire={GetEmpireFullName()}({id}), emperor={emperor.Name}({emperor.Id}), " +
            $"minister={candidate.Name}({candidate.Id}), progress={previousProgress}->" +
            $"{data.powerful_minister_progress}, elapsedMonths={elapsedMonths}, monthlyChange={monthlyChange}, " +
            $"renownCost={cost}, remainingRenown={candidate.Renown}, mandate={Mandate}, " +
            $"support={hasSupport}, chiefAndLeader={chiefAndLeader}, regent={isRegent}, " +
            $"empressDowager={isEmpressDowager}");
        if (data.is_been_controlled && data.powerful_minister_progress < PowerfulMinisterRules.ReleaseControlBelow)
        {
            data.is_been_controlled = false;
            RecordMinisterTransition(candidate, "history_minister_lost_control");
        }
        if (data.powerful_minister_progress < 100) return;
        if (data.is_been_controlled) return;
        if (data.powerful_minister_stage < PowerfulMinisterStageDominant)
            data.powerful_minister_stage = PowerfulMinisterStageDominant;
        data.powerful_minister_stage_timestamp = World.world.getCurWorldTime();
        data.is_been_controlled = true;
        LogMinisterControlsCourt(candidate);
        this.RecordHistory(directContent: string.Format(LM.Get("history_powerful_minister_controls_court"),
            candidate.Name, emperor.Name), actorId: candidate.Id);
        candidate.Note(string.Format(LM.Get("personal_history_powerful_minister_controls_court"),
            GetEmpireName()), relatedActorId: emperor.Id);
        emperor.Note(string.Format(LM.Get("personal_history_became_puppet"),
            candidate.Name), relatedActorId: candidate.Id);
    }

    // 一派独大时这一派(或外戚)的人做权臣更快(同 FactionBalanceSystem.MinisterBonus，派系、外家按人认)
    private int MinisterImbalanceBonus(PersonView candidate)
    {
        if (candidate.Body != null) return FactionBalanceSystem.MinisterBonus(this, candidate.Body);
        if (!candidate.Alive) return 0;
        FactionBalanceSystem.Direction direction = FactionBalanceSystem.Current(this);
        if (direction is FactionBalanceSystem.Direction.None or FactionBalanceSystem.Direction.Military or
            FactionBalanceSystem.Direction.Regional) return 0;
        bool ours = CourtSystem.FactionOf(this, candidate)?.GetID() == data.faction_imbalance_id ||
                    direction == FactionBalanceSystem.Direction.Consort && CourtSystem.IsConsortKin(this, candidate);
        return ours ? Mathf.Clamp(Mathf.RoundToInt(FactionBalanceSystem.Imbalance(this) / 33f), 1, 3) : 0;
    }

    // 权臣挟制朝廷的世界纪事：有实体的照原版写；没有实体的颜色用他所在国(找不到用本朝)的
    private void LogMinisterControlsCourt(PersonView minister)
    {
        if (minister.Body != null)
        {
            TranslateHelper.LogPowerfulMinisterControlsCourt(minister.Body, this);
            return;
        }
        Kingdom home = minister.Kingdom ?? CoreKingdom;
        new WorldLogMessage(EmpireCraftWorldLogLibrary.powerful_minister_controls_court_log,
            minister.Name, EmperorPerson.Name, GetEmpireName())
        {
            color_special1 = home?.getColor()?._color_text ?? getColor()._color_text,
            color_special2 = getColor()._color_text,
            color_special3 = getColor()._color_text
        }.add();
    }

    // 纯净地图下权臣是纯数据：要图谋(废立、篡位、加九锡、封公，条件都按人物视图判)时才落成，交给原版谋划
    // (见 EmpireCraftKingdomBehCheckPlots.CheckPowerfulMinisterPlot)；落成后作权臣留在地图上(见 PersonRef.Keeps)
    private void PresentMinisterForPlot()
    {
        PersonView minister = GetPowerfulMinisterPerson();
        if (!minister.Virtual || !MinisterPlotDue(minister)) return;
        SeatMinisterAtCourt(ResolvePowerfulMinister(realize: true));
    }

    private bool MinisterPlotDue(PersonView minister) =>
        CanEmpressDowagerInstallSon(minister) || CanPowerfulMinisterUsurp(minister) ||
        CanPowerfulMinisterReceiveNineBestowments(minister) || CanPowerfulMinisterSeekDukedom(minister);

    // 权臣进退记进帝国纪事与各人生平(没有实体的权臣记进族谱)
    private void RecordMinisterTransition(PersonView minister, string key)
    {
        string content = string.Format(LM.Get(key), minister.Name, EmperorPerson.Name, GetEmpireFullName());
        this.RecordHistory(directContent: content, actorId: minister.Id);
        minister.Note(content, relatedActorId: EmperorPerson.Id);
        EmperorPerson.Note(content, relatedActorId: minister.Id);
    }

    // 外戚(见 ConsortKinSystem)用到的太后(人物视图，不落成)与重置权臣
    public PersonView EmpressDowagerPerson() => PreferredEmpressDowager(out _);
    public void ResetPowerfulMinister() => ClearPowerfulMinister();

    private void ClearPowerfulMinister()
    {
        data.powerful_minister_is_consort_kin = false;
        data.powerful_minister_id = -1L;
        data.powerful_minister_identity_id = -1L;
        data.powerful_minister_progress = 0;
        data.powerful_minister_stage = PowerfulMinisterStageNone;
        data.powerful_minister_is_regent = false;
        data.powerful_minister_is_empress_dowager = false;
        data.powerful_minister_is_former_empress = false;
        data.powerful_minister_title_id = -1L;
        data.last_powerful_minister_timestamp = -1L;
        data.powerful_minister_stage_timestamp = -1L;
        data.powerful_minister_regency_end_timestamp = -1L;
        data.powerful_minister_emperor_id = -1L;
        data.is_been_controlled = false;
    }

    // 权臣图谋的各项条件按人认(2026-12-01 第 7 期)：纯净地图下权臣平时没有实体，先按人物视图判够不够图谋，够了才落成
    // (见 PresentMinisterForPlot)；有实体的照旧
    private bool CanAdvanceMinisterPlot(PersonView minister)
    {
        // 军府挟制天子的，封公、九锡、篡位都走霸府时局(见 HegemonCourt)
        if (ConstitutionalSuccessionSystem.ThroneBound(this) || HegemonCourt.Seized(this)) return false;
        Regime currentRegime = CoreKingdom?.GetRegime();
        if (!IsCurrentPowerfulMinister(minister) || !IsValidPowerfulMinister(minister) ||
            currentRegime?.type != RegimeType.LvLing || !HasEmperorPerson() ||
            data.powerful_minister_emperor_id != EmperorPerson.Id ||
            data.powerful_minister_stage_timestamp < 0) return false;
        bool regencyEnding = IsRegencyEnding() || (data.powerful_minister_is_regent && !RulerQualitySystem.IsMinor(EmperorPerson));
        return PowerfulMinisterRules.CanAdvance(data.is_been_controlled, data.powerful_minister_progress,
            HasPowerfulMinisterSupport(minister, currentRegime), HasStrongEmperor(), regencyEnding,
            HasUsurpingDisposition(minister), Date.getMonthsSince(data.powerful_minister_stage_timestamp),
            data.powerful_minister_stage == PowerfulMinisterStageKing,
            PowerfulMinisterRules.IsMandateCollapsed(Mandate));
    }

    // realize：亲子都是虚拟族人时落成一位(真要废立时)；只判断有没有人时不落成，见 HasDepositionHeir
    private Actor GetEmpressDowagerPreferredSon(Actor dowager, bool realize = false)
    {
        if (dowager == null || dowager.isRekt()) return null;
        PersonalClanIdentity dowagerIdentity = dowager.GetPersonalIdentity();
        bool IsEligibleSon(Actor son) => son != null && !son.isRekt() && son.isSexMale() &&
            son.id != EmperorPerson.Id && son.kingdom?.GetEmpire() == this;
        Actor son = SpecificClanManager.getChildren(dowagerIdentity)
            .Select(item => item.Item2)
            .Where(identity => identity != null && identity.isMale() &&
                identity.mother == dowagerIdentity?.id && IsEligibleSon(identity._actor))
            .OrderBy(identity => identity.rank).ThenBy(identity => identity.id)
            .Select(identity => identity._actor).FirstOrDefault();
        if (son != null) return son;
        son = dowager.getChildren().Where(IsEligibleSon)
            .Where(child => child.GetPersonalIdentity()?.mother == dowagerIdentity?.id ||
                child.getParents().Any(parent => parent?.id == dowager.id))
            .OrderByDescending(child => child.isAdult()).ThenByDescending(child => child.getAge())
            .ThenBy(child => child.id).FirstOrDefault();
        // 纯净地图下亲子多是虚拟族人：真要废立时才落成
        return son ?? (realize ? KinRoster.RealizeFirst(VirtualDowagerSons(dowagerIdentity), IsEligibleSon, 2) : null);
    }

    // 太后在族谱里的亲子(虚拟族人)：男子、在本帝国、不是今上
    private IEnumerable<PersonalClanIdentity> VirtualDowagerSons(PersonalClanIdentity dowager) =>
        dowager == null ? Enumerable.Empty<PersonalClanIdentity>()
            : KinRoster.Children(dowager).Where(person => KinRoster.Available(person) && person.sex == ActorSex.Male &&
                                                          person.mother == dowager.id &&
                                                          KinRoster.KingdomOf(person)?.GetEmpire() == this)
                .OrderBy(person => person.rank).ThenBy(person => person.id);

    // 宗室里在本帝国的成年男子(虚拟族人)，年长的在前
    private IEnumerable<PersonalClanIdentity> VirtualDynastMen(long excludeActor) =>
        KinRoster.Lineage(EmpireSpecificClan)
            .Where(person => person.sex == ActorSex.Male && person.age >= 18 && KinRoster.Available(person) &&
                             person.actor_id != excludeActor && KinRoster.KingdomOf(person)?.GetEmpire() == this)
            .OrderByDescending(person => person.age).ThenBy(person => person.id);

    // 后宫干政(用户 2026-10-15："为什么会存在妃子篡位""她们无法篡位，唯一能做的就是废立皇帝")：
    // 掌权的是女子(皇后、妃嫔、太后)。华夏一系里她们不能封公、加九锡、篡位，权势到顶只能废立——
    // 废掉当今皇帝，另立皇族的人(先立亲子，没有就挑宗室里的成年男子)
    public bool IsHaremPower(Actor actor) => actor?.data != null && actor.isSexFemale();

    private bool HaremBarred(Actor actor) => actor?.data != null && HaremBarred(PersonView.Of(actor));

    private bool HaremBarred(PersonView person)
    {
        if (!person.Alive || person.Sex != ActorSex.Female || CoreKingdom == null) return false;
        try
        {
            return InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(CoreKingdom)) == "Huaxia";
        }
        catch
        {
            return false;
        }
    }

    // 废立另立的人：先亲子，没有就挑宗室里年长的成年男子(不是当今皇帝)。地图上的先，都没有才落成虚拟族人；
    // fresh：是为这次废立刚落成的(没立成要并回人口，见 PersonRef.Release)
    private Actor GetDepositionHeir(Actor actor, out bool fresh)
    {
        fresh = false;
        Actor son = GetEmpressDowagerPreferredSon(actor);
        if (son != null) return son;
        son = GetEmpressDowagerPreferredSon(actor, realize: true);
        if (son != null)
        {
            fresh = true;
            return son;
        }
        if (!HaremBarred(actor)) return null;
        bool Fit(Actor unit) => unit != null && !unit.isRekt() && unit.isAlive() && unit.isSexMale() && unit.isAdult() &&
                                unit.id != EmperorPerson.Id && unit.kingdom?.GetEmpire() == this &&
                                SpecificClanManager.SameLineage(unit.GetSpecificClan(), EmpireSpecificClan);
        Actor dynast = getUnits().Where(Fit).OrderByDescending(unit => unit.getAge()).ThenBy(unit => unit.id).FirstOrDefault();
        if (dynast != null) return dynast;
        dynast = KinRoster.RealizeFirst(VirtualDynastMen(EmperorPerson.Id), Fit, 2);
        fresh = dynast != null;
        return dynast;
    }

    // 有没有可废立另立的人(连虚拟族人一起看，不落成)：权臣图谋每轮都要问，不能每问一次就落成一批
    private bool HasDepositionHeir(Actor actor)
    {
        if (GetEmpressDowagerPreferredSon(actor) != null) return true;
        if (VirtualDowagerSons(actor?.GetPersonalIdentity()).Any()) return true;
        if (!HaremBarred(actor)) return false;
        return getUnits().Any(unit => unit != null && !unit.isRekt() && unit.isAlive() && unit.isSexMale() && unit.isAdult() &&
                                      unit.id != EmperorPerson.Id && unit.kingdom?.GetEmpire() == this &&
                                      SpecificClanManager.SameLineage(unit.GetSpecificClan(), EmpireSpecificClan)) ||
               VirtualDynastMen(EmperorPerson.Id).Any();
    }

    // 没有实体的太后(女主)有没有可另立的人：亲子(地图上的、族谱里的)，华夏女主另看宗室成年男子(不落成)
    private bool HasDepositionHeir(PersonView person)
    {
        if (person.Body != null) return HasDepositionHeir(person.Body);
        PersonalClanIdentity identity = person.Identity;
        if (identity == null) return false;
        long emperorId = EmperorPerson.Id;
        if (KinRoster.Children(identity).Any(child => child != null && child.sex == ActorSex.Male && child.mother == identity.id &&
                                                      KinRoster.OnMap(child) && child._actor.isSexMale() &&
                                                      child._actor.id != emperorId && child._actor.kingdom?.GetEmpire() == this))
            return true;
        if (VirtualDowagerSons(identity).Any()) return true;
        if (!HaremBarred(person)) return false;
        return getUnits().Any(unit => unit != null && !unit.isRekt() && unit.isAlive() && unit.isSexMale() && unit.isAdult() &&
                                      unit.id != emperorId && unit.kingdom?.GetEmpire() == this &&
                                      SpecificClanManager.SameLineage(unit.GetSpecificClan(), EmpireSpecificClan)) ||
               VirtualDynastMen(emperorId).Any();
    }

    public bool CanEmpressDowagerInstallSon(Actor actor) => actor?.data != null && CanEmpressDowagerInstallSon(PersonView.Of(actor));

    // 按人物视图判(权臣可以没有实体；权臣四谋的条件，见 EmpireCraftPlotsAddition)
    public bool CanEmpressDowagerInstallSon(PersonView person)
    {
        return (data.powerful_minister_is_former_empress && IsEmpressDowager(person) || HaremBarred(person)) &&
            data.powerful_minister_stage == PowerfulMinisterStageDominant &&
            CanAdvanceMinisterPlot(person) && HasDepositionHeir(person);
    }

    public bool CompleteEmpressDowagerInstallSon(Actor dowager)
    {
        if (!CanEmpressDowagerInstallSon(dowager)) return false;
        // 被废的今上要本人在场(记史、记生平、离位)：没有实体的这时落成，事后并回人口(没废成的并回后照旧在位)
        Actor deposedEmperor = KingdomRulerSummon.Take(this, null, out bool freshDeposed);
        try { return InstallDowagerSon(dowager, deposedEmperor); }
        finally { KingdomRulerSummon.Release(deposedEmperor, freshDeposed); }
    }

    private bool InstallDowagerSon(Actor dowager, Actor deposedEmperor)
    {
        Actor son = GetDepositionHeir(dowager, out bool freshSon);
        Kingdom coreKingdom = CoreKingdom;
        City capital = coreKingdom?.capital;
        if (son == null || deposedEmperor == null || coreKingdom == null || capital == null)
        {
            PersonRef.Release(son, freshSon);
            return false;
        }

        TranslateHelper.LogEmpressDowagerInstallsSon(dowager, deposedEmperor, son);
        this.RecordHistory(directContent: string.Format(LM.Get("history_empress_dowager_installs_son"),
            dowager.getName(), deposedEmperor.getName(), son.getName()), actorId: dowager.id);
        deposedEmperor.RecordPersonalHistory(string.Format(
            LM.Get("personal_history_deposed_by_empress_dowager"), dowager.getName(), son.getName()),
            relatedActorId: dowager.id);
        dowager.RecordPersonalHistory(string.Format(
            LM.Get("personal_history_empress_dowager_deposed_emperor"), deposedEmperor.getName(), son.getName()),
            relatedActorId: deposedEmperor.id);
        son.RecordPersonalHistory(string.Format(
            LM.Get("personal_history_installed_by_empress_dowager"), dowager.getName(), deposedEmperor.getName()),
            relatedActorId: dowager.id);

        Kingdom formerKingdom = son.kingdom;
        // 任免按人走(见 KingdomRulers)：新君原在别国的君位、被废者的帝位都出缺
        Kingdom sonRealm = KingdomRulers.RealmOf(son);
        if (sonRealm != null && sonRealm != coreKingdom) KingdomRulers.Vacate(sonRealm);
        if (IsEmperorBody(deposedEmperor)) KingdomRulers.Vacate(coreKingdom);
        son.joinCity(capital);
        son.setKingdom(coreKingdom);
        // Palace deposition has its own outcome and must not trigger the generic dynasty-usurpation revolt.
        _completingMinisterUsurpation = true;
        try { KingdomRulers.Appoint(coreKingdom, son); }
        finally { _completingMinisterUsurpation = false; }
        if (!IsEmperorBody(son))
        {
            // 没立成：为这次废立刚落成的并回人口
            PersonRef.Release(son, freshSon);
            return false;
        }
        ClearPowerfulMinister();
        return true;
    }

    // 逼宫废立(朝堂兵谏没有成员国可起兵时，见 CourtSystem.Escalate)：派系在都城逼今上退位，另立宗室里年长的成年男子
    // (先挑本派的)；宗室里没人就作罢。宫廷内部易位，不走篡位叛乱那一套；返回新君
    public Actor CompleteFactionDeposition(FixedFaction faction)
    {
        // 被废的今上要本人在场(记史、记生平、离位)：没有实体的这时落成，事后并回人口(没废成的并回后照旧在位)
        Actor deposed = KingdomRulerSummon.Take(this, null, out bool freshDeposed);
        try { return CompleteFactionDeposition(faction, deposed); }
        finally { KingdomRulerSummon.Release(deposed, freshDeposed); }
    }

    private Actor CompleteFactionDeposition(FixedFaction faction, Actor deposed)
    {
        Kingdom core = CoreKingdom;
        City capital = core?.capital;
        if (deposed == null || core == null || capital == null || faction == null) return null;
        Actor heir = getUnits().Where(unit => unit != null && !unit.isRekt() && unit.isAlive() && unit.isSexMale() &&
                                              unit.isAdult() && unit.id != deposed.id && unit.kingdom?.GetEmpire() == this &&
                                              SpecificClanManager.SameLineage(unit.GetSpecificClan(), EmpireSpecificClan))
            .OrderByDescending(unit => unit.GetFaction() == faction)
            .ThenByDescending(unit => unit.getAge()).ThenBy(unit => unit.id).FirstOrDefault();
        // 无小人模式下宗室可能都在虚拟族谱中；只把实际要迎立的人落成，不能把“没有实体”当作皇族绝嗣。
        // 落成后照实体复核，不合格的当场并回人口、照原顺序换下一位(以前落成了不合格的留在地图上)
        bool realizedHeir = false;
        if (heir == null && EmpireSpecificClan != null)
        {
            heir = KinRoster.RealizeFirst(SpecificClanManager.LineageClans(EmpireSpecificClan)
                    .SelectMany(clan => clan.SnapshotPeople())
                    .Where(person => KinRoster.Available(person) && person.sex == ActorSex.Male &&
                                     person.age >= 18 && person.actor_id != deposed.id && person.virtual_city_id > 0 &&
                                     World.world.cities.get(person.virtual_city_id)?.kingdom?.GetEmpire() == this)
                    .OrderByDescending(person => person.age).ThenBy(person => person.id),
                candidate => candidate?.data != null && candidate.isAlive() && !candidate.isRekt() && candidate.isAdult() &&
                             candidate.kingdom?.GetEmpire() == this, 3);
            realizedHeir = heir != null;
        }
        if (heir == null) return null;
        // 宪政继承受保护的、新君过不了继承规矩的不废(否则废了立不上，皇位落空)；为此刚落成的并回人口
        if (ConstitutionalSuccessionSystem.ThroneBound(this) && !ConstitutionalSuccessionSystem.CanInherit(this, heir))
        {
            if (realizedHeir) VirtualGenealogySystem.Unrealize(heir);
            return null;
        }
        string content = string.Format(CourtCustoms.Text("court_history_palace_coup", this), faction.Name, deposed.getName(), heir.getName());
        TranslateHelper.LogEventOnly(content, core);
        this.RecordHistory(directContent: content, actorId: heir.id);
        deposed.RecordPersonalHistory(content, relatedActorId: heir.id);
        heir.RecordPersonalHistory(content, relatedActorId: deposed.id);
        PrinceStruggleSystem.Note(core, heir, PrinceStruggleSystem.NotePalaceCoup);
        Kingdom formerKingdom = heir.kingdom;
        Kingdom heirRealm = KingdomRulers.RealmOf(heir);
        if (heirRealm != null && heirRealm != core) KingdomRulers.Vacate(heirRealm);
        if (IsEmperorBody(deposed)) KingdomRulers.Vacate(core);
        heir.joinCity(capital);
        heir.setKingdom(core);
        _completingMinisterUsurpation = true;
        try { KingdomRulers.Appoint(core, heir); }
        finally { _completingMinisterUsurpation = false; }
        if (IsEmperorBody(heir)) return heir;
        // 没立成：为这次废立刚落成的并回人口
        PersonRef.Release(heir, realizedHeir);
        return null;
    }

    public bool CanPowerfulMinisterSeekDukedom(Actor actor) =>
        actor?.data != null && CanPowerfulMinisterSeekDukedom(PersonView.Of(actor));

    // 按人物视图判(权臣可以没有实体；权臣四谋的条件，见 EmpireCraftPlotsAddition)
    public bool CanPowerfulMinisterSeekDukedom(PersonView minister)
    {
        return !data.powerful_minister_is_former_empress && !HaremBarred(minister) && CanAdvanceMinisterPlot(minister) &&
            data.powerful_minister_stage == PowerfulMinisterStageDominant && !HasVirtualEnfeoff(minister) &&
            FindMinisterDukedomTarget() != null;
    }

    private KingdomTitle FindMinisterDukedomTarget()
    {
        // Occupied royal titles are taken before vacant titles; never dispossess another non-royal duke.
        // Scan residents once, not once per legal title during plot eligibility checks.
        var livingHolders = new Dictionary<long, Actor>();
        foreach (Actor holder in getUnits())
        {
            if (holder == null || holder.isRekt() || !holder.HasVirtualEnfeoff(this)) continue;
            long titleId = holder.GetOrCreate().virtual_enfeoff_title_id;
            if (!livingHolders.ContainsKey(titleId)) livingHolders[titleId] = holder;
        }
        Actor FindHolder(long titleId)
        {
            if (livingHolders.TryGetValue(titleId, out Actor holder)) return holder;
            if (data.legal_peerage_holders?.TryGetValue(titleId, out long actorId) != true) return null;
            holder = World.world.units.get(actorId);
            return holder != null && !holder.isRekt() && holder.HasVirtualEnfeoff(this) &&
                holder.GetOrCreate().virtual_enfeoff_title_id == titleId ? holder : null;
        }
        var titles = GetLegalPeerageTitles()
            .Where(title => GetLandedLegalTitleKingdom(title) == null && DirectPeerage.Claimant(this, title) == null)
            .Select(title => new
        {
            Title = title,
            Holder = FindHolder(title.id)
        }).ToList();
        return titles.Where(item => item.Holder != null && !IsEmperorBody(item.Holder) &&
                EmpireSpecificClan != null && SpecificClanManager.SameLineage(item.Holder.GetSpecificClan(), EmpireSpecificClan))
            .OrderBy(item => item.Holder.renown).ThenBy(item => item.Title.id)
            .Select(item => item.Title).FirstOrDefault() ??
            titles.Where(item => item.Holder == null).OrderBy(item => item.Title.id)
                .Select(item => item.Title).FirstOrDefault();
    }

    public bool TryGrantPowerfulMinisterDukedom(Actor actor)
    {
        if (!CanPowerfulMinisterSeekDukedom(actor)) return false;
        KingdomTitle title = FindMinisterDukedomTarget();
        if (title == null) return false;
        Actor displaced = GetLivingLegalPeerageHolder(title.id);
        string displacedTitle = displaced?.GetPeerageDisplayName();
        var displacedData = displaced?.GetOrCreate();
        PeeragesLevel previousLevel = displaced?.GetPeeragesLevel() ?? PeeragesLevel.peerages_6;
        if (displacedData != null) displacedData.virtual_enfeoff = false;
        bool granted = false;
        try
        {
            granted = AssignLegalPeerage(actor, title, "tang_peerage_guogong",
                PeeragesLevel.peerages_3, -10, relocate: false);
        }
        finally
        {
            if (!granted && displacedData != null) displacedData.virtual_enfeoff = true;
        }
        if (!granted) return false;
        if (displacedData != null)
        {
            displacedData.virtual_enfeoff_empire_id = -1L;
            displacedData.virtual_enfeoff_title_id = -1L;
            displacedData.virtual_enfeoff_peerage_key = "";
            if (previousLevel == PeeragesLevel.peerages_2 && !displaced.IsRulerPerson() &&
                displaced.GetOwnedTitle().Count == 0) displaced.SetPeeragesLevel(PeeragesLevel.peerages_6);
            string transfer = string.Format(LM.Get("history_minister_dispossessed_royal"),
                displaced.getName(), displacedTitle, actor.getName());
            this.RecordHistory(directContent: transfer, actorId: displaced.id);
            displaced.RecordPersonalHistory(transfer, relatedActorId: actor.id);
            actor.RecordPersonalHistory(transfer, relatedActorId: displaced.id);
        }
        data.powerful_minister_title_id = title.id;
        data.powerful_minister_stage = PowerfulMinisterStageDuke;
        data.powerful_minister_stage_timestamp = World.world.getCurWorldTime();
        string peerageName = actor.GetPeerageDisplayName();
        TranslateHelper.LogPowerfulMinisterAcquireTitle(actor, this, peerageName);
        this.RecordHistory(directContent: string.Format(LM.Get("history_powerful_minister_duke"),
            actor.getName(), peerageName), actorId: actor.id);
        actor.RecordPersonalHistory(string.Format(LM.Get("personal_history_powerful_minister_duke"), peerageName));
        return true;
    }

    public bool CanPowerfulMinisterReceiveNineBestowments(Actor actor) =>
        actor?.data != null && CanPowerfulMinisterReceiveNineBestowments(PersonView.Of(actor));

    // 按人物视图判(权臣可以没有实体；权臣四谋的条件，见 EmpireCraftPlotsAddition)
    public bool CanPowerfulMinisterReceiveNineBestowments(PersonView minister)
    {
        return !data.powerful_minister_is_former_empress && !HaremBarred(minister) && CanAdvanceMinisterPlot(minister) &&
            data.powerful_minister_stage == PowerfulMinisterStageDuke &&
            HasVirtualEnfeoff(minister) && VirtualEnfeoffTitle(minister) == data.powerful_minister_title_id;
    }

    public bool GrantPowerfulMinisterNineBestowments(Actor actor)
    {
        if (!CanPowerfulMinisterReceiveNineBestowments(actor)) return false;
        var actorData = actor.GetOrCreate();
        actorData.virtual_enfeoff_peerage_key = "default_peerages_2";
        actor.SetPeeragesLevel(PeeragesLevel.peerages_2);
        data.legal_peerage_types[data.powerful_minister_title_id] = "default_peerages_2";
        data.powerful_minister_stage = PowerfulMinisterStageKing;
        data.powerful_minister_stage_timestamp = World.world.getCurWorldTime();
        AddMandate(-20);
        string peerageName = actor.GetPeerageDisplayName();
        TranslateHelper.LogPowerfulMinisterNineBestowments(actor, this, peerageName);
        this.RecordHistory(directContent: string.Format(LM.Get("history_powerful_minister_nine_bestowments"),
            actor.getName(), peerageName), actorId: actor.id);
        actor.RecordPersonalHistory(string.Format(LM.Get("personal_history_powerful_minister_nine_bestowments"),
            peerageName));
        ResolveMinisterOpposition(actor);
        return true;
    }

    // 有篡逆之心：邪恶、野心(特质按人物视图读，没有实体的读人物表)
    private static bool HasUsurpingDisposition(PersonView person) =>
        person.Alive && (person.HasTrait("evil") || person.HasTrait("ambitious"));

    public bool CanPowerfulMinisterUsurp(Actor actor) => actor?.data != null && CanPowerfulMinisterUsurp(PersonView.Of(actor));

    // 按人物视图判(权臣可以没有实体；权臣四谋的条件，见 EmpireCraftPlotsAddition)
    public bool CanPowerfulMinisterUsurp(PersonView minister)
    {
        // 开国气象(统一战争期间、统一后三十年)权臣不篡位(见 UnificationSystem)
        if (EmpireCraft.Scripts.GeneralSystems.UnificationSystem.InGrace(CoreKingdom)) return false;
        if (data.powerful_minister_is_former_empress || HaremBarred(minister) || !CanAdvanceMinisterPlot(minister) ||
            data.powerful_minister_stage != PowerfulMinisterStageKing ||
            data.powerful_minister_title_id <= 0) return false;
        return HasVirtualEnfeoff(minister) && VirtualEnfeoffTitle(minister) == data.powerful_minister_title_id;
    }

    // 权臣称王后诸侯起兵反对的门槛：按权臣(人物视图，纯净地图下多半没有实体)的名望
    public int GetMinisterOppositionPenalty()
    {
        PersonView emperor = EmperorPerson;
        if (emperor.Exists && data.minister_usurper_id == emperor.Id)
            return PowerfulMinisterRules.OppositionPenalty(emperor.Renown);
        PersonView minister = data.is_been_controlled && data.powerful_minister_stage == PowerfulMinisterStageKing
            ? CourtSystem.MinisterPerson(this) : default;
        return minister.Alive ? PowerfulMinisterRules.OppositionPenalty(minister.Renown) : 0;
    }

    private City GetMinisterOpponentPowerBase(Actor actor)
    {
        if (actor == null || actor.isRekt() || !actor.isAdult() || IsEmperorBody(actor) ||
            actor.kingdom?.GetEmpire() != this) return null;
        bool IsLocal(City city) => city != null && !city.isRekt() && city != CoreKingdom?.capital &&
            city.kingdom?.GetEmpire() == this;
        Kingdom realm = KingdomRulers.RealmOf(actor);
        if (realm != null && realm != CoreKingdom && IsLocal(realm.capital))
            return realm.capital;
        OfficeObject office = actor.GetOffice();
        if (office != null && office.is_local && office.actor_id == actor.id)
        {
            City seat = office.meta_object is City city ? city : (office.meta_object as Kingdom)?.capital;
            if (IsLocal(seat)) return seat;
        }
        // An honorary/virtual title alone does not command any land or army.
        return actor.GetOwnedTitle().Select(id => ModClass.KINGDOM_TITLE_MANAGER.get(id))
            .Where(title => title != null && !title.isRekt() && title.owner == actor)
            .SelectMany(title => title.getCities()).Where(IsLocal).OrderBy(city => city.id).FirstOrDefault();
    }

    private void ResolveMinisterOpposition(Actor minister, int? influence = null)
    {
        if (EmpireCraft.Scripts.GeneralSystems.UnificationSystem.InGrace(CoreKingdom)) return;
        // 不许自立(见 SecessionGate)：成员国君领头时先开战后起事，要在开战前问
        if (SecessionGate.Forbids("逼反权臣", data?.name)) return;
        int ministerInfluence = influence ?? minister.renown;
        if (!PowerfulMinisterRules.ShouldRiseAgainstMinister(ministerInfluence, 501, true)) return;
        // Snapshot before creating kingdoms: each successful revolt changes empire membership.
        var opponents = getUnits().Where(actor => actor != null && actor != minister &&
                !actor.isRekt() && PowerfulMinisterRules.ShouldRiseAgainstMinister(ministerInfluence, actor.renown, true))
            .Distinct().Select(actor => new { Actor = actor, City = GetMinisterOpponentPowerBase(actor) })
            .Where(item => item.City != null).OrderByDescending(item => item.Actor.renown)
            .ThenBy(item => item.Actor.id).ToList();
        foreach (var opponent in opponents)
        {
            Actor leader = opponent.Actor;
            City seat = opponent.City;
            if (leader.isRekt() || seat.isRekt() || seat.kingdom?.GetEmpire() != this ||
                leader.kingdom?.GetEmpire() != this || seat == CoreKingdom?.capital) continue;
            Kingdom leaderRealm = KingdomRulers.RealmOf(leader);
            Kingdom rebels = leaderRealm != null && leaderRealm != CoreKingdom ? leaderRealm : null;
            if (rebels != null && (rebels.IsLocalRebelling() || rebels.IsFactionRebelling() ||
                rebels.isInWarWith(CoreKingdom))) continue;
            bool lord = rebels != null;
            string official = lord ? null : FactionRebelNaming.CityOfficialName(seat, PersonView.Of(leader));
            if (rebels == null)
            {
                leader.joinCity(seat);
                rebels = seat.makeOwnKingdom(leader, pRebellion: true);
            }
            if (rebels == null || rebels == CoreKingdom) continue;
            rebels.GetRegime()?.SetAllowArmy(true);
            rebels.GetRegime()?.SetAllowSupportCenterArmy(false);
            War war = World.world.diplomacy.startWar(rebels, CoreKingdom, WarTypeLibrary.rebellion);
            if (war == null) continue;
            war.SetEmpireWarType(EmpireWarType.地方叛乱, pre: CoreKingdom.name,
                nanoObject: this, belongingFaction: leader.GetFaction());
            // 成员国君主起兵的先起事再离开：名号照在朝时的官爵定(见 FactionRebelNaming)
            if (lord) rebels.StartLocalRebelling(EmpireWarType.地方叛乱);
            if (rebels.GetEmpire() == this) leave(rebels, true, true);
            if (!lord) rebels.StartLocalRebelling(EmpireWarType.地方叛乱, official: official);
            string content = string.Format(LM.Get("history_minister_opposition_rebellion"),
                leader.getName(), minister.getName());
            this.RecordHistory(directContent: content, actorId: leader.id);
            leader.RecordPersonalHistory(content, relatedActorId: minister.id);
            minister.RecordPersonalHistory(content, relatedActorId: leader.id);
        }
        // 成员国君主没有实体的(君主改纯数据，见 KingdomRulers)不在 getUnits() 里，上面挑不到：按国另扫一遍，
        // 名望够的以自己的国起兵(这一支本来就不另立新国，不必落成)，门槛同上；共主兼领的只按主位那一国算。
        // 先列名单再动手：每起一家帝国成员都在变
        long ministerIdentity = minister.GetPersonalIdentity()?.id ?? -1L;
        var lords = kingdoms_list.ToList()
            .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom != CoreKingdom &&
                              KingdomRulers.DataMode(kingdom) && kingdom.GetEmpire() == this)
            .Select(kingdom => new { Realm = kingdom, Lord = kingdom.RulerPerson() })
            .Where(item => item.Lord.Alive && item.Lord.Body == null && item.Lord.Adult &&
                           (item.Lord.Identity == null || item.Lord.Identity.id != ministerIdentity) &&
                           KingdomRulers.RealmOf(item.Lord) == item.Realm &&
                           PowerfulMinisterRules.ShouldRiseAgainstMinister(ministerInfluence, item.Lord.Renown, true))
            .OrderByDescending(item => item.Lord.Renown).ThenBy(item => item.Realm.id).ToList();
        foreach (var item in lords)
        {
            Kingdom rebels = item.Realm;
            PersonView lord = rebels.RulerPerson();
            City seat = rebels.capital;
            // 前面几家起兵后局面变了的(国没了、换了君、已不在帝国里、已在打)不再起
            if (rebels.isRekt() || !lord.Alive || lord.Identity != item.Lord.Identity || rebels == CoreKingdom ||
                rebels.GetEmpire() != this || seat == null || seat.isRekt() || seat == CoreKingdom?.capital ||
                rebels.IsLocalRebelling() || rebels.IsFactionRebelling() || rebels.isInWarWith(CoreKingdom)) continue;
            rebels.GetRegime()?.SetAllowArmy(true);
            rebels.GetRegime()?.SetAllowSupportCenterArmy(false);
            War war = World.world.diplomacy.startWar(rebels, CoreKingdom, WarTypeLibrary.rebellion);
            if (war == null) continue;
            war.SetEmpireWarType(EmpireWarType.地方叛乱, pre: CoreKingdom.name,
                nanoObject: this, belongingFaction: FactionPeople.FactionOf(lord, this));
            rebels.StartLocalRebelling(EmpireWarType.地方叛乱);
            if (rebels.GetEmpire() == this) leave(rebels, true, true);
            string content = string.Format(LM.Get("history_minister_opposition_rebellion"),
                lord.Name, minister.getName());
            this.RecordHistory(directContent: content, actorId: lord.Id);
            lord.Note(content, relatedActorId: minister.id);
            minister.RecordPersonalHistory(content, relatedActorId: lord.Id, relatedPersonalIdentityId: lord.Identity?.id ?? -1L);
        }
    }

    public bool CompletePowerfulMinisterUsurpation(Actor actor)
    {
        if (!CanPowerfulMinisterUsurp(actor)) return false;
        KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(data.powerful_minister_title_id);
        Kingdom coreKingdom = CoreKingdom;
        City capital = coreKingdom?.capital;
        if (title == null || coreKingdom == null || capital == null) return false;

        string newEmpireName = title.data.name;
        string oldEmpireName = GetEmpireName();
        // 前一位皇帝按人记(没有实体的也记生平、也离位，见 KingdomRulers)
        PersonView previousEmperor = EmperorPerson;
        int ministerInfluence = actor.renown;
        TranslateHelper.LogPowerfulMinisterUsurpation(actor, this, newEmpireName);
        this.RecordHistory(directContent: string.Format(LM.Get("history_powerful_minister_usurpation"),
            actor.getName(), newEmpireName), actorId: actor.id);
        previousEmperor.Note(string.Format(LM.Get("personal_history_deposed_by_powerful_minister"),
            actor.getName()), relatedActorId: actor.id);
        actor.RecordPersonalHistory(string.Format(LM.Get("personal_history_powerful_minister_usurpation"),
            oldEmpireName, newEmpireName), relatedActorId: previousEmperor.Id);

        long titleId = data.powerful_minister_title_id;
        var actorData = actor.GetOrCreate();
        actorData.virtual_enfeoff = false;
        actorData.virtual_enfeoff_empire_id = -1L;
        actorData.virtual_enfeoff_title_id = -1L;
        actorData.virtual_enfeoff_peerage_key = "";
        data.legal_peerage_holders?.Remove(titleId);
        data.legal_peerage_holder_identities?.Remove(titleId);
        data.legal_peerage_types?.Remove(titleId);

        if (previousEmperor.Exists && previousEmperor.Id != actor.id)
        {
            KingdomRulers.Vacate(coreKingdom);
        }
        actor.joinCity(capital);
        actor.setKingdom(coreKingdom);
        // This path has its own influence-based opposition, not the generic dynasty-change rebellion.
        _completingMinisterUsurpation = true;
        EmpireCraft.Scripts.GeneralSystems.PrinceStruggleSystem.Note(coreKingdom, actor, EmpireCraft.Scripts.GeneralSystems.PrinceStruggleSystem.NoteUsurp);
        // 加了九锡受禅：旧君封王奉祀，日后看新君(见 FallenDynastySystem)
        try { FallenDynastySystem.Expect(this, FallenDynastySystem.Mode.Abdication, () => KingdomRulers.Appoint(coreKingdom, actor)); }
        finally { _completingMinisterUsurpation = false; }
        data.directPre = "";
        SetEmpireName(newEmpireName);
        if (data.currentHistory != null)
        {
            data.currentHistory.empire_name = newEmpireName;
            data.currentHistory.dynasty_name = newEmpireName;
        }
        if (!IsEmperorBody(actor)) return false;
        data.minister_usurper_id = actor.id;
        ResolveMinisterOpposition(actor, ministerInfluence);
        ClearPowerfulMinister();
        return IsEmperorBody(actor);
    }

    // fresh：挑中的人是为这次承袭、受封刚落成的(没封成要并回人口，见 PersonRef.Release)
    private Actor GetLegalPeerageCandidate(KingdomTitle title, out PersonalClanIdentity predecessor, out bool fresh)
    {
        predecessor = null;
        bool IsAvailable(Actor actor) => actor != null && !actor.isRekt() && !actor.IsRulerPerson() &&
            !actor.HasVirtualEnfeoff(this) && actor.kingdom?.GetEmpire() == this &&
            // 直接封过爵的不另封
            EmpireCraft.Scripts.GeneralSystems.Succession.HeldPeerages.DecreedLevel(actor.GetPersonalIdentity()) == PeeragesLevel.peerages_6 &&
            actor.id != (CoreKingdom?.GetHeir()?.id ?? -1L);
        bool IsDynasticHeir(PersonalClanIdentity identity, PersonalClanIdentity source) =>
            identity?._specificClan != null && SpecificClanManager.SameLineage(identity._specificClan, EmpireSpecificClan) &&
            identity.CanHeir(source) && IsAvailable(identity._actor);

        data.legal_peerage_types ??= new Dictionary<long, string>();
        data.legal_peerage_holder_identities ??= new Dictionary<long, long>();
        if (data.legal_peerage_types.TryGetValue(title.id, out string previousType) &&
            previousType == "default_peerages_2")
        {
            data.legal_peerage_holder_identities.TryGetValue(title.id, out long previousIdentityId);
            data.legal_peerage_holders.TryGetValue(title.id, out long previousActorId);
            PersonalClanIdentity previousHolder = ResolvePeerageIdentity(previousActorId, previousIdentityId);
            Actor branchHeir = FindPeerageDescendant(previousHolder,
                actor => IsAvailable(actor) && SpecificClanManager.SameLineage(actor.GetSpecificClan(), EmpireSpecificClan),
                out fresh);
            if (branchHeir != null)
            {
                predecessor = previousHolder;
                return branchHeir;
            }
        }

        return GetLegalPeerageCrownCandidate(out fresh);
    }

    // 朝廷另选王爵人选：皇帝的兄弟优先，其次太子以外的皇子。excludeId 用于诸侯请封被驳回时
    // 排除原嗣君。fresh：是为这次受封刚落成的虚拟族人
    private Actor GetLegalPeerageCrownCandidate(out bool fresh, long excludeId = -1L)
    {
        fresh = false;
        bool IsAvailable(Actor actor) => actor != null && !actor.isRekt() && !actor.IsRulerPerson() &&
            !actor.HasVirtualEnfeoff(this) && actor.kingdom?.GetEmpire() == this &&
            // 直接封过爵的不另封
            EmpireCraft.Scripts.GeneralSystems.Succession.HeldPeerages.DecreedLevel(actor.GetPersonalIdentity()) == PeeragesLevel.peerages_6 &&
            actor.id != (CoreKingdom?.GetHeir()?.id ?? -1L) && actor.id != excludeId;
        bool IsDynasticHeir(PersonalClanIdentity identity, PersonalClanIdentity source) =>
            identity?._specificClan != null && SpecificClanManager.SameLineage(identity._specificClan, EmpireSpecificClan) &&
            identity.CanHeir(source) && IsAvailable(identity._actor);

        PersonalClanIdentity emperorIdentity = EmperorPerson.Identity;
        Actor sibling = SpecificClanManager.GetSiblingsWithRelation(emperorIdentity)
            .Select(item => item.Item2)
            .Where(identity => IsDynasticHeir(identity, emperorIdentity))
            .OrderBy(identity => identity.rank)
            .Select(identity => identity._actor)
            .FirstOrDefault();
        if (sibling != null) return sibling;

        long crownPrinceId = CoreKingdom?.GetHeir()?.id ?? -1L;
        // 太子按人认(立储不落成，没有实体的也是太子)：虚拟族人落成前就按族谱身份除去
        long crownPrince = CoreKingdom?.GetHeirPerson().Identity?.id ?? -1L;
        Actor son = SpecificClanManager.getChildren(emperorIdentity)
            .Select(item => item.Item2)
            .Where(identity => IsDynasticHeir(identity, emperorIdentity) && identity.actor_id != crownPrinceId)
            .OrderBy(identity => identity.rank)
            .Select(identity => identity._actor)
            .FirstOrDefault();
        if (son != null || emperorIdentity == null) return son;
        // 纯净地图下皇帝的兄弟、皇子多是虚拟族人(以前只认地图上的，王爵常年空着没人封)：
        // 照同样的先后(兄弟→皇子，长幼)挑成年的落成，不合格的并回人口
        bool VirtualDynast(PersonalClanIdentity identity, PersonalClanIdentity source) =>
            KinRoster.Available(identity) && identity.id != crownPrince && identity._specificClan != null &&
            SpecificClanManager.SameLineage(identity._specificClan, EmpireSpecificClan) && identity.CanHeir(source) &&
            identity.age >= KinRoster.AdultAge && KinRoster.KingdomOf(identity)?.GetEmpire() == this;
        IEnumerable<PersonalClanIdentity> virtualKin = KinRoster.Siblings(emperorIdentity)
            .Where(identity => VirtualDynast(identity, emperorIdentity)).OrderBy(identity => identity.rank)
            .Concat(KinRoster.Children(emperorIdentity).Where(identity => VirtualDynast(identity, emperorIdentity))
                .OrderBy(identity => identity.rank));
        Actor realized = KinRoster.RealizeFirst(virtualKin, IsAvailable, 2);
        fresh = realized != null;
        return realized;
    }

    private bool GrantLegalPeerage(Actor actor, KingdomTitle title, PersonalClanIdentity predecessor = null)
    {
        if (actor == null || title == null || GetLandedLegalTitleKingdom(title) != null ||
            GetLivingLegalPeerageHolder(title.id) != null) return false;
        bool isRoyal = actor.GetSpecificClan() != null && SpecificClanManager.SameLineage(actor.GetSpecificClan(), EmpireSpecificClan);
        if (!isRoyal) return false;
        if (!AssignLegalPeerage(actor, title, "default_peerages_2", PeeragesLevel.peerages_2,
                predecessor == null ? 10 : 0)) return false;
        if (predecessor == null)
            TranslateHelper.LogPeerageGranted(actor, this, actor.GetPeerageDisplayName());
        else
            TranslateHelper.LogPeerageInherited(actor, this, actor.GetPeerageDisplayName(), predecessor,
                predecessor.actor_id, predecessor.name);
        return true;
    }

    private bool AssignLegalPeerage(Actor actor, KingdomTitle title, string peerageKey,
        PeeragesLevel peeragesLevel, int mandateChange, bool relocate = true)
    {
        if (actor == null || title == null || GetLandedLegalTitleKingdom(title) != null ||
            GetLivingLegalPeerageHolder(title.id) != null || DirectPeerage.Claimant(this, title) != null) return false;
        actor.CheckSpecificClan(false);
        var actorData = actor.GetOrCreate();
        actorData.virtual_enfeoff = true;
        actorData.virtual_enfeoff_empire_id = data.id;
        actorData.virtual_enfeoff_title_id = title.id;
        actorData.virtual_enfeoff_peerage_key = peerageKey;
        actor.SetPeeragesLevel(peeragesLevel);

        data.legal_peerage_holders ??= new Dictionary<long, long>();
        data.legal_peerage_holder_identities ??= new Dictionary<long, long>();
        data.legal_peerage_types ??= new Dictionary<long, string>();
        data.legal_peerage_holders[title.id] = actor.id;
        data.legal_peerage_holder_identities[title.id] = actor.GetPersonalIdentity()?.id ?? -1L;
        data.legal_peerage_types[title.id] = peerageKey;

        City destination = title.title_capital;
        if (relocate && destination != null && !destination.isRekt() && destination.kingdom?.GetEmpire() == this)
        {
            actor.joinCity(destination);
            actor.goTo(destination._city_tile);
        }
        AddMandate(mandateChange);
        return true;
    }

    private void ProcessLegalPeerageSuccession()
    {
        data.legal_peerage_holders ??= new Dictionary<long, long>();
        data.legal_peerage_holder_identities ??= new Dictionary<long, long>();
        data.legal_peerage_types ??= new Dictionary<long, string>();
        data.legal_peerage_kingdoms ??= new Dictionary<long, long>();
        List<KingdomTitle> legalTitles = GetLegalPeerageTitles();
        foreach (KingdomTitle title in legalTitles)
        {
            Kingdom landedKingdom = GetLandedLegalTitleKingdom(title);
            if (landedKingdom != null) SynchronizeLandedLegalTitle(title, landedKingdom);
        }
        HashSet<long> validTitleIds = legalTitles.Select(title => title.id).ToHashSet();
        foreach (long obsoleteTitleId in data.legal_peerage_holders.Keys.Where(id => !validTitleIds.Contains(id)).ToList())
        {
            data.legal_peerage_holders.Remove(obsoleteTitleId);
            data.legal_peerage_holder_identities.Remove(obsoleteTitleId);
            data.legal_peerage_types.Remove(obsoleteTitleId);
            data.legal_peerage_kingdoms.Remove(obsoleteTitleId);
        }

        foreach (Actor holder in getUnits().Where(actor => actor != null && !actor.isRekt() && actor.HasVirtualEnfeoff(this)))
        {
            var holderData = holder.GetOrCreate();
            if (!validTitleIds.Contains(holderData.virtual_enfeoff_title_id)) continue;
            if (string.IsNullOrWhiteSpace(holderData.virtual_enfeoff_peerage_key)) holder.GetPeerageDisplayName();
            data.legal_peerage_holders[holderData.virtual_enfeoff_title_id] = holder.id;
            data.legal_peerage_holder_identities[holderData.virtual_enfeoff_title_id] = holder.GetPersonalIdentity()?.id ?? -1L;
            data.legal_peerage_types[holderData.virtual_enfeoff_title_id] = holderData.virtual_enfeoff_peerage_key;
        }

        foreach (KingdomTitle title in legalTitles)
        {
            // 皇帝名下的(按人认，皇帝没有实体也算，见 TitleHolders)
            if (!KingdomRulers.Active
                    ? Emperor != null && title.owner == Emperor && Emperor.GetOwnedTitle()?.Contains(title.id) == true
                    : TitleHolders.Owns(EmperorPerson, title)) continue;
            if (GetLandedLegalTitleKingdom(title) != null) continue;
            if (GetLivingLegalPeerageHolder(title.id) != null || DirectPeerage.Claimant(this, title) != null) continue;
            // New legal titles have no saved holder/type yet. They are royal peerages by default;
            // non-royal dukedoms keep their separate powerful-minister succession rules.
            if (data.legal_peerage_types.TryGetValue(title.id, out string peerageType) &&
                peerageType != "default_peerages_2") continue;
            Actor successor = GetLegalPeerageCandidate(title, out PersonalClanIdentity predecessor, out bool fresh);
            // 支系承袭(有前任藩王)要过一遍册封判定：封国势大时是请封/自立，朝廷可能驳回改立(改立的人选驳回时才找)
            if (successor != null && predecessor != null)
            {
                Actor branchHeir = successor;
                long branchHeirId = successor.id;
                bool crownFresh = false;
                successor = VassalInvestitureService.ResolveVirtualSuccession(this, title, successor, () =>
                {
                    Actor crown = GetLegalPeerageCrownCandidate(out bool realized, branchHeirId);
                    crownFresh = realized;
                    return crown;
                }, ref predecessor);
                // 驳回改立了别人：为原嗣君刚落成的并回人口
                if (successor != branchHeir)
                {
                    PersonRef.Release(branchHeir, fresh);
                    fresh = crownFresh;
                }
            }
            // 王爵没授出：为这次承袭、受封刚落成的并回人口
            if (successor != null && !GrantLegalPeerage(successor, title, predecessor)) PersonRef.Release(successor, fresh);
        }
    }

    public void AutoEnfeoff()
    {
        Kingdom coreKingdom = CoreKingdom;
        if (data == null || coreKingdom == null || coreKingdom.isRekt()) return;
        if (AdministrationReorganizationSystem.IsRunning(this)) return;
        // 战时照样划分，只跳过前线的城、战时代管的城(见 EnfeoffmentHelper.DeferCity)；跳过了就挂起，
        // 下一趟(每月一次，见 ProcessTerritorialAcquisitionEnfeoff)离了前线再划
        bool atWar = HasTerritorialWar();
        data.territorial_enfeoff_pending = false;
        int moves = _partitionMoves;
        Regime regime = coreKingdom.GetRegime();
        if (regime == null) return;
        // 穿越政体不分封：共同纲领以前执委会直辖，以后只划大区
        if (regime.type == RegimeType.Transmigrant && !TransmigrantSystem.Partitions(this)) return;

        // LvLing's unlanded peerages do not replace its territorial circuits.
        if (regime?.type == RegimeType.LvLing)
        {
            AutoEstablishLvLingAdministrativeDivisions(atWar);
            RedrawAfterPartition(atWar, moves);
            return;
        }
        if (regime != null && regime.enfeoff_virtual_only)
        {
            data.last_legal_peerage_timestamp = -1L;
            return;
        }
        // 西方中央集权君主制/神权国家：新得的土地不再分封，改设辖区/教区；游牧要施行了行省制度、古典共和要施行了元首制才设行省
        // 幕府：打下的地设天领，由奉行直辖(以前从不生成天领)
        bool provinces = RegimeSupportsProvince(regime) && (regime.type != RegimeType.YouMu || IsNomadProvincial() || CompositeEmpireService.NomadConquest(this)) &&
                         (regime.type != RegimeType.ClassicalRepublic || IsPrincipate()) || regime.type == RegimeType.Bakufu ||
                         regime.type == RegimeType.Transmigrant;
        AutoEstablishTerritorialDivisions(regime, provinces || IsWesternCentralized(), atWar);
        RedrawAfterPartition(atWar, moves);
    }

    // 划分时城易主的次数，用来判断这趟有没有动过版图
    private int _partitionMoves;

    // 每月都会再来一趟：这趟没有城易主就不重画地图(以前太平时不论动没动都整张重画，帝国一多，每月十几次)
    private void RedrawAfterPartition(bool atWar, int movesBefore)
    {
        if (_partitionMoves != movesBefore) World.world.zone_calculator.dirtyAndClear();
    }

    // 这趟划分要跳过的城(见 EnfeoffmentHelper.DeferCity)；跳过了就挂起，等下一趟
    private bool DeferPartition(City city, bool atWar)
    {
        if (!EnfeoffmentHelper.DeferCity(city, CoreKingdom, atWar)) return false;
        data.territorial_enfeoff_pending = true;
        return true;
    }

    private void ProcessTerritorialAcquisitionEnfeoff()
    {
        if (data == null || CoreKingdom?.cities == null || World.world == null) return;
        double now = World.world.getCurWorldTime();
        if (data.last_auto_enfeoff_check_timestamp >= 0 &&
            Date.getMonthsSince(data.last_auto_enfeoff_check_timestamp) < 1) return;
        data.last_auto_enfeoff_check_timestamp = now;
        // 以前帝国里任何一国有敌人就整个挂起，常年打仗的帝国打下的地从来划不出去。现在战时照样处理，
        // 只是前线的城、战时代管的城先不动(见 AutoEnfeoff、EnfeoffmentHelper.DeferCity)
        bool atWar = HasTerritorialWar();

        FeudalConquestService.ProcessPeaceEnfeoff(this);
        EnfeoffmentHelper.ResumeSuccessionEnfeoff(this);
        List<City> coreCities = CoreKingdom.cities
            .Where(city => city != null && !city.isRekt() && city.kingdom == CoreKingdom).ToList();
        HashSet<long> currentCities = coreCities.Select(city => city.id).ToHashSet();
        List<KingdomTitle> completeTitles = ModClass.KINGDOM_TITLE_MANAGER
            .Where(title => title != null && !title.isRekt())
            .Where(title =>
            {
                // 在世的城都归本帝国(至少一座)：碰到一座不归的就不用往下看(以前每个帝国每月给全图每块法理各建两张表)
                bool any = false;
                foreach (City city in title.getCities())
                {
                    if (city == null || city.isRekt()) continue;
                    if (city.kingdom?.GetEmpire() != this) return false;
                    any = true;
                }
                return any;
            }).ToList();
        HashSet<long> currentCompleteTitles = completeTitles.Select(title => title.id).ToHashSet();

        data.auto_enfeoff_observed_city_ids ??= new List<long>();
        data.auto_enfeoff_observed_title_ids ??= new List<long>();
        if (!data.auto_enfeoff_tracking_initialized)
        {
            data.auto_enfeoff_observed_city_ids = currentCities.OrderBy(id => id).ToList();
            data.auto_enfeoff_observed_title_ids = currentCompleteTitles.OrderBy(id => id).ToList();
            data.auto_enfeoff_tracking_initialized = true;
            if (data.territorial_enfeoff_pending) AutoEnfeoff();
            return;
        }

        bool acquiredCity = currentCities.Except(data.auto_enfeoff_observed_city_ids).Any();
        bool completedTitle = currentCompleteTitles.Except(data.auto_enfeoff_observed_title_ids).Any();
        // 新得的城、新凑齐的法理还在前线(或战时代管)的不记作已见：离了前线，下一趟照样当新得的地处理
        HashSet<long> seenCities = data.auto_enfeoff_observed_city_ids.ToHashSet();
        HashSet<long> seenTitles = data.auto_enfeoff_observed_title_ids.ToHashSet();
        HashSet<long> deferredCities = coreCities
            .Where(city => !seenCities.Contains(city.id) && EnfeoffmentHelper.DeferCity(city, CoreKingdom, atWar))
            .Select(city => city.id).ToHashSet();
        HashSet<long> deferredTitles = completeTitles
            .Where(title => !seenTitles.Contains(title.id) && EnfeoffmentHelper.TitleDeferred(title, CoreKingdom, atWar))
            .Select(title => title.id).ToHashSet();
        if (deferredCities.Count > 0 || deferredTitles.Count > 0) data.territorial_enfeoff_pending = true;
        data.auto_enfeoff_observed_city_ids = currentCities.Where(id => !deferredCities.Contains(id))
            .OrderBy(id => id).ToList();
        data.auto_enfeoff_observed_title_ids = currentCompleteTitles.Where(id => !deferredTitles.Contains(id))
            .OrderBy(id => id).ToList();
        // 郡县制/中央集权/神权国家：核心王国除开国法理外还直辖别的法理时，一律划出行政区(同"普天之下")
        if (data.territorial_enfeoff_pending || acquiredCity || completedTitle || HoldsExtraDirectTitles())
            using (FrameProfiler.Measure("帝国·划分封授")) AutoEnfeoff();
    }

    public bool HasTerritorialWar() => kingdoms_list.Any(kingdom => kingdom != null && !kingdom.isRekt() && kingdom.hasEnemies());

    private bool HoldsExtraDirectTitles()
    {
        HashSet<long> protectedCities = GetProtectedDirectCityIds();
        return CoreKingdom.cities.Any(city => IsDirectPartitionCandidate(city, protectedCities) &&
                                              city.hasTitle() && city.GetTitle() is { } title && !title.isRekt());
    }

    private void AutoEstablishLvLingAdministrativeDivisions(bool atWar)
    {
        AutoEstablishTerritorialDivisions(CoreKingdom?.GetRegime(), createAdministration: true, atWar);
    }

    private void AutoEstablishTerritorialDivisions(Regime regime, bool createAdministration, bool atWar)
    {
        Kingdom coreKingdom = CoreKingdom;
        if (regime == null || coreKingdom?.cities == null || coreKingdom.cities.Count == 0) return;

        HashSet<long> protectedCities = GetProtectedDirectCityIds();
        List<KingdomTitle> titles = coreKingdom.cities.ToList()
            .Where(city => IsDirectPartitionCandidate(city, protectedCities) && city.hasTitle())
            .Select(city => city.GetTitle())
            .Where(title => title != null && !title.isRekt())
            .Distinct().OrderBy(title => title.id).ToList();
        titles = PartitionBatch(regime, titles);

        // Existing grants are authoritative. Complete their de jure territory before creating anything new.
        foreach (KingdomTitle title in titles)
        {
            List<Kingdom> existingPartitions = FindExistingTitlePartitions(title);
            if (existingPartitions.Count > 0)
                CompleteTitlePartition(title, existingPartitions, protectedCities, atWar);
        }

        foreach (KingdomTitle title in titles)
        {
            if (!GetPartitionTitleCities(title)
                    .Any(city => IsDirectPartitionCandidate(city, protectedCities))) continue;

            List<Kingdom> existingPartitions = FindExistingTitlePartitions(title);
            // 没有现成的行政区、封国可归的城：新设一片。已有行政区的治所都隔着长城的(见 FrontierWalls)，行政区也在长城这边另设一片、共用这个法理
            List<City> region = GetPartitionTitleCities(title)
                .Where(city => IsDirectPartitionCandidate(city, protectedCities) &&
                               (existingPartitions.Count == 0 || existingPartitions.All(partition => partition.capital != null &&
                                   GeneralSystems.WorldMap.FrontierWalls.Separates(city, partition.capital)))).ToList();
            if (region.Count > 0)
            {
                Regime partitionRegime = regime;
                bool partitionAsAdministration = createAdministration;
                string titleCulture = CultureService.GetEffectiveTitleCulture(title);
                if (CompositeEmpireService.IsComposite(this) &&
                    CompositeEmpireService.TryGetCultureRegime(titleCulture, out _, out Regime localRegime))
                {
                    partitionRegime = localRegime;
                    partitionAsAdministration = RegimeSupportsProvince(localRegime);
                }
                // 行省为主也有封授：元首制的异族边地立附庸王国、集权君主制给亲王封地(见 PartialEnfeoffment)
                Actor grantee = null;
                if (partitionAsAdministration && existingPartitions.Count == 0 &&
                    PartialEnfeoffment.TryPick(this, title, region, ref partitionRegime, out grantee))
                    partitionAsAdministration = false;
                // 行政区不跨长城：先设法理首府那边的一片，长城那边的下一趟另设(封国照旧整片法理一起封)
                if (partitionAsAdministration)
                {
                    region = GeneralSystems.WorldMap.FrontierWalls.Split(region.OrderBy(city => city == title.title_capital ? 0 : 1)).First();
                    // 先归现成的省：跟这块法理最亲的那个；都不亲、或那个省满了才另设(见 ProvinceLayoutSystem)
                    Kingdom host;
                    using (FrameProfiler.Measure("帝国·划分·归省")) host = ProvinceLayoutSystem.HostFor(this, region, title, atWar);
                    if (host != null)
                    {
                        JoinProvince(region, host, atWar);
                        continue;
                    }
                }
                // 新设的行政区、封国以整片法理为单位：还有城在前线就整片等下一趟，免得治所落到别的城上
                Kingdom created = null;
                if ((existingPartitions.Count == 0 || partitionAsAdministration) && !region.Any(city => DeferPartition(city, atWar)))
                {
                    using (FrameProfiler.Measure("帝国·划分·新设"))
                        created = CreateTerritorialPartition(region, title, partitionRegime,
                            partitionAsAdministration, grantee);
                    if (created != null) existingPartitions.Add(created);
                    if (created != null && grantee != null) PartialEnfeoffment.MarkGranted(this, created);
                }
                // 挑中的宗王没封成(这片等下一趟、立国不成)：为这次分封刚落成的并回人口
                if (grantee != null && created == null) PartialEnfeoffment.Unused(grantee);
            }
            if (existingPartitions.Count > 0)
                CompleteTitlePartition(title, existingPartitions, protectedCities, atWar);
        }

        AutoEstablishUntitledExclaveDivisions(regime, createAdministration, protectedCities, atWar);
    }

    // 现代国家以前从不划省(partition_conquests 关着)，旧档里中央直辖几百城、几十块法理：每月只划几块，不在一帧里全设出来。
    // 从上回划到的那块接着往下轮，划不动的(前线、设不成)不会一直占着位子
    private const int ModernTitlesPerPass = 4;
    private long _partitionCursor = -1L;

    private List<KingdomTitle> PartitionBatch(Regime regime, List<KingdomTitle> titles)
    {
        if (regime.type != RegimeType.Modern || titles.Count <= ModernTitlesPerPass) return titles;
        data.territorial_enfeoff_pending = true;
        List<KingdomTitle> batch = titles.Where(title => title.id > _partitionCursor)
            .Concat(titles.Where(title => title.id <= _partitionCursor)).Take(ModernTitlesPerPass).ToList();
        _partitionCursor = batch[batch.Count - 1].id;
        return batch;
    }

    // 一片直辖的城并进现成的省；前线的先留着，等下一趟
    private void JoinProvince(List<City> region, Kingdom host, bool atWar)
    {
        foreach (City city in region)
        {
            if (DeferPartition(city, atWar)) continue;
            city.joinAnotherKingdom(host);
            if (city.kingdom == host) _partitionMoves++;
        }
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(host);
        ProvinceLayoutSystem.RefreshLead(this, host);
    }

    public HashSet<long> GetProtectedDirectCityIds()
    {
        var protectedCities = new HashSet<long>();
        City capital = CoreKingdom?.capital;
        if (capital != null && !capital.isRekt()) protectedCities.Add(capital.id);

        // 开国法理和迁都后的首都法理都保留，不能只保护其中一个。
        // 游牧入主以后迁了都的除外：开国之地改设行省(见 CompositeEmpireService.DirectMainTitle)
        // 跟这两块固定成同系的也归直辖(见 ProvinceLayoutSystem.PinnedDomain)
        KingdomTitle[] seats = { CompositeEmpireService.DirectMainTitle(this), capital?.GetTitle() };
        foreach (KingdomTitle foundingTitle in seats.Concat(ProvinceLayoutSystem.PinnedDomain(this, seats)).Distinct())
        {
            if (foundingTitle == null || foundingTitle.isRekt()) continue;
            foreach (City city in GetPartitionTitleCities(foundingTitle))
                if (city != null && !city.isRekt()) protectedCities.Add(city.id);
        }
        // 八旗、开局定下朝廷的征服王朝：本族老家留作直辖(见 CompositeEmpireService.HomelandCulture)
        string homeland = CompositeEmpireService.HomelandCulture(this);
        if (homeland != null && CoreKingdom?.cities != null)
            foreach (City city in CoreKingdom.cities)
                if (CompositeEmpireService.IsHomeland(city, homeland)) protectedCities.Add(city.id);
        return protectedCities;
    }

    private bool IsDirectPartitionCandidate(City city, HashSet<long> protectedCities)
    {
        return city != null && !city.isRekt() && city.kingdom == CoreKingdom &&
               !EnfeoffmentHelper.IsRealmCapital(city) &&
               (protectedCities == null || !protectedCities.Contains(city.id));
    }

    private static List<City> GetPartitionTitleCities(KingdomTitle title)
    {
        if (title == null || title.isRekt()) return new List<City>();
        return (title.getCities() ?? Enumerable.Empty<City>())
            .Where(city => city != null && !city.isRekt()).Distinct().ToList();
    }

    private List<Kingdom> FindExistingTitlePartitions(KingdomTitle title)
    {
        var result = KingdomTitleRelationResolver.FindCurrentAdministrations(title)
            .Where(IsValidTerritorialPartition).ToList();
        Kingdom landed = GetLandedLegalTitleKingdom(title);
        // 现代国家只把城划给省、州：有自己法理的成员(自治领之类)不是行政区，不拿中央的城去补它
        if (IsValidTerritorialPartition(landed) && !result.Contains(landed) &&
            (CoreKingdom?.GetRegime()?.type != RegimeType.Modern || landed.IsAdministrativeKingdomType())) result.Add(landed);
        return result.OrderBy(kingdom => kingdom.id).ToList();
    }

    private bool IsValidTerritorialPartition(Kingdom kingdom)
    {
        return kingdom != null && !kingdom.isRekt() && kingdom != CoreKingdom &&
               !AncientWarfareCompatibility.Owns(kingdom) && kingdom.GetEmpire() == this;
    }

    private void CompleteTitlePartition(KingdomTitle title, List<Kingdom> targets,
        HashSet<long> protectedCities, bool atWar)
    {
        targets = targets?.Where(IsValidTerritorialPartition)
            .Where(target => !atWar || !EnfeoffmentHelper.Contested(target, CoreKingdom))
            .Distinct().ToList() ?? new List<Kingdom>();
        if (targets.Count == 0) return;

        foreach (City city in GetPartitionTitleCities(title))
        {
            if (city == null || city.isRekt() || protectedCities.Contains(city.id) ||
                targets.Contains(city.kingdom)) continue;
            Kingdom target = SelectNearestPartition(city, targets);
            if (target == null || !CanTransferPartitionCity(city, target)) continue;
            // 已设的行政区、封国补齐法理：前线的城先留在原处
            if (DeferPartition(city, atWar)) continue;
            city.joinAnotherKingdom(target);
            if (city.kingdom == target) _partitionMoves++;
        }
        foreach (Kingdom target in targets)
            EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(target);
        title.RefreshAdministrativeDivisionNames();
    }

    // 治所隔着长城的行政区不归(见 FrontierWalls)：长城那边的城不并进这一侧的行政区
    private static Kingdom SelectNearestPartition(City city, List<Kingdom> targets)
    {
        if (city == null || targets == null) return null;
        return targets.Where(target => target?.capital != null && !target.capital.isRekt() &&
                                       !GeneralSystems.WorldMap.FrontierWalls.Separates(city, target.capital))
            .OrderBy(target => Vector2.Distance(city.city_center, target.capital.city_center))
            .ThenBy(target => target.id).FirstOrDefault();
    }

    private bool CanTransferPartitionCity(City city, Kingdom target)
    {
        Kingdom source = city?.kingdom;
        if (source == null || target == null || source == target || EnfeoffmentHelper.IsRealmCapital(city)) return false;
        // 推恩分出来、改设郡县的城不再还给封国(见 CityPeerageSystem)
        if (CityPeerageSystem.Of(city) != null && !target.IsAdministrativeKingdomType()) return false;
        if (source == CoreKingdom) return true;
        if (source.GetEmpire() != this || AncientWarfareCompatibility.Owns(source)) return false;
        // 省不照法理补齐：一块法理分在两个省里不算错，要动省界走改划(见 ProvinceLayoutSystem)
        if (source.IsAdministrativeKingdomType() && target.IsAdministrativeKingdomType()) return false;
        // 郡国并行：郡的土地不能被分封出去
        if (source.GetKingdomType() == KingdomType.ZhouFeudalism_jun) return false;
        Regime sourceRegime = source.GetRegime();
        if (sourceRegime == null || sourceRegime.IsAllowDiplomacy()) return false;
        KingdomOpinion opinion = World.world?.diplomacy?.getOpinion(source, CoreKingdom);
        return opinion != null && opinion.total > 0;
    }

    // grantee：指定的受封人(亲王封地、附庸王国的王，见 PartialEnfeoffment)；不合格或没给就照常挑
    private Kingdom CreateTerritorialPartition(List<City> region, KingdomTitle title, Regime regime,
        bool createAdministration, Actor grantee = null, City seat = null)
    {
        HashSet<long> protectedCities = GetProtectedDirectCityIds();
        region = region?.Where(city => IsDirectPartitionCandidate(city, protectedCities))
            .Distinct().ToList() ?? new List<City>();
        if (region.Count == 0) return null;

        City capital = seat != null && region.Contains(seat) ? seat
            : title?.title_capital != null && region.Contains(title.title_capital)
            ? title.title_capital
            : region.OrderByDescending(city => city.GetCityStrategicValue().Total)
                .ThenBy(city => city.id).First();
        bool freshGovernor = false;
        Actor governor = grantee != null && !grantee.isRekt() && grantee.isAlive() && !grantee.IsRulerPerson()
            ? grantee
            : FindPartitionGovernor(capital, regime, createAdministration, out freshGovernor);
        if (governor == null || governor.isRekt())
        {
            // 设行政区而没有合用的实体(纯净地图下的常态)：君主改纯数据的世界里由治所的城主这个人主政，
            // 没有城主就从治所人口里记一位新人，都不落成(见 KingdomFounding)；封国仍要挑得出人，没启用的照旧设不成
            if (!createAdministration || !KingdomFounding.Available(capital)) return null;
            governor = null;
        }

        Kingdom newKingdom = governor != null ? SetEnfeoff(capital, governor) : SetEnfeoff(capital, default(PersonView));
        if (newKingdom == null)
        {
            // 封国没立成：为这次分封刚落成的国君并回人口(指定的受封人由调用方处置，见 PartialEnfeoffment.Unused)
            if (governor != null) PersonRef.Release(governor, freshGovernor);
            return null;
        }
        _partitionMoves++;
        foreach (City city in region)
            if (city != capital && IsDirectPartitionCandidate(city, protectedCities)) city.joinAnotherKingdom(newKingdom);

        newKingdom.setCapital(capital);
        newKingdom.SetFiedTimestamp(World.world.getCurWorldTime());
        join(newKingdom, true, true);
        newKingdom.SetRegimeType(regime.type);
        newKingdom.LoadRegime();
        Regime localRegime = newKingdom.GetRegime();
        if (createAdministration)
        {
            localRegime?.SetAllowDiplomacy(false);
            localRegime?.SetLeaderSelectMethod(LeaderSelectMethod.Exam);
            if (regime.type == RegimeType.Modern || regime.type == RegimeType.Republic)
                localRegime?.SetAllowArmy(false);
            newKingdom.RemoveMainTitle();
            if (title != null) newKingdom.SetAdministrativeTitle(title);
        }
        else
        {
            localRegime?.SetAllowDiplomacy(true);
            localRegime?.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
            localRegime?.SetAllowSupportCenterArmy(false);
            localRegime?.SetTaxLevel(TaxLevel.Low);
            if (title != null)
            {
                // 头衔按人记(见 TitleHolders)
                TitleHolders.Grant(newKingdom.RulerPerson(), title);
                newKingdom.SetMainTitle(title);
                newKingdom.ReconcileMainTitle(new[] { title });
            }
        }

        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(newKingdom);
        WorldLog.logNewKingdom(newKingdom);
        RecordAutomaticPartition(governor, newKingdom, title, createAdministration);
        return newKingdom;
    }

    // fresh：是为这次分封刚落成的宗室虚拟族人
    private Actor FindPartitionGovernor(City capital, Regime regime, bool createAdministration, out bool fresh)
    {
        fresh = false;
        // 储君(连同剧本点名的继承人)不出去当封国国君：当了别国国君就不再是本国储君(以前清开局把储君福临封了出去，皇太极死后是豪格继位)
        long heir = CoreKingdom?.GetHeir()?.id ?? -1L;
        // 剧本继承名单按人认(没有实体的候补也认得，见 KingdomExtension.IsScriptedHeir)
        Kingdom core = CoreKingdom;
        bool IsEligible(Actor actor) => actor != null && !actor.isRekt() && actor.isActor() &&
            actor.isAlive() && actor.isAdult() && !actor.IsRulerPerson() &&
            actor.id != heir && core?.IsScriptedHeir(actor) != true &&
            actor.isUnitFitToRule();

        if (createAdministration)
        {
            // 治所的城主主政(纯净地图下多是纯数据人，见 CityLeaders)：这时落成，设不成由调用方按 fresh 并回
            Actor local = CityLeaderSummon.Take(capital, IsEligible, out fresh) ?? capital?.getUnits()?.FirstOrDefault(IsEligible);
            if (local != null) return local;
        }

        // 君主改纯数据的国里原版 king 为空、getKingClan 取不到：照王族的原版氏族(见 KingdomRulers.RoyalClanOf)。
        // 以前剧本开局按法理分封(莫卧儿十块只封出两块、日本一块没封)多半卡在这里
        Clan royalClan = CoreKingdom?.getKingClan() ??
                         (CoreKingdom != null && KingdomRulers.DataMode(CoreKingdom) ? KingdomRulers.RoyalClanOf(CoreKingdom) : null);
        Actor royal = royalClan?.getUnits()?.FirstOrDefault(IsEligible);
        if (royal != null) return royal;
        // 纯净地图下宗室多是虚拟族人(原版氏族的单位里没有)：只封宗室的政体以前常年封不出去。
        // 皇族世系里在本帝国的成年族人按亲疏(兄弟、皇子在前)、长幼挑一位落成
        if (EmpireSpecificClan != null && CityPopulationSystem.AbstractPopulationEnabled)
        {
            PersonalClanIdentity emperorIdentity = EmperorPerson.Identity;
            var near = new HashSet<long>(KinRoster.Siblings(emperorIdentity).Concat(KinRoster.Children(emperorIdentity))
                .Select(person => person.id));
            // 储君按人认(立储不落成，没有实体的储君上面按单位编号除不掉)：落成前按族谱身份除去(编号循环外取一次)
            long heirIdentity = CoreKingdom?.GetHeirPerson().Identity?.id ?? -1L;
            royal = KinRoster.RealizeFirst(KinRoster.Lineage(EmpireSpecificClan)
                .Where(person => person.age >= KinRoster.AdultAge && !person.disinherited && KinRoster.Available(person) &&
                                 person.id != heirIdentity && core?.IsScriptedHeir(person) != true &&
                                 KinRoster.KingdomOf(person)?.GetEmpire() == this)
                .OrderByDescending(person => near.Contains(person.id)).ThenByDescending(person => person.age)
                .ThenBy(person => person.id), IsEligible, 2);
            if (royal != null)
            {
                fresh = true;
                return royal;
            }
        }
        if (!createAdministration && regime?.enfeoff_only_royal == true) return null;
        Actor unit = getUnits().FirstOrDefault(IsEligible) ?? capital?.getUnits()?.FirstOrDefault(IsEligible);
        if (unit != null || createAdministration || !PureMapMode.Enabled) return unit;
        // 纯净地图下城里、帝国里几乎没有实体(第 7 期：朝堂人物都是纯数据)，封给外姓的封国以前一个人都找不到、封不出去：
        // 由治所的城主受封(这时落成，封不成由调用方按 fresh 并回)
        return CityLeaderSummon.Take(capital, IsEligible, out fresh);
    }

    private void RecordAutomaticPartition(Actor ruler, Kingdom kingdom, KingdomTitle title,
        bool administrative)
    {
        if (!administrative && ruler?.GetSpecificClan() != null && SpecificClanManager.SameLineage(ruler.GetSpecificClan(), EmpireSpecificClan))
        {
            TranslateHelper.LogPeerageGranted(ruler, this,
                (title?.data?.name ?? kingdom?.data?.name ?? "") + LM.Get("default_peerages_2"));
            return;
        }
        // 改设行政区写"设某某，以某人主政"，封给非宗室写"封某人于某某"
        string division = kingdom?.GetKingdomFullName() ?? title?.data?.name ?? "";
        new WorldLogMessage(administrative ? EmpireCraftWorldLogLibrary.empire_division_log
            : EmpireCraftWorldLogLibrary.empire_fief_grant_log, name, division, ruler?.getName() ?? LM.Get("label_none"))
        {
            location = CoreKingdom.location,
            color_special1 = CoreKingdom.getColor().getColorText(),
            color_special2 = kingdom?.getColor()?.getColorText() ?? CoreKingdom.getColor().getColorText(),
            color_special3 = ruler?.getColor()?.getColorText() ?? CoreKingdom.getColor().getColorText()
        }.RecordNationalHistoryIntoEmpire(this, ruler, kingdom);
    }

    private void AutoEstablishUntitledExclaveDivisions(Regime regime, bool createAdministration,
        HashSet<long> protectedCities, bool atWar)
    {
        var remaining = new HashSet<City>(CoreKingdom.cities.ToList().Where(city =>
            IsDirectPartitionCandidate(city, protectedCities) && !city.hasTitle() &&
            !city.IsConnectedToKingdomCapital() && !DeferPartition(city, atWar)));
        while (remaining.Count > 0)
        {
            City seed = remaining.OrderByDescending(city => city.GetCityStrategicValue().DistanceToCore)
                .ThenBy(city => city.id).First();
            var region = new List<City>();
            var queue = new Queue<City>();
            queue.Enqueue(seed);
            remaining.Remove(seed);
            while (queue.Count > 0 && region.Count < _avgCitiesPerKingdom)
            {
                City current = queue.Dequeue();
                region.Add(current);
                if (current.neighbours_cities == null) continue;
                foreach (City neighbour in current.neighbours_cities.OrderBy(city => city?.id ?? long.MaxValue))
                {
                    if (region.Count + queue.Count >= _avgCitiesPerKingdom) break;
                    if (neighbour == null || !remaining.Remove(neighbour)) continue;
                    queue.Enqueue(neighbour);
                }
            }
            CreateTerritorialPartition(region, null, regime, createAdministration);
        }
    }

    // detached：法理里隔着长城另设的那片(见 FrontierWalls)——设行政区就与法理首府那片共用这个法理，设封国就不带法理(一个法理只有一个持有国)
    public Kingdom EstablishTerritorialDivision(List<City> region, KingdomTitle title, bool detached = false)
    {
        // 战时只设不在前线的城，前线的留在核心直辖、挂起待下一趟(见 AutoEnfeoff)
        region = WithoutDeferred(region);
        if (region.Count == 0) return null;
        var regime = CoreKingdom?.GetRegime();
        if (regime == null) return null;
        bool administration = RegimeSupportsProvince(regime) || GraceEdictService.IsCommanderyKingdomActive(this) ||
            IsWesternCentralized() || regime.type == RegimeType.Modern || regime.type == RegimeType.Republic;
        Kingdom legalHolder = title?.FindRealmTitleHolder();
        if (!administration && (detached || legalHolder != null && legalHolder.GetEmpire() != this)) title = null;
        return CreateTerritorialPartition(region, title, regime, administration);
    }

    // 把一片已收归核心王国的城市设为行政区(郡县)；title 不为空时由该行政区接管这个法理。
    // 政体不支持行政区时返回 null，城市留在核心王国直辖。scripted：剧本开局照史实设(见 WorldMapScenario.Divide)，
    // 战时前线的城也一起划进去(开局就在打仗的帝国，前线的城以前全留在了直辖)
    // seat：剧本照史料指定的治所城(见 WorldMapScenario.Divide、WorldMapDivision.capital)；不给照法理首府、战略价值挑
    public Kingdom EstablishAdministrativeDivision(List<City> region, KingdomTitle title, bool scripted = false, City seat = null)
    {
        region = scripted ? region?.Where(city => city != null).ToList() ?? new List<City>() : WithoutDeferred(region);
        if (region.Count == 0) return null;
        if (!SupportsAdministration()) return null;
        return CreateTerritorialPartition(region, title, CoreKingdom.GetRegime(), createAdministration: true, seat: seat);
    }

    // 设得了行政区的政体：有行政区类型的；施行了郡国并行的分封制可以设郡；西方中央集权。别的(比如还是分封制)城市就留在王畿直辖
    public bool SupportsAdministration() => CoreKingdom?.GetRegime() is { } regime &&
        (RegimeSupportsProvince(regime) || GraceEdictService.IsCommanderyKingdomActive(this) || IsWesternCentralized());

    // 已收归核心王国的城改设郡县：这个法理已有行政区的并进最近的一处，没有的归最亲的省(见 ProvinceLayoutSystem)，
    // 都不亲的合起来新设。返回所归的行政区(留在直辖的返回 null)
    public Kingdom SettleAdministration(List<City> region, KingdomTitle title)
    {
        List<Kingdom> existing = KingdomTitleRelationResolver.FindCurrentAdministrations(title).Where(IsValidTerritorialPartition).ToList();
        var rest = new List<City>();
        Kingdom joined = null;
        foreach (City city in WithoutDeferred(region))
        {
            Kingdom target = SelectNearestPartition(city, existing);
            if (target == null) rest.Add(city);
            else city.joinAnotherKingdom(joined = target);
        }
        if (rest.Count > 0 && ProvinceLayoutSystem.HostFor(this, rest, title, HasTerritorialWar()) is Kingdom host)
        {
            foreach (City city in rest) city.joinAnotherKingdom(host);
            rest.Clear();
            joined ??= host;
        }
        if (joined != null) EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(joined);
        return rest.Count > 0 ? EstablishAdministrativeDivision(rest, title) ?? joined : joined;
    }

    private List<City> WithoutDeferred(List<City> region)
    {
        bool atWar = HasTerritorialWar();
        return region?.Where(city => city != null && !DeferPartition(city, atWar)).ToList() ?? new List<City>();
    }

    // 西方封建制具备制度特性 direct_administration(中央集权君主制、神权国家等)后设辖区/教区
    // 游牧施行了"行省制度"(用户 2026-10-19 选"补……游牧行省"；以前这一步只解锁设置行政区，打下的地照旧分给宗王)
    public bool IsNomadProvincial() =>
        CoreKingdom?.GetRegime()?.type == RegimeType.YouMu &&
        InstitutionSystem.HasFeature(this, InstitutionFeatures.ProvincialAdministration);

    // 古典共和施行了"元首制"(用户 2026-10-19 选"补罗马元首制"；以前城邦共和直接封建化，没有元首、没有行省)：
    // 元首在家族里相传(见 OfficeSelector)，核心打下的城不再分成自治城邦，设行省派总督(见 CityStateService)
    public bool IsPrincipate() =>
        CoreKingdom?.GetRegime()?.type == RegimeType.ClassicalRepublic &&
        InstitutionSystem.HasFeature(this, InstitutionFeatures.Principate);

    public bool IsWesternCentralized() =>
        CoreKingdom?.GetRegime()?.type == RegimeType.Feudalism &&
        InstitutionSystem.HasFeature(this, InstitutionFeatures.DirectAdministration);

    private static bool RegimeSupportsProvince(Regime regime)
    {
        if (regime?.type == RegimeType.LvLing) return true;
        return regime?.bureau_config?.kingdoms?.Keys.Any(type =>
            type.ToString().EndsWith("_province", StringComparison.OrdinalIgnoreCase)) == true;
    }


    // 不要实体的分封/设行政区(君主改纯数据的世界，见 KingdomFounding)：受封的人不落成，国官职任上他。
    // founder 不给(default)：治所的城主，没有就从治所人口里记一位新人
    public Kingdom SetEnfeoff(City capital, PersonView founder)
    {
        if (founder.Body != null) return SetEnfeoff(capital, founder.Body);
        Kingdom pKingdom = capital?.kingdom;
        if (pKingdom == null || pKingdom.asset == null || capital.isRekt() ||
            EnfeoffmentHelper.IsRealmCapital(capital) || !KingdomFounding.Available(capital)) return null;
        founder = KingdomFounding.PickFounder(capital, founder);
        if (!founder.Exists) return null;
        capital.removeFromCurrentKingdom();
        capital.removeLeader();
        // 受封的原是别城的城主：那城的城主之位也空出来，不兼着当国君
        City formerSeat = CityLeaders.CityOf(founder);
        if (formerSeat != null && formerSeat != capital) CityLeaders.Vacate(formerSeat);
        Kingdom kingdom = KingdomFounding.NewRealm(founder, capital, null, pKingdom, log: false);
        if (kingdom == null)
        {
            // 立不成：城还回原主(不留没有王国的孤城)
            capital.setKingdom(pKingdom);
            return null;
        }
        kingdom.copyMetasFromOtherKingdom(pKingdom);
        kingdom.updateColor(pKingdom.getColor());
        capital.newForceKingdomEvent(capital.units, capital._boats, kingdom, null);
        capital.setKingdom(kingdom);
        capital.switchedKingdom();
        kingdom.setCityMetas(capital);
        if (kingdom.capital == null) kingdom.setCapital(capital);
        KingdomFounding.Crown(kingdom, founder, capital);
        RealmLedger.OnFounded(kingdom, pKingdom, enfeoffed: true);
        World.world.zone_calculator.dirtyAndClear();
        return kingdom;
    }

    public Kingdom SetEnfeoff(City capital, Actor king)
    {
        Kingdom pKingdom = capital?.kingdom;
        // 先校验再拆城：拆完城后建国失败，城市会变成没有王国的孤城
        if (pKingdom == null || pKingdom.asset == null || capital.isRekt() ||
            EnfeoffmentHelper.IsRealmCapital(capital) || !king.CanFoundCivKingdom()) return null;
        king.ClearDisposedKingdom();
        capital.removeFromCurrentKingdom();
        capital.removeLeader();
        // 受封的原是别城的城主(纯净地图下按城官职认)：那城的城主之位也空出来，不兼着当国君
        CityLeaderSummon.StepDown(king);
        // 受封者的就任推迟到城挂上之后(见 KingdomRulers.NewCivRealm)：那时才定都、就任，人搬到封国都城——
        // 以前原版一建出国对象就 setKing，新国还没有城，从京城落成的宗室并回后仍住在京城。
        // 城挂上新国之前半路抛错的把城还回去(见 KingdomFounding.Restore)
        Kingdom kingdom = null;
        try
        {
            kingdom = KingdomRulers.NewCivRealm(king, log: false);
            kingdom.copyMetasFromOtherKingdom(pKingdom);
            kingdom.updateColor(pKingdom.getColor());
            capital.newForceKingdomEvent(base.units, capital._boats, kingdom, null);
            capital.setKingdom(kingdom);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 分封：{capital.data?.name} 立国半路出错，城还给 {pKingdom.data?.name}：{exception}");
            KingdomFounding.Restore(capital, pKingdom, kingdom, king);
            return null;
        }
        capital.switchedKingdom();
        kingdom.setCityMetas(capital);
        KingdomRulers.CompleteFounding(kingdom, capital);
        RealmLedger.OnFounded(kingdom, pKingdom, enfeoffed: true);
        World.world.zone_calculator.dirtyAndClear();
        return kingdom;
    }

    public void SelectAndInspect()
    {
        EmpireCraftMetaTypeLibrary.selected_empire = this;
        SelectedMetas.selected_kingdom = CoreKingdom;
        ScrollWindow.showWindow(nameof(EmpireWindow));
    }

    public override Actor getRandomUnit()
    {
        return this.kingdoms_list.GetRandom<Kingdom>().getRandomUnit();
    }

    public Sprite GetBackgroundSprite()
    {
        return World.world.alliances.getBackgroundsList()[this.data.banner_background_id];
    }

    public Sprite GetIconSprite()
    {
        return CoreKingdom.getSpriteIcon();
    }
    
    public bool isRekt()
    {
        return IsArchived()||!isAlive();
    }

    public override void Dispose()
    {
        this.kingdoms_list.Clear();
        this.kingdoms_hashset.Clear();
        this.given_Kingdoms.Clear();
        this.taken_Kingdoms.Clear();
        this.cities_list.Clear();
        this.CoreKingdom = null;
        if (!ModClass.ALL_HISTORY_DATA.ContainsKey(this.data.id))
        {
            ModClass.ALL_HISTORY_DATA.Add(this.data.id, this.data.history);
        }
        LogService.LogInfo("清空");
    }
}
