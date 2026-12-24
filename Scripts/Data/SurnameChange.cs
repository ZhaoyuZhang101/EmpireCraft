namespace EmpireCraft.Scripts.Data;

// 族谱上记的一次改姓(见 LineageBook)：本姓、改成的姓、缘由、逼他改姓的那一朝。复了本姓就从谱上这一条往回退
public sealed class SurnameChange
{
    // 本姓(宗族的姓)与本氏(华夏支脉的氏，没有为空)
    public string from = "";
    public string from_shi = "";
    // 改成的姓
    public string to = "";
    // 缘由：flee 避祸(清算之后)、reform 易俗改制、manual 宗族窗口手改、grant 赐国姓(见 SurnameGrantSystem)
    public string reason = "";
    // 逼他改姓的那一朝(CompanyRealm.Key；-1 = 没有)与那一朝当时的皇族始祖宗族(换了姓就算缘由没了)
    public long realm_key = -1L;
    public long ruling_clan = -1L;
    public double at = -1d;
    // 赐姓那一朝当时的国号(受赐之家日后立国可接着用，见 RealmNamingSystem.SelectGrantedName)
    public string realm_name = "";
}
