// 开盘模式的几屏(见 Scripts/Terminal/TerminalHost.Open)：挑国(带地图)、天下、对一国、战报、排行、亡国以后。参考稿 Tasks/ui-mockups/phone-open.png。
// 借 index.html 露出的 window.EC 与 persona.js 的布景立绘；这边露出 window.OPENMODE 给 index.html 调
(function(){
"use strict";
var EC=window.EC,el=EC.el,t=EC.t,sic=EC.sic,K=window.PERSONA.kit,$=function(id){return document.getElementById(id)};
(function(){var A={
cz:{om_pick:"选一国",om_crowd:"在场 {0} · 空位 {1}",om_kings:"君主 {0}",om_lords:"藩王 {0}",om_free:"空位",om_take:"执掌{0}",om_line:"排在第 {0} 位",om_line_note:"有国家空出来就轮到",om_none:"没有空着的国家",
om_nth:"第 {0}",om_city:"城",om_army:"兵",om_grade:"难度",om_easy:"顺手",om_mid:"平稳",om_hard:"艰险",om_tab_pick:"选国",om_tab_world:"天下",om_tab_news:"战报",om_tab_rank:"排行",
om_power:"国力",om_money:"国库",om_versus:"对{0}",om_months:"第 {0} 个月",om_years:"第 {0} 年",om_got:"夺 {0} 城",om_lost:"失 {0} 城",om_peace:"议和",om_quit:"退兵",om_realms:"列国",om_more:"绿多则强",
om_ally_tag:"盟友",om_foe_tag:"交战",om_court_tag:"朝廷",om_like:"好感 {0}",om_w:"战",om_a:"盟",om_war:"开战",om_ally:"结盟",om_unally:"背盟",om_rise:"起兵",om_sure:"再点一下",om_with:"{0}随征",om_waits:"等{0}应下",om_at_once:"当场结成",
om_allies:"盟友",om_foes:"交战",om_nobody:"无",om_sum:"连盟友算 {0} 比 {1}",om_far_up:"胜券在握",om_up:"略占上风",om_even:"难分高下",om_down:"略处下风",om_far_down:"以卵击石",om_means:"别的手段",
om_call:"约战",om_call_s:"同打一国",om_gift:"送钱",om_gift_s:"{0} · +{1}",om_submit:"令称臣",om_submit_s:"奉我为主",om_sow:"离间",om_sow_s:"{0} · {1}%",om_truce:"停战约",om_truce_s:"{0} 年",
om_ask_ally:"{0}请求结盟",om_ask_peace:"{0}请求议和",om_ask_truce:"{0}请立停战约",om_ask_submit:"{0}令我称臣",om_ask_call:"{0}约我同打{1}",om_yes:"应下",om_no:"回绝",om_sec:"{0} 秒",
om_merit:"战功",om_reign:"在位",om_y:"{0} 年",om_nonews:"还没有战报",om_fell_h:"{0}已亡",om_absorbed_h:"{0}已并入朝廷",om_lived:"撑了 {0} 年",om_peak:"最盛 {0} 城",om_best:"名次最高第 {0}",om_felled:"灭国 {0}",om_again:"再来一国",
say_war:"既已兵戎相见，何必多言。",say_ally:"盟约在此，有难同当。",say_court:"卿镇守一方，勿负所托。",say_warm:"两国交好，幸甚。",say_cold:"贵国所为，寡人都记着。",say_plain:"远来是客，有话请讲。",
nw_war:"{0}向{1}开战",nw_peace:"{0}与{1}罢兵",nw_ally:"{0}与{1}结盟",nw_unally:"{0}与{1}断了盟约",nw_city:"{0}夺下{1} {n} 城",nw_city1:"{0}夺下{1}的{t}",nw_fell:"{1}亡于{0}",nw_fell0:"{1}灭亡",nw_rise:"{0}举兵反{1}",nw_truce:"{0}与{1}立约停战",nw_take:"{0}有了新主事",nw_submit:"{1}向{0}称臣",nw_join:"{0}出兵助战，同打{1}",
n_took:"已执掌{0}",n_warred:"已向{0}开战",n_attacked:"{0}打过来了",n_allied:"已与{0}结盟",n_unallied:"已与{0}断盟",n_betrayed:"{0}背弃了盟约",n_truced:"已与{0}立约，停战 {1} 年",n_gifted:"{0}收下了钱",n_got_gift:"{0}送来了钱",n_submitted:"{0}已称臣",n_joined:"{0}出兵同打{1}",n_risen:"已起兵反{0}",n_left:"已脱离{0}",n_quit:"已退兵，不再打{0}",n_peaced:"已与{0}罢兵",n_sow_bad:"离间败露，{0}记恨在心",n_sow_good:"{0}与{1}生了嫌隙",n_sow_broke:"{0}与{1}的盟约散了",n_sent:"已告知{0}，等他答话",n_declined:"{0}回绝了",n_agreed:"已应下{0}",n_unanswered:"{0}没有答话",n_idle:"离开太久，{0}已交还",
x_at_war:"正在交战",x_allied:"有盟约",x_truce:"停战期内",x_inside:"同属一朝",x_far:"够不着",x_full:"盟友已满",x_their_full:"对方盟友已满",x_cold:"好感太低",x_money:"国库不足",x_ours:"已称臣",x_rank:"名分不合",x_weak:"兵力不够",x_rest:"过些时候再来",x_no_war:"没有战事",x_law:"法则不许",x_no_court:"没有朝廷",x_gone:"已不在了",x_taken:"{0}已有人领",x_line:"还没轮到",x_fail:"没有办成",x_asked:"已经问过",x_refused:"{0}不肯议和",x_not_yet:"时机未到",x_no_mark:"无人可离间",x_not_allied:"没有盟约"},
ch:{om_pick:"選一國",om_crowd:"在場 {0} · 空位 {1}",om_kings:"君主 {0}",om_lords:"藩王 {0}",om_free:"空位",om_take:"執掌{0}",om_line:"排在第 {0} 位",om_line_note:"有國家空出來就輪到",om_none:"沒有空著的國家",
om_nth:"第 {0}",om_city:"城",om_army:"兵",om_grade:"難度",om_easy:"順手",om_mid:"平穩",om_hard:"艱險",om_tab_pick:"選國",om_tab_world:"天下",om_tab_news:"戰報",om_tab_rank:"排行",
om_power:"國力",om_money:"國庫",om_versus:"對{0}",om_months:"第 {0} 個月",om_years:"第 {0} 年",om_got:"奪 {0} 城",om_lost:"失 {0} 城",om_peace:"議和",om_quit:"退兵",om_realms:"列國",om_more:"綠多則強",
om_ally_tag:"盟友",om_foe_tag:"交戰",om_court_tag:"朝廷",om_like:"好感 {0}",om_w:"戰",om_a:"盟",om_war:"開戰",om_ally:"結盟",om_unally:"背盟",om_rise:"起兵",om_sure:"再點一下",om_with:"{0}隨征",om_waits:"等{0}應下",om_at_once:"當場結成",
om_allies:"盟友",om_foes:"交戰",om_nobody:"無",om_sum:"連盟友算 {0} 比 {1}",om_far_up:"勝券在握",om_up:"略占上風",om_even:"難分高下",om_down:"略處下風",om_far_down:"以卵擊石",om_means:"別的手段",
om_call:"約戰",om_call_s:"同打一國",om_gift:"送錢",om_gift_s:"{0} · +{1}",om_submit:"令稱臣",om_submit_s:"奉我為主",om_sow:"離間",om_sow_s:"{0} · {1}%",om_truce:"停戰約",om_truce_s:"{0} 年",
om_ask_ally:"{0}請求結盟",om_ask_peace:"{0}請求議和",om_ask_truce:"{0}請立停戰約",om_ask_submit:"{0}令我稱臣",om_ask_call:"{0}約我同打{1}",om_yes:"應下",om_no:"回絕",om_sec:"{0} 秒",
om_merit:"戰功",om_reign:"在位",om_y:"{0} 年",om_nonews:"還沒有戰報",om_fell_h:"{0}已亡",om_absorbed_h:"{0}已併入朝廷",om_lived:"撐了 {0} 年",om_peak:"最盛 {0} 城",om_best:"名次最高第 {0}",om_felled:"滅國 {0}",om_again:"再來一國",
say_war:"既已兵戎相見，何必多言。",say_ally:"盟約在此，有難同當。",say_court:"卿鎮守一方，勿負所託。",say_warm:"兩國交好，幸甚。",say_cold:"貴國所為，寡人都記著。",say_plain:"遠來是客，有話請講。",
nw_war:"{0}向{1}開戰",nw_peace:"{0}與{1}罷兵",nw_ally:"{0}與{1}結盟",nw_unally:"{0}與{1}斷了盟約",nw_city:"{0}奪下{1} {n} 城",nw_city1:"{0}奪下{1}的{t}",nw_fell:"{1}亡於{0}",nw_fell0:"{1}滅亡",nw_rise:"{0}舉兵反{1}",nw_truce:"{0}與{1}立約停戰",nw_take:"{0}有了新主事",nw_submit:"{1}向{0}稱臣",nw_join:"{0}出兵助戰，同打{1}",
n_took:"已執掌{0}",n_warred:"已向{0}開戰",n_attacked:"{0}打過來了",n_allied:"已與{0}結盟",n_unallied:"已與{0}斷盟",n_betrayed:"{0}背棄了盟約",n_truced:"已與{0}立約，停戰 {1} 年",n_gifted:"{0}收下了錢",n_got_gift:"{0}送來了錢",n_submitted:"{0}已稱臣",n_joined:"{0}出兵同打{1}",n_risen:"已起兵反{0}",n_left:"已脫離{0}",n_quit:"已退兵，不再打{0}",n_peaced:"已與{0}罷兵",n_sow_bad:"離間敗露，{0}記恨在心",n_sow_good:"{0}與{1}生了嫌隙",n_sow_broke:"{0}與{1}的盟約散了",n_sent:"已告知{0}，等他答話",n_declined:"{0}回絕了",n_agreed:"已應下{0}",n_unanswered:"{0}沒有答話",n_idle:"離開太久，{0}已交還",
x_at_war:"正在交戰",x_allied:"有盟約",x_truce:"停戰期內",x_inside:"同屬一朝",x_far:"夠不著",x_full:"盟友已滿",x_their_full:"對方盟友已滿",x_cold:"好感太低",x_money:"國庫不足",x_ours:"已稱臣",x_rank:"名分不合",x_weak:"兵力不夠",x_rest:"過些時候再來",x_no_war:"沒有戰事",x_law:"法則不許",x_no_court:"沒有朝廷",x_gone:"已不在了",x_taken:"{0}已有人領",x_line:"還沒輪到",x_fail:"沒有辦成",x_asked:"已經問過",x_refused:"{0}不肯議和",x_not_yet:"時機未到",x_no_mark:"無人可離間",x_not_allied:"沒有盟約"},
en:{om_pick:"Pick a Realm",om_crowd:"{0} here · {1} open",om_kings:"Rulers {0}",om_lords:"Princes {0}",om_free:"Open",om_take:"Lead {0}",om_line:"Number {0} in line",om_line_note:"A realm opens, you are next up",om_none:"No open realms",
om_nth:"#{0}",om_city:"Cities",om_army:"Troops",om_grade:"Odds",om_easy:"Easy",om_mid:"Fair",om_hard:"Hard",om_tab_pick:"Pick",om_tab_world:"Realms",om_tab_news:"News",om_tab_rank:"Ranks",
om_power:"Power",om_money:"Treasury",om_versus:"vs {0}",om_months:"Month {0}",om_years:"Year {0}",om_got:"{0} taken",om_lost:"{0} lost",om_peace:"Peace",om_quit:"Withdraw",om_realms:"Realms",om_more:"More green, stronger",
om_ally_tag:"Ally",om_foe_tag:"At war",om_court_tag:"Court",om_like:"Opinion {0}",om_w:"War",om_a:"Ally",om_war:"Declare War",om_ally:"Ally",om_unally:"Break Pact",om_rise:"Rise Up",om_sure:"Tap again",om_with:"{0} will join",om_waits:"{0} must accept",om_at_once:"Takes effect now",
om_allies:"Allies",om_foes:"At war",om_nobody:"None",om_sum:"With allies {0} to {1}",om_far_up:"Sure win",om_up:"Slight edge",om_even:"Even",om_down:"Slightly behind",om_far_down:"Hopeless",om_means:"Other Means",
om_call:"Call to War",om_call_s:"Fight together",om_gift:"Send Gold",om_gift_s:"{0} · +{1}",om_submit:"Demand Fealty",om_submit_s:"Become overlord",om_sow:"Sow Discord",om_sow_s:"{0} · {1}%",om_truce:"Truce",om_truce_s:"{0} years",
om_ask_ally:"{0} offers an alliance",om_ask_peace:"{0} asks for peace",om_ask_truce:"{0} offers a truce",om_ask_submit:"{0} demands fealty",om_ask_call:"{0} calls for war on {1}",om_yes:"Accept",om_no:"Refuse",om_sec:"{0}s",
om_merit:"Merit",om_reign:"Tenure",om_y:"{0} yrs",om_nonews:"No news yet",om_fell_h:"{0} Has Fallen",om_absorbed_h:"{0} Was Annexed",om_lived:"Lasted {0} years",om_peak:"Peak {0} cities",om_best:"Best rank #{0}",om_felled:"Realms ended {0}",om_again:"Play Another Realm",
say_war:"Our swords speak for us now.",say_ally:"The pact holds. We stand together.",say_court:"Guard your lands, and do not fail us.",say_warm:"Our realms are friends. Good.",say_cold:"We have not forgotten what you did.",say_plain:"You have come far. Speak.",
nw_war:"{0} declares war on {1}",nw_peace:"{0} and {1} make peace",nw_ally:"{0} and {1} are allied",nw_unally:"{0} and {1} break their pact",nw_city:"{0} takes {n} cities from {1}",nw_city1:"{0} takes {t} from {1}",nw_fell:"{1} falls to {0}",nw_fell0:"{1} has fallen",nw_rise:"{0} rises against {1}",nw_truce:"{0} and {1} sign a truce",nw_take:"{0} has a new hand at the helm",nw_submit:"{1} swears fealty to {0}",nw_join:"{0} joins the war on {1}",
n_took:"You now lead {0}",n_warred:"War declared on {0}",n_attacked:"{0} is attacking",n_allied:"Allied with {0}",n_unallied:"Pact with {0} broken",n_betrayed:"{0} broke the pact",n_truced:"Truce with {0} for {1} years",n_gifted:"{0} took the gold",n_got_gift:"{0} sent gold",n_submitted:"{0} swears fealty",n_joined:"{0} joins the war on {1}",n_risen:"Risen against {0}",n_left:"Broke away from {0}",n_quit:"Withdrew from the war on {0}",n_peaced:"Peace with {0}",n_sow_bad:"The plot failed; {0} holds a grudge",n_sow_good:"{0} and {1} fell out",n_sow_broke:"The pact of {0} and {1} broke",n_sent:"Asked {0}; awaiting an answer",n_declined:"{0} refused",n_agreed:"Accepted {0}",n_unanswered:"No answer from {0}",n_idle:"Away too long; {0} was given back",
x_at_war:"At war",x_allied:"Allied",x_truce:"Truce holds",x_inside:"Same empire",x_far:"Out of reach",x_full:"Allies full",x_their_full:"Their allies full",x_cold:"Opinion too low",x_money:"Not enough gold",x_ours:"Already sworn",x_rank:"Rank forbids",x_weak:"Too few troops",x_rest:"Try later",x_no_war:"No war",x_law:"World law forbids",x_no_court:"No court",x_gone:"No longer there",x_taken:"{0} is taken",x_line:"Not your turn yet",x_fail:"It did not work",x_asked:"Already asked",x_refused:"{0} refuses peace",x_not_yet:"Not yet",x_no_mark:"No one to turn",x_not_allied:"No pact"}
};for(var l in A)for(var k in A[l])EC.T[l][k]=A[l][k]})();

var css=document.createElement("style");css.textContent=
"body.ompick #vacant-head{display:none}body.ompick #mapbox{top:calc(54px + env(safe-area-inset-top));bottom:var(--omh,430px)}body.ompick #map-panel,body.ompick #map-layers,body.ompick #map-lens{display:none!important}"+
"#s-open{padding-bottom:calc(76px + env(safe-area-inset-bottom));max-width:560px;margin:0 auto}"+
".om-hd{display:flex;align-items:center;gap:9px;padding:9px 12px;background:repeating-linear-gradient(45deg,#8f2c22 0 7px,#852820 7px 14px);border:2px solid #0f0d0a;box-shadow:inset 0 0 0 2px #b08a3e;margin-bottom:8px;color:#ffefc4;min-height:46px}.om-hd b{font-size:20px;font-weight:normal;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.om-hd .e{margin-left:auto;font-size:14px;color:#ffe1a8;white-space:nowrap}"+
"#app .om-back{flex:none;width:36px;height:32px;margin:-3px 0;padding:0;background:#5e1c15;border:2px solid #0f0d0a;color:#ffefc4;font-size:18px;min-height:0;clip-path:none}"+
".om-p{color:#8fe3d2}.om-gr{color:#8bc777}.om-re{color:#e4796a}.om-go{color:#e8bc55}.om-mu{color:var(--mute)}"+
"#om-pick{position:fixed;left:0;right:0;top:0;bottom:0;z-index:4;pointer-events:none;display:flex;flex-direction:column}#om-pick>*{pointer-events:auto}#om-pick .om-hd{margin:calc(6px + env(safe-area-inset-top)) 6px 0}.om-low{margin:auto auto 0;width:100%;max-width:560px;padding:7px 7px calc(70px + env(safe-area-inset-bottom));background:rgba(27,30,24,.96);border-top:2px solid #0f0d0a;box-shadow:inset 0 2px 0 #7a6132}"+
".om-tb{display:flex;gap:6px;margin-bottom:7px}#app .om-tb button{flex:1;margin:0;min-height:36px;padding:4px;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;color:var(--soft);font-size:15px;clip-path:none}#app .om-tb button.on{background:#7d2a22;color:#ffefc4;box-shadow:inset 0 0 0 1px #b08a3e}"+
".om-cs{display:flex;gap:6px;overflow-x:auto;margin-bottom:7px;-webkit-overflow-scrolling:touch}#app .om-cd{flex:none;position:relative;width:84px;height:104px;margin:0;padding:0;overflow:hidden;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;clip-path:none;color:var(--ink)}#app .om-cd.on{box-shadow:inset 0 0 0 2px #e8bc55;background:#2c2418}.om-cd .om-f{position:absolute;left:50%;top:8px;transform:translateX(-50%)}.om-cd .om-f img{display:block;background:none!important;border:0!important;box-shadow:none!important}.om-cd .flag{position:absolute;left:5px;top:5px;width:22px;height:auto}.om-cd div{position:absolute;left:2px;right:2px;bottom:2px;background:rgba(20,22,17,.92);font-size:14px;line-height:1.25;padding:2px 1px;text-align:center}.om-cd div span{display:block;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.om-cd small{font-size:12px}"+
".om-low .ps-sc{height:148px;margin-bottom:7px}#s-open .ps-sc.om-s{height:156px}#s-open .ps-sc.om-m{height:260px}.om-low .ps-fig,.om-s .ps-fig{bottom:auto!important;top:8px}.om-m .ps-fig{bottom:auto!important;top:10px}.om-pn{position:absolute;right:9px;top:9px;width:52%;background:rgba(27,30,24,.93);border:2px solid #0f0d0a;outline:1px solid #7a6132;outline-offset:-4px;padding:8px 11px;font-size:15px;line-height:1.55}.om-pn b{font-weight:normal;font-size:18px;color:#e8bc55}.om-pn .flag{width:22px;height:auto;vertical-align:-3px;margin:0 3px}"+
".om-1{overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.om-low .om-pn{line-height:1.4;padding:6px 11px}.om-kp{position:absolute;right:8px;top:9px;width:60%;display:grid;grid-template-columns:1fr 1fr;gap:6px}.om-kp div{background:rgba(27,30,24,.93);border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;padding:5px 7px;display:grid;grid-template-columns:22px 1fr;column-gap:6px;align-items:center;font-size:16px;line-height:1.25}.om-kp img{grid-row:span 2}.om-kp small{color:var(--mute);font-size:12px}.om-kp b{font-weight:normal;white-space:nowrap}"+
"#app .om-go-b{display:block;width:100%;margin:0;min-height:46px;background:#7d2a22;color:#ffefc4;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #b08a3e;font-size:18px;clip-path:none}#app .om-go-b:disabled{background:#2f332a;color:var(--soft);box-shadow:inset 0 0 0 1px #4d5243;opacity:1}"+
".om-k{background:var(--card);border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;padding:9px 11px;margin-bottom:7px;font-size:15px}.om-r{display:flex;align-items:center;gap:8px}.om-r .e{margin-left:auto}.om-k .om-r+.om-r{margin-top:7px}"+
".om-vs{flex:1;display:flex;height:11px;border:2px solid #0f0d0a;min-width:40px}.om-vs i{display:block;height:100%;background:#5f8f54}.om-vs i+i{flex:1;background:#b04a39}.om-hh{display:flex;align-items:center;gap:7px;color:#e8bc55;font-size:16px;margin:10px 2px 6px}.om-hh .e{margin-left:auto;color:var(--mute);font-size:13px}"+
".om-rw{display:flex;align-items:center;gap:8px;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;padding:7px 8px;margin-bottom:6px;font-size:16px;cursor:pointer}.om-rw.on{box-shadow:inset 0 0 0 2px #b08a3e;background:#2c2418}.om-rw>.flag{width:36px;height:auto;flex:none}.om-nm{flex:1;min-width:0}.om-nm .om-r{gap:6px;margin-bottom:5px;white-space:nowrap}.om-nm .om-r>span:first-child{overflow:hidden;text-overflow:ellipsis}.om-nm .e{font-size:13px}"+
"#app .om-b{flex:none;width:46px;height:46px;min-height:0;margin:0;padding:3px 0 0;border:2px solid #0f0d0a;clip-path:none;font-size:14px;line-height:1.1;color:#fff4dc}#app .om-b img{display:block;margin:0 auto 1px}#app .r{background:#8d2f25;box-shadow:inset 0 0 0 1px #c56a50}#app .g{background:#3f6b38;box-shadow:inset 0 0 0 1px #7fae6a}#app .y{background:#8a6a24;box-shadow:inset 0 0 0 1px #d2a94c}#app .om-b.off,#app .om-w.off,#app .om-ag button.off{background:#24261f;box-shadow:inset 0 0 0 1px #3d4136;color:var(--mute)}.off img{opacity:.45}#app .om-b small{font-size:11px}"+
"#app .om-sm{flex:none;margin:0;min-height:34px;padding:3px 12px;border:2px solid #0f0d0a;clip-path:none;font-size:15px;color:#fff4dc}#app .om-sm.e{margin-left:auto}.om-2{display:grid;grid-template-columns:1fr 1fr;gap:7px}#app .om-w{margin:0;min-height:62px;border:2px solid #0f0d0a;clip-path:none;color:#fff4dc;font-size:20px;line-height:1.2;display:flex;align-items:center;justify-content:center;gap:9px;padding:5px}#app .om-w small{display:block;font-size:12.5px;color:inherit;opacity:.9}"+
".om-ag{display:grid;grid-template-columns:repeat(5,1fr);gap:5px}#app .om-ag button{margin:0;padding:7px 1px 5px;min-height:78px;background:#2b2e25;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #6d6348;clip-path:none;font-size:14px;line-height:1.25;color:var(--ink)}#app .om-ag img{display:block;margin:0 auto 4px}#app .om-ag small{display:block;font-size:11.5px;color:var(--mute)}"+
"#om-nav{position:fixed;left:0;right:0;bottom:0;z-index:5;background:var(--card);border-top:2px solid #0f0d0a;padding-bottom:env(safe-area-inset-bottom)}#om-nav div{max-width:560px;margin:0 auto;display:grid;grid-template-columns:repeat(3,1fr)}#app #om-nav button,#om-nav button{position:relative;margin:0;border:0;background:none;color:var(--mute);min-height:60px;font-size:14px;clip-path:none;box-shadow:none}#om-nav button.on{background:#7d2a22!important;color:#ffefc4!important;box-shadow:inset 0 0 0 2px #b08a3e!important}#om-nav img{display:block;margin:0 auto 3px}#om-nav em{position:absolute;top:5px;left:calc(50% + 14px);background:#b3392b;color:#fff;font-style:normal;font-size:12px;min-width:18px;line-height:17px;border:1px solid #0f0d0a}"+
".om-m .ps-say{font-size:15px}.om-rk{display:flex;align-items:center;gap:8px;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;padding:6px 9px;margin-bottom:5px;font-size:15.5px}.om-rk.on{box-shadow:inset 0 0 0 2px #b08a3e;background:#2c2418}.om-rk .flag{width:28px;height:auto;flex:none}.om-rk>b{width:20px;font-weight:normal;flex:none}.om-rk>span{width:50%;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.om-rk>em{font-style:normal;min-width:52px;text-align:right}";
document.head.appendChild(css);

// ───── 天下大势：state 只带第几版，对不上才来取变了的 ─────
var W={stamp:0,order:[],rows:{},news:[]},asking=false,failAt=0,gotAt=0,tab="world",facing=null,picked=null,lords=false,rankBy="pow",armed=null,noteSeen=null,fallSeen=null,newsSeen=0,touching=0,wasIn=null,R={stamp:0,me:null,rows:{}},relAsk=false;
function S(){return EC.state()}
function O(){return S().open}
function rel(id){return R.stamp===O().relStamp||R.me===(O().me||{}).id?R.rows[id]||null:null}
function mine(){var m=O().me;return m?W.rows[m.id]:null}
function fetchWorld(){
  // 隔四秒取一回；自己刚下了令的马上取
  if(asking||W.stamp===O().stamp||Date.now()-failAt<2000||Date.now()-gotAt<4000)return;asking=true;gotAt=Date.now();
  var last=W.news.length?W.news[W.news.length-1].id:0;
  EC.api("POST","/api/open/world",{have:W.stamp,news:last}).then(function(r){
    asking=false;var j=r.json;if(r.status!==200||!j.ready){failAt=Date.now();return}
    if(j.whole){W.rows={};W.news=[]}
    j.rows.forEach(function(x){W.rows[x.id]=x});W.order=j.order;W.stamp=j.stamp;
    // 名次：比它多的有几国，加一
    var all=free();[["pow","r"],["city","cr"],["army","ar"]].forEach(function(k){all.forEach(function(x){x[k[1]]=1+all.filter(function(y){return y[k[0]]>x[k[0]]}).length})});
    var at={};W.news.forEach(function(n){at[n.id]=1});j.news.forEach(function(n){if(!at[n.id])W.news.push(n)});W.news=W.news.slice(-80);
    EC.render();
  },function(){asking=false;failAt=Date.now()});
}
function send(act,target,arg){armed=null;gotAt=0;EC.api("POST","/api/open",{"do":act,target:String(target),arg:arg==null?"-1":String(arg)}).then(function(r){if(r.status!==200)EC.toast(t("x_fail"),true);setTimeout(EC.poll,350)},function(){EC.toast(t("e_net"),true)})}
function fetchRel(){
  var o=O();if(!o.me||!o.relStamp||relAsk||R.stamp===o.relStamp)return;relAsk=true;var id=o.me.id;
  EC.api("GET","/api/open/rel").then(function(r){relAsk=false;if(r.status===200&&r.json.rows&&r.json.me===id){R=r.json;EC.render()}},function(){relAsk=false});
}
// 不好反悔的(背盟、起兵)要点两下
function twice(key,go){if(armed===key){go();return}armed=key;EC.render();setTimeout(function(){if(armed===key){armed=null;EC.render()}},4000)}
function why(k,n){return t("x_"+k,n||"")}
function signed(v){return(v>0?"+":v<0?"−":"")+Math.abs(v)}
function flag(x,cls){return EC.flagEl(x.f,x.c,cls||"s")}
function nameP(x){var s=el("span",null,x.n);if(x.p){s.appendChild(document.createTextNode(" "));s.appendChild(el("span","om-p",x.p))}return s}
function vs(a,b){var d=el("div","om-vs"),i=el("i");i.style.width=(a+b>0?Math.max(2,Math.min(98,a*100/(a+b))):50)+"%";d.appendChild(i);d.appendChild(el("i"));return d}
function btn(cls,icon,label,small,go,size){var b=el("button",cls);if(icon)b.appendChild(sic(icon,size||18));var s=el("span",null,label);if(small)s.appendChild(el("small",null,small));b.appendChild(s);b.onclick=function(e){e.stopPropagation();go(b)};return b}
function head(title,x,right,back){var h=el("div","om-hd");if(back){var b=el("button","om-back","‹");b.onclick=back;h.appendChild(b)}if(x)h.appendChild(flag(x,"m"));h.appendChild(el("b",null,title));var e=el("span","e");if(right)e.appendChild(typeof right==="string"?document.createTextNode(right):right);h.appendChild(e);return h}
function hh(icon,title,right){var h=el("div","om-hh");h.appendChild(sic(icon,20));h.appendChild(document.createTextNode(title));if(right)h.appendChild(el("span","e",right));return h}
function stage(x,bg,cls,left,width){var s=K.scene({line:x&&x.line,modern:x&&x.mod},bg);s.className+=" "+cls;if(x&&x.look)K.figure(s,x.look,x.rid,left,width);s.appendChild(el("div","ps-sh"));return s}
function line(d,label,text,cls){var p=el("div");p.appendChild(el("span","om-mu",label+" "));p.appendChild(el("span",cls,text));d.appendChild(p);return p}
// 一块一块地画：那一块的数没变就不动它(免得按钮正要点就换了、立绘闪)
function block(box,key,sig,build){
  var b=null,i;for(i=0;i<box.children.length;i++)if(box.children[i]._k===key)b=box.children[i];
  if(!b){b=el("div");b._k=key}
  // 照画的先后摆
  if(box.children[box._at]!==b)box.insertBefore(b,box.children[box._at]||null);box._at++;
  b._on=true;sig=EC.lang()+sig;if(b._sig===sig)return b;
  var x=[].map.call(b.querySelectorAll(".om-cs"),function(c){return c.scrollLeft});
  b._sig=sig;b.textContent="";build(b);[].forEach.call(b.querySelectorAll(".om-cs"),function(c,n){c.scrollLeft=x[n]||0});return b;
}
function blocks(box,page,draw){if(box._page!==page){box._page=page;box.textContent="";window.scrollTo(0,0)}[].forEach.call(box.children,function(c){c._on=false});box._at=0;draw();[].slice.call(box.children).forEach(function(c){if(!c._on)box.removeChild(c)})}
["touchstart","mousedown"].forEach(function(e){document.addEventListener(e,function(){touching=Date.now()},{passive:true})});
["touchend","mouseup","touchcancel"].forEach(function(e){document.addEventListener(e,function(){setTimeout(function(){touching=0},60)},{passive:true})});

function nav(asks){
  var n=$("om-nav");if(!n){n=el("nav");n.id="om-nav";n.appendChild(el("div"));$("app").appendChild(n)}n.hidden=false;
  var me=O().me,list=[me?["world","swords","om_tab_world"]:["pick","map","om_tab_pick"],["news","edict","om_tab_news"],["rank","crown","om_tab_rank"]];if(!me)list[0][1]="globe";
  var fresh=tab==="news"?0:W.news.filter(function(x){return x.id>newsSeen}).length,sig=JSON.stringify([EC.lang(),tab,!!me,asks,fresh,facing]);if(n._sig===sig)return;n._sig=sig;
  var d=n.firstChild;d.textContent="";list.forEach(function(x,i){var b=el("button",tab===x[0]?"on":"");b.appendChild(sic(x[1],22));b.appendChild(document.createTextNode(t(x[2])));var c=i===0?asks:x[0]==="news"?fresh:0;if(c)b.appendChild(el("em",null,c>9?"9+":c));b.onclick=function(){tab=x[0];facing=null;EC.render()};d.appendChild(b)});
}
function speak(){
  var top=0,o=O();o.notes.forEach(function(n){top=Math.max(top,n.id)});
  if(noteSeen==null||top&&top<noteSeen){noteSeen=top;return}
  var said=o.notes.filter(function(n){return n.id>noteSeen});if(!said.length)return;noteSeen=top;
  EC.toast(said.slice(-3).map(function(n){return t((n.k.slice(0,2)==="x_"?"":"n_")+n.k,n.a[0]||"",n.a[1]||"")}).join("\n"),!said[said.length-1].ok);
}

// ───── 挑国 ─────
function free(){return W.order.map(function(id){return W.rows[id]}).filter(function(x){return x})}
function drawPick(){
  EC.show("s-vacant");var o=O(),box=$("om-pick");if(!box){box=el("div");box.id="om-pick";$("s-vacant").appendChild(box)}
  var all=free(),kings=all.filter(function(x){return x.role!=="member"}),princes=all.filter(function(x){return x.role==="member"});
  if(lords&&!princes.length)lords=false;if(!lords&&!kings.length&&princes.length)lords=true;
  var list=(lords?princes:kings).slice().sort(function(a,b){return!!a.p-!!b.p});
  if(!picked||!W.rows[picked])picked=(list.filter(function(x){return!x.p})[0]||list[0]||{}).id||null;
  var x=W.rows[picked];
  blocks(box,"pick",function(){
    block(box,"hd",o.here+"/"+o.free,function(b){b.appendChild(head(t("om_pick"),null,t("om_crowd",o.here,o.free)))});
    var low=block(box,"low",JSON.stringify([lords,picked,o.may,o.place,list.map(function(r){return[r.id,r.n,r.p,r.look,r.f]}),x&&[x.city,x.army,x.r,x.g,x.p,x.ruler,x.n]]),function(b){
      var w=el("div","om-low"),tb=el("div","om-tb");
      [["om_kings",kings.length,false],["om_lords",princes.length,true]].forEach(function(d){var c=el("button",lords===d[2]?"on":"",t(d[0],d[1]));c.onclick=function(){lords=d[2];picked=null;EC.render()};tb.appendChild(c)});w.appendChild(tb);
      var cs=el("div","om-cs");list.forEach(function(r){var c=el("button","om-cd"+(r.id===picked?" on":"")),f=el("span","om-f");f.appendChild(EC.prFace(r.look,r.rid,62));c.appendChild(f);c.appendChild(flag(r));var d=el("div");d.appendChild(el("span",null,r.n));var s=el("small",r.p?"om-p":"om-gr",r.p||t("om_free"));d.appendChild(s);c.appendChild(d);c.onclick=function(){picked=r.id;EC.render()};cs.appendChild(c)});w.appendChild(cs);
      if(x){
        var s=stage(x,"throne","","24%",104),p=el("div","om-pn"),h=el("div");h.className="om-1";h.appendChild(el("b",null,x.n));p.appendChild(h);p.appendChild(el("div","om-1 om-mu",x.ruler));
        line(p,t("om_city"),x.city+" ").appendChild(el("span","om-mu",t("om_nth",x.cr)));line(p,t("om_army"),EC.short(x.army)+" ").appendChild(el("span","om-mu",t("om_nth",x.ar)));
        line(p,t("om_grade"),t("om_"+x.g),x.g==="easy"?"om-gr":x.g==="hard"?"om-re":"om-go");s.appendChild(p);w.appendChild(s);
      }
      var g=el("button","om-go-b",!x?t("om_none"):x.p?x.p:o.may?t("om_take",x.n):t("om_line",o.place+1)+" · "+t("om_line_note"));g.disabled=!x||!!x.p||!o.may;g.onclick=function(){g.disabled=true;send("take",x.id)};w.appendChild(g);b.appendChild(w);
    });
    low.style.marginTop="auto";
  });
  document.body.style.setProperty("--omh",(box.querySelector(".om-low")||box).offsetHeight+"px");
}

// ───── 天下 ─────
function rowOf(x){
  var me=mine(),r=rel(x.id)||{},ally=me.ally.indexOf(x.id)>=0,foe=me.foe.indexOf(x.id)>=0,court=O().me.core===x.id,d=el("div","om-rw");d.appendChild(flag(x,"m"));
  var n=el("div","om-nm"),h=el("div","om-r");h.appendChild(nameP(x));
  h.appendChild(el("span","e "+(foe?"om-re":ally?"om-gr":court?"om-go":"om-mu"),foe?t("om_foe_tag"):ally?t("om_ally_tag"):court?t("om_court_tag"):r.o==null?"":t("om_like",signed(r.o))));n.appendChild(h);n.appendChild(vs(me.army,x.army));d.appendChild(n);
  function b(cls,icon,label,off,go){var c=btn("om-b "+cls+(off?" off":""),icon,label,null,function(){if(off)EC.toast(x.n+" · "+why(off,x.n),true);else go()});d.appendChild(c)}
  if(foe)b("y","whiteflag",t("om_peace"),null,function(){send("peace",x.id)});
  else if(court)b("r","fire",armed==="rise"?t("om_sure"):t("om_rise"),r.r,function(){twice("rise",function(){send("rise",x.id)})});
  else{b("r","swords",t("om_w"),r.w,function(){send("war",x.id)});b("g","shield",t("om_a"),r.a,function(){send("ally",x.id)})}
  d.onclick=function(){facing=x.id;EC.render()};return d;
}
function drawWorld(box){
  var o=O(),m=o.me,x=mine();
  block(box,"hd",m.name+S().seat+(x&&x.f),function(b){b.appendChild(head(m.name,x,el("span","om-p",S().seat)))});
  if(!x)return;
  (o.asks||[]).forEach(function(a){
    var who=W.rows[a.from]||{n:"?"},at=a.arg&&W.rows[a.arg];
    block(box,"ask"+a.id,a.left+who.n+(at?at.n:""),function(b){var c=el("div","om-k on"),h=el("div","om-r"),g=el("div","om-r");c.style.boxShadow="inset 0 0 0 2px #b08a3e";
      if(who.f||who.c)h.appendChild(flag(who));h.appendChild(el("span",null,t("om_ask_"+a.k,who.n+(who.p?" "+who.p:""),at?at.n:"")));h.appendChild(el("span","e om-mu",t("om_sec",a.left)));c.appendChild(h);
      var y=btn("om-sm g",null,t("om_yes"),null,function(){send("answer",a.id,1)}),n=btn("om-sm r",null,t("om_no"),null,function(){send("answer",a.id,0)});y.style.flex=n.style.flex="1";g.appendChild(y);g.appendChild(n);c.appendChild(g);b.appendChild(c)});
  });
  block(box,"me",JSON.stringify([x.look,x.r,x.city,x.army,m.money]),function(b){
    var s=stage(x,"throne","om-s","20%",112),k=el("div","om-kp");
    [["crown",t("om_nth",x.r),"om_power","om-go"],["city",x.city,"om_city"],["military",EC.short(x.army),"om_army"],["cash_coins",EC.short(m.money),"om_money","om-go"]].forEach(function(v){var d=el("div");d.appendChild(sic(v[0],22));d.appendChild(el("b",v[3],v[1]));d.appendChild(el("small",null,t(v[2])));k.appendChild(d)});s.appendChild(k);b.appendChild(s)});
  (o.wars||[]).forEach(function(w,i){
    var f=W.rows[w.id]||{n:w.name};
    block(box,"war"+w.id+"/"+i,JSON.stringify([w,f.n,f.f]),function(b){var c=el("div","om-k"),h=el("div","om-r"),v=el("div","om-r"),g=el("div","om-r");
      h.appendChild(sic("swords",20));h.appendChild(el("span","om-re",t("om_versus",f.n)));if(f.p)h.appendChild(el("span","om-p",f.p));h.appendChild(el("span","e om-mu",w.months<12?t("om_months",w.months+1):t("om_years",Math.floor(w.months/12)+1)));c.appendChild(h);
      v.appendChild(el("span",w.score>=0?"om-gr":"om-re",signed(w.score)));v.appendChild(vs(50+w.score/2,50-w.score/2));v.appendChild(flag(f));c.appendChild(v);
      g.appendChild(el("span","om-gr",t("om_got",w.got)));g.appendChild(el("span","om-re",t("om_lost",w.lost)));var p=btn("om-sm y",null,t(w.main?"om_peace":"om_quit"),null,function(){p.disabled=true;send("peace",w.id)});p.className+=" e";g.appendChild(p);c.appendChild(g);b.appendChild(c)});
  });
  block(box,"rh","",function(b){b.appendChild(hh("globe",t("om_realms"),t("om_more")))});
  // 打着的、盟友、朝廷在前，够得着的其次
  var list=free().filter(function(r){return r.id!==m.id}),score=function(r){var e=rel(r.id)||{};return x.foe.indexOf(r.id)>=0?0:m.core===r.id?1:x.ally.indexOf(r.id)>=0?2:e.w!=="far"?3:e.a!=="far"?4:5};
  list.map(function(r,i){return[score(r),i,r]}).sort(function(a,b){return a[0]-b[0]||a[1]-b[1]}).forEach(function(q,i){var r=q[2];
    block(box,"r"+i,JSON.stringify([r.id,r.n,r.p,r.f,r.army,x.army,x.ally.indexOf(r.id),x.foe.indexOf(r.id),rel(r.id),m.core===r.id&&armed]),function(b){b.appendChild(rowOf(r))})});
}

// ───── 对一国 ─────
function flags(d,ids){if(!ids.length)d.appendChild(document.createTextNode(t("om_nobody")));ids.slice(0,3).forEach(function(id){var r=W.rows[id];if(!r)return;d.appendChild(flag(r));d.appendChild(document.createTextNode(r.n))});if(ids.length>3)d.appendChild(document.createTextNode(" +"+(ids.length-3)))}
function drawFace(box){
  var o=O(),m=o.me,me=mine(),x=W.rows[facing];if(!x||!me){facing=null;EC.render();return}
  var r=rel(x.id)||{},ally=me.ally.indexOf(x.id)>=0,foe=me.foe.indexOf(x.id)>=0,court=m.core===x.id;
  block(box,"hd",x.n+x.p+x.f,function(b){b.appendChild(head(x.n,x,x.p?el("span","om-p",x.p):null,function(){facing=null;EC.render()}))});
  var said=foe?"war":court?"court":ally?"ally":r.o>=20?"warm":r.o<=-20?"cold":"plain";
  block(box,"st",JSON.stringify([x.look,x.city,x.army,x.ally,x.foe,said,x.ruler]),function(b){
    var s=stage(x,foe?"war":"throne","om-m","23%",140),p=el("div","om-pn");p.appendChild(el("b",null,x.ruler||x.n));var q=line(p,t("om_city"),x.city+"  ");q.appendChild(el("span","om-mu",t("om_army")+" "));q.appendChild(document.createTextNode(EC.short(x.army)));
    flags(line(p,t("om_allies"),""),x.ally);flags(line(p,t("om_foes"),""),x.foe);s.appendChild(p);
    var y=el("div","ps-say",t("say_"+said));y.insertBefore(el("span","ps-who",x.ruler||x.n),y.firstChild);s.appendChild(y);b.appendChild(s)});
  function sum(a,not){return a.army+a.ally.reduce(function(n,id){var v=W.rows[id];return n+(v&&id!==not.id&&not.ally.indexOf(id)<0?v.army:0)},0)}
  var a=sum(me,x),c=sum(x,me),q=a/Math.max(1,c);
  block(box,"vs",[me.army,x.army,a,c].join(),function(b){var k=el("div","om-k"),h=el("div","om-r"),g=el("div","om-r");h.appendChild(el("span","om-gr",EC.short(me.army)));h.appendChild(vs(me.army,x.army));h.appendChild(el("span","om-re",EC.short(x.army)));k.appendChild(h);
    g.appendChild(el("span","om-mu",t("om_sum",EC.short(a),EC.short(c))));g.appendChild(el("span","e "+(q>=1.1?"om-gr":q<.9?"om-re":"om-go"),t(q>=2?"om_far_up":q>=1.1?"om_up":q>=.9?"om_even":q>=.5?"om_down":"om_far_down")));k.appendChild(g);b.appendChild(k)});
  block(box,"go",JSON.stringify([r,foe,ally,court,armed,x.p,me.ally]),function(b){
    var g=el("div","om-2");function big(cls,icon,label,small,off,go){g.appendChild(btn("om-w "+cls+(off?" off":""),icon,label,off?why(off,x.n):small,function(){if(off)EC.toast(why(off,x.n),true);else go()},26))}
    var with_=me.ally.filter(function(id){return x.ally.indexOf(id)<0&&W.rows[id]}).map(function(id){return W.rows[id].n}),answer=x.p?t("om_waits",x.p):t("om_at_once");
    if(foe)big("y","whiteflag",t("om_peace"),x.p?answer:null,null,function(){send("peace",x.id)});
    else if(court)big("r","fire",armed==="rise"?t("om_sure"):t("om_rise"),null,r.r,function(){twice("rise",function(){send("rise",x.id)})});
    else big("r","swords",t("om_war"),with_.length?t("om_with",with_.slice(0,2).join(" ")):null,r.w,function(){send("war",x.id)});
    if(ally)big("g","broken_chain",armed==="un"+x.id?t("om_sure"):t("om_unally"),null,null,function(){twice("un"+x.id,function(){send("unally",x.id)})});
    else big("g","shield",t("om_ally"),answer,r.a,function(){send("ally",x.id)});b.appendChild(g)});
  block(box,"mh","",function(b){b.appendChild(hh("envoy",t("om_means")))});
  block(box,"mm",JSON.stringify([r,m.gift,m.gain,m.sow,o.rules]),function(b){var g=el("div","om-ag");
    [["call","hands","c",t("om_call_s")],["gift","cash_coins","g",t("om_gift_s",EC.short(m.gift),m.gain)],["submit","title","s",t("om_submit_s")],["sow","broken_chain","d",t("om_sow_s",EC.short(m.sow),Math.round(o.rules.odds*100))],["truce","whiteflag","t",t("om_truce_s",o.rules.truce)]].forEach(function(v){var off=r[v[2]];
      g.appendChild(btn(off?"off":"",v[1],t("om_"+v[0]),off?why(off,x.n):v[3],function(){if(off)EC.toast(t("om_"+v[0])+" · "+why(off,x.n),true);else send(v[0],x.id)},24))});b.appendChild(g)});
}

// ───── 战报、排行 ─────
var NI={war:"swords",city:"city",fell:"broken_chain",rise:"fire",ally:"shield",unally:"broken_chain",peace:"whiteflag",truce:"whiteflag",take:"crown",submit:"title",join:"military"};
function when(y,m){return(EC.T[EC.lang()].date?t("date",y,m):y+" · "+m)}
function drawNews(box){
  block(box,"hd",S().year+"",function(b){b.appendChild(head(t("om_tab_news"),mine(),t("om_years",S().year)))});
  newsSeen=W.news.reduce(function(a,n){return Math.max(a,n.id)},0);
  if(!W.news.length)block(box,"no","",function(b){b.appendChild(el("div","om-k om-mu",t("om_nonews")))});
  W.news.slice().reverse().forEach(function(n){block(box,"n"+n.id,"",function(b){
    var r=el("div","om-rw"),d=el("div"),key="nw_"+n.k+(n.k==="city"&&n.t?"1":n.k==="fell"&&!n.a?"0":"");r.style.cursor="default";r.appendChild(sic(NI[n.k]||"edict",24));d.style.lineHeight="1.35";
    t(key,"\u0001","\u0002").replace("{n}",n.n||"").replace("{t}",n.t||"").split(/([\u0001\u0002])/).forEach(function(s){if(s==="\u0001"||s==="\u0002"){var v=s==="\u0001"?n.a:n.b;if(v)d.appendChild(nameP(v))}else if(s)d.appendChild(document.createTextNode(s))});
    d.appendChild(el("div","om-mu",n.y+"."+n.m)).style.fontSize="13px";r.appendChild(d);b.appendChild(r)})});
}
function drawRank(box){
  block(box,"hd",S().year+"",function(b){b.appendChild(head(t("om_tab_rank"),mine(),t("om_years",S().year)))});
  block(box,"tb",rankBy,function(b){var d=el("div","om-tb");[["pow","om_power"],["m","om_merit"],["y","om_reign"]].forEach(function(v){var c=el("button",rankBy===v[0]?"on":"",t(v[1]));c.onclick=function(){rankBy=v[0];EC.render()};d.appendChild(c)});b.appendChild(d)});
  // 战功、在位只算有人领着的
  var list=free().filter(function(x){return rankBy==="pow"||x.p}).sort(function(a,b){return(b[rankBy]||0)-(a[rankBy]||0)}).slice(0,50),top=list.length?Math.max(1,list[0][rankBy]||0):1,id=(O().me||{}).id;
  list.forEach(function(x,i){block(box,"k"+i,JSON.stringify([x.id,x.n,x.p,x.f,x[rankBy],top,id]),function(b){var r=el("div","om-rk"+(x.id===id?" on":""));r.appendChild(el("b",i<3?"om-go":"om-mu",i+1));r.appendChild(flag(x));r.appendChild(nameP(x));r.appendChild(K.bar((x[rankBy]||0)*100/top,"#e8bc55"));r.appendChild(el("em",null,rankBy==="y"?t("om_y",x.y||0):EC.short(x[rankBy]||0)));b.appendChild(r)})});
}
function drawFall(box){
  var f=O().fall;block(box,"hd",f.realm,function(b){b.appendChild(head(t(f.why==="fell"?"om_fell_h":"om_absorbed_h",f.realm),null,el("span","om-p",S().seat)))});
  block(box,"f",JSON.stringify(f),function(b){var s=stage(null,"study","om-s","25%",100),p=el("div","om-pn");p.style.width="60%";p.style.right="50%";p.style.transform="translateX(50%)";p.style.textAlign="center";p.appendChild(el("b",null,t("om_lived",f.years)));
    p.appendChild(el("div",null,t("om_peak",f.peak)));p.appendChild(el("div",null,t("om_merit")+" "+f.merit+" · "+t("om_felled",f.felled)));if(f.rank)p.appendChild(el("div","om-mu",t("om_best",f.rank)));s.appendChild(p);b.appendChild(s);
    var g=el("button","om-go-b",t("om_again"));g.onclick=function(){fallSeen=JSON.stringify(f);tab="pick";EC.render()};b.appendChild(g)});
}

window.OPENMODE={
  // 挑国的那一屏要不要地图
  picking:function(){var o=O();return!o.me&&tab!=="news"&&tab!=="rank"&&!(o.fall&&JSON.stringify(o.fall)!==fallSeen)},
  draw:function(){
    fetchWorld();fetchRel();speak();var o=O(),inn=!!o.me;
    if(wasIn!==inn){wasIn=inn;tab=inn?"world":"pick";facing=null;picked=null;armed=null}
    if(touching&&Date.now()-touching<1500)return;
    nav(inn?(o.asks||[]).length:0);
    if(OPENMODE.picking()){drawPick();return}
    EC.show("s-open");var box=$("s-open");
    if(tab==="news")blocks(box,"news",function(){drawNews(box)});
    else if(tab==="rank")blocks(box,"rank",function(){drawRank(box)});
    else if(!inn)blocks(box,"fall",function(){drawFall(box)});
    else if(facing)blocks(box,"f"+facing,function(){drawFace(box)});
    else blocks(box,"world",function(){drawWorld(box)});
  },
  // 地图上点了一国
  pick:function(r){var x=r&&W.rows[String(r.id)];if(!x)return;lords=x.role==="member";picked=x.id;touching=0;EC.render()},
  off:function(){var n=$("om-nav");if(n)n.hidden=true;wasIn=null}
};
})();
