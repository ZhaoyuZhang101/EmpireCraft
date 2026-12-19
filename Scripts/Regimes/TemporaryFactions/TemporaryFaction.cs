using EmpireCraft.Scripts.System;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions;
[JsonConverter(typeof(TemporaryFactionConverter))]
public abstract class TemporaryFaction
{
    [JsonIgnore]
    public TemporaryFactionType type => ResolveType(GetType().Name);

    internal static TemporaryFactionType ResolveType(string name)
    {
        string key = name.StartsWith("KingdomMind_", StringComparison.Ordinal)
            ? "国_" + name.Substring("KingdomMind_".Length)
            : name.StartsWith("TempFac_", StringComparison.Ordinal) ? name.Substring("TempFac_".Length)
                : name.Split('_').Last();
        return Enum.TryParse(key, out TemporaryFactionType result) ? result : default;
    }

    public int Acc = 0;
    public bool Hide = false;
    public bool Active = true;
    public int CountDown = 0;
    // 施行经费(见 ClaimTuning)：朝廷推动的由国库出，地方推动的由该地出
    public virtual int Budget => ClaimTuning.Cost(GetEmpire(), type, IsLocallyPushed ? GetKingdom() : null);
    // 本轮经费是否已付、付了多少(没推进就作罢的退回)
    public bool BudgetPaid;
    public int PaidBudget;
    public List<long>  kingdoms = new List<long>();
    public string factionID = "";
    public bool ShowAsPlot = false;
    [JsonIgnore] 
    public AdvancedButton hideButton;
    [JsonIgnore] 
    public AdvancedButton localPushButton;
    [JsonIgnore] 
    public AdvancedButton activeButton;
    [JsonIgnore] 
    public AdvancedButton showButton;
    public long EmpireID = -1L;
    public long KingdomID = -1L;
    public long TargetID = -1L;
    public bool canBePushByLocal = false;
    public MetaType pusherType = MetaType.None;
    public MetaType TargetType = MetaType.None;
    // 神力指定的目标(用户 2026-11-11 "这里在发起诉求时应该给个目标""比如兴兵讨伐")：从派系窗口发起时选的目标另存一份。
    // 目标本来由朝廷自己挑(各决议的 CheckCondition)，从上奏到施行其间界面与 AI 每查一次条件就重挑一回；指定了的，重挑时照它
    // (见 PickRuleTarget)。施行完(End)、奏议没施行就收场(CourtSystem.Close)、议案没通过(CourtSystem.GodPropose)时清掉
    public long DesignatedID = -1L;
    public MetaType DesignatedType = MetaType.None;
    [JsonIgnore]
    public bool HasDesignated => DesignatedType != MetaType.None && DesignatedID >= 0;
    [JsonIgnore]
    public FixedFaction ProposerFaction => GetFaction();
    [JsonIgnore]
    public bool IsLocallyPushed => pusherType == MetaType.Kingdom && KingdomID > 0;
    [JsonIgnore]
    public Empire Empire => GetEmpire();
    public float progress = 0;
    public float progressMax = 60;
    [JsonIgnore]
    public float acceleration => (GetEmpire()?.data.additions.cabinet_acc??0)+(GetEmpire()?.data.additions.addition[OfficerPowerType.审核]??0)+Acc;
    private bool started = false;
    public double timestamp = -1L;
    public double countDownTimestamp = -1L;
    [JsonProperty("started")]
    public bool StartedState
    {
        get => started;
        set => started = value;
    }
    [JsonIgnore]
    public virtual bool RequireCrimeTarget => false;
    [JsonIgnore]
    public virtual bool RequireRenown => false;
    // Public reform campaigns keep their own eligibility checks outside the cabinet.
    public virtual bool CanProceedOutsideGovernment => false;
    [JsonIgnore]
    public string CompletionOutcome { get; protected set; }
    // 本轮是否真的执行了(进度满或谋划完成)；End 时记入 LastRunCompleted，朝堂据此结算奏议
    [Newtonsoft.Json.JsonIgnore] public bool ExecutedThisRun;
    [Newtonsoft.Json.JsonIgnore] public bool LastRunCompleted;

    // 执行诉求的统一入口(进度推满、谋划完成都走这里)
    public void RunExecute()
    {
        ExecutedThisRun = true;
        PresentFoldedTarget();
        Execute();
        if (CooldownYears > 0) MarkDone();
    }

    // 施行后隔几年才能再提(0 = 不限)；各议题自己声明，CheckCondition 里用 OffCooldown 判断
    [JsonIgnore]
    public virtual int CooldownYears => 0;

    public bool OffCooldown()
    {
        Empire empire = GetEmpire();
        if (CooldownYears <= 0 || empire?.data?.claim_done_at == null || World.world == null) return true;
        return !empire.data.claim_done_at.TryGetValue(type.ToString(), out double at) || at > World.world.getCurWorldTime() ||
               Date.getYearsSince(at) >= CooldownYears;
    }

    private void MarkDone()
    {
        Empire empire = GetEmpire();
        if (empire?.data == null || World.world == null) return;
        empire.data.claim_done_at ??= new Dictionary<string, double>();
        empire.data.claim_done_at[type.ToString()] = World.world.getCurWorldTime();
    }
    public virtual float RequireRenownMultiplier => 1f;

