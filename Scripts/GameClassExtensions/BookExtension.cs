using System.Collections.Generic;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GameClassExtensions;

// 原版书籍的扩展数据：记住写书时作者属于哪个模组文化(文化藏书窗口按这个归类)；
// 名著还记住自己是哪部名著、出自哪个文化、已经启发过哪些文化——书被别的文化读到时，那个文化也受到启发。
public static class BookExtension
{
    // 有正文的书的一卷
    public sealed class BookVolume
    {
        // 出自哪篇存稿(见 ScribeArchive)，再成书时按它换新
        public string key = "", title = "", text = "";
    }

    public class BookExtraData : ExtraDataBase
    {
        public string landmark_id = "";
        // 写书时作者的模组文化
        public string culture = "";
        public string origin_culture = "";
        public List<string> inspired_cultures = new();
        // 理念著作(见 SpeechFreedomSystem)：宣扬的理念(PartyIdeology 名)；空 = 不是理念著作
        public string ideology = "";
        // 史书传记(见 LibrarySystem)：annals 正史、life 传记；记的是哪国、哪个人；各卷正文。寻常书没有这几项，不写进存档
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string kind;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string subject;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<BookVolume> volumes;
        // 正文出自写作接口
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool ai;
    }

    // 不创建扩展，只看这本书是不是理念著作
    public static bool TryGetIdeologyTreatise(this Book book, out BookExtraData data)
    {
        data = book.Peek();
        return data != null && !string.IsNullOrEmpty(data.ideology);
    }

    public static BookExtraData GetOrCreate(this Book book, bool isSave = false) =>
        book.GetOrCreate<Book, BookExtraData>(isSave);

    // 不创建扩展；没有就是空
    public static BookExtraData Peek(this Book book) => book == null ? null : ExtensionManager<Book, BookExtraData>.GetOrCreate(book, true);

    // 不创建扩展，只看这本书是不是名著(读书补丁每次都会问，普通书不应该因此挂上空扩展)
    public static bool TryGetLandmark(this Book book, out BookExtraData data)
    {
        data = book.Peek();
        return data != null && !string.IsNullOrEmpty(data.landmark_id);
    }
}
