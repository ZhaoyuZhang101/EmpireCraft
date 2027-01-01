// 开盘模式(见 Scripts/Terminal/TerminalHost.Open)：整屏只有一张地图。金边是自己，亮着的是别的玩家，灰的没人领；点谁就对谁办事。
// 点自己征兵、派兵(点军队再点去处)；交战的点开"议和"是一张战争结算，两边各放什么摆在天平上。别人递来的话只在顶上提一句，点开才看。
// 参考稿 Tasks/ui-mockups/phone-open-map.png。借 index.html 露出的 window.EC；这边露出 window.OPENMODE 给 index.html 调
(function(){
"use strict";
var EC=window.EC,el=EC.el,t=EC.t,sic=EC.sic,$=function(id){return document.getElementById(id)};
(function(){var A={
cz:{om_war:"开战",om_ally:"结盟",om_unally:"背盟",om_rise:"起兵",om_sure:"再点一下",om_peace:"议和",om_quit:"退兵",om_yes:"应下",
om_no:"回绝",n_took:"已执掌{0}",n_warred:"已向{0}开战",n_attacked:"{0}打过来了",n_allied:"已与{0}结盟",n_unallied:"已与{0}断盟",n_betrayed:"{0}背弃了盟约",n_peaced:"已与{0}罢兵",
n_quit:"已退兵，不再打{0}",n_joined:"{0}出兵同打{1}",n_risen:"已起兵反{0}",n_left:"已脱离{0}",n_sent:"已告知{0}，等他答话",n_declined:"{0}回绝了",n_agreed:"已应下{0}",n_unanswered:"{0}没有答话",
n_idle:"离开太久，{0}已交还",x_at_war:"正在交战",x_allied:"有盟约",x_truce:"停战期内",x_inside:"同属一朝",x_far:"够不着",x_full:"盟友已满",x_their_full:"对方盟友已满",
x_not_allied:"没有盟约",x_no_war:"没有战事",x_refused:"{0}不肯议和",x_asked:"已经问过",x_gone:"已不在了",x_taken:"{0}已有人领",x_line:"还没轮到",x_law:"法则不许",
x_no_court:"没有朝廷",x_not_yet:"时机未到",x_fail:"没有办成",om_tap:"点一国",om_free_n:"空位 {0}",om_pickit:"就选它",om_empty:"无人执掌",om_me:"我",
om_line:"排在第 {0} 位",om_ally_tag:"盟友",om_foe_tag:"交战中",om_court_tag:"朝廷",om_fell:"{0}已亡 · 撑了 {1} 年 · 最盛 {2} 城",om_absorbed:"{0}已并入朝廷 · 撑了 {1} 年",om_ask_ally:"{0} 想结盟",om_ask_peace:"{0} 想议和",
om_ask_call:"{0} 约打{1}",om_loading:"地图在路上",om_levy:"征兵",om_levy_s:"{0} 人 · 金 {1}",om_march:"全军出动",om_where:"点去处",om_back:"收回军令",om_stop:"作罢",om_army_n:"{0} 支军",om_desk:"战争结算",om_give:"给出",om_take:"换得",om_even:"凑平",om_offer:"提出",om_look:"看条件",om_white:"就此罢兵，互不相欠",om_will:"对方会答应",om_wont:"对方不肯",om_wait_him:"等对方点头",om_up:"占上风",om_down:"落下风",om_level:"相持",n_levied:"{0}征得 {1} 人",n_marched:"大军开往{0}",n_recalled:"军令已收回",n_settled:"与{0}议定：{1}",x_levy_no:"征不了",x_levy_money:"国库不足",x_levy_limit:"新军已满",x_levy_people:"招不到人",x_march:"那里去不了"},
ch:{om_war:"開戰",om_ally:"結盟",om_unally:"背盟",om_rise:"起兵",om_sure:"再點一下",om_peace:"議和",om_quit:"退兵",om_yes:"應下",
om_no:"回絕",n_took:"已執掌{0}",n_warred:"已向{0}開戰",n_attacked:"{0}打過來了",n_allied:"已與{0}結盟",n_unallied:"已與{0}斷盟",n_betrayed:"{0}背棄了盟約",n_peaced:"已與{0}罷兵",
n_quit:"已退兵，不再打{0}",n_joined:"{0}出兵同打{1}",n_risen:"已起兵反{0}",n_left:"已脫離{0}",n_sent:"已告知{0}，等他答話",n_declined:"{0}回絕了",n_agreed:"已應下{0}",n_unanswered:"{0}沒有答話",
n_idle:"離開太久，{0}已交還",x_at_war:"正在交戰",x_allied:"有盟約",x_truce:"停戰期內",x_inside:"同屬一朝",x_far:"夠不著",x_full:"盟友已滿",x_their_full:"對方盟友已滿",
x_not_allied:"沒有盟約",x_no_war:"沒有戰事",x_refused:"{0}不肯議和",x_asked:"已經問過",x_gone:"已不在了",x_taken:"{0}已有人領",x_line:"還沒輪到",x_law:"法則不許",
x_no_court:"沒有朝廷",x_not_yet:"時機未到",x_fail:"沒有辦成",om_tap:"點一國",om_free_n:"空位 {0}",om_pickit:"就選它",om_empty:"無人執掌",om_me:"我",
om_line:"排在第 {0} 位",om_ally_tag:"盟友",om_foe_tag:"交戰中",om_court_tag:"朝廷",om_fell:"{0}已亡 · 撐了 {1} 年 · 最盛 {2} 城",om_absorbed:"{0}已併入朝廷 · 撐了 {1} 年",om_ask_ally:"{0} 想結盟",om_ask_peace:"{0} 想議和",
om_ask_call:"{0} 約打{1}",om_loading:"地圖在路上",om_levy:"徵兵",om_levy_s:"{0} 人 · 金 {1}",om_march:"全軍出動",om_where:"點去處",om_back:"收回軍令",om_stop:"作罷",om_army_n:"{0} 支軍",om_desk:"戰爭結算",om_give:"給出",om_take:"換得",om_even:"湊平",om_offer:"提出",om_look:"看條件",om_white:"就此罷兵，互不相欠",om_will:"對方會答應",om_wont:"對方不肯",om_wait_him:"等對方點頭",om_up:"占上風",om_down:"落下風",om_level:"相持",n_levied:"{0}徵得 {1} 人",n_marched:"大軍開往{0}",n_recalled:"軍令已收回",n_settled:"與{0}議定：{1}",x_levy_no:"徵不了",x_levy_money:"國庫不足",x_levy_limit:"新軍已滿",x_levy_people:"招不到人",x_march:"那裡去不了"},
en:{om_war:"Declare War",om_ally:"Ally",om_unally:"Break Pact",om_rise:"Rise Up",om_sure:"Tap again",om_peace:"Peace",om_quit:"Withdraw",om_yes:"Accept",
om_no:"Refuse",n_took:"You now lead {0}",n_warred:"War declared on {0}",n_attacked:"{0} is attacking",n_allied:"Allied with {0}",n_unallied:"Pact with {0} broken",n_betrayed:"{0} broke the pact",n_peaced:"Peace with {0}",
n_quit:"Withdrew from the war on {0}",n_joined:"{0} joins the war on {1}",n_risen:"Risen against {0}",n_left:"Broke away from {0}",n_sent:"Asked {0}; awaiting an answer",n_declined:"{0} refused",n_agreed:"Accepted {0}",n_unanswered:"No answer from {0}",
n_idle:"Away too long; {0} was given back",x_at_war:"At war",x_allied:"Allied",x_truce:"Truce holds",x_inside:"Same empire",x_far:"Out of reach",x_full:"Allies full",x_their_full:"Their allies full",
x_not_allied:"No pact",x_no_war:"No war",x_refused:"{0} refuses peace",x_asked:"Already asked",x_gone:"No longer there",x_taken:"{0} is taken",x_line:"Not your turn yet",x_law:"World law forbids",
x_no_court:"No court",x_not_yet:"Not yet",x_fail:"It did not work",om_tap:"Tap a realm",om_free_n:"{0} open",om_pickit:"Take it",om_empty:"No player",om_me:"Me",
om_line:"Number {0} in line",om_ally_tag:"Ally",om_foe_tag:"At war",om_court_tag:"Court",om_fell:"{0} has fallen · {1} years · peak {2} cities",om_absorbed:"{0} was annexed · {1} years",om_ask_ally:"{0} offers an alliance",om_ask_peace:"{0} asks for peace",
om_ask_call:"{0} calls for war on {1}",om_loading:"Map on its way",om_levy:"Levy",om_levy_s:"{0} men · {1} gold",om_march:"March All",om_where:"Tap a destination",om_back:"Recall",om_stop:"Cancel",om_army_n:"{0} armies",om_desk:"War Settlement",om_give:"Give",om_take:"Receive",om_even:"Balance",om_offer:"Propose",om_look:"View terms",om_white:"Peace with nothing owed",om_will:"They will accept",om_wont:"They will refuse",om_wait_him:"Needs their consent",om_up:"Winning",om_down:"Losing",om_level:"Even",n_levied:"{0} raised {1} men",n_marched:"Marching on {0}",n_recalled:"Orders withdrawn",n_settled:"Settled with {0}: {1}",x_levy_no:"Cannot levy",x_levy_money:"Treasury too low",x_levy_limit:"New armies full",x_levy_people:"No recruits",x_march:"Cannot go there"}
};for(var l in A)for(var k in A[l])EC.T[l][k]=A[l][k]})();

var css=document.createElement("style");css.textContent=
"#s-open{position:fixed;left:0;right:0;top:0;bottom:0;z-index:6;background:#1c2f3a;overflow:hidden;padding:0;margin:0}#om-map{position:absolute;left:0;top:0;width:100%;height:100%;touch-action:none;display:block}"+
"#om-top,#om-card{position:absolute;left:8px;right:8px;max-width:544px;margin:0 auto}#om-top{top:calc(8px + env(safe-area-inset-top));pointer-events:none}#om-top>*{pointer-events:auto;margin-bottom:6px}#om-card{bottom:calc(8px + env(safe-area-inset-bottom))}"+
".om-bx{background:#1b1e18f2;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 2px #7a6132;color:var(--ink);padding:9px 13px;font-size:17px}.om-r{display:flex;align-items:center;gap:8px;min-width:0}.om-r .e{margin-left:auto;flex:none}.om-r .ic{flex:none}.om-r .flag{flex:none}"+
".om-n{font-size:20px;color:#ffefc4;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.om-p{color:#8fe3d2;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.om-gr{color:#8bc777}.om-re{color:#e4796a}.om-go{color:#e8bc55}.om-mu{color:var(--mute)}.om-nm{display:inline-flex;align-items:center;gap:5px}"+
".om-vs{flex:1;display:flex;height:14px;border:2px solid #0f0d0a;min-width:40px}.om-vs i{display:block;height:100%;background:#5f8f54}.om-vs i+i{flex:1;background:#b04a39}#om-card .om-r+.om-r,#om-card .om-bs{margin-top:10px}.om-bs{display:flex;gap:8px}"+
"#app .om-b,.om-b{flex:1;display:flex;align-items:center;justify-content:center;gap:10px;min-height:62px;margin:0;padding:5px;font-size:23px;line-height:1.15;color:#ffefc4;border:2px solid #0f0d0a;box-shadow:inset 0 2px #ffffff30,inset 0 -3px #00000055;clip-path:none}#app .om-b small{display:block;font-size:13px;opacity:.9}#app .om-b.r{background:#8d3328}#app .om-b.g{background:#456f3d}#app .om-b.y{background:#8a6726}#app .om-b.off{background:#2b2e26;color:var(--mute)}.om-b.off img{opacity:.45}#app .om-b.s{flex:none;min-height:38px;min-width:62px;font-size:16px}"+
".om-ask{padding:6px 11px;font-size:15px}.om-c{display:flex;gap:8px;margin-top:8px}.om-c>div{flex:1;min-width:0}.om-h{text-align:center;font-size:15px}.om-l{max-height:min(27vh,190px);overflow-y:auto;margin-top:4px;overscroll-behavior:contain}"+
"#app .om-t{display:flex;align-items:center;gap:7px;width:100%;min-height:42px;margin:0 0 4px;padding:4px 8px;font-size:16px;line-height:1.15;text-align:left;color:var(--mute);background:#2b2e26;border:2px solid #0f0d0a;box-shadow:none;clip-path:none}#app .om-t span{overflow:hidden;text-overflow:ellipsis;min-width:0}#app .om-t img{opacity:.55;flex:none}#app .om-t.on{color:#ffefc4;background:#6b5423;box-shadow:inset 0 0 0 1px #e8bc55}#app .om-t.on img{opacity:1}"+
".om-beam{position:relative;height:60px;margin:2px 12% 0}.om-beam>i{position:absolute;left:50%;top:22px;bottom:0;width:6px;margin-left:-3px;background:#7a6132}.om-beam>b{position:absolute;left:0;right:0;top:22px;height:5px;background:#e8bc55;transition:transform .3s}.om-beam u{position:absolute;top:5px;width:54px;height:20px;line-height:18px;text-align:center;text-decoration:none;font-size:14px;font-weight:normal;color:#ffefc4;background:#4a3c1c;border:1px solid #e8bc55}.om-beam u:first-child{left:-27px}.om-beam u+u{right:-27px}"+
"body.om #toast{bottom:auto;top:calc(76px + env(safe-area-inset-top))}";
document.head.appendChild(css);

// W 各国的数、M 地图：大家共用的两份，state 里带着第几版，对不上才取。R 是本国对各国能不能办
var W={stamp:0,order:[],rows:{}},M={stamp:0},R={stamp:0,me:null,rows:{}},Y={stamp:0,rows:[]},D={stamp:0},busy={},failAt={},got={};
// desk 摆着结算的那一国，deskAt 上回重算的时候；force 点中的军队(编号)；open 点开了的来信
var desk=null,deskAt=0,force=null,open=null,groups=[],clock=0;
var sel=null,armed=null,sentAt=0,noteSeen=null,fallSeen=null,wasIn=null,view=null,paint=null,paintKey="",spots={},frame=0;
function O(){return EC.state().open}
function me(){var m=O().me;return m?W.rows[m.id]:null}
function rel(id){return R.me===(O().me||{}).id?R.rows[id]||{}:{}}
function take(kind,path,want,have,done){
  // 取来的可能比要的还新一版：要过的那一版不再要
  if(!want||want===have||got[kind]===want||busy[kind]||Date.now()-(failAt[kind]||0)<2500)return;busy[kind]=true;
  EC.api("GET",path).then(function(r){busy[kind]=false;if(r.status===200&&r.json.stamp){got[kind]=want;done(r.json)}else failAt[kind]=Date.now();if(EC.state()&&O())EC.render()},function(){busy[kind]=false;failAt[kind]=Date.now()});
}
function fetchAll(){
  var o=O();
  take("world","/open/world-"+o.stamp+".json",o.stamp,W.stamp,function(j){W={stamp:j.stamp,order:j.rows,rows:{}};j.rows.forEach(function(x){W.rows[x.id]=x})});
  take("map","/open/map-"+o.map+".json",o.map,M.stamp,function(j){
    var n=j.w*j.h,a=new Int16Array(n),at=0;for(var i=0;i<j.cells.length;i+=2)for(var c=j.cells[i+1];c>0&&at<n;c--)a[at++]=j.cells[i];
    if(!M.a||M.w!==j.w||M.h!==j.h)view=null;M={stamp:j.stamp,w:j.w,h:j.h,ids:j.ids,a:a};findSpots()});
  take("army","/open/army-"+o.army+".json",o.army,Y.stamp,function(j){Y=j});
  if(o.me&&desk)take("desk","/api/open/desk",o.deskStamp,D.stamp,function(j){D=j});
  if(o.me)take("rel","/api/open/rel",o.relStamp,R.stamp,function(j){if(j.me===(O().me||{}).id)R=j});
}
function send(act,target,arg,quiet){if(!quiet){armed=null;sentAt=Date.now();EC.render()}EC.api("POST","/api/open",{"do":act,target:String(target),arg:arg||""}).then(function(r){if(r.status!==200)EC.toast(t("x_fail"),true);setTimeout(EC.poll,350)},function(){EC.toast(t("e_net"),true)})}
// 不好反悔的(背盟、起兵)要点两下
function twice(key,go){if(armed===key){go();return}armed=key;EC.render();setTimeout(function(){if(armed===key){armed=null;if(EC.state()&&O())EC.render()}},4000)}

// ───── 地图 ─────
// 国名写在各国最宽敞的那一格(离边最远)：两趟扫出每格离边几格
function findSpots(){
  var w=M.w,h=M.h,a=M.a,d=new Int16Array(w*h),x,y,i,v;spots={};
  function at(x,y,i){return x<0||y<0||x>=w||y>=h||a[y*w+x]!==a[i]?0:d[y*w+x]}
  for(y=0;y<h;y++)for(x=0;x<w;x++){i=y*w+x;d[i]=1+Math.min(at(x-1,y,i),at(x,y-1,i),at(x-1,y-1,i),at(x+1,y-1,i))}
  for(y=h-1;y>=0;y--)for(x=w-1;x>=0;x--){i=y*w+x;v=1+Math.min(at(x+1,y,i),at(x,y+1,i),at(x+1,y+1,i),at(x-1,y+1,i));if(v<d[i])d[i]=v;
    if(a[i]<0)continue;var s=spots[M.ids[a[i]]];if(!s)s=spots[M.ids[a[i]]]={r:0,x:0,y:0,x0:x,x1:x,y0:y,y1:y};
    if(d[i]>s.r){s.r=d[i];s.x=x+.5;s.y=y+.5}if(x<s.x0)s.x0=x;if(x>s.x1)s.x1=x;if(y<s.y0)s.y0=y;if(y>s.y1)s.y1=y}
}
function rgb(c){var m=/^#?([0-9a-f]{6})/i.exec(c||"");m=m?parseInt(m[1],16):0x777777;return[m>>16,m>>8&255,m&255]}
function lit(x){var m=O().me;return m?!!x.p||x.id===m.id:!x.p}
// 底图画一遍存着，归属、颜色、谁在领变了才重画；拖动缩放只贴图
function repaint(){
  var m=(O().me||{}).id,key=[M.stamp,m,sel,W.order.map(function(x){return x.id+(lit(x)?1:0)+x.c}).join()].join("|");if(key===paintKey)return;paintKey=key;
  var w=M.w,h=M.h,a=M.a,z=w*h>90000?3:5,cv=paint||(paint=document.createElement("canvas"));cv.width=w*z;cv.height=h*z;
  var ctx=cv.getContext("2d"),im=ctx.createImageData(w*z,h*z),p=new Uint32Array(im.data.buffer),pal=M.ids.map(function(id){
    var x=W.rows[id],c=rgb(x&&x.c);if(!x||!lit(x)&&id!==sel)c=[c[0]*.18+60,c[1]*.18+61,c[2]*.18+56];return c});
  function pack(c){return(255<<24|c[2]<<16|c[1]<<8|c[0])>>>0}
  var fill=pal.map(pack),edge=pack([34,24,20]),gold=pack([240,185,58]),cream=pack([255,239,196]),sea=pack([28,47,58]),land=pack([58,60,50]),mi=M.ids.indexOf(m),si=M.ids.indexOf(sel);
  for(var y=0;y<h;y++)for(var x=0;x<w;x++){
    var i=y*w+x,v=a[i],c=v===-2?sea:v<0?land:fill[v],own=v>=0&&(v===mi||v===si),line=v===mi?gold:cream,n=own?2:1;
    var L=x>0&&a[i-1]!==v,T=y>0&&a[i-w]!==v,RR=x<w-1&&a[i+1]!==v,B=y<h-1&&a[i+w]!==v;
    for(var q=0;q<z;q++)for(var s=0;s<z;s++){
      var k=(y*z+q)*w*z+x*z+s,e=own?L&&s<n||T&&q<n||RR&&s>=z-n||B&&q>=z-n:v>=0&&(L&&s<1||T&&q<1||RR&&s>=z-1&&a[i+1]<0||B&&q>=z-1&&a[i+w]<0);
      p[k]=e?own?line:edge:c}
  }
  ctx.putImageData(im,0,0);
}
function size(){var c=$("om-map");return{w:c.clientWidth||1,h:c.clientHeight||1}}
function least(z){return Math.min(z.w/M.w,z.h/M.h)*.96}
function clampView(){var z=size();view.k=Math.max(least(z),Math.min(60,view.k));
  // 图心不出屏
  view.x=Math.max(0,Math.min(M.w,view.x));view.y=Math.max(0,Math.min(M.h,view.y))}
// 入座后对着自己那一国，挑国时整张图铺满屏高
function home(){
  var z=size(),s=O().me&&spots[O().me.id],k=Math.max(z.w/M.w,z.h*.8/M.h);
  if(s)view={x:(s.x0+s.x1+1)/2,y:(s.y0+s.y1+1)/2,k:Math.max(least(z),Math.min(k*1.6,z.w*.5/Math.max(4,s.x1-s.x0+1)))};
  else view={x:M.w/2,y:M.h/2,k:k};clampView();
}
var pics={};function pic(n){if(!pics[n]){var i=pics[n]=new Image();i.onload=later;i.src=sic(n).src}return pics[n]}
function later(){if(!frame)frame=requestAnimationFrame(function(){frame=0;if(!$("s-open").hidden&&M.a&&view)drawMap()})}
function drawMap(){
  var c=$("om-map"),z=size(),dpr=Math.min(3,window.devicePixelRatio||1),ctx=c.getContext("2d"),W2=Math.round(z.w*dpr),H2=Math.round(z.h*dpr);
  if(c.width!==W2||c.height!==H2){c.width=W2;c.height=H2}
  repaint();ctx.setTransform(dpr,0,0,dpr,0,0);ctx.fillStyle="#1c2f3a";ctx.fillRect(0,0,z.w,z.h);ctx.imageSmoothingEnabled=false;
  var k=view.k,ox=z.w/2-view.x*k,oy=z.h/2-view.y*k;ctx.drawImage(paint,ox,oy,M.w*k,M.h*k);
  var o=O(),m=me(),mid=(o.me||{}).id,font=getComputedStyle(document.body).fontFamily,boxes=[];
  troops(ctx,ox,oy,k,z,font,boxes);
  ctx.textAlign="center";ctx.textBaseline="middle";ctx.lineJoin="round";
  function text(s,x,y,px,color){ctx.font=px+"px "+font;ctx.lineWidth=Math.max(3,px*.2);ctx.strokeStyle="#14100c";ctx.strokeText(s,x,y);ctx.fillStyle=color;ctx.fillText(s,x,y)}
  W.order.filter(function(x){return spots[x.id]}).map(function(x){return[x.id===mid?0:x.id===sel?1:x.p?2:m&&(m.foe.indexOf(x.id)>=0||m.ally.indexOf(x.id)>=0)?3:4,-spots[x.id].r,x]}).sort(function(a,b){return a[0]-b[0]||a[1]-b[1]}).forEach(function(q){
    var x=q[2],s=spots[x.id],sx=ox+s.x*k,sy=oy+s.y*k,on=lit(x)||x.id===sel,must=q[0]<4;if(sx<-60||sy<-60||sx>z.w+60||sy>z.h+60)return;
    var px=Math.round(Math.min(on?32:24,s.r*k*2.6/Math.max(2,x.n.length)));if(px<12){if(!must)return;px=12}
    var p2=x.id===mid?t("om_me"):x.p,pp=Math.max(12,Math.round(px*.68)),mark=m&&(m.foe.indexOf(x.id)>=0?"swords":m.ally.indexOf(x.id)>=0?"shield":null),mk=Math.max(26,px);
    ctx.font=px+"px "+font;var wide=ctx.measureText(x.n).width;if(p2){ctx.font=pp+"px "+font;wide=Math.max(wide,ctx.measureText(p2).width)}
    var tall=px+(p2?pp+2:0)+(mark?mk+2:0);
    // 挨着屏边、压在顶条底下的往里挪一点，不切字
    sx=Math.max(wide/2+6,Math.min(z.w-wide/2-6,sx));sy=Math.max(66+tall/2,sy);
    // 兵牌占着的地方，往上下让一让；先找还在本国地界里的，都不成再压到边上
    var b=null,at=sy,own=M.ids.indexOf(x.id);
    function fit(d,inside){var y=at+d,r0=[sx-wide/2-2,y-tall/2-1,sx+wide/2+2,y+tall/2+1];if(d&&r0[1]<64)return false;
      if(d&&inside&&M.a[Math.floor((y-oy)/k)*M.w+Math.floor((sx-ox)/k)]!==own)return false;
      if(boxes.some(function(r){return r0[0]<r[2]&&r0[2]>r[0]&&r0[1]<r[3]&&r0[3]>r[1]}))return false;b=r0;sy=y;return true}
    if(!fit(0)&&must){var tries=[];for(var n=12;n<=96;n+=12)tries.push(n,-n);tries.some(function(d){return fit(d,true)})||tries.slice(0,8).some(function(d){return fit(d)})}
    if(!b)return;boxes.push(b);
    var y=sy-tall/2+px/2;text(x.n,sx,y,px,on?"#fff":"#b4b5aa");y+=px/2;
    if(p2){text(p2,sx,y+2+pp/2,pp,x.id===mid?"#f0b93a":"#8fe3d2");y+=pp+2}
    if(mark){var g=pic(mark);if(g.complete&&g.naturalWidth)ctx.drawImage(g,sx-mk/2,y+2,mk,mk)}
  });
}
// 兵牌：同游戏里地图上的一套(圆印横牌，见 CorpsMapRenderer.Seal；切图表 CorpsSealSheet)。名字 → 左、上、边长、帧数
var CUT={camp_cloth:[0,66,56,24],camp:[0,122,56,24],recruits_cloth:[0,178,56,24],recruits:[0,234,56,24],fire:[0,290,56,24],gather_cloth:[0,346,56,24],gather:[0,402,56,24],siege:[0,458,56,24],hull:[0,514,56,24],clash:[0,794,56,12],dust:[672,794,56,12],retreat_cloth:[0,850,56,12],retreat:[672,850,56,12],waves:[0,906,56,12],summon:[672,906,56,12],march_cloth:[0,1018,56,8],march:[448,1018,56,8],lance_red:[896,1018,56,8],lance_azure:[0,1074,56,8],host_cloth:[448,1074,56,8],host:[896,1074,56,8],rest:[0,1130,56,1],wall:[56,1130,56,1],field:[672,1186,28,1],ring_bronze:[700,1186,28,1],ring_lacquer:[728,1186,28,1],ring_azure:[756,1186,28,1],ring_ash:[784,1186,28,1],ring_sea:[812,1186,28,1],ring_gold:[840,1186,28,1],plate_bronze:[48,1242,12,1],plate_lacquer:[60,1242,12,1],plate_azure:[72,1242,12,1],plate_ash:[84,1242,12,1],plate_sea:[96,1242,12,1],plate_gold:[108,1242,12,1]};
["infantry","cavalry","archer","chariot","artillery","heavyartillery","rifle","tank","mechanized","helicopter","fighter","bomber","militia","musket"].forEach(function(n,i){CUT["arm_"+n]=[868+i*28,1186,28,1]});
var CREST=[null,"huaxia","west","arabic","youmu","india","japan","aztec","ojibwe","other","crusade","order","papal","islam"];CREST.forEach(function(n,i){if(n)CUT["crest_"+n]=[(i-1)*66,0,66,1]});
// 动作(次序同 FrontSystem.Pose)：环色、染国色的一层、印后、印前
var POSE=[["bronze","camp_cloth","camp"],["bronze",null,"rest","fire"],["bronze","recruits_cloth","recruits"],["bronze","march_cloth","march","dust"],["azure",null,null,"wall"],["ash","retreat_cloth","retreat","dust"],["sea",null,null,"hull"],["sea",null,null,"waves"],["bronze","gather_cloth","gather","summon"],["lacquer",null,"lance_red"],["azure",null,"lance_azure","dust"],["lacquer",null,"lance_red","dust"],["lacquer","host_cloth","host","dust"],["azure",null,null,"siege"],["lacquer",null,"clash"]];
var sheet=null,tints={};
function seal(){if(!sheet){sheet=new Image();sheet.onload=later;sheet.src=sic("seal_sheet").src}return sheet.complete&&sheet.naturalWidth?sheet:null}
// 染国色：一条帧一种颜色只染一遍
function tinted(name,color){
  var key=name+color;if(tints[key])return tints[key];var c=CUT[name],cv=document.createElement("canvas"),g;cv.width=c[2]*c[3];cv.height=c[2];g=cv.getContext("2d");
  g.drawImage(sheet,c[0],c[1],cv.width,c[2],0,0,cv.width,c[2]);g.globalCompositeOperation="multiply";g.fillStyle=color;g.fillRect(0,0,cv.width,c[2]);g.globalCompositeOperation="destination-in";g.drawImage(sheet,c[0],c[1],cv.width,c[2],0,0,cv.width,c[2]);return tints[key]=cv;
}
// 靠得近的同一国的军并成一块：在打的先画在打的，否则照兵最多的那支
function gather(ox,oy,k){
  groups=[];Y.rows.forEach(function(r){
    var x=ox+r[2]*k,y=oy+r[3]*k,g=null;groups.some(function(q){return q.realm===r[1]&&Math.abs(q.x-x)<58&&Math.abs(q.y-y)<32&&(g=q)});
    if(!g)groups.push(g={realm:r[1],x:x,y:y,ids:[],men:0,org:0,full:0,lead:r,at:[]});
    g.ids.push(r[0]);g.at.push([x,y]);g.men+=r[4];g.org+=r[8]*r[4];g.full+=r[4]*100/Math.max(5,r[9]);if(r[5]>8&&g.lead[5]<=8)g.lead=r});
  return groups;
}
function troops(ctx,ox,oy,k,z,font,boxes){
  var s=seal(),o=O(),mid=(o.me||{}).id,go=o.me&&o.me.go||{};groups=[];if(!s||!Y.rows.length)return;
  var tick=Math.floor(Date.now()/100),S=32,P=S/28,near=gather(ox,oy,k).filter(function(g){return g.x>-90&&g.y>-40&&g.x<z.w+40&&g.y<z.h+40});
  // 本国的去向：金的是奉手令
  near.forEach(function(g){if(g.realm!==mid)return;var seen={};g.ids.forEach(function(id){var r=go[id];if(!r||seen[r])return;seen[r]=1;var x=ox+r[0]*k,y=oy+r[1]*k;if(Math.hypot(x-g.x,y-g.y)<S)return;
    ctx.setLineDash([7,6]);ctx.lineDashOffset=-tick;ctx.lineWidth=5;ctx.strokeStyle="#14100c";ctx.beginPath();ctx.moveTo(g.x,g.y);ctx.lineTo(x,y);ctx.stroke();ctx.lineWidth=2.5;ctx.strokeStyle=r[2]?"#f0b93a":"#d9d2bd";ctx.stroke();ctx.setLineDash([]);
    ctx.beginPath();ctx.arc(x,y,5,0,7);ctx.fillStyle=r[2]?"#f0b93a":"#d9d2bd";ctx.fill();ctx.lineWidth=2;ctx.strokeStyle="#14100c";ctx.stroke()})});
  near.sort(function(a,b){return(a.realm===mid)-(b.realm===mid)||a.y-b.y}).forEach(function(g){
    var w=W.rows[g.realm]||{},c=rgb(w.c),color="rgb("+c+")",pose=POSE[g.lead[5]]||POSE[0],on=force&&g.realm===mid&&g.ids.some(function(i){return force.indexOf(i)>=0}),tone=on?"gold":pose[0],beat=tick+(+g.lead[0].slice(-3)||0),x=g.x,y=g.y;
    function put(n,side,tint,dy){if(!n)return;var q=CUT[n],f=beat%q[3];if(!q)return;if(tint)ctx.drawImage(tinted(n,color),f*q[2],0,q[2],q[2],x-side/2,y-side/2+(dy||0),side,side);else ctx.drawImage(s,q[0]+f*q[2],q[1],q[2],q[2],x-side/2,y-side/2+(dy||0),side,side)}
    var label=EC.short(g.men)+(g.ids.length>1?" ×"+g.ids.length:"");ctx.font="13px "+font;ctx.textAlign="left";var crest=CREST[g.lead[7]],from=crest?S*.84:S*.58,wide=Math.max(28,ctx.measureText(label).width),end=from+wide+5,low=y-9;
    put(pose[1],56*P,true);put(pose[2],56*P);
    // 铭带：九宫格，边距 3
    var pq=CUT["plate_"+tone],pw=end,ph=19,cut=[[0,3],[3,6],[9,3]],xs=[[x,3],[x+3,pw-6],[x+pw-3,3]],ys=[[low,3],[low+3,ph-6],[low+ph-3,3]];
    for(var i=0;i<3;i++)for(var j=0;j<3;j++)ctx.drawImage(s,pq[0]+cut[i][0],pq[1]+cut[j][0],cut[i][1],cut[j][1],xs[i][0],ys[j][0],xs[i][1],ys[j][1]);
    ctx.fillStyle="#14100c";ctx.fillRect(x+from,low+12,wide,5);ctx.fillStyle="#7db86a";ctx.fillRect(x+from,low+12,wide*Math.min(1,g.men/Math.max(1,g.full)),2.5);ctx.fillStyle="#5fb8d6";ctx.fillRect(x+from,low+14.5,wide*Math.min(1,g.org/Math.max(1,g.men)/100),2.5);
    ctx.fillStyle="#fff3cf";ctx.textBaseline="middle";ctx.fillText(label,x+from,low+7);
    if(crest)put("crest_"+crest,66*P,false,3*P);
    if(on){ctx.beginPath();ctx.arc(x,y,S*.72+(tick%8<4?1:0),0,7);ctx.lineWidth=5;ctx.strokeStyle="#14100c";ctx.stroke();ctx.lineWidth=3;ctx.strokeStyle="#ffd75e";ctx.stroke()}
    put("field",S,true);put("ring_"+tone,S);put("arm_"+g.lead[6],S);put(pose[3],56*P);
    boxes.push(g.box=[x-S/2-2,y-S/2-2,x+end,y+S/2+2]);
  });
  ctx.textAlign="center";
}
// 有兵牌在场才一直画
function march(){if(clock)return;clock=setInterval(function(){if(!EC.state()||!O()||$("s-open").hidden){clearInterval(clock);clock=0}else if(groups.length&&!document.hidden)later()},125)}
function troopAt(px,py){for(var i=groups.length-1;i>=0;i--){var g=groups[i],b=g.box;if(g.realm===(O().me||{}).id&&b&&px>=b[0]-3&&px<=b[2]+3&&py>=b[1]-3&&py<=b[3]+3)return g}return null}
// 点到的那一国；小国不好点：没点着就看手指周围一圈
function hit(px,py){
  var z=size(),k=view.k,cx=(px-z.w/2)/k+view.x,cy=(py-z.h/2)/k+view.y,best=null,near=1e9,r=Math.max(0,Math.ceil(16/k));
  function id(x,y){if(x<0||y<0||x>=M.w||y>=M.h)return null;var v=M.a[y*M.w+x];return v>=0&&W.rows[M.ids[v]]?M.ids[v]:null}
  var direct=id(Math.floor(cx),Math.floor(cy));if(direct)return direct;
  for(var y=Math.floor(cy)-r;y<=cy+r;y++)for(var x=Math.floor(cx)-r;x<=cx+r;x++){var n=id(x,y),d=(x+.5-cx)*(x+.5-cx)+(y+.5-cy)*(y+.5-cy);if(n&&d<near&&d*k*k<=400){near=d;best=n}}
  return best;
}
function gestures(c){
  var at={},moved=0,last=null;
  function pos(e){var r=c.getBoundingClientRect();return{x:e.clientX-r.left,y:e.clientY-r.top}}
  function zoom(k,px,py){var z=size(),wx=(px-z.w/2)/view.k+view.x,wy=(py-z.h/2)/view.k+view.y;view.k=k;clampView();view.x=wx-(px-z.w/2)/view.k;view.y=wy-(py-z.h/2)/view.k;clampView();later()}
  function span(){var v=Object.keys(at).map(function(i){return at[i]});return v.length<2?null:{d:Math.max(1,Math.hypot(v[0].x-v[1].x,v[0].y-v[1].y)),x:(v[0].x+v[1].x)/2,y:(v[0].y+v[1].y)/2}}
  c.addEventListener("pointerdown",function(e){if(!Object.keys(at).length)moved=0;at[e.pointerId]=pos(e);try{c.setPointerCapture(e.pointerId)}catch(x){}last=span();if(last)moved=99});
  c.addEventListener("pointermove",function(e){var p=at[e.pointerId];if(!p||!view)return;var q=pos(e);at[e.pointerId]=q;
    var s=span();if(s){view.x-=(s.x-last.x)/view.k;view.y-=(s.y-last.y)/view.k;zoom(view.k*s.d/last.d,s.x,s.y);last=s;return}
    moved+=Math.abs(q.x-p.x)+Math.abs(q.y-p.y);if(moved<8)return;view.x-=(q.x-p.x)/view.k;view.y-=(q.y-p.y)/view.k;clampView();later()});
  function up(e){var p=at[e.pointerId];if(!p)return;delete at[e.pointerId];last=span();if(e.type!=="pointerup"||moved>=8||Object.keys(at).length||!view||!M.a)return;
    armed=null;var z=size(),mine=(O().me||{}).id,cx=Math.floor((p.x-z.w/2)/view.k+view.x),cy=Math.floor((p.y-z.h/2)/view.k+view.y),g=mine&&troopAt(p.x,p.y);
    if(force){
      // 又点了同一块：作罢；点了别的自己的军：换成它；别处就是去处
      if(g){force=g.ids.some(function(i){return force.indexOf(i)>=0})?null:g.ids;EC.render();return}
      if(cx<0||cy<0||cx>=M.w||cy>=M.h)return;
      var who=force;force=null;send("march",cy*M.w+cx,who.join());return;
    }
    if(g){force=g.ids;sel=desk=null;EC.render();return}
    var id=hit(p.x,p.y);if(desk&&id===desk)return;desk=null;sel=id&&id!==sel?id:null;EC.render()}
  c.addEventListener("pointerup",up);c.addEventListener("pointercancel",up);
  c.addEventListener("wheel",function(e){if(!view)return;e.preventDefault();var p=pos(e);zoom(view.k*Math.pow(1.0015,-e.deltaY),p.x,p.y)},{passive:false});
  window.addEventListener("resize",later);if(document.fonts&&document.fonts.addEventListener)document.fonts.addEventListener("loadingdone",later);
}

// ───── 顶上一条、底下一张卡 ─────
function num(icon,v){var s=el("span","om-nm");s.appendChild(sic(icon,20));s.appendChild(document.createTextNode(v));return s}
function row(){var d=el("div","om-r");[].forEach.call(arguments,function(x){if(x)d.appendChild(x)});return d}
function right(x){x.className+=" e";return x}
function btn(cls,icon,label,small,go){var b=el("button","om-b "+cls);if(icon)b.appendChild(sic(icon,26));var s=el("span",null,label);if(small)s.appendChild(el("small",null,small));b.appendChild(s);b.onclick=go;return b}
// 内容没变就不动它，免得按钮正要点就换了
function fill(box,sig,build){sig=EC.lang()+JSON.stringify(sig);if(box._sig===sig)return;box._sig=sig;box.textContent="";build(box)}
function top(){
  var o=O(),x=me(),fell=!o.me&&o.fall&&JSON.stringify(o.fall)!==fallSeen?o.fall:null,asks=o.me?o.asks||[]:[];
  fill($("om-top"),[o.me&&o.me.id,x&&[x.n,x.f,x.c,x.city,x.army],o.free,fell,asks.map(function(a){var w=W.rows[a.from]||{};return[a.id,w.n,w.p,w.f,a.arg&&(W.rows[a.arg]||{}).n,a.get,a.lose]}),open],function(box){
    var b=el("div","om-bx");b.appendChild(x?row(EC.flagEl(x.f,x.c,"m"),el("span","om-n",x.n),right(num("city",x.city)),num("military",EC.short(x.army))):row(el("span","om-n",t("om_tap")),right(el("span","om-gr",t("om_free_n",o.free)))));box.appendChild(b);
    if(fell){var f=el("div","om-bx om-go",t(fell.why==="fell"?"om_fell":"om_absorbed",fell.realm,fell.years,fell.peak));f.onclick=function(){fallSeen=JSON.stringify(fell);EC.render()};box.appendChild(f)}
    asks.forEach(function(a){var w=W.rows[a.from]||{n:"?"},c=el("div","om-bx om-ask"),s=el("span",null,t("om_ask_"+a.k,w.p||w.n,a.arg?(W.rows[a.arg]||{n:"?"}).n:""));s.style.flex="1";s.style.minWidth="0";
      // 带条件来议和的：先只提一句，点开才看
      if(a.get&&open!==a.id){c.appendChild(row(EC.flagEl(w.f,w.c,"m"),s,el("span","om-go",t("om_look")+" ▾")));c.onclick=function(){open=a.id;EC.render()};box.appendChild(c);return}
      if(a.get){
        var h=row(EC.flagEl(w.f,w.c,"m"),s,el("span","om-go","▴")),two=el("div","om-c");h.onclick=function(){open=null;EC.render()};c.appendChild(h);
        if(a.get.length+a.lose.length)[["om_give",a.lose,"om-re"],["om_take",a.get,"om-gr"]].forEach(function(q){var d=el("div");d.appendChild(el("div","om-h "+q[2],t(q[0])));d.appendChild(el("div","om-h",q[1].join(" · ")||"—"));two.appendChild(d)});else two.appendChild(el("div","om-h",t("om_white")));
        c.appendChild(two);var bs=el("div","om-bs");bs.style.marginTop="8px";bs.appendChild(btn("g s",null,t("om_yes"),null,function(){send("yes",a.id)}));bs.appendChild(btn("r s",null,t("om_no"),null,function(){send("no",a.id)}));[].forEach.call(bs.children,function(b){b.style.flex="1"});c.appendChild(bs);box.appendChild(c);return}
      c.appendChild(row(EC.flagEl(w.f,w.c,"m"),s,btn("g s",null,t("om_yes"),null,function(){send("yes",a.id)}),btn("r s",null,t("om_no"),null,function(){send("no",a.id)})));box.appendChild(c)});
  });
}
// 战争结算：两边各放什么，天平往哪边沉
function settle(box,x,wait){
  var c=el("div","om-bx"),d=D.foe===x.id?D:null,mood=d&&(d.lead>3?["om_up","om-gr"]:d.lead<-3?["om_down","om-re"]:["om_level","om-go"]);box.appendChild(c);
  var shut=el("span","om-mu","✕");shut.style.padding="2px 6px";shut.onclick=function(){desk=null;EC.render()};
  c.appendChild(row(EC.flagEl(x.f,x.c,"m"),el("span","om-n",t("om_desk")),mood&&el("span",mood[1],t(mood[0])),right(shut)));
  if(!d){c.appendChild(el("div","om-h om-mu","…"));return}
  function sum(a){return a.reduce(function(v,q){return v+(q.on?q.v:0)},0)}
  var gv=sum(d.give),tk=sum(d.take),beam=el("div","om-beam"),bar=el("b"),turn=Math.max(-7,Math.min(7,(tk-gv)*14/Math.max(10,tk+gv)));
  bar.style.transform="rotate("+turn+"deg)";bar.appendChild(el("u",null,String(gv)));bar.appendChild(el("u",null,String(tk)));beam.appendChild(el("i"));beam.appendChild(bar);c.appendChild(beam);
  var two=el("div","om-c");[["om_give",d.give,"om-re"],["om_take",d.take,"om-gr"]].forEach(function(q){var side=el("div"),list=el("div","om-l");side.appendChild(el("div","om-h "+q[2],t(q[0])));
    q[1].forEach(function(r){var b=el("button","om-t"+(r.on?" on":""));b.appendChild(sic({city:"city",gold:"money_bag",ore:"ingots"}[r.i],20));b.appendChild(el("span",null,r.n));b.onclick=function(){r.on=r.on?0:1;EC.render();send("term",x.id,r.key,true)};list.appendChild(b)});side.appendChild(list);two.appendChild(side)});c.appendChild(two);
  c.appendChild(el("div","om-h "+(d.ask?"om-go":d.ok?"om-gr":"om-re"),t(d.ask?"om_wait_him":d.ok?"om_will":"om_wont")));
  var g=el("div","om-bs"),e=btn("y","scales",t("om_even"),null,function(){send("even",x.id)}),f=btn("g","whiteflag",t("om_offer"),null,function(){send("offer",x.id);desk=null;EC.render()});e.disabled=f.disabled=wait;g.appendChild(e);g.appendChild(f);c.appendChild(g);
}
function mine(box,m,wait){
  var o=O(),c=el("div","om-bx"),g=el("div","om-bs"),all=Y.rows.filter(function(r){return r[1]===m.id}),lv=o.me.levy||{why:"levy_no"};box.appendChild(c);
  function add(cls,icon,label,small,go){var b=btn(cls,icon,label,small,go);b.disabled=wait;g.appendChild(b)}
  if(force){
    var got=all.filter(function(r){return force.indexOf(r[0])>=0}),men=got.reduce(function(v,r){return v+r[4]},0);
    c.appendChild(row(sic("military",26),el("span","om-n",EC.short(men)),el("span","om-mu",t("om_army_n",got.length)),right(el("span","om-go",t("om_where")))));
    if(got.some(function(r){var q=(o.me.go||{})[r[0]];return q&&q[2]}))add("y","stamp",t("om_back"),null,function(){var ids=force.join();force=null;send("recall",0,ids)});
    add("off",null,t("om_stop"),null,function(){force=null;EC.render()});
  }else{
    c.appendChild(row(EC.flagEl(m.f,m.c,"m"),el("span","om-n",m.n),right(num("city",m.city)),num("military",EC.short(m.army))));
    add("r"+(lv.why?" off":""),"military",t("om_levy"),lv.why?t("x_"+lv.why):t("om_levy_s",EC.short(lv.n),EC.short(lv.cost)),function(){if(lv.why)EC.toast(t("x_"+lv.why),true);else send("levy",0)});
    add("y"+(all.length?"":" off"),"flag",t("om_march"),t("om_army_n",all.length),function(){if(all.length){force=all.map(function(r){return r[0]});sel=null;EC.render()}});
  }
  c.appendChild(g);
}
function card(){
  var box=$("om-card"),o=O(),x=sel&&W.rows[sel],m=me();if(sel&&W.stamp&&!x)sel=null;
  var wait=Date.now()-sentAt<1500,r=x?rel(x.id):{};
  if(wait)setTimeout(function(){if(EC.state()&&O())EC.render()},1600);
  if(force){var alive=Y.rows.map(function(r){return r[0]});force=force.filter(function(i){return alive.indexOf(i)>=0});if(!force.length||!m)force=null}
  if(desk&&(!x||desk!==x.id||!m||(o.me.desk||[]).indexOf(desk)<0))desk=null;
  // 仗还在打，台上的折价隔一阵重算
  if(desk&&Date.now()-deskAt>12000){deskAt=Date.now();send("desk",desk,null,true)}
  if(force||m&&x===m){fill(box,["mine",m,force,o.me.levy,wait,force&&force.map(function(i){return(o.me.go||{})[i]}),Y.rows.filter(function(r){return r[1]===m.id}).map(function(r){return r[4]})],function(box){mine(box,m,wait)});return}
  if(desk){var kept=[].map.call(box.querySelectorAll(".om-l"),function(l){return l.scrollTop});fill(box,["desk",x.id,x.n,D,wait],function(box){settle(box,x,wait)});[].forEach.call(box.querySelectorAll(".om-l"),function(l,i){if(kept[i])l.scrollTop=kept[i]});return}
  fill(box,x?[x,o.me&&o.me.desk,!!o.me,o.me&&[o.me.core,o.me.aid],m&&[m.army,m.ally.indexOf(x.id),m.foe.indexOf(x.id)],r,armed,o.may,o.place,wait]:null,function(box){
    if(!x)return;var c=el("div","om-bx"),g=el("div","om-bs"),name=el("span","om-n",x.n),who=el("span",x.p?"om-p":"om-mu",x.p||t("om_empty"));box.appendChild(c);
    function add(cls,icon,label,off,go){var b=btn(cls+(off?" off":""),icon,label,off?t("x_"+off,x.n):null,function(){if(off)EC.toast(t("x_"+off,x.n),true);else go()});b.disabled=wait;g.appendChild(b)}
    if(!o.me){
      c.appendChild(row(EC.flagEl(x.f,x.c,"m"),name,who,right(num("city",x.city)),num("military",EC.short(x.army))));
      if(!x.p){if(o.may)add("r","crown",t("om_pickit"),null,function(){send("take",x.id)});else add("off","crown",t("om_line",o.place+1),null,function(){});c.appendChild(g)}
      return;
    }
    if(!m)return;
    var foe=m.foe.indexOf(x.id)>=0,ally=m.ally.indexOf(x.id)>=0,court=o.me.core===x.id,bar=el("div","om-vs"),i=el("i"),all=m.army+x.army;
    i.style.width=(all>0?Math.max(2,Math.min(98,m.army*100/all)):50)+"%";bar.appendChild(i);bar.appendChild(el("i"));
    c.appendChild(row(EC.flagEl(x.f,x.c,"m"),name,who,foe||ally||court?right(el("span",foe?"om-re":ally?"om-gr":"om-go",t(foe?"om_foe_tag":ally?"om_ally_tag":"om_court_tag"))):null));
    c.appendChild(row(el("span","om-gr",EC.short(m.army)),bar,el("span","om-re",EC.short(x.army))));
    if(foe)add("y","whiteflag",t((o.me.aid||[]).indexOf(x.id)>=0?"om_quit":"om_peace"),null,function(){if((o.me.desk||[]).indexOf(x.id)<0){send("peace",x.id);return}desk=x.id;deskAt=Date.now();send("desk",x.id)});
    else if(court)add("r","fire",t(armed==="rise"?"om_sure":"om_rise"),r.r,function(){twice("rise",function(){send("rise",x.id)})});
    else if(ally)add("y","broken_chain",t(armed===x.id?"om_sure":"om_unally"),null,function(){twice(x.id,function(){send("unally",x.id)})});
    else{add("r","swords",t("om_war"),r.w,function(){send("war",x.id)});add("g","shield",t("om_ally"),r.a,function(){send("ally",x.id)})}
    c.appendChild(g);
  });
}
function speak(){
  var top=0,o=O();o.notes.forEach(function(n){top=Math.max(top,n.id)});
  if(noteSeen==null||top&&top<noteSeen){noteSeen=top;return}
  var said=o.notes.filter(function(n){return n.id>noteSeen});if(!said.length)return;noteSeen=top;
  EC.toast(said.slice(-3).map(function(n){return t((n.k.slice(0,2)==="x_"?"":"n_")+n.k,n.a[0]||"",n.k==="levied"?EC.short(+n.a[1]):n.a[1]||"")}).join("\n"),!said[said.length-1].ok);
}

window.OPENMODE={
  draw:function(){
    var box=$("s-open"),inn=O().me?O().me.id:null;EC.show("s-open");document.body.classList.add("om");
    if(!$("om-map")){var c=el("canvas");c.id="om-map";box.appendChild(c);["om-top","om-card"].forEach(function(id){var d=el("div");d.id=id;box.appendChild(d)});gestures(c)}
    fetchAll();speak();
    if(wasIn!==inn){wasIn=inn;sel=desk=force=open=null;D={stamp:0};armed=null;view=null}
    top();card();
    if(!M.a){fill($("om-card"),"wait",function(b){b.appendChild(el("div","om-bx om-mu",t("om_loading")))});return}
    if(!view)home();drawMap();march();
  },
  off:function(){document.body.classList.remove("om")}
};
})();
