using EmpireCraft.Scripts.Enums;

namespace EmpireCraft.Scripts.Data;

// 以一城为食邑的爵位(见 CityPeerageSystem)：城归郡县治理，持爵的人只分这座城的一份税
public sealed class CityPeerage : HeldPeerage
{
    // 侯(封国诸子)或王(封国削到只剩一城，改设郡县后留下的王号)
    public PeeragesLevel level = PeeragesLevel.peerages_4;
    // 持爵人的族谱身份与名字
    public long holder = -1L;
    public string holder_name = "";
    // 食税不足一文的零头
    public double carry;
}
