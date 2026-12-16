// 身份玩法的几页(见 Scripts/Terminal/TerminalHost.Life)：择身、眼前、人物、前程、功过。参考稿 Tasks/ui-mockups/persona-scenes.png。
// index.html 的脚本在闭包里，它露出一个 window.EC(画字画图标、立绘、发命令这几样)；这边露出 window.PERSONA 给它调
(function(){
"use strict";
var EC=window.EC,el=EC.el,t=EC.t,sic=EC.sic,$=function(id){return document.getElementById(id)};
(function(){var A={
cz:{tab_life:"身份",ps_now:"眼前",ps_people:"人物",ps_path:"前程",ps_map:"舆图",ps_duty:"本职",ps_pick:"择一身份",ps_onmap:"看图选国",ps_hot:"眼下处境最险的几位",ps_kindred:"同族里还能接着做的",ps_enter:"以{0}入局",ps_none:"眼下没有这样的人",
 ps_taken:"已有人领",ps_age:"{0} 岁",ps_year:"第 {0} 年",ps_ap:"行动 {0}/{1}",ps_again:"再点一下就定",ps_odds:"成算 {0}%",ps_win:"成",ps_lose:"败",ps_wait:"{0} 个月后见分晓",ps_go:"知道了",ps_quiet:"眼下无事。去人物页走动走动，或在前程页攒家底。",
 ps_left:"还有 {0} 个月要定",ps_young:"年纪还小，先长大",ps_log:"近来的事",ps_want:"所求",ps_fear:"所怕",ps_bond:"交情",ps_mem:"记得的事",ps_nomem:"还没有什么可记的",ps_talk:"谈心",ps_gift:"送礼",ps_ally:"结盟",ps_allied:"已结盟",ps_scheme:"设局",ps_need:"交情要到 {0}",
 ps_noap:"本季行动用完了",ps_poor:"钱不够",ps_back:"回去",ps_house:"家底",ps_next:"下一步",ps_do:"去办",ps_family:"家业",ps_heir:"身后由 {0} 接着走，家财留 {1}%",ps_noheir:"还没有能接手的子嗣",ps_mkheir:"立为继承人",ps_isheir:"继承人",ps_throne:"储君",ps_give:"交割 {0}",
 ps_teach:"教养 {0}",ps_hand:"就此传家",ps_hand2:"再点一下，转去做{0}",ps_given:"已给 {0}",ps_leave:"离席",ps_leave2:"再点一下离席",ps_elegy:"一生功过",ps_lived:"享年 {0}",ps_walks:"走过的身份",ps_deeds:"定过的事",ps_renown:"名望",ps_fame:"人望",ps_left_money:"留下 {0}",ps_go_heir:"接着做{0}",ps_go_pick:"另择一人",
 ps_wen:"文",ps_wu:"武",ps_mou:"谋",ps_de:"德",ps_done:"走到头了",s_emperor:"御极天下",s_king:"一国之主",s_lord:"封土与主君",s_consort:"宫闱与子嗣",s_prince:"谁承大统",s_gentry:"门第百年",s_official:"三年一任",s_mayor:"一城生民",s_general:"兵权与猜忌",
 n_emperor:"皇帝",n_king:"国王",n_lord:"领主",n_consort:"后宫",n_prince:"皇子",n_gentry:"世家",n_official:"官员",n_mayor:"城主",n_general:"边将"},
ch:{tab_life:"身份",ps_now:"眼前",ps_people:"人物",ps_path:"前程",ps_map:"輿圖",ps_duty:"本職",ps_pick:"擇一身份",ps_onmap:"看圖選國",ps_hot:"眼下處境最險的幾位",ps_kindred:"同族裡還能接著做的",ps_enter:"以{0}入局",ps_none:"眼下沒有這樣的人",
 ps_taken:"已有人領",ps_age:"{0} 歲",ps_year:"第 {0} 年",ps_ap:"行動 {0}/{1}",ps_again:"再點一下就定",ps_odds:"成算 {0}%",ps_win:"成",ps_lose:"敗",ps_wait:"{0} 個月後見分曉",ps_go:"知道了",ps_quiet:"眼下無事。去人物頁走動走動，或在前程頁攢家底。",
 ps_left:"還有 {0} 個月要定",ps_young:"年紀還小，先長大",ps_log:"近來的事",ps_want:"所求",ps_fear:"所怕",ps_bond:"交情",ps_mem:"記得的事",ps_nomem:"還沒有什麼可記的",ps_talk:"談心",ps_gift:"送禮",ps_ally:"結盟",ps_allied:"已結盟",ps_scheme:"設局",ps_need:"交情要到 {0}",
 ps_noap:"本季行動用完了",ps_poor:"錢不夠",ps_back:"回去",ps_house:"家底",ps_next:"下一步",ps_do:"去辦",ps_family:"家業",ps_heir:"身後由 {0} 接著走，家財留 {1}%",ps_noheir:"還沒有能接手的子嗣",ps_mkheir:"立為繼承人",ps_isheir:"繼承人",ps_throne:"儲君",ps_give:"交割 {0}",
 ps_teach:"教養 {0}",ps_hand:"就此傳家",ps_hand2:"再點一下，轉去做{0}",ps_given:"已給 {0}",ps_leave:"離席",ps_leave2:"再點一下離席",ps_elegy:"一生功過",ps_lived:"享年 {0}",ps_walks:"走過的身份",ps_deeds:"定過的事",ps_renown:"名望",ps_fame:"人望",ps_left_money:"留下 {0}",ps_go_heir:"接著做{0}",ps_go_pick:"另擇一人",
 ps_wen:"文",ps_wu:"武",ps_mou:"謀",ps_de:"德",ps_done:"走到頭了",s_emperor:"御極天下",s_king:"一國之主",s_lord:"封土與主君",s_consort:"宮闈與子嗣",s_prince:"誰承大統",s_gentry:"門第百年",s_official:"三年一任",s_mayor:"一城生民",s_general:"兵權與猜忌",
 n_emperor:"皇帝",n_king:"國王",n_lord:"領主",n_consort:"後宮",n_prince:"皇子",n_gentry:"世家",n_official:"官員",n_mayor:"城主",n_general:"邊將"},
en:{tab_life:"Life",ps_now:"Now",ps_people:"People",ps_path:"Path",ps_map:"Map",ps_duty:"Duty",ps_pick:"Choose a Life",ps_onmap:"Pick on map",ps_hot:"Those in the tightest spots",ps_kindred:"Kin who could carry on",ps_enter:"Play as {0}",ps_none:"No one like this right now",
 ps_taken:"Taken",ps_age:"age {0}",ps_year:"Year {0}",ps_ap:"Actions {0}/{1}",ps_again:"Tap again to decide",ps_odds:"{0}% odds",ps_win:"Win",ps_lose:"Lose",ps_wait:"News in {0} months",ps_go:"Go on",ps_quiet:"All is quiet. Call on people, or build up the house.",
 ps_left:"{0} months to decide",ps_young:"Still too young",ps_log:"Lately",ps_want:"Wants",ps_fear:"Fears",ps_bond:"Bond",ps_mem:"Remembers",ps_nomem:"Nothing to remember yet",ps_talk:"Talk",ps_gift:"Gift",ps_ally:"Ally",ps_allied:"Allied",ps_scheme:"Scheme",ps_need:"Bond must reach {0}",
 ps_noap:"No actions left this season",ps_poor:"Not enough money",ps_back:"Back",ps_house:"Means",ps_next:"Next",ps_do:"Do it",ps_family:"House",ps_heir:"{0} carries on afterwards, keeping {1}% of the wealth",ps_noheir:"No child can carry on yet",ps_mkheir:"Name successor",ps_isheir:"Successor",ps_throne:"Heir",ps_give:"Give {0}",
 ps_teach:"Teach {0}",ps_hand:"Hand over now",ps_hand2:"Tap again to become {0}",ps_given:"Given {0}",ps_leave:"Leave",ps_leave2:"Tap again to leave",ps_elegy:"A Life in Full",ps_lived:"Aged {0}",ps_walks:"Lives led",ps_deeds:"Decisions",ps_renown:"Renown",ps_fame:"Standing",ps_left_money:"Left {0}",ps_go_heir:"Continue as {0}",ps_go_pick:"Choose another",
 ps_wen:"Let",ps_wu:"Arm",ps_mou:"Gui",ps_de:"Vir",ps_done:"Reached the end",s_emperor:"Rule all",s_king:"Rule a realm",s_lord:"Land and liege",s_consort:"Palace and sons",s_prince:"Who inherits",s_gentry:"An old house",s_official:"Term by term",s_mayor:"A city’s folk",s_general:"Sword and doubt",
 n_emperor:"Emperor",n_king:"King",n_lord:"Lord",n_consort:"Consort",n_prince:"Prince",n_gentry:"Scion",n_official:"Official",n_mayor:"Governor",n_general:"General"}
};for(var l in A)for(var k in A[l])EC.T[l][k]=A[l][k]})();

var ICON={favor:"crown",sons:"people",kids:"people",child:"people",envy:"eye",mandate:"imperial_seal",vigor:"shield",stab:"houses",treasury:"ingots",money:"cash_coins",coffer:"ingots",allies:"party_affairs",fame:"heat_flag",repute:"heat_flag",
  pedigree:"gentry",heat:"fire",loyalty:"military",suspicion:"eye",clout:"gentry",retinue:"swords",estate:"farmland",renown:"title",feel:"hands",merit:"title",org:"military",foe:"broken_chain",amends:"hands",patron:"staff",protege:"staff",
  guest_renown:"title",graft:"cash_coins",wen:"book",wu:"sword",mou:"eye",de:"edification",ap:"token",cities:"city",age:"calendar"};
// 越高越糟的几样：颜色反过来
var BAD={envy:1,suspicion:1,heat:1,clout:1,graft:1,foe:1};
var COUNT={treasury:1,coffer:1,sons:1,kids:1,money:1,retinue:1,estate:1,cities:1,renown:1};
var ROLE_ICON={emperor:"imperial_seal",king:"crown",lord:"flag",consort:"phoenix",prince:"crown",gentry:"gentry",official:"seal",mayor:"city",general:"military",idle:"houses"};
var STATS=["wen","wu","mou","de"];
var tab="now",who=null,armed=null,sig="",pathAt=0,kidAt=null,S=null;

var css=document.createElement("style");css.textContent=
"#ps-nav{display:none}body.ps #ps-nav{position:fixed;left:0;right:0;bottom:0;z-index:5;display:flex;gap:4px;background:#2f332a;border-top:2px solid #121310;box-shadow:inset 0 2px 0 #4d5243;padding:6px 6px calc(4px + env(safe-area-inset-bottom))}"+
"#ps-nav button{flex:1;margin:0;min-height:52px;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:1px;font-size:13px;border:2px solid transparent;background:none;box-shadow:none;color:var(--soft);position:relative;clip-path:none;padding:2px 0}"+
"#ps-nav button.on{background-color:var(--n);border-color:#0f0d0a;box-shadow:inset 0 0 0 2px #b99a58;color:#FFEFC4}"+
"#ps-nav i,.ps-seg i{position:absolute;right:6px;top:2px;background:#96281e;color:#ffe9b8;font-style:normal;font-size:11px;padding:0 5px;border:2px solid #120c08}"+
"body.ps:not(.psduty) #pr-tabs{display:none}body.ps #pr-map-go,body.ps .ps-hide{display:none!important}"+
"body.psduty #s-prince:not([hidden]){display:flex;flex-direction:column}body.psduty #pr-top{order:-2}body.psduty #s-prince #pr-tabs{position:static;order:-1;display:flex;border:2px solid #121310;margin-bottom:8px;padding:4px}body.psduty #pr-tabs button{min-height:44px}"+
"body.ps:not(.psduty) #pr-body{display:block;max-width:560px}body.ps #s-prince #pr-top{flex:none}"+
".ps-g{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:5px;margin-bottom:8px}.ps-g>div{background:#2f332a;border:2px solid #121310;box-shadow:inset 0 0 0 1px #454a3c;padding:5px 7px;font-size:13px;display:flex;align-items:center;gap:5px;min-width:0}.ps-g span{white-space:nowrap}.ps-g b{margin-left:auto;font-weight:normal;color:#FFEFC4}"+
".ps-bar{flex:1;min-width:14px;height:7px;background:#12130f;border:1px solid #0a0a08}.ps-bar i{display:block;height:100%}"+
".ps-sc{position:relative;height:min(92vw,400px);border:2px solid #0f0d0a;outline:2px solid #7a6132;outline-offset:-4px;overflow:hidden;margin-bottom:8px;background:#1b1e18}.ps-sc canvas{position:absolute;left:0;top:0;width:100%;height:100%;image-rendering:pixelated;object-fit:cover;object-position:top}"+
".ps-fig{position:absolute;bottom:17%;filter:drop-shadow(0 4px 0 rgba(0,0,0,.4))}.ps-fig img,.ps-id .ps-p img,.ps-face img{display:block;background:none!important;border:0!important;box-shadow:none!important;outline:0!important}.ps-bust{bottom:36%;background:#171a15;border:3px solid #0f0d0a;outline:2px solid #b08a3e;outline-offset:-4px;padding:4px;filter:none}.ps-sh{position:absolute;left:0;right:0;bottom:0;height:40%;background:linear-gradient(rgba(0,0,0,0),rgba(15,17,13,.85))}"+
".ps-say{position:absolute;left:8px;right:8px;bottom:8px;background:rgba(27,30,24,.95);border:2px solid #0f0d0a;outline:1px solid #7a6132;outline-offset:-4px;padding:10px 12px 9px;font-size:15.5px;line-height:1.5}"+
".ps-who{position:absolute;top:-25px;left:8px;background:#7d2a22;color:#ffefc4;border:2px solid #0f0d0a;padding:0 9px;font-size:14px;line-height:22px;max-width:62%;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.ps-mood{position:absolute;top:-25px;right:8px;background:#1b1e18;border:2px solid #0f0d0a;padding:0 8px;font-size:13px;line-height:22px;color:var(--soft)}"+
"#app .ps-op,.ps-op{display:block;width:100%;text-align:left;margin:0 0 6px;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;padding:9px 11px;color:var(--ink);font-size:15px;clip-path:none;min-height:46px}.ps-op.on{background:#2c2418;box-shadow:inset 0 0 0 1px #b08a3e}.ps-op.no{opacity:.6}"+
".ps-l{display:flex;align-items:center;gap:8px}.ps-l>span:first-child,.ps-grow{flex:1;min-width:0}.ps-fx{display:flex;flex-wrap:wrap;gap:3px 9px;font-size:13px;align-items:center}.ps-fx>span{display:inline-flex;align-items:center;gap:3px;white-space:nowrap}.ps-end{justify-content:flex-end;flex:none;max-width:48%}"+
".ps-more{margin-top:7px;padding-top:7px;border-top:1px solid #3a3e33;display:grid;gap:5px}.ps-more .ps-fx>em{font-style:normal;color:var(--mute);min-width:26px}.ps-gr{color:#7DB86A}.ps-re{color:#D0604C}.ps-go{color:#E8BC55}"+
".ps-dots{display:flex;gap:3px;margin-left:auto}.ps-dots i{width:11px;height:11px;border:2px solid #120c08;background:#12130f}.ps-dots i.d{background:#b08a3e}.ps-dots i.x{background:#c8452f}"+
".ps-c{background:#2f332a;border:2px solid #121310;box-shadow:inset 0 0 0 1px #454a3c;padding:9px 11px;margin-bottom:8px}.ps-h{color:var(--gold);font-size:15px;display:flex;align-items:center;gap:6px;margin-bottom:5px}.ps-log{font-size:13.5px;line-height:1.5;padding:4px 0;border-top:1px solid #3a3e33;color:var(--soft)}"+
".ps-face{flex:none;width:48px;height:48px;overflow:hidden;background:#171a15;border:2px solid #0f0d0a;box-shadow:0 0 0 1px #7a6132;display:flex;align-items:flex-start;justify-content:center}.ps-face.b{width:64px;height:64px}"+
".ps-btn{background:#7d2a22!important;border:2px solid #0f0d0a!important;box-shadow:inset 0 0 0 1px #b08a3e!important;color:#ffefc4!important;font-size:16px;min-height:44px;margin:0;clip-path:none;padding:6px 12px}.ps-btn.w{display:block;width:100%}.ps-btn:disabled{opacity:.5}"+
".ps-2{display:grid;grid-template-columns:1fr 1fr;gap:6px}.ps-2 .ps-op{margin:0}.ps-mem{display:flex;gap:8px;font-size:14px;padding:6px 0;border-top:1px solid #3a3e33}.ps-mem em{font-style:normal;color:var(--mute);flex:none}.ps-mem b{margin-left:auto;font-weight:normal}"+
".ps-step{display:flex;gap:9px;align-items:flex-start;padding:5px 0;font-size:15px;color:var(--mute)}.ps-step>i{flex:none;width:14px;height:14px;margin-top:4px;border:2px solid #120c08;background:#12130f}.ps-step.d>i{background:#b08a3e}.ps-step.n>i{background:#c8452f}.ps-step.d{color:var(--soft)}.ps-step.n{color:#FFEFC4}"+
".ps-full{position:fixed;inset:0;z-index:20;background:#262921;overflow:auto;-webkit-overflow-scrolling:touch}.ps-in{max-width:520px;margin:0 auto;padding:calc(8px + env(safe-area-inset-top)) 10px calc(84px + env(safe-area-inset-bottom))}"+
".ps-hd{display:flex;align-items:center;gap:9px;background-color:var(--n);background-image:var(--hd);border:2px solid #0f0d0a;box-shadow:inset 0 0 0 2px #b99a58;padding:8px 10px;margin-bottom:8px;color:#FFEFC4;font-size:19px}.ps-hd .sub{margin-left:auto;color:#e0d2ac}"+
".ps-ids{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:6px;margin-bottom:8px}#app .ps-id,.ps-id{position:relative;height:148px;margin:0;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;background:#1d2019;overflow:hidden;padding:0;clip-path:none;color:var(--ink)}.ps-id.on{background:#2c2418;box-shadow:inset 0 0 0 2px #e8bc55}.ps-id.no .ps-p{opacity:.35}"+
".ps-id .ps-p{position:absolute;left:0;right:0;top:5px;display:flex;justify-content:center}.ps-id .ps-n{position:absolute;left:2px;right:2px;bottom:2px;background:rgba(20,22,15,.94);padding:2px 0 4px;font-size:16px;line-height:1.25;text-align:center}.ps-id small{display:block;font-size:12px;color:#a9afa2}"+
".ps-foot{position:fixed;left:0;right:0;bottom:0;padding:8px 10px calc(8px + env(safe-area-inset-bottom));background:linear-gradient(rgba(38,41,33,0),#262921 30%)}.ps-foot>button{max-width:500px;margin:0 auto}"+
".ps-seg{display:flex;gap:5px;margin-bottom:8px}.ps-seg button{flex:1;margin:0;position:relative;min-height:42px}.ps-seg button.on{background-color:var(--n)!important;color:#FFEFC4}"+
"#p-life{--n:#7d2a22}";
document.head.appendChild(css);
var nav=el("div");nav.id="ps-nav";document.body.appendChild(nav);

// ───── 布景：201×190 格，画一回存着 ─────
var sets={};
function set(name,modern,huaxia){
  var key=name+(modern?"m":huaxia?"h":"w");if(sets[key])return sets[key];
  var W=201,H=190,cv=document.createElement("canvas");cv.width=W;cv.height=H;var c=cv.getContext("2d");
  function r(x0,y0,x1,y1,f,o){c.fillStyle=f;c.fillRect(x0,y0,x1-x0+1,y1-y0+1);if(o){c.fillStyle=o;c.fillRect(x0,y0,x1-x0+1,1);c.fillRect(x0,y1,x1-x0+1,1);c.fillRect(x0,y0,1,y1-y0+1);c.fillRect(x1,y0,1,y1-y0+1)}}
  // 多边形、圆都按格填，不留毛边
  function poly(p,f){var a=1e9,b=-1e9;p.forEach(function(q){a=Math.min(a,q[1]);b=Math.max(b,q[1])});c.fillStyle=f;
    for(var y=Math.max(0,Math.floor(a));y<=Math.min(H,b);y++){var xs=[];for(var i=0;i<p.length;i++){var m=p[i],n=p[(i+1)%p.length];if(m[1]<=y&&n[1]>y||n[1]<=y&&m[1]>y)xs.push(m[0]+(y-m[1])/(n[1]-m[1])*(n[0]-m[0]))}
      xs.sort(function(u,v){return u-v});for(var j=0;j+1<xs.length;j+=2)c.fillRect(Math.round(xs[j]),y,Math.round(xs[j+1])-Math.round(xs[j])+1,1)}}
  function oval(x0,y0,x1,y1,f){var cx=(x0+x1)/2,cy=(y0+y1)/2,rx=(x1-x0)/2,ry=(y1-y0)/2;c.fillStyle=f;for(var y=y0;y<=y1;y++){var q=1-Math.pow((y-cy)/ry,2);if(q<0)continue;var w=Math.round(rx*Math.sqrt(q));c.fillRect(Math.round(cx)-w,y,w*2+1,1)}}
  function line(x0,y0,x1,y1,f,w){var n=Math.max(Math.abs(x1-x0),Math.abs(y1-y0));c.fillStyle=f;for(var i=0;i<=n;i++)c.fillRect(Math.round(x0+(x1-x0)*i/n),Math.round(y0+(y1-y0)*i/n),w||1,w||1)}
  function base(wall,floor,ln){r(0,0,W,H,wall);r(0,140,W,H,floor);[140,148,159,173].forEach(function(y,i){r(0,y,W,y,ln);for(var x=-20+(i%2)*14;x<W;x+=28+i*5)r(x,y,x,y+[8,11,14,17][i],ln)})}
  function pillar(x,w,f,hi){r(x,14,x+w,143,f);r(x+1,14,x+2,143,hi);r(x-2,140,x+w+2,145,"#6a675b");r(x-2,14,x+w+2,18,gild)}
  var red=huaxia?"#7d2a22":"#7c7868",redHi=huaxia?"#a33b2f":"#9a9684",gild=huaxia?"#a5803a":"#8d8a7c",seed=7;
  function rnd(n){seed=(seed*1103515245+12345)&0x7fffffff;return seed%n}
  function city(x0,y0,x1,y1,night){r(x0,y0,x1,y1,night?"#1b2a3e":"#7f97a8");for(var x=x0+2;x<x1-9;x+=9+rnd(5)){var h=16+rnd(Math.max(8,y1-y0-24)),w=7+rnd(5);w=Math.min(w,x1-x-1);r(x,y1-h,x+w,y1,night?"#121a26":"#5d7080");for(var a=x+2;a<x+w-1;a+=3)for(var b=y1-h+3;b<y1-3;b+=5)if(rnd(3))r(a,b,a,b+1,night?"#e8c568":"#b9cad2")}}
  // 外交几屏的布景(见 diplomacy.js)：正殿受使、使馆、对峙、夜巷
  if(name==="throne"){
    base(huaxia?"#2b1d19":"#33352f",huaxia?"#3a2a22":"#33352c",huaxia?"#2c201a":"#282a22");r(0,0,W,12,huaxia?"#1f4a44":"#4a4d46");r(0,13,W,15,gild);for(i=6;i<W;i+=14)r(i,4,i+6,8,huaxia?"#2f6a60":"#5d6058");
    r(62,26,140,118,red,"#b08a3e");[[30,"#c79a45"],[28,red],[22,"#c79a45"],[20,red],[14,"#c79a45"],[12,red]].forEach(function(q){oval(101-q[0],66-q[0],101+q[0],66+q[0],q[1])});
    r(76,92,126,118,gild,"#3a2510");r(82,98,120,118,"#5c1f18");poly([[84,118],[118,118],[150,190],[52,190]],"#7a261d");line(84,118,52,189,"#c79a45");line(118,118,150,189,"#c79a45");[14,44,146,176].forEach(function(x){pillar(x,11,red,redHi)});
  }else if(name==="office"){
    base("#39332b","#2f2a24","#25211c");r(0,0,W,8,"#4c4337");
    [22,126].forEach(function(x){r(x,20,x+52,104,"#241d16");r(x+3,23,x+49,101,"#6f8ea3");[30,46,24,38,52].forEach(function(h,i){r(x+4+i*9,104-h,x+11+i*9,101,"#44596a");for(var k=5;k<h-4;k+=6)r(x+6+i*9,104-h+k,x+6+i*9,104-h+k,"#e8d48a")});r(x+25,20,x+26,104,"#241d16");r(x-6,16,x+4,120,"#6b2a22");r(x+48,16,x+58,120,"#6b2a22")});
    r(84,26,118,72,"#d8cba4","#7a5a2c");poly([[90,38],[102,34],[112,44],[106,58],[94,60]],"#7c9a6a");r(40,128,162,134,"#6a4526","#1a100b");r(46,135,156,150,"#4d301b","#1a100b");
  }else if(name==="war"){
    base("#1b242a","#20262a","#171c1f");r(18,16,184,108,"#46545a");r(21,19,181,105,"#10212b");for(i=30;i<180;i+=18)r(i,20,i,104,"#16303a");
    poly([[30,40],[58,30],[82,42],[78,70],[52,84],[34,66]],"#2f5a5a");poly([[112,34],[150,28],[174,46],[168,78],[134,88],[116,62]],"#2f5a5a");line(80,56,114,52,"#d0604c",2);r(94,50,100,56,"#e8bc55");
    r(0,0,W,8,"#2c363b");[60,100,140].forEach(function(x){poly([[x-5,9],[x+5,9],[x+16,30],[x-16,30]],"#2b3a3c");r(x-6,8,x+6,11,"#e8d48a")});
  }else if(name==="alley"){
    base("#141a24","#1c1f22","#121416");[[0,52,104],[56,36,82],[146,55,116]].forEach(function(q){var x=q[0],w=q[1],h=q[2];r(x,140-h,x+w,140,"#222a35","#0d1118");for(var a=x+6;a<x+w-6;a+=12)for(var b=146-h;b<130;b+=16)r(a,b,a+5,b+7,(a*7+b)%5?"#121820":"#d8b45a")});
    oval(104,14,126,36,"#d9d6b8");r(117,50,118,141,"#3d444a");r(112,44,124,52,"#e8c860");poly([[112,52],[124,52],[144,142],[92,142]],"#2c3036");
  // 宗教几屏的布景(见 faith.js)：寺庙、教堂、夜聚
  }else if(name==="shrine"){
    base(huaxia?"#33231c":"#35332e","#34302a","#28241e");r(0,0,W,11,huaxia?"#1f4a44":"#4a4d46");r(0,12,W,14,gild);r(56,20,146,124,huaxia?"#5c1f18":"#2f4038","#b08a3e");
    [[36,"#c79a45"],[32,huaxia?"#7a2d20":"#3d5548"],[28,"#e8bc55"],[25,huaxia?"#7a2d20":"#3d5548"]].forEach(function(q){oval(101-q[0],62-q[0],101+q[0],62+q[0],q[1])});
    [30,166].forEach(function(x){r(x,96,x+5,132,"#8a6a30");oval(x-5,88,x+10,98,"#b08a3e");poly([[x-1,88],[x+2,76],[x+6,88]],"#f2c55a")});[8,44,148,184].forEach(function(x){pillar(x,9,red,redHi)});
    r(72,112,130,126,"#a5803a","#3a2510");r(64,122,138,134,"#6a4526","#2a180d");r(92,128,110,138,"#4b4a46","#1a1715");[96,101,106].forEach(function(x){r(x,112,x,128,"#d8cba4");r(x,111,x,111,"#ff9a4a")});
  }else if(name==="nave"){
    base("#3a3b3c","#37352f","#2b2924");[14,74,134].forEach(function(x){r(x,36,x+52,120,"#22262b");oval(x,10,x+52,62,"#22262b");r(x+16,44,x+36,104,"#4a6076");oval(x+16,32,x+36,56,"#4a6076");["#a83a2e","#d9a441","#4f7a68","#6f5a8a"].forEach(function(q,i){r(x+18,50+i*13,x+25,58+i*13,q);r(x+28,50+i*13,x+34,58+i*13,["#d9a441","#4f7a68","#a83a2e","#5a7fa0"][i])})});
    [4,66,126,188].forEach(function(x){r(x,8,x+9,142,"#7c7868");r(x+1,8,x+3,142,"#9a9684");r(x-2,138,x+11,144,"#5f5b4e")});poly([[84,140],[118,140],[146,190],[56,190]],"#7a261d");
    [52,146].forEach(function(x){r(x,104,x+3,140,"#a5803a");r(x,96,x+3,104,"#e9dfc0");poly([[x-1,96],[x+1,88],[x+4,96]],"#f2c55a")});
  }else if(name==="night"){
    base("#1a2028","#2a2a22","#201f1a");oval(150,14,174,38,"#d9d6b8");poly([[0,104],[44,70],[90,98],[140,64],[201,102],[201,140],[0,140]],"#131820");
    [[6,48,40],[150,48,46]].forEach(function(q){var x=q[0],w=q[1],y=140-q[2];r(x,y,x+w,140,modern?"#3a3f42":"#3d3324","#120e0a");if(modern)r(x-2,y-4,x+w+2,y,"#23282b");else poly([[x-6,y],[x+(w>>1),y-22],[x+w+6,y]],"#2b2318");r(x+18,y+14,x+30,140,"#d8913a")});
    [66,84,120,138].forEach(function(x){if(modern){r(x,104,x+1,140,"#3d444a");r(x-3,98,x+4,104,"#e8c860");return}line(x,112,x,140,"#5a3f28",2);poly([[x-3,112],[x+1,98],[x+5,112]],"#d9602c");poly([[x-1,112],[x+1,104],[x+3,112]],"#f2c55a")});
  // 制度与科技几屏的布景(见 reform.js)：匠作坊、乡里、码头
  }else if(name==="forge"&&modern){
    // 近代：研究所——长窗、仪器架、实验台
    base("#39413f","#34383a","#2a2e30");r(0,0,W,9,"#2b3130");[[10,52],[76,52],[142,52]].forEach(function(q){r(q[0],20,q[0]+q[1],76,"#8fb0ba","#23292b");r(q[0]+(q[1]>>1),20,q[0]+(q[1]>>1)+1,76,"#23292b");r(q[0],46,q[0]+q[1],47,"#23292b")});
    r(6,84,58,139,"#59615e","#1c2021");[90,108,124].forEach(function(y){r(10,y,54,y+12,"#2a3032");for(var k=14;k<52;k+=8)r(k,y+4,k+3,y+7,["#e8bc55","#7db86a","#d0604c"][(k+y)%3])});
    r(124,112,199,118,"#b9b4a0","#1a1d1e");r(130,119,194,141,"#6b7370","#1a1d1e");[[134,98,"#7db86a"],[146,102,"#8fb8bc"],[158,94,"#e8bc55"]].forEach(function(q){r(q[0],q[1]-6,q[0]+3,q[1],"#cfd8d6");poly([[q[0]-1,q[1]],[q[0]+4,q[1]],[q[0]+8,111],[q[0]-5,111]],q[2],"#1a1d1e")});r(176,90,180,111,"#2a3032");r(172,86,190,92,"#2a3032");r(170,108,192,111,"#2a3032");
  }else if(name==="forge"){
    base("#2a2320","#34302a","#25211c");r(0,0,W,9,"#4a3020");[34,100,166].forEach(function(x){r(x,9,x+5,141,"#4a3020")});
    r(8,56,64,140,"#4b4a46","#1a1715");for(i=64;i<140;i+=10)r(10,i,62,i,"#39383a");r(20,92,52,128,"#1a0f0a");poly([[22,128],[28,106],[34,118],[38,98],[44,116],[50,128]],"#d9602c");poly([[29,128],[35,114],[43,128]],"#f2c55a");r(24,9,48,56,"#42413e","#1a1715");
    r(132,40,196,44,"#5a3f28");r(132,66,196,70,"#5a3f28");[[136,"#8d2a20","#b9a878"],[150,"#b9a878","#5a6a72"],[164,"#2f5f58","#8d2a20"],[178,"#b08a3e","#b9a878"]].forEach(function(q){r(q[0],28,q[0]+9,39,q[1],"#14100c");r(q[0]+2,54,q[0]+12,65,q[2],"#14100c")});
    r(126,118,198,124,"#6a4526","#1a100b");r(132,125,192,141,"#4d301b","#1a100b");oval(150,106,172,118,"#5a5d5c");r(178,108,188,117,"#b08a3e","#14100c");
  }else if(name==="village"&&modern){
    // 近代：厂区边上的街市
    base("#7f939c","#4c4e4c","#3d3f3e");r(0,70,W,140,"#6a7478");[[66,30],[118,24]].forEach(function(q){r(q[0],q[1],q[0]+8,92,"#7a4a3c","#2a1d18");r(q[0],q[1],q[0]+8,q[1]+5,"#c9b9a0")});[[80,20,7],[90,13,9],[132,16,7],[143,9,10]].forEach(function(q){oval(q[0]-q[2],q[1]-q[2],q[0]+q[2],q[1]+q[2],"#a7b3b6")});
    r(56,76,146,140,"#5b5048","#241c18");for(i=56;i<146;i+=18)poly([[i,76],[i+18,76],[i+18,64]],"#4a413b","#241c18");
    [[0,44,52],[152,40,49]].forEach(function(q){var x=q[0],y=q[1],w=q[2];r(x,y,x+w,140,"#8a5a48","#2a1a14");r(x,y,x+w,y+4,"#b9a78c");for(var a=x+7;a<x+w-8;a+=14)for(var b=y+12;b<112;b+=18)r(a,b,a+7,b+10,(a+b)%3?"#34464e":"#e8d48a","#2a1a14");r(x+2,118,x+w-2,122,"#2f5f58");r(x+6,124,x+w-6,140,"#3a4a50","#1c1512")});
    r(64,60,65,141,"#23292b");r(60,58,70,62,"#e8d48a");
  }else if(name==="village"){
    base("#6c7f86","#6d6238","#5f5530");r(0,84,W,140,"#6f7448");poly([[0,92],[40,62],[84,88],[130,56],[201,90],[201,100],[0,100]],"#54636a");for(i=102;i<140;i+=6)line(0,i,W,i-4,"#8a8a4c");
    [[8,74,44],[150,70,46]].forEach(function(q){var x=q[0],y=q[1],w=q[2],m=x+(w>>1);r(x,y,x+w,y+34,"#8d7a58","#2a1d16");poly([[x-6,y],[m,y-20],[x+w+6,y]],huaxia?"#5a4326":"#6b4a30");r(m-6,y+12,m+6,y+34,"#2a1d16")});
  }else if(name==="dock"){
    base("#7a98a6","#5d4a34","#48392a");r(0,92,W,139,"#3a6577");for(i=98;i<140;i+=8)r(0,i,W,i,"#4c7a8c");
    poly([[70,108],[192,108],[180,132],[82,132]],modern?"#2a2f33":"#4d301b");r(70,104,192,109,modern?"#b9b4a0":"#6a4526");
    if(modern){r(96,86,160,104,"#d8d2ba","#2a2f33");[112,138].forEach(function(x){r(x,52,x+12,86,"#96281e","#2a2f33");r(x,52,x+12,58,"#1d1f1e")});[[122,40,9],[134,32,12],[150,24,14]].forEach(function(q){oval(q[0]-q[2],q[1]-q[2],q[0]+q[2],q[1]+q[2],"#a9b8bb")});for(i=102;i<158;i+=10)r(i,92,i+4,96,"#33505c")}
    else [[96,26,34],[148,36,26]].forEach(function(q){r(q[0],q[1]-6,q[0]+2,104,"#3a2518");poly([[q[0]-q[2]/2,q[1]],[q[0]+q[2]/2,q[1]+4],[q[0]+q[2]/2+6,94],[q[0]-q[2]/2,96]],"#c9b988");for(var b=q[1]+12;b<94;b+=12)line(q[0]-q[2]/2,b,q[0]+q[2]/2+4,b+1,"#8d7a58")});
  }else if(name==="tent"&&modern){
    base("#3c4038","#33352c","#2a2c24");r(0,0,W,12,"#2a2d26");r(34,26,166,104,"#b9ad86","#4a3a24");poly([[46,92],[70,60],[92,74],[120,44],[154,88],[150,98],[50,98]],"#93a071");line(60,40,96,84,"#5f7f95",2);line(96,84,150,70,"#5f7f95",2);
    [[74,58,"#96281e"],[112,66,"#96281e"],[132,52,"#2f4f7a"],[92,88,"#2f4f7a"]].forEach(function(f){r(f[0],f[1],f[0],f[1]+8,"#2a2118");r(f[0]+1,f[1],f[0]+6,f[1]+4,f[2])});r(98,0,102,14,"#1c1e19");poly([[90,14],[110,14],[116,22],[84,22]],"#d9b45a");r(40,120,160,126,"#5a4a30","#1a1510");r(46,127,154,139,"#42361f");r(60,114,78,119,"#cfc6a4");
  }else if(name==="tent"){
    base("#4a3d2c","#3d3527","#322b1f");for(var i=0,x=-10;x<220;x+=16,i++)poly([[100,-30],[x,140],[x+8,140]],i%2?"#554732":"#41362a");
    poly([[100,18],[66,140],[134,140]],"#1a2230");poly([[72,120],[90,100],[112,108],[130,120],[134,140],[66,140]],"#2b3038");
    [[84,122],[100,118],[116,124]].forEach(function(p){r(p[0],p[1],p[0]+3,p[1]+5,"#d9782f");r(p[0]+1,p[1]-2,p[0]+2,p[1],"#f2c55a")});
    poly([[100,18],[66,140],[54,140]],"#6b573a");poly([[100,18],[134,140],[146,140]],"#6b573a");
    [20,28,36].forEach(function(x){r(x,56,x,141,"#7a5a38");poly([[x-2,56],[x,46],[x+2,56]],"#b8bcb8")});r(14,96,42,99,"#5a3f28");r(166,40,168,141,"#7a5a38");poly([[168,42],[194,48],[186,60],[194,74],[168,72]],"#96281e");r(174,52,184,62,"#96281e","#e8bc55");
  }else if(modern){
    var night=name==="garden"||name==="study";base(name==="hall"?"#4a4d4a":"#3b3630","#33312c","#292722");r(0,0,W,9,"#2c2a26");r(0,10,W,12,"#8d8a7c");
    city(52,24,150,112,night);r(49,21,153,24,"#6b5540");r(49,112,153,116,"#6b5540");r(49,21,52,116,"#6b5540");r(150,21,153,116,"#6b5540");r(100,24,102,112,"#6b5540");
    poly([[30,14],[52,14],[46,118],[26,118]],"#6e2a24");poly([[150,14],[172,14],[176,118],[156,118]],"#6e2a24");r(60,118,140,124,"#5a3320","#1a100b");r(64,125,136,139,"#42241a","#1a100b");r(70,112,86,117,"#d9cba0");r(122,104,124,117,"#8d8a7c");poly([[116,104],[130,104],[126,96],[120,96]],"#d9b45a");
  }else if(name==="garden"){
    base(huaxia?"#3a2f2c":"#3f403a","#33352c","#282a22");
    if(huaxia){oval(46,22,154,130,"#b08a3e");oval(49,25,151,127,"#16243a")}else{r(60,60,140,128,"#b5b09c");oval(60,20,140,100,"#b5b09c");r(64,60,136,128,"#16243a");oval(64,24,136,96,"#16243a")}
    oval(112,36,130,54,"#e8dfb8");poly(huaxia?[[54,100],[76,84],[98,100],[122,80],[148,102],[138,118],[62,118]]:[[64,104],[84,88],[100,100],[118,84],[136,100],[136,128],[64,128]],"#1f3344");
    if(huaxia){line(60,24,74,60,"#2a1d16",3);line(74,60,70,92,"#2a1d16",3);line(70,92,78,124,"#2a1d16",3);line(74,60,98,50,"#2a1d16",2);line(98,50,112,58,"#2a1d16",2)}
    for(i=0;i<70;i++){var p=(huaxia?[[62,34],[74,60],[96,51],[108,57]]:[[34,118],[46,124],[158,122],[170,116]])[rnd(4)],px=p[0]+rnd(19)-9,py=p[1]+rnd(15)-7;r(px,py,px+1,py+1,["#d98a94","#b8606e","#f0b8bc"][rnd(3)])}
    r(0,0,W,10,huaxia?"#4f2420":"#55524a");r(0,11,W,13,gild);pillar(14,11,red,redHi);pillar(175,11,red,redHi);
    if(huaxia)[36,164].forEach(function(x){r(x,14,x,30,"#a5803a");r(x-5,30,x+5,42,"#c8452f","#e8bc55");r(x-1,43,x+1,49,"#e8bc55")});
  }else if(name==="study"){
    base(huaxia?"#2d211b":"#38352f","#2c2a24","#22201b");r(0,0,W,10,huaxia?"#214a44":"#4a473e");r(0,11,W,13,gild);
    [30,130].forEach(function(x){if(huaxia){r(x,28,x+40,94,"#5b4a2c","#2a1a12");for(var a=x+6;a<x+40;a+=6)r(a,28,a,94,"#2a1a12");for(var b=34;b<94;b+=6)r(x,b,x+40,b,"#2a1a12")}
      else{r(x+4,40,x+36,94,"#4a6076","#8d8a7c");oval(x+4,26,x+36,56,"#4a6076");r(x+19,28,x+21,94,"#8d8a7c");r(x+4,62,x+36,63,"#8d8a7c")}});
    r(80,22,120,104,huaxia?"#8d2a20":"#2f4560","#b08a3e");
    if(huaxia){poly([[84,72],[92,54],[97,63],[103,46],[116,72]],"#e8bc55");oval(86,34,94,42,"#f4e3b0");r(85,84,115,84,"#b08a3e")}else{poly([[90,44],[110,44],[110,66],[100,80],[90,66]],"#b8452f");r(99,46,101,74,"#e8bc55");r(92,56,108,58,"#e8bc55")}
    [12,74,116,178].forEach(function(x){pillar(x,10,red,redHi)});r(60,118,140,124,"#5a3320","#1a100b");r(64,125,136,139,"#42241a","#1a100b");r(70,112,86,117,"#d9cba0");r(72,108,84,111,"#b9a878");r(120,108,128,117,"#2f5f58");
  }else{
    base("#2f3438","#30322c","#25271f");r(0,0,W,10,"#3a4045");r(0,11,W,13,"#7d8076");r(58,26,142,140,"#56708a");r(58,96,142,140,"#6a6a4c");
    [[62,84,20],[86,78,26],[116,86,22]].forEach(function(b){r(b[0],b[1],b[0]+b[2],98,"#8d826a");poly([[b[0]-3,b[1]],[b[0]+b[2]/2,b[1]-(huaxia?9:16)],[b[0]+b[2]+3,b[1]]],huaxia?"#3d4448":"#7a4a36")});
    poly([[88,140],[112,140],[106,98],[98,98]],"#8a8262");r(55,22,145,27,"#4a2c1c");r(54,26,59,143,"#4a2c1c");r(141,26,146,143,"#4a2c1c");
    [22,166].forEach(function(x){pillar(x,10,huaxia?"#4c3b2c":"#6a675b",huaxia?"#6b5540":"#85816f")});[38,158].forEach(function(x){r(x,60,x+1,140,"#6b5540");r(x-5,48,x+5,72,"#8d2a20","#b08a3e")});
  }
  return sets[key]=cv;
}
function scene(L,bg){
  var fixed=bg==="office"||bg==="war"||bg==="alley"||bg==="forge"||bg==="village"||bg==="dock"||bg==="nave"||bg==="night";
  // 游牧之国没有宫殿：都在大帐里
  var line=L.line||"Huaxia";if(line==="Youmu"&&!L.modern&&!fixed)bg="tent";
  var d=el("div","ps-sc"),cv=document.createElement("canvas"),src=set(bg,L.modern,line==="Huaxia"||line==="Japan"||line==="Origins");cv.width=src.width;cv.height=src.height;cv.getContext("2d").drawImage(src,0,0);d.appendChild(cv);return d;
}
function figure(box,look,id,x,w){
  var f=el("div","ps-fig"),img=EC.prFace(look,id,w||140);f.style.left=x;f.style.transform="translateX(-50%)";
  // 有些文化还没有全身的画，只有头像：照一幅挂像摆，不让它半截浮着
  if(img.height<img.width*1.4)f.className+=" ps-bust";f.appendChild(img);box.appendChild(f);return f;
}
function face(look,id,big){var f=el("span","ps-face"+(big?" b":""));f.appendChild(EC.prFace(look,id,big?60:40));if(!big)f.firstChild.style.marginTop="2px";return f}
function plus(v){return(v>0?"+":"−")+EC.short(Math.abs(v))}
function fx(list,sign){
  var box=el("span","ps-fx");
  (list||[]).forEach(function(g){
    var up=sign<0?false:g.v==null?!BAD[g.k]:g.v>0!==!!BAD[g.k],s=el("span",sign<0?"ps-go":up?"ps-gr":"ps-re");s.title=g.n;
    if(g.k!=="foe")s.appendChild(sic(ICON[g.k]||"list",18));else s.appendChild(sic("broken_chain",18));
    s.appendChild(document.createTextNode(g.v==null?g.n:g.k==="child"?g.n+" "+g.v+"%":sign<0?"−"+EC.short(g.v):plus(g.v)));box.appendChild(s);
  });
  return box;
}
function fxNamed(list,sign){
  var box=fx(list,sign);(list||[]).forEach(function(g,i){if(g.v!=null&&g.k!=="child")box.children[i].insertBefore(document.createTextNode(g.n),box.children[i].lastChild)});return box;
}
function send(verb,target,choice,label){armed=null;EC.prSend("life:"+verb,target,choice,label)}
function bar(v,color){var b=el("span","ps-bar"),i=el("i");i.style.width=Math.max(0,Math.min(100,v))+"%";i.style.background=color;b.appendChild(i);return b}
function tone(k,v){if(BAD[k])v=100-v;return v>=60?"#7DB86A":v>=35?"#E8BC55":"#D0604C"}
function gauges(box,L){
  var g=el("div","ps-g");(L.gauges||[]).forEach(function(x){var d=el("div");d.title=x.n;d.appendChild(sic(ICON[x.k]||"list",20));d.appendChild(el("span",null,x.n));
    if(COUNT[x.k])d.appendChild(el("b",null,EC.short(x.v)));else d.appendChild(bar(x.v,tone(x.k,x.v)));g.appendChild(d)});box.appendChild(g);
}
function dots(n,at,hot){var d=el("span","ps-dots");for(var i=0;i<n;i++)d.appendChild(el("i",i<at?"d":i===at&&hot?"x":null));return d}
function button(cls,go){var b=el("button",cls);b.onclick=go;return b}
function card(icon,title){var c=el("div","ps-c"),h=el("div","ps-h");if(icon)h.appendChild(sic(icon,20));h.appendChild(document.createTextNode(title));c.appendChild(h);return c}
function homeSet(L){return{consort:"garden",general:"tent",mayor:"hall",lord:"hall",king:"hall",official:"hall",idle:"garden"}[L.role]||"study"}

// ───── 眼前 ─────
function pageNow(box,L){
  gauges(box,L);
  var A=L.arc,O=L.outcome;
  if(O){
    var so=scene(L,homeSet(L));figure(so,L.look,L.kin,"50%");so.appendChild(el("div","ps-sh"));
    var sy=el("div","ps-say",O.text);sy.insertBefore(el("span","ps-who",L.name),sy.firstChild);so.appendChild(sy);box.appendChild(so);
    if(O.gain.length){var gc=el("div","ps-c");gc.appendChild(fxNamed(O.gain));box.appendChild(gc)}
    var ok=button("ps-btn w",function(){ok.disabled=true;send("ok",null,null,t("ps_go"))});ok.textContent=t("ps_go");box.appendChild(ok);return;
  }
  if(A&&A.guest){
    var s=scene(L,A.bg),two=A.guest.real&&A.guest.kin!==L.kin;
    // 两人衣冠同一张画的，只画来人，免得像照镜子
    if(two){var gf=figure(s,A.guest.look,A.guest.kin,"73%"),mf=figure(s,L.look,L.kin,"27%");if(gf.firstChild.getAttribute("src")===mf.firstChild.getAttribute("src")&&!/ps-bust/.test(gf.className)){s.removeChild(mf);gf.style.left="50%"}else mf.firstChild.style.transform="scaleX(-1)"}else figure(s,A.guest.look,A.guest.kin,"50%");
    s.appendChild(el("div","ps-sh"));var say=el("div","ps-say","“"+A.say+"”");say.appendChild(el("span","ps-who",A.guest.name));say.appendChild(el("span","ps-mood",A.guest.face));s.appendChild(say);box.appendChild(s);
    A.opts.forEach(function(o){
      var on=armed==="o"+o.id,b=button("ps-op"+(on?" on":"")+(o.off?" no":""),function(){
        if(o.off){EC.toast(o.off,true);return}
        if(armed!=="o"+o.id){armed="o"+o.id;again();return}
        b.disabled=true;send("choose",null,o.id,o.label);
      }),top=el("div","ps-l");top.appendChild(el("span",null,o.label));
      var end=el("span","ps-fx ps-end");
      if(o.off)end.appendChild(el("span","ps-re",o.off));
      else{if(o.cost.length)end.appendChild(fx(o.cost,-1));if(o.odds!=null)end.appendChild(el("span","ps-go",t("ps_odds",o.odds)));else if(!on)end.appendChild(fx(o.win.slice(0,2)))}
      top.appendChild(end);b.appendChild(top);
      if(on){
        var m=el("div","ps-more"),w=fxNamed(o.win);if(o.odds!=null)w.insertBefore(el("em",null,t("ps_win")),w.firstChild);m.appendChild(w);
        if(o.lose){var l=fxNamed(o.lose);l.insertBefore(el("em",null,t("ps_lose")),l.firstChild);m.appendChild(l)}
        m.appendChild(el("div","ps-go",t("ps_again")));b.appendChild(m);
      }
      box.appendChild(b);
    });
  }else{
    var q=scene(L,homeSet(L));figure(q,L.look,L.kin,"50%");q.appendChild(el("div","ps-sh"));
    var qt=el("div","ps-say",A?t("ps_wait",A.wait):L.adult?t("ps_quiet"):t("ps_young"));qt.appendChild(el("span","ps-who",L.name));q.appendChild(qt);box.appendChild(q);
  }
  if(A){
    var th=el("div","ps-c"),r=el("div","ps-l");r.appendChild(el("span",null,A.title));r.appendChild(dots(Math.max(A.steps,A.step),A.step-1,true));th.appendChild(r);
    if(A.beats.length)th.appendChild(el("div","sub",A.beats.join(" → ")));
    if(A.left!=null)th.appendChild(el("div","sub",t("ps_left",A.left)));
    box.appendChild(th);
  }
  nextStep(box,L);
  if((L.log||[]).length){var lg=card("list",t("ps_log"));L.log.slice(0,6).forEach(function(x){lg.appendChild(el("div","ps-log",x))});box.appendChild(lg)}
}
// 眼前页底下常驻一行：前程走到哪、差什么，点了去前程页
function nextStep(box,L){
  var P=(L.paths||[])[Math.min(pathAt,(L.paths||[]).length-1)];if(!P)return;
  var st=P.steps[P.at],b=button("ps-op",function(){go("path")}),r=el("div","ps-l");
  r.appendChild(el("span",null,P.name+(st?" · "+st.name:"")));r.appendChild(dots(P.steps.length,P.at,true));b.appendChild(r);
  if(st&&(st.off||st.gap||st.hint))b.appendChild(el("div","sub",st.off||st.gap||st.hint));
  box.appendChild(b);
}
// ───── 人物 ─────
function feelText(v){var b=el("b",v>0?"ps-gr":v<0?"ps-re":"sub",v>0?"+"+v:v<0?"−"+-v:"0");b.style.fontWeight="normal";return b}
function pagePeople(box,L){
  var P=who&&(L.people||[]).filter(function(p){return p.kin===who})[0];
  if(!P){
    who=null;
    (L.people||[]).forEach(function(p){
      var b=button("ps-op",function(){who=p.kin;armed=null;again();window.scrollTo(0,0)}),r=el("div","ps-l");r.appendChild(face(p.look,p.kin));r.firstChild.style.flex="none";
      var m=el("span","ps-grow");m.appendChild(el("div",null,p.name+" "));m.firstChild.appendChild(el("span","sub",t("ps_age",p.age)));m.appendChild(el("div","sub",p.tie+" · "+t("ps_want")+" "+p.want+(p.allied?" · "+t("ps_allied"):"")));
      r.appendChild(m);r.appendChild(sic("hands",18));r.appendChild(feelText(p.feel));b.appendChild(r);box.appendChild(b);
    });
    return;
  }
  var s=scene(L,homeSet(L));s.style.height="230px";var f=figure(s,P.look,P.kin,"26%",170);f.style.bottom="auto";f.style.top="18px";
  if(/ps-bust/.test(f.className)){f.textContent="";f.appendChild(EC.prFace(P.look,P.kin,132));f.style.top="40px"}
  var d=el("div","ps-c");d.style.cssText="position:absolute;right:10px;top:12px;width:48%;margin:0;background:rgba(27,30,24,.94);font-size:14px;line-height:1.75";
  d.appendChild(el("div","ps-go",P.name));d.appendChild(el("div",null,t("ps_age",P.age)+" · "+P.tie));
  [["ps_want",P.want],["ps_fear",P.fear]].forEach(function(x){var r=el("div");r.appendChild(el("span","sub",t(x[0])+" "));r.appendChild(document.createTextNode(x[1]));d.appendChild(r)});
  var fr=el("div");fr.appendChild(el("span","sub",t("ps_bond")+" "));fr.appendChild(feelText(P.feel));d.appendChild(fr);s.appendChild(d);box.appendChild(s);
  var mc=card("open_book",t("ps_mem"));if(!P.mem.length)mc.appendChild(el("div","sub",t("ps_nomem")));
  P.mem.forEach(function(m){var r=el("div","ps-mem");r.appendChild(el("em",null,m.y));r.appendChild(el("span",null,m.t));r.appendChild(feelText(m.d));mc.appendChild(r)});box.appendChild(mc);
  var g=el("div","ps-2");
  [["talk","wine",null],["gift","money_bag","−"+EC.short(P.gift)],["ally","hands",P.allied?t("ps_allied"):P.feel<P.need?t("ps_need",P.need):null],["scheme","eye",t("ps_odds",P.odds)]].forEach(function(x){
    var off=L.ap<1?t("ps_noap"):x[0]==="gift"&&L.assets.money<P.gift?t("ps_poor"):x[0]==="ally"&&(P.allied||P.feel<P.need)?x[2]:null,on=armed==="p"+x[0];
    var b=button("ps-op"+(on?" on":"")+(off?" no":""),function(){if(off){EC.toast(off,true);return}if(x[0]==="scheme"&&!on){armed="pscheme";again();return}b.disabled=true;send(x[0],P.kin,null,t("ps_"+x[0])+" · "+P.name)}),r=el("div","ps-l");
    r.appendChild(sic(x[1],24));r.firstChild.style.flex="none";var m=el("span","ps-grow");m.appendChild(el("div",null,t("ps_"+x[0])));if(on||x[2])m.appendChild(el("div","sub",on?t("ps_again"):x[2]));r.appendChild(m);b.appendChild(r);g.appendChild(b);
  });
  box.appendChild(g);var bk=button("ps-op",function(){who=null;armed=null;again()});bk.textContent="‹ "+t("ps_back");bk.style.marginTop="8px";box.appendChild(bk);
}
// ───── 前程 ─────
function pagePath(box,L){
  var a=L.assets,h=card("money_bag",t("ps_house")),row=el("div","ps-fx");row.style.gap="6px 14px";
  ["money","retinue","fame","allies","estate"].forEach(function(k){var s=el("span");s.appendChild(sic(ICON[k],20));s.appendChild(el("span","sub",gname(L,k)));s.appendChild(document.createTextNode(EC.short(a[k])));row.appendChild(s)});h.appendChild(row);
  var g=el("div","ps-2");g.style.marginTop="8px";
  (L.grow||[]).forEach(function(x){var b=button("ps-op"+(x.off?" no":""),function(){if(x.off){EC.toast(x.off,true);return}b.disabled=true;send("grow",null,x.id,x.name)}),r=el("div");r.appendChild(el("div",null,x.name));var e=el("div","ps-fx");e.appendChild(el("span","ps-go","−"+EC.short(x.cost)));e.appendChild(fx(x.gain));r.appendChild(e);b.appendChild(r);g.appendChild(b)});
  h.appendChild(g);box.appendChild(h);
  var ps=L.paths||[];if(pathAt>=ps.length)pathAt=0;
  if(ps.length>1){var seg=el("div","ps-seg");ps.forEach(function(p,i){var b=button("act"+(i===pathAt?" on":""),function(){pathAt=i;armed=null;again()});b.textContent=p.name;seg.appendChild(b)});box.appendChild(seg)}
  var P=ps[pathAt];
  if(P){
    var c=card("flag",P.name);
    P.steps.forEach(function(s,i){
      var now=i===P.at,r=el("div","ps-step"+(s.done?" d":now?" n":""));r.appendChild(el("i"));var m=el("div","ps-grow");m.appendChild(el("div",null,s.name));
      if(now){
        m.appendChild(el("div","sub",s.hint));
        (s.needs||[]).forEach(function(n){var q=el("div","ps-l");q.style.marginTop="4px";var nm=el("span");nm.style.cssText="flex:none;display:flex;gap:4px;font-size:13px;width:76px";nm.appendChild(sic(ICON[n.k]||"list",18));nm.appendChild(document.createTextNode(n.n));q.appendChild(nm);q.appendChild(bar(n.now/Math.max(1,n.goal)*100,n.now>=n.goal?"#7DB86A":"#b08a3e"));q.appendChild(el("span",n.now>=n.goal?"ps-gr":"sub",EC.short(n.now)+"/"+EC.short(n.goal)));m.appendChild(q)});
        if(s.off)m.appendChild(el("div","ps-re",s.off));
        if(s.act){var on=armed==="rise",b=button("ps-btn w",function(){if(!on){armed="rise";again();return}b.disabled=true;send("rise",null,s.act,s.name)});b.style.marginTop="8px";b.disabled=!!(s.off||s.gap);b.textContent=on?t("ps_again"):s.name+(s.odds!=null?" · "+t("ps_odds",s.odds):"");m.appendChild(b)}
      }
      r.appendChild(m);c.appendChild(r);
    });
    if(P.at>=P.steps.length)c.appendChild(el("div","ps-go",t("ps_done")));
    box.appendChild(c);
  }
  family(box,L);
  if(!EC.state().ruler||EC.state().vacant){var lv=button("ps-op",function(){if(armed!=="leave"){armed="leave";again();return}send("leave",null,null,t("ps_leave"))});lv.textContent=armed==="leave"?t("ps_leave2"):t("ps_leave");box.appendChild(lv)}
}
var names={};
function gname(L,k){(L.gauges||[]).concat.apply([],(L.paths||[]).map(function(p){return[].concat.apply([],p.steps.map(function(s){return s.needs||[]}))})).forEach(function(x){names[x.k]=x.n});(L.grow||[]).forEach(function(g){g.gain.forEach(function(x){names[x.k]=x.n})});return names[k]||""}
function family(box,L){
  var F=L.family;if(!F)return;
  var c=card("people",t("ps_family")),next=F.kids.filter(function(k){return k.kin===F.next})[0];
  c.appendChild(el("div","sub",next?t("ps_heir",next.name,F.keep):t("ps_noheir")));
  F.kids.forEach(function(k){
    var open=kidAt===k.kin,b=button("ps-op"+(open?" on":""),function(){kidAt=open?null:k.kin;armed=null;again()}),r=el("div","ps-l");b.style.margin="6px 0 0";r.appendChild(face(k.look,k.kin));r.firstChild.style.flex="none";
    var m=el("span","ps-grow");m.appendChild(el("div",null,k.name+" "));m.firstChild.appendChild(el("span","sub",t("ps_age",k.age)));var st=el("div","sub");st.textContent=STATS.map(function(s,i){return t("ps_"+s)+" "+k.stats[i]}).join("  ")+(k.given?" · "+t("ps_given",EC.short(k.given)):"");m.appendChild(st);r.appendChild(m);
    if(k.throne)r.appendChild(el("span","tag gold",t("ps_throne")));if(k.heir)r.appendChild(el("span","tag green",t("ps_isheir")));b.appendChild(r);c.appendChild(b);
    if(!open)return;
    var g=el("div","ps-2");g.style.margin="6px 0";
    function act(label,go,off,sub){var x=button("ps-op"+(off?" no":""),function(){if(off){EC.toast(off,true);return}go(x)});x.appendChild(el("div",null,label));if(sub)x.appendChild(el("div","sub",sub));g.appendChild(x)}
    if(!k.heir)act(t("ps_mkheir"),function(){send("heir",k.kin,null,t("ps_mkheir"))});
    act(t("ps_give",EC.short(F.give)),function(){send("give",k.kin,null,k.name)},L.assets.money<F.give&&EC.state().vacant?t("ps_poor"):null);
    STATS.forEach(function(s){act(t("ps_teach",t("ps_"+s)),function(){send("teach",k.kin,s,k.name)},L.ap<1?t("ps_noap"):null,"−"+F.teach)});
    if(EC.state().vacant)act(armed==="hand"?t("ps_hand2",k.name):t("ps_hand"),function(){if(armed!=="hand"){armed="hand";again();return}send("handover",k.kin,null,k.name)},k.taken?t("ps_taken"):null);
    c.appendChild(g);
  });
  box.appendChild(c);
}
// ───── 壳 ─────
var PAGES={now:pageNow,people:pagePeople,path:pagePath};
function key(L){return JSON.stringify(L)+tab+who+armed+pathAt+kidAt+EC.lang()}
function again(){sig="";EC.render()}
function go(p){if(!EC.state().vacant&&!PAGES[p])p="now";tab=p;who=null;armed=null;sig="";EC.render();window.scrollTo(0,0)}
function waiting(L){return L.outcome||L.arc&&L.arc.guest?1:0}
function buildNav(L,duty){
  var s=tab+waiting(L)+L.role+duty+EC.lang();if(nav._s===s)return;nav._s=s;nav.textContent="";
  [["now",ROLE_ICON[L.role]||"houses"],["people","people"],["path","flag"],["map","globe"]].concat(duty?[["duty",{general:"swords",official:"governance",gentry:"gentry"}[L.role]||"palace"]]:[]).forEach(function(x){
    var b=button(tab===x[0]?"on":"",function(){go(x[0])});b.appendChild(sic(x[1],24));b.appendChild(el("span",null,t("ps_"+x[0])));if(x[0]==="now"&&waiting(L)&&tab!=="now")b.appendChild(el("i",null,"1"));nav.appendChild(b);
  });
}
function shell(on,duty){document.body.classList.toggle("ps",!!on);document.body.classList.toggle("psduty",!!duty)}
// 不领国的身份：整页归这边；本职那一页仍由原来的页画(给 false)，这边只补底栏
function render(){
  S=EC.state();var L=S&&S.life;
  if(elegy())return true;
  if(!S||!S.vacant||!L){shell(false);return false}
  pick(false);
  var duty=!L.own;if(tab==="duty"&&!duty)tab="now";
  buildNav(L,duty);shell(true,tab==="duty");
  if(tab==="duty"){sig="";return false}
  EC.show("s-prince");EC.prMapShow(tab==="map");if(tab==="map"){sig="";return true}
  var k=key(L);if(sig===k)return true;sig=k;
  EC.yaqiSkin(2,L.tint);
  var top=$("pr-top"),body=$("pr-body");top.textContent="";
  if(L.flag)top.appendChild(EC.flagEl(L.flag,null,"m"));
  var nm=el("div","nm");nm.appendChild(el("b",null,L.name));nm.appendChild(el("div","sub",[L.title,L.realm,t("ps_age",L.age)].filter(Boolean).join(" · ")));top.appendChild(nm);
  var ap=el("span","money",t("ps_ap",L.ap,L.apMax));ap.style.fontSize="13px";top.appendChild(ap);
  body.textContent="";PAGES[tab](body,L);return true;
}
// 领国的君主：主界面里「身份」一页，上头三格分眼前、人物、前程
function renderMain(){
  S=EC.state();var L=S&&S.life,box=$("p-life");shell(false);if(elegy()||!box)return;
  pick(false);var bd=$("nb-life");if(bd){bd.hidden=!L||!waiting(L);bd.textContent="1"}
  if(!L||box.hidden)return;if(!PAGES[tab])tab="now";
  var k=key(L);if(sig===k&&box.firstChild)return;sig=k;box.textContent="";
  var seg=el("div","ps-seg");[["now",ROLE_ICON[L.role]],["people","people"],["path","flag"]].forEach(function(x){var b=button("act"+(tab===x[0]?" on":""),function(){go(x[0])});b.appendChild(sic(x[1],20));b.appendChild(document.createTextNode(" "+t("ps_"+x[0])));seg.appendChild(b)});box.appendChild(seg);
  PAGES[tab](box,L);
}
// 本职页画好以后：收起它自己的舆图、离席(这边都有)
function afterDuty(){
  if(!document.body.classList.contains("psduty"))return;
  var bs=$("pr-tabs").children;for(var i=0;i<bs.length;i++){var x=bs[i].textContent;if(x===t("pm_tab")||x===t("of_t_map"))bs[i].classList.add("ps-hide")}
}
// ───── 功过 ─────
var elegyBox=null;
function elegy(){
  var E=S&&S.elegy;
  if(!E){if(elegyBox){elegyBox.parentNode.removeChild(elegyBox);elegyBox=null}return false}
  if(elegyBox&&elegyBox._k===E.kin)return true;
  if(elegyBox)elegyBox.parentNode.removeChild(elegyBox);
  var o=elegyBox=el("div","ps-full"),n=el("div","ps-in");o._k=E.kin;o.appendChild(n);
  var h=el("div","ps-hd",t("ps_elegy"));n.appendChild(h);
  var s=scene({line:"Huaxia",modern:(E.look||"").split("|")[4]==="1"},"garden");figure(s,E.look,E.kin,"50%").style.filter="grayscale(.75)";s.appendChild(el("div","ps-sh"));
  var y=el("div","ps-say",E.name+" · "+t("ps_lived",E.age));y.style.textAlign="center";s.appendChild(y);n.appendChild(s);
  var g=el("div","ps-g");[["title","ps_renown",E.renown],["heat_flag","ps_fame",E.fame],["edict","ps_deeds",E.deeds]].forEach(function(x){var d=el("div");d.appendChild(sic(x[0],20));d.appendChild(el("span",null,t(x[1])));d.appendChild(el("b",null,EC.short(x[2])));g.appendChild(d)});n.appendChild(g);
  if(E.walks.length){var w=card("flag",t("ps_walks"));w.appendChild(el("div",null,E.walks.join(" → ")));n.appendChild(w)}
  if(E.log.length){var l=card("list",t("ps_log"));E.log.forEach(function(x){l.appendChild(el("div","ps-log",x))});n.appendChild(l)}
  if(E.heir){var c=el("div","ps-c"),r=el("div","ps-l");r.appendChild(face(E.heir.look,E.heir.kin,true));r.firstChild.style.flex="none";var m=el("div","ps-grow");m.appendChild(el("div",null,E.heir.name));m.appendChild(el("div","sub",t("ps_age",E.heir.age)+(E.money?" · "+t("ps_left_money",EC.short(E.money)):"")));r.appendChild(m);c.appendChild(r);n.appendChild(c)}
  var f=el("div","ps-foot"),b=button("ps-btn w",function(){b.disabled=true;tab="now";send("elegy",null,null,b.textContent)});b.textContent=E.heir?t("ps_go_heir",E.heir.name):t("ps_go_pick");f.appendChild(b);o.appendChild(f);document.body.appendChild(o);return true;
}
// ───── 择身 ─────
var pickBox=null,pickOff=false,role=null,chosen=null,pickSig="";
var DEF={emperor:"m|40|emperor|Huaxia|0|6|||0|huaxia|0",king:"m|38|king|Huaxia|0|4|||0|huaxia|0",lord:"m|36|king|Western|0|5|||0|viking|0",consort:"f|24|commoner|Huaxia|0|5|||0|huaxia|0",prince:"m|22|heir|Huaxia|0|5|||0|huaxia|0",gentry:"m|30|commoner|Huaxia|0|6|||0|huaxia|0",official:"m|42|minister|Huaxia|0|6|||0|huaxia|0",mayor:"m|45|governor|Huaxia|0|5|||0|huaxia|0",general:"m|38|general|Huaxia|0|6|||0|huaxia|0"};
function people(){
  var out=[];function add(r,o){o.role=r;out.push(o)}
  (S.rulers||[]).forEach(function(x){if(x.kind==="official")return;var r=x.kind==="emperor"?"emperor":x.kind==="king"?"king":"lord";add(r,{id:x.id,name:x.ruler,age:x.age,sub:EC.t("tx_cities",x.cities),realm:x.realm,look:x.look,taken:x.taken,rule:true})});
  function from(list,r,verb,sub){(list||[]).forEach(function(x){add(r,{id:x.kin,name:x.name,age:x.age,sub:sub(x),realm:x.realm||x.court||"",look:x.look,taken:x.taken,verb:verb,hot:x.hot})})}
  from(S.princes,"prince","prince:take",function(x){return x.father||""});from(S.gentries,"gentry","gentry:take",function(x){return x.clan||x.house||x.sub||""});
  from(S.generals,"general","general:take",function(x){return x.corps||x.post||x.sub||""});from(S.officials,"official","official:take",function(x){return x.post||""});
  (S.lifes||[]).forEach(function(x){add(x.role,{id:x.kin,name:x.name,age:x.age,sub:x.sub,look:x.look,taken:x.taken,verb:"life:take",hot:x.hot})});
  (S.kindred||[]).forEach(function(x){add("kindred",{id:x.kin,name:x.name,age:x.age,sub:x.sub,look:x.look,taken:x.taken,verb:"life:take"})});
  return out;
}
function pick(on){
  if(!on){if(pickBox){pickBox.parentNode.removeChild(pickBox);pickBox=null;pickSig="";chosen=null}return}
  var all=people(),sg=JSON.stringify(all.map(function(p){return[p.id,p.taken,p.role]}))+role+(chosen&&chosen.id)+EC.lang()+S.year;
  if(pickBox&&sg===pickSig)return;pickSig=sg;
  var scroll=pickBox?pickBox.scrollTop:0;if(pickBox)pickBox.parentNode.removeChild(pickBox);
  var o=pickBox=el("div","ps-full"),n=el("div","ps-in");o.appendChild(n);
  var h=el("div","ps-hd",t("ps_pick")),y=el("span","sub",t("ps_year",S.year));h.appendChild(y);var mp=button("act",function(){pickOff=true;pick(false);EC.render()});mp.style.cssText="margin:0;min-height:32px;padding:2px 8px;font-size:13px";mp.textContent=t("ps_onmap");h.appendChild(mp);n.appendChild(h);
  var g=el("div","ps-ids");
  ["emperor","king","lord","consort","prince","gentry","official","mayor","general"].forEach(function(r){
    var mine=all.filter(function(p){return p.role===r}),pic=mine.filter(function(p){return p.age>=16&&!p.taken})[0],b=button("ps-id"+(role===r?" on":"")+(mine.length?"":" no"),function(){role=role===r?null:r;chosen=null;pick(true)});
    var p=el("span","ps-p");p.appendChild(EC.prFace(pic&&pic.look||DEF[r],pic?pic.id:r,112));b.appendChild(p);var nn=el("span","ps-n",t("n_"+r));nn.appendChild(el("small",null,t("s_"+r)));b.appendChild(nn);g.appendChild(b);
  });
  n.appendChild(g);
  function rows(title,list){
    if(title)n.appendChild(el("div","sub",title)).style.margin="4px 0 6px";
    list.forEach(function(p){
      var on=chosen&&chosen.id===p.id,b=button("ps-op"+(on?" on":"")+(p.taken?" no":""),function(){if(p.taken){EC.toast(t("ps_taken"),true);return}chosen=p;pick(true)}),r=el("div","ps-l");r.appendChild(face(p.look,p.id));r.firstChild.style.flex="none";
      var m=el("span","ps-grow");m.appendChild(el("div",null,p.name+" "));m.firstChild.appendChild(el("span","sub",t("ps_age",p.age)));m.appendChild(el("div","sub",p.sub||""));r.appendChild(m);r.appendChild(el("span","sub",p.realm||(p.role!=="kindred"&&!role?t("n_"+p.role):"")));b.appendChild(r);n.appendChild(b);
    });
  }
  var kin=all.filter(function(p){return p.role==="kindred"});if(kin.length)rows(t("ps_kindred"),kin);
  if(role){var l=all.filter(function(p){return p.role===role});if(l.length)rows(null,l.slice(0,30));else n.appendChild(el("div","sub",t("ps_none")))}
  else{var hot=all.filter(function(p){return p.hot&&!p.taken});if(hot.length<3)hot=hot.concat(all.filter(function(p){return !p.hot&&p.role!=="kindred"&&!p.taken}).slice(0,4-hot.length));rows(t("ps_hot"),hot.slice(0,5))}
  if(chosen){var f=el("div","ps-foot"),bt=button("ps-btn w",function(){
      bt.disabled=true;tab="now";who=null;var c=chosen;
      (c.rule?EC.api("POST","/api/choose",{id:c.id}):EC.api("POST","/api/decree",{id:c.verb,target:String(c.id)})).then(function(){setTimeout(EC.poll,600)},function(){bt.disabled=false;EC.toast(t("e_net"),true)});
    });bt.textContent=t("ps_enter",chosen.name);f.appendChild(bt);o.appendChild(f)}
  document.body.appendChild(o);o.scrollTop=scroll;
}
function vacant(){S=EC.state();shell(false);if(elegy())return;pick(!pickOff)}
window.PERSONA={kit:{scene:scene,figure:figure,face:face,bar:bar,dots:dots,button:button},render:render,main:renderMain,after:afterDuty,vacant:vacant,open:function(){pickOff=false;vacant()},home:function(){go("now")},reset:function(){pick(false);shell(false)}};
})();