    public bool OwnEnoughRenown(Kingdom target)
    {
        // 皇帝、对方国君的名望按人读(没有实体的也有名望，见 KingdomRulers)
        float own = GetEmpire().EmperorPerson.Renown;
        if (own == 0f) return false;
        return own > target.RulerPerson().Renown * RequireRenownMultiplier;
    }
    public void CopyRuntimeStateFrom(TemporaryFaction other)
    {
        if (other == null) return;

        Acc = other.Acc;
        Hide = other.Hide;
        Active = other.Active;
        CountDown = other.CountDown;
        kingdoms = other.kingdoms != null ? new List<long>(other.kingdoms) : new List<long>();
        factionID = other.factionID;
        ShowAsPlot = other.ShowAsPlot;
        EmpireID = other.EmpireID;
        KingdomID = other.KingdomID;
        TargetID = other.TargetID;
        canBePushByLocal = other.canBePushByLocal;
        pusherType = other.pusherType;
        TargetType = other.TargetType;
        DesignatedID = other.DesignatedID;
        DesignatedType = other.DesignatedType;
        progress = other.progress;
        progressMax = other.progressMax;
        BudgetPaid = other.BudgetPaid;
        PaidBudget = other.PaidBudget;
        StartedState = other.StartedState;
        timestamp = other.timestamp;
        countDownTimestamp = other.countDownTimestamp;
    }
    public virtual void Init(FixedFaction faction)
    {
        factionID = faction.GetID();
        EmpireID    = faction.EmpireId;
        progressMax = ClaimTuning.Duration(type);
        if (timestamp < 0) timestamp = World.world.getCurWorldTime();
        kingdoms ??= new List<long>();
        if (countDownTimestamp < 0) countDownTimestamp = World.world.getCurWorldTime();
    }
    public abstract TemporaryFaction Clone(FixedFaction faction);
    public bool IsNeedToCountDown()
    {
        if (Date.getYearsSince(countDownTimestamp) > 1)
        {
            countDownTimestamp =  World.world.getCurWorldTime();
            return true;
        }
        return false;
    }
    public void SetEmpire(Empire pEmpire)
    {
        this.EmpireID = (pEmpire == null || pEmpire.isRekt() || pEmpire.IsArchived()) ? -1L : pEmpire.getID();
    }  
    public void SetKingdom(Kingdom pKingdom)
    {
        this.KingdomID = pKingdom?.data == null || pKingdom.isRekt() ? -1L : pKingdom.getID();
    }    
    public Kingdom GetKingdom()
    {
        Kingdom kingdom = World.world?.kingdoms?.get(KingdomID);
        return kingdom?.data == null || kingdom.isRekt() ? null : kingdom;
    }    
    
    #region 目标规则与神力指定(数据在 ClaimRules.json 的 target，见 ClaimTargetRules；政体编辑器的决议页可改)

    // 这条决议的目标能不能由神力指定
    [JsonIgnore]
    public bool CanDesignate => ClaimTargetRules.Has(type);

    // 决议自己的前提(冷却、忙不过来、国库……，不含挑目标)：目标规则在数据里的决议把 CheckCondition 拆成这一步加 PickRuleTarget
    protected virtual bool TargetReady() => true;

    // 朝廷自己挑时走决议自带写法的(ClaimRules.json 里 auto = builtin)在这里挑、设好目标
    protected virtual bool PickBuiltinTarget() => false;

    // 人物目标是族谱里还没落成的人时，发起、上奏、议决都按族谱(人物视图)认，真施行(Execute)时才由决议自己落成复核
    // (2026-12-01，分封，见 TempFac_分封)；其余决议照旧在交付时落成(见 ClaimTargetRules.Deliver)
    [JsonIgnore]
    public virtual bool DefersUnitTarget => false;

    // 眼下的人物目标(人物视图)：地图上的取实体；还没落成的按目标编号(人物表编号)认
    protected PersonView UnitTargetPerson()
    {
        if (TargetType != MetaType.Unit) return default;
        Actor actor = GetActorTarget();
        return actor != null ? PersonView.Of(actor) : TargetID > 0 ? PersonView.Of(TargetID, -1L) : default;
    }

    // 决议自带的候选(ClaimRules.json 里 pool = builtin)：候选怎么来的判断太专门、数据里写不下的，在各决议里列。
    // 按朝廷自己挑的先后排(没有加分项时取第一个可选的)；可以自带缘由、中间一列的数，也可以列出不可选的并写明原因
    public virtual List<ClaimTargetOption> BuiltinCandidates() => null;

    // 这个成员国眼下有没有本决议用得上的罪名(不要罪名的决议恒为真；目标规则 has_crime)。
    // 要不要罪名有的决议看目标(撤销军府：世袭的才要)，所以先把目标临时换成它再问
    public bool TargetCrimeOk(Kingdom kingdom)
    {
        (long id, MetaType type) old = (TargetID, TargetType);
        SetKingdomTarget(kingdom);
        bool ok = HasRequiredCrimeForCurrentTarget();
        TargetID = old.id;
        TargetType = old.type;
        return ok;
    }

