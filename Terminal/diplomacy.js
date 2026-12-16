// 外交八屏(见 Scripts/Terminal/TerminalHost.Diplomacy)：列国、来使、一国、议价、盟约，近代的条约、危机、公会、情报。
// 参考稿 Tasks/ui-mockups/phone-diplomacy.png。画在施政页里；部件借 persona.js 的(window.PERSONA.kit)，内容点开才向游戏要
(function(){
"use strict";
var EC=window.EC,K=window.PERSONA.kit,el=EC.el,t=EC.t,sic=EC.sic,button=K.button,face=K.face;
(function(){var A={
cz:{dq_title:"外交",dq_case:"来使",dq_hub:"列国",dq_pacts:"盟约",dq_treaty:"条约",dq_crisis:"危机",dq_league:"公会",dq_intel:"情报",dq_warm:"交好",dq_wary:"观望",dq_cold:"交恶",dq_subject:"属国",dq_hot:"急",dq_rest:"其余各国",dq_calm:"四邻无事",dq_nobody:"还不知道别的国家",
 dq_nocase:"眼下没有来使",dq_prestige:"国威",dq_opinion:"好感",dq_force:"兵势",dq_seek:"{0}的索求",dq_left:"还有 {0} 个月要答",dq_odds:"成算 {0}%",dq_wrath:"开战 {0}%",dq_totable:"上天平",dq_again:"再点一下就定",dq_cities:"{0} 城",dq_age:"{0} 岁",dq_want:"所求",dq_fear:"所忌",
 dq_amity:"结交",dq_gain:"利害",dq_break:"翻脸",dq_months:"往返 {0} 月",dq_atonce:"当场就办",dq_spend:"花 {0}",dq_go:"遣使 · {0}",dq_sent:"使者已在路上",dq_spy:"谋划",dq_noparts:"没有旧事可记",dq_bargain:"与{0}议价",dq_need:"对方要 {0}",dq_eager:"对方肯让 {0}",dq_even:"对方不要价",
 dq_we:"本国出",dq_they:"对方给",dq_more:"还有 {0} 样",dq_less:"收起",dq_who:"遣谁去",dq_whohere:"谁来说",dq_tongue:"口才 {0}",dq_talk:"{0}游说",dq_short:"还差 {0}",dq_spare:"余 {0}",dq_fill:"凑够",dq_send:"遣{0}出使",dq_sendplain:"遣使",dq_settle:"当庭开价",dq_human:"由对方君主亲自定夺",dq_empty:"先摆上条件",dq_nopact:"还没有盟约",
 dq_envoys:"邦交",dq_line:"过白线对方便签",dq_yes:"愿签",dq_gap:"差 {0}",dq_no:"不肯",dq_years:"余 {0} 年",dq_forever:"长期",dq_price:"加价",dq_noprice:"不加价",dq_sign:"签约 · {0}",dq_tear:"废约 · {0}",dq_deeds:"交涉",dq_nostate:"没有可往来的近代国家",
 dq_nocrisis:"眼下没有危机",dq_begin:"向谁发难",dq_ours:"本国",dq_ally:"盟友",dq_yieldodds:"对方退让 {0}%",dq_waitthem:"等对方回话",dq_othercrisis:"各国的危机",dq_monthsleft:"还有 {0} 个月",dq_by:"{0}提案",dq_for:"赞",dq_against:"反",dq_idle:"{0} 票未定",dq_perm:"常任席",dq_veto:"一票可否决",dq_vetoed:"{0}或否决",
 dq_lobby:"拉票",dq_lobbyyes:"劝一国赞成",dq_lobbyno:"劝一国反对",dq_voteyes:"赞成",dq_voteidle:"弃权",dq_voteno:"反对",dq_move:"另提一案",dq_past:"往期议案",dq_nomotion:"眼下没有议案",dq_noleague:"还没有公会",dq_notmember:"本国不是会员",dq_nopast:"还没有表决过",dq_forecast:"估计赞成 {0}%",dq_about:"以哪国为题",
 dq_stations:"情报站",dq_depth:"根底",dq_ready:"待命",dq_ops:"在{0}动手",dq_winblow:"得手 · 败露",dq_home:"本国境内",dq_caught:"查获 {0}",dq_clean:"没有查获",dq_open:"设站",dq_run:"{0} · 花 {1}",dq_close:"撤站",dq_gone:"这件事已经过去",dq_loading:"取档中"},
ch:{dq_title:"外交",dq_case:"來使",dq_hub:"列國",dq_pacts:"盟約",dq_treaty:"條約",dq_crisis:"危機",dq_league:"公會",dq_intel:"情報",dq_warm:"交好",dq_wary:"觀望",dq_cold:"交惡",dq_subject:"屬國",dq_hot:"急",dq_rest:"其餘各國",dq_calm:"四鄰無事",dq_nobody:"還不知道別的國家",
 dq_nocase:"眼下沒有來使",dq_prestige:"國威",dq_opinion:"好感",dq_force:"兵勢",dq_seek:"{0}的索求",dq_left:"還有 {0} 個月要答",dq_odds:"成算 {0}%",dq_wrath:"開戰 {0}%",dq_totable:"上天平",dq_again:"再點一下就定",dq_cities:"{0} 城",dq_age:"{0} 歲",dq_want:"所求",dq_fear:"所忌",
 dq_amity:"結交",dq_gain:"利害",dq_break:"翻臉",dq_months:"往返 {0} 月",dq_atonce:"當場就辦",dq_spend:"花 {0}",dq_go:"遣使 · {0}",dq_sent:"使者已在路上",dq_spy:"謀劃",dq_noparts:"沒有舊事可記",dq_bargain:"與{0}議價",dq_need:"對方要 {0}",dq_eager:"對方肯讓 {0}",dq_even:"對方不要價",
 dq_we:"本國出",dq_they:"對方給",dq_more:"還有 {0} 樣",dq_less:"收起",dq_who:"遣誰去",dq_whohere:"誰來說",dq_tongue:"口才 {0}",dq_talk:"{0}遊說",dq_short:"還差 {0}",dq_spare:"餘 {0}",dq_fill:"湊夠",dq_send:"遣{0}出使",dq_sendplain:"遣使",dq_settle:"當庭開價",dq_human:"由對方君主親自定奪",dq_empty:"先擺上條件",dq_nopact:"還沒有盟約",
 dq_envoys:"邦交",dq_line:"過白線對方便簽",dq_yes:"願簽",dq_gap:"差 {0}",dq_no:"不肯",dq_years:"餘 {0} 年",dq_forever:"長期",dq_price:"加價",dq_noprice:"不加價",dq_sign:"簽約 · {0}",dq_tear:"廢約 · {0}",dq_deeds:"交涉",dq_nostate:"沒有可往來的近代國家",
 dq_nocrisis:"眼下沒有危機",dq_begin:"向誰發難",dq_ours:"本國",dq_ally:"盟友",dq_yieldodds:"對方退讓 {0}%",dq_waitthem:"等對方回話",dq_othercrisis:"各國的危機",dq_monthsleft:"還有 {0} 個月",dq_by:"{0}提案",dq_for:"贊",dq_against:"反",dq_idle:"{0} 票未定",dq_perm:"常任席",dq_veto:"一票可否決",dq_vetoed:"{0}或否決",
 dq_lobby:"拉票",dq_lobbyyes:"勸一國贊成",dq_lobbyno:"勸一國反對",dq_voteyes:"贊成",dq_voteidle:"棄權",dq_voteno:"反對",dq_move:"另提一案",dq_past:"往期議案",dq_nomotion:"眼下沒有議案",dq_noleague:"還沒有公會",dq_notmember:"本國不是會員",dq_nopast:"還沒有表決過",dq_forecast:"估計贊成 {0}%",dq_about:"以哪國為題",
 dq_stations:"情報站",dq_depth:"根底",dq_ready:"待命",dq_ops:"在{0}動手",dq_winblow:"得手 · 敗露",dq_home:"本國境內",dq_caught:"查獲 {0}",dq_clean:"沒有查獲",dq_open:"設站",dq_run:"{0} · 花 {1}",dq_close:"撤站",dq_gone:"這件事已經過去",dq_loading:"取檔中"},
en:{dq_title:"Diplomacy",dq_case:"Envoy",dq_hub:"Realms",dq_pacts:"Pacts",dq_treaty:"Treaties",dq_crisis:"Crisis",dq_league:"League",dq_intel:"Intel",dq_warm:"Warm",dq_wary:"Wary",dq_cold:"Hostile",dq_subject:"Subject",dq_hot:"Now",dq_rest:"Other realms",dq_calm:"The borders are quiet",dq_nobody:"No other realm is known yet",
 dq_nocase:"No envoy is waiting",dq_prestige:"Prestige",dq_opinion:"Opinion",dq_force:"Arms",dq_seek:"What {0} demands",dq_left:"{0} months to answer",dq_odds:"{0}% odds",dq_wrath:"{0}% war",dq_totable:"Bargain",dq_again:"Tap again to decide",dq_cities:"{0} cities",dq_age:"age {0}",dq_want:"Wants",dq_fear:"Fears",
 dq_amity:"Friendship",dq_gain:"Interest",dq_break:"Breach",dq_months:"{0} months there and back",dq_atonce:"at once",dq_spend:"costs {0}",dq_go:"Send envoy · {0}",dq_sent:"An envoy is on the road",dq_spy:"Spies",dq_noparts:"Nothing between the two",dq_bargain:"Bargain: {0}",dq_need:"Price {0}",dq_eager:"Will yield {0}",dq_even:"No price asked",
 dq_we:"We give",dq_they:"They give",dq_more:"{0} more",dq_less:"Fewer",dq_who:"Who goes",dq_whohere:"Who speaks",dq_tongue:"Tongue {0}",dq_talk:"{0} pleads",dq_short:"Short {0}",dq_spare:"Spare {0}",dq_fill:"Meet it",dq_send:"Send {0}",dq_sendplain:"Send envoy",dq_settle:"Make the offer",dq_human:"Their ruler decides in person",dq_empty:"Offer something first",dq_nopact:"No pacts yet",
 dq_envoys:"Relations",dq_line:"Past the white line they sign",dq_yes:"Willing",dq_gap:"Short {0}",dq_no:"Refuses",dq_years:"{0} years left",dq_forever:"Open-ended",dq_price:"Sweeten",dq_noprice:"No sweetener",dq_sign:"Sign · {0}",dq_tear:"Denounce · {0}",dq_deeds:"Dealings",dq_nostate:"No modern state to deal with",
 dq_nocrisis:"No crisis right now",dq_begin:"Challenge whom",dq_ours:"Us",dq_ally:"Allies",dq_yieldodds:"They yield {0}%",dq_waitthem:"Waiting for their move",dq_othercrisis:"Crises abroad",dq_monthsleft:"{0} months left",dq_by:"Moved by {0}",dq_for:"For",dq_against:"Against",dq_idle:"{0} undecided",dq_perm:"Permanent seats",dq_veto:"One vote can veto",dq_vetoed:"{0} may veto",
 dq_lobby:"Lobby",dq_lobbyyes:"Win one vote for",dq_lobbyno:"Win one vote against",dq_voteyes:"For",dq_voteidle:"Abstain",dq_voteno:"Against",dq_move:"New motion",dq_past:"Past motions",dq_nomotion:"No motion on the floor",dq_noleague:"There is no league yet",dq_notmember:"Not a member",dq_nopast:"Nothing voted on yet",dq_forecast:"About {0}% for",dq_about:"Concerning",
 dq_stations:"Stations",dq_depth:"Roots",dq_ready:"Ready",dq_ops:"Act in {0}",dq_winblow:"success · exposure",dq_home:"At home",dq_caught:"Found {0}",dq_clean:"Nothing found",dq_open:"Open",dq_run:"{0} · costs {1}",dq_close:"Withdraw",dq_gone:"That matter has passed",dq_loading:"Fetching"}
};for(var l in A)for(var k in A[l])EC.T[l][k]=A[l][k]})();

var css=document.createElement("style");css.textContent=
".dq{max-width:560px;margin:0 auto;--n:#7d2a22}.dq .ps-hd{font-size:18px}.dq .ps-hd>span:not(.sub){min-width:0;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.dq .ps-hd .sub{font-size:13px;white-space:nowrap}"+
"#app .dq .dq-b,.dq .dq-b{flex:none;width:30px;height:30px;min-height:0;margin:0;padding:0;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #7a6132;color:#FFEFC4;font-size:18px;line-height:1;clip-path:none}"+
".dq .ps-seg button{padding:4px 2px;font-size:15px}.dq-h{display:flex;align-items:center;gap:6px;color:#E8BC55;font-size:15px;margin:9px 0 5px}.dq-h .sub{margin-left:auto}"+
".dq-web{position:relative;aspect-ratio:40/41;background:radial-gradient(#23281f,#15180f);border:2px solid #0f0d0a;outline:2px solid #7a6132;outline-offset:-4px;margin-bottom:6px;overflow:hidden}.dq-web svg{position:absolute;inset:0;width:100%;height:100%}"+
"#app .dq .dq-n,.dq .dq-n{position:absolute;transform:translate(-50%,-50%);margin:0;padding:0;background:none;border:0;box-shadow:none;clip-path:none;min-height:0;color:var(--ink);font-size:14px;line-height:1.2;display:flex;flex-direction:column;align-items:center;gap:1px;width:84px}"+
".dq-f{position:relative;display:block}.dq .ps-seg i,.ps-seg.dq-seg i{top:-8px;right:-4px;min-width:16px;height:16px;line-height:16px;font-size:12px;padding:0 3px;z-index:2}.dq-seg{overflow:visible}.dq-n{z-index:1}.dq-half .ps-who{left:auto;right:-2px;max-width:135%}.dq-n .ps-face{box-shadow:0 0 0 2px var(--c)}.dq-n .flag{position:absolute;right:-12px;bottom:-3px;width:24px;z-index:1}.dq-n .dq-nm{background:rgba(18,20,14,.85);padding:1px 4px;max-width:96px;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.dq-n.me .ps-face{width:58px;height:58px}"+
".dq-mk{position:absolute;transform:translate(-50%,-50%);width:28px;height:28px;display:flex;align-items:center;justify-content:center;background:#171a13;border:2px solid var(--c)}"+
".dq-lg{display:flex;justify-content:center;gap:12px;font-size:12.5px;color:var(--mute);margin-bottom:8px}.dq-lg i{display:inline-block;width:16px;height:4px;margin-right:4px;vertical-align:3px}"+
".dq .ps-op .ps-l{gap:9px}.dq .ps-op .flag{width:32px}.dq .ps-op .sub{display:block;font-size:13px}.dq .ps-op.hot .r{color:#D0604C}.dq .ps-op>.ps-l>.r{flex:none;font-size:14px;color:var(--soft);text-align:right;max-width:46%}"+
".dq-card{position:absolute;right:8px;top:8px;width:54%;background:rgba(27,30,24,.94);border:2px solid #0f0d0a;outline:1px solid #7a6132;outline-offset:-4px;padding:9px 11px;font-size:14px;line-height:1.55}.dq-card b{color:#E8BC55;font-weight:normal;font-size:17px}.dq-card em{font-style:normal;color:var(--mute);margin-right:6px}"+
".dq-half.ps-sc{height:min(52vw,220px)}.dq-half canvas{object-position:center 20%}.dq-half .ps-fig{bottom:auto;top:6px}.dq-half .ps-say{left:auto;top:34px;bottom:auto;width:54%;font-size:14.5px}"+
".dq-wt{display:flex;align-items:center;gap:8px;font-size:14px;min-height:23px}.dq-wt>span:first-child{width:92px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}.dq-wt b{width:36px;text-align:right;font-weight:normal}.dq-tk{position:relative;flex:1;height:8px;background:#12130f}.dq-tk i{position:absolute;top:0;height:100%}.dq-tk:after{content:'';position:absolute;left:var(--m,50%);top:-2px;width:2px;height:12px;background:var(--mc,#6a6f5f)}"+
".dq-ag{display:grid;grid-template-columns:repeat(5,minmax(0,1fr));gap:5px}.dq-ag.three{grid-template-columns:repeat(3,minmax(0,1fr))}#app .dq-ag>button,.dq-ag>button{margin:0;min-height:58px;padding:5px 1px;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;clip-path:none;color:var(--ink);font-size:13.5px;line-height:1.2;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:3px;position:relative;overflow:hidden}"+
".dq-ag>button.no{color:#777d72}.dq-ag>button.no>img{filter:grayscale(.9) brightness(.55)}#app .dq-ag>button.on,.dq-ag>button.on{background:#2c2418;box-shadow:inset 0 0 0 1px #e8bc55}.dq-ag small{font-size:12px}.dq-ag>button>u{position:absolute;right:4px;top:4px;width:7px;height:7px;background:#E8BC55}"+
".dq-sc{position:relative;background:#1d2019;border:2px solid #0f0d0a;outline:2px solid #7a6132;outline-offset:-4px;margin-bottom:8px;aspect-ratio:402/196}.dq-sc svg{position:absolute;inset:0;width:100%;height:100%}.dq-sc>span{position:absolute;top:8px;font-size:14px}.dq-pan{position:absolute;width:29%;transform:translate(-50%,-100%);display:flex;justify-content:center;align-items:flex-end;gap:1px;flex-wrap:wrap}"+
".dq-2{display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1fr);gap:6px;align-items:start}.dq-2 .ps-op{padding:6px 8px!important;min-height:38px!important;font-size:14px!important;margin-bottom:5px!important}.dq-2 .ps-l{gap:5px!important}.dq-2 .ps-grow{overflow:hidden;text-overflow:ellipsis;line-height:1.25}"+
".dq-st{display:flex;gap:4px;margin-bottom:8px}.dq-st>div{flex:1;text-align:center;font-size:13.5px;color:#7d8377;padding:5px 0 4px;background:#1b1d17;border:2px solid #0f0d0a;border-bottom:5px solid #33372c}.dq-st .p{color:#b9bfae;border-bottom-color:#8a6a30}.dq-st .on{color:#ffefc4;background:#3a1d17;border-bottom-color:#E8BC55}.dq-st.red .on{border-bottom-color:#d0604c}"+
".dq-strip{display:flex;gap:5px;overflow-x:auto;margin-bottom:8px;padding-bottom:2px}#app .dq-strip>button,.dq-strip>button{flex:none;margin:0;min-height:38px;padding:4px 8px;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;color:var(--soft);font-size:14px;clip-path:none;display:flex;align-items:center;gap:6px}#app .dq-strip>button.on,.dq-strip>button.on{background:#2c2418;box-shadow:inset 0 0 0 1px #e8bc55;color:#FFEFC4}"+
".dq-pw{display:flex;height:12px;border:2px solid #0f0d0a;background:#12130f;flex:1}.dq-pw i{display:block;height:100%}.dq-row{display:flex;align-items:center;gap:7px;font-size:14px;margin-bottom:6px}.dq-fl{display:flex;gap:3px;align-items:center;font-size:13px;color:var(--mute)}.dq-fl .flag{width:24px}"+
".dq-seats{position:relative;aspect-ratio:400/170;background:#1d2019;border:2px solid #0f0d0a;outline:2px solid #7a6132;outline-offset:-4px;margin-bottom:8px}.dq-seats i{position:absolute;transform:translate(-50%,-50%);width:11px;height:11px;border:2px solid #0f0d0a}.dq-seats i.p{width:17px;height:17px;border-color:#ffefc4}.dq-seats i.m{outline:2px solid #8FB8BC}.dq-seats>span{position:absolute;left:0;right:0;bottom:8px;text-align:center;font-size:22px;color:#E8BC55}.dq-seats small{font-size:14px;color:var(--mute)}"+
".dq-3{display:grid;grid-template-columns:1fr 1fr 1fr;gap:6px;margin-bottom:6px}.dq-3 .ps-btn,.dq-2 .ps-btn{font-size:15px}.ps-btn.g{background:#3f6b36!important}.ps-btn.k{background:#3a3c34!important;box-shadow:inset 0 0 0 1px #6a6f5f!important}.dq-hint{min-height:40px;display:flex;align-items:center;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;padding:6px 11px;margin:8px 0;font-size:14px;color:var(--soft)}.dq-foot{position:sticky;bottom:-12px;z-index:2;margin-top:8px;padding:6px 0 12px;background:linear-gradient(rgba(38,41,33,0),#262921 25%)}.dq-foot>*{margin:0!important}.dq .sub.c{text-align:center;padding:16px 0}";
css.textContent+=".st-in>*:not(.st-host){display:none!important}.st-in.st-old>.st-show:not([hidden]){display:block!important}.st-old #decrees>.tiles,.st-old .mc-maphint{display:none!important}body.main #s-main [id^=p-].st-in,body.main [id^=p-].st-in.st-in{padding-top:8px!important}body.main:has(#app [id^=p-].st-in:not([hidden])) #win-head,body.main.side:has([id^=p-].st-in:not([hidden])) #win-head{display:none}";
document.head.appendChild(css);

var HEX={war:"#D0604C",cold:"#D0604C",wary:"#E8BC55",warm:"#7DB86A",subject:"#8FB8BC"};
var MARK={war:"swords",ally:"shield",marry:"phoenix",subject:"title",lord:"crown"};
var URGE={envoy:"envoy",war:"swords",crisis:"fire",expire:"edict",restless:"broken_chain",debt:"cash_coins"};
var DEAL={opinion_up:"envoy",ally:"shield",marry:"phoenix",pact:"hands",access_short:"road_connect",access_long:"keys",protect:"anchor",trade:"sentencing",trade_peace:"cash_coins",trade_war:"cash_coins",tribute:"title",end_tribute:"title",
  vassalize:"chain",release_vassal:"broken_chain",submit:"staff",leave_alliance:"broken_chain",declare:"swords",peace:"whiteflag",access_end:"wall"};
var TERM={money:"cash_coins",city:"city",vassal:"chain",title:"title",corps:"military",war:"sword",truce:"shield",withdraw:"helmet",hostage:"people",access:"road_connect"};
var ANSWER={grant:"hands",table:"sentencing",delay:"cash_coins",refuse:"veto",detain:"chain","return":"ingots",shelter:"shield",send:"wheat"};
var TREATY=["whiteflag","shield","market","anchor","rocket"];
var DEED={raise:"embassy",recall:"envoy",sever:"broken_chain",recognise:"seal",withdraw:"veto",challenge:"fire",sanction:"lock",lift:"keys",aid0:"cash_coins",aid1:"rifle_shells",aid2:"ingots",stop0:"veto",stop1:"veto",summit:"globe",hold:"swords",yield:"whiteflag",mediate:"hands",hotline:"phone"};
var OPS=["keys","people","flag","phone","fire","rocket"];

// 挂进来的别组页面：页名头一截(如 rf:node:x 的 rf) → {home,title,tabs,page,after,every}
var EXT={};
function ext(){var m=what.split(":");return m.length>1&&EXT[m[0]]||null}
function home(){var x=ext();return x?x.home(what):"hub"}

// on：外交开着；what：眼下哪一屏；back：来路；data：各屏上回取到的；pick：各屏上的挑选
// 底下四个页签(奏报、国势、朝局、施政)都由这里画：tab 眼下是哪个，saved 各页签停在哪一屏，BASE 各自的头一屏(见 affairs.js)。
// affairs.js 没载入、或没领着国时照老样子：只在施政页里、从别处点进来才画
var BASE={decrees:"st:govern",reports:"st:memo",realm:"st:realm",court:"st:court"},tab="decrees",saved={},moving=false,holder=null;
function full(){return!!window.AFFAIRS&&AFFAIRS.ready()}
function isRoot(w){var x=EXT[w.split(":")[0]];return!!(x&&x.root&&x.root(w))}
function owner(w){var x=EXT[w.split(":")[0]];return x&&x.owner?x.owner(w):null}
function jump(p){if(p===tab&&EC.page()===p)return;saved[tab]=null;tab=p;sig="";if(EC.page()!==p){moving=true;EC.goPage(p);moving=false}}
function mount(){
  var p=document.getElementById("p-"+tab),h=p.querySelector(".st-host");
  if(!h){h=el("div","st-host");p.insertBefore(h,p.firstChild)}
  if(root!==h){root=h;sig=""}
  var x=ext(),old=x&&x.old?x.old(what):null;
  p.classList.add("st-in");p.classList.toggle("st-old",!!old);
  for(var i=0;i<p.children.length;i++){var c=p.children[i];c.classList.toggle("st-show",!!old&&old.some(function(q){return c.id===q||!!c.querySelector("#"+q)}))}
}
function unmount(){for(var k in BASE){var p=document.getElementById("p-"+k),h=p.querySelector(".st-host");p.classList.remove("st-in","st-old");if(h)h.textContent=""}if(root&&root.className==="st-host")root=null}

var on=false,what="hub",back=[],data={},at={},asking=null,armed=null,pick={},sig="",noteId=null,root=null;

function css2(node,text){node.style.cssText=text;return node}
function sub(text,cls){return el("div","sub"+(cls?" "+cls:""),text)}
function signed(v){return(v>0?"+":v<0?"−":"")+EC.short(Math.abs(v))}
function tone(v){return v>0?"ps-gr":v<0?"ps-re":""}
function flag(row,size){return EC.flagEl(row&&row.flag,null,size||"s")}
function head(icon,text,right){var h=el("div","dq-h");if(icon)h.appendChild(sic(icon,20));h.appendChild(el("span",null,text));if(right)h.appendChild(el("span","sub",right));return h}
// 一行：图标(或国旗) + 名目 + 右边；go 为空就只是看的
function row(lead,name,under,right,go,cls){
  var b=go?button("ps-op "+(cls||""),go):el("div","ps-op "+(cls||"")),l=el("div","ps-l");if(lead){lead.style.flex="none";l.appendChild(lead)}
  var g=el("span","ps-grow",name);if(under)g.appendChild(el("span","sub",under));l.appendChild(g);
  // ps-l 的头一格会撑开：图标在前时不让它撑
  if(right)l.appendChild(typeof right==="string"?el("span","r",right):right);
  b.appendChild(l);return b;
}
function parts(list){var f=el("span","r ps-fx");list.forEach(function(p){if(p)f.appendChild(el("span",p[1],p[0]))});f.style.justifyContent="flex-end";return f}
function keyOf(w){return w}
function get(){return data[keyOf(what)]}

// 贴在窗口底下的一条：要发的令、办不成的缘由，不用划到底
function foot(box,node){var f=el("div","dq-foot");f.appendChild(node);box.appendChild(f)}

// ───── 取、发 ─────
function load(w,tries){
  if(asking===w&&!tries)return;asking=w;
  EC.api("POST","/api/diplomacy",{id:w}).then(function(r){
    if(r.status!==200){asking=null;return}
    if(!r.json.ready){if((tries||0)<25&&on&&what===w)setTimeout(function(){load(w,(tries||0)+1)},450);else asking=null;return}
    asking=null;at[w]=Date.now();
    var n=r.json.note;if(n){if(noteId!==null&&n.id!==noteId)EC.toast(n.text,!n.ok);noteId=n.id}else if(noteId===null)noteId=0;
    data[w]=r.json;if(on&&what===w)draw();
  },function(){asking=null});
}
function top0(){var p=root&&root.closest("[id^=p-]");if(p)p.scrollTop=0}
function go(w,keep){
  if(w===what&&keep)return;if(keep)back.push([tab,what]);else back=[];
  if(full()){var o=owner(w),b=back;if(o)jump(o);back=b}
  what=w;armed=null;sig="";load(w);draw();top0();
}
// 同一屏里换一样来看(挑将、点道)：来路、滚动都不动，新的没到先照旧的画
function turn(w){if(w===what)return;if(!data[w])data[w]=data[what];what=w;armed=null;load(w);draw()}
function goBack(){
  if(back.length){var q=back.pop(),b=back;if(full())jump(q[0]);back=b;what=q[1];armed=null;sig="";load(what);draw()}
  else if(what!==home()&&!(full()&&what===BASE[tab]))go(home());
  else if(full())go(BASE[tab]);
  else{on=false;EC.render()}
}
function send(id,target,choice,label){
  armed=null;var body={id:id};if(target!=null)body.target=String(target);if(choice!=null)body.choice=choice;
  EC.api("POST","/api/decree",body).then(function(r){
    if(r.status!==200){EC.toast(t("sent_fail"),true);return}
    if(id.indexOf("diplo:")===0)EC.toast(t("sent_ok",label));
    setTimeout(function(){if(on){asking=null;load(what)}},500);setTimeout(EC.poll,700);
  },function(){EC.toast(t("e_net"),true)});
}
// 先点一下亮起来，再点一下才发
function twice(key,fn){if(armed===key){armed=null;fn()}else{armed=key}draw()}

// ───── 布景、人 ─────
function stage(d,bg,half){var s=K.scene({line:d.line,modern:d.modernSet!=null?d.modernSet:d.modern},bg);if(half)s.className+=" dq-half";return s}
function speak(s,who,title,mood,text){
  s.appendChild(el("div","ps-sh"));var y=el("div","ps-say",text);y.appendChild(el("span","ps-who",[title,who].filter(Boolean).join(" ").replace(/([!-\u024f])\u200a+(?=[!-\u024f])/g,"$1 ")));if(mood)y.appendChild(el("span","ps-mood",mood));s.appendChild(y);
}

// ───── 列国 ─────
function pageHub(box,d){
  if(!d.nodes.length){box.appendChild(sub(t("dq_nobody"),"c"));return}
  var w=el("div","dq-web"),n=d.nodes.length,NS="http://www.w3.org/2000/svg",svg=document.createElementNS(NS,"svg");svg.setAttribute("viewBox","0 0 400 410");
  function shape(k,a){var e=document.createElementNS(NS,k);for(var q in a)e.setAttribute(q,a[q]);svg.appendChild(e)}
  [150,88].forEach(function(r){shape("circle",{cx:200,cy:200,r:r,fill:"none",stroke:"#3a3f33","stroke-width":2})});
  w.appendChild(svg);
  d.nodes.forEach(function(x,i){
    var a=-Math.PI/2+i*2*Math.PI/n,px=200+148*Math.cos(a),py=200+148*Math.sin(a),c=HEX[x.rel]||HEX.wary,o={x1:200,y1:200,x2:px,y2:py,stroke:c,"stroke-width":Math.max(3,Math.min(8,3+Math.abs(x.op)/22))};
    if(x.rel==="subject")o["stroke-dasharray"]="9 7";shape("line",o);
    if(MARK[x.mark]){var m=el("div","dq-mk");css2(m,"left:"+(200+62*Math.cos(a))/4+"%;top:"+(200+62*Math.sin(a))/4.1+"%;--c:"+c);m.appendChild(sic(MARK[x.mark],20));w.appendChild(m)}
    var b=button("dq-n",function(){go("realm:"+x.id,true)}),f=el("span","dq-f");f.appendChild(face(x.look,x.kin));css2(b,"left:"+px/4+"%;top:"+(py+8)/4.1+"%;--c:"+c);f.appendChild(flag(x));b.appendChild(f);
    var nm=el("span","dq-nm",x.name),ov=el("span",tone(x.op),signed(x.op));css2(ov,"font-size:13px;background:#161812;padding:0 3px");b.appendChild(nm);b.appendChild(ov);w.appendChild(b);
  });
  var me=el("div","dq-n me");css2(me,"left:50%;top:48.8%;--c:#E8BC55");me.appendChild(face(d.me.look,d.me.kin,true));w.appendChild(me);box.appendChild(w);
  var lg=el("div","dq-lg");["warm","wary","cold","subject"].forEach(function(k){var s=el("span"),i=el("i");i.style.background=HEX[k];s.appendChild(i);s.appendChild(document.createTextNode(t("dq_"+k)));lg.appendChild(s)});box.appendChild(lg);
  if(!d.urgent.length)box.appendChild(sub(t("dq_calm"),"c"));
  d.urgent.forEach(function(u){box.appendChild(row(sic(URGE[u.icon]||"list",24),u.text,u.sub,u.hot?t("dq_hot")+" ›":"›",function(){go(u.open,true)},u.hot?"hot":""))});
  if(d.rest.length){box.appendChild(head("globe",t("dq_rest"),String(d.rest.length)));d.rest.forEach(function(x){box.appendChild(realmRow(x))})}
}
function realmRow(x,under){return row(flag(x),x.name,under||x.ruler,parts([[signed(x.op),tone(x.op)]]),function(){go("realm:"+x.id,true)})}

function pagePacts(box,d){
  if(!d.rows.length)box.appendChild(sub(t("dq_nopact"),"c"));
  d.rows.forEach(function(x){
    var r=realmRow(x),m=el("div","ps-more");
    x.ties.forEach(function(y){var q=el("div","ps-l"),s=el("span","ps-grow",y.text);s.style.color=y.hex;q.appendChild(s);q.appendChild(el("span","sub",y.term));m.appendChild(q)});r.appendChild(m);box.appendChild(r);
  });
}

// ───── 来使 ─────
function pageCase(box,d){
  var c=d.item;if(!c){box.appendChild(sub(t("dq_nocase"),"c"));return}
  var g=el("div","ps-g");
  [["heat_flag","dq_prestige",c.prestige],["hands","dq_opinion",50+c.opinion/2],["military","dq_force",c.force]].forEach(function(q){var i=el("div");i.appendChild(sic(q[0],20));i.appendChild(el("span",null,t(q[1])));i.appendChild(K.bar(q[2],q[2]>=60?"#7DB86A":q[2]>=35?"#E8BC55":"#D0604C"));g.appendChild(i)});box.appendChild(g);
  var bg=c.bg==="hall"&&!d.modern?"throne":d.modern?"office":c.bg,s=stage(d,bg);K.figure(s,c.look,c.kin,"50%",150);speak(s,c.name,c.realm,c.mood,c.say);box.appendChild(s);
  c.opts.forEach(function(o){
    var right=[];
    if(o.id==="table")right.push([t("dq_totable"),"ps-go"]);
    if(o.cost)right.push([t("dq_spend",EC.short(o.cost)),"ps-go"]);
    o.gain.forEach(function(q){right.push([q.n+" "+signed(q.v),tone(q.v)])});
    if(o.odds!=null)right.push([t("dq_odds",o.odds),"ps-go"]);
    if(o.wrath)right.push([t("dq_wrath",o.wrath),"ps-re"]);
    var key="case:"+o.id,hot=armed===key;
    box.appendChild(row(sic(ANSWER[o.id]||"list",24),o.label,o.off||(hot?t("dq_again"):null),parts(right),function(){
      if(o.off){EC.toast(o.off,true);return}
      if(o.id==="table"){go("table:"+c.from+":case",true);return}
      twice(key,function(){send("dip:case",c.id,o.id,o.label)});
    },(hot?"on":"")+(o.off?" no":"")));
  });
  if(c.rounds>1){var q=row(sic("swords",22),t("dq_seek",c.realm),null,K.dots(c.rounds,c.round-1,true));box.appendChild(q)}
  box.appendChild(sub(t("dq_left",c.left)));
}

// ───── 一国 ─────
function weigh(box,n,v,max){
  var w=el("div","dq-wt"),k=el("div","dq-tk"),i=el("i"),p=Math.min(50,Math.abs(v)/max*50);i.style.cssText="width:"+p+"%;left:"+(v>=0?50:50-p)+"%;background:"+(v>=0?"#7DB86A":"#D0604C");
  w.appendChild(el("span",null,n)).title=n;k.appendChild(i);w.appendChild(k);w.appendChild(el("b",tone(v),signed(v)));box.appendChild(w);
}
function pageRealm(box,d){
  var s=stage({line:d.line,modern:d.court},d.court?"office":"throne",true);K.figure(s,d.look,d.kin,"24%",150);
  var c=el("div","dq-card");c.appendChild(el("b",null,d.ruler||d.name));
  if(d.age>=0)c.appendChild(el("div",null,t("dq_age",d.age)));
  [["dq_want",d.want],["dq_fear",d.fear],["dq_force",d.force]].forEach(function(q){if(q[1]){var l=el("div");l.appendChild(el("em",null,t(q[0])));l.appendChild(document.createTextNode(q[1]));c.appendChild(l)}});
  s.appendChild(c);box.appendChild(s);
  var o=el("div","ps-c"),h=el("div","ps-h",t("dq_opinion")+" ");h.appendChild(el("span",tone(d.op),signed(d.op)));o.appendChild(h);
  var max=d.parts.reduce(function(a,p){return Math.max(a,Math.abs(p.v))},20);d.parts.forEach(function(p){weigh(o,p.n,p.v,max)});if(!d.parts.length)o.appendChild(sub(t("dq_noparts")));
  if(d.ties.length){var m=el("div","ps-more"),f=el("div","ps-fx");d.ties.forEach(function(y){var q=el("span",null,y.text+(y.term?" · "+y.term:""));q.style.color=y.hex;f.appendChild(q)});m.appendChild(f);o.appendChild(m)}
  box.appendChild(o);
  var sel=pick[what]||null,chosen=null;
  d.groups.forEach(function(g){
    box.appendChild(head({amity:"hands",gain:"sentencing","break":"swords"}[g.id],t("dq_"+g.id)));
    var a=el("div","dq-ag"),items=g.items.slice();
    if(g.id==="break"){items.push({id:"spy",name:t("dq_spy"),spy:true})}
    items.forEach(function(x){
      if(sel===x.id)chosen=x;
      var b=button((x.off?"no":"")+(sel===x.id?" on":""),function(){if(x.spy){EC.spy(d.id);return}pick[what]=x.id;draw()});
      b.appendChild(sic(x.spy?"eye":DEAL[x.id]||"list",24));b.appendChild(el("span",null,x.name));if(x.sent)b.appendChild(el("u"));a.appendChild(b);
    });box.appendChild(a);
  });
  if(d.state){box.appendChild(head("embassy",t("dq_envoys")));var two=el("div","ps-2");[["treaty","edict"],["intel","eye"]].forEach(function(q){two.appendChild(row(sic(q[1],22),t("dq_"+q[0]),null,"›",function(){go(q[0]+":"+d.id,true)}))});box.appendChild(two)}
  if(!chosen)return;
  var label=chosen.name+(chosen.id==="opinion_up"?" · "+t("dq_spend",EC.short(d.greet)):"");
  if(chosen.off||chosen.sent){var q=el("div","dq-hint");q.appendChild(el("span",null,chosen.name+"："+(chosen.off||t("dq_sent"))));foot(box,q);return}
  var b=button("ps-btn w",function(){
    if(chosen.table){go("table:"+d.id+":"+chosen.id,true);return}
    b.disabled=true;pick[what]=null;send("diplo:"+chosen.id,d.id,null,chosen.name+" · "+d.name)});
  b.textContent=chosen.table?chosen.name+" · "+t("dq_totable"):t("dq_go",label)+" · "+(d.months?t("dq_months",d.months):t("dq_atonce"));foot(box,b);
}

// ───── 议价 ─────
function pageTable(box,d){
  var p=pick[what]||(pick[what]={terms:{},who:null,all:{}});
  if(p.who===null&&d.speakers.length)p.who=d.speakers.slice().sort(function(a,b){return b.bonus-a.bonus})[0].kin;
  var who=d.speakers.filter(function(x){return x.kin===p.who})[0],bonus=who?who.bonus:0,give=0,ask=0,gi=[],ai=[];
  d.terms.forEach(function(x){if(!p.terms[x.id])return;if(x.give){give+=x.value;gi.push(x)}else{ask+=x.value;ai.push(x)}});
  var left=give+Math.max(0,bonus)+Math.max(0,-d.need),right=ask+Math.max(0,d.need)+Math.max(0,-bonus),margin=give-ask-d.need+bonus;
  // 同 TerminalDiplomacyRules.DealOdds
  var odds=margin>=0?100:!who?0:Math.max(0,Math.min(d.near,(1+margin/Math.max(1,d.scale*d.slack))*d.near))*100;
  var tilt=Math.max(-16,Math.min(16,(right-left)/Math.max(1,left+right)*32)),yl=58-tilt,yr=58+tilt,s="";
  s+='<rect x="196" y="40" width="10" height="134" fill="#8a6a30"/><rect x="155" y="172" width="92" height="10" fill="#a5803a"/><rect x="171" y="164" width="60" height="8" fill="#6b5024"/><rect x="192" y="26" width="18" height="18" fill="#e8bc55"/><line x1="82" y1="'+yl+'" x2="320" y2="'+yr+'" stroke="#c79a45" stroke-width="8"/>';
  [[82,yl],[320,yr]].forEach(function(q){var x=q[0],y=q[1];s+='<line x1="'+x+'" y1="'+y+'" x2="'+(x-52)+'" y2="'+(y+64)+'" stroke="#7a6132" stroke-width="2"/><line x1="'+x+'" y1="'+y+'" x2="'+(x+52)+'" y2="'+(y+64)+'" stroke="#7a6132" stroke-width="2"/><rect x="'+(x-58)+'" y="'+(y+64)+'" width="116" height="9" fill="#a5803a"/><rect x="'+(x-44)+'" y="'+(y+73)+'" width="88" height="6" fill="#6b5024"/>'});
  var v=el("div","dq-sc");v.innerHTML='<svg viewBox="0 0 402 196" shape-rendering="crispEdges">'+s+"</svg>";
  function pan(x,y,list){var q=el("div","dq-pan");q.style.left=x/4.02+"%";q.style.top=(y+63)/1.96+"%";list.slice(0,5).forEach(function(z){q.appendChild(sic(z,22))});v.appendChild(q)}
  pan(82,yl,gi.map(function(x){return TERM[x.kind]||"list"}));pan(320,yr,(d.need>0?[d.kind==="silver"?"cash_coins":d.kind==="city"?"city":DEAL[d.deal]||"list"]:[]).concat(ai.map(function(x){return TERM[x.kind]||"list"})));
  css2(v.appendChild(el("span","ps-gr",t("dq_we")+" "+EC.short(give))),"left:12px");css2(v.appendChild(el("span",d.need>0?"ps-re":"ps-gr",d.need>0?t("dq_need",EC.short(d.need)):d.need<0?t("dq_eager",EC.short(-d.need)):t("dq_even"))),"right:12px");box.appendChild(v);
  function toggle(x){
    if(p.terms[x.id])delete p.terms[x.id];else{if(x.money)d.terms.forEach(function(y){if(y.money&&y.give===x.give)delete p.terms[y.id]});p.terms[x.id]=1}draw();
  }
  var two=el("div","dq-2");
  [[true,"cash_coins","dq_we"],[false,"eye","dq_they"]].forEach(function(q){
    var col=el("div"),list=d.terms.filter(function(x){return x.give===q[0]}),rank={money:0,truce:1,withdraw:1,hostage:1,access:1,war:2,title:3,vassal:4,city:5,corps:6};col.appendChild(head(q[1],t(q[2])));
    list.sort(function(a,b){return(p.terms[b.id]?1:0)-(p.terms[a.id]?1:0)||rank[a.kind]-rank[b.kind]||a.value-b.value});
    var most=6,open=p.all[q[2]],show=open?list:list.slice(0,most);
    show.forEach(function(x){col.appendChild(row(sic(TERM[x.kind]||"list",20),x.label,null,parts([[(x.give?"":"−")+EC.short(x.value),p.terms[x.id]?"ps-go":""]]),function(){toggle(x)},p.terms[x.id]?"on":""))});
    if(list.length>most)col.appendChild(row(null,open?t("dq_less"):t("dq_more",list.length-most),null,null,function(){p.all[q[2]]=!open;draw()}));
    two.appendChild(col);
  });box.appendChild(two);
  if(d.speakers.length){
    box.appendChild(head("envoy",t(d["case"]?"dq_whohere":"dq_who")));var a=el("div","dq-ag three");
    d.speakers.forEach(function(x){var b=button(x.kin===p.who?"on":"",function(){p.who=x.kin===p.who?"":x.kin;draw()});b.appendChild(face(x.look,x.kin));b.appendChild(el("span",null,x.name));b.appendChild(el("small","ps-go",t("dq_tongue",x.tongue)));b.appendChild(el("small","sub",x.note));a.appendChild(b)});box.appendChild(a);
  }
  var h=el("div","dq-hint ps-l"),l=el("span","ps-grow",d.human?t("dq_human"):who?t("dq_talk",who.name)+" ":"");if(who&&!d.human)l.appendChild(el("span",tone(bonus),signed(bonus)));h.appendChild(l);
  if(!d.human){h.appendChild(el("span",margin<0?"ps-re":"ps-gr",margin<0?t("dq_short",EC.short(-margin)):t("dq_spare",EC.short(margin))));h.appendChild(el("span","ps-go",t("dq_odds",Math.round(odds))))}
  if(margin<0){var f=button("act",function(){
      // 最省的一组：库银够一档就一档，不够再拿最大那档加小城
      var need=-margin+gi.filter(function(x){return x.money}).reduce(function(m,x){return m+x.value},0),money=d.terms.filter(function(x){return x.give&&x.money}).sort(function(m,n){return m.value-n.value}),enough=money.filter(function(x){return x.value>=need})[0];
      money.forEach(function(x){delete p.terms[x.id]});var top=enough||money[money.length-1];if(top){p.terms[top.id]=1;need-=top.value}
      d.terms.filter(function(x){return x.give&&x.kind==="city"&&!p.terms[x.id]}).sort(function(m,n){return m.value-n.value}).forEach(function(x){if(need>0){p.terms[x.id]=1;need-=x.value}});draw();
    });css2(f,"margin:0;min-height:30px;padding:2px 8px;font-size:13px;flex:none");f.textContent=t("dq_fill");h.appendChild(f)}
  box.appendChild(h);
  if(d.off){box.appendChild(el("div","dq-hint",d.off));return}
  var none=d.deal==="trade"&&!gi.length&&!ai.length,lost=!none&&!d.human&&odds<1,g=button("ps-btn w",function(){
    g.disabled=true;var ids=gi.concat(ai).map(function(x){return x.id});if(who)ids.push("e:"+who.kin);delete pick[what];
    if(d["case"]){send("dip:table",d["case"],ids.join(","),d.title);go("case")}else{send("diplo:"+d.deal,d.id,ids.join(","),d.title+" · "+d.name);goBack()}
  });
  g.disabled=none||lost;g.textContent=none?t("dq_empty"):lost?t("dq_odds",0):d["case"]?t("dq_settle")+" · "+t("dq_odds",Math.round(odds)):(who?t("dq_send",who.name):t("dq_sendplain"))+" · "+(d.months?t("dq_months",d.months):t("dq_atonce"));foot(box,g);
}

// ───── 近代 ─────
function strip(box,list,cur,fn){var s=el("div","dq-strip");list.forEach(function(x){var b=button(x.id===cur?"on":"",function(){fn(x)});b.appendChild(flag(x));b.appendChild(el("span",null,x.name));s.appendChild(b)});box.appendChild(s);var o=s.querySelector(".on");if(o)setTimeout(function(){s.scrollLeft=Math.max(0,o.offsetLeft-s.offsetLeft-60)},0)}
function steps(box,names,now,red){var s=el("div","dq-st"+(red?" red":""));names.forEach(function(n,i){s.appendChild(el("div",i===now?"on":i<now?"p":"",n))});box.appendChild(s)}
// 当场办的几样：点一下亮，再点一下发；办不成的点了说缘由
function deeds(box,list,target){
  var a=el("div","dq-ag");list.forEach(function(x){var key="deed:"+x.id,b=button((x.off?"no":"")+(armed===key?" on":""),function(){if(x.off){EC.toast(x.name+"："+x.off,true);return}twice(key,function(){send("dip:"+x.id,target,null,x.name)})});
    b.appendChild(sic(DEED[x.id]||"list",24));b.appendChild(el("span",null,armed===key?t("d_sure"):x.name));if(x.sub)b.appendChild(el("small","ps-go",x.sub));a.appendChild(b)});box.appendChild(a);
}
function pageTreaty(box,d){
  if(!d.id){box.appendChild(sub(t("dq_nostate"),"c"));return}
  strip(box,d.picks,d.id,function(x){go("treaty:"+x.id)});
  var s=stage(d,"office",true);K.figure(s,d.who.look,d.who.kin,"24%",150);speak(s,d.who.name,d.who.title,null,d.say);box.appendChild(s);
  box.appendChild(head("embassy",t("dq_envoys")));steps(box,d.levels,d.level);
  box.appendChild(head("edict",t("dq_treaty"),t("dq_line")));
  var p=pick[d.id]||(pick[d.id]={kind:0,price:0}),cur=null;
  d.treaties.forEach(function(x){
    if(x.kind===p.kind)cur=x;
    var will=x.will+(d.prices[p.price]&&x.kind===p.kind&&x.left==null?d.prices[p.price].will:0),ok=will>=d.agree,held=x.left!=null,b=button("ps-op"+(x.kind===p.kind?" on":"")+(x.off?" no":""),function(){p.kind=x.kind;p.price=0;armed=null;draw()});
    var l=el("div","ps-l");l.appendChild(css2(sic(TREATY[x.kind],22),"flex:none"));l.appendChild(css2(el("span",null,x.name),"flex:none;width:84px"));
    var k=el("div","dq-tk"),i=el("i");k.style.setProperty("--m",Math.max(0,Math.min(100,d.agree))+"%");k.style.setProperty("--mc","#f4f0e0");i.style.cssText="left:0;width:"+(held?100:Math.max(2,Math.min(100,will)))+"%;background:"+(held||ok?"#7DB86A":will>=d.agree/2?"#E8BC55":"#D0604C");k.appendChild(i);l.appendChild(k);
    l.appendChild(css2(el("span",held||ok?"ps-gr":will>=d.agree/2?"ps-go":"ps-re",held?(x.left>0?t("dq_years",x.left):t("dq_forever")):ok?t("dq_yes"):will>=d.agree/2?t("dq_gap",d.agree-will):t("dq_no")),"flex:none;width:66px;text-align:right;font-size:13.5px"));b.appendChild(l);box.appendChild(b);
  });
  if(cur){
    var extra=cur.left==null&&p.price?d.prices[p.price].will:0,c=el("div","ps-c"),f=el("div","ps-fx");cur.parts.forEach(function(q){var z=el("span",null,q.n+" ");z.appendChild(el("span",tone(q.v),signed(q.v)));f.appendChild(z)});
    c.appendChild(sub(cur.tip));c.appendChild(f);var tot=el("span","ps-go",(cur.will+extra)+" / "+d.agree);tot.style.marginLeft="auto";f.appendChild(tot);box.appendChild(c);
    if(cur.left!=null){var key="tear"+cur.kind,b=button("ps-btn w",function(){if(cur.fast){EC.toast(cur.fast,true);return}twice(key,function(){send("dip:tear",d.id,String(cur.kind),cur.name)})});b.textContent=armed===key?t("dq_again"):t("dq_tear",cur.name);if(cur.fast)b.className+=" k";box.appendChild(b)}
    else if(cur.off)box.appendChild(el("div","dq-hint",cur.off));
    else{
      var two=el("div","dq-2"),next=(p.price+1)%d.prices.length,n=d.prices[p.price],pb=button("ps-btn w k",function(){p.price=next;draw()});pb.textContent=p.price?t("dq_price")+" +"+n.will+" · "+EC.short(n.cost):t("dq_noprice");two.appendChild(pb);
      var sb=button("ps-btn w",function(){sb.disabled=true;send("dip:sign",d.id,cur.kind+":"+p.price,cur.name);p.price=0});sb.textContent=t("dq_sign",cur.name);sb.disabled=cur.will+extra<d.agree||n.cost>d.money;two.appendChild(sb);box.appendChild(two);
    }
  }
  box.appendChild(head("envoy",t("dq_deeds")));deeds(box,d.deeds,d.id);
}
function pageCrisis(box,d){
  var c=d.item;
  if(!c){
    box.appendChild(sub(t("dq_nocrisis"),"c"));
    if(d.targets&&d.targets.length){box.appendChild(head("fire",t("dq_begin")));d.targets.forEach(function(x){var key="begin"+x.id;box.appendChild(row(flag(x),x.name,armed===key?t("dq_again"):null,parts([[signed(x.op),tone(x.op)]]),function(){twice(key,function(){send("dip:challenge",x.id,null,x.name)})},armed===key?"on":""))})}
  }else{
    steps(box,c.stages,c.stage,true);
    var s=stage(d,"war");K.figure(s,c.me.look,c.me.kin,"27%",130);K.figure(s,c.other.look,c.other.kin,"73%",130);speak(s,c.other.ruler,c.other.name,c.mood,c.say);box.appendChild(s);
    var r=el("div","dq-row"),w=el("div","dq-pw"),p=c.power;r.appendChild(el("span","ps-gr",t("dq_ours")+" "+(p[0]+p[1])));["#7DB86A","#4f7a44","#D0604C","#8d3a30"].forEach(function(h,i){var b=el("i");b.style.width=p[i]+"%";b.style.background=h;w.appendChild(b)});r.appendChild(w);r.appendChild(el("span","ps-re",(p[2]+p[3])+" "+c.other.name));box.appendChild(r);
    var a=el("div","dq-row");[c.allies,c.foes].forEach(function(l,i){var f=el("div","dq-fl");if(i)f.style.marginLeft="auto";if(l.length){f.appendChild(el("span",null,t("dq_ally")));l.forEach(function(x){var g=flag(x);g.title=x.name;f.appendChild(g)})}a.appendChild(f)});box.appendChild(a);
    c.deeds.forEach(function(x){
      var key="k:"+x.id,right=x.id==="hold"?[[t("dq_yieldodds",c.odds),"ps-go"]]:x.id==="hotline"&&x.sub?[[t("dq_spend",EC.short(+x.sub)),"ps-go"]]:x.sub?[[x.sub,""]]:[];
      box.appendChild(row(sic(DEED[x.id],24),x.name,x.off||(armed===key?t("dq_again"):null),parts(right),function(){if(x.off){EC.toast(x.off,true);return}twice(key,function(){send("dip:"+x.id,c.other.id,null,x.name)})},(armed===key?"on":"")+(x.off?" no":"")));
    });
    box.appendChild(sub((c.turn?"":t("dq_waitthem")+" · ")+t("dq_monthsleft",c.left)));
  }
  if(d.others.length){box.appendChild(head("globe",t("dq_othercrisis")));d.others.forEach(function(x){box.appendChild(row(sic("fire",22),x.name,x.sub,x.right))})}
}
var VOTE={"1":"#7DB86A","0":"#E8BC55","-1":"#D0604C"};
function pageLeague(box,d){
  if(!d.league){box.appendChild(sub(t("dq_noleague"),"c"));return}
  var c=d.item;
  if(d.motions.length>1){var st=el("div","dq-strip");d.motions.forEach(function(m){var b=button(c&&m.id===c.id?"on":"",function(){go("league:"+m.id)});b.textContent=m.name;st.appendChild(b)});box.appendChild(st)}
  if(c){var h=el("div","ps-c");h.appendChild(head("edict",c.name,t("dq_by",c.by)));h.firstChild.style.margin="0 0 4px";h.appendChild(sub(c.tip));box.appendChild(h)}
  // 席位图：三圈半圆，赞成在左
  var v=el("div","dq-seats"),n=d.seats.length,rings=n>30?4:n>12?3:n>5?2:1,radii=[78,58,40,23].slice(0,rings),sum=radii.reduce(function(a,b){return a+b},0),spots=[];
  radii.forEach(function(r,k){var m=k===rings-1?n-spots.length:Math.round(n*r/sum);for(var i=0;i<m;i++)spots.push([m>1?i/(m-1):.5,r])});spots.sort(function(a,b){return a[0]-b[0]});
  d.seats.forEach(function(x,i){var a=Math.PI*(1-spots[i][0]*.94-.03),r=spots[i][1],q=el("i",(x.perm?"p":"")+(x.me?" m":""));q.style.left=50+r*Math.cos(a)*.46+"%";q.style.top=90-r*Math.sin(a)+"%";q.style.background=c?VOTE[x.vote]:"#8d9690";v.appendChild(q)});
  var mid=el("span",null,c?String(c.yes):String(n));if(c)mid.appendChild(el("small",null," / "+n));v.appendChild(mid);box.appendChild(v);
  if(c){
    var r=el("div","dq-row"),k=el("div","dq-tk"),all=Math.max(1,c.yes+c.no),i1=el("i"),i2=el("i");r.appendChild(el("span","ps-gr",t("dq_for")+" "+c.yes));k.style.height="12px";k.style.setProperty("--m",c.line+"%");k.style.setProperty("--mc","#f4f0e0");i1.style.cssText="left:0;width:"+c.yes/all*100+"%;background:#7DB86A";i2.style.cssText="right:0;width:"+c.no/all*100+"%;background:#D0604C";k.appendChild(i1);k.appendChild(i2);r.appendChild(k);r.appendChild(el("span","ps-re",t("dq_against")+" "+c.no));box.appendChild(r);
  }
  if(d.perms.length){box.appendChild(head("seal",t("dq_perm"),c&&c.veto?t("dq_vetoed",c.veto):c&&c.canVeto?t("dq_veto"):null));var a=el("div","dq-ag");d.perms.forEach(function(x){var b=button(x.me?"on":"",function(){});b.appendChild(flag(x));b.appendChild(el("span",null,x.name));if(c)b.appendChild(el("small",x.vote>0?"ps-gr":x.vote<0?"ps-re":"ps-go",t(x.vote>0?"dq_voteyes":x.vote<0?"dq_voteno":"dq_voteidle")));a.appendChild(b)});box.appendChild(a)}
  if(!c)box.appendChild(sub(t("dq_nomotion"),"c"));
  else if(d.member){
    box.appendChild(head("hands",t("dq_lobby"),t("dq_idle",c.idle)));
    [[1,"dq_lobbyyes"],[-1,"dq_lobbyno"]].forEach(function(q){var key="lobby"+q[0];box.appendChild(row(sic("cash_coins",22),t(q[1]),armed===key?t("dq_again"):null,parts([[t("dq_spend",EC.short(c.cost)),"ps-go"]]),function(){if(c.poor){EC.toast(t("ps_poor"),true);return}twice(key,function(){send("dip:canvass",c.id,String(q[0]),t(q[1]))})},(armed===key?"on":"")+(c.poor?" no":"")))});
    var three=el("div","dq-3");[[1,"dq_voteyes","g"],[0,"dq_voteidle","k"],[-1,"dq_voteno",""]].forEach(function(q){var b=button("ps-btn "+q[2],function(){send("dip:vote",c.id,String(q[0]),t(q[1]))});b.textContent=t(q[1]);if(c.mine===q[0]){b.style.outline="2px solid #ffefc4";b.style.outlineOffset="-5px"}three.appendChild(b)});three.style.marginTop="8px";box.appendChild(three);
  }else box.appendChild(sub(t("dq_notmember"),"c"));
  var two=el("div","dq-2");[["motion","dq_move"],["past","dq_past"]].forEach(function(q){var b=button("ps-btn w k",function(){go(q[0],true)});b.textContent=t(q[1]);b.disabled=q[0]==="motion"&&!d.member;two.appendChild(b)});box.appendChild(two);
}
function pagePast(box,d){if(!d.past||!d.past.length)box.appendChild(sub(t("dq_nopast"),"c"));(d.past||[]).forEach(function(x){box.appendChild(row(sic("edict",22),x.name,x.sub,parts([[x.right,x.ok?"ps-gr":"ps-re"]])))})}
function pageMotion(box,d){
  if(!d.id){box.appendChild(sub(t("dq_nostate"),"c"));return}
  box.appendChild(head("globe",t("dq_about")));strip(box,d.picks,d.id,function(x){what="motion:"+x.id;armed=null;sig="";load(what);draw()});
  d.kinds.forEach(function(x){var key="move"+x.kind,ok=x.odds>=d.line;box.appendChild(row(sic("edict",22),x.name,x.off||(armed===key?t("dq_again"):x.tip),x.off?null:parts([[t("dq_forecast",x.odds),ok?"ps-gr":"ps-go"]]),function(){if(x.off){EC.toast(x.off,true);return}twice(key,function(){send("dip:move",d.id,String(x.kind),x.name)})},(armed===key?"on":"")+(x.off?" no":"")))});
}
function pageIntel(box,d){
  var s=stage(d,"alley",true);K.figure(s,d.who.look,d.who.kin,"24%",150);speak(s,d.who.name,d.who.title,null,d.say);box.appendChild(s);
  box.appendChild(head("eye",t("dq_stations"),t("dq_depth")));
  d.stations.forEach(function(x){var b=button("ps-op"+(x.on?" on":""),function(){go("intel:"+x.id)}),l=el("div","ps-l");l.appendChild(css2(flag(x),"flex:none;width:32px"));l.appendChild(css2(el("span",null,x.name),"flex:none;width:80px;overflow:hidden;white-space:nowrap;text-overflow:ellipsis"));l.appendChild(K.bar(x.depth,"#8FB8BC"));l.appendChild(css2(el("span",x.busy?"":"ps-go",x.busy||t("dq_ready")),"flex:none;font-size:13.5px"));b.appendChild(l);box.appendChild(b)});
  if(d.ops){
    var p=pick["op"+d.id]||0,cur=null;box.appendChild(head("lock",t("dq_ops",d.name),t("dq_winblow")));var a=el("div","dq-ag three");
    d.ops.forEach(function(x){if(x.kind===p)cur=x;var b=button((x.off?"no":"")+(x.kind===p?" on":""),function(){pick["op"+d.id]=x.kind;armed=null;draw()});b.appendChild(sic(OPS[x.kind]||"eye",24));b.appendChild(el("span",null,x.name));var m=el("small");m.appendChild(el("span","ps-gr",x.win+"% "));m.appendChild(el("span","ps-re",x.blow+"%"));b.appendChild(m);a.appendChild(b)});box.appendChild(a);
    if(cur){box.appendChild(el("div","dq-hint",cur.off||cur.tip));var two=el("div","dq-2"),c=button("ps-btn w k",function(){twice("leave",function(){send("dip:leave",d.id,null,t("dq_close"))})});c.textContent=armed==="leave"?t("dq_again"):t("dq_close");two.appendChild(c);
      var g=button("ps-btn w",function(){twice("run",function(){send("dip:run",d.id,String(cur.kind),cur.name)})});g.disabled=!!cur.off;g.textContent=armed==="run"?t("dq_again"):t("dq_run",cur.name,EC.short(cur.cost));two.appendChild(g);box.appendChild(two)}
  }
  box.appendChild(row(sic("shield",22),t("dq_home"),null,parts([[d.spies.length?t("dq_caught",d.spies.join(" ")):t("dq_clean"),d.spies.length?"ps-re":""]])));
  if(d.sites.length){box.appendChild(head("embassy",t("dq_open"),t("dq_spend",EC.short(d.open))));d.sites.forEach(function(x){var key="site"+x.id;box.appendChild(row(flag(x),x.name,x.off||(armed===key?t("dq_again"):null),x.off?null:"+",function(){if(x.off){EC.toast(x.off,true);return}twice(key,function(){send("dip:station",x.id,null,x.name);what="intel:"+x.id})},(armed===key?"on":"")+(x.off?" no":"")))})}
}

// ───── 一屏 ─────
var PAGES={hub:pageHub,"case":pageCase,pacts:pagePacts,realm:pageRealm,table:pageTable,treaty:pageTreaty,crisis:pageCrisis,league:pageLeague,past:pagePast,motion:pageMotion,intel:pageIntel};
var modern=false,counts={};
var TABS="case hub pacts treaty crisis league intel".split(" ");
function title(d,kind){
  if(kind==="realm"&&d)return[d.name,t("dq_cities",d.cities),d];
  if(kind==="table"&&d)return[t("dq_bargain",d.name),d.title,d];
  if(kind==="case"&&d&&d.item)return[t("dq_case"),d.item.title,d.item];
  if(kind==="treaty"&&d&&d.id)return[d.name,t("dq_opinion")+" "+signed(d.op),d];
  if(kind==="crisis"&&d&&d.item)return[d.item.name,t("dq_monthsleft",d.item.left),null];
  if(kind==="league"&&d&&d.item)return[t("dq_league"),t("dq_monthsleft",d.item.left),null];
  if(kind==="motion"||kind==="past")return[t(kind==="past"?"dq_past":"dq_move"),"",null];
  return[t(kind==="hub"?"dq_title":"dq_"+kind),"",null];
}
function draw(){
  if(full())mount();if(!root)return;
  var d=what==="past"?data.league:get(),kind=what.split(":")[0],lang=EC.lang(),x=ext();
  if(d&&d.ready&&!x){modern=d.modern;counts={"case":d.cases,crisis:d.crises}}
  var now=JSON.stringify([what,d&&Object.assign({},d,{note:0}),armed,pick[what],d&&d.id&&pick[d.id],d&&d.id&&pick["op"+d.id],lang,x&&x.sig?x.sig(what):0]);
  if(now===sig&&root.firstChild)return;sig=now;
  var box=el("div","dq"),tt=x?x.title(what,d):title(d,kind),h=el("div","ps-hd"),b=button("dq-b",goBack),at0=full()&&!back.length&&x&&x.root&&x.root(what);b.textContent="‹";if(!at0)h.appendChild(b);
  if(tt[2]&&tt[2].flag)h.appendChild(flag(tt[2]));else if(!at0||tt[3])h.appendChild(sic(tt[3]||"envoy",24));h.appendChild(el("span",null,tt[0]));h.appendChild(el("span","sub",tt[1]));box.appendChild(h);
  // 一组页签：[页名, 叫法, 角标]
  var tabs=x?x.tabs(what,d):TABS.indexOf(kind)<0?null:(modern?["hub","treaty","crisis","league","intel"]:["case","hub","pacts"]).concat(modern&&(counts["case"]||kind==="case")?["case"]:[]).map(function(k){return[k,t("dq_"+k),counts[k],k===kind]});
  if(tabs){
    var seg=el("div","ps-seg dq-seg");tabs.forEach(function(q){
      var s=button("act"+(q[3]?" on":""),function(){go(q[0])});s.textContent=q[1];if(q[2])s.appendChild(el("i",null,String(q[2])));seg.appendChild(s)});box.appendChild(seg);
  }
  if(!d)box.appendChild(sub(t("dq_loading"),"c"));
  else if(d.gone)box.appendChild(sub(t("dq_gone"),"c"));
  else if(x)x.page(box,d,what);
  else PAGES[kind](box,d);
  // 原地换：留着滚到哪儿，横条也留着
  var p=root.closest("[id^=p-]"),y=p?p.scrollTop:0;root.textContent="";root.appendChild(box);if(p)p.scrollTop=y;if(x&&x.after)x.after(box,what);
}
window.DIPLO={
  // 施政页每秒重画时先问这里：外交开着就由这里画
  on:function(box){
    if(full()){var e=ext();return tab==="decrees"&&!(e&&e.old&&e.old(what))}
    if(!on)return false;
    if(root!==box.firstChild||!root){box.textContent="";root=el("div");box.appendChild(root);sig=""}
    var w=what==="past"?"league":what;var x=ext();if(Date.now()-(at[w]||0)>(x&&x.every?x.every(what):3000))load(w);
    draw();return true;
  },
  // 从别处进来(地图上的国卡、奏报)；不给哪一屏就是有来使先看来使、没有看列国
  open:function(w,count){
    if(full()){on=true;w=w||(count?"case":"hub");var q=EC.page(),o=owner(w)||"decrees";if(BASE[q]&&!isRoot(w))go(w,true);else{jump(o);back=w===BASE[o]||isRoot(w)?[]:[[o,BASE[o]]];what=w;armed=null;sig="";load(w);draw();top0()}return}
    on=true;back=[];what=w||(count?"case":"hub");armed=null;sig="";load(what)},
  close:function(){on=false},
  // 换到底下哪个页签：停在上回那一屏
  visit:function(p){
    if(moving||!BASE[p]||!full())return;
    if(p!==tab||!on){saved[tab]=on?{w:what,b:back}:null;tab=p;var s=saved[p];what=s?s.w:BASE[p];back=s?s.b:[];armed=null;sig=""}
    on=true;load(what);draw();
  },
  // 手机每回刷新都走这里：到时候就再取一回，有变化才重画
  tick:function(){
    if(!full()){if(root&&root.className==="st-host"){unmount();on=false}return}
    var who=AFFAIRS.holder();if(holder!==who){holder=who;data={};at={};pick={};saved={};back=[];what=BASE[tab];sig="";on=false}
    var p=EC.page();if(!BASE[p])return;if(p!==tab||!on){this.visit(p);return}
    var x=ext();if(Date.now()-(at[what]||0)>(x&&x.every?x.every(what):3000))load(what);draw();
  },
  extend:function(prefix,pages){EXT[prefix]=pages},
  // 借给别组页面的部件与动作
  kit:{css2:css2,sub:sub,signed:signed,tone:tone,flag:flag,head:head,row:row,parts:parts,foot:foot,stage:stage,speak:speak,go:go,turn:turn,send:send,twice:twice,draw:draw,
    armed:function(k){return armed===k},pick:function(){return pick[what]||(pick[what]={})}},
  reset:function(){on=false;data={};at={};pick={};noteId=null;what="hub";back=[];saved={};holder=null;tab="decrees"}
};
})();
