using EmpireCraft.Scripts.HelperFunc;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Terminal;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 终端(参考稿 Tasks/ui-mockups/full/e02.png；模组设置左栏的「终端」打开)：终端模式的电脑这一头，见 TerminalHost。四页：
//   · 连接：这台电脑的地址、外网地址、组网地址，开关；右边扫码卡；
//   · 席位：在世君主一人一格(点一位交给选中的席位；别的席位领着的标出来、点不动)，右边扫码卡与席位单(点一行选中，收回君主、除名)；
//   · 线路：联机大厅走哪条线路、房间名、公开还是凭码；
//   · 管理：管理员码(只在这里显示)、席位上限、时代锁定。
// 手机上没有所领之君时自己也能挑；这里是离开电脑前先替它定好(用户 2026-11-11 "离开电脑前先选定一个政体")
public class TerminalWindow : ShellWindow<TerminalWindow>
{
    private const string Connect = "connect", Seats = "seats", Lines = "lines", Admin = "admin";
    private const int PerPage = 10;
    private const float Side = 300f, Gap = 8f;

    private string _page = Connect, _seat, _search = "";
    // 席位页的筛选：0 全部、1 有人领、2 空着
    private int _filter, _turn;

    protected override void OnOpen()
    {
        _seat = null;
        _search = "";
        _filter = _turn = 0;
        _page = TerminalHost.Enabled && TerminalHost.Seats().Count > 0 ? Seats : Connect;
    }

    // 配对码、席位、谁领着谁变了(见 TerminalHost.NotifyWindows)：开着就重画
    public static void RefreshIfOpen()
    {
        if (Instance != null && Instance.gameObject.activeInHierarchy) Instance.Refresh();
    }

    private TerminalHost.Seat Selected(List<TerminalHost.Seat> seats) =>
        seats.FirstOrDefault(seat => seat.Token == _seat) ?? seats.FirstOrDefault();

    private static string Status() => !TerminalHost.Enabled ? LM.Get("terminal_status_off")
        : TerminalHost.Running ? LM.Get(TerminalHost.Lan ? "terminal_status_lan" : "terminal_status_local")
        : string.IsNullOrEmpty(TerminalHost.Error) ? LM.Get("terminal_status_starting")
        : string.Format(LM.Get("terminal_status_failed"), TerminalHost.Port);

    private UnityAction Then(Action action) => () =>
    {
        action();
        Refresh();
    };