    // 全部候选(连同不可选的与原因)；不能指定的返回 null，前提没过的返回空表
    public List<ClaimTargetOption> TargetOptions() =>
        !CanDesignate ? null : TargetReady() ? ClaimTargetRules.Options(this) : new List<ClaimTargetOption>();

    // 神力眼下有没有可指定的目标(前提过了、候选里有过关的)
    public bool HasSelectableTarget() => CanDesignate && TargetReady() && ClaimTargetRules.AnySelectable(this);

    public void Designate(ClaimTargetOption option)
    {
        DesignatedID = option?.Id ?? -1L;
        DesignatedType = option == null || DesignatedID < 0 ? MetaType.None : option.Type;
    }

    public void ClearDesignated()
    {
        DesignatedID = -1L;
        DesignatedType = MetaType.None;
    }

    // 按目标规则定目标：神力指定了的照指定的(它眼下不合规则就算条件不满足，不改挑别的)，否则朝廷自己挑。没有可选的返回 false
    protected bool PickRuleTarget()
    {
        if (!CanDesignate)
        {
            ClaimTargetRules.WarnMissing(type);
            return false;
        }
        if (HasDesignated)
        {
            foreach (ClaimTargetOption option in ClaimTargetRules.Options(this))
            {
                if (!option.Selectable || option.Type != DesignatedType || option.Id != DesignatedID) continue;
                // 指定的人后来又并回了人口：真要交付时落成他(复核不过的并回人口、不换人)，指定改记新编号
                ClaimTargetOption target = option;
                if (option.Unrealized && !ClaimTargetRules.Previewing && !DefersUnitTarget)
                {
                    target = ClaimTargetRules.Deliver(option, null);
                    if (target == null) return false;
                    Designate(target);
                }
                ApplyTarget(target);
                return true;
            }
            return false;
        }
        if (ClaimTargetRules.BuiltinAuto(type)) return PickBuiltinTarget();
        ClaimTargetOption auto = ClaimTargetRules.Auto(this);
        if (auto == null) return false;
        ApplyTarget(auto);
        return true;
    }

    private void ApplyTarget(ClaimTargetOption option)
    {
        if (option.Type == MetaType.Kingdom) SetKingdomTarget(option.Kingdom);
        else if (option.Type == MetaType.City) SetCityTarget(option.City);
        else if (option.Type == MetaType.Unit)
        {
            // 只是看看(ClaimTargetRules.Preview)时挑中还没落成的族谱人：记下他的编号，算有目标(见 PreviewingUnrealized)；
            // 施行时才落成的决议(DefersUnitTarget)也这样记
            if (option.Unrealized && (ClaimTargetRules.Previewing || DefersUnitTarget))
            {
                TargetType = MetaType.Unit;
                TargetID = option.Id;
            }
            else SetActorTarget(option.Actor);
        }
        else if (option.Type == MetaType.Religion) SetReligionTarget(option.Religion);
        else SetTitleTarget(option.Title);
    }

    // 不指定时朝廷会挑谁(选择窗口里标出来)：照自己挑的规矩走一遍，目标与指定都还原
    public ClaimTargetOption AutoTarget()
    {
        if (!CanDesignate || !TargetReady()) return null;
        if (!ClaimTargetRules.BuiltinAuto(type)) return ClaimTargetRules.Auto(this);
        long designatedId = DesignatedID, targetId = TargetID;
        MetaType designatedType = DesignatedType, targetType = TargetType;
        ClearDesignated();
        ClaimTargetOption picked = null;
        if (PickBuiltinTarget())
            picked = ClaimTargetRules.Options(this).FirstOrDefault(option => option.Type == TargetType && option.Id == TargetID);
        DesignatedID = designatedId;
        DesignatedType = designatedType;
        TargetID = targetId;
        TargetType = targetType;
        return picked;
    }

    // 临时把目标换成这个候选来估算(各派因目标而起的立场，见 TargetStance)；用完要 RestoreTarget
    public (long id, MetaType type) SwapTarget(ClaimTargetOption option)
    {
        (long id, MetaType type) old = (TargetID, TargetType);
        TargetID = option?.Id ?? -1L;
        TargetType = option == null ? MetaType.None : option.Type;
        return old;
    }

    public void RestoreTarget((long id, MetaType type) old)
    {
        TargetID = old.id;
        TargetType = old.type;
    }

    // 眼下的目标叫什么(没有为 null)
    public string TargetLabel() => TargetType switch
    {
        MetaType.Kingdom => GetKingdomTarget()?.GetKingdomName(),
        MetaType.City => GetCityTarget()?.GetCityName(),
        // 还没落成的族谱人(只是看看时朝廷挑中的，见 PreviewingUnrealized)写族谱上的名字
        MetaType.Unit => GetActorTarget()?.getName() ?? (TargetID > 0 && PersonView.Of(TargetID, -1L).Virtual
            ? PersonView.Of(TargetID, -1L).Name : null),
        MetaType.Religion => GetReligionTarget()?.data?.name,
        _ => TargetType == MetaTypeExtension.KingdomTitle ? GetTitleTarget()?.data?.name : null
    };

    #endregion

    // 统一入口：设定“国家目标”
    public void SetKingdomTarget(Kingdom k, string reason = "")
    {
        var id = k?.data == null || k.isRekt() ? -1L : k.getID();
        TargetID = id;
        TargetType = MetaType.Kingdom;
    }
    
