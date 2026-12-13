using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 成员国、属国两页共用的底子：一张按国上色的图、选中的一国(旗、君主、几个数、关系)、名单翻页。点图点名单都是选中
public abstract class RealmListPage
{
    protected readonly Action Redraw;
    // 君主去谋划页
    protected readonly Action<PersonView> Scheme;
    protected Kingdom Core;
    protected Empire Empire;
    protected int Filter, Mode, At;
    protected string Word = "";
    private long _picked = -1L;

    protected RealmListPage(Action redraw, Action<PersonView> scheme)
    {
        Redraw = redraw;
        Scheme = scheme;
    }

    public void Reset()
    {
        _picked = -1L;
        Filter = Mode = At = 0;
        Word = "";
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
    }

    public void Draw(RealmShell shell, Kingdom realm)
    {
        Core = realm;
        Empire = realm.GetEmpire();
        Draw(shell.OpenPage());
    }

    protected abstract void Draw(Pane page);

    // 选中的那一国；名单里没有了就认第一个
    protected int Chosen(IReadOnlyList<Kingdom> shown)
    {
        for (int i = 0; i < shown.Count; i++)
            if (shown[i].id == _picked) return i;
        return 0;
    }

    protected void Pick(Kingdom kingdom, IReadOnlyList<Kingdom> shown, int size)
    {
        _picked = kingdom.id;
        for (int i = 0; i < shown.Count; i++)
            if (shown[i] == kingdom) At = i / size;
        Redraw();
    }

    protected void Sift(int filter)
    {
        Filter = filter;
        At = 0;
        Redraw();
    }

    protected void Shade(int mode)
    {
        Mode = mode;
        At = 0;
        Redraw();
    }

    protected bool Matches(Kingdom kingdom) => Word.Length == 0 || kingdom.GetKingdomFullName().Contains(Word) || kingdom.GetKingdomName().Contains(Word);

    // 按国上色的图：color 给空的是不相干的国家，压暗；ring 描金边，flags 里的插旗
    protected void Map(Pane card, string key, ICollection<Kingdom> focus, string legend, Func<Kingdom, Color32?> color, Kingdom ring, ICollection<Kingdom> flags,
        Func<Kingdom, string> tell, Action<Kingdom> pick) =>
        ShellMap.Place(card, 0f, 0f, card.W, card.H, key, focus, legend, (map, say) =>
        {
            Color32[] tones = map.Kingdoms.Select(kingdom => color(kingdom) ?? RealmMiniMap.QuietColor).ToArray();
            var pixels = new Color32[map.Owner.Length];
            for (int at = 0; at < pixels.Length; at++)
            {
                int owner = map.Owner[at];
                pixels[at] = owner >= 0 ? tones[owner] : owner == -2 ? RealmMiniMap.Water : RealmMiniMap.Wild;
            }
            RealmMiniMap.Outline(map, pixels, map.Owner, owner => owner >= 0 && map.Kingdoms[owner] == ring, ShellColors.Gold);
            var frame = new ClaimTargetMap.Frame
            {
                Width = map.Width, Height = map.Height, Pixels = pixels,
                OnClick = (px, py) =>
                {
                    int owner = map.Owner[py * map.Width + px];
                    if (owner >= 0) pick(map.Kingdoms[owner]);
                },
                OnHover = (px, py) =>
                {
                    int owner = px < 0 ? -1 : map.Owner[py * map.Width + px];
                    say(owner < 0 ? null : tell(map.Kingdoms[owner]));
                }
            };
            ShellMap.PlantFlags(frame, map, flags, 0);
            return frame;
        });

    // 深浅：按占最大者的份额由暗到亮
    protected static Color32 Tint(Color32 color, float share) => RealmMiniMap.Mix(RealmMiniMap.QuietColor, color, 0.3f + 0.7f * Mathf.Sqrt(Mathf.Clamp01(share)));

    // 旗、国君、名分，右边国君小像；返回用掉的高
    protected float Identity(Pane card, Kingdom kingdom, string line, Color32 lineColor)
    {
        card.Flag(kingdom, 0f, 2f, 94f, () => KingdomOverviewWindow.Open(kingdom));
        PersonView ruler = kingdom.RulerPerson();
        float x = 106f, width = card.W - x - 68f;
        string peerage = ruler.Alive ? ShellPeople.Peerage(ruler) : "";
        card.Text(ruler.Alive ? ruler.Name : "—", x, 8f, width, 24f, ruler.Alive ? ShellColors.Gold : ShellColors.Orange, 17f);
        card.Text(string.IsNullOrWhiteSpace(peerage) ? ruler.Alive ? ShellPeople.Rank(ruler) : LM.Get("office_vacant") : peerage, x, 32f, width, 20f, ShellColors.Text, 14f);
        card.Text(line, x, 52f, card.W - x - 4f, 20f, lineColor, 14f);
        card.Avatar(ruler, card.W - 58f, 0f, 54f, null, ruler.Alive ? () => ShellPeople.Open(ruler) : null, kingdom);
        card.Fill(0f, 77f, card.W, 2f, ShellColors.Rule);
        return 84f;
    }

    // 本国对本朝的好感(原版外交的账)：−100 到 100 铺满一条
    protected float Feeling(Pane card, float y, Kingdom kingdom, string label)
    {
        int opinion = World.world.diplomacy?.getOpinion(kingdom, Core)?.total ?? 0;
        card.Meter(0f, y, card.W, "shield", label, (Mathf.Clamp(opinion, -100, 100) + 100f) / 200f,
            opinion >= 20 ? ShellColors.For : opinion <= -20 ? ShellColors.Against : ShellColors.Hex(0xB08A3E), opinion.ToString(), 76f);
        return y + 33f;
    }

    protected int Opinion(Kingdom kingdom) => World.world.diplomacy?.getOpinion(kingdom, Core)?.total ?? 0;

    protected static string Wars(Kingdom kingdom)
    {
        List<War> wars = kingdom.getWars().Where(war => war?.data != null && !war.hasEnded()).ToList();
        return wars.Count == 0 ? null : string.Join("\n", wars.Take(4).Select(war =>
            string.Format(LM.Get("zhou_tag_war"), (war.isAttacker(kingdom) ? war.main_defender : war.main_attacker)?.GetKingdomName() ?? "?")));
    }
}