    private UnityAction Go(string page) => Then(() =>
    {
        _page = page;
        _turn = 0;
    });

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        bool on = TerminalHost.Enabled;
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("envoy"), Nation = ShellArt.DefaultNation, Name = LM.Get("terminal_title"), Line = Status(),
            Title = LM.Get("terminal_title"), Facts = LM.Get(on ? "terminal_hint_on" : "terminal_hint_off"),
            Foot = new List<(Sprite, string, UnityAction, string)>
            {
                (null, LM.Get("terminal_refresh"), Refresh, null),
                (null, LM.Get(on ? "terminal_turn_off" : "terminal_turn_on"), Then(() => ModSettingsWindow.SetSwitch("terminal_mode_toggle", !on)), null)
            }
        }, _page, new[]
        {
            new RailNavItem { Id = Connect, Label = LM.Get("terminal_nav_connect"), Icon = ShellArt.Icon("envoy"), Open = Go(Connect) },
            new RailNavItem
            {
                Id = Seats, Label = LM.Get("terminal_kpi_seats"), Icon = ShellArt.Icon("crown"), Open = Go(Seats), Count = on ? TerminalHost.Seats().Count.ToString() : null
            },
            new RailNavItem { Id = Lines, Label = LM.Get("terminal_nav_lines"), Icon = ShellArt.Icon("road_connect"), Open = Go(Lines) },
            new RailNavItem { Id = Admin, Label = LM.Get("terminal_card_admin"), Icon = ShellArt.Icon("keys"), Open = Go(Admin) }
        });
    }

    // ───────── 右边 ─────────
    protected override void DrawPage(Pane page)
    {
        List<TerminalHost.Seat> seats = TerminalHost.Seats();
        List<TerminalHost.RulerInfo> rulers = _page == Seats && TerminalHost.Enabled ? Shown() : null;
        int pages = rulers == null ? 1 : Mathf.Max(1, (rulers.Count + PerPage - 1) / PerPage);
        _turn = Mathf.Clamp(_turn, 0, pages - 1);

        // 页首：席位几个、领着君主的几个、世界流速；席位页左边是筛选与搜索
        (string, string, Color32, string)[] facts =
        {
            ("people", $"{seats.Count} / {TerminalPairing.Limit}", ShellColors.Text, LM.Get("terminal_kpi_seats")),
            ("crown", seats.Count(seat => seat.Held || TerminalHost.OpenRealmOf(seat) != null).ToString(), ShellColors.Gold, LM.Get("terminal_kpi_ruling")),
            ("locomotive", TerminalHost.Slowed ? TerminalHost.SpeedPercent + "%" : "100%", TerminalHost.Slowed ? ShellColors.Orange : ShellColors.Green,
                LM.Get("terminal_kpi_speed"))
        };
        float turner = pages > 1 ? Pane.TextWidth($"{_turn + 1} / {pages}", 14f) + 64f + 10f : 0f;
        (string, bool, UnityAction)[] chips = rulers == null ? Array.Empty<(string, bool, UnityAction)>() : new[] { "all", "held", "free" }
            .Select((key, index) => (LM.Get("terminal_filter_" + key), _filter == index, Then(() =>
            {
                _filter = index;
                _turn = 0;
            }))).ToArray();
        Pane head = page.Sub(0f, 0f, page.W - turner, 34f, "Head");
        float top = RealmShell.Head(head, chips, facts);
        if (rulers != null)
        {
            float left = chips.Sum(chip => Pane.TextWidth(chip.Item1, 15f) + 31f) + 6f;
            page.Search(left, 0f, 180f, _search, LM.Get("terminal_search_ruler"), text => Then(() =>
            {
                _search = text;
                _turn = 0;
            })());
            page.Pager(page.W, 2f, _turn, pages, turn => Then(() => _turn = turn)());
        }

        Pane body = page.Sub(0f, top, page.W, page.H - top, "Body");
        if (!TerminalHost.Enabled)
        {
            Pane card = body.Card(0f, 0f, body.W, body.H, LM.Get("terminal_title"), "envoy");
            card.Empty("envoy", LM.Get("terminal_empty_off"));
            float text = 620f;
            card.Text(LM.Get("terminal_hint_off"), (card.W - text) / 2f, card.H / 2f + 50f, text, 60f, ShellColors.Muted, 15f, TextAnchor.UpperCenter, true);
            card.Button(LM.Get("terminal_turn_on"), card.W / 2f - 120f, card.H / 2f + 120f, 240f, 40f,
                Then(() => ModSettingsWindow.SetSwitch("terminal_mode_toggle", true)));
            return;
        }
        switch (_page)
        {
            case Seats:
                DrawRulers(body, seats, rulers);
                TerminalConnectCard.Draw(body, body.W - Side, 0f, Side, 400f, Refresh);
                DrawSeats(body, body.W - Side, 408f, Side, body.H - 408f, seats);
                break;
            case Lines:
                DrawLines(body);
                break;
            case Admin:
                DrawAdmin(body, seats);
                break;
            default:
                DrawConnect(body);
                break;
        }
    }

    // ───────── 连接 ─────────
    private void DrawConnect(Pane body)
    {
        const float right = 440f;
        float width = body.W - right - Gap;
        List<string> addresses = TerminalHost.Running ? TerminalHost.Addresses().Take(3).ToList() : new List<string>();
        float tall = 54f + Mathf.Max(1, addresses.Count) * 36f;
        Pane local = body.Card(0f, 0f, width, tall, LM.Get("terminal_address"), "houses", Status());
        if (addresses.Count == 0) local.Text(Status(), 0f, 0f, local.W, 30f, ShellColors.Orange);
        for (int i = 0; i < addresses.Count; i++) local.Input(0f, i * 36f, local.W, 30f, addresses[i], null, _ => { }, 200);
        local.Hit(0f, -40f, local.W, 34f, null, LM.Get("terminal_address"), LM.Get("terminal_hint_on") + "\n\n" + LM.Get("terminal_connect_firewall"));

        // 外网地址：第三方隧道给的固定网址，填了二维码就用它(留空就是只在同一个网络里用)。
        // 框里显示补全后的整条地址(只填了 100.x.x.x 的，这里能看到补成了什么)；不成个地址的原样留着并说明
        string mesh = TerminalHost.MeshAddress();
        bool offer = mesh != null && TerminalHost.PublicUrl != TerminalIntel.OutsideUrl(mesh, TerminalHost.Port);
        float at = tall + Gap, outsideTall = 54f + 34f + 58f + (offer ? 44f : 0f);
        Pane outside = body.Card(0f, at, width, outsideTall, LM.Get("terminal_public_url"), "road_connect");
        outside.Input(0f, 0f, outside.W, 30f, TerminalHost.PublicBad ? TerminalHost.PublicText : TerminalHost.PublicUrl, "https://", value =>
        {
            ModSettingsWindow.SetText("Terminal_Public_Url_Text", value ?? "");
            Later();
        }, 200);
        outside.Text(LM.Get(TerminalHost.PublicBad ? "terminal_public_url_bad" : "terminal_public_url_hint"), 0f, 36f, outside.W, 54f,
            TerminalHost.PublicBad ? ShellColors.Orange : ShellColors.Muted, 14f, TextAnchor.UpperLeft, true);
        // 本机挂着组网工具：一点就拿它给的地址作外网地址，不用手抄
        if (offer)
            outside.Button(string.Format(LM.Get("terminal_use_mesh"), mesh), 0f, 96f, outside.W, 34f,
                Then(() => ModSettingsWindow.SetText("Terminal_Public_Url_Text", mesh)), true);

        at += outsideTall + Gap;
        Pane state = body.Card(0f, at, width, body.H - at, LM.Get("terminal_lobby_title"), "diet");
        DrawRoom(state);
        DrawOpen(body.Card(width + Gap, 0f, right, OpenTall, LM.Get("terminal_open_mode_toggle"), "swords", null, TerminalHost.OpenOn));
        TerminalConnectCard.Draw(body, width + Gap, OpenTall + Gap, right, body.H - OpenTall - Gap, Refresh);
    }

    // 开盘模式(见 TerminalHost.Open)：开关、直播牌子、玩家名称去哪里管
    private const float OpenTall = 54f + 36f * 3f;

    private void DrawOpen(Pane card)
    {
        bool open = TerminalHost.OpenOn, board = TerminalHost.OpenBoardWanted;
        card.Line(0f, 0f, card.W - 56f, "swords", LM.Get("terminal_open_mode_toggle"),
            open ? string.Format(LM.Get("open_board_crowd"), TerminalHost.OpenPresent, TerminalHost.OpenFree) : LM.Get("terminal_open_mode_off"),
            open ? ShellColors.Green : ShellColors.Muted, LM.Get("terminal_open_mode_toggle Description"));
        card.Toggle(card.W - 46f, 3f, open, Then(() => ModSettingsWindow.SetSwitch("terminal_open_mode_toggle", !open)),
            LM.Get("terminal_open_mode_toggle"), LM.Get("terminal_open_mode_toggle Description"));
        card.Line(0f, 36f, card.W - 56f, "tablet", LM.Get("terminal_open_board_toggle"), "", ShellColors.Muted, LM.Get("terminal_open_board_toggle Description"));
        card.Toggle(card.W - 46f, 39f, board, Then(() => ModSettingsWindow.SetSwitch("terminal_open_board_toggle", !board)),
            LM.Get("terminal_open_board_toggle"), LM.Get("terminal_open_board_toggle Description"));
        card.Line(0f, 72f, card.W - 106f, "eye", LM.Get("terminal_open_names"), "", ShellColors.Muted, LM.Get("terminal_open_names_hint"));
        card.Button(LM.Get("terminal_open_manage"), card.W - 96f, 73f, 96f, 30f, Go(Seats), true, true, LM.Get("terminal_open_names"), LM.Get("terminal_open_names_hint"));
    }

    // 输入框的回车、失焦事件里不能当场拆掉它：放到下一帧重画
    private void Later()
    {
        if (gameObject.activeInHierarchy) StartCoroutine(NextFrame());
    }

    private IEnumerator NextFrame()
    {
        yield return null;
        Refresh();
    }

    // ───────── 联机大厅 ─────────
    private static string LobbyStatus()
    {
        if (!TerminalHost.LobbyEnabled) return LM.Get("terminal_lobby_off");
        string line = LM.Get(TerminalHost.LobbyCustom ? "terminal_line_custom" : "terminal_line_" + TerminalHost.LineKey);
        return TerminalHost.LobbyOnline ? string.Format(LM.Get("terminal_lobby_online_line"), line)
            : string.IsNullOrEmpty(TerminalHost.LobbyError) ? LM.Get("terminal_lobby_connecting")
            : string.Format(LM.Get("terminal_lobby_failed"), TerminalHost.LobbyError);
    }

    private void DrawRoom(Pane card)
    {
        bool joined = TerminalHost.LobbyEnabled;
        card.Line(0f, 0f, card.W - 56f, "envoy", LM.Get("terminal_lobby_toggle"), LobbyStatus(),
            TerminalHost.LobbyOnline ? ShellColors.Green : joined ? ShellColors.Orange : ShellColors.Muted, LM.Get("terminal_lobby_hint_off"));
        card.Toggle(card.W - 46f, 3f, joined, Then(() => ModSettingsWindow.SetSwitch("terminal_lobby_toggle", !joined)),
            LM.Get(joined ? "terminal_lobby_leave" : "terminal_lobby_join"), LM.Get("terminal_lobby_hint_off"));
        if (!joined) return;
        bool open = TerminalHost.RoomOpen;
        card.Line(0f, 36f, card.W - 56f, "lock", LM.Get("terminal_room_mode"), LM.Get(open ? "terminal_room_open" : "terminal_room_private"),
            open ? ShellColors.Green : ShellColors.Text);
        card.Toggle(card.W - 46f, 39f, open, Then(() => ModSettingsWindow.SetSwitch("terminal_room_open_toggle", !open)),
            LM.Get(open ? "terminal_room_make_private" : "terminal_room_make_open"));
        card.Icon("tablet", 0f, 73f);
        card.Text(LM.Get("terminal_room_name"), 33f, 72f, 90f, 30f, ShellColors.Text, 15f);
        card.Input(card.W - 260f, 72f, 260f, 30f, TerminalHost.RoomName, null, value =>
        {
            ModSettingsWindow.SetText("Terminal_Room_Name_Text", value ?? "");
            Later();
        });
        if (!TerminalHost.LobbyOnline) return;
        card.Icon("road_connect", 0f, 109f);
        card.Text(LM.Get("terminal_room_url"), 33f, 108f, 90f, 30f, ShellColors.Text, 15f);
        card.Input(card.W - 360f, 108f, 360f, 30f, TerminalHost.RoomUrl + "/", null, _ => { }, 200);
    }

    // 「房间公开到哪条线路」(用户 2026-11-11 "终端也要切换路线的选项""选择把房间公开至哪个路线")：一条线路一格，
    // 点哪条房间就公开到哪条的大厅——还没接入的顺带接入，已经接着别的线路的当场换过去(连接自己断开重连，房间号不变)。
    // 设置里另填了大厅地址的只列那一条
    private void DrawLines(Pane body)
    {
        const float right = 440f;
        float width = body.W - right - Gap;
        Pane card = body.Card(0f, 0f, width, body.H, LM.Get("terminal_card_lines"), "road_connect");
        card.Hit(0f, -40f, card.W, 34f, null, LM.Get("terminal_card_lines"), LM.Get("terminal_lines_note"));
        bool joined = TerminalHost.LobbyEnabled;
        List<(string key, string web)> lines = TerminalHost.LobbyCustom ? new List<(string, string)> { ("custom", TerminalHost.LobbyWeb) }
            : TerminalHost.Lobbies.Select(line => (line.Item1, TerminalHost.WebOf(line.Item2))).ToList();
        for (int i = 0; i < lines.Count; i++)
        {
            (string key, string web) = lines[i];
            bool here = joined && (TerminalHost.LobbyCustom || key == TerminalHost.LineKey);
            Pane cell = card.Cell(0f, i * 104f, card.W, 96f, here);
            cell.Icon("road_connect", 16f, 20f, 56f);
            cell.Text(LM.Get("terminal_line_" + key), 88f, 16f, 200f, 28f, here ? ShellColors.Gold : ShellColors.Text, 18f);
            cell.Text(web, 88f, 48f, card.W - 250f, 24f, ShellColors.Muted, 14f);
            UnityAction pick = here ? null : Then(() =>
            {
                if (!TerminalHost.LobbyCustom) ModSettingsWindow.SetText("Terminal_Lobby_Line_Text", key);
                ModSettingsWindow.SetSwitch("terminal_lobby_toggle", true);
            });
            if (here)
            {
                string state = TerminalHost.LobbyOnline ? "terminal_lobby_online" : string.IsNullOrEmpty(TerminalHost.LobbyError) ? "terminal_lobby_connecting" : "terminal_lobby_retrying";
                cell.Text(LM.Get(state), card.W - 166f, 34f, 150f, 28f, TerminalHost.LobbyOnline ? ShellColors.Green : ShellColors.Orange, 15f, TextAnchor.MiddleRight);
                cell.Hit(0f, 0f, card.W, 96f, null, LM.Get("terminal_line_here"), TerminalHost.LobbyError);
            }
            else cell.Button(LM.Get(joined ? "terminal_line_switch" : "terminal_line_pick"), card.W - 146f, 31f, 130f, 34f, pick, true);
        }
        Pane room = body.Card(width + Gap, 0f, right, 210f, LM.Get("terminal_lobby_title"), "diet");
        DrawRoom(room);
        TerminalConnectCard.Draw(body, width + Gap, 218f, right, body.H - 218f, Refresh);
    }

    // ───────── 席位 ─────────
    private List<TerminalHost.RulerInfo> Shown()
    {
        IEnumerable<TerminalHost.RulerInfo> rulers = TerminalHost.Rulers();
        if (_filter != 0) rulers = rulers.Where(info => info.TakenBy != null == (_filter == 1));
        if (_search.Length > 0)
            rulers = rulers.Where(info => Has(info.Ruler) || Has(info.Realm) || Has(info.Empire) || Has(info.Tianxia));
        return rulers.ToList();
        bool Has(string text) => text != null && text.NameHas(_search);
    }

    // 名单已按 天下 → 帝国或王国 → 行政区 排好(见 TerminalHost.Rulers)，归属写在悬停里
    private void DrawRulers(Pane body, List<TerminalHost.Seat> seats, List<TerminalHost.RulerInfo> rulers)
    {
        TerminalHost.Seat selected = Selected(seats);
        Pane card = body.Card(0f, 0f, body.W - Side - Gap, body.H, LM.Get("terminal_card_rulers"), "crown",
            selected == null ? null : string.Format(LM.Get("terminal_ruler_for"), TerminalHost.SeatLabel(selected)));
        if (rulers.Count == 0)
        {
            card.Empty("crown", LM.Get("terminal_empty_rulers"));
            return;
        }
        float width = (card.W - 5f) / 2f, height = (card.H - 4f * 6f) / 5f;
        for (int i = 0; i < PerPage && _turn * PerPage + i < rulers.Count; i++)
        {
            TerminalHost.RulerInfo info = rulers[_turn * PerPage + i];
            Kingdom realm = World.world.kingdoms.get(info.KingdomId);
            bool mine = selected != null && (selected.RulerId == info.Id || TerminalHost.OpenRealmOf(selected)?.id == info.KingdomId), taken = !mine && info.TakenBy != null;
            string role = LM.Get("terminal_role_" + info.Kind);
            string detail = string.Format(LM.Get("terminal_ruler_detail"), role, info.Cities, info.Age) +
                            (info.Kind == "member" && !string.IsNullOrEmpty(info.Empire) ? "\n" + info.Empire : "") +
                            "\n" + (string.IsNullOrEmpty(info.Tianxia) ? LM.Get("terminal_no_tianxia") : info.Tianxia);
            UnityAction assign = selected == null || taken ? null : Then(() => TerminalHost.Assign(selected, mine ? -1 : info.Id));
            Pane cell = card.Cell(i % 2 * (width + 5f), i / 2 * (height + 6f), width, height, mine);
            if (realm != null)
            {
                cell.Flag(realm, 9f, (height - 37f) / 2f, 52f);
                cell.Avatar(realm.RulerPerson(), 71f, (height - 52f) / 2f, 52f, null, null, realm);
            }
            float text = width - 133f - 72f;
            cell.Text(info.Ruler, 133f, height / 2f - 22f, text, 22f);
            cell.Text(info.Realm, 133f, height / 2f, text, 20f, ShellColors.Gold, 14f);
            cell.Hit(0f, 0f, width, height, assign, info.Realm + " · " + info.Ruler, detail);
            if (info.TakenBy != null)
                cell.Text(info.TakenBy, width - 76f, 0f, 66f, height, mine ? ShellColors.Green : ShellColors.Orange, 15f, TextAnchor.MiddleRight);
            else if (selected != null) cell.Button(LM.Get("terminal_ruler_send"), width - 68f, (height - 30f) / 2f, 58f, 30f, assign, true, true, LM.Get("terminal_ruler_pick"));
        }
    }

    private void DrawSeats(Pane body, float x, float y, float width, float height, List<TerminalHost.Seat> seats)
    {
        TerminalHost.Seat selected = Selected(seats);
        Pane card = body.Card(x, y, width, height, LM.Get("terminal_card_seats"), "people", seats.Count.ToString());
        if (seats.Count == 0)
        {
            card.Empty("people", LM.Get("terminal_empty_seats"));
            card.Hit(0f, 0f, card.W, card.H, null, LM.Get("terminal_empty_seats"), LM.Get("terminal_hint_on"));
            return;
        }
        // 各席位正在议改流速(见 TerminalHost.Speed)
        string voting = TerminalHost.VoteLine();
        float top = 0f;
        if (voting != null)
        {
            card.Text(voting, 0f, 0f, card.W, 24f, ShellColors.Orange, 14f);
            card.Hit(0f, 0f, card.W, 24f, null, LM.Get("terminal_kpi_speed"), voting);
            top = 28f;
        }
        // 名称会上直播画面：选中的席位可以改名
        float foot = selected == null ? 0f : 76f;
        Pane list = card.Scroll(0f, top, card.W, card.H - top - Mathf.Max(40f, foot), seats.Count * 48f - 4f, "terminal_seats");
        for (int i = 0; i < seats.Count; i++)
        {
            TerminalHost.Seat seat = seats[i];
            Pane row = list.Cell(0f, i * 48f, list.W, 44f, seat == selected);
            row.Fill(10f, 17f, 10f, 10f, seat.Watched ? ShellColors.Green : ShellColors.Locked);
            row.Text(TerminalHost.SeatLabel(seat), 28f, 2f, list.W - 34f, 20f);
            Kingdom opened = TerminalHost.OpenRealmOf(seat);
            row.Text(opened != null ? string.Format(LM.Get("terminal_seat_ruling"), opened.GetKingdomName(), opened.RulerPerson().Name)
                    : seat.Held ? string.Format(LM.Get("terminal_seat_ruling"), seat.Realm?.data?.name ?? "", seat.Who.Name) : LM.Get("terminal_seat_vacant"),
                28f, 22f, list.W - 34f, 18f, seat.Held || opened != null ? ShellColors.Gold : ShellColors.Muted, 13f);
            row.Hit(0f, 0f, list.W, 44f, Then(() => _seat = seat.Token), TerminalHost.SeatLabel(seat), LM.Get(seat.Watched ? "terminal_seat_online" : "terminal_seat_away"));
        }
        if (selected == null) return;
        float half = (card.W - 6f) / 2f;
        card.Text(LM.Get("terminal_open_names"), 0f, card.H - 70f, 90f, 30f, ShellColors.Muted, 14f);
        card.Input(94f, card.H - 70f, card.W - 94f, 30f, selected.Name ?? "", TerminalHost.SeatLabel(selected), value =>
        {
            if ((value ?? "") == (selected.Name ?? "")) return;
            TerminalHost.Rename(selected, value ?? "");
            Later();
        }, 16);
        card.Button(LM.Get("terminal_seat_recall"), 0f, card.H - 34f, half, 34f, Then(() => TerminalHost.Assign(selected, -1)), true,
            selected.Held || TerminalHost.OpenRealmOf(selected) != null);
        card.Button(LM.Get("terminal_seat_remove"), half + 6f, card.H - 34f, half, 34f, Then(() =>
        {
            TerminalHost.Remove(selected);
            _seat = null;
        }), true, true, LM.Get("terminal_seat_remove"), LM.Get("terminal_seat_remove_hint"));
    }

    // ───────── 管理 ─────────
    // 管理员码只在这张卡上显示——二维码、扫码卡(设置页里也有一张)、大厅都不带它。换码后已登入的管理员一并作废；
    // 席位上限在这里也能调(同设置里那一项)；时代锁定由管理员在手机上或在世界法则里定、跟着存档走(见 TechnologySystem.EraLock)，这里看得到、解得开
    private void DrawAdmin(Pane body, List<TerminalHost.Seat> seats)
    {
        float width = body.W - Side - Gap;
        Pane card = body.Card(0f, 0f, width, body.H, LM.Get("terminal_card_admin"), "keys", null, true);
        if (!TerminalHost.Running) card.Empty("keys", Status());
        else
        {
            card.Text(LM.Get("terminal_admin_code"), 0f, 10f, card.W, 24f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            card.Text(TerminalHost.AdminCode, 0f, 36f, card.W, 48f, ShellColors.Gold, 36f, TextAnchor.MiddleCenter);
            card.Hit(0f, 0f, card.W, 88f, null, LM.Get("terminal_admin_code"), LM.Get("terminal_admin_note"));
            card.Button(LM.Get("terminal_admin_renew"), card.W / 2f - 100f, 94f, 200f, 36f, Then(() => TerminalHost.RenewAdmin()), true);
            card.Stat(0f, 150f, card.W, 60f, "people", LM.Get("terminal_admin_count"),
                string.Format(LM.Get("terminal_admin_count_value"), TerminalHost.AdminCount, TerminalHost.AdminOnline));
            card.Stat(0f, 216f, card.W, 60f, "crown", LM.Get("terminal_admin_limit"), string.Format(LM.Get("terminal_admin_limit_value"), seats.Count, TerminalPairing.Limit));
            void Limit(int to)
            {
                to = Mathf.Clamp(to, 1, TerminalPairing.MaxSeats);
                ModSettingsWindow.SetText("Terminal_Max_Seats_Text", to.ToString());
                TerminalPairing.Limit = to;
            }
            int limit = TerminalPairing.Limit;
            card.Stepper(card.W - 150f, 233f, 134f, limit.ToString(), limit > 1 ? Then(() => Limit(limit - 1)) : null,
                limit < TerminalPairing.MaxSeats ? Then(() => Limit(limit + 1)) : null);
            int era = TechnologySystem.EraLockTier;
            card.Stat(0f, 282f, card.W, 60f, "lock", LM.Get("terminal_admin_era"), era > 0 ? TechnologySystem.EraNameOfTier(era) : LM.Get("terminal_admin_era_none"),
                era > 0 ? ShellColors.Orange : ShellColors.Text);
            if (era > 0) card.Button(LM.Get("terminal_admin_era_unlock_button"), card.W - 186f, 295f, 170f, 34f, Then(() => TerminalHost.LockEra(0)), true);
            card.Paragraph(0f, 360f, card.W, LM.Get("terminal_admin_note"), ShellColors.Muted, 14f);
        }
        DrawSeats(body, width + Gap, 0f, Side, body.H, seats);
    }
}
