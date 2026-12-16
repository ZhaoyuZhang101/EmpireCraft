// 制度与科技(见 Scripts/Terminal/TerminalHost.Reform、ReformAlien、ReformTech)：制度谱、一项制度、变法、民情、外制；时代、科技谱、一项科技、求学。
// 参考稿 Tasks/ui-mockups/phone-reform.png。翻页、取数、发令都挂在 diplomacy.js 的那一套上(DIPLO.extend)，页名 rf:…，谕令 ref:…
(function(){
"use strict";
var EC=window.EC,K=window.PERSONA.kit,D=window.DIPLO.kit,el=EC.el,t=EC.t,sic=EC.sic,button=K.button,face=K.face;
var sub=D.sub,signed=D.signed,tone=D.tone,flag=D.flag,head=D.head,row=D.row,parts=D.parts,foot=D.foot,go=D.go,css2=D.css2;
(function(){var A={
cz:{rq_inst:"制度",rq_reform:"变法",rq_folk:"民情",rq_alien:"外制",rq_era:"时代",rq_techs:"科技",rq_study:"求学",rq_level:"第{0}等文明",rq_own:"已行",rq_do:"在推",rq_rdy:"可推",rq_hot:"阻力大",rq_lk:"未到",rq_known:"已会",rq_doing:"在研",rq_can:"可研",rq_old:"已废 {0} 项",rq_oldless:"收起已废",rq_for:"支 {0}",rq_against:"反 {0}",rq_years:"约 {0} 年",rq_ages:"百年以上",rq_stuck:"推不动",rq_queueing:"排队 {0}",rq_support:"支持 {0}",rq_oppose:"反对 {0}",rq_nobody:"无人出头",rq_tier:"{0} · {1} 阶",rq_running:"{0}还在推行",rq_start:"颁诏推行",rq_force:"强推 · 激进 +{0}",rq_queue:"排在{0}之后",rq_queue0:"先排上队",rq_unqueue:"不排了",rq_full:"队已排满",rq_again:"再点一下就定",rq_seeReform:"看变法进展",rq_year:"第 {0} 年 · 尚需 {1} 年",rq_yearstuck:"第 {0} 年 · 推不动",rq_push:"推行",rq_radical:"激进",rq_risk:"{0} 起事",rq_pauseleft:"停 {0} 月",rq_oppfx:"反对 {0}",rq_progfx:"推行 {0}",rq_radfx:"激进 {0}",rq_holdfx:"推行停",rq_grudge:"结怨",rq_conceded:"已让步 {0}",rq_next:"排在后头",rq_open:"眼下推得动的",rq_noopen:"眼下没有推得动的制度",rq_choose:"去制度谱里挑",rq_worst:"怨最重 {0} {1}",rq_soothe:"安抚{0}",rq_gap:"再过 {0} 便起事",rq_over:"随时会起事",rq_gather:"已聚 {0}",rq_grief:"怨 {0}",rq_others:"{0} {1}",rq_calm:"不敢聚众",rq_towns:"各城民心",rq_burden:"民怨 {0}",rq_nofolk:"还看不出民情",rq_contact:"在接触 {0}",rq_good:"谁家有长处",rq_line:"过白线便学得来",rq_ready:"可采纳",rq_more:"还要 {0} 年",rq_far:"相差太远",rq_noflow:"没有来往",rq_touch:"接触 {0}",rq_touchyear:"每年 {0}",rq_noblefx:"贵族 怨 {0}",rq_shut:"不再接触",rq_shunned:"已闭门不纳",rq_reopen:"重开门户",rq_see:"看这项制度",rq_rank:"天下第{0}",rq_into:"进{0}",rq_pre:"前代科技",rq_lvl:"文明第{0}等",rq_research:"在研",rq_points:"每年 +{0}",rq_aim:"主攻",rq_yearsleft:"{0} 年",rq_drive:"朝廷革新 · {0}",rq_by:"{0}倡",rq_peryear:"{0}/年",rq_top:"已是最末一个时代",rq_noresearch:"眼下没有在研的",rq_progress:"进度",rq_need:"还差什么、怎么省功夫",rq_mastern:"{0} 国已会",rq_cut:"省 {0}%",rq_how:"怎么推",rq_aimed:"已定",rq_gain:"+{0}%",rq_odds:"成算 {0}%",rq_op:"好感 {0}",rq_ongoing:"正在办",rq_goschool:"遣人赴{0}求学",rq_gives:"学成可得",rq_away:"在外 {0} 人",rq_abroad:"在外求学",rq_months:"还有 {0} 月",rq_recall:"召回",rq_where:"去哪一国",rq_whom:"派谁去",rq_what:"学什么",rq_wit:"才智 {0}",rq_win:"学成 {0}%",rq_lose:"不归 {0}%",rq_bring:"也会带回{0}的想法",rq_send:"启程 · {0} 年 · 花 {1}",rq_spend:"花 {0}"},
ch:{rq_inst:"制度",rq_reform:"變法",rq_folk:"民情",rq_alien:"外制",rq_era:"時代",rq_techs:"科技",rq_study:"求學",rq_level:"第{0}等文明",rq_own:"已行",rq_do:"在推",rq_rdy:"可推",rq_hot:"阻力大",rq_lk:"未到",rq_known:"已會",rq_doing:"在研",rq_can:"可研",rq_old:"已廢 {0} 項",rq_oldless:"收起已廢",rq_for:"支 {0}",rq_against:"反 {0}",rq_years:"約 {0} 年",rq_ages:"百年以上",rq_stuck:"推不動",rq_queueing:"排隊 {0}",rq_support:"支持 {0}",rq_oppose:"反對 {0}",rq_nobody:"無人出頭",rq_tier:"{0} · {1} 階",rq_running:"{0}還在推行",rq_start:"頒詔推行",rq_force:"強推 · 激進 +{0}",rq_queue:"排在{0}之後",rq_queue0:"先排上隊",rq_unqueue:"不排了",rq_full:"隊已排滿",rq_again:"再點一下就定",rq_seeReform:"看變法進展",rq_year:"第 {0} 年 · 尚需 {1} 年",rq_yearstuck:"第 {0} 年 · 推不動",rq_push:"推行",rq_radical:"激進",rq_risk:"{0} 起事",rq_pauseleft:"停 {0} 月",rq_oppfx:"反對 {0}",rq_progfx:"推行 {0}",rq_radfx:"激進 {0}",rq_holdfx:"推行停",rq_grudge:"結怨",rq_conceded:"已讓步 {0}",rq_next:"排在後頭",rq_open:"眼下推得動的",rq_noopen:"眼下沒有推得動的制度",rq_choose:"去制度譜裡挑",rq_worst:"怨最重 {0} {1}",rq_soothe:"安撫{0}",rq_gap:"再過 {0} 便起事",rq_over:"隨時會起事",rq_gather:"已聚 {0}",rq_grief:"怨 {0}",rq_others:"{0} {1}",rq_calm:"不敢聚眾",rq_towns:"各城民心",rq_burden:"民怨 {0}",rq_nofolk:"還看不出民情",rq_contact:"在接觸 {0}",rq_good:"誰家有長處",rq_line:"過白線便學得來",rq_ready:"可採納",rq_more:"還要 {0} 年",rq_far:"相差太遠",rq_noflow:"沒有來往",rq_touch:"接觸 {0}",rq_touchyear:"每年 {0}",rq_noblefx:"貴族 怨 {0}",rq_shut:"不再接觸",rq_shunned:"已閉門不納",rq_reopen:"重開門戶",rq_see:"看這項制度",rq_rank:"天下第{0}",rq_into:"進{0}",rq_pre:"前代科技",rq_lvl:"文明第{0}等",rq_research:"在研",rq_points:"每年 +{0}",rq_aim:"主攻",rq_yearsleft:"{0} 年",rq_drive:"朝廷革新 · {0}",rq_by:"{0}倡",rq_peryear:"{0}/年",rq_top:"已是最末一個時代",rq_noresearch:"眼下沒有在研的",rq_progress:"進度",rq_need:"還差什麼、怎麼省功夫",rq_mastern:"{0} 國已會",rq_cut:"省 {0}%",rq_how:"怎麼推",rq_aimed:"已定",rq_gain:"+{0}%",rq_odds:"成算 {0}%",rq_op:"好感 {0}",rq_ongoing:"正在辦",rq_goschool:"遣人赴{0}求學",rq_gives:"學成可得",rq_away:"在外 {0} 人",rq_abroad:"在外求學",rq_months:"還有 {0} 月",rq_recall:"召回",rq_where:"去哪一國",rq_whom:"派誰去",rq_what:"學什麼",rq_wit:"才智 {0}",rq_win:"學成 {0}%",rq_lose:"不歸 {0}%",rq_bring:"也會帶回{0}的想法",rq_send:"啟程 · {0} 年 · 花 {1}",rq_spend:"花 {0}"},
en:{rq_inst:"Institutions",rq_reform:"Reform",rq_folk:"People",rq_alien:"Foreign",rq_era:"Era",rq_techs:"Technology",rq_study:"Study",rq_level:"Culture rank {0}",rq_own:"In force",rq_do:"Under way",rq_rdy:"Ready",rq_hot:"Resisted",rq_lk:"Not yet",rq_known:"Known",rq_doing:"In study",rq_can:"Open",rq_old:"{0} retired",rq_oldless:"Hide retired",rq_for:"For {0}",rq_against:"Against {0}",rq_years:"{0} years",rq_ages:"Over a century",rq_stuck:"Stalled",rq_queueing:"Queued: {0}",rq_support:"For {0}",rq_oppose:"Against {0}",rq_nobody:"No one",rq_tier:"{0} · tier {1}",rq_running:"{0} still under way",rq_start:"Proclaim it",rq_force:"Force · radical +{0}",rq_queue:"Queue after {0}",rq_queue0:"Queue it",rq_unqueue:"Leave the queue",rq_full:"Queue is full",rq_again:"Tap again to decide",rq_seeReform:"See progress",rq_year:"Year {0} · {1} to go",rq_yearstuck:"Year {0} · stalled",rq_push:"Progress",rq_radical:"Radical",rq_risk:"Revolt {0}",rq_pauseleft:"Held {0} mo",rq_oppfx:"Opposition {0}",rq_progfx:"Progress {0}",rq_radfx:"Radical {0}",rq_holdfx:"On hold",rq_grudge:"A grudge",rq_conceded:"Conceded {0}",rq_next:"Next in line",rq_open:"Ready to begin",rq_noopen:"Nothing can begin yet",rq_choose:"Choose from the tree",rq_worst:"Worst: {0} {1}",rq_soothe:"Soothe: {0}",rq_gap:"{0} short of revolt",rq_over:"May rise any day",rq_gather:"Gathered {0}",rq_grief:"Grievance {0}",rq_others:"{0} {1}",rq_calm:"Dispersed",rq_towns:"Town loyalty",rq_burden:"Unrest {0}",rq_nofolk:"Nothing to see yet",rq_contact:"In contact {0}",rq_good:"What others do well",rq_line:"Past the line it can be learned",rq_ready:"Adoptable",rq_more:"{0} more years",rq_far:"Too far off",rq_noflow:"No contact",rq_touch:"Contact {0}",rq_touchyear:"{0} a year",rq_noblefx:"Nobles: grievance {0}",rq_shut:"No more contact",rq_shunned:"Shut out",rq_reopen:"Reopen",rq_see:"See institution",rq_rank:"{0} in the world",rq_into:"Into the {0}",rq_pre:"Earlier techs",rq_lvl:"Culture rank {0}",rq_research:"In study",rq_points:"+{0} a year",rq_aim:"Main aim",rq_yearsleft:"{0} yr",rq_drive:"State drive · {0}",rq_by:"By {0}",rq_peryear:"{0}/yr",rq_top:"The last era",rq_noresearch:"Nothing in study",rq_progress:"Progress",rq_need:"What it needs, what helps",rq_mastern:"{0} realms know it",rq_cut:"Saves {0}%",rq_how:"How to advance it",rq_aimed:"Set",rq_gain:"+{0}%",rq_odds:"{0}% odds",rq_op:"Opinion {0}",rq_ongoing:"Under way",rq_goschool:"Send someone to {0}",rq_gives:"It brings",rq_away:"{0} abroad",rq_abroad:"Studying abroad",rq_months:"{0} months left",rq_recall:"Recall",rq_where:"Where to",rq_whom:"Whom to send",rq_what:"What to learn",rq_wit:"Wit {0}",rq_win:"Success {0}%",rq_lose:"Stays {0}%",rq_bring:"Also brings home {0}",rq_send:"Set out · {0} yr · {1}",rq_spend:"costs {0}"}
};for(var l in A)for(var k in A[l])EC.T[l][k]=A[l][k]})();

var css=document.createElement("style");css.textContent=
".rq-t{position:relative;overflow:auto;-webkit-overflow-scrolling:touch;overscroll-behavior:contain;background:linear-gradient(#1b1d17,#22251c);border:2px solid #0f0d0a;outline:2px solid #7a6132;outline-offset:-4px;margin-bottom:6px}.rq-in{position:relative}.rq-in svg{position:absolute;left:0;top:0;width:100%;height:100%}"+
".rq-l{position:sticky;top:0;z-index:3;display:flex;background:#2a2c22;border-bottom:2px solid #0f0d0a;color:#E8BC55;font-size:14px}.rq-l span{flex:1;display:flex;align-items:center;justify-content:center;gap:4px;height:28px;white-space:nowrap}"+
"#app .rq-n,.rq-n{position:absolute;margin:0;padding:3px 2px;box-sizing:border-box;height:62px;min-height:0;clip-path:none;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 2px #4d5243;display:flex;flex-direction:column;align-items:center;justify-content:center;font-size:13.5px;line-height:1.12;gap:1px;color:#8d9690;overflow:hidden}.rq-n span{display:block;max-width:100%;max-height:31px;overflow:hidden;text-align:center;overflow-wrap:anywhere}"+
".rq-n.own{box-shadow:inset 0 0 0 2px #b08a3e!important;background:#2c2717!important;color:#e9d9ab!important}.rq-n.rdy{box-shadow:inset 0 0 0 2px #7DB86A!important;background:#1f2a1c!important;color:#dfe9d0!important}.rq-n.hot{box-shadow:inset 0 0 0 2px #D0604C!important;background:#2e1b17!important;color:#f0cfc4!important}.rq-n.do{box-shadow:inset 0 0 0 2px #8FB8BC!important;background:#1b2a2e!important;color:#dcecee!important;padding-bottom:8px!important}.rq-n.lk>img{filter:grayscale(1) brightness(.5)}.rq-n.old{opacity:.5}.rq-n.sel{outline:3px solid #ffefc4;outline-offset:1px;z-index:2;overflow:visible}"+
".rq-n i{position:absolute;left:6px;right:6px;bottom:5px;height:4px;background:#12130f}.rq-n i b{display:block;height:100%;background:#8FB8BC}.rq-n u{position:absolute;right:4px;top:4px;width:7px;height:7px;background:#E8BC55}"+
".rq-g{display:flex;justify-content:center;flex-wrap:wrap;gap:4px 12px;font-size:12.5px;color:var(--mute);margin-bottom:7px}.rq-g i{display:inline-block;width:11px;height:11px;margin-right:4px;vertical-align:-1px}"+
".rq-m{position:relative;flex:1;min-width:30px;height:14px;background:#12130f;border:2px solid #0f0d0a}.rq-m i{position:absolute;left:0;top:0;bottom:0}.rq-m u{position:absolute;top:-5px;bottom:-5px;width:3px;background:#ffefc4}.rq-r{display:flex;align-items:center;gap:8px;font-size:15px;margin-bottom:7px}.rq-r>.a{flex:none;min-width:34px;color:var(--mute)}.rq-r>.b{flex:none;min-width:58px;text-align:right;font-size:14px}"+
".rq-c{display:flex;align-items:center;gap:8px;font-size:15px;background:#2f332a;border:2px solid #121310;padding:6px 9px;margin-bottom:5px;width:100%;text-align:left;color:var(--ink)}#app .rq-c{margin:0 0 5px;clip-path:none;min-height:0;box-shadow:none}.rq-c>b{flex:none;width:13px;height:13px;border:2px solid #120c08;background:#12130f}.rq-c>b.y{background:#7DB86A}.rq-c>b.o{background:#E8BC55}.rq-c>.e{margin-left:auto;flex:none;font-size:14px}.rq-c>span:not(.e){min-width:0}"+
".rq-w{padding:7px 4px!important}.rq-w .h{text-align:center;font-size:15px;margin-bottom:5px}.rq-w .f{display:flex;justify-content:space-around;gap:3px}.rq-w .f>div{flex:1;min-width:0;text-align:center;font-size:13.5px;line-height:1.25}.rq-w .f span{display:block;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.rq-w .ps-face{display:inline-block!important}"+
".rq-x{display:flex;height:12px;border:2px solid #0f0d0a;margin-bottom:8px}.rq-x i{height:100%}.rq-p{display:flex;align-items:center;gap:7px;font-size:14.5px;flex-wrap:wrap}.rq-p span{display:inline-flex;align-items:center;gap:5px}"+
".rq-e{display:flex;padding:10px 3px 8px!important}.rq-e>div{flex:1;min-width:0;position:relative;text-align:center;font-size:13px;line-height:1.2;color:#7d8377}.rq-e b{position:relative;z-index:1;display:flex;width:40px;height:40px;margin:0 auto 4px;align-items:center;justify-content:center;background:#1d1f19;border:3px solid #4d5243;box-sizing:border-box}.rq-e s{position:absolute;left:-50%;top:18px;width:100%;height:4px;background:#3a3e33}.rq-e .p{color:#b9bfae}.rq-e .p b{border-color:#b08a3e}.rq-e .p s,.rq-e .on s{background:#b08a3e}.rq-e .on{color:#ffefc4}.rq-e .on b{border-color:#ffefc4}.rq-e .n b img{filter:grayscale(1) brightness(.6)}"+
".rq-h{position:relative;height:150px;background:linear-gradient(#1b1d17,#22251c);border:2px solid #0f0d0a;outline:2px solid #7a6132;outline-offset:-4px;margin-bottom:8px}.rq-h svg{position:absolute;inset:0;width:100%;height:100%}.rq-h .rq-n{width:27%}"+
".rq-a>button{min-height:96px!important}.rq-a .flag{width:40px}.rq-a small{max-width:100%;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.rq-d{font-size:14px;color:var(--soft);line-height:1.5}.dq .rq-b{margin:0!important}";
document.head.appendChild(css);

var BLUE="#8FB8BC",GREEN="#7DB86A",GOLD="#E8BC55",RED="#D0604C";
var ERAS=["","axe","houses","ding","sword","temple","fire","locomotive","bulb","phone","atom","rocket"];
// 各页自己记的：谱滚到哪、选了哪一格、废掉的收不收
var keep={};

function meter(v,color,mark){var m=el("div","rq-m"),i=el("i");i.style.cssText="width:"+Math.max(0,Math.min(100,v))+"%;background:"+color;m.appendChild(i);if(mark!=null){var u=el("u");u.style.left="calc("+Math.max(0,Math.min(100,mark))+"% - 1px)";m.appendChild(u)}return m}
function line(a,v,color,mark,b,cls){var r=el("div","rq-r");r.appendChild(el("span","a",a));r.appendChild(meter(v,color,mark));if(b!=null)r.appendChild(el("span","b "+(cls||""),b));return r}
function heat(v,mark){return v>=mark*.8?RED:v>=mark*.45?GOLD:GREEN}
function check(x){
  var b=x.open?button("rq-c",function(){go("rf:"+x.open,true)}):el("div","rq-c");b.appendChild(el("b",x.ok?"y":""));b.appendChild(el("span",null,x.t));b.appendChild(el("span","e "+(x.ok?"ps-gr":x.b?"sub":"ps-go"),x.v+(x.open&&!x.ok?" ›":"")));return b;
}
function hint(text){return el("div","dq-hint",text)}
// 一样办法：点一下亮，再点一下发；办不成的写明缘由
function act(box,key,icon,x,fxs,fn){
  var hot=D.armed(key);
  box.appendChild(row(sic(icon,24),x.n,x.off||(hot?t("rq_again"):null),parts(fxs),function(){if(x.off){EC.toast(x.n+"："+x.off,true);return}D.twice(key,fn)},(hot||x.on?"on":"")+(x.off?" no":"")));
}
function cost(v,yearly){return v?[t("rq_spend",EC.short(v))+(yearly?t("rq_peryear",""):""),"ps-go"]:null}
function state(d,bg,who,mood,say,x,w){var s=D.stage(d,bg);K.figure(s,who.look,who.kin,x||"50%",w||150);D.speak(s,who.name,who.title,mood,say);return s}
function yearsText(y){return y<0?t("rq_stuck"):y>99?t("rq_ages"):t("rq_years",y)}
function left(y){return y>99?t("rq_ages"):t("rq_yearsleft",y)}
// 名次、等第：中文写汉字，英文写数字
function nth(n){return EC.lang()!=="en"&&n>=1&&n<=10?"一二三四五六七八九十".charAt(n-1):n}

// ───── 谱：几门各一列从上往下长，前置在上头 ─────
var ROW=84,TOP=8;
function layout(nodes,lanes){
  var at={},next={},most=0;lanes.forEach(function(l){next[l.id]=0});
  nodes.forEach(function(x){var r=next[x.l]||0;x.r.forEach(function(p){if(at[p])r=Math.max(r,at[p].r+1)});at[x.id]={c:lanes.map(function(l){return l.id}).indexOf(x.l),r:r,x:x};next[x.l]=r+1;most=Math.max(most,r+1)});
  return{at:at,rows:most};
}
function tree(key,nodes,lanes,sel,wide,height,pickNode,queue){
  var k=keep[key]||(keep[key]={}),n=lanes.length,L=layout(nodes,lanes),H=TOP*2+L.rows*ROW,NS="http://www.w3.org/2000/svg";
  var out=el("div","rq-t"),lh=el("div","rq-l"),inn=el("div","rq-in"),svg=document.createElementNS(NS,"svg");out.style.height=height;out.setAttribute("data-tree",key);if(wide){lh.style.width=inn.style.width=wide+"px"}
  lanes.forEach(function(l){var s=el("span");s.appendChild(sic(l.i,18));s.appendChild(document.createTextNode(l.n));lh.appendChild(s)});out.appendChild(lh);
  inn.style.height=H+"px";svg.setAttribute("viewBox","0 0 "+n*100+" "+H);svg.setAttribute("preserveAspectRatio","none");
  function wire(pts,color,w){var e=document.createElementNS(NS,"polyline");e.setAttribute("points",pts);e.setAttribute("fill","none");e.setAttribute("stroke",color);e.setAttribute("stroke-width",w);e.setAttribute("vector-effect","non-scaling-stroke");svg.appendChild(e)}
  var wires=[];
  nodes.forEach(function(x){var b=L.at[x.id];x.r.forEach(function(p){var a=L.at[p];if(!a)return;
    var x1=a.c*100+50,y1=TOP+a.r*ROW+62,x2=b.c*100+50,y2=TOP+b.r*ROW,ok=a.x.s==="own"||a.x.s==="old",mid=y2-11;
    wires.push([a.c===b.c&&b.r===a.r+1?x1+","+y1+" "+x2+","+y2:x1+","+y1+" "+x1+","+(y1+9)+" "+(b.c>a.c||a.c===b.c&&a.c===0?a.c*100+99:a.c*100+1)+","+(y1+9)+" "+(b.c>a.c||a.c===b.c&&a.c===0?a.c*100+99:a.c*100+1)+","+mid+" "+x2+","+mid+" "+x2+","+y2,ok?"#b08a3e":"#4d5243",ok])})});
  wires.sort(function(a,b){return a[2]-b[2]}).forEach(function(q){wire(q[0],"#0b0c09",5);wire(q[0],q[1],2)});inn.appendChild(svg);
  nodes.forEach(function(x){var a=L.at[x.id],b=button("rq-n "+x.s+(x.id===sel?" sel":""),function(){pickNode(x)});
    b.style.left=(a.c+.05)*100/n+"%";b.style.width=90/n+"%";b.style.top=TOP+a.r*ROW+"px";b.appendChild(sic(x.i,x.n.length>20||x.s==="do"&&x.n.length>9?15:24));var nm=el("span",null,x.n);if(x.n.length>5)nm.style.cssText="font-size:"+(x.n.length>20?10.5:x.n.length>14?11:12)+"px;line-height:1.1;max-height:"+(x.n.length>20?36:34)+"px";b.appendChild(nm);
    if(x.s==="do"){var i=el("i"),f=el("b");f.style.width=(x.p||0)+"%";i.appendChild(f);b.appendChild(i)}if(queue&&queue[x.id])b.appendChild(el("u"));inn.appendChild(b)});
  out.appendChild(inn);out.onscroll=function(){k.x=out.scrollLeft;k.y=out.scrollTop};
  // 头一回打开：滚到在推的、推得动的那里
  var f=nodes.filter(function(x){return x.s==="do"})[0]||nodes.filter(function(x){return x.id===sel})[0]||nodes.filter(function(x){return x.s==="rdy"})[0]||nodes.filter(function(x){return x.s==="own"}).pop();
  if(k.y==null&&f){k.y=Math.max(0,TOP+L.at[f.id].r*ROW-110);k.x=wide?Math.max(0,L.at[f.id].c*wide/n-120):0}
  return out;
}
function legend(box,list){var g=el("div","rq-g");list.forEach(function(q){var s=el("span"),i=el("i");i.style.background=q[0];s.appendChild(i);s.appendChild(document.createTextNode(t(q[1])));g.appendChild(s)});box.appendChild(g)}

// ───── ① 制度谱 ─────
function pageInst(box,d){
  var p=D.pick(),old=d.nodes.filter(function(x){return x.s==="old"}),list=p.old?d.nodes:d.nodes.filter(function(x){return x.s!=="old"}),q={};d.queue.forEach(function(x){q[x.id]=1});
  list.forEach(function(x){if(x.s==="do"&&d.active)x.p=d.active.p});
  var sel=list.filter(function(x){return x.id===p.sel})[0]||(d.active?null:list.filter(function(x){return x.s==="rdy"}).sort(function(a,b){return b.sup-b.opp-a.sup+a.opp})[0]||list.filter(function(x){return x.s==="hot"})[0])||null;
  if(d.off)box.appendChild(hint(d.off));
  box.appendChild(tree("inst",list,d.lanes,sel&&sel.id,0,"max(230px,calc(100vh - 462px))",function(x){if(p.sel===x.id)go("rf:node:"+x.id,true);else{p.sel=x.id;D.draw()}},q));
  legend(box,[["#b08a3e","rq_own"],[BLUE,"rq_do"],[GREEN,"rq_rdy"],[RED,"rq_hot"],["#4d5243","rq_lk"]]);
  if(sel&&sel.s!=="do")box.appendChild(row(sic(sel.i,24),sel.n,null,parts(sel.sup!=null?[[t("rq_for",sel.sup),"ps-gr"],[t("rq_against",sel.opp),"ps-re"],[yearsText(sel.y)+" ›","ps-go"]]:[[t("rq_"+(sel.s==="own"?"own":"lk"))+" ›",sel.s==="own"?"ps-go":""]]),function(){go("rf:node:"+sel.id,true)},"on"));
  if(d.active)box.appendChild(row(sic(d.active.i,24),d.active.n,null,parts([[d.active.stage,""],[d.active.p+"% ›","ps-go"]]),function(){go("rf:reform")}));
  if(d.queue.length)box.appendChild(sub(t("rq_queueing",d.queue.map(function(x){return x.n}).join(" → "))));
  if(old.length){var b=button("act",function(){p.old=!p.old;D.draw()});b.textContent=p.old?t("rq_oldless"):t("rq_old",old.length);css2(b,"margin-top:6px;font-size:14px;min-height:34px");box.appendChild(b)}
}

// ───── ② 一项制度 ─────
function camp(list,title,color){
  var c=el("div","ps-c rq-w"),h=el("div","h",title),f=el("div","f");h.style.color=color;c.appendChild(h);
  list.forEach(function(x){var i=el("div");if(x.look)i.appendChild(face(x.look,x.kin));else{var w=el("span","ps-face");w.style.cssText="display:inline-flex!important;align-items:center;justify-content:center";w.appendChild(sic("compass",26));i.appendChild(w)}i.appendChild(el("span",null,x.n));var v=el("span",null,"+"+x.v);v.style.color=color;i.appendChild(v);f.appendChild(i)});
  if(!list.length)f.appendChild(sub(t("rq_nobody"),"c"));c.appendChild(f);return c;
}
function pageNode(box,d){
  box.appendChild(state(d,"study",d.who,d.mood,d.say));
  var c=el("div","ps-c"),s=el("div","rq-p");
  function chip(x,cls){var q=el("span",cls);q.appendChild(sic(x.i,20));q.appendChild(document.createTextNode(x.n));return q}
  if(d.replaces.length){d.replaces.slice(0,2).forEach(function(x){s.appendChild(chip(x,"sub"))});s.appendChild(el("span","ps-go","›"));s.appendChild(chip(d,"ps-go"));c.appendChild(s)}
  c.appendChild(css2(el("div","rq-d",d.desc),d.replaces.length?"margin-top:5px":""));box.appendChild(c);
  var settled=d.state==="own"||d.state==="old";
  if(!settled){
    var two=el("div","dq-2");two.appendChild(camp(d["for"],t("rq_support",d.sup),GREEN));two.appendChild(camp(d.against,t("rq_oppose",d.opp),RED));box.appendChild(two);
    var x=el("div","rq-x"),a=el("i"),b=el("i"),all=Math.max(1,d.sup+d.opp);a.style.cssText="width:"+d.sup/all*100+"%;background:"+GREEN;b.style.cssText="flex:1;background:"+RED;x.appendChild(a);x.appendChild(b);box.appendChild(x);
    d.checks.forEach(function(q){box.appendChild(check(q))});
    if(d.after)box.appendChild(check({t:t("rq_running",d.after.n),ok:false,v:yearsText(d.after.y),open:"reform"}));
  }
  if(settled)return;
  if(d.state==="do"){var g=button("ps-btn w",function(){go("rf:reform")});g.textContent=t("rq_seeReform");foot(box,g);return}
  if(d.bar){foot(box,hint(d.off));return}
  if(d.off&&!d.queued)box.appendChild(hint(d.off));
  var f=el("div","dq-2"),list=[];
  function btn(key,text,cls,fn){var hot=key&&D.armed(key),b=button("ps-btn w rq-b "+cls,function(){if(key)D.twice(key,fn);else{b.disabled=true;fn()}});b.textContent=hot?t("rq_again"):text;f.appendChild(b);list.push(b);return b}
  if(d.force!=null&&!d.after)btn("force",t("rq_force",d.force),"k",function(){D.send("ref:force",d.id,null,d.n)});
  if(d.queued)btn(null,t("rq_unqueue"),"k",function(){D.send("ref:queue",d.id,null,d.n)});
  else if(d.after||d.off){var b=btn(null,d.full?t("rq_full"):d.after?t("rq_queue",d.after.n):t("rq_queue0"),d.off?"k":"",function(){D.send("ref:queue",d.id,null,d.n)});b.disabled=d.full}
  if(!d.off&&!d.after)btn("start",t("rq_start")+" · "+yearsText(d.years),"",function(){D.send("ref:start",d.id,null,d.n)});
  if(list.length===1)f.style.gridTemplateColumns="1fr";foot(box,f);
}

// ───── ③ 变法 ─────
function pageReform(box,d){
  if(d.off)box.appendChild(hint(d.off));
  var x=d.item;
  if(x){
    var st=el("div","dq-st");d.stages.forEach(function(n,i){st.appendChild(el("div",i===x.stage?"on":i<x.stage?"p":"",n))});box.appendChild(st);
    box.appendChild(line(t("rq_push"),x.p,BLUE,null,x.pause?t("rq_pauseleft",x.pause):x.p+"%",x.pause?"ps-go":""));
    box.appendChild(line(t("rq_radical"),x.rad,heat(x.rad,x.mark),x.empire?x.mark:null,x.empire?t("rq_risk",x.mark):String(x.rad),x.empire&&x.rad>=x.mark*.8?"ps-re":"sub"));
  }
  box.appendChild(state(d,x?"throne":"study",d.who,d.mood,d.say));
  if(x){
    d.tactics.forEach(function(a){
      act(box,"t:"+a.id,a.i,{n:a.n+(a.target?" · "+a.target:""),off:a.off},[cost(a.cost),a.opp?[t("rq_oppfx","−"+a.opp),"ps-gr"]:null,a.prog?[t("rq_progfx",signed(a.prog)),"ps-gr"]:null,a.rad?[t("rq_radfx",signed(a.rad)),a.rad<0?"ps-gr":"ps-re"]:null,a.pause?[t("rq_holdfx"),""]:null,a.grudge?[t("rq_grudge"),"ps-re"]:null],function(){D.send("ref:tactic",a.id,null,a.n)});
    });
    box.appendChild(row(sic(x.i,24),x.n,x.concede?t("rq_conceded",x.concede):null,parts([[t("rq_for",x.sup),"ps-gr"],[t("rq_against",x.opp),"ps-re"],["›",""]]),function(){go("rf:node:"+x.id,true)}));
  }else{
    box.appendChild(head("edict",t("rq_open")));if(!d.open.length)box.appendChild(sub(t("rq_noopen"),"c"));
    d.open.forEach(function(q){box.appendChild(row(sic(q.i,24),q.n,null,parts([[t("rq_for",q.sup),"ps-gr"],[t("rq_against",q.opp),"ps-re"],["›",""]]),function(){go("rf:node:"+q.id,true)}))});
    var b=button("ps-btn w",function(){go("rf:inst")});b.textContent=t("rq_choose");box.appendChild(b);
  }
  if(d.queue.length){box.appendChild(head("calendar",t("rq_next")));d.queue.forEach(function(q){box.appendChild(row(sic(q.i,22),q.n,null,"›",function(){go("rf:node:"+q.id,true)}))})}
}

// ───── ④ 民情 ─────
function pageFolk(box,d){
  if(d.off)box.appendChild(hint(d.off));
  if(!d.who){box.appendChild(sub(t("rq_nofolk"),"c"));return}
  var s=state(d,"village",d.who,d.mood,d.say);box.appendChild(s);
  if(d.towns){
    box.appendChild(head("city",t("rq_towns"),t("rq_burden",d.burden)));
    d.towns.forEach(function(x){box.appendChild(line(x.n,50+x.v/2,x.v>=30?GREEN:x.v>=0?GOLD:RED,null,signed(x.v),tone(x.v)))});return;
  }
  d.rows.forEach(function(x){
    var b=button("ps-op"+(x.id===d.pick?" on":""),function(){go("rf:folk:"+x.id)}),l=el("div","ps-l");css2(b,"padding:4px 9px");
    l.appendChild(css2(face(x.look,x.kin),"flex:none"));l.appendChild(css2(el("span",null,x.n),"flex:none;width:"+(EC.lang()==="en"?86:48)+"px;overflow:hidden;white-space:nowrap;text-overflow:ellipsis"));l.appendChild(meter(x.v,heat(x.v,d.mark),d.mark));
    l.appendChild(css2(el("span",x.v>=d.mark*.8?"ps-re":"sub",x.why||""),"flex:none;width:104px;text-align:right;font-size:13px;overflow:hidden;white-space:nowrap;text-overflow:ellipsis"));b.appendChild(l);box.appendChild(b);
  });
  var cur=d.rows.filter(function(x){return x.id===d.pick})[0],gap=d.mark-cur.v;
  box.appendChild(head("hands",t("rq_soothe",d.pickName),d.gather?t("rq_gather",d.gather):gap>0?t("rq_gap",Math.round(gap)):t("rq_over")));
  d.acts.forEach(function(a){act(box,"s:"+a.id,a.i,a,[cost(a.cost),a.calm?[t("rq_calm"),"ps-gr"]:null,[t("rq_grief",signed(a.v)),a.v<0?"ps-gr":"ps-re"]].concat(a.others.map(function(o){return[t("rq_others",o[0],signed(o[1])),o[1]<0?"ps-gr":"ps-re"]})),function(){D.send("ref:soothe",d.pick,a.id,a.n)})});
}

// ───── ⑤ 外制 ─────
function pageAlien(box,d){
  if(d.off)box.appendChild(hint(d.off));
  box.appendChild(state(d,"throne",d.who,d.mood,d.say));
  if(d.rows.length)box.appendChild(head("globe",t("rq_good"),t("rq_line")));
  d.rows.forEach(function(x){
    var b=button("ps-op"+(x.id===d.pick?" on":""),function(){go("rf:alien:"+x.id)}),l=el("div","ps-l");css2(b,"padding:5px 9px");l.appendChild(css2(x.flag?flag(x):sic(x.i,26),"flex:none;width:30px"));
    var n=el("span",null,x.n);n.appendChild(css2(el("span","sub",[x.src,x.tie].filter(Boolean).join(" · ")),"white-space:nowrap;overflow:hidden;text-overflow:ellipsis"));l.appendChild(css2(n,"flex:none;width:138px;line-height:1.25;overflow:hidden"));l.appendChild(meter(x.v/Math.max(1,x.mark)*70,x.v>=x.mark?GREEN:GOLD,70));
    l.appendChild(css2(el("span",x.ok?"ps-gr":"sub",x.ok?t("rq_ready"):x.far?t("rq_far"):x.left<0?t("rq_noflow"):t("rq_more",x.left)),"flex:none;width:72px;text-align:right;font-size:13px"));b.appendChild(l);box.appendChild(b);
  });
  if(d.pick){
    box.appendChild(head(d.rows.filter(function(x){return x.id===d.pick})[0].i,d.pickName));box.appendChild(css2(el("div","rq-d",d.desc),"margin-bottom:7px"));
    d.acts.forEach(function(a){act(box,"x:"+a.id,a.i,a,a.id==="adopt"?[[yearsText(a.y),"ps-go"]]:a.id==="shun"?[a.v?[t("rq_noblefx","−"+a.v),"ps-gr"]:null,[t("rq_shut"),"ps-re"]]:[cost(a.cost,a.id==="observe"),[a.id==="observe"?t("rq_touchyear","+"+a.v):t("rq_touch","+"+a.v),"ps-gr"]],function(){D.send("ref:"+a.id,d.pick,null,a.n)})});
    box.appendChild(row(sic("edict",22),t("rq_see"),null,"›",function(){go("rf:node:"+d.pick,true)}));
  }
  if(d.shunned.length){box.appendChild(head("lock",t("rq_shunned")));d.shunned.forEach(function(x){var key="open"+x.id;box.appendChild(row(sic(x.i,22),x.n,D.armed(key)?t("rq_again"):null,t("rq_reopen"),function(){D.twice(key,function(){D.send("ref:open",x.id,null,x.n)})},D.armed(key)?"on":""))})}
}

// ───── ⑥ 时代 ─────
function pageEra(box,d){
  if(d.none){box.appendChild(sub(d.none,"c"));return}
  var e=el("div","ps-c rq-e");d.eras.forEach(function(x,i){var c=el("div",x.t<d.tier?"p":x.t===d.tier?"on":"n"),b=el("b");if(i)c.appendChild(el("s"));b.appendChild(sic(ERAS[x.t]||"bulb",24));c.appendChild(b);c.appendChild(document.createTextNode(x.n.replace(/(时代|時代| Era| Age)$/,"")));e.appendChild(c)});box.appendChild(e);
  box.appendChild(state(d,"forge",d.who,d.mood,d.say));
  if(d.next){
    box.appendChild(head("fire",t("rq_into",d.next.n)));d.next.techs.forEach(function(x){box.appendChild(check({t:x.n,ok:x.s==="own",v:x.s==="own"?t("rq_known"):x.p+"%",open:"tech:"+x.id}))});
    var two=el("div","dq-2");two.appendChild(check({t:t("rq_pre"),ok:d.next.have>=d.next.need,v:d.next.have+" / "+d.next.need}));two.appendChild(check({t:t("rq_lvl",nth(d.next.level)),ok:d.next.levelOk,v:""}));box.appendChild(two);
  }else box.appendChild(sub(t("rq_top"),"c"));
  box.appendChild(head("furnace",t("rq_research"),t("rq_points",d.points)));if(!d.research.length)box.appendChild(sub(t("rq_noresearch"),"c"));
  d.research.forEach(function(x){
    var b=button("ps-op"+(x.aim?" on":""),function(){go("rf:tech:"+x.id,true)}),l=el("div","ps-l");l.appendChild(css2(sic(x.i,24),"flex:none"));l.appendChild(css2(el("span",null,x.n),"flex:none;width:92px;line-height:1.2"));l.appendChild(meter(x.p,BLUE));
    var r=css2(el("span","sub"),"flex:none;width:84px;text-align:right;font-size:13.5px");if(x.aim)r.appendChild(el("span","ps-go",t("rq_aim")+" "));r.appendChild(document.createTextNode(x.y<0?x.p+"%":left(x.y)));l.appendChild(r);b.appendChild(l);box.appendChild(b);
  });
  if(d.drive)box.appendChild(row(sic("cash_coins",24),t("rq_drive",d.drive.n),null,parts([[t("rq_by",d.drive.by),""],["−"+t("rq_peryear",EC.short(d.drive.cost)),"ps-go"],["›",""]]),function(){go("rf:tech:"+d.drive.id,true)}));
}

// ───── 科技谱 ─────
function pageTechs(box,d){
  if(d.none){box.appendChild(sub(d.none,"c"));return}
  var p=D.pick(),sel=d.nodes.filter(function(x){return x.id===p.sel})[0]||d.nodes.filter(function(x){return d.research.length&&x.id===d.research[0].id})[0]||d.nodes.filter(function(x){return x.s==="rdy"})[0]||null;
  box.appendChild(tree("techs",d.nodes,d.lanes,sel&&sel.id,564,"max(250px,calc(100vh - 434px))",function(x){if(p.sel===x.id)go("rf:tech:"+x.id,true);else{p.sel=x.id;D.draw()}}));
  legend(box,[["#b08a3e","rq_known"],[BLUE,"rq_doing"],[GREEN,"rq_can"],["#4d5243","rq_lk"]]);
  if(sel)box.appendChild(row(sic(sel.i,24),sel.n,null,parts([[t(sel.s==="own"?"rq_known":sel.s==="do"?"rq_doing":sel.s==="rdy"?"rq_can":"rq_lk"),""],[(sel.s==="own"?"":sel.p+"% ")+"›","ps-go"]]),function(){go("rf:tech:"+sel.id,true)},"on"));
  d.research.filter(function(x){return!sel||x.id!==sel.id}).forEach(function(x){box.appendChild(row(sic(x.i,24),x.n,null,parts([x.aim?[t("rq_aim"),"ps-go"]:null,[x.p+"% ›",""]]),function(){go("rf:tech:"+x.id,true)}))});
}

// ───── ⑦ 一项科技 ─────
function pageTech(box,d){
  if(d.none){box.appendChild(sub(d.none,"c"));return}
  var NS="http://www.w3.org/2000/svg",h=el("div","rq-h"),svg=document.createElementNS(NS,"svg");svg.setAttribute("viewBox","0 0 300 150");svg.setAttribute("preserveAspectRatio","none");
  function spots(n){var gap=n===2?68:46;return Array.apply(null,{length:n}).map(function(_,i){return 75+(i-(n-1)/2)*gap})}
  function wire(pts,ok){[["#0b0c09",5],[ok?"#b08a3e":"#4d5243",2]].forEach(function(q){var e=document.createElementNS(NS,"polyline");e.setAttribute("points",pts);e.setAttribute("fill","none");e.setAttribute("stroke",q[0]);e.setAttribute("stroke-width",q[1]);e.setAttribute("vector-effect","non-scaling-stroke");svg.appendChild(e)})}
  var boxes=[];
  function put(x,left,y,n,self){var b=button("rq-n "+x.s+(self?" sel":""),function(){if(!self)go("rf:tech:"+x.id,true)});b.style.left=left+"%";var ht=n>2?42:n>1?58:62;b.style.height=ht+"px";b.style.top=y-ht/2+"px";if(n<3)b.appendChild(sic(x.i,24));b.appendChild(el("span",null,x.n));if(x.s==="do"){var i=el("i"),f=el("b");f.style.width=x.p+"%";i.appendChild(f);b.appendChild(i)}boxes.push(b)}
  var L=spots(d.pre.length),R=spots(d.post.length);
  d.pre.forEach(function(x,i){wire("93,"+L[i]+" 101,"+L[i]+" 101,75 110,75",x.s==="own");put(x,3.5,L[i],d.pre.length)});d.post.forEach(function(x,i){wire("191,75 199,75 199,"+R[i]+" 208,"+R[i],d.s==="own");put(x,69.5,R[i],d.post.length)});put(d,36.5,75,1,true);
  h.appendChild(svg);boxes.forEach(function(b){h.appendChild(b)});box.appendChild(h);
  if(d.s!=="own")box.appendChild(line(t("rq_progress"),d.p,BLUE,null,d.p+"%"+(d.s==="do"&&d.y>0?" · "+left(d.y):"")));
  var c=el("div","ps-c");c.appendChild(el("div","rq-d",d.desc));if(d.gives.length){var g=el("div","ps-more"),f=el("div","ps-fx");f.appendChild(el("em",null,t("rq_gives")));d.gives.forEach(function(x){f.appendChild(el("span","ps-go",x))});g.appendChild(f);c.appendChild(g)}box.appendChild(c);
  if(d.checks.length||d.masters)box.appendChild(head("bulb",t("rq_need")));d.checks.forEach(function(x){box.appendChild(check(x))});
  if(d.masters){var m=el("div","rq-c");d.masters.flags.forEach(function(x){var q=flag(x);q.title=x.name;m.appendChild(css2(q,"width:28px;flex:none"))});m.appendChild(el("span",null,t("rq_mastern",d.masters.n)));m.appendChild(el("span","e ps-gr",t("rq_cut",d.masters.cut)));box.appendChild(m)}
  if(!d.acts)return;
  box.appendChild(head("furnace",t("rq_how")));
  d.acts.forEach(function(a){act(box,"k:"+a.id,a.i,a,[cost(a.cost,a.yearly),a.on?[t(a.id==="drive"?"rq_ongoing":"rq_aimed"),"ps-go"]:null,a.odds!=null?[t("rq_odds",a.odds),"ps-go"]:null,a.gain?[t("rq_gain",a.gain),"ps-gr"]:null,a.op?[t("rq_op",signed(a.op)),"ps-re"]:null,a.by?[t("rq_by",a.by),""]:null],function(){D.send("ref:"+a.id,d.id,null,a.n)})});
  if(d.school){var b=button("ps-btn w",function(){go("rf:study:"+d.school.id+"::"+d.id,true)});b.textContent=t("rq_goschool",d.school.n)+" ›";foot(box,b)}
}

// ───── ⑧ 求学 ─────
function pageStudy(box,d){
  if(d.none){box.appendChild(sub(d.none,"c"));return}
  box.appendChild(state(d,"dock",d.who,d.mood,d.say,"24%"));
  function move(h,p,k){go("rf:study:"+h+":"+p+":"+k)}
  if(d.host){
    box.appendChild(head("globe",t("rq_where")));var a=el("div","dq-ag three rq-a");
    d.hosts.forEach(function(x){var b=button(x.id===d.host?"on":"",function(){move(x.id,d.person,"")});b.appendChild(flag(x));b.appendChild(el("span",null,x.n));b.appendChild(el("small","ps-go",x.era));b.appendChild(el("small",tone(x.op),t("rq_op",signed(x.op))));a.appendChild(b)});box.appendChild(a);
    box.appendChild(head("people",t("rq_whom")));a=el("div","dq-ag three rq-a");
    d.people.forEach(function(x){var b=button(x.id===d.person?"on":"",function(){move(d.host,x.id,d.tech)});b.appendChild(face(x.look,x.kin));b.appendChild(el("span",null,x.n));b.appendChild(el("small","ps-go",t("rq_wit",x.wit)));if(x.idea)b.appendChild(el("small","sub",x.idea));a.appendChild(b)});box.appendChild(a);
    box.appendChild(head("bulb",t("rq_what")));var s=el("div","dq-strip");d.techs.forEach(function(x){var b=button(x.id===d.tech?"on":"",function(){move(d.host,d.person,x.id)});b.appendChild(sic(x.i,20));b.appendChild(el("span",null,x.n));s.appendChild(b)});box.appendChild(s);
    var h=el("div","dq-hint ps-l");h.appendChild(el("span","ps-grow",t("rq_bring",d.idea)));h.appendChild(el("span","ps-gr",t("rq_win",d.odds)));h.appendChild(el("span","ps-re",t("rq_lose",d.stay)));box.appendChild(h);
  }
  if(d.away.length){
    box.appendChild(head("envoy",t("rq_abroad"),d.away.length+" / "+d.max));
    d.away.forEach(function(x){var key="back"+x.id,b=row(css2(face(x.look,x.kin),"flex:none"),x.n+" · "+x.tech,D.armed(key)?t("rq_again"):x.at,parts([[t("rq_months",x.left),""],[t("rq_recall"),"ps-go"]]),function(){D.twice(key,function(){D.send("ref:recall",x.id,null,x.n)})},D.armed(key)?"on":""),m=meter(x.p,BLUE);m.style.cssText="height:8px;margin-top:5px";b.appendChild(m);box.appendChild(b)});
  }
  if(!d.host)return;
  if(d.off){foot(box,hint(d.off));return}
  var g=button("ps-btn w",function(){g.disabled=true;D.send("ref:study",d.host,d.person+":"+d.tech,d.techName)});g.textContent=t("rq_send",d.years,EC.short(d.cost));foot(box,g);
}

// ───── 挂上去 ─────
var PAGES={inst:pageInst,node:pageNode,reform:pageReform,folk:pageFolk,alien:pageAlien,era:pageEra,techs:pageTechs,tech:pageTech,study:pageStudy};
var LAWS=["inst","reform","folk","alien"],ARTS=["era","techs","study"],ICONS={inst:"edict",reform:"sentencing",folk:"people",alien:"globe",era:"furnace",techs:"bulb",tech:"bulb",study:"envoy"},hot={};
function part(w){return w.split(":")[1]}
DIPLO.extend("rf",{
  home:function(w){return ARTS.indexOf(part(w))>=0||part(w)==="tech"?"rf:era":"rf:inst"},
  title:function(w,d){
    var k=part(w),n=t("rq_"+k),r="";if(d&&d.hot)hot=d.hot;if(d&&d.gone)d=null;
    if(k==="node"||k==="tech"){if(d&&d.n)return[d.n,k==="node"?t("rq_tier",d.branch,d.tier):d.branch+" · "+d.era,null,d.i];return["","",null,"edict"]}
    if(d&&!d.none){
      if(k==="inst")r=t("rq_level",nth(d.level));
      if(k==="reform"&&d.item){n=d.item.n;r=d.item.left<0?t("rq_yearstuck",d.item.year):t("rq_year",d.item.year,d.item.left)}
      if(k==="folk"&&d.rows)r=t("rq_worst",d.rows[0].n,d.rows[0].v);
      if(k==="alien")r=t("rq_contact",d.count);
      if(k==="era")r=t("rq_rank",nth(d.rank));if(k==="techs")r=d.era;if(k==="study")r=t("rq_away",d.away.length);
    }
    return[n,r,null,d&&d.item?d.item.i:ICONS[k]];
  },
  tabs:function(w){var k=part(w),g=LAWS.indexOf(k)>=0?LAWS:ARTS.indexOf(k)>=0?ARTS:null;return g&&g.map(function(x){return["rf:"+x,t("rq_"+x),hot[x],x===k]})},
  page:function(box,d,w){PAGES[part(w)](box,d)},
  after:function(box){var o=box.querySelector("[data-tree]");if(o){var k=keep[o.getAttribute("data-tree")],x=k.x||0,y=k.y||0;o.scrollLeft=x;o.scrollTop=y}var s=box.querySelector(".dq-strip .on");if(s)s.parentNode.scrollLeft=Math.max(0,s.offsetLeft-s.parentNode.offsetLeft-60)},
  every:function(w){var k=part(w);return k==="inst"||k==="techs"?10000:3000}
});
window.REFORM={tiles:function(){var s=EC.state();return[{icon:"edict",name:t("rq_inst"),open:"rf:inst",count:s&&s.reforms},{icon:"bulb",name:t("rq_techs"),open:"rf:era"}]}};
})();
