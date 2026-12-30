namespace EmpireCraft.Scripts.Data;

// 一国递给教廷的婚姻官司(见 WedlockSystem)，存在 KingdomExtraData.wedlock
public sealed class WedlockCase
{
    public const int Annul = 0, Legitimate = 1;
    public int kind;
    // 正判着的：谁递的、为谁(正室或私生子)、何时递的(-1 = 没有)
    public long ruler = -1L, person = -1L;
    public double asked_at = -1d;
    public bool paid;
    // 上回不准：哪一样、何时、是谁求的
    public int denied_kind;
    public double denied_at = -1d;
    public long denied_ruler = -1L;
}
