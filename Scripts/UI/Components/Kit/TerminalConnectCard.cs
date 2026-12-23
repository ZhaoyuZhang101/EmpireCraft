using EmpireCraft.Scripts.Terminal;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 「扫码入席」卡(用户 2026-11-11 进游戏开了终端模式后："开启后倒是告诉我手机怎么连啊，不行给我生成个二维码我扫描也成")：
// 终端模式一开，设置页和终端窗口里当场给出二维码、配对码、各个地址；怎么连、连不上先查什么在悬停里。
// 二维码里是带配对码的整条地址，手机扫了直接进；配成一部手机后配对码会换，卡片跟着重画(见 TerminalHost.NotifyWindows)
public static class TerminalConnectCard
{
    private const int Quiet = 4;
    private static Texture2D _texture;
    private static string _textureFor;

    public static void Draw(Pane pane, float x, float y, float width, float height, UnityAction redraw)
    {
        Pane card = pane.Card(x, y, width, height, LM.Get("terminal_card_connect"), "envoy", null, TerminalHost.Enabled);
        if (!TerminalHost.Enabled)
        {
            card.Empty("envoy", LM.Get("terminal_empty_off"));
            card.Hit(0f, 0f, card.W, card.H, null, LM.Get("terminal_empty_off"), LM.Get("terminal_hint_off"));
            return;
        }
        TerminalHost.EnsureNow();
        if (!TerminalHost.Running)
        {
            card.Paragraph(0f, 4f, card.W, string.Format(LM.Get("terminal_connect_failed"), TerminalHost.Port), ShellColors.Orange);
            return;
        }
        // 接着联机大厅：二维码直通大厅里本机的房间(见 TerminalHost.PairUrl)，其余地址照旧列着备用
        bool lobby = TerminalHost.LobbyOnline, outside = TerminalHost.PublicUrl.Length > 0;
        int lines = 1 + (lobby ? 1 : 0) + (outside ? 1 : 0) + (TerminalHost.FixedReady ? 1 : 0) + (TerminalHost.Lan ? 0 : 1);
        float side = Mathf.Min(card.W, card.H - 30f - 40f - lines * 32f - 18f), left = (card.W - side) / 2f, at = side + 6f;
        Texture2D code = Code(TerminalHost.PairUrl());
        if (code != null && side > 60f)
        {
            Pane holder = card.Sub(left, 0f, side, side, "TerminalQr");
            RawImage image = holder.Object.AddComponent<RawImage>();
            image.texture = code;
            image.raycastTarget = false;
            card.Hit(left, 0f, side, side, null, LM.Get("terminal_card_connect"), LM.Get(lobby ? "terminal_connect_lobby" : outside
                ? "terminal_connect_public" : "terminal_connect_scan") + "\n\n" + LM.Get("terminal_connect_manual") + "\n\n" + LM.Get("terminal_connect_firewall"));
        }
        card.Text(TerminalHost.Code, 0f, at, card.W, 32f, ShellColors.Gold, 26f, TextAnchor.MiddleCenter);
        card.Hit(0f, at, card.W, 32f, null, LM.Get("terminal_code"), LM.Get("terminal_connect_manual"));
        at += 36f;
        card.Button(LM.Get("terminal_new_code"), card.W / 2f - 80f, at, 160f, 32f, () =>
        {
            TerminalHost.NewCode();
            redraw();
        }, true);
        at += 40f;
        if (!TerminalHost.Lan)
        {
            card.Text(LM.Get("terminal_connect_local"), 0f, at, card.W, 28f, ShellColors.Orange, 14f);
            at += 32f;
        }
        if (lobby) at += Address(card, at, "terminal_room_url", TerminalHost.RoomUrl + "/", LM.Get("terminal_connect_lobby"));
        if (outside) at += Address(card, at, "terminal_public_url", TerminalHost.PublicUrl, LM.Get("terminal_connect_public"));
        at += Address(card, at, "terminal_address", "http://" + TerminalHost.PrimaryAddress(), LM.Get("terminal_connect_scan"));
        // 固定地址：电脑的地址变了、换台电脑开游戏都还是它(加到手机桌面用这个)
        if (TerminalHost.FixedReady) Address(card, at, "terminal_fixed", "http://" + TerminalHost.FixedAddress, LM.Get("terminal_connect_fixed"));
    }

    // 地址放在框里，点进去能整条选中复制；改了不算数
    private static float Address(Pane card, float y, string key, string address, string tip)
    {
        float label = 74f;
        card.Text(LM.Get(key), 0f, y, label, 28f, ShellColors.Muted, 14f);
        card.Hit(0f, y, label, 28f, null, LM.Get(key), tip);
        card.Input(label + 4f, y, card.W - label - 4f, 28f, address, null, _ => { }, 200);
        return 32f;
    }

    // 白底黑码，四周留四格白边；一格一个像素，点采样放大
    internal static Texture2D Code(string url)
    {
        if (_texture != null && _textureFor == url) return _texture;
        bool[,] modules = TerminalQr.Encode(url);
        if (modules == null) return null;
        int size = modules.GetLength(0), side = size + Quiet * 2;
        var pixels = new Color32[side * side];
        var white = new Color32(255, 255, 255, 255);
        var black = new Color32(0, 0, 0, 255);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = white;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            if (modules[y, x]) pixels[(side - 1 - (y + Quiet)) * side + x + Quiet] = black;
        if (_texture != null) Object.Destroy(_texture);
        _texture = new Texture2D(side, side, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        _texture.SetPixels32(pixels);
        _texture.Apply(false);
        _textureFor = url;
        return _texture;
    }
}