    protected Kingdom GetKingdomTarget()
    {
        if (TargetType != MetaType.Kingdom || TargetID < 0) return null;
        Kingdom kingdom = World.world?.kingdoms?.get(TargetID);
        return kingdom?.data == null || kingdom.isRekt() ? null : kingdom;
    }      
    
    // 统一入口：设定“头衔目标”
    protected void SetTitleTarget(KingdomTitle k, string reason = "")
    {
        var id = k?.data == null || k.isRekt() ? -1L : k.getID();
        TargetID = id;
        TargetType = MetaTypeExtension.KingdomTitle;
    }
    
    protected KingdomTitle GetTitleTarget()
    {
        if (TargetType != MetaTypeExtension.KingdomTitle || TargetID < 0) return null;
        KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER?.get(TargetID);
        return title?.data == null || title.isRekt() ? null : title;
    }    
    
    // 统一入口：设定“国家目标”
    protected void SetCityTarget(City k, string reason = "")
    {
        var id = k?.data == null || k.isRekt() ? -1L : k.getID();
        TargetID = id;
        TargetType = MetaType.City;
    }
    
    protected City GetCityTarget()
    {
        if (TargetType != MetaType.City || TargetID < 0) return null;
        City city = World.world?.cities?.get(TargetID);
        return city?.data == null || city.isRekt() ? null : city;
    }   
    
    // 统一入口：设定“宗教目标”
    protected void SetReligionTarget(Religion k, string reason = "")
    {
        var id = k?.data == null || k.isRekt() ? -1L : k.getID();
        TargetID = id;
        TargetType = MetaType.Religion;
    }
    
    protected Religion GetReligionTarget()
    {
        if (TargetType != MetaType.Religion || TargetID < 0) return null;
        Religion religion = World.world?.religions?.get(TargetID);
        return religion?.data == null || religion.isRekt() ? null : religion;
    }
    
    protected void SetActorTarget(Actor pActor)
    {
        this.TargetType = MetaType.Unit;
        this.TargetID = pActor?.data == null || pActor.isRekt() ? -1L : pActor.getID();
    }

    // 人物目标按人认：地图上的记实体；没有实体的记人物编号(施行时才落成的决议用，见 DefersUnitTarget)
    protected void SetPersonTarget(PersonView person)
    {
        if (person.Body != null)
        {
            SetActorTarget(person.Body);
            return;
        }
        TargetType = MetaType.Unit;
        TargetID = person.Alive ? person.Id : -1L;
    }

    protected Actor GetActorTarget()
    {
        if (TargetType == MetaType.Unit)
        {
            Actor actor = World.world?.units?.get(TargetID);
            return actor?.data == null || actor.isRekt() ? null : actor;
        }

        return null;
    }

    protected bool TrySetTarget(Kingdom kingdom, string reason = "")
    {
        if (kingdom?.data == null || kingdom.isRekt()) return false;
        if (!CanUseCrimeRestrictedTarget(kingdom.RulerPerson(), kingdom))
        {
            return false;
        }

        SetKingdomTarget(kingdom, reason);
        return true;
    }

    protected bool TrySetTarget(Actor actor)
    {
        if (actor?.data == null || actor.isRekt()) return false;
        if (!CanUseCrimeRestrictedTarget(actor, actor?.kingdom))
        {
            return false;
        }

        SetActorTarget(actor);
        return true;
    }

    protected bool TrySetTarget(City city, string reason = "")
    {
        if (city?.data == null || city.isRekt()) return false;
        PersonView subject = CrimeSubject(city);
        Kingdom kingdom = city?.kingdom;
        if (!CanUseCrimeRestrictedTarget(subject, kingdom))
        {
            return false;
        }

        SetCityTarget(city, reason);
        return true;
    }

    protected bool TrySetTarget(Religion religion, string reason = "")
    {
        if (religion?.data == null || religion.isRekt()) return false;
        if (RequireCrimeTarget)
        {
            return false;
        }

        SetReligionTarget(religion, reason);
        return true;
    }

    protected bool TrySetTarget(KingdomTitle title, string reason = "")
    {
        if (title?.data == null || title.isRekt()) return false;
        Kingdom kingdom = title?.title_capital?.kingdom;
        if (!CanUseCrimeRestrictedTarget(kingdom.RulerPerson(), kingdom))
        {
            return false;
        }

        SetTitleTarget(title, reason);
        return true;
    }

    protected bool HasRequiredCrimeForCurrentTarget()
    {
        if (!RequireCrimeTarget)
        {
            return true;
        }

        GetCrimeScopeForCurrentTarget(out PersonView subject, out Kingdom kingdom);
        return CanUseCrimeRestrictedTarget(subject, kingdom);
    }

    protected bool TryEnforceCrimeForCurrentTarget()
    {
        if (!RequireCrimeTarget)
        {
            return true;
        }

        GetCrimeScopeForCurrentTarget(out PersonView subject, out Kingdom kingdom);
        if (!CanUseCrimeRestrictedTarget(subject, kingdom)) return false;
        return EmpireLawSystem.TryEnforceCrimeForClaim(subject, kingdom) != null;
    }

