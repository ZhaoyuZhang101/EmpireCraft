using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;

// 派矿监税使(阉党的议题，内帑紧时才议，见 MiningCommissioners)：宦官分赴有矿、有市的直辖之城收矿税、商税进内帑；十年一次
public class TempFac_派矿监税使 : LateDynastyClaim<TempFac_派矿监税使>
{
    public override int CooldownYears => 10;

    public override void Execute() => Run();

    protected override string Carry(Empire empire) =>
        MiningCommissioners.Dispatch(empire, ProposerFaction?.GetLeaderPerson() ?? default);
}
