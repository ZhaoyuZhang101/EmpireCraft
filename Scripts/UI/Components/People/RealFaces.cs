using System;
using System.Collections.Generic;
using System.IO;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 真实人物头像(设置「真实人物头像」，默认关)：开了以后，凡是原版画小人的头像框(模组各窗口与原版人物窗口、列表、底栏)都改画
// 手机终端那套真人头像，同一个人两边是同一张脸(配装与拼图见 FaceComposer)。只换人类；兽人、精灵、矮人与动物照旧。
// 做法：原版头像照常载入，再在它上头盖一张图、把小人收起来；关掉就揭下来。朝堂场景里站着的小人要的是全身，不换(见 SceneParts.Figure)。
// 图集第一次用到才读；拼好的按人缓存，没有头像框在用、又攒多了的才销毁。
public class RealFaces : GamePatch
{
    // 头像框、原版头像蒙版里头都是 16 格宽(框 19.2 格)；原版头像的标准缩放 2.5
    private const float FaceUnits = 16f, VanillaScale = 2.5f;
    private const int KeepLimit = 600;
    // 这么多年前故去的人不照今天的时代穿戴
    private const int OldDeadYears = 60;
    // 火药时代那一档：故人最晚按它穿
    private const int OldDeadTier = 6;
    private static readonly Color DeadTint = new(0.4f, 0.38f, 0.36f, 1f);

    private sealed class Drawn
    {
        public Sprite Sprite;
        public int Users;
    }

    // 盖在头像框里的那张图；销毁时还掉缓存里的占用
    private sealed class FaceView : MonoBehaviour
    {
        public Image Image;
        public string Key;

        private void OnDestroy() => Release(this);
    }

    private static readonly Dictionary<string, Drawn> Cache = new();
    private static FaceComposer _composer;
    private static bool _failed, _warned;