    public string GetCurrentTargetCrimeName()
    {
        if (!RequireCrimeTarget)
        {
            return null;
        }

        GetCrimeScopeForCurrentTarget(out PersonView subject, out Kingdom kingdom);
        if (!CanUseCrimeRestrictedTarget(subject, kingdom)) return null;
        return EmpireLawSystem.GetResolvableCrimeName(subject, kingdom);
    }

    private bool CanUseCrimeRestrictedTarget(Actor actor, Kingdom kingdom)
    {
        if (!RequireCrimeTarget)
        {
            return true;
        }

        if (actor == null || actor.isRekt() || kingdom == null || kingdom.isRekt())
        {
            return false;
        }

        if (IsLocallyPushed && IsReigningEmperor(PersonView.Of(actor))) return false;
        return EmpireLawSystem.CanEnforceLawInEmpireScope(actor, kingdom) &&
               EmpireLawSystem.HasResolvableCrimeRecord(actor, kingdom);
    }

    // 当今天子(按人认：君主改纯数据的国里皇帝没有实体，见 KingdomRulers)
    private bool IsReigningEmperor(PersonView person) =>
        GetEmpire() is Empire empire && KingdomRulers.IsRulerOf(person, empire.CoreKingdom);

    // 罪责主体按人(纯净地图下城主、国君多是没有实体的纯数据人)：有实体的照实体判；没有实体的按族谱上的未发之罪查
    // (见 EmpireLawSystem.ClaimPerson)，不为查罪落成。"地方不得推动处置天子"那一条同样按人判
    private bool CanUseCrimeRestrictedTarget(PersonView subject, Kingdom kingdom)
    {
        if (subject.Body != null) return CanUseCrimeRestrictedTarget(subject.Body, kingdom);
        if (!RequireCrimeTarget) return true;
        if (!subject.Alive || kingdom == null || kingdom.isRekt()) return false;
        if (IsLocallyPushed && IsReigningEmperor(subject)) return false;
        return EmpireLawSystem.CanEnforceLawInEmpireScope(subject, kingdom) &&
               EmpireLawSystem.HasResolvableCrimeRecord(subject, kingdom);
    }

    // 城目标的罪责主体：城主，没有城主看国君。城主按人认(纯净地图下多是纯数据人，见 CityLeaders)，查罪、论处都按人办，不落成
    private static PersonView CrimeSubject(City city)
    {
        if (city?.data == null) return default;
        PersonView leader = city.LeaderPerson();
        return leader.Alive ? leader : city.kingdom.RulerPerson();
    }

    private void GetCrimeScopeForCurrentTarget(out PersonView subject, out Kingdom kingdom)
    {
        ScopeForCurrentTarget(out subject, out Actor actor, out kingdom);
        if (!subject.Exists && actor != null) subject = PersonView.Of(actor);
    }

    // 城、国、法理目标直接给人(subject：城主、国君按人认，可以没有实体)，人物目标给实体(actor，由上面转成人)
    private void ScopeForCurrentTarget(out PersonView subject, out Actor actor, out Kingdom kingdom)
    {
        subject = default;
        actor = null;
        kingdom = null;

        switch (TargetType)
        {
            case MetaType.Kingdom:
                kingdom = GetKingdomTarget();
                subject = kingdom.RulerPerson();
                return;
            case MetaType.City:
                City city = GetCityTarget();
                kingdom = city?.kingdom;
                subject = CrimeSubject(city);
                return;
            case MetaType.Unit:
                actor = GetActorTarget();
                kingdom = actor?.kingdom;
                // 并回了人口的目标按人认(见 FoldedTarget)
                if (actor == null && FoldedTarget())
                {
                    subject = PersonView.Of(TargetID, -1L);
                    kingdom = subject.Kingdom;
                }
                return;
            default:
                if (TargetType == MetaTypeExtension.KingdomTitle)
                {
                    kingdom = GetTitleTarget()?.title_capital?.kingdom;
                    subject = kingdom.RulerPerson();
                }

                return;
        }
    }

  

    // 国君所在的派系：有实体的照实体；没有实体的君主(见 KingdomRulers)照派系名单按人查
    protected static FixedFaction RulerFaction(Kingdom kingdom, Empire empire)
    {
        PersonView ruler = kingdom.RulerPerson();
        if (!ruler.Exists) return null;
        return ruler.Body != null ? ruler.Body.GetFaction() : CourtSystem.FactionOf(empire, ruler);
    }

