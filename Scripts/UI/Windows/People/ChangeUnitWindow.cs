using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Prefabs;
using NeoModLoader.General.UI.Window;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using NeoModLoader.services;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;
public class ChangeUnitWindow : AutoLayoutWindow<ChangeUnitWindow>
{
    AutoGridLayoutGroup autoGridLayoutGroup;
    Empire _empire;
    OfficeObject _office;
    Kingdom _kingdom;
    SimpleText title;
    ListPool<GameObject> _listPool = new ();
    TextInput textInput;
    private OfficerPowerType _currentSortPower = OfficerPowerType.审核;
    List<Actor> _actors = new();
    // 纯净地图下没有实体的候选(候补的数据官员、有科名的人，见 OfficeCandidateRoster.DataPeople)：与地图上的人一起排、一起列
    List<GeneralSystems.PersonView> _people = new();
    protected override void Init()
    {
        layout.padding = new RectOffset(0,0,70,0);
        _listPool = new ListPool<GameObject>();
        title = Instantiate(SimpleText.Prefab);
        AddChild(title.gameObject);
        textInput = GameObject.Instantiate(TextInput.Prefab);
        textInput.Setup(LM.Get("input_name_for_unit"), StarSearchUnit);
        textInput.SetSize(new Vector2(150, 18));
        AddChild(textInput.gameObject);
        autoGridLayoutGroup = this.BeginGridGroup(5, pSpacing: new Vector2(30, 30));
        AddChild(autoGridLayoutGroup.gameObject);
    }

    public void StarSearchUnit(string content)
    {
        Clear();
        InitTopPart();
        List<Actor> actorsPool = new List<Actor>();
        if (content == "")
        {
            foreach (Kingdom kingdom in _empire.kingdoms_list)
            {
                foreach (Actor actor in kingdom.units)
                {
                    if (CanShowCandidate(actor) && actor.isUnitFitToRule() && !EmpireCraft.Scripts.GeneralSystems.KingdomRulerChecks.IsRulerPerson(actor) &&
                        (actor.hasTrait("jingshi") || actor.hasTrait("gongshi")))
                    {
                        actorsPool.Add(actor);
                    }
                }
            }
            textInput.text.text = LM.Get("input_name_for_unit");
            _actors = actorsPool;
            _people = DataCandidates(null);
            StartCoroutine(ShowUnitGroup());
            return;
        }
        _people = DataCandidates(content);
        foreach (Kingdom kingdom in _empire.kingdoms_list)
        {
            foreach (Actor actor in kingdom.units)
            {
                if (CanShowCandidate(actor) && actor.isUnitFitToRule())
                {
                    string culture = ConfigData.speciesCulturePair.TryGetValue(actor.asset.id, out string culturePair)? culturePair:"Western";
                    string merit = "";
                    string honoraryOfficial = "";
                    string PeeragesLevel = "";
                    string officialLevel = "";
                    string kingdomName = actor.kingdom.GetKingdomFullName();
                    string cityName = actor.city.name;
                    string officer = actor.isOfficer() ? "officer" + LM.Get("actor_officer") : "";
                    string name = "";
                    int age = -1;
                    string educationLevel;
                    OfficeIdentity identity = actor.GetIdentity();
                    if (identity!=null)
                    {
                        merit = string.Join("_", culture, "meritlevel", identity.peerageType.ToString(), identity.meritLevel);
                        merit += LM.Get(merit);
                        honoraryOfficial = string.Join("_", culture, "honoraryofficial", identity.peerageType.ToString(), identity.honoraryOfficial);
                        honoraryOfficial += LM.Get(honoraryOfficial) + GeneralSystems.OfficialRankSystem.SearchText(actor);
                        officialLevel = string.Join("_", culture, identity.officialLevel.ToString());
                        officialLevel += LM.Get(officialLevel);
                    }
                    educationLevel = (actor.hasTrait("jingshi") ? "trait_jingshi" : "") +"/" +(actor.hasTrait("gongshi") ? "trait_gongshi" : "") +"/"+ (actor.hasTrait("juren")?"trait_juren":"");
                    educationLevel += string.Join("/", educationLevel.Split('/').Select(c=>LM.Get(c)));
                    PeeragesLevel = string.Join("_", culture, actor.GetPeeragesLevel().ToString());
                    PeeragesLevel += TranslateHelper.PeerageName(PeeragesLevel);
                    name = actor.getName();
                    age = actor.getAge();
                    List<string> searchContent = new List<string>()
                    {
                        merit, honoraryOfficial, officialLevel, PeeragesLevel, name, age.ToString(), educationLevel, kingdomName, cityName, officer
                    };
                    bool isSatisfied = searchContent.ToList().Any(t =>t.Contains(content))||(int.TryParse(content, out int num) && num>=age);
                    if (isSatisfied) actorsPool.Add(actor);
                }
            }
        }
        _actors = actorsPool;
        StartCoroutine(ShowUnitGroup());
    }

