using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 霸府时局里挟制天子的权臣(见 HegemonCourt；用户 2026-12-18 选"并坐")：天子住在权臣的都城，那里画一枚权臣的大印(直脚官帽)，
// 外圈一道金环是他的权威攒到几成，天子的印小一号挨在左肩。奉天子还都以后，两枚各画在各自的都城。
// 他号召诸镇讨僭越时，从他的都城画金色虚线箭头到应召的各镇，箭头旁挂一卷诏书(见 EdictArrows)。
public static partial class EmperorMarkerRenderer
{
    public const string HegemonTooltipType = "empirecraft_hegemon_marker";
    private const string MinisterCrown = "ui/icons/emperor/marker_minister", GaugeBack = "ui/icons/emperor/marker_gauge",
        GaugeFill = "ui/icons/emperor/marker_gauge_fill";
    // 天子挨着权臣时的大小、离权臣印心多远；金环比印大多少(38 像素比 28 像素)
    private const float BesideScale = 0.72f, GaugeScale = 38f / 28f;
    private static readonly Vector2 Beside = new(-29f, 19f);
    // 权臣的印面一律米金(黑官帽在深国色上看不清)
    private static readonly Color MinisterField = new Color32(232, 206, 150, 255);
    private static readonly Dictionary<long, (Vector3 at, Vector3 target, float speed)> DrawnMinister = new();

    // 权臣那一枚。返回天子是不是就住在他都城里(要挨着画)
    private static bool AddMinister(Camera camera, Empire empire)
    {
        Kingdom holder = HegemonCourt.HolderOf(empire);
        WorldTile tile = holder?.capital?.getTile();
        if (tile == null) return false;
        Vector3 at = Glide(DrawnMinister, empire.data.id, tile.posV);
        if (OnScreen(camera, at, out Vector2 screen))
            Entries.Add(new Entry
            {
                Kind = Kind.Minister, Id = empire.data.id, Screen = screen, At = at, Color = MinisterField,
                Crown = Load(MinisterCrown), Gauge = Mathf.Max(0.001f, HegemonCourt.AuthorityShare(empire))
            });
        EdictArrows.Collect(camera, holder, HegemonCourt.Called(empire));
        return EmperorTourSystem.Home(empire) == holder.capital;
    }

    // 金环：底下一圈暗槽，上面按权威几成从正上方顺时针填
    private static void DrawGauge(Mark mark, float share)
    {
        bool shown = share > 0f;
        if (!shown && mark.Gauge == null) return;
        if (mark.Gauge == null)
        {
            mark.Gauge = Wide(Layer(mark.Root, "Gauge", Load(GaugeBack)));
            mark.GaugeFill = Wide(Layer(mark.Root, "GaugeFill", Load(GaugeFill)));
            mark.GaugeFill.type = Image.Type.Filled;
            mark.GaugeFill.fillMethod = Image.FillMethod.Radial360;
            mark.GaugeFill.fillOrigin = (int)Image.Origin360.Top;
            mark.GaugeFill.fillClockwise = true;
            mark.GaugeFill.transform.SetAsFirstSibling();
            mark.Gauge.transform.SetAsFirstSibling();
        }
        if (mark.Gauge.gameObject.activeSelf != shown)
        {
            mark.Gauge.gameObject.SetActive(shown);
            mark.GaugeFill.gameObject.SetActive(shown);
        }
        if (shown && !Mathf.Approximately(mark.GaugeFill.fillAmount, share)) mark.GaugeFill.fillAmount = share;
    }

    private static Image Wide(Image image)
    {
        var rect = (RectTransform)image.transform;
        float over = (GaugeScale - 1f) * 0.5f;
        rect.anchorMin = new Vector2(-over, -over);
        rect.anchorMax = new Vector2(1f + over, 1f + over);
        return image;
    }

    // 悬停过的那枚提到了最上层：放开以后排回原来的先后(天子的小印压在权臣的大印上面)
    private static void Reorder()
    {
        for (int i = 0; i < Marks.Count; i++) Marks[i].Root.SetSiblingIndex(i);
    }

    // 权臣标记的悬停详情
    public static void ShowHegemonTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        Empire empire = data?.kingdom?.GetEmpire();
        Kingdom holder = HegemonCourt.HolderOf(empire);
        if (holder == null) return;
        PersonView ruler = holder.RulerPerson();
        string colorHex = holder.getColor()?.color_text ?? "#E8BC55";
        tooltip.clear();
        tooltip.setTitle(ruler.Name, HegemonCourt.TitleOf(holder), colorHex);
        tooltip.addLineText(LM.Get("hegemon_mark_hold"), $"{empire.EmperorPerson.Name}({empire.GetEmpireFullName()})",
            empire.getColor()?.color_text ?? Plain, pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get("hegemon_mark_authority"), $"{Mathf.Max(0f, empire.data.hegemon_authority):0} / 100", "#FFD257", pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get("hegemon_mark_throne"), $"{Mathf.Max(0f, empire.data.hegemon_throne):0}", Plain, pPercent: false, pLocalize: false);
        var (paying, lords) = HegemonCourt.Tribute(empire);
        tooltip.addLineText(LM.Get("hegemon_mark_tribute"), $"{paying} / {lords}", Plain, pPercent: false, pLocalize: false);
        if (HegemonCourt.CallTarget(empire) is Empire foe)
        {
            tooltip.addLineText(LM.Get("hegemon_mark_foe"), foe.GetEmpireFullName(), foe.getColor()?.color_text ?? "#E07A5F", pPercent: false, pLocalize: false);
            tooltip.addLineText(LM.Get("hegemon_mark_answer"), string.Join(LM.Get("command_list_separator"),
                HegemonCourt.Called(empire).Select(lord => lord.GetKingdomName())), "#7CD27C", pPercent: false, pLocalize: false);
        }
        tooltip.addLineText(LM.Get("hegemon_mark_next"), HegemonCourt.NextText(empire), "#F2EBCF", pPercent: false, pLocalize: false);
        TraitTooltipRow.Show(tooltip, ruler.Traits());
    }
}