    protected bool CheckRebelling(Kingdom kingdom)
    {
        Empire empire = GetEmpire();
        if (kingdom == null || kingdom.isRekt() || empire == null || empire.isRekt() ||
            empire.CoreKingdom == null || empire.CoreKingdom.isRekt() || kingdom == empire.CoreKingdom ||
            !RebellionSystem.CanAttempt(kingdom) || !CityStabilitySystem.CanRise(kingdom.capital)) return false;
        // 国君的派系按人认(没有实体的国君照派系名单查)
        var targetFaction = RulerFaction(kingdom, empire);
        //全部势力
        var cities = new List<City>();
        if (targetFaction != null)
        {
            var targetMembers = targetFaction.Members?.ToList() ?? new List<long>();
            if (targetFaction != GetFaction())
            {
                foreach (var a in targetMembers.ToList())
                {
                    if (targetMembers.Contains(a))
                    {
                        Actor actor = World.world.units.get(a);
                        // 派系里的国君带本国入叛：按人物编号反查是哪国的君主(纯数据君主没有实体)
                        Kingdom led = KingdomRulers.RealmOf(actor != null ? PersonView.Of(actor) : PersonView.Of(a, -1L));
                        if (led != null)
                        {
                            targetMembers.Remove(a);
                            foreach (var city in led.cities.Where(city => city != null && !city.isRekt()))
                            {
                                if (empire.CoreKingdom.capital != city)
                                {
                                    cities.Add(city);
                                }
                                // 城主按人认(纯净地图下多是纯数据人，见 CityLeaders)
                                targetMembers.Remove(city.LeaderPerson().Id);
                            }
                        }
                        else
                        {
                            // 派系里的城主带本城入叛：按人物编号反查是哪城的城主(纯数据城主没有实体)
                            City seat = CityLeaders.CityOf(actor != null ? PersonView.Of(actor) : PersonView.Of(a, -1L));
                            if (seat != null)
                            {
                                if (empire.CoreKingdom.capital != seat)
                                {
                                    cities.Add(seat);
                                }
                                targetMembers.Remove(a);
                            }
                        }
                    }
                }
            }
        }
        cities = cities.Where(city => city != null && !city.isRekt() &&
            city.kingdom?.GetEmpire() == empire &&
            RebellionSystem.CanAttempt(city.kingdom) && CityStabilitySystem.CanRise(city)).Distinct().ToList();
        var totalWarriors = cities.Sum(c => c.countWarriors());
        if (totalWarriors > 0 && (totalWarriors >= empire.countWarriors() - totalWarriors ||
            empire.CoreKingdom.GetMoney() < 0))
        {
            // 要有人领头：派系首领(按人认，纯净地图下没有实体的也算)、本国君主，或派系里的宗室
            bool led = targetFaction?.HasLeader == true || kingdom.HasRulerPerson() ||
                       targetFaction?.MemberViews.Any(person =>
                           SpecificClanManager.SameLineage(FactionPeople.ClanOf(person), empire.EmpireSpecificClan)) == true;
            if (led)
            {
                var cause = RebellionSystem.Capture(kingdom, kingdom.capital, "rebellion_reason_faction",
                    targetFaction?.Name ?? kingdom.GetOffice()?.GetName() ?? kingdom.GetKingdomName());
                var war = World.world.diplomacy.startWar(kingdom, empire.CoreKingdom,
                    WarTypeLibrary.normal);
                if (war == null)
                {
                    return false;
                }
                kingdom.StartFactionRebelling(targetFaction);
                foreach (var c in cities)
                {
                    if (c == kingdom.capital) continue;
                    c.joinAnotherKingdom(kingdom);
                }
                war.SetEmpireWarType(EmpireWarType.派系叛乱);
                RebellionSystem.Record(kingdom, war, cause);
                if (targetFaction != null)
                {
                    war.data.name = string.Format(NeoModLoader.General.LM.Get("temp_faction_rebellion_war_name"), targetFaction.Name);
                }
                else
                {
                    war.data.name = string.Format(NeoModLoader.General.LM.Get("temp_faction_rebellion_war_name"), kingdom.GetOffice()?.GetName() ?? kingdom.GetKingdomName());
                }
                return true;
            }
        }
        return false;
    }

    protected FixedFaction GetFaction()
    {
        if (Empire != null)
        {
            Kingdom kingdom = Empire.CoreKingdom;
            Regime regime = kingdom.GetRegime();
            return regime?.GetPlayerFactions()?.Find(f => f.GetID() == factionID);
        }

        return null;
    }

    public Empire GetEmpire()
    {
        return ModClass.EMPIRE_MANAGER?.get(EmpireID);
    }
    public void Start()
    {
        if (!Active || started || Empire == null ||
            (Empire.RunningTemporaryFaction?.IsStarted() == true && Empire.RunningTemporaryFaction != this)) return;
        if (CountDown <= 0)
        {
            bool shouldLogPreparing = !started;
            if (!started)
            {
                progressMax = ClaimTuning.Duration(type);
                // 经费不够不施行
                if (!TryPayBudget()) return;
                ExecutedThisRun = false;
            }
            started = true;
            CompletionOutcome = null;
            timestamp = World.world.getCurWorldTime();
            if (countDownTimestamp < 0)
            {
                countDownTimestamp = timestamp;
            }
            Empire empire = Empire;
            if (empire != null)
            {
                empire.RunningTemporaryFaction = this;
                if (shouldLogPreparing && HasRequiredCrimeForCurrentTarget())
                {
                    TranslateHelper.LogTemporaryFactionPreparing(empire, type.ToString(),
                        TranslateHelper.GetTemporaryFactionTargetText(TargetType, TargetID),
                        GetCurrentTargetCrimeName());
                }
            }
            if (ShowAsPlot)
            {
                // 皇帝名下办着这件诉求(谋划按人认，见 DecisionSystem.Start)
                PersonView emperor = empire == null ? default : empire.EmperorPerson;
                if (emperor.Exists)
                {
                    if (!EmpireCraft.Scripts.GeneralSystems.Decisions.Schemes.Running(emperor, "empire_plots") &&
                        EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.Start(emperor, "empire_plots") == null) End();
                }
                else End();
            }
}
    }