    public void Clear()
    {
        float delay = 0.02f;
        foreach (GameObject go in _listPool)
        {
            go.SetActive(false);
            Destroy(go, delay);
            delay += 0.02f;
        }
        _listPool.Clear();
    }
    public override void OnNormalEnable()
    {
        Clear();
        base.OnNormalEnable();
        _office = ConfigData.CURRENT_SELECTED_OFFICE;
        _empire = EmpireCraftMetaTypeLibrary.selected_empire;
        title.Setup(_office.GetName(), pAlignment:TextAnchor.MiddleCenter);
        InitTopPart();
        List<Actor> listActor = new List<Actor>();
        foreach (Kingdom kingdom in _empire.kingdoms_list)
        {
            foreach (Actor actor in kingdom.units)
            {
                if (CanShowCandidate(actor) && actor.isUnitFitToRule() && !EmpireCraft.Scripts.GeneralSystems.KingdomRulerChecks.IsRulerPerson(actor) &&
                    (actor.hasTrait("jingshi") || actor.hasTrait("gongshi")))
                {
                    listActor.Add(actor);
                }
            }
        }
        _actors = listActor;
        _people = DataCandidates(null);
        StartCoroutine(ShowUnitGroup());
    }

    // 没有实体的候选(纯净地图)：帝国各国在世、成年、能出任这个官位、不在任的。不搜的时候同地图上的人只列贡士、进士；
    // content 不为空时按名字、岁数、科名、所在国筛。至多列 DataShown 人(候补的举人、前任官员可能成千，排序要逐人算权能)
    private const int DataShown = 120;

    private List<GeneralSystems.PersonView> DataCandidates(string content)
    {
        var result = new List<GeneralSystems.PersonView>();
        if (!GeneralSystems.PureMapMode.Enabled || _empire == null || _office == null) return result;
        foreach (GeneralSystems.PersonView person in OfficeCandidateRoster.DataPeople(_empire.kingdoms_list))
        {
            if (result.Count >= DataShown) break;
            if (string.IsNullOrEmpty(content) && !person.HasTrait("jingshi") && !person.HasTrait("gongshi")) continue;
            if (person.InOffice || !_office.Accepts(person)) continue;
            if (!string.IsNullOrEmpty(content))
            {
                string exam = string.Join("/", new[] { "jingshi", "gongshi", "juren" }.Where(person.HasTrait)
                    .Select(trait => LM.Get("trait_" + trait)));
                string kingdomName = person.Kingdom?.GetKingdomFullName() ?? "";
                bool matched = (person.Name ?? "").Contains(content) || exam.Contains(content) || kingdomName.Contains(content) ||
                               int.TryParse(content, out int num) && num >= person.Age;
                if (!matched) continue;
            }
            result.Add(person);
        }
        return result;
    }
    public void InitTopPart()
    {
        var topSpace = this.BeginGridGroup(6, pCellSize: new Vector2(25, 15));
        foreach (OfficerPowerType power in OfficeManager.AllPower)
        {
            topSpace.AddButtonIntoGirdLayout(power.ToString(), power.ToString(), () => SortByPower(power), size: new Vector2(22, 13));
        }
        topSpace.gameObject.AdjustTopPart(transform.parent.transform, offset: Vector2.down);
        topSpace.transform.AddStretchBackground("regimeFrame", new Vector2(220, 75));
        _listPool.Add(topSpace.gameObject);
    }
    public void SortByPower(OfficerPowerType power)
    {
        _currentSortPower = power;
        Clear();
        InitTopPart();
        StartCoroutine(ShowUnitGroup());
    }

