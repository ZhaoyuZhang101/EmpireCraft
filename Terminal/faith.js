// 手机宗教：国教、诸城、教义、教门、辩经、改奉、教廷、圣战(数据见 TerminalHost.Faith、TerminalHost.FaithSee，外壳用 diplomacy.js 的)
(function(){
"use strict";
var EC=window.EC,K=window.PERSONA.kit,D=window.DIPLO.kit,el=EC.el,t=EC.t,sic=EC.sic,button=K.button,face=K.face;
var sub=D.sub,signed=D.signed,tone=D.tone,flag=D.flag,head=D.head,row=D.row,parts=D.parts,foot=D.foot,go=D.go,css2=D.css2;
(function(){var A={cz:{fq_tile:"宗教",fq_state:"国教",fq_towns:"诸城",fq_tenets:"教义",fq_sects:"教门",fq_see:"教廷",fq_seat:"哈里发",fq_war:"圣战",fq_debate:"殿前辩经",fq_convert:"改奉国教",fq_native:"本土",fq_foreign:"外来",fq_have:"奉国教 {0} / {1}",fq_nfree:"空位 {0}",fq_round:"第 {0} 场 · 共 {1} 场",fq_now:"现奉{0}",fq_again:"再点一下就定",fq_year:"/年",fq_odds:"成算 {0}%",fq_never:"无人劝化",fq_ages:"百年以上",fq_years:"约 {0} 年",fq_other:"其他",fq_treat:"待异教",fq_others:"异教之城 {0}",fq_pol_Tolerant:"宽容",fq_pol_PollTax:"加征丁税",fq_pol_Intolerant:"不宽容",fq_p_soft:"相安",fq_p_poll:"钱 +{0}/年",fq_p_poll0:"略有进账",fq_p_hard:"改宗快 · 易反",fq_raise:"兴教",fq_dual:"与{0}并尊",fq_on:"在办",fq_leftyears:"还有 {0} 年",fq_mission:"传教 {0}",fq_mandate:"正统 {0}",fq_nocity:"还没有城",fq_nofaith:"无所奉",fq_homes:"{0} 人",fq_stab:"稳定 {0}",fq_odd:"异教之城",fq_same:"奉国教",fq_turn:"归化",fq_built:"已建成",fq_gain:"归化 +{0}/年",fq_once:"归化 +{0}",fq_mayrise:"或起事",fq_people:"人口 −{0}%",fq_ours:"这城奉的是国教，香火不断",fq_innate:"本有",fq_adopted:"融来的",fq_adoptnote:"取别教之长",fq_from:"自{0}",fq_free:"空位",fq_steward:"教义由{0}定，这里只能看",fq_near:"正在往来",fq_line:"过白线可融",fq_nonear:"眼下没有往来的别教",fq_ready:"可融",fq_nothing:"无可融",fq_more:"还差 {0} 年",fq_soon:"快了",fq_rest:"融后 {0} 年不再融",fq_touch:"往来 {0}/年",fq_friends:"{0} 国好感 {1}",fq_absorb:"融入{0}",fq_force:"声势",fq_peryear:"每年 {0}",fq_absent:"没有",fq_deal:"怎么处置",fq_peryear2:"声势每年 {0}",fq_forcefx:"声势 {0}",fq_norise:"不再起事",fq_revolt:"{0}% 反",fq_whom:"召哪一家上殿",fq_norival:"国中没有能上殿的别教",fq_realm:"国中 {0}%",fq_wit:"才辩 {0}",fq_won:"已胜 {0} 场",fq_speak:"出言助{0}",fq_oddsfx:"胜算 {0}",fq_friendsop:"{0}好感 {1}",fq_otherside:"对家",fq_court:"命百官设问",fq_fair:"胜负难料",fq_both:"令两教同尊",fq_stop:"不再辩",fq_after:"定了胜负",fq_winner:"胜者",fq_loser:"败者",fq_losetowns:"失 {0} 城人心",fq_authority:"教权",fq_crownpower:"君权",fq_seeown:"教廷事务",fq_seeown2:"哈里发之位",fq_dealings2:"与哈里发往来",fq_dealings:"与教廷往来",fq_op:"好感 {0}",fq_fx_crown:"正统大增",fq_fx_penance:"绝罚解除",fq_fx_ban:"或遭绝罚",fq_fx_cold:"教首不悦",fq_fx_split:"教会两分",fq_fx_away:"国中无主",fq_resting:"歇兵，还有 {0} 年",fq_win:"胜算 {0}%",fq_ourmen:"我 {0}",fq_theirmen:"敌 {0}",fq_came:"谁来了",fq_comes:"谁肯来",fq_led:"{0}领兵",fq_nocome:"不来",fq_noally:"没有别国肯来",fq_leading:"本国正领兵",fq_joined:"本国已在军中",fq_effort:"出多少力",fq_sworn:"已应允",fq_men:"兵 {0}",fq_await:"候旨",fq_unwilling:"不忿",fq_found1:"立国教",fq_which:"改奉哪一教",fq_nochoice:"国中、邻国都没有别的教",fq_nearby:"同奉 {0} 国",fq_nonearby:"外无同奉",fq_get:"得",fq_lose:"失",fq_nil:"没有",fq_eased:"得人心之城",fq_ncity:"{0} 座",fq_nfriend:"{0} 国好感",fq_nfoe:"{0} 国好感",fq_legit:"正统",fq_oldtown:"旧教 {0} 城",fq_quiet:"安稳",fq_hearts:"民心",fq_safe:"过半，稳",fq_half:"过半更稳",fq_ripe:"已满五年",fq_ease:"旧人怨轻一半",fq_wait:"要 {0} 年",fq_nobreak:"旧人不走",fq_slow:"归化慢一半",fq_own:"自立一教",fq_setup:"立{0}为国教",fq_to:"改奉{0}"},
ch:{fq_tile:"宗教",fq_state:"國教",fq_towns:"諸城",fq_tenets:"教義",fq_sects:"教門",fq_see:"教廷",fq_seat:"哈里發",fq_war:"聖戰",fq_debate:"殿前辯經",fq_convert:"改奉國教",fq_native:"本土",fq_foreign:"外來",fq_have:"奉國教 {0} / {1}",fq_nfree:"空位 {0}",fq_round:"第 {0} 場 · 共 {1} 場",fq_now:"現奉{0}",fq_again:"再點一下就定",fq_year:"/年",fq_odds:"成算 {0}%",fq_never:"無人勸化",fq_ages:"百年以上",fq_years:"約 {0} 年",fq_other:"其他",fq_treat:"待異教",fq_others:"異教之城 {0}",fq_pol_Tolerant:"寬容",fq_pol_PollTax:"加征丁稅",fq_pol_Intolerant:"不寬容",fq_p_soft:"相安",fq_p_poll:"錢 +{0}/年",fq_p_poll0:"略有進賬",fq_p_hard:"改宗快 · 易反",fq_raise:"興教",fq_dual:"與{0}並尊",fq_on:"在辦",fq_leftyears:"還有 {0} 年",fq_mission:"傳教 {0}",fq_mandate:"正統 {0}",fq_nocity:"還沒有城",fq_nofaith:"無所奉",fq_homes:"{0} 人",fq_stab:"穩定 {0}",fq_odd:"異教之城",fq_same:"奉國教",fq_turn:"歸化",fq_built:"已建成",fq_gain:"歸化 +{0}/年",fq_once:"歸化 +{0}",fq_mayrise:"或起事",fq_people:"人口 −{0}%",fq_ours:"這城奉的是國教，香火不斷",fq_innate:"本有",fq_adopted:"融來的",fq_adoptnote:"取別教之長",fq_from:"自{0}",fq_free:"空位",fq_steward:"教義由{0}定，這裡只能看",fq_near:"正在往來",fq_line:"過白線可融",fq_nonear:"眼下沒有往來的別教",fq_ready:"可融",fq_nothing:"無可融",fq_more:"還差 {0} 年",fq_soon:"快了",fq_rest:"融後 {0} 年不再融",fq_touch:"往來 {0}/年",fq_friends:"{0} 國好感 {1}",fq_absorb:"融入{0}",fq_force:"聲勢",fq_peryear:"每年 {0}",fq_absent:"沒有",fq_deal:"怎麼處置",fq_peryear2:"聲勢每年 {0}",fq_forcefx:"聲勢 {0}",fq_norise:"不再起事",fq_revolt:"{0}% 反",fq_whom:"召哪一家上殿",fq_norival:"國中沒有能上殿的別教",fq_realm:"國中 {0}%",fq_wit:"才辯 {0}",fq_won:"已勝 {0} 場",fq_speak:"出言助{0}",fq_oddsfx:"勝算 {0}",fq_friendsop:"{0}好感 {1}",fq_otherside:"對家",fq_court:"命百官設問",fq_fair:"勝負難料",fq_both:"令兩教同尊",fq_stop:"不再辯",fq_after:"定了勝負",fq_winner:"勝者",fq_loser:"敗者",fq_losetowns:"失 {0} 城人心",fq_authority:"教權",fq_crownpower:"君權",fq_seeown:"教廷事務",fq_seeown2:"哈里發之位",fq_dealings2:"與哈里發往來",fq_dealings:"與教廷往來",fq_op:"好感 {0}",fq_fx_crown:"正統大增",fq_fx_penance:"絕罰解除",fq_fx_ban:"或遭絕罰",fq_fx_cold:"教首不悅",fq_fx_split:"教會兩分",fq_fx_away:"國中無主",fq_resting:"歇兵，還有 {0} 年",fq_win:"勝算 {0}%",fq_ourmen:"我 {0}",fq_theirmen:"敵 {0}",fq_came:"誰來了",fq_comes:"誰肯來",fq_led:"{0}領兵",fq_nocome:"不來",fq_noally:"沒有別國肯來",fq_leading:"本國正領兵",fq_joined:"本國已在軍中",fq_effort:"出多少力",fq_sworn:"已應允",fq_men:"兵 {0}",fq_await:"候旨",fq_unwilling:"不忿",fq_found1:"立國教",fq_which:"改奉哪一教",fq_nochoice:"國中、鄰國都沒有別的教",fq_nearby:"同奉 {0} 國",fq_nonearby:"外無同奉",fq_get:"得",fq_lose:"失",fq_nil:"沒有",fq_eased:"得人心之城",fq_ncity:"{0} 座",fq_nfriend:"{0} 國好感",fq_nfoe:"{0} 國好感",fq_legit:"正統",fq_oldtown:"舊教 {0} 城",fq_quiet:"安穩",fq_hearts:"民心",fq_safe:"過半，穩",fq_half:"過半更穩",fq_ripe:"已滿五年",fq_ease:"舊人怨輕一半",fq_wait:"要 {0} 年",fq_nobreak:"舊人不走",fq_slow:"歸化慢一半",fq_own:"自立一教",fq_setup:"立{0}為國教",fq_to:"改奉{0}"},
en:{fq_tile:"Faith",fq_state:"State",fq_towns:"Cities",fq_tenets:"Creed",fq_sects:"Sects",fq_see:"See",fq_seat:"Caliph",fq_war:"Holy war",fq_debate:"Court debate",fq_convert:"Convert",fq_native:"Native",fq_foreign:"Foreign",fq_have:"{0} / {1} faithful",fq_nfree:"{0} free",fq_round:"Round {0} of {1}",fq_now:"Now {0}",fq_again:"Tap again to decide",fq_year:"/yr",fq_odds:"{0}% odds",fq_never:"No teachers",fq_ages:"Over a century",fq_years:"{0} years",fq_other:"Others",fq_treat:"Other faiths",fq_others:"Their cities: {0}",fq_pol_Tolerant:"Tolerate",fq_pol_PollTax:"Poll tax",fq_pol_Intolerant:"Suppress",fq_p_soft:"Peaceful",fq_p_poll:"+{0}/yr",fq_p_poll0:"Small income",fq_p_hard:"Faster, riskier",fq_raise:"Raise the faith",fq_dual:"Beside {0}",fq_on:"Under way",fq_leftyears:"{0} years left",fq_mission:"Mission {0}",fq_mandate:"Legitimacy {0}",fq_nocity:"No cities yet",fq_nofaith:"None",fq_homes:"{0} people",fq_stab:"Stability {0}",fq_odd:"Other faith",fq_same:"State faith",fq_turn:"Turning",fq_built:"Built",fq_gain:"+{0}/yr",fq_once:"Turning +{0}",fq_mayrise:"May rise",fq_people:"−{0}% people",fq_ours:"This city keeps the state faith",fq_innate:"Its own",fq_adopted:"Adopted",fq_adoptnote:"Learned from others",fq_from:"From {0}",fq_free:"Free",fq_steward:"{0} decides the creed. View only",fq_near:"In contact",fq_line:"Past the line, ready",fq_nonear:"No contact with other faiths",fq_ready:"Ready",fq_nothing:"Nothing new",fq_more:"{0} yr more",fq_soon:"Soon",fq_rest:"Then {0} years' rest",fq_touch:"Contact {0}/yr",fq_friends:"{0} realms {1}",fq_absorb:"Adopt {0}",fq_force:"Strength",fq_peryear:"{0} a year",fq_absent:"None",fq_deal:"What to do",fq_peryear2:"{0} a year",fq_forcefx:"Strength {0}",fq_norise:"No rising",fq_revolt:"{0}% revolt",fq_whom:"Whom to summon",fq_norival:"No rival faith to summon",fq_realm:"{0}% here",fq_wit:"Wit {0}",fq_won:"Won {0}",fq_speak:"Speak for {0}",fq_oddsfx:"Odds {0}",fq_friendsop:"{0} {1}",fq_otherside:"Rival's friends",fq_court:"Let the court ask",fq_fair:"Even odds",fq_both:"Honour both",fq_stop:"Ends the debate",fq_after:"The outcome",fq_winner:"Winner",fq_loser:"Loser",fq_losetowns:"{0} cities waver",fq_authority:"Church",fq_crownpower:"Crown",fq_seeown:"Affairs of the see",fq_seeown2:"Affairs of the caliph",fq_dealings2:"Dealings",fq_dealings:"Dealings",fq_op:"Opinion {0}",fq_fx_crown:"More legitimacy",fq_fx_penance:"Ban lifted",fq_fx_ban:"May be banned",fq_fx_cold:"Displeases them",fq_fx_split:"Splits the faith",fq_fx_away:"Ruler away",fq_resting:"{0} years of rest",fq_win:"{0}% to win",fq_ourmen:"Ours {0}",fq_theirmen:"Theirs {0}",fq_came:"Who came",fq_comes:"Who will come",fq_led:"Led by {0}",fq_nocome:"No",fq_noally:"No other realm will come",fq_leading:"This realm leads the host",fq_joined:"This realm is with the host",fq_effort:"How much to give",fq_sworn:"Pledged",fq_men:"{0} men",fq_await:"Awaits",fq_unwilling:"Indignant",fq_found1:"Set a state faith",fq_which:"Which faith",fq_nochoice:"No other faith here or nearby",fq_nearby:"{0} realms share it",fq_nonearby:"No realm shares it",fq_get:"Gains",fq_lose:"Losses",fq_nil:"None",fq_eased:"Cities won over",fq_ncity:"{0}",fq_nfriend:"{0} realms",fq_nfoe:"{0} realms",fq_legit:"Legitimacy",fq_oldtown:"{0} old cities",fq_quiet:"Calm",fq_hearts:"Hearts",fq_safe:"Over half",fq_half:"Half is safer",fq_ripe:"Ready",fq_ease:"Half the anger",fq_wait:"{0} years",fq_nobreak:"No one leaves",fq_slow:"Half the pace",fq_own:"Own church",fq_setup:"Adopt {0}",fq_to:"Turn to {0}"}};for(var l in A)for(var k in A[l])EC.T[l][k]=A[l][k]})();
var css=document.createElement("style");css.textContent=
".fq-d{flex:none;display:inline-block;width:12px;height:12px;border:2px solid #120c08;box-sizing:content-box}.fq-x{display:flex;height:16px;border:2px solid #0f0d0a;margin:8px 0 5px}.fq-x i{height:100%}"+
".fq-l{display:flex;flex-wrap:wrap;gap:4px 12px;font-size:13.5px;margin-bottom:8px;color:var(--soft)}.fq-l span{display:inline-flex;align-items:center;gap:5px;white-space:nowrap}.fq-l b{font-weight:400;color:var(--mute)}"+
".fq-m{position:relative;border:2px solid #0f0d0a;outline:2px solid #7a6132;outline-offset:-4px;margin-bottom:7px;background:#16212a;line-height:0;touch-action:pan-y}.fq-m canvas{display:block;width:100%;image-rendering:pixelated}.fq-m>div{position:absolute;inset:0;pointer-events:none;overflow:hidden}.fq-m u{position:absolute;width:6px;height:6px;margin:-5px 0 0 -5px;background:#fff6dc;border:2px solid #120c08;box-sizing:content-box}.fq-m u.cap{background:#E8BC55;width:8px;height:8px}.fq-m u.s{width:2px;height:2px;margin:-3px 0 0 -3px;background:#cfc6a4}.fq-m em{position:absolute;transform:translate(-50%,5px);font-style:normal;font-size:13px;line-height:1.1;color:#fff4d8;z-index:1;text-shadow:1px 0 #000,-1px 0 #000,0 1px #000,0 -1px #000;white-space:nowrap}"+
".fq-t{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:6px;margin-bottom:7px}.fq-t>*{margin:0;min-height:62px;padding:6px 3px;box-sizing:border-box;background:#241f15;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 2px #8a6a30;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:2px;font-size:14px;line-height:1.2;text-align:center;color:var(--ink);overflow-wrap:anywhere}.fq-t small{font-size:12px;color:var(--mute);line-height:1.2}.fq-t .in{background:#1b2a2e;box-shadow:inset 0 0 0 2px #8FB8BC}.fq-t .no{background:#1a1c17;box-shadow:inset 0 0 0 2px #3a3e33;color:#7d8377}.fq-t .no img{filter:grayscale(1) brightness(.6)}.fq-t .bad{background:#2e1b17;box-shadow:inset 0 0 0 2px #D0604C}"+
"#app .fq-t>button{clip-path:none;min-height:62px}.fq-t>button.on{background:#2c2418;box-shadow:inset 0 0 0 2px #e8bc55}.fq-s{padding:7px 8px!important}.fq-s .h{display:flex;align-items:center;gap:6px;font-size:15px;margin-bottom:5px}.fq-s .h b{margin-left:auto;font-weight:400}.fq-s .b{display:flex;gap:8px;align-items:center;font-size:13.5px;line-height:1.35}"+
".fq-g{font-size:14px;line-height:1.5}.fq-g>div{display:flex;justify-content:space-between;gap:6px}.fq-a{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:5px;margin-bottom:7px}.fq-a>div{background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;padding:6px 2px;text-align:center;font-size:13px;line-height:1.25;min-width:0}.fq-a>div>span{display:block;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.fq-a .flag{width:38px;margin:0 auto 3px}";
document.head.appendChild(css);

var BLUE="#8FB8BC",GREEN="#7DB86A",GOLD="#E8BC55",RED="#D0604C";
function dot(c,big){var i=el("i","fq-d");i.style.background=c||"#777";if(big)i.style.width=i.style.height="18px";return i}
function meter(v,color,mark){var m=el("div","rq-m"),i=el("i");i.style.cssText="width:"+Math.max(0,Math.min(100,v))+"%;background:"+color;m.appendChild(i);if(mark!=null){var u=el("u");u.style.left="calc("+Math.max(0,Math.min(100,mark))+"% - 1px)";m.appendChild(u)}return m}
function line(a,v,color,mark,b,cls){var r=el("div","rq-r");r.appendChild(el("span","a",a));r.appendChild(meter(v,color,mark));if(b!=null)r.appendChild(el("span","b "+(cls||""),b));return r}
function hint(text){return el("div","dq-hint",text)}
// 一样办法：点一下亮，再点一下发；办不成的点了说缘由
function act(box,key,x,fxs,fn){
  var hot=D.armed(key),long=x.off&&x.off.length>(EC.lang()==="en"?26:12);
  box.appendChild(row(sic(x.i,24),x.n,x.off&&long?x.off:hot?t("fq_again"):null,x.off?(long?null:x.off):parts(fxs),function(){if(x.off){EC.toast(x.n+"："+x.off,true);return}D.twice(key,fn)},(hot||x.on?"on":"")+(x.off?" no":"")));
}
// 钱：正的进账、负的开销
function coin(v,yearly){return v?[(v>0?"+":"−")+EC.short(Math.abs(v))+(yearly?t("fq_year"):""),v>0?"ps-gr":"ps-go"]:null}
function fx(key,v,bad){return v?[t(key,signed(v)),(v>0)!==!!bad?"ps-gr":"ps-re"]:null}
function pct(key,v,bad){return v?[t(key,signed(v)+"%"),(v>0)!==!!bad?"ps-gr":"ps-re"]:null}
function odds(v){return[t("fq_odds",v),"ps-go"]}
function years(y){return y<0?t("fq_never"):y>99?t("fq_ages"):t("fq_years",y)}
function steps(box,names,now){var s=el("div","dq-st");names.forEach(function(n,i){s.appendChild(el("div",i===now?"on":i<now?"p":"",n))});box.appendChild(s)}
function say(s,w,mood,text){D.speak(s,w.name,w.title,mood||w.mood,text)}
function state(d,bg,x,w){var s=D.stage(d,bg);if(d.who){K.figure(s,d.who.look,d.who.kin,x||"50%",w||150);say(s,d.who,d.mood,d.say)}return s}
function cell(x){var b=el("div",x.k);b.appendChild(sic(x.i,24));b.appendChild(el("span",null,x.n));if(x.v)b.appendChild(el("small",null,x.v));return b}
function title(x,right){var h=el("div","h");h.appendChild(dot(x.c));h.appendChild(el("span",null,x.n));if(right!=null){var b=el("b",null,right);b.style.color=x.c;h.appendChild(b)}return h}
function split(v,a,b){var x=el("div","fq-x"),i=el("i"),j=el("i");x.style.marginTop="0";i.style.cssText="width:"+v+"%;background:"+a;j.style.cssText="flex:1;background:"+b;x.appendChild(i);x.appendChild(j);return x}

// ───── ① 国教 ─────
function pageState(box,d){
  box.appendChild(state(d,"shrine"));if(d.bar)box.appendChild(hint(d.bar));
  var x=el("div","fq-x"),l=el("div","fq-l"),rest=100;
  d.shares.forEach(function(q){rest-=q.v;var i=el("i");i.style.cssText="width:"+q.v+"%;background:"+q.c;x.appendChild(i);var s=el("span");s.appendChild(dot(q.c));s.appendChild(document.createTextNode(q.n));s.appendChild(el("b",null,q.v+"%"));l.appendChild(s)});
  if(rest>0){var r=el("i");r.style.cssText="flex:1;background:#3a3e33";x.appendChild(r)}if(rest>1){var s=el("span");s.appendChild(dot("#3a3e33"));s.appendChild(document.createTextNode(t("fq_other")));s.appendChild(el("b",null,rest+"%"));l.appendChild(s)}
  box.appendChild(x);box.appendChild(l);
  box.appendChild(head("hands",t("fq_treat"),t("fq_others",d.others)));
  var a=el("div","dq-ag three");
  [["Tolerant",t("fq_p_soft"),"sub"],["PollTax",d.poll?t("fq_p_poll",EC.short(d.poll)):t("fq_p_poll0"),"ps-go"],["Intolerant",t("fq_p_hard"),"ps-re"]].forEach(function(p){
    var on=d.policy===p[0],key="p:"+p[0],hot=D.armed(key),b=button((on||hot?"on":"")+(d.policyOff&&!on?" no":""),function(){if(on)return;if(d.policyOff){EC.toast(d.policyOff,true);return}D.twice(key,function(){D.send("fai:policy",p[0],null,t("fq_pol_"+p[0]))})});
    b.appendChild(el("span",null,t("fq_pol_"+p[0])));b.appendChild(el("small",p[2],hot?t("fq_again"):p[1]));a.appendChild(b)});
  box.appendChild(css2(a,"margin-bottom:7px"));
  box.appendChild(head("temple",t("fq_raise"),d.dual?t("fq_dual",d.dual.n):null));
  d.works.forEach(function(w){act(box,"w:"+w.id,w,[w.id==="ordain"&&w.on?[t("fq_on"),"ps-go"]:null,w.left?[t("fq_leftyears",w.left),"ps-go"]:null,coin(w.money,w.id==="ordain"),pct("fq_mission",w.v),fx("fq_mandate",w.mandate)],function(){D.send("fai:work",w.id,null,w.n)})});
  box.appendChild(row(sic("sentencing",24),t("fq_debate"),null,parts([d.debate?[d.debate,"ps-go"]:d.debateOff?[d.debateOff,"sub"]:null,["›",""]]),function(){go("fa:debate",true)},d.debate?"on":""));
  box.appendChild(row(sic("broken_chain",24),t("fq_convert"),null,"›",function(){go("fa:convert",true)}));
}

// ───── ② 诸城 ─────
function shade(c,k){var n=parseInt((c||"#555555").slice(1),16);return"rgb("+[n>>16,n>>8&255,n&255].map(function(v){return Math.max(0,Math.min(255,Math.round(v*k)))}).join(",")+")"}
function cityMap(d){
  var W=d.w,H=d.h,g=new Int16Array(W*H).fill(-1),r=d.runs,i,x,y,k;for(i=0;i<r.length;i+=4)for(x=0;x<r[i+2];x++)g[r[i]*W+r[i+1]+x]=r[i+3];
  // 太扁、太长的国四周补水，图总是差不多大
  var show=Math.max(H,Math.round(W*.5)),tall=Math.min(show,Math.round(W*.86)),wide=Math.max(W,Math.round(H/.86)),ox=(wide-W)/2|0,oy=Math.max(0,(tall-H)/2|0),hh=Math.max(H,tall);k=Math.max(6,Math.round(400/wide));
  var m=el("div","fq-m"),cv=document.createElement("canvas"),c=cv.getContext("2d");cv.width=wide*k;cv.height=hh*k;c.fillStyle="#1b2c38";c.fillRect(0,0,cv.width,cv.height);c.fillStyle="#203543";for(y=3;y<hh*k;y+=9)for(x=(y*7)%13;x<wide*k;x+=26)c.fillRect(x,y,9,1);
  function at(a,b){return a<0||b<0||a>=W||b>=H?-1:g[b*W+a]}
  var pick=-1;d.cities.forEach(function(q,n){if(q.id===d.pick)pick=n});
  function faith(n){return n<0?-9:d.cities[n].f}
  for(y=0;y<H;y++)for(x=0;x<W;x++){var n=at(x,y);if(n<0)continue;var q=d.cities[n],col=q.f<0?"#6d7266":d.faiths[q.f].c,px=(x+ox)*k,py=(y+oy)*k;c.fillStyle=shade(col,n===pick?1.02:.74);c.fillRect(px,py,k,k);
    [[1,0,k-1,0,1,k],[-1,0,0,0,1,k],[0,1,0,k-1,k,1],[0,-1,0,0,k,1]].forEach(function(e){var o=at(x+e[0],y+e[1]);if(o===n)return;var edge=n===pick||o===pick,big=faith(o)!==faith(n),w=edge||big?2:1;c.fillStyle=n===pick?"#fff6dc":big?"#14130f":shade(col,.5);c.fillRect(px+(e[0]===1?k-w:0),py+(e[1]===1?k-w:0),e[0]?w:k,e[1]?w:k)})}
  m.appendChild(cv);var o=el("div"),used=[];m.appendChild(o);
  // 城名挤在一处时只留大城的
  d.cities.map(function(q,n){return[q,n]}).sort(function(a,b){return(b[1]===pick)-(a[1]===pick)||b[0].cap-a[0].cap||b[0].z-a[0].z}).forEach(function(p){var q=p[0];if(q.x<0)return;var l=(q.x+ox)/wide*100,top=(q.y+oy)/hh*100,u=el("u",q.cap?"cap":"");u.style.left=l+"%";u.style.top=top+"%";o.appendChild(u);
    var half=Math.max(5,q.n.length*(EC.lang()==="en"?1.1:2)),hit=used.some(function(z){return Math.abs(z[0]-l)<z[2]+half&&Math.abs(z[1]-top)<9});if(hit||top>93){if(!q.cap)u.className="s";return}used.push([l,top,half]);var e=el("em",null,q.n);e.style.left=Math.max(half,Math.min(100-half,l))+"%";e.style.top=top+"%";o.appendChild(e)});
  m.onclick=function(e){var b=cv.getBoundingClientRect(),cx=Math.floor((e.clientX-b.left)/b.width*wide)-ox,cy=Math.floor((e.clientY-b.top)/b.height*hh)-oy,best=-1,far=9;for(var a=-2;a<=2;a++)for(var f=-2;f<=2;f++){var n=at(cx+a,cy+f),v=Math.abs(a)+Math.abs(f);if(n>=0&&v<far){far=v;best=n}}if(best>=0)go("fa:towns:"+d.cities[best].id)};
  return m;
}
function pageTowns(box,d){
  if(!d.cities){box.appendChild(sub(t("fq_nocity"),"c"));return}
  box.appendChild(cityMap(d));
  var l=el("div","fq-l");l.style.justifyContent="center";d.faiths.slice(0,6).forEach(function(q){var s=el("span");s.appendChild(dot(q.c));s.appendChild(document.createTextNode(q.n));l.appendChild(s)});box.appendChild(l);
  var x=d.town,c=el("div","ps-c fq-s"),h=el("div","h");h.appendChild(dot(x.faith?x.faith.c:"#6d7266"));h.appendChild(el("span",null,x.n));h.appendChild(el("span","sub",(x.faith?x.faith.n:t("fq_nofaith"))+" · "+t("fq_homes",EC.short(x.people))));
  h.appendChild(el("b",x.loss?"ps-re":x.hetero?"ps-go":"ps-gr",x.loss?t("fq_stab","−"+x.loss):x.hetero?t("fq_odd"):t("fq_same")));c.appendChild(h);
  if(x.p!=null)c.appendChild(css2(line(t("fq_turn"),x.p,BLUE,null,years(x.y),x.y<0?"ps-re":""),"margin:0"));box.appendChild(c);
  if(d.bar)box.appendChild(hint(d.bar));
  (x.acts||[]).forEach(function(a){
    act(box,"t:"+a.id,a,a.built?[[t("fq_built"),"ps-go"],[t("fq_gain",a.gain),"ps-gr"]]:[a.on?[t("fq_on"),"ps-go"]:null,coin(a.money,a.id==="preach"),a.gain?[t("fq_gain",a.gain),"ps-gr"]:null,a.once?[t("fq_once",a.once),"ps-gr"]:null,a.odds!=null?odds(a.odds):null,a.id==="force"?[t("fq_mayrise"),"ps-re"]:null,a.people?[t("fq_people",a.people),"ps-re"]:null],function(){if(a.built){EC.toast(t("fq_built"));return}D.send("fai:town",x.id,a.id,a.n)});
  });
  if(!x.acts)box.appendChild(sub(t("fq_ours"),"c"));
}

// ───── ③ 教义 ─────
function pageTenets(box,d){
  function tn(x,cls,small){var b=button(cls,function(){EC.toast(x.n+"："+x.d)});b.appendChild(sic(x.i,24));b.appendChild(el("span",null,x.n));if(small)b.appendChild(el("small",null,small));return b}
  box.appendChild(head("open_book",t("fq_innate")));var g=el("div","fq-t");d.innate.forEach(function(x){g.appendChild(tn(x,""))});box.appendChild(g);
  box.appendChild(head("hands",t("fq_adopted"),t("fq_adoptnote")));g=el("div","fq-t");d.own.forEach(function(x){g.appendChild(tn(x,"in",x.from?t("fq_from",x.from):""))});for(var i=0,n=Math.min(d.free,3-d.own.length%3);i<n;i++)g.appendChild(cell({i:"lock",n:t("fq_free"),k:"no"}));if(g.children.length)box.appendChild(g);
  if(d.steward)box.appendChild(hint(t("fq_steward",d.steward)));
  box.appendChild(head("globe",t("fq_near"),t("fq_line")));if(!d.near.length)box.appendChild(sub(t("fq_nonear"),"c"));
  d.near.forEach(function(x){
    var b=button("ps-op"+(x.id===d.pick?" on":""),function(){go("fa:tenets:"+x.id)}),l=el("div","ps-l");css2(b,"padding:6px 9px");l.appendChild(dot(x.c));l.appendChild(css2(el("span",null,x.n),"flex:none;width:96px;line-height:1.25;overflow:hidden"));l.appendChild(meter(x.v,x.v>=d.mark?GREEN:GOLD,d.mark));
    l.appendChild(css2(el("span",x.ok?"ps-gr":"sub",x.ok?t("fq_ready"):!x.count?t("fq_nothing"):x.y?t("fq_more",x.y):t("fq_soon")),"flex:none;width:74px;text-align:right;font-size:13.5px"));b.appendChild(l);box.appendChild(b)});
  if(!d.source)return;
  if(d.list.length>1){var s=el("div","dq-strip");d.list.forEach(function(x){var b=button(d.tenet&&x.id===d.tenet.id?"on":"",function(){go("fa:tenets:"+d.pick+"-"+x.id)});b.appendChild(sic(x.i,20));b.appendChild(el("span",null,x.n));s.appendChild(b)});box.appendChild(s)}
  if(d.tenet){var c=el("div","ps-c fq-s"),h=title({c:d.source.c,n:d.tenet.n});h.appendChild(el("b","sub",t("fq_rest",d.rest)));c.appendChild(h);c.appendChild(el("div","rq-d",d.tenet.d));box.appendChild(c)}
  d.acts.forEach(function(a){act(box,"x:"+a.id,a,a.id==="translate"?[a.on?[t("fq_on"),"ps-go"]:null,coin(a.money,true),[t("fq_touch","+"+a.gain),"ps-gr"]]:[fx("fq_mandate",a.mandate),a.friends?[t("fq_friends",a.friends,signed(a.op)),"ps-re"]:null],function(){D.send("fai:"+a.id,d.pick,null,a.n)})});
  if(d.off){if(!d.steward)foot(box,hint(d.off));return}
  var key="absorb",b=button("ps-btn w",function(){D.twice(key,function(){D.send("fai:absorb",d.pick,d.tenet.id,d.tenet.n)})});b.textContent=D.armed(key)?t("fq_again"):t("fq_absorb",d.tenet.n)+(d.mandate?" · "+t("fq_mandate",signed(d.mandate)):"");foot(box,b);
}

// ───── ④ 教门 ─────
function pageSects(box,d){
  steps(box,d.stages,d.name?d.stage:-1);
  if(d.name)box.appendChild(line(t("fq_force"),d.v,d.v>=d.mark*.69?RED:d.v>=d.mark*.4?"#c8803f":GOLD,d.mark,d.mark+" "+d.stages[3],"ps-re"));
  box.appendChild(state(d,d.name?"night":"shrine"));
  var g=el("div","fq-t");d.causes.forEach(function(x){g.appendChild(cell({i:x.i,n:x.n,k:x.on?"bad":"no",v:x.on?t("fq_peryear",signed(x.v)):t("fq_absent")}))});box.appendChild(g);
  if(!d.name){if(d.bar)box.appendChild(hint(d.bar));return}
  box.appendChild(head("eye",t("fq_deal"),t("fq_peryear2",signed(d.year))));if(d.known)box.appendChild(hint(d.known));
  d.acts.forEach(function(a){act(box,"s:"+a.id,a,[coin(a.money),a.v?[t("fq_forcefx",signed(a.v)),"ps-gr"]:null,a.id==="seal"?[t("fq_norise"),"ps-gr"]:null,pct("fq_mission",a.mission),a.odds!=null?odds(a.odds):null,a.revolt?[t("fq_revolt",a.revolt),"ps-re"]:null],function(){D.send("fai:sect",a.id,null,a.n)})});
}

// ───── ⑤ 殿前辩经 ─────
function pageDebate(box,d){
  if(!d.a){
    steps(box,d.rounds,-1);box.appendChild(state(d,"throne"));box.appendChild(head("people",t("fq_whom")));if(!d.rivals.length)box.appendChild(sub(t("fq_norival"),"c"));
    d.rivals.forEach(function(x){act(box,"d:"+x.id,{i:"open_book",n:x.n,off:d.off},[[t("fq_realm",x.v),"sub"],coin(-d.cost)],function(){D.send("fai:debate",x.id,null,x.n)})});if(d.off&&!d.rivals.length)return;ends(box,d);return;
  }
  steps(box,d.rounds,d.stage);var s=D.stage(d,"throne"),w=d[d.turn].who;K.figure(s,d.a.who.look,d.a.who.kin,"25%",140);K.figure(s,d.b.who.look,d.b.who.kin,"75%",140);say(s,w,null,d.say);box.appendChild(s);
  var two=el("div","dq-2");[["a",d.odds],["b",100-d.odds]].forEach(function(q){var x=d[q[0]],c=el("div","ps-c fq-s");c.appendChild(title(x,q[1]+"%"));var b=el("div","b"),n=el("div");b.appendChild(face(x.who.look,x.who.kin));n.appendChild(el("div",null,t("fq_wit",x.wit)));n.appendChild(el("div","sub",t("fq_won",x.won)));b.appendChild(n);c.appendChild(b);two.appendChild(c)});box.appendChild(two);
  box.appendChild(split(d.odds,d.a.c,d.b.c));if(d.off)box.appendChild(hint(d.off));
  [["a",d.a],["b",d.b]].forEach(function(q){act(box,"r:"+q[0],{i:"crown",n:t("fq_speak",q[1].n),off:d.off},[[t("fq_oddsfx","+"+d.help+"%"),"ps-gr"],[t("fq_friendsop",t("fq_otherside"),"−"+d.op),"ps-re"]],function(){D.send("fai:round",q[0],null,q[1].n)})});
  act(box,"r:court",{i:"diet",n:t("fq_court"),off:d.off},[[t("fq_fair"),"ps-go"],fx("fq_mandate",d.mandate)],function(){D.send("fai:round","court",null,t("fq_court"))});
  act(box,"r:honour",{i:"hands",n:t("fq_both"),off:d.honourOff},[[t("fq_stop"),"sub"]],function(){D.send("fai:honour",d.b.id,null,t("fq_both"))});ends(box,d);
}
function ends(box,d){box.appendChild(head("seal",t("fq_after")));var two=el("div","dq-2");[["fq_winner",t("fq_mission","+"+d.mission+"%"),"ps-gr"],["fq_loser",t("fq_losetowns",d.towns),"ps-re"]].forEach(function(q){two.appendChild(row(null,t(q[0]),null,parts([[q[1],q[2]]])))});box.appendChild(two)}

// ───── ⑥ 教廷 ─────
function pageSee(box,d){
  if(!d.cells){box.appendChild(sub(d.off,"c"));return}
  box.appendChild(state(d,d.caliph?"shrine":"nave"));box.appendChild(css2(line(t("fq_authority"),d.authority,"#e3d39a",null,String(d.authority)),"margin-top:8px"));if(d.crown>=0)box.appendChild(line(t("fq_crownpower"),d.crown,RED,null,String(d.crown)));
  if(d.cells.length){var g=el("div","fq-t");if(d.cells.length===2)g.style.gridTemplateColumns="1fr 1fr";d.cells.forEach(function(x){g.appendChild(cell(x))});box.appendChild(g)}
  box.appendChild(head("keys",t(d.own?(d.caliph?"fq_seeown2":"fq_seeown"):d.caliph?"fq_dealings2":"fq_dealings"),d.seat));if(d.bar)box.appendChild(hint(d.bar));
  d.acts.forEach(function(a){var old=/^papal_/.test(a.id);act(box,"e:"+a.id+(a.target||""),a,[a.on?[t("fq_on"),"ps-go"]:null,coin(a.money,a.yearly),a.op?fx("fq_op",a.op):null,fx("fq_mandate",a.mandate),a.odds!=null?odds(a.odds):null,a.fx?[t("fq_fx_"+a.fx),a.fx==="crown"||a.fx==="penance"?"ps-gr":"ps-re"]:null],function(){D.send(old?a.id:"fai:"+a.id,a.target||null,null,a.n)})});
  box.appendChild(row(sic("swords",24),t("fq_war"),null,parts([[d.war,d.hot&&d.hot.see?"ps-go":"sub"],["›",""]]),function(){go("fa:war",true)},d.hot&&d.hot.see?"on":""));
}

// ───── ⑦ 圣战 ─────
function pageWar(box,d){
  if(!d.stages){box.appendChild(sub(d.off,"c"));return}
  steps(box,d.stages,d.stage);box.appendChild(state(d,"war"));
  if(d.rest)box.appendChild(hint(t("fq_resting",d.rest)));
  if(d.target){
    var c=el("div","ps-c fq-s"),h=el("div","h");h.appendChild(css2(flag(d.target),"width:28px;flex:none"));h.appendChild(el("span",null,d.target.n));h.appendChild(el("span","sub",d.target.why));h.appendChild(el("b","ps-go",t("fq_win",d.odds)));c.appendChild(h);
    c.appendChild(css2(split(d.odds,GREEN,RED),"margin-bottom:3px"));var r=el("div","fq-g"),q=el("div");q.appendChild(el("span","ps-gr",t("fq_ourmen",EC.short(d.ours))));q.appendChild(el("span","ps-re",t("fq_theirmen",EC.short(d.theirs))));r.appendChild(q);c.appendChild(r);box.appendChild(c);
    box.appendChild(head("banners",t(d.stage===2?"fq_came":"fq_comes"),t("fq_led",d.leader)));
    if(d.allies.length){var g=el("div","fq-a");d.allies.forEach(function(x){var b=el("div");b.appendChild(flag(x));b.appendChild(el("span",null,x.n));b.appendChild(el("span",d.stage===2||x.v>=50?"ps-gr":x.v>=15?"ps-go":"ps-re",d.stage===2?EC.short(x.men):x.v<5?t("fq_nocome"):x.v+"%"));g.appendChild(b)});box.appendChild(g)}else box.appendChild(sub(t("fq_noally"),"c"));
  }
  if(d.mine==="leading"||d.mine==="joined")box.appendChild(hint(t("fq_"+d.mine)));
  if(d.acts){box.appendChild(head("swords",t("fq_effort")));d.acts.forEach(function(a){act(box,"l:"+a.id,a,[a.on?[t("fq_sworn"),"ps-go"]:null,coin(a.money),a.men?[t("fq_men",EC.short(a.men)),""]:null,fx("fq_mandate",a.mandate),fx("fq_op",a.op),a.fx?[t("fq_fx_"+a.fx),"ps-re"]:null],function(){D.send("fai:pledge",a.id,null,a.n)})})}
  if(d.call)act(box,"call",{i:"banners",n:d.call.n,off:d.call.off},[coin(d.call.money),odds(d.call.odds)],function(){D.send("fai:call",null,null,d.call.n)});
}

// ───── ⑧ 改奉国教 ─────
function pageConvert(box,d){
  var s=D.stage(d,"shrine");if(d.guest)K.figure(s,d.guest.look,d.guest.kin,"26%",140);if(d.who){K.figure(s,d.who.look,d.who.kin,d.guest?"74%":"50%",d.guest?140:150);say(s,d.who,t(d.none?"fq_await":"fq_unwilling"),d.say)}box.appendChild(s);
  if(d.bar)box.appendChild(hint(d.bar));
  box.appendChild(head("globe",t(d.none?"fq_found1":"fq_which")));if(!d.choices.length)box.appendChild(sub(t("fq_nochoice"),"c"));
  var a=el("div","dq-ag three");d.choices.slice(0,6).forEach(function(x){var b=button(x.id===d.pick?"on":"",function(){go("fa:convert:"+x.id)});b.appendChild(dot(x.c,true));b.appendChild(el("span",null,x.n));b.appendChild(el("small","ps-go",t("fq_realm",x.v)));b.appendChild(el("small","sub",x.near?t("fq_nearby",x.near):t("fq_nonearby")));a.appendChild(b)});box.appendChild(css2(a,"margin-bottom:7px"));
  if(!d.pick)return;
  var two=el("div","dq-2");
  function list(key,color,rows){var c=el("div","ps-c fq-s fq-g"),h=el("div",null,t(key));h.style.color=color;c.appendChild(h);rows.filter(Boolean).forEach(function(q){var r=el("div");r.appendChild(el("span",null,q[0]));r.appendChild(el("span",q[2],q[1]));c.appendChild(r)});if(c.children.length<2)c.appendChild(el("div","sub",t("fq_nil")));return c}
  two.appendChild(list("fq_get",GREEN,[d.eased?[t("fq_eased"),t("fq_ncity",d.eased),"ps-gr"]:null,d.friends?[t("fq_nfriend",d.friends),signed(d.op),"ps-gr"]:null]));
  two.appendChild(list("fq_lose",RED,[d.loss?[t("fq_legit"),signed(-Math.abs(d.loss)),"ps-re"]:null,d.foes?[t("fq_nfoe",d.foes),signed(-d.op),"ps-re"]:null,d.oldTowns?[t("fq_oldtown",d.oldTowns),d.revolt?t("fq_revolt",d.revolt):t("fq_quiet"),d.revolt?"ps-re":"ps-gr"]:null]));box.appendChild(two);
  box.appendChild(line(t("fq_hearts"),d.share,d.share>=50?GREEN:GOLD,50,t(d.share>=50?"fq_safe":"fq_half"),"ps-go"));
  (d.acts||[]).forEach(function(x){act(box,"c:"+x.id,x,x.id==="prince"?[x.on?[x.ready?t("fq_ripe"):t("fq_leftyears",x.left),"ps-go"]:null,[t("fq_ease"),"ps-gr"],x.on?null:[t("fq_wait",x.left),"sub"]]:[x.on?[t("fq_on"),"ps-go"]:null,[t("fq_nobreak"),"ps-gr"],[t("fq_slow"),"ps-re"]],function(){D.send("fai:"+x.id,d.pick,null,x.n)})});
  if(d.off)box.appendChild(hint(d.off));
  var f=el("div","dq-2"),n=0;function btn(key,text,cls,off,fn){n++;var b=button("ps-btn w rq-b "+cls,function(){if(off){EC.toast(text+"："+off,true);return}D.twice(key,fn)});b.textContent=D.armed(key)?t("fq_again"):text;f.appendChild(b)}
  if(!d.none)btn("found",t("fq_own"),"k",d.foundOff,function(){D.send("fai:found",null,null,t("fq_own"))});
  btn("convert",t(d.none?"fq_setup":"fq_to",d.pickName),d.off?"k":"",d.off,function(){D.send("fai:convert",d.pick,null,d.pickName)});if(n<2)f.style.gridTemplateColumns="1fr";foot(box,f);
}

// ───── 挂上去 ─────
var PAGES={state:pageState,towns:pageTowns,tenets:pageTenets,sects:pageSects,debate:pageDebate,see:pageSee,war:pageWar,convert:pageConvert},ICONS={state:"temple",towns:"city",tenets:"open_book",sects:"fire",debate:"sentencing",see:"keys",war:"swords",convert:"globe"},last={hot:{},see:false};
function part(w){return w.split(":")[1]}
DIPLO.extend("fa",{
  home:function(){return"fa:state"},
  title:function(w,d){
    var k=part(w),n=t("fq_"+k),r="";if(d&&d.gone)d=null;if(d&&d.hot)last=d;
    if(d){if(d.none&&k!=="towns"){k="convert";n=t("fq_found1")}
      if(k==="state"&&d.faith){n=d.faith.n;r=t("fq_state")+" · "+t(d.native?"fq_native":"fq_foreign")}
      if(k==="towns"&&d.cities)r=t("fq_have",d.same,d.cities.length);if(k==="tenets"&&d.innate)r=t("fq_nfree",d.free);if(k==="sects"&&d.name){n=d.name;r=d.town}
      if(k==="debate"&&d.a)r=t("fq_round",d.stage+1,d.rounds.length);if(k==="see"){n=t(d.caliph?"fq_seat":"fq_see");if(d.cells&&!d.own&&!d.gone)r=t("fq_op",signed(d.op))}
      if(k==="war"&&d.stages)r=d.stages[d.stage];if(k==="convert"&&d.faith)r=t("fq_now",d.faith.n)}
    return[n,r,null,ICONS[k]];
  },
  tabs:function(w){var k=part(w);if(last.none&&k!=="towns"||["debate","convert","war"].indexOf(k)>=0)return null;return["state","towns","tenets","sects"].concat(last.see?["see"]:[]).map(function(x){return["fa:"+x,t(x==="see"&&last.caliph?"fq_seat":"fq_"+x),last.hot[x],x===k]})},
  page:function(box,d,w){var k=part(w);PAGES[d.none&&k!=="towns"?"convert":k](box,d)},
  after:function(box){var s=box.querySelector(".dq-strip .on");if(s)s.parentNode.scrollLeft=Math.max(0,s.offsetLeft-s.parentNode.offsetLeft-60)},
  every:function(w){return part(w)==="towns"?6000:4000}
});
window.FAITH={tiles:function(){var s=EC.state();return[{icon:"temple",name:t("fq_tile"),open:"fa:state",count:s&&s.faiths}]}};
})();
