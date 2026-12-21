using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 民情页要的数：各阶级的势力、人数、怨气、压制与归附，几波时代潮，在闹的事，联手与谁拦着。都取自每年结好的那一份(ClassPowerSystem)，
// 点来点去整页重画，同一国一个月里只数一遍
public sealed partial class ClassBoard
{
    private const float Fresh = 5f;
    // 台子最多几座；势力、人数都不到这个数的不列
    private const int MostBlocks = 9;
    private const float LeastPower = 0.015f, LeastPeople = 0.02f;

    // 一座台
    public sealed class Block
    {
        public SocialClass Class;
        public string Name, Cause, LongCause;
        public float Power, People, Anger, Held, Mobilised, Sway, Pull, Regard;
        // 当家；又怨又挣得开；带得了头；在联手的一伙里
        public bool Ruling, Free, Leads, Allied;
        public Dictionary<string, float> Estates;
        public List<SocialClass> Pressers;
        public List<(FixedFaction faction, float support)> Sides;
    }

    public sealed class Wave
    {
        public string Id;
        public float At;
        public List<SocialClass> Up, Down, Burdened;
    }

    public sealed class Trouble
    {
        public SocialClass Class;
        public ClassMovement Movement;
        public int Years;
        public string Effect;
        public float Loss;
    }

    public sealed class Model
    {
        public Kingdom Seat;
        public bool Empire;
        public List<Block> Blocks = new();
        public List<Wave> Waves = new();
        public List<Trouble> Troubles = new();
        public List<(string effect, float value)> Losses = new();
        public List<SocialClass> Coalition = new();
        public float Odds;
        public ClassMovementSystem.Standoff Standoff;

        public Block Of(SocialClass? social) => social == null ? null : Blocks.FirstOrDefault(block => block.Class == social);
        public Block Ruler => Blocks.FirstOrDefault(block => block.Ruling);
        public Block Angriest => Blocks.Where(block => block.Anger >= ClassMap.Restless).OrderByDescending(block => block.Anger).FirstOrDefault();
    }

    private (bool empire, long id) _of = (false, -1L);
    private double _at;
    private Model _model;

    private Model For(InstitutionRealm realm, Kingdom seat, List<FixedFaction> factions)
    {
        double now = World.world.getCurWorldTime();
        (bool, long) key = realm.IsEmpire ? (true, realm.Empire.getID()) : (false, seat.id);
        if (_model != null && _of == key && now >= _at && now - _at < Fresh) return _model;
        if (_of != key) _pick = null;
        _of = key;
        _at = now;
        return _model = Build(realm, seat, factions);
    }