    public IEnumerator ShowUnitGroup()
    {
        // 地图上的人与没有实体的人一起按这项权能排(没有实体的按人物才干，见 OfficePeople.CalcPower)
        List<GeneralSystems.PersonView> candidates = _actors.Where(actor => !actor.isRekt())
            .Select(actor => GeneralSystems.PersonView.Of(actor)).Where(person => person.Exists).Concat(_people)
            .OrderByDescending(person => OfficePeople.CalcPower(person, _currentSortPower, _empire).addition[_currentSortPower])
            .ToList();
        var count = 0;
        var actorSpace = this.BeginVertGroup();
        actorSpace.AddTextIntoVertLayout("候选官员列表", hideBackground: true, anchor: TextAnchor.MiddleCenter,
            size: new Vector2(45, 18));
        AutoHoriLayoutGroup currentAutoHoriLayout = null;
        foreach (var person in candidates.Take(30))
        {
            if (person.Body != null && person.Body.isRekt()) continue;
            count = (count + 1) % 2;
            if (count == 1)
            {
                currentAutoHoriLayout = actorSpace.BeginHoriGroup();
            }

            if (currentAutoHoriLayout != null)
            {
                Actor actor = person.Body;
                if (actor != null) actor.ShowActorPowerCard(_currentSortPower, currentAutoHoriLayout, _empire, () => ChangeAvatar(actor));
                else ShowPersonPowerCard(person, currentAutoHoriLayout);
                yield return CoroutineHelper.wait_for_next_frame;
            }
        }
        _listPool.Add(actorSpace.gameObject);
    }

    // 没有实体的候选的卡片(同 UIHelper.ShowActorPowerCard：名字、头像、任命按钮、现任官职、这项权能)
    private void ShowPersonPowerCard(GeneralSystems.PersonView person, AutoHoriLayoutGroup parent)
    {
        var contentSpace = parent.BeginVertGroup(pAlignment: TextAnchor.MiddleCenter);
        contentSpace.AddTextIntoVertLayout(person.Name, hideBackground: true, TextAnchor.MiddleCenter);
        var actorSpace = contentSpace.BeginHoriGroup(pAlignment: TextAnchor.MiddleCenter);
        actorSpace.AddPersonViewIntoHoriLayout(person);
        actorSpace.AddButtonIntoHoriLayout("add_member", "", action: () => ChangePerson(person), SpriteTextureLoader.getSprite("ui/setOfficer"),
            size: new Vector2(8, 8));
        contentSpace.AddTextIntoVertLayout(person.CurrentOffice?.GetName() ?? LM.Get("label_none"), hideBackground: true,
            TextAnchor.MiddleCenter);
        int value = OfficePeople.CalcPower(person, _currentSortPower, _empire).addition[_currentSortPower];
        contentSpace.AddTextIntoVertLayout($"{_currentSortPower}: {value.ToString().ColorString(pColor: value >= 0 ? Color.green : Color.red)}",
            anchor: TextAnchor.MiddleCenter, size: new Vector2(80, 15));
        contentSpace.transform.AddStretchBackground("FactionFrame", size: new Vector2(85, 90));
    }

    // 任命没有实体的候选(见 OfficeObject.SetPerson)
    private void ChangePerson(GeneralSystems.PersonView person)
    {
        if (_office == null || !_office.Accepts(person)) return;
        _office.SetPerson(person);
        ScrollWindow.getCurrentWindow().clickBack();
    }


    public void ChangeAvatar(Actor actor)
    {
        if (!CanShowCandidate(actor)) return;
        if (_office!=null)
        {
            _office.SetActor(actor);
        }
        else if (_kingdom!=null)
        {
            EmpireCraft.Scripts.GeneralSystems.KingdomRulers.Appoint(_kingdom, actor);
            actor.joinCity(_kingdom.capital);
            actor.joinKingdom(_kingdom);
        }
        ScrollWindow.getCurrentWindow().clickBack();
    }

    private bool CanShowCandidate(Actor actor)
    {
        Kingdom target = _kingdom ?? _empire?.CoreKingdom ?? actor?.kingdom;
        return actor.CanServeOffice(target);
    }
}