    public bool IsStarted()
    {
        return started;
    }

    public void End()
    {
        if (started)
        {
            LastRunCompleted = ExecutedThisRun;
            // 一个月都没推进就作罢的(谋划没起头、目标当场消失)，经费退回
            if (BudgetPaid && !ExecutedThisRun && progress <= 0f && PaidBudget > 0)
                Payer()?.AddMoney(PaidBudget, TreasuryCategory.Policy);
            ExecutedThisRun = false;
        }
        BudgetPaid = false;
        PaidBudget = 0;
        TargetID = -1L;
        TargetType = MetaType.None;
        ClearDesignated();
        kingdoms ??= new List<long>();
        kingdoms.Clear();
        started = false;
        progress = 0;
        Acc = 0;
        pusherType = MetaType.None;
        KingdomID = -1L;
        if (Empire != null)
        {
            if ((!Empire.RunningTemporaryFaction?.IsStarted()) ?? true)
            {
                Empire.RunningTemporaryFaction = null;  
            }
        }
    }

    // 旧写法：施行完再付钱。开始时已付过就不再扣
    public void FinishedAction()
    {
        TryPayBudget();
    }

    private Kingdom Payer() => IsLocallyPushed ? GetKingdom() : GetEmpire()?.CoreKingdom;

    public bool CanAffordBudget()
    {
        if (BudgetPaid) return true;
        int cost = Budget;
        if (cost <= 0) return true;
        Kingdom payer = Payer();
        return payer != null && !payer.isRekt() && payer.GetMoney() >= cost;
    }

    public bool TryPayBudget()
    {
        if (BudgetPaid) return true;
        if (!CanAffordBudget()) return false;
        int cost = Budget;
        if (cost > 0) Payer().SubMoney(cost, TreasuryCategory.Policy);
        BudgetPaid = true;
        PaidBudget = Math.Max(0, cost);
        return true;
    }

    // 针对具体目标的诉求(如册立储君)：各派因目标而起的额外立场，加在议题立场上
    public virtual float TargetStance(FixedFaction faction) => 0f;

    public void JoinKingdom(Kingdom kingdom)
    {
        kingdoms.Add(kingdom.id);
    }
    //更新：每年一次共计十年
    // months：这一回算几个月的进度(见 CheckNeedToUpdate)
    private void Update(int months)
    {
        if (!CheckContinue() || (IsLocallyPushed && !CheckLocalContinue(GetKingdom())))
        {
            End();
            return;
        }
        if (started&&Active)
        {
            if (!CheckTarget())
            {
                End();
                return;
            }
            if (!IsLocallyPushed && !CanProceedOutsideGovernment && GeneralSystems.ParliamentSystem.HasParliament(GetEmpire()))
            {
                // 责任政府：只有执政一方(联合政府时为整个执政联盟)能继续推动诉求
                if (GeneralSystems.ParliamentSystem.HasResponsibleGovernment(GetEmpire()) &&
                    !GeneralSystems.ParliamentSystem.IsGoverningFaction(GetEmpire(), factionID))
                {
                    End();
                    return;
                }
            }
            // 朝堂博弈下奏议已经由皇帝准奏，不再要求首辅同派
            else if (!IsLocallyPushed && !CanProceedOutsideGovernment && GetEmpire().CoreKingdom.GetRegime().has_cabinet &&
                     !GeneralSystems.CourtSystem.Applies(GetEmpire()))
            {
                if (GetEmpire().CoreKingdom.GetRegime().type != RegimeType.Feudalism)
                {
                    if (GetEmpire().GetCabinetLeaderFaction()?.GetID() != factionID)
                    {
                        End();
                        return;
                    } 
                }
            }
            if (!ShowAsPlot)
            {
                float progressRate = MonthlyRate(null, out bool blocked);
                if (blocked)
                {
                    End();
                    return;
                }
                progress += progressRate * months;
                if (progress >= progressMax) RunExecute();
            }
        }
        else
        {
            End();
        }
    }

    // 每月进度 = 基础(审核加速) × 议程(政党、体制外的诉求) × 朝堂施行(议事会支持、掣肘)。议程判定已不能推进时 blocked。
    // factors 不为空时记下各项倍数，诉求天平页逐项列出(用户 2026-11-10 "推动诉求也要加天平页面")
    public float MonthlyRate(List<Data.CourtScaleFactor> factors, out bool blocked)
    {
        blocked = false;
        float progressRate = 1 + ((acceleration < 0 ? 0 : acceleration) / 5);
        factors?.Add(new Data.CourtScaleFactor { key = "claim_rate_base", value = progressRate, arg = (acceleration < 0 ? 0 : acceleration).ToString("0") });
        FixedFaction faction = GetFaction();
        if (faction?.IsParty == true || CanProceedOutsideGovernment)
        {
            ClaimAgendaView agenda = ClaimAgendaSystem.Evaluate(
                ClaimAgendaSystem.BuildContext(GetEmpire()), faction, this);
            if (!agenda.CanPropose)
            {
                blocked = true;
                return 0f;
            }
            progressRate *= agenda.ProgressMultiplier;
            factors?.Add(new Data.CourtScaleFactor { key = "claim_rate_agenda", value = agenda.ProgressMultiplier });
        }
        if (!IsLocallyPushed) progressRate *= GeneralSystems.CourtSystem.ProgressMultiplier(GetEmpire(), this, factors);
        return progressRate;
    }