    public static bool Enabled { get; private set; }

    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        try
        {
            var harmony = new Harmony(nameof(RealFaces));
            harmony.Patch(AccessTools.Method(typeof(UnitAvatarLoader), "load", new[] { typeof(Actor) }),
                postfix: new HarmonyMethod(typeof(RealFaces), nameof(AfterLoadActor)));
            harmony.Patch(AccessTools.Method(typeof(UnitAvatarLoader), "load", new[] { typeof(ActorAvatarData), typeof(bool) }),
                postfix: new HarmonyMethod(typeof(RealFaces), nameof(AfterLoadData)));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][头像] 真实人物头像没挂上，照原版: {exception.Message}");
        }
    }

    public static void Set(bool on)
    {
        if (Enabled == on) return;
        Enabled = on;
        // 眼下开着的头像框当场换；没开着的窗口打开时会重画
        foreach (UnitAvatarLoader loader in UnityEngine.Object.FindObjectsOfType<UnitAvatarLoader>())
        {
            if (!on) Hide(loader);
            else if (loader._actor != null) AfterLoadActor(loader, loader._actor);
        }
    }

    public static void AfterLoadActor(UnitAvatarLoader __instance, Actor pActor)
    {
        if (Enabled && pActor?.data != null && pActor.isAlive() && Human(pActor.asset?.id)) Show(__instance, PersonView.Of(pActor));
        else Hide(__instance);
    }

    // 只有长相数据、不知道是谁的：揭下来，由知道的人(PersonAvatar、UIHelper)再盖
    public static void AfterLoadData(UnitAvatarLoader __instance) => Hide(__instance);

    // 照人物表画的人(虚拟族人、故人、纯净地图下的朝臣)
    public static void Show(UnitAvatarLoader loader, Person person)
    {
        if (Enabled && Human(person?.species)) Show(loader, PersonView.Of(person), !person.Alive);
    }

    public static void Show(UnitAvatarLoader loader, PersonView person, bool dead = false)
    {
        if (!Enabled || loader == null || !person.Exists) return;
        try
        {
            string look = dead ? DeadLook(person) : TerminalHost.Look(person, null);
            FaceComposer composer = string.IsNullOrEmpty(look) ? null : Composer();
            if (composer == null)
            {
                Hide(loader);
                return;
            }
            string id = TerminalHost.Pid(person) ?? "", key = composer.KeyOf(look, id);
            if (!Cache.TryGetValue(key, out Drawn drawn)) Cache[key] = drawn = new Drawn { Sprite = Bake(composer.Draw(look, id)) };
            FaceView view = ViewOf(loader) ?? Create(loader);
            drawn.Users++;
            Release(view);
            view.Key = key;
            view.Image.sprite = drawn.Sprite;
            view.Image.color = dead ? DeadTint : Color.white;
            view.gameObject.SetActive(true);
            loader._actor_and_item_container.gameObject.SetActive(false);
            Fit(loader);
            Sweep();
        }
        catch (Exception exception)
        {
            Hide(loader);
            if (_warned) return;
            _warned = true;
            LogService.LogWarning($"[EmpireCraft][头像] {person.Name} 的真实人物头像画不出来，照原版(本局只记一次): {exception}");
        }
    }

    public static void Hide(UnitAvatarLoader loader)
    {
        FaceView view = loader == null ? null : ViewOf(loader);
        if (view == null || !view.gameObject.activeSelf) return;
        view.gameObject.SetActive(false);
        Release(view);
        view.Image.sprite = null;
        loader._actor_and_item_container.gameObject.SetActive(true);
    }

    // 故人压黑(同原版头像的压法，见 UIHelper.CreateAvatarView)
    public static void Dim(UnitAvatarLoader loader)
    {
        FaceView view = loader == null ? null : ViewOf(loader);
        if (view != null) view.Image.color = DeadTint;
    }

    // 头像自己的缩放随种族、身体帧变，脸要跟着框走：抵掉它。改过头像缩放的(UIHelper.FitAvatar)改完再叫一次
    public static void Fit(UnitAvatarLoader loader)
    {
        FaceView view = loader == null ? null : ViewOf(loader);
        if (view == null || !view.gameObject.activeSelf) return;
        var rect = (RectTransform)view.transform;
        float own = loader.transform.localScale.x;
        if (own <= 0f) return;
        if (loader._frame != null)
        {
            rect.localScale = new Vector3(loader._frame.localScale.x, loader._frame.localScale.x, 1f);
            rect.anchoredPosition = Vector2.zero;
            return;
        }
        float scale = VanillaScale * loader.avatarSize / own;
        rect.localScale = new Vector3(scale, scale, 1f);
        // 原版把小人往上挪了一点好让脚踩在地上，脸要对着蒙版正中
        rect.anchoredPosition = -((RectTransform)loader.transform).anchoredPosition / own;
    }

    private static FaceView ViewOf(UnitAvatarLoader loader)
    {
        for (int i = loader.transform.childCount - 1; i >= 0; i--)
            if (loader.transform.GetChild(i).TryGetComponent(out FaceView view)) return view;
        return null;
    }

    private static FaceView Create(UnitAvatarLoader loader)
    {
        var view = new GameObject("RealFace", typeof(RectTransform), typeof(Image)).AddComponent<FaceView>();
        view.Image = view.GetComponent<Image>();
        view.Image.raycastTarget = false;
        view.Image.preserveAspect = true;
        var rect = (RectTransform)view.transform;
        rect.SetParent(loader.transform, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(FaceUnits, FaceUnits);
        rect.SetAsLastSibling();
        return view;
    }

    private static void Release(FaceView view)
    {
        if (view.Key != null && Cache.TryGetValue(view.Key, out Drawn drawn) && drawn.Users > 0) drawn.Users--;
        view.Key = null;
    }

    private static readonly List<string> Idle = new();

    private static void Sweep()
    {
        if (Cache.Count <= KeepLimit) return;
        Idle.Clear();
        foreach (KeyValuePair<string, Drawn> pair in Cache)
            if (pair.Value.Users <= 0) Idle.Add(pair.Key);
        // 都有人用着就先留着，过一百张再看
        if (Cache.Count - Idle.Count > KeepLimit && Idle.Count < 100) return;
        foreach (string key in Idle)
        {
            Sprite sprite = Cache[key].Sprite;
            Cache.Remove(key);
            if (sprite == null) continue;
            UnityEngine.Object.Destroy(sprite.texture);
            UnityEngine.Object.Destroy(sprite);
        }
    }

    private static Sprite Bake(FaceComposer.Face face)
    {
        // 界面上多是缩小了看，带多级纹理免得闪、起毛边。Unity 的行从下往上
        var texture = new Texture2D(face.Side, face.Side, TextureFormat.RGBA32, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(Flip(face.Pixels, face.Side, face.Side));
        texture.Apply(true, true);
        return Sprite.Create(texture, new Rect(0f, 0f, face.Side, face.Side), new Vector2(0.5f, 0.5f), 1f);
    }

    private static Color32[] Flip(byte[] pixels, int width, int height)
    {
        var colors = new Color32[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = ((height - 1 - y) * width + x) * 4;
                colors[y * width + x] = new Color32(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
            }
        return colors;
    }

    // 图集与表。读不出来就一直照原版，不反复试
    private static FaceComposer Composer()
    {
        if (_composer != null || _failed) return _composer;
        Texture2D texture = null;
        try
        {
            string folder = Path.Combine(ModClass._declare.FolderPath, "Assets", "Portraits");
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(Path.Combine(folder, "faces.png")))) throw new InvalidDataException("faces.png");
            Color32[] colors = texture.GetPixels32();
            int width = texture.width, height = texture.height;
            var atlas = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    Color32 color = colors[(height - 1 - y) * width + x];
                    int i = (y * width + x) * 4;
                    atlas[i] = color.r;
                    atlas[i + 1] = color.g;
                    atlas[i + 2] = color.b;
                    atlas[i + 3] = color.a;
                }
            _composer = new FaceComposer(JObject.Parse(File.ReadAllText(Path.Combine(folder, "faces.json"))), atlas, width);
        }
        catch (Exception exception)
        {
            _failed = true;
            LogService.LogWarning($"[EmpireCraft][头像] 真实人物头像的图读不出来，照原版: {exception.Message}");
        }
        if (texture != null) UnityEngine.Object.Destroy(texture);
        return _composer;
    }

    // 人类：原版人类、东方人类、别的模组的人类与夏人
    private static bool Human(string species) =>
        !string.IsNullOrEmpty(species) && (species.IndexOf("human", StringComparison.OrdinalIgnoreCase) >= 0 || AncientWarfareRules.IsXia(species));

    // 故人的外貌依据：生前的国还在就照它，不在的照本族所在的国；做过君主的照君主穿戴，任过官的照官员。
    // 只记得他死在哪年、不记得那时穿什么：早就故去的不穿近代以后的衣裳
    private static string DeadLook(PersonView person)
    {
        Person record = person.Record;
        Kingdom realm = record != null && record.kingdom > 0 ? World.world?.kingdoms?.get(record.kingdom) : null;
        if (realm?.data == null || realm.isRekt())
        {
            SpecificClan clan = person.Identity?._specificClan;
            City seat = clan != null && clan.ancestral_city_id > 0 ? World.world?.cities?.get(clan.ancestral_city_id) : null;
            realm = seat?.data == null || seat.isRekt() ? null : seat.kingdom;
        }
        if (realm?.data == null || realm.isRekt()) return "";
        string role = record?.ruled == true ? realm.IsEmpire() ? "emperor" : "king" : record?.served == true ? "minister" : "commoner";
        string look = TerminalHost.LookText(person.Male, person.Age, role, realm, "", TerminalHost.SkinOf(record));
        if (record == null || record.death < 0d || World.world == null || (World.world.getCurWorldTime() - record.death) / 60d < OldDeadYears) return look;
        string[] parts = look.Split('|');
        parts[4] = "0";
        if (int.TryParse(parts[5], out int tier) && tier > OldDeadTier) parts[5] = OldDeadTier.ToString();
        return string.Join("|", parts);
    }
}