    public static Model Build(InstitutionRealm realm, Kingdom seat, List<FixedFaction> factions)
    {
        ClassRules rules = ClassRules.Config;
        Dictionary<SocialClass, float> people = ClassPowerSystem.WithSoldiers(realm, InstitutionSystem.BuildClassShares(realm));
        ClassPowerSystem.Shares(realm, people);
        InstitutionEmpireState host = realm.State;
        ClassStruggleState state = host?.classes;
        var model = new Model { Seat = seat, Empire = realm.IsEmpire };
        if (state == null || state.power.Count == 0) return model;
        SocialClass? ruler = ClassPowerSystem.Ruling(state);
        float head = Mathf.Max(0.0001f, people.Values.Sum());
        foreach (SocialClass social in ClassRules.All.OrderByDescending(social => ClassRules.Get(state.power, social)))
        {
            float power = ClassRules.Get(state.power, social), share = ClassRules.Get(people, social) / head;
            if (power < LeastPower && share < LeastPeople || model.Blocks.Count >= MostBlocks) continue;
            float anger = ClassRules.Get(host.class_grievances, social);
            bool leads = ClassMovementSystem.CanLead(host, state, social);
            model.Blocks.Add(new Block
            {
                Class = social, Name = social.ToTranslate(), Power = power, People = share, Anger = anger, Held = ClassRules.Get(state.held, social),
                Mobilised = ClassRules.Get(host.class_mobilization, social), Sway = ClassRules.Get(state.sway, social), Pull = ClassRules.Get(state.pull, social),
                Regard = ClassRules.Get(state.regard, social), Cause = InstitutionSystem.ShortGrievanceCause(realm, social),
                LongCause = InstitutionSystem.GetSocialGrievanceCause(host, social), Ruling = social == ruler, Leads = leads,
                Free = leads && social != ruler && anger >= rules.join_grievance, Allied = state.coalition.Count > 1 && state.coalition.Contains(social),
                Estates = ClassPowerSystem.Estates(realm, social, people),
                Pressers = ClassRules.All.Where(presser => rules.PressOf(presser, social) * ClassRules.Get(state.power, presser) >= 0.02f)
                    .OrderByDescending(presser => rules.PressOf(presser, social) * ClassRules.Get(state.power, presser)).Take(3).ToList(),
                Sides = factions.Where(faction => !faction.Ban && faction.ClassSupport != null && faction.ClassSupport.TryGetValue(social, out float support) && support >= 0.5f)
                    .Select(faction => (faction, faction.ClassSupport[social])).OrderByDescending(item => item.Item2).ToList()
            });
        }
        bool Here(SocialClass social) => ClassRules.Get(state.power, social) >= 0.005f;
        List<SocialClass> Named(Dictionary<SocialClass, float> map) =>
            map.Where(pair => pair.Value > 0.05f && Here(pair.Key)).OrderByDescending(pair => pair.Value).Select(pair => pair.Key).ToList();
        foreach (ClassTide tide in rules.tides.Where(tide => ClassPowerSystem.Tide(state, tide.id) >= 0.08f).OrderByDescending(tide => ClassPowerSystem.Tide(state, tide.id)))
            model.Waves.Add(new Wave { Id = tide.id, At = ClassPowerSystem.Tide(state, tide.id), Up = Named(tide.rise), Down = Named(tide.fall), Burdened = Named(tide.burden) });
        foreach (KeyValuePair<SocialClass, ClassMovement> pair in state.movements)
        {
            int years = ClassMovementSystem.Years(pair.Value);
            ClassAct act = rules.acts.FirstOrDefault(found => found.id == pair.Value.act);
            // 近代工潮的减产另算，不记在税里(见 ClassMovementSystem.Tally)
            bool apart = pair.Key == SocialClass.Labour && LabourSystem.Applies(realm.Empire);
            model.Troubles.Add(new Trouble
            {
                Class = pair.Key, Movement = pair.Value, Years = years, Effect = act?.effect ?? "",
                Loss = apart ? 0f : rules.Bite(act, ClassRules.Get(state.power, pair.Key), pair.Value.heat, years)
            });
        }
        model.Troubles = model.Troubles.OrderByDescending(trouble => ClassRules.Get(state.power, trouble.Class) * (0.3f + trouble.Movement.heat)).ToList();
        model.Losses = state.losses.Where(pair => pair.Value >= (pair.Key == "legitimacy" ? 0.5f : 0.005f))
            .OrderByDescending(pair => pair.Key == "legitimacy" ? pair.Value / 100f : pair.Value).Select(pair => (pair.Key, pair.Value)).ToList();
        if (state.coalition.Count > 1)
        {
            model.Coalition = state.coalition.ToList();
            model.Odds = rules.Odds(state.coalition[0], state.coalition, state.power, host.class_grievances, host.class_mobilization, host.social_suppression);
        }
        else
            model.Standoff = model.Troubles.Select(trouble => ClassMovementSystem.StandoffOf(realm, trouble.Class)).FirstOrDefault(found => found != null);
        return model;
    }

    // 闹掉了多少："地税 −12%"；正统写分数
    private static string LossText(string effect, float value) =>
        string.Format(LM.Get("class_loss_" + effect), effect == "legitimacy" ? Mathf.RoundToInt(value) : Mathf.RoundToInt(value * 100f));
}