    // 只是看看(界面判能不能发起、朝廷会挑谁，见 ClaimTargetRules.Preview)时，挑中的是族谱里在世、还没落成的人也算有目标；
    // 真发起、真交付时不包这一层，照旧落成后用实体判(见 ClaimTargetRules.Deliver)
    // 目标编号是候选的编号(人物表编号，族谱里新添的虚拟皇子没有旧单位编号)：按人物视图认
    // 施行时才落成的决议(DefersUnitTarget)不只是看看时也这样认
    private bool PreviewingUnrealized() => (ClaimTargetRules.Previewing || DefersUnitTarget) && TargetID > 0 &&
                                           PersonView.Of(TargetID, -1L).Virtual;

    // 交付时落成的人物目标、议决期间并回了人口(纯净地图下办事租约过了就并，见 CourtBodies)：人还在，诉求照旧，施行时再落成
    private bool FoldedTarget() => PureMapMode.Enabled && TargetType == MetaType.Unit && TargetID > 0 &&
                                   PersonView.Of(TargetID, -1L).Virtual;

    // 施行前(RunExecute)：并回了人口的人物目标这时落成，改记新编号(施行时才落成的决议各自落成，不在这里)
    private void PresentFoldedTarget()
    {
        if (DefersUnitTarget || GetActorTarget() != null || !FoldedTarget()) return;
        PersonalClanIdentity identity = PersonView.Of(TargetID, -1L).Identity;
        Actor body = identity == null ? null : PersonRef.Take(identity, null, out _);
        if (body != null) SetActorTarget(body);
    }

    public bool CheckTarget()
    {
        bool exists = TargetType switch
        {
            MetaType.None => !RequireCrimeTarget,
            MetaType.Unit => GetActorTarget() != null && !GetActorTarget().isRekt() || PreviewingUnrealized() || FoldedTarget(),
            MetaType.Kingdom => GetKingdomTarget() != null && !GetKingdomTarget().isRekt(),
            MetaType.City => GetCityTarget() != null && !GetCityTarget().isRekt(),
            MetaType.Religion => GetReligionTarget() != null && !GetReligionTarget().isRekt(),
            _ => TargetType == MetaTypeExtension.KingdomTitle && GetTitleTarget() != null && !GetTitleTarget().isRekt()
        };
        return exists && HasRequiredCrimeForCurrentTarget();
    }
    private const int MaxCatchUpMonths = 6;

    public void CheckNeedToUpdate()
    {
        // 世界走得快时(调速模组 x50 以上)几个月才轮到一回：进度照隔的月数补，不然一件诉求要拖好几年。至多补 MaxCatchUpMonths 个月
        int months = Date.getMonthsSince(timestamp);
        if (months < 1) return;
        Update(Math.Min(MaxCatchUpMonths, months));
        timestamp = World.world.getCurWorldTime();
    }
    /// <summary>
    /// 触发条件成功后的执行动作
    /// </summary>
    public abstract void Execute();

    /// <summary>
    /// 检测本体条件是否满足
    /// </summary>
    /// <param name="actor">发起主体</param>
    /// <returns></returns>
    public virtual bool CheckLocalCondition(Kingdom actor)
    {
        return CheckLocalContinue(actor) && CheckCondition();
    }

    public virtual bool CheckLocalContinue(Kingdom actor)
    {
        var empire = GetEmpire();
        if (empire == null || empire.isRekt() || !Active || !canBePushByLocal) return false;
        // 与文化制度树、科技时代挂钩的前提(见 ClaimRules)：地方推动同样受限
        if (!EmpireCraft.Scripts.GeneralSystems.ClaimRules.IsAllowed(empire, type, out _)) return false;
        if (actor == null || actor.isRekt() || !actor.HasRulerPerson() ||
            actor == empire.CoreKingdom || actor.GetEmpire() != empire || actor.isInWarWith(empire.CoreKingdom)) return false;
        var actorFaction = RulerFaction(actor, empire);
        if (actorFaction == null || actorFaction.Ban) return false;
        if (actorFaction != GetFaction()) return false;
        return true;
    }

    public virtual void LocalEnd(Kingdom actor)
    {
        actor.EndProgress();
    }
    
    /// <summary>
    /// 检查条件是否满足
    /// </summary>
    /// <returns>返回条件是否满足的结果</returns>
    public abstract bool CheckCondition();

    /// <summary>
    /// 检查条件是否满足
    /// </summary>
    /// <returns>返回条件是否满足的结果</returns>
    public virtual bool CheckContinue()
    {
        var empire = GetEmpire();
        if (empire == null || empire.isRekt() || !Active) return false;
        if (ShowAsPlot && !empire.HasEmperorPerson())
        {
            return false;
        }
        return true;
    }

    public List<Kingdom> GetMembers()
    {
        return kingdoms.Select(k=>World.world.kingdoms.get(k)).ToList();
    }
}
