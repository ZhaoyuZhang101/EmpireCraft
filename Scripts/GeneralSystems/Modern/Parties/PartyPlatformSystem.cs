using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 政党纲领(用户 2026-12-20 "理念和政党还是政府的融合性不够好")。
// 以前政党的理念是改组那一刻贴上的标签，坐标按理念查表写死，选民怎么变党都不动；选票又按亲近程度把一票拆给所有党，
// 人心的变化传到选票上被大幅压平。现在：
//   · 每个党在理念坐标上有自己的纲领位置 = 理念的位置 + 偏移(至多 MaxOffset)；
//   · 每年往本党选民的重心挪 DriftRate，挪得离另一种理念比离本来的更近(差出 RealignMargin)就转向那一种(没有别的党占着的话)；
//   · 选民主投最近的党(见 SplitVote)，亲近程度里纲领远近占六成、党对本阶层的照顾占四成(以前 75/25)；
//   · 组阁按纲领远近谈(见 ParliamentSystem.PoliticalDistance)。
public static class PartyPlatformSystem
{
    public const float MaxOffset = 30f, DriftRate = 0.15f, RealignMargin = 8f;
    public const float IdeologyWeight = 0.6f, ClassWeight = 0.4f;
    // 选票集中的程度：亲近程度差 10 分，得票差 e 倍
    public const float VoteSoftness = 10f;
    private const float BackgroundAdultShare = 0.7f;

    public static IdeologyPoint Offset(FixedFaction party) => IdeologyPoint.From(party?.PlatformOffset);

    public static IdeologyPoint Platform(FixedFaction party) => party == null ? default
        : (PartySystem.GetPosition(party.Ideology) + Offset(party)).Clamped();

    private static void SetOffset(FixedFaction party, IdeologyPoint offset)
    {
        party.PlatformOffset ??= new float[IdeologyAxes.Count];
        offset.Stored().CopyTo(party.PlatformOffset);
    }

    // 落在某点、某阶层的选民对一个党有多亲近(-100~100)：理念按四轴坐标远近，阶层利益按本阶层站位到纲领的远近
    public static float VoterAffinity(IdeologyPoint voter, SocialClass socialClass, FixedFaction party)
    {
        IdeologyPoint platform = Platform(party);
        float ideology = 100f - IdeologyAxes.Distance(voter, platform) * IdeologyAxes.Rules.affinity_scale;
        float interest = IdeologyAxes.Affinity(platform, socialClass);
        return ideology * IdeologyWeight + interest * ClassWeight;
    }

    public static float VoterAffinity(PartyIdeology voter, SocialClass socialClass, FixedFaction party) =>
        VoterAffinity(PartySystem.GetPosition(voter), socialClass, party);

    // 一票怎么分：主投最近的党，次近的分到一点(以前按"亲近+1"的比例拆给所有党)。weights 与 affinity 等长，返回时和为 1
    public static void SplitVote(float[] affinity, float[] weights, int count)
    {
        if (count <= 0) return;
        float max = float.MinValue;
        for (int i = 0; i < count; i++) max = Mathf.Max(max, affinity[i]);
        float sum = 0f;
        for (int i = 0; i < count; i++)
        {
            weights[i] = Mathf.Exp((affinity[i] - max) / VoteSoftness);
            sum += weights[i];
        }
        for (int i = 0; i < count; i++) weights[i] /= sum;
    }

    // 偏移限长
    private static IdeologyPoint Clamp(IdeologyPoint offset, float max)
    {
        float length = Mathf.Sqrt(offset.E * offset.E + offset.P * offset.P + offset.T * offset.T + offset.N * offset.N);
        return length <= max || length <= 0f ? offset : offset * (max / length);
    }

    // 两个党纲领的远近(组阁、合并用)
    public static float Distance(FixedFaction a, FixedFaction b) => IdeologyAxes.Distance(Platform(a), Platform(b));

    // 每年(PartySystem.Update，多党竞争时)：纲领往选民挪，挪远了转向
    public static void Yearly(Empire empire, List<FixedFaction> parties, List<PersonView> citizens)
    {
        if (empire == null || parties == null || parties.Count == 0) return;
        int n = parties.Count;
        var center = new IdeologyPoint[n];
        var mass = new float[n];
        var affinity = new float[n];
        var weights = new float[n];
        bool universal = PartySystem.HasUniversalSuffrage(empire);
        if (CityPopulationSystem.AbstractPopulationEnabled)
        {
            foreach (City city in CityPopulationSystem.CitiesOf(empire.kingdoms_list))
            {
                CityPopulationData data = CityPopulationSystem.Get(city);
                if (data?.groups == null) continue;
                foreach (PopGroup group in data.groups)
                {
                    float adults = group.Background * BackgroundAdultShare;
                    if (adults <= 0f || !universal && !PartySystem.Enfranchised(group.social_class)) continue;
                    IdeologyPoint position = CityPopulationSystem.GroupPoint(group);
                    for (int i = 0; i < n; i++) affinity[i] = VoterAffinity(position, group.social_class, parties[i]);
                    SplitVote(affinity, weights, n);
                    for (int i = 0; i < n; i++)
                    {
                        center[i] += position * (adults * weights[i]);
                        mass[i] += adults * weights[i];
                    }
                }
            }
        }
        foreach (PersonView person in citizens ?? new List<PersonView>())
        {
            SocialClass socialClass = PartyPeople.ClassOf(person);
            if (!universal && !PartySystem.Enfranchised(socialClass)) continue;
            IdeologyPoint position = PartyPeople.PointOf(person);
            for (int i = 0; i < n; i++) affinity[i] = VoterAffinity(position, socialClass, parties[i]);
            SplitVote(affinity, weights, n);
            for (int i = 0; i < n; i++)
            {
                center[i] += position * weights[i];
                mass[i] += weights[i];
            }
        }

        var represented = new HashSet<PartyIdeology>(parties.Select(party => party.Ideology));
        for (int i = 0; i < n; i++)
        {
            FixedFaction party = parties[i];
            if (mass[i] <= 0f) continue;
            IdeologyPoint platform = Platform(party);
            IdeologyPoint target = platform + (center[i] * (1f / mass[i]) - platform) * DriftRate;
            SetOffset(party, Clamp(target - PartySystem.GetPosition(party.Ideology), MaxOffset));
            platform = Platform(party);
            float own = IdeologyAxes.Distance(platform, PartySystem.GetPosition(party.Ideology));
            if (own < RealignMargin) continue;
            PartyIdeology? nearest = PartySystem.UnlockedIdeologies(empire)
                .Where(ideology => ideology != party.Ideology && !represented.Contains(ideology) && !IdeologyFamilies.IsAncient(ideology))
                .OrderBy(ideology => IdeologyAxes.Distance(platform, PartySystem.GetPosition(ideology)))
                .Select(ideology => (PartyIdeology?)ideology).FirstOrDefault();
            if (!nearest.HasValue || IdeologyAxes.Distance(platform, PartySystem.GetPosition(nearest.Value)) + RealignMargin > own) continue;
            PartyIdeology before = party.Ideology;
            if (party.GetAnyTFactionRuns() != null) continue;
            represented.Remove(before);
            represented.Add(nearest.Value);
            PartySystem.Realign(empire, party, nearest.Value);
            SetOffset(party, Clamp(platform - PartySystem.GetPosition(nearest.Value), MaxOffset));
            EventRecorder.Record(empire, string.Format(LM.Get("party_platform_realign_history"), empire.GetEmpireFullName(),
                party.Name, PartySystem.GetIdeologyName(before), PartySystem.GetIdeologyName(nearest.Value)));
        }
    }
}
