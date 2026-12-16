// 手机料理国事：奏报、国势(总览、度支、军务、律法、诸道)、朝局(朝会、决议、官员)、施政(数据见 TerminalHost.Affairs*，外壳用 diplomacy.js 的)
// 参考稿 Tasks/ui-mockups/phone-legacy.png。页名 st:…，谕令 sta:…；旧的细页、弹窗照旧用 index.html 里的(st:old:…、st:grp:…)
(function(){
"use strict";
var EC=window.EC,K=window.PERSONA.kit,D=window.DIPLO.kit,el=EC.el,t=EC.t,sic=EC.sic,button=K.button,face=K.face;
var sub=D.sub,signed=D.signed,head=D.head,row=D.row,parts=D.parts,foot=D.foot,go=D.go,turn=D.turn,css2=D.css2;
(function(){var A=/*WORDS*/{
cz:{"aq_again":"再点一下就定","aq_again2":"再点","aq_cannot":"眼下办不成","aq_memo":"奏报","aq_memo_m":"简报","aq_t_wait":"待决","aq_t_news":"近闻","aq_t_files":"旧档","aq_rest":"还等着","aq_rule":"不决便照旧例办","aq_norest":"没有别的事等着","aq_f_lineage":"世系","aq_f_clan":"族谱","aq_f_history":"史册","aq_f_dejure":"法理","aq_c_cities":"城池","aq_c_cities_m":"城市","aq_c_people":"丁口","aq_c_people_m":"人口","aq_c_army":"兵额","aq_c_treasury":"库银","aq_c_treasury_m":"国库","aq_ills":"病根","aq_tofix":"点开就去治","aq_noill":"眼下没有病根","aq_modern":"公司与产业","aq_detail":"国情细目","aq_in":"半年入","aq_out":"半年出","aq_treasury":"国库","aq_privy":"内帑","aq_privy_m":"私产","aq_privy_w":"私库","aq_means":"开源节流","aq_yearly":"一年的账","aq_cut":"裁军","aq_outfx":"出 {0}","aq_infx":"入 {0}","aq_men":"兵 {0}","aq_noidle":"没有闲着的军","aq_taxup":"税率加到 {0}%","aq_taxdown":"税率减到 {0}%","aq_tax1":"税率 {0}%","aq_angry":"民怨渐长","aq_calm":"民怨渐消","aq_open":"{0}补国库 {1}%","aq_empty":"没有现银","aq_renown":"名望 {0}","aq_books":"查各地账册","aq_battle":"{0}之战","aq_plan":"取{0}","aq_guard":"守{0}","aq_us":"我 {0}","aq_them":"敌 {0}","aq_odds":"胜算 {0}%","aq_whom":"派谁去","aq_armies":"各军","aq_power":"战力","aq_menall":"兵 {0}","aq_noarmy":"没有可派的军","aq_there":"已在阵前","aq_far":"{0} 月可到","aq_rout":"可全歼 {0}%","aq_loss":"损耗 {0}","aq_refit":"补兵","aq_lack":"缺 {0}","aq_pay":"军饷","aq_owed":"欠饷","aq_paid":"足发","aq_form":"建制","aq_corps":"{0} 军","aq_peace":"与{0}议和","aq_sendatk":"{0}{1}{2}","aq_senddef":"{0}{1}{2}","aq_guilt":"罪责","aq_mercy":"情面","aq_none":"无","aq_g0":"赦","aq_g1":"罚俸","aq_g2":"贬官","aq_g3":"流放","aq_g4":"死罪","aq_j_law":"照律论处","aq_j_mild":"罚银降名，留任","aq_j_death":"从重论死","aq_j_redeem":"戴罪立功","aq_graft":"积弊 {0}","aq_fame":"名望 {0}","aq_grudge":"{0}怨望 {1}","aq_charge":"定个罪名","aq_upto":"至重 {0}","aq_accused":"近来被参的","aq_hitsof":"被参几回","aq_by":"{0}所参","aq_hits":"被参 {0}","aq_laws":"律条 {0}","aq_jail":"在押 {0}","aq_smooth":"政令通","aq_partly":"打折扣","aq_stuck":"推不动","aq_cities":"{0} 城","aq_inpost":"在任 {0} 年","aq_newpost":"新到任","aq_nohead":"长官空缺","aq_exam":"考课","aq_writ":"政令","aq_tax":"税赋","aq_remit":"缴 {0}%","aq_order":"安定","aq_loyal":"忠诚","aq_refuse":"或不奉诏 {0}%","aq_gap":"换人接任","aq_writup":"政令渐通","aq_road":"每段 −{0}","aq_halve":"各弱一半","aq_a_recall":"调任回京","aq_a_recall_m":"调离","aq_a_recall_w":"召回","aq_a_road":"修通官道","aq_a_road_m":"修通公路","aq_a_split":"析为两道","aq_a_split_m":"一分为二","aq_a_split_w":"一分为二","aq_relate":"与此国往来","aq_towns":"直辖各城","aq_citylist":"城池细目","aq_ministers":"在朝诸臣","aq_turncoat":"将反目","aq_sides":"绿赞成 · 红反对","aq_courtmore":"朝会纪事与立党","aq_detailof":"细目","aq_decide":"决议","aq_decide_m":"议程","aq_officers":"官员","aq_officers0":"官员","aq_staff":"任免各官","aq_vacant":"缺 {0} 员","aq_full0":"各官齐全","aq_corr":"贪墨 {0}%","aq_s_court":"朝中","aq_s_court_m":"中枢","aq_s_home":"国内","aq_s_out":"对外与求新","aq_g_staff":"人事","aq_g_palace":"宫廷","aq_g_palace_m":"官邸","aq_g_court":"朝议","aq_g_law":"刑名","aq_g_home":"内政","aq_g_division":"区划","aq_g_inst":"制度","aq_g_spy":"暗探","aq_g_works":"大兴","aq_g_works_m":"营建","aq_heir":"储君 {0}","aq_noheir":"储君未立","aq_inhand":"在议","aq_canraise":"可提 {0} 事","aq_cases":"待断 {0} 案","aq_nocase":"没有待断的","aq_homes":"吏治 募兵","aq_units":"{0} 处","aq_reform":"变法中","aq_steady":"安稳","aq_nofaith":"未立国教","aq_envoys":"来使","aq_quiet":"无事","aq_spies":"{0} 人在外","aq_nospy":"无人在外","aq_works":"典礼 营建","aq_policymore":"其余国策","aq_orders":"已下政令","aq_ordernote":"到了就成","aq_soon":"将到","aq_inner":"宫中起居","aq_purse":"度支","aq_purse_m":"财政","aq_war":"军务","aq_law":"律法","aq_law_m":"司法","aq_provs":"诸道","aq_provs_m":"地方","aq_provs_w":"诸省","aq_t_all":"总览","aq_t_court":"朝会","aq_t_court_m":"会议","aq_rank":"天下第 {0}","aq_last":"还能撑 {0} 年","aq_surplus":"有结余","aq_wars":"交战 {0} 处","aq_nowar":"无战事","aq_total":"{0} 城","aq_direct":"直辖 {0}","aq_next":"下次朝会 {0} 月","aq_auth":"权威 {0}","tst_left_month_w":"{0} 月","tst_tac_hold":"固守","tst_tac_rush":"驰援","tst_tac_lure":"诱敌","tst_tac_hold_atk":"稳攻","tst_tac_rush_atk":"急攻","tst_tac_lure_atk":"诱敌"},
ch:{"aq_again":"再點一下就定","aq_again2":"再點","aq_cannot":"眼下辦不成","aq_memo":"奏報","aq_memo_m":"簡報","aq_t_wait":"待決","aq_t_news":"近聞","aq_t_files":"舊檔","aq_rest":"還等著","aq_rule":"不決便照舊例辦","aq_norest":"沒有別的事等著","aq_f_lineage":"世系","aq_f_clan":"族譜","aq_f_history":"史冊","aq_f_dejure":"法理","aq_c_cities":"城池","aq_c_cities_m":"城市","aq_c_people":"丁口","aq_c_people_m":"人口","aq_c_army":"兵額","aq_c_treasury":"庫銀","aq_c_treasury_m":"國庫","aq_ills":"病根","aq_tofix":"點開就去治","aq_noill":"眼下沒有病根","aq_modern":"公司與產業","aq_detail":"國情細目","aq_in":"半年入","aq_out":"半年出","aq_treasury":"國庫","aq_privy":"內帑","aq_privy_m":"私產","aq_privy_w":"私庫","aq_means":"開源節流","aq_yearly":"一年的賬","aq_cut":"裁軍","aq_outfx":"出 {0}","aq_infx":"入 {0}","aq_men":"兵 {0}","aq_noidle":"沒有閒著的軍","aq_taxup":"稅率加到 {0}%","aq_taxdown":"稅率減到 {0}%","aq_tax1":"稅率 {0}%","aq_angry":"民怨漸長","aq_calm":"民怨漸消","aq_open":"{0}補國庫 {1}%","aq_empty":"沒有現銀","aq_renown":"名望 {0}","aq_books":"查各地賬冊","aq_battle":"{0}之戰","aq_plan":"取{0}","aq_guard":"守{0}","aq_us":"我 {0}","aq_them":"敵 {0}","aq_odds":"勝算 {0}%","aq_whom":"派誰去","aq_armies":"各軍","aq_power":"戰力","aq_menall":"兵 {0}","aq_noarmy":"沒有可派的軍","aq_there":"已在陣前","aq_far":"{0} 月可到","aq_rout":"可全殲 {0}%","aq_loss":"損耗 {0}","aq_refit":"補兵","aq_lack":"缺 {0}","aq_pay":"軍餉","aq_owed":"欠餉","aq_paid":"足發","aq_form":"建制","aq_corps":"{0} 軍","aq_peace":"與{0}議和","aq_sendatk":"{0}{1}{2}","aq_senddef":"{0}{1}{2}","aq_guilt":"罪責","aq_mercy":"情面","aq_none":"無","aq_g0":"赦","aq_g1":"罰俸","aq_g2":"貶官","aq_g3":"流放","aq_g4":"死罪","aq_j_law":"照律論處","aq_j_mild":"罰銀降名，留任","aq_j_death":"從重論死","aq_j_redeem":"戴罪立功","aq_graft":"積弊 {0}","aq_fame":"名望 {0}","aq_grudge":"{0}怨望 {1}","aq_charge":"定個罪名","aq_upto":"至重 {0}","aq_accused":"近來被參的","aq_hitsof":"被參幾回","aq_by":"{0}所參","aq_hits":"被參 {0}","aq_laws":"律條 {0}","aq_jail":"在押 {0}","aq_smooth":"政令通","aq_partly":"打折扣","aq_stuck":"推不動","aq_cities":"{0} 城","aq_inpost":"在任 {0} 年","aq_newpost":"新到任","aq_nohead":"長官空缺","aq_exam":"考課","aq_writ":"政令","aq_tax":"稅賦","aq_remit":"繳 {0}%","aq_order":"安定","aq_loyal":"忠誠","aq_refuse":"或不奉詔 {0}%","aq_gap":"換人接任","aq_writup":"政令漸通","aq_road":"每段 −{0}","aq_halve":"各弱一半","aq_a_recall":"調任回京","aq_a_recall_m":"調離","aq_a_recall_w":"召回","aq_a_road":"修通官道","aq_a_road_m":"修通公路","aq_a_split":"析為兩道","aq_a_split_m":"一分為二","aq_a_split_w":"一分為二","aq_relate":"與此國往來","aq_towns":"直轄各城","aq_citylist":"城池細目","aq_ministers":"在朝諸臣","aq_turncoat":"將反目","aq_sides":"綠贊成 · 紅反對","aq_courtmore":"朝會紀事與立黨","aq_detailof":"細目","aq_decide":"決議","aq_decide_m":"議程","aq_officers":"官員","aq_officers0":"官員","aq_staff":"任免各官","aq_vacant":"缺 {0} 員","aq_full0":"各官齊全","aq_corr":"貪墨 {0}%","aq_s_court":"朝中","aq_s_court_m":"中樞","aq_s_home":"國內","aq_s_out":"對外與求新","aq_g_staff":"人事","aq_g_palace":"宮廷","aq_g_palace_m":"官邸","aq_g_court":"朝議","aq_g_law":"刑名","aq_g_home":"內政","aq_g_division":"區劃","aq_g_inst":"制度","aq_g_spy":"暗探","aq_g_works":"大興","aq_g_works_m":"營建","aq_heir":"儲君 {0}","aq_noheir":"儲君未立","aq_inhand":"在議","aq_canraise":"可提 {0} 事","aq_cases":"待斷 {0} 案","aq_nocase":"沒有待斷的","aq_homes":"吏治 募兵","aq_units":"{0} 處","aq_reform":"變法中","aq_steady":"安穩","aq_nofaith":"未立國教","aq_envoys":"來使","aq_quiet":"無事","aq_spies":"{0} 人在外","aq_nospy":"無人在外","aq_works":"典禮 營建","aq_policymore":"其餘國策","aq_orders":"已下政令","aq_ordernote":"到了就成","aq_soon":"將到","aq_inner":"宮中起居","aq_purse":"度支","aq_purse_m":"財政","aq_war":"軍務","aq_law":"律法","aq_law_m":"司法","aq_provs":"諸道","aq_provs_m":"地方","aq_provs_w":"諸省","aq_t_all":"總覽","aq_t_court":"朝會","aq_t_court_m":"會議","aq_rank":"天下第 {0}","aq_last":"還能撐 {0} 年","aq_surplus":"有結餘","aq_wars":"交戰 {0} 處","aq_nowar":"無戰事","aq_total":"{0} 城","aq_direct":"直轄 {0}","aq_next":"下次朝會 {0} 月","aq_auth":"權威 {0}","tst_left_month_w":"{0} 月","tst_tac_hold":"固守","tst_tac_rush":"馳援","tst_tac_lure":"誘敵","tst_tac_hold_atk":"穩攻","tst_tac_rush_atk":"急攻","tst_tac_lure_atk":"誘敵"},
en:{"aq_again":"Tap again to confirm","aq_again2":"Again","aq_cannot":"Not possible now","aq_memo":"Dispatches","aq_memo_m":"Briefing","aq_t_wait":"Pending","aq_t_news":"News","aq_t_files":"Archive","aq_rest":"Still waiting","aq_rule":"Unanswered matters settle themselves","aq_norest":"Nothing else is waiting","aq_f_lineage":"Lineage","aq_f_clan":"Clan tree","aq_f_history":"Chronicle","aq_f_dejure":"De jure","aq_c_cities":"Cities","aq_c_cities_m":"Cities","aq_c_people":"People","aq_c_people_m":"Population","aq_c_army":"Troops","aq_c_treasury":"Treasury","aq_c_treasury_m":"Treasury","aq_ills":"What ails the realm","aq_tofix":"Tap to treat","aq_noill":"Nothing is amiss","aq_modern":"Firms and industry","aq_detail":"Full overview","aq_in":"Income","aq_out":"Spending","aq_treasury":"Treasury","aq_privy":"Privy purse","aq_privy_m":"Private funds","aq_privy_w":"Privy purse","aq_means":"Earn and save","aq_yearly":"Per year","aq_cut":"Disband armies","aq_outfx":"Spending {0}","aq_infx":"Income {0}","aq_men":"Men {0}","aq_noidle":"No idle armies","aq_taxup":"Raise tax to {0}%","aq_taxdown":"Cut tax to {0}%","aq_tax1":"Tax {0}%","aq_angry":"People grow angry","aq_calm":"People grow calmer","aq_open":"{0} to treasury: {1}%","aq_empty":"No cash","aq_renown":"Renown {0}","aq_books":"Audit local books","aq_battle":"Battle of {0}","aq_plan":"Take {0}","aq_guard":"Hold {0}","aq_us":"Us {0}","aq_them":"Them {0}","aq_odds":"Odds {0}%","aq_whom":"Whom to send","aq_armies":"Armies","aq_power":"Strength","aq_menall":"{0} men","aq_noarmy":"No army to send","aq_there":"At the front","aq_far":"{0} months away","aq_rout":"Rout {0}%","aq_loss":"Losses {0}","aq_refit":"Refill","aq_lack":"Short {0}","aq_pay":"Pay","aq_owed":"In arrears","aq_paid":"Paid","aq_form":"Formations","aq_corps":"Armies: {0}","aq_peace":"Peace talks with {0}","aq_sendatk":"{0}: {1} at {2}","aq_senddef":"{0}: {1} at {2}","aq_guilt":"Guilt","aq_mercy":"Mercy","aq_none":"None","aq_g0":"Pardon","aq_g1":"Fine","aq_g2":"Demotion","aq_g3":"Exile","aq_g4":"Death","aq_j_law":"By the law","aq_j_mild":"Fine, keep the post","aq_j_death":"Death","aq_j_redeem":"Redeem in service","aq_graft":"Graft {0}","aq_fame":"Renown {0}","aq_grudge":"{0} grievance {1}","aq_charge":"Choose a charge","aq_upto":"Up to {0}","aq_accused":"Recently accused","aq_hitsof":"Times accused","aq_by":"Accused by {0}","aq_hits":"Accused ×{0}","aq_laws":"{0} laws","aq_jail":"{0} held","aq_smooth":"Obeyed","aq_partly":"Half-heeded","aq_stuck":"Ignored","aq_cities":"Cities: {0}","aq_inpost":"{0} years in post","aq_newpost":"Newly appointed","aq_nohead":"No one in charge","aq_exam":"Rating","aq_writ":"Control","aq_tax":"Taxes","aq_remit":"{0}% paid","aq_order":"Order","aq_loyal":"Loyalty","aq_refuse":"{0}% may refuse","aq_gap":"A new governor","aq_writup":"Control rises","aq_road":"−{0} per stretch","aq_halve":"Each half as strong","aq_a_recall":"Recall","aq_a_recall_m":"Transfer","aq_a_recall_w":"Recall","aq_a_road":"Build the road","aq_a_road_m":"Build the road","aq_a_split":"Split in two","aq_a_split_m":"Split in two","aq_a_split_w":"Split in two","aq_relate":"Dealings with this realm","aq_towns":"Crown cities","aq_citylist":"City list","aq_ministers":"Ministers","aq_turncoat":"About to break","aq_sides":"Green for, red against","aq_courtmore":"Session log and new factions","aq_detailof":"details","aq_decide":"Undertakings","aq_decide_m":"Agenda","aq_officers":"Officials","aq_officers0":"Officials","aq_staff":"Appointments","aq_vacant":"{0} vacant","aq_full0":"All filled","aq_corr":"Corruption {0}%","aq_s_court":"At court","aq_s_court_m":"Central government","aq_s_home":"At home","aq_s_out":"Abroad and ahead","aq_g_staff":"Staff","aq_g_palace":"Palace","aq_g_palace_m":"Residence","aq_g_court":"Council","aq_g_law":"Justice","aq_g_home":"Interior","aq_g_division":"Divisions","aq_g_inst":"Institutions","aq_g_spy":"Spies","aq_g_works":"Great works","aq_g_works_m":"Public works","aq_heir":"Heir {0}","aq_noheir":"No heir","aq_inhand":"In debate","aq_canraise":"{0} to raise","aq_cases":"Cases: {0}","aq_nocase":"No cases","aq_homes":"Officials, levies","aq_units":"{0}","aq_reform":"Reforming","aq_steady":"Steady","aq_nofaith":"None","aq_envoys":"Envoys here","aq_quiet":"Quiet","aq_spies":"{0} abroad","aq_nospy":"None abroad","aq_works":"Rites, building","aq_policymore":"Other policies","aq_orders":"Orders sent","aq_ordernote":"Done on arrival","aq_soon":"Soon","aq_inner":"Palace life","aq_purse":"Finance","aq_purse_m":"Finance","aq_war":"War","aq_law":"Law","aq_law_m":"Justice","aq_provs":"Provinces","aq_provs_m":"Regions","aq_provs_w":"Provinces","aq_t_all":"Overview","aq_t_court":"Session","aq_t_court_m":"Session","aq_rank":"Rank {0}","aq_last":"{0} years left","aq_surplus":"In surplus","aq_wars":"Wars: {0}","aq_nowar":"At peace","aq_total":"Cities: {0}","aq_direct":"Direct: {0}","aq_next":"Next session {0} mo","aq_auth":"Authority {0}","tst_left_month_w":"{0} mo","tst_tac_hold":"Hold","tst_tac_rush":"Rush","tst_tac_lure":"Lure","tst_tac_hold_atk":"Steady","tst_tac_rush_atk":"Storm","tst_tac_lure_atk":"Lure"}}/*END*/;for(var l in A)for(var k in A[l])EC.T[l][k]=A[l][k]})();

var css=document.createElement("style");css.textContent=
".aq-mid.ps-sc{height:min(52vw,226px)}.aq-mid .ps-fig{bottom:auto;top:8px}.aq-mid .ps-bust{top:14px}.aq-low.ps-sc{height:min(70vw,300px)}.aq-low .ps-fig{bottom:auto;top:10px}"+
".aq-g{display:grid;grid-template-columns:1fr 1fr;gap:6px;margin-bottom:8px}#app .aq-g>button,.aq-g>button{margin:0;text-align:left;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;clip-path:none;padding:7px 10px;color:var(--ink);position:relative;min-height:84px;display:block}.aq-g .h{display:flex;align-items:center;gap:6px;font-size:14px;color:var(--soft)}.aq-g b{display:block;font-weight:400;font-size:20px;line-height:1.3;color:#E8BC55}.aq-g small{font-size:13px}"+
".aq-b{position:absolute;right:10px;bottom:24px;height:28px;display:flex;align-items:flex-end;gap:2px}.aq-b i{width:8px;min-height:3px}"+
".aq-f{display:flex;align-items:center;flex-wrap:wrap;gap:3px 10px;font-size:13.5px;margin-bottom:5px;color:var(--soft)}.aq-f b{font-weight:400;font-size:16px;margin-left:auto}.aq-f .fq-d{margin-right:4px}.aq-f span{white-space:nowrap}.aq-s{display:flex;height:20px;border:2px solid #0f0d0a;margin-bottom:9px}.aq-s i{height:100%}.aq-s:last-child{margin-bottom:0}"+
".aq-k{display:flex;flex-wrap:wrap;gap:2px 9px;flex:1;min-width:0;font-size:13px}.aq-k .fq-d{width:9px;height:9px}.aq-top .ps-fig{bottom:auto;top:10px}"+
".aq-p{display:flex;align-items:center;gap:8px;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;padding:7px 10px;font-size:15px}.aq-p b{margin-left:auto;font-weight:400;color:#E8BC55;font-size:17px}"+
".aq-m{position:relative;border:2px solid #0f0d0a;outline:2px solid #7a6132;outline-offset:-4px;margin-bottom:7px;background:#1b2c38;line-height:0}.aq-m canvas{display:block;width:100%;image-rendering:pixelated}.aq-m>div{position:absolute;inset:0;pointer-events:none;overflow:hidden}.aq-m u{position:absolute;width:6px;height:6px;margin:-5px 0 0 -5px;background:#fff6dc;border:2px solid #120c08;box-sizing:content-box}.aq-m u.cap{background:#E8BC55;width:8px;height:8px}"+
".aq-m em{position:absolute;transform:translate(-50%,5px);font-style:normal;font-size:13px;line-height:1.1;color:#fff4d8;text-shadow:1px 0 #000,-1px 0 #000,0 1px #000,0 -1px #000;white-space:nowrap}.aq-m s{position:absolute;transform:translate(-50%,-50%);text-decoration:none;font-size:13px;line-height:17px;padding:0 5px;background:rgba(20,22,17,.94);border:2px solid #7DB86A;color:#7DB86A;white-space:nowrap;z-index:2}.aq-m s.foe{border-color:#D0604C;color:#e88a78}"+
".aq-sv{position:relative;height:16px;border:2px solid #0f0d0a;background:linear-gradient(90deg,#3f7a3c,#8a7a35 50%,#96281e);margin:4px 0 5px}.aq-sv u{position:absolute;top:-5px;bottom:-5px;width:4px;margin-left:-3px;background:#ffefc4;border:1px solid #120c08}.aq-sl{display:flex;justify-content:space-between;font-size:13.5px;color:var(--soft);margin-bottom:8px}"+
".aq-w{padding:7px 9px!important;font-size:14px;margin:0!important}.aq-w .h{display:flex;font-size:16px;margin-bottom:4px}.aq-w .h b{margin-left:auto;font-weight:400}.aq-w .r{display:flex;gap:6px;line-height:1.6}.aq-w .r span:first-child{flex:1;min-width:0;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}"+
".aq-h{position:relative;height:min(78vw,336px);border:2px solid #0f0d0a;outline:2px solid #7a6132;outline-offset:-4px;overflow:hidden;margin-bottom:8px}.aq-h .ps-sc{height:100%;margin:0;border:0;outline:0}.aq-h .ps-fig{bottom:24%}.aq-h>div.pl{position:absolute;left:6px;right:6px;bottom:6px;display:flex;gap:5px;z-index:2}#app .aq-h .pl>button,.aq-h .pl>button{flex:1;min-width:0;margin:0;min-height:84px;padding:5px 2px 12px;background:rgba(24,26,20,.94);border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;clip-path:none;color:var(--ink);font-size:14px;line-height:1.25;display:flex;flex-direction:column;align-items:center;gap:1px;position:relative}.aq-h .pl>button.on{background:#2c2418;box-shadow:inset 0 0 0 2px #e8bc55}.aq-h .pl>button>span{max-width:100%;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}.aq-h .pl small{font-size:13px;color:#E8BC55}.aq-h .pl i{position:absolute;left:8px;right:8px;bottom:5px;height:5px;background:#12130f}.aq-h .pl i u{display:block;height:100%}"+
".aq-t{position:relative;height:12px;flex:1;border:2px solid #0f0d0a;background:linear-gradient(90deg,#3f7a3c,#8a7a35 50%,#96281e)}.aq-t u{position:absolute;top:-4px;bottom:-4px;width:4px;margin-left:-2px;background:#ffefc4;border:1px solid #120c08}"+
".aq-o{display:flex;align-items:center;gap:6px;margin-bottom:6px;font-size:14px}.aq-o>span{width:42px;flex:none;color:var(--mute)}#app .aq-o>button,.aq-o>button{flex:1;min-width:0;margin:0;min-height:34px;padding:2px;background:#1d1f19;border:2px solid #0f0d0a;box-shadow:inset 0 0 0 1px #4d5243;clip-path:none;color:var(--soft);font-size:14px;line-height:1.15;overflow-wrap:anywhere}.aq-o>button.on{background:#2c2418!important;box-shadow:inset 0 0 0 1px #e8bc55!important;color:#FFEFC4!important}.aq-o>button.no{opacity:.5}#app .aq-o>button.pm,.aq-o>button.pm{flex:none;width:38px;font-size:17px}"+
"#app .aq-4,.aq-4{grid-template-columns:repeat(4,minmax(0,1fr))}.aq-4>button>i{position:absolute;right:3px;top:3px;background:#96281e;color:#ffe9b8;font-style:normal;font-size:12px;line-height:15px;padding:0 4px;border:1px solid #120c08}.aq-4>button{min-height:70px!important;overflow:visible!important}.aq-4 small{max-width:100%;overflow:hidden;white-space:nowrap;text-overflow:ellipsis}"+
".aq-o.l{flex-wrap:wrap}.aq-o.l>span:first-child{width:100%;margin-bottom:-3px}"+
".aq-e{font-size:13.5px;line-height:1.5;color:var(--soft);margin:-2px 0 8px;padding:6px 10px;background:#191b15;border:2px solid #0f0d0a}.aq-e div{display:flex;gap:8px}.aq-e div b{margin-left:auto;font-weight:400}.aq-r{display:flex;align-items:center;gap:9px;margin-bottom:6px}.aq-r>div{flex:1;min-width:0}.aq-r .gd{text-align:center;flex:none;font-size:13px;color:var(--mute);line-height:1.2}.aq-r .gd b{display:block;font-weight:400;font-size:19px}";
document.head.appendChild(css);

var BLUE="#8FB8BC",GREEN="#7DB86A",GOLD="#E8BC55",RED="#D0604C",IN=["#7DB86A","#4f9a68","#8FB8BC","#b7a85a"],OUT=["#D0604C","#c8803f","#E8BC55","#8a6a9a","#6d7a86"];
var last={},tac="rush",open=null;
function S(){return EC.state()||{}}
function part(w){return w.split(":")[1]}
function tint(v,up){return v>=60===!up?GREEN:v>=35&&v<60||v>=35&&up?GOLD:RED}
function good(v){return v>=60?GREEN:v>=35?GOLD:RED}
function dot(c){var i=el("i","fq-d");i.style.background=c;return i}
function meter(v,color,mark){var m=el("div","rq-m"),i=el("i");i.style.cssText="width:"+Math.max(0,Math.min(100,v))+"%;background:"+color;m.appendChild(i);if(mark!=null){var u=el("u");u.style.left="calc("+Math.max(0,Math.min(100,mark))+"% - 1px)";m.appendChild(u)}return m}
function line(a,v,color,mark,b,cls){var r=el("div","rq-r");r.appendChild(el("span","a",a));r.appendChild(meter(v,color,mark));if(b!=null)r.appendChild(el("span","b "+(cls||""),b));return r}
function hint(text){return el("div","dq-hint",text)}
// 打法的叫法：攻城时另叫(稳攻、急攻)
function tacName(id,s){return t("tst_tac_"+id+(s&&s.attack?"_atk":""))}
// 英文标签长，独占一行
function wideLabel(){return EC.lang()==="en"?" l":""}
// 名字里的细空格：汉字之间去掉，西文之间换成普通空格
function txt(s){return String(s==null?"":s).replace(/([!-\u024f])[\u2009\u200a]+(?=[!-\u024f])/g,"$1 ").replace(/[\u2009\u200a]/g,"")}
// 各朝各代的叫法：近代用 …_m，中原式用本词，别处用 …_w
function w(k){var m=last.modern?"_m":last.line&&last.line!=="Huaxia"&&last.line!=="Japan"&&last.line!=="Origins"?"_w":"",x=EC.T[EC.lang()]||{};return m&&x[k+m]!=null?t(k+m):t(k)}
// 布景照文化换：西方的书房、牢狱不用殿上的柱子
function stage(d,bg,cls,x,wide){
  var s=D.stage(d,bg);if(cls)s.className+=" "+cls;
  if(d.who){K.figure(s,d.who.look,d.who.kin,x||"50%",wide||(cls==="aq-mid"?150:170));D.speak(s,d.who.name,d.who.title===d.who.name?"":d.who.title,d.mood,d.say)}return s;
}
function more(box,name,icon,fn,right){box.appendChild(row(sic(icon,22),name,null,right?right+" ›":"›",fn))}
function tone(k){return{g:"ps-gr",r:"ps-re",o:"ps-go",s:"sub"}[k]||"sub"}
// 一样办法：点一下亮，再点一下发；办不成的点了说缘由
function act(box,key,x,fxs,fn){
  var hot=D.armed(key),long=x.off&&x.off.length>(EC.lang()==="en"?26:12);
  var b=row(x.ic?EC.ic(x.ic,24):x.i?sic(x.i,24):null,x.n,hot?t("aq_again"):x.off&&long?x.off:x.sub||null,x.off?(long?null:x.off):parts(fxs||[]),function(){if(x.off){EC.toast(x.n+"："+x.off,true);return}D.twice(key,fn)},(hot||x.on?"on":"")+(x.off?" no":""));
  box.appendChild(b);return b;
}
function coin(v){return v?[(v>0?"+":"−")+EC.short(Math.abs(v)),v>0?"ps-gr":"ps-go"]:null}

// ───── ① 奏报 ─────
var ANSWER={approve:"seal",reject:"veto",shelve:"edict",accept:"hands",refuse:"veto",kill:"sword",turn:"eye",release:"keys"};
function pageMemo(box,d){
  var f=d.front;
  if(f){
    box.appendChild(stage({line:d.line,modern:d.modern,modernSet:d.modernSet,who:f.who,mood:f.mood,say:f.say},f.bg||"throne","aq-top",null,158));
    f.opts.forEach(function(o){
      var name=o.label||t("ch_"+o.choice);
      act(box,"m"+f.key+o.choice,{ic:o.ic,i:ANSWER[o.choice],n:name,sub:o.sub,off:o.off?o.sub||t("aq_cannot"):null},o.fx.map(function(q){return[q[0],tone(q[1])]}),function(){D.send(o.id,o.target,o.choice,name)});
    });
    if(f.sides)more(box,t("sd_title"),"people",function(){EC.old.sides(f.key)});
  }else box.appendChild(stage(d,"study","aq-mid"));
  box.appendChild(head("calendar",t("aq_rest"),d.rest.length?t("aq_rule"):null));
  if(!d.rest.length)box.appendChild(sub(t("aq_norest"),"c"));
  d.rest.forEach(function(x){box.appendChild(row(sic(x.i,24),txt(x.title),txt(x.sub)||null,(x.left?x.left+" ":"")+"›",function(){if(x.open)go(x.open,true);else turn("st:memo:"+x.key),document.getElementById("p-reports").scrollTop=0},x.u<=2?"hot":""))});
  var log=(S().event||{}).log||[];if(log.length){box.appendChild(head("list",t("ev_log")));var c=el("div","aq-e");log.slice(0,3).forEach(function(q){c.appendChild(el("div",null,q))});box.appendChild(c)}
}
function pageFiles(box){
  [["lineage","gentry"],["clan","people"],["history","book"],["dejure","title"]].forEach(function(q){more(box,t("aq_f_"+q[0]),q[1],function(){EC.old.annals(q[0])})});
}

// ───── ② 国势 ─────
function bars(list,color){var b=el("div","aq-b"),top=Math.max.apply(null,list.concat([1]));list.forEach(function(v,i){var x=el("i");x.style.cssText="height:"+Math.round(Math.max(0,v)/top*28)+"px;background:"+color+";opacity:"+(i===list.length-1?1:.55);b.appendChild(x)});return b}
function pageRealm(box,d){
  box.appendChild(stage(d,"hall","aq-mid"));var g=el("div","aq-g");
  d.cells.forEach(function(c){
    var b=button("",function(){go(c.open)}),h=el("div","h");h.appendChild(sic(c.i,22));h.appendChild(el("span",null,w("aq_c_"+c.id)));b.appendChild(h);b.appendChild(el("b",null,EC.short(c.v)));b.appendChild(el("small",tone(c.tone),c.sub));
    if(c.bars.length>2)b.appendChild(bars(c.bars,c.tone==="r"?RED:c.tone==="g"?GREEN:GOLD));g.appendChild(b)});
  box.appendChild(g);
  box.appendChild(head("eye",t("aq_ills"),d.ills.length?t("aq_tofix"):null));if(!d.ills.length)box.appendChild(sub(t("aq_noill"),"c"));
  d.ills.forEach(function(x){box.appendChild(row(sic(x.i,24),txt(x.n),null,parts([[x.cost,x.hot?"ps-re":"ps-go"],["›",""]]),function(){go(x.open,true)}))});
  if(S().modern)more(box,t("aq_modern"),"factory",function(){go("st:old:modern",true)});
  more(box,t("aq_detail"),"list",function(){go("st:old:overview",true)});
}

// ───── ③ 度支 ─────
function flow(c,name,list,total,top,colors,cls){
  var rows=list.slice().sort(function(a,b){return b.v-a.v}),shown=rows.slice(0,4),rest=0;rows.slice(4).forEach(function(q){rest+=q.v});
  var h=el("div","aq-f"),lg=el("div","aq-k");css2(h,"flex-wrap:nowrap;align-items:flex-start");h.appendChild(el("span",cls,name));shown.forEach(function(q,i){var s=el("span");s.appendChild(dot(colors[i]));s.appendChild(document.createTextNode(t("fs_k_"+q.k)));lg.appendChild(s)});h.appendChild(lg);h.appendChild(el("b",cls,EC.short(total)));c.appendChild(h);
  var b=el("div","aq-s");css2(b,"width:"+Math.max(4,total/top*100)+"%");shown.forEach(function(q,i){var x=el("i");x.style.cssText="flex:"+q.v+";background:"+colors[i];b.appendChild(x)});if(rest){var r=el("i");r.style.cssText="flex:"+rest+";background:#4d5243";b.appendChild(r)}c.appendChild(b);
}
function pagePurse(box,d){
  box.appendChild(stage(d,"study","aq-mid"));var s=S(),f=(s.fiscal||[])[0],F=s.figures||{},dc=s.decrees||{},bk=dc.books;
  if(f){var c=el("div","ps-c"),top=Math.max(f.income,f.expense,1);flow(c,t("aq_in"),f["in"]||[],f.income,top,IN,"ps-gr");flow(c,t("aq_out"),f.out||[],f.expense,top,OUT,"ps-re");box.appendChild(c)}
  var two=el("div","dq-2");[["ingots",t("aq_treasury"),F.treasury?F.treasury.v:0,"st:old:fiscal"],["money_bag",w("aq_privy"),d.purse,"st:old:purse"]].forEach(function(q){var p=button("aq-p",function(){go(q[3],true)});css2(p,"margin:0;width:100%;clip-path:none;color:var(--ink);min-height:44px");p.appendChild(sic(q[0],22));p.appendChild(el("span",null,q[1]));p.appendChild(el("b",null,EC.short(q[2])));two.appendChild(p)});box.appendChild(two);
  box.appendChild(head("sentencing",t("aq_means"),t("aq_yearly")));
  box.appendChild(row(sic("military",24),t("aq_cut"),null,parts(d.idle?[[t("aq_outfx","−"+EC.short(d.save)),"ps-gr"],[t("aq_men","−"+EC.short(d.idleMen)),"ps-re"],["›",""]]:[[t("aq_noidle"),"sub"]]),function(){if(d.idle)go("st:cut",true);else EC.toast(t("aq_noidle"),true)},d.idle?"":"no"));
  [[d.step,"taxup",d.upOff,"farmland"],[-d.step,"taxdown",d.downOff,"wheat"]].forEach(function(q){var v=d.rate+q[0];
    act(box,q[1],{i:q[3],n:t("aq_"+q[1],v),off:q[2]},[d.gain?[t("aq_infx",signed(q[0]>0?d.gain:-d.gain)),q[0]>0?"ps-gr":"ps-go"]:null,[q[0]>0?t("aq_angry"):t("aq_calm"),q[0]>0?"ps-re":"ps-gr"]],function(){D.send("policy:tax:"+v,null,null,t("aq_"+q[1],v))})});
  d.shares.forEach(function(x){act(box,"purse"+x.id,{i:"money_bag",n:t("aq_open",w("aq_privy"),x.p),off:x.v<=0?t("aq_empty"):null},[coin(x.v),[t("aq_renown","+"+d.renown),"ps-gr"]],function(){D.send("sta:purse",null,x.id,t("aq_open",w("aq_privy"),x.p))})});
  if(bk){var wait=bk.wait>0&&bk.state!=="open";box.appendChild(row(sic("eye",24),t("aq_books"),null,bk.state==="open"?t("fp_bk_open")+" ›":bk.state==="sent"?t("fp_bk_sent"):wait?t("bk_wait",bk.wait):"›",function(){if(bk.state==="open")EC.old.booksSheet();else if(bk.state==="none"&&!wait)EC.old.booksStart();else EC.toast(wait?t("bk_wait",bk.wait):t("fp_bk_sent"),true)},bk.state==="open"?"on":wait||bk.state==="sent"?"no":""))}
}
function pageCut(box,d){
  box.appendChild(stage(d,d.modern?"war":"tent","aq-mid"));if(!d.rows.length)box.appendChild(sub(t("aq_noidle"),"c"));
  d.rows.forEach(function(x){act(box,"c"+x.id,{i:"military",n:txt(x.n),sub:[EC.short(x.men),txt(x.home)].filter(Boolean).join(" · ")},[[t("aq_outfx","−"+EC.short(x.save)),"ps-gr"]],function(){D.send("fiscal:disband:"+x.id,null,null,txt(x.n))})});
}

// ───── 图：一格格的地，军务、诸道共用 ─────
function grid(d,o){
  var W=d.w,H=d.h,g=new Int16Array(W*H).fill(-1),r=d.runs,i,x,y,k;for(i=0;i<r.length;i+=4)for(x=0;x<r[i+2];x++)g[r[i]*W+r[i+1]+x]=r[i+3];
  // 太扁、太长的四周补水，图总是差不多大
  var tall=Math.max(H,Math.round(W*.5)),wide=Math.max(W,Math.round(tall/.86)),ox=(wide-W)/2|0,oy=(tall-H)/2|0;k=Math.max(6,Math.round(420/wide));
  var m=el("div","aq-m"),cv=document.createElement("canvas"),c=cv.getContext("2d");cv.width=wide*k;cv.height=tall*k;c.fillStyle="#1b2c38";c.fillRect(0,0,cv.width,cv.height);c.fillStyle="#203543";for(y=3;y<tall*k;y+=9)for(x=(y*7)%13;x<wide*k;x+=26)c.fillRect(x,y,9,1);
  function at(a,b){return a<0||b<0||a>=W||b>=H?-1:g[b*W+a]}
  for(y=0;y<H;y++)for(x=0;x<W;x++){var n=at(x,y);if(n<0)continue;var col=o.color(n),px=(x+ox)*k,py=(y+oy)*k;c.fillStyle=col[0];c.fillRect(px,py,k,k);
    [[1,0,k-1,0,1,k],[-1,0,0,0,1,k],[0,1,0,k-1,k,1],[0,-1,0,0,k,1]].forEach(function(e){var q=at(x+e[0],y+e[1]);if(q===n)return;var hot=n===o.pick;c.fillStyle=hot?"#fff6dc":col[1];var f=hot?2:1;c.fillRect(px+(e[0]===1?k-f:0),py+(e[1]===1?k-f:0),e[0]?f:k,e[1]?f:k)})}
  var over=el("div"),used=[];
  function X(v){return(v+ox)/wide*100}function Y(v){return(v+oy)/tall*100}
  (o.arrows||[]).forEach(function(a){var x0=(a.x+ox)*k,y0=(a.y+oy)*k,x1=(a.tx+ox)*k,y1=(a.ty+oy)*k,n=Math.max(2,Math.hypot(x1-x0,y1-y0)/3|0),ang=Math.atan2(y1-y0,x1-x0),s=3;
    [["#120c08",9],[a.foe?"#e2675a":"#8fd67a",5]].forEach(function(p){c.fillStyle=p[0];for(var j=0;j<=n;j++)c.fillRect(Math.round((x0+(x1-x0)*j/n-p[1]/2)/s)*s,Math.round((y0+(y1-y0)*j/n-p[1]/2)/s)*s,p[1],p[1]);
      [-2.5,2.5].forEach(function(t0){for(var j=0;j<5;j++)c.fillRect(Math.round((x1+Math.cos(ang+t0)*j*3-p[1]/2)/s)*s,Math.round((y1+Math.sin(ang+t0)*j*3-p[1]/2)/s)*s,p[1],p[1])})})});
  // 兵牌先占位，地名让着它；挤在一处的让大的
  (o.plates||[]).forEach(function(p){var l=Math.max(9,Math.min(91,X(p.x))),u=Math.max(6,Math.min(94,Y(p.y)+6));for(var j=0;j<4&&used.some(function(z){return Math.abs(z[0]-l)<z[2]+9&&Math.abs(z[1]-u)<9});j++)u+=u>80?-9:9;if(used.some(function(z){return Math.abs(z[0]-l)<z[2]+8&&Math.abs(z[1]-u)<8}))return;used.push([l,u,9]);var e=el("s",p.foe?"foe":"",p.text);e.style.left=l+"%";e.style.top=u+"%";over.appendChild(e)});
  o.towns.forEach(function(q){if(q.x<0)return;var l=X(q.x),u=Y(q.y),m0=el("u",q.cap?"cap":"");m0.style.left=l+"%";m0.style.top=u+"%";over.appendChild(m0);
    var half=Math.max(5,q.n.length*(EC.lang()==="en"?1:1.9)),c0=Math.max(half,Math.min(100-half,l));if(u>92||used.some(function(z){return Math.abs(z[0]-c0)<z[2]+half&&Math.abs(z[1]-u-3)<8}))return;used.push([c0,u+3,half]);var e=el("em",null,q.n);e.style.left=c0+"%";e.style.top=u+"%";over.appendChild(e)});
  m.appendChild(cv);m.appendChild(over);
  m.onclick=function(e){var b=cv.getBoundingClientRect(),cx=Math.floor((e.clientX-b.left)/b.width*wide)-ox,cy=Math.floor((e.clientY-b.top)/b.height*tall)-oy,best=-1,far=9;for(var a=-2;a<=2;a++)for(var f=-2;f<=2;f++){var n=at(cx+a,cy+f),v=Math.abs(a)+Math.abs(f);if(n>=0&&v<far){far=v;best=n}}o.tap(best,cx,cy)};
  return m;
}

// ───── ④ 军务 ─────
var SIDE={own:["#7a3b2d","#4d241b"],foe:["#45627a","#2a3f50"],other:["#575c48","#3a3e30"],wild:["#33372b","#2a2e24"]};
function pageWar(box,d,now){
  var s=d.state,led=d.rows.filter(function(x){return x.id===d.led})[0];
  if(d.map){
    box.appendChild(grid(d.map,{pick:-1,color:function(n){return SIDE[d.map.realms[n].side]},arrows:d.map.marks.filter(function(m){return m.tx!=null}),plates:d.map.marks.slice().sort(function(a,b){return b.men-a.men}).map(function(m){return{x:m.x,y:m.y,foe:m.foe,text:EC.short(m.men)}}),
      towns:d.map.cities.map(function(c){return{x:c.x,y:c.y,n:txt(c.n),cap:c.cap}}),tap:function(n,x,y){var best=null,far=99;d.map.cities.forEach(function(c){var v=Math.abs(c.x-x)+Math.abs(c.y-y);if(v<far&&d.places.some(function(p){return p.id===c.id})){far=v;best=c}});if(best)turn("st:war:"+best.id+(d.led?":"+d.led:""))}}));
    if(d.places.length>1){var st=el("div","dq-strip");d.places.forEach(function(p){var b=button(p.id===d.pick?"on":"",function(){turn("st:war:"+p.id+(d.led?":"+d.led:""))});b.appendChild(sic(p.hot?"swords":p.ours?"shield":"flag",18));b.appendChild(el("span",null,txt(p.n)));st.appendChild(b)});box.appendChild(st)}
    var c=el("div","ps-c"),h=el("div","aq-f");h.appendChild(sic(s.attack?"swords":"shield",20));css2(h,"color:var(--ink);font-size:15px");h.appendChild(el("span",null,t(s.odds>=0?"aq_battle":s.attack?"aq_plan":"aq_guard",txt(s.name))));
    var f=parts([s.odds>=0?[t("aq_us",EC.short(s.own)),"ps-gr"]:null,[t("aq_them",EC.short(s.foe)),"ps-re"],s.odds>=0?[t("aq_odds",s.odds),"ps-go"]:null]);css2(f,"margin-left:auto");h.appendChild(f);c.appendChild(h);
    if(s.odds>=0){var b2=el("div","aq-s"),i=el("i"),j=el("i"),v=s.own+s.foe>0?s.own/(s.own+s.foe)*100:50;css2(b2,"height:12px;margin:0");i.style.cssText="width:"+v+"%;background:"+GREEN;j.style.cssText="flex:1;background:"+RED;b2.appendChild(i);b2.appendChild(j);c.appendChild(b2)}box.appendChild(c);
  }else box.appendChild(stage(d,d.modern?"war":"tent","aq-mid"));
  box.appendChild(head("military",t(d.map?"aq_whom":"aq_armies"),d.map?t("aq_power"):t("aq_menall",EC.short(d.men))));if(!d.rows.length)box.appendChild(sub(t("aq_noarmy"),"c"));
  d.rows.forEach(function(x){
    var b=button("ps-op"+(x.id===d.led?" on":""),function(){if(d.map)turn("st:war:"+d.pick+":"+x.id);else go("st:old:military",true)}),l=el("div","ps-l");css2(b,"padding:5px 9px");var fc=face(x.look,x.kin);fc.style.flex="none";l.appendChild(fc);
    var g=el("span","ps-grow",txt(x.general?x.general+" "+x.n:x.n));g.appendChild(el("span","sub",[EC.short(x.men),x.months!=null?x.there?t("aq_there"):t("aq_far",x.months):x.task,x.order?"→ "+txt(x.order):null].filter(Boolean).join(" · ")));l.appendChild(g);
    var v=x.power!=null?x.power:Math.round(x.men/Math.max(1,x.full)*100),m=css2(meter(v,v>=60?GREEN:v>=35?GOLD:RED),"flex:none;width:26%");l.appendChild(m);l.appendChild(css2(el("span",null,String(v)),"flex:none;width:28px;text-align:right;font-size:14px"));b.appendChild(l);box.appendChild(b)});
  if(d.tactics){
    if(!d.tactics.some(function(x){return x.id===tac}))tac=d.tactics[0].id;
    var a=el("div","dq-ag three");d.tactics.forEach(function(x){var b=button(x.id===tac?"on":"",function(){tac=x.id;D.pick().tac=tac;D.draw()});b.appendChild(el("span",null,tacName(x.id,s)));
      b.appendChild(el("small",x.id==="lure"?"ps-re":x.id==="hold"?"ps-gr":"ps-go",t("aq_odds",x.odds)));b.appendChild(el("small",x.id==="lure"?"ps-re":"sub",x.id==="lure"?t("aq_rout",x.rout):t("aq_loss",signed(x.own)+"%")));a.appendChild(b)});box.appendChild(css2(a,"margin:8px 0 6px"));
  }
  var q=el("div","dq-ag three"),rf=d.refit,key="refit",hot=D.armed(key);
  [["people",t("aq_refit"),hot?t("aq_again"):rf.off?rf.off:t("aq_lack",EC.short(rf.missing)+" · −"+EC.short(rf.cost)),rf.off?"sub":"ps-re",function(){if(rf.off)EC.toast(rf.off,true);else D.twice(key,function(){D.send("sta:refit",null,null,t("aq_refit"))})}],
   ["cash_coins",t("aq_pay"),d.unpaid?t("aq_owed"):t("aq_paid"),d.unpaid?"ps-re":"ps-gr",function(){go("st:purse",true)}],
   ["helmet",t("aq_form"),t("aq_corps",d.corps),"sub",function(){go("st:old:military",true)}]].forEach(function(x,n){var b=button(n===0&&hot?"on":"",x[4]);b.appendChild(sic(x[0],22));b.appendChild(el("span",null,x[1]));b.appendChild(el("small",x[3],x[2]));q.appendChild(b)});box.appendChild(css2(q,"margin-bottom:7px"));
  d.writs.forEach(function(x){box.appendChild(row(sic("token",22),txt(x.text),null,t("tst_left_month_w",x.left)))});
  (S().wars||[]).forEach(function(x){if(x.table)box.appendChild(row(sic("whiteflag",24),t("aq_peace",txt(x.enemy)),null,"›",function(){EC.old.peace(x)}))});
  if(led&&s){var name=t(s.attack?"aq_sendatk":"aq_senddef",txt(led.n),tacName(tac,s),txt(s.name)),g0=button("ps-btn w",function(){D.twice("army",function(){D.send("corps_order",led.id,d.pick+":"+tac,name);EC.toast(t("sent_ok",name))})});g0.textContent=D.armed("army")?t("aq_again"):name;foot(box,g0)}
}

// ───── ⑤ 律法 ─────
function pageLaw(box,d){
  if(d.docket.length>1||d.suspect&&d.docket.length){var st=el("div","dq-strip");d.docket.forEach(function(c){var b=button(c.id===d["case"]?"on":"",function(){turn("st:law:"+c.id)});b.appendChild(el("span",null,txt(c.n)+" · "+txt(c.law)));st.appendChild(b)});box.appendChild(st)}
  if(!d.guilt)box.appendChild(stage(d,"hall","aq-mid"));
  else{
    var s=D.stage(d,"hall");s.className+=" aq-low";var one=!d.accuser||d.accuser.kin===d.who.kin;K.figure(s,d.who.look,d.who.kin,one?"50%":"28%",165);
    if(!one){var a=K.figure(s,d.accuser.look,d.accuser.kin,"74%",165);a.firstChild.style.transform="scaleX(-1)"}
    D.speak(s,(d.accuser||d.who).name,(d.accuser||d.who).title,d.mood,d.say);box.appendChild(s);
    var two=el("div","dq-2");[["guilt","ps-re"],["mercy","ps-gr"]].forEach(function(q){var c=el("div","ps-c aq-w"),h=el("div","h");h.appendChild(el("span",q[1],t("aq_"+q[0])));h.appendChild(el("b",q[1],String(d[q[0]+"Sum"])));c.appendChild(h);
      if(!d[q[0]].length)c.appendChild(sub(t("aq_none")));d[q[0]].forEach(function(x){var r=el("div","r");r.appendChild(el("span",null,txt(x.n)));r.appendChild(el("span",q[1],signed0(x.v)));c.appendChild(r)});two.appendChild(c)});box.appendChild(css2(two,"margin-bottom:9px"));
    var v=el("div","aq-sv"),u=el("u");u.style.left=10+d.grade/4*80+"%";v.appendChild(u);box.appendChild(v);var l=el("div","aq-sl"),near=Math.round(d.grade);[0,1,2,3,4].forEach(function(i){l.appendChild(css2(el("span",i===near?"ps-go":"",t("aq_g"+i)),"width:20%;text-align:center"))});box.appendChild(l);
  }
  (d.acts||[]).forEach(function(x){act(box,"j"+x.id,{i:{law:"chain",mild:"minister",death:"sword",redeem:"helmet"}[x.id],n:w("aq_j_"+x.id),sub:txt(x.sub)||null},[x.graft?[t("aq_graft",signed(x.graft)),x.graft<0?"ps-gr":"ps-re"]:null,x.renown?[t("aq_fame","−"+x.renown+"%"),"ps-re"]:null,x.grievance?[t("aq_grudge",txt(x.side),signed(x.grievance)),x.grievance>0?"ps-re":"ps-gr"]:null],function(){D.send("sta:judge",d["case"],x.id,w("aq_j_"+x.id))})});
  if(d.charges){box.appendChild(head("edict",t("aq_charge")));d.charges.forEach(function(x){act(box,"h"+x.id,{i:"edict",n:txt(x.n)},[[t("aq_upto",txt(x.top)),"ps-re"]],function(){D.send("charge",d.suspect,x.id,txt(d.who.name)+"："+txt(x.n));go("st:law")})})}
  if(d.accused.length){box.appendChild(head("eye",t("aq_accused"),t("aq_hitsof")));d.accused.forEach(function(x){box.appendChild(row(face(x.look,x.kin),txt(x.n),t("aq_by",txt(x.by)),parts([[t("aq_hits",x.hits),x.hits>1?"ps-re":"ps-go"],["›",""]]),function(){go("st:law:p"+x.id,true)},d.suspect===x.id?"on":""))})}
  var f=el("button","dq-hint");css2(f,"width:100%;clip-path:none;gap:8px;justify-content:space-between;min-height:42px");f.onclick=function(){go("st:old:law",true)};
  [["book",t("aq_laws",d.laws)],["lock",t("aq_jail",d.jail)],["edict",txt(d.amnesty)],[null,txt(d.stance)+" ›"]].forEach(function(q){var s=el("span");css2(s,"display:inline-flex;align-items:center;gap:5px;white-space:nowrap");if(q[0])s.appendChild(sic(q[0],18));s.appendChild(document.createTextNode(q[1]));f.appendChild(s)});box.appendChild(f);
}
function signed0(v){return(v>0?"+":v<0?"−":"")+Math.abs(v)}

// ───── ⑥ 诸道 ─────
function shade(v){return v>=75?["#4a7a3e","#2f5228"]:v>=50?["#8f7430","#5e4c20"]:["#84352b","#54211b"]}
function pageProvs(box,d){
  if(d.none){box.appendChild(sub(t("fq_nocity"),"c"));return}
  var n=-1;d.units.forEach(function(q,i){if(q.id===d.pick)n=i});
  box.appendChild(grid(d,{pick:n,color:function(i){return shade(d.units[i].c)},tap:function(i){if(i>=0)turn("st:provs:"+d.units[i].id)},towns:d.units.map(function(q){return{x:q.x,y:q.y,n:txt(q.n),cap:q.cap,z:q.z,on:q.id===d.pick}}).sort(function(a,b){return b.on-a.on||b.z-a.z})}));
  var l=el("div","fq-l");l.style.justifyContent="center";[["#5f9a52","aq_smooth"],["#b7963f","aq_partly"],["#b0483a","aq_stuck"]].forEach(function(q){var s=el("span");s.appendChild(dot(q[0]));s.appendChild(document.createTextNode(t(q[1])));l.appendChild(s)});box.appendChild(l);
  var x=d.unit,c=el("div","ps-c"),r=el("div","aq-r"),g=el("div");if(x.head)r.appendChild(face(x.head.look,x.head.kin,true));
  g.appendChild(el("div",null,txt(x.n)));g.lastChild.appendChild(css2(el("span","sub",t("aq_cities",x.cities)),"margin-left:8px"));g.appendChild(el("div","sub",x.head?[txt(x.head.name),x.direct?null:x.years>0?t("aq_inpost",x.years):t("aq_newpost")].filter(Boolean).join(" · "):t("aq_nohead")));r.appendChild(g);
  if(x.grade&&!x.direct){var q=el("div","gd",t("aq_exam")),b=el("b",null,x.grade);b.style.color=good((x.control+x.remit+x.loyal)/3);q.appendChild(b);r.appendChild(q)}c.appendChild(r);
  c.appendChild(line(t("aq_writ"),x.control,good(x.control),50,x.control+"%"));c.appendChild(line(t("aq_tax"),x.remit,good(x.remit),null,t("aq_remit",x.remit)));c.appendChild(css2(line(t(x.town||x.direct?"aq_order":"aq_loyal"),x.loyal,good(x.loyal),30,String(x.loyal)),"margin:0"));box.appendChild(c);
  (x.acts||[]).forEach(function(a){
    var fx=a.id==="recall"?[a.refuse?[t("aq_refuse",a.refuse),"ps-go"]:null,[t("aq_gap"),"sub"]]:a.id==="road"?[[t("aq_writup"),"ps-gr"],[t("aq_road",a.cost),"ps-go"]]:[coin(-a.cost),[t("aq_halve"),"ps-gr"]];fx.push([t("tst_left_month_w",a.months),"sub"]);
    act(box,"p"+a.id,{i:a.i,n:w("aq_a_"+a.id),off:a.off},fx,function(){if(a.id==="road"&&x.town)D.send("road",x.town,null,txt(x.n));else D.send("sta:"+a.id,d.pick,null,w("aq_a_"+a.id))})});
  if(x.realm)more(box,t("aq_relate"),"envoy",function(){go("realm:"+x.realm,true)});
  if(x.towns){box.appendChild(head("city",t("aq_towns")));x.towns.forEach(function(q){box.appendChild(row(sic(q.cap?"palace":"city",22),txt(q.n),null,parts([[t("aq_writ")+" "+q.c+"%",q.c>=75?"ps-gr":q.c>=50?"ps-go":"ps-re"]])))})}
  more(box,t("aq_citylist"),"list",function(){go("st:old:cities",true)});
}

// ───── ⑦ 朝局 ─────
function factions(ss){return ss.factions.slice().sort(function(a,b){return b.share-a.share||b.grievance-a.grievance})}
function pageCourt(box,d,now){
  var ss=S().session;
  if(!ss){
    box.appendChild(stage(d,"hall","aq-mid"));box.appendChild(head("minister",t("aq_ministers")));if(!d.people.length)box.appendChild(sub(t("aq_none"),"c"));
    d.people.forEach(function(p){box.appendChild(row(face(p.look,p.kin),txt(p.n),txt(p.post)||null,t("d_age",p.age)))});return;
  }
  var h=el("div","dq-row");h.appendChild(el("span","sub",t("ss_temp")));var tb=el("div","aq-t"),u=el("u");u.style.left=ss.temp+"%";tb.appendChild(u);h.appendChild(tb);h.appendChild(el("span",ss.temp>=66?"ps-re":ss.temp>=33?"ps-go":"ps-gr",t("ss_"+(ss.zone==="calm"||ss.zone==="strife"||ss.zone==="minister"?ss.zone:ss.temp>=66?"minister":ss.temp>=33?"strife":"calm"))));box.appendChild(h);
  if(ss.verdict)box.appendChild(hint(txt(ss.verdict.text)));
  var list=factions(ss),id=now.split(":")[2]||list[0]&&list[0].id,f=list.filter(function(q){return q.id===id})[0]||list[0],show=list.slice(0,4);if(f&&show.indexOf(f)<0)show[3]=f;
  if(f){
    var hall=el("div","aq-h"),s=D.stage(d,"throne"),n=show.length;hall.appendChild(s);var pl=el("div","pl");
    show.forEach(function(q,i){
      if(q.look!=null){var fig=K.figure(s,q.look,q.pid,(i+.5)/n*100+"%",Math.round(96+Math.min(50,q.share)*1.1));if(q.id!==f.id)fig.style.filter="brightness(.72)"}
      var b=button(q.id===f.id?"on":"",function(){turn("st:court:"+q.id)});b.appendChild(EC.ideo(q.ideo,26));b.appendChild(el("span",null,txt(q.name)));b.appendChild(el("small",null,q.share+"%"));var m=el("i"),v=el("u");v.style.cssText="width:"+q.grievance+"%;background:"+(q.grievance>=60?RED:q.grievance>=30?GOLD:GREEN);m.appendChild(v);b.appendChild(m);pl.appendChild(b)});
    hall.appendChild(pl);box.appendChild(hall);
    if(list.length>n){var st=el("div","dq-strip");list.forEach(function(q){var b=button(q.id===f.id?"on":"",function(){turn("st:court:"+q.id)});b.appendChild(EC.ideo(q.ideo,18,true));b.appendChild(el("span",null,txt(q.name)+" "+q.share+"%"));st.appendChild(b)});box.appendChild(st)}
    var c=el("div","ps-c"),r=el("div","ps-l");css2(r,"margin-bottom:7px");var ii=EC.ideo(f.ideo,28);ii.style.flex="none";r.appendChild(ii);var g=el("span","ps-grow",txt(f.name));g.appendChild(css2(el("span","sub",[f.office,f.leader].filter(Boolean).map(txt).join(" ")),"margin-left:8px"));r.appendChild(g);
    r.appendChild(el("span",f.lean>=20?"ps-re":f.lean<=-20?"ps-gr":"sub",f.lean>=20?t("ss_hawk"):f.lean<=-20?t("ss_dove"):""));c.appendChild(r);
    c.appendChild(line(t("ss_favor"),f.favor,BLUE,null,String(f.favor)));c.appendChild(css2(line(t("ss_grievance"),f.grievance,RED,60,f.grievance>=60?t("aq_turncoat"):String(f.grievance),f.grievance>=60?"ps-re":""),"margin:0"));box.appendChild(c);
    var acts=f.acts||[];if(acts.length){var a=el("div","dq-ag aq-4");acts.forEach(function(q){var k="f"+f.id+q.kind,hot=D.armed(k),b=button((hot?"on":"")+(q.off?" no":""),function(){if(q.off){EC.toast(q.label+"："+q.off,true);return}D.twice(k,function(){D.send("sact:"+f.id,null,q.kind,q.label)});});b.appendChild(EC.ic(q.icon,22));b.appendChild(el("span",null,q.label));b.appendChild(el("small",q.raise?"ps-gr":"ps-re",hot?t("aq_again"):q.off||txt(q.effect).split(" · ")[0]));a.appendChild(b);if(hot)open=q});box.appendChild(css2(a,"margin-bottom:7px"));
      var on=acts.filter(function(q){return D.armed("f"+f.id+q.kind)})[0];if(on)box.appendChild(hint([on.label,txt(on.cost),txt(on.effect)].filter(Boolean).join(" · ")))}
  }
  box.appendChild(head("hu",t("ss_issues"),t("aq_sides")));if(!ss.issues.length)box.appendChild(sub(t("ss_none",ss.next),"c"));
  ss.issues.forEach(function(x){
    var key="i"+x.id,sel=D.pick().issue===x.id,b=button("ps-op"+(sel?" on":""),function(){var p=D.pick();p.issue=sel?null:x.id;D.draw()}),l=el("div","ps-l");var ic=EC.ic(x.icon,24);ic.style.flex="none";l.appendChild(ic);l.appendChild(css2(el("span",null,txt(x.title)),"flex:none;width:34%;line-height:1.25"));
    var m=el("div","dq-pw");[[x.yes,GREEN],[x.wait,"#3a3e33"],[x.no,RED]].forEach(function(q){var i=el("i");i.style.cssText="flex:"+q[0]+";background:"+q[1];m.appendChild(i)});l.appendChild(m);l.appendChild(css2(el("span","ps-go",t(x.shelved?"ss_shelved":"ss_wait")+" ›"),"flex:none;font-size:14px"));b.appendChild(l);box.appendChild(b);
    if(!sel)return;
    var e=el("div","aq-e");if(x.note)e.appendChild(el("div",null,txt(x.note)));x.stances.filter(function(q){return q.stance}).slice(0,5).forEach(function(q){var r=el("div");r.appendChild(el("span",null,txt(q.name)));r.appendChild(el("span","sub",txt(q.reason)));r.appendChild(el("b",q.stance>0?"ps-gr":"ps-re",t(q.stance>0?"ss_yes":"ss_no")));e.appendChild(r)});box.appendChild(e);
    (ss.choices||["approve","reject","shelve","refer"]).forEach(function(c){var p=(x.predict||[]).filter(function(q){return q.choice===c})[0];act(box,key+c,{i:{approve:"seal",reject:"veto",shelve:"lock",refer:"diet"}[c],n:t("ss_c_"+c),sub:p?txt(p.text):null},null,function(){D.send("session:"+x.id,null,c,t("ss_c_"+c));D.pick().issue=null})});
  });
  if(ss.queue||ss.deferred)box.appendChild(sub([ss.queue?t("ss_queue",ss.queue):null,ss.deferred?t("ss_deferred",ss.deferred):null].filter(Boolean).join(" · ")));
  more(box,t("aq_courtmore"),"list",function(){go("st:old:session",true)});if(S().courtp)more(box,txt(S().courtp.title)+t("aq_detailof"),"eye",function(){go("st:old:power",true)});if(!pg("papacy"))more(box,t("fq_see"),"keys",function(){go("fa:see",true)});
}
function pg(id){var x=document.getElementById(id+"-card");return!x||x.hidden}
function weights(x,d){var e=el("div","aq-e");[["push","pushLabel","ps-gr"],["pull","pullLabel","ps-re"]].forEach(function(q){if((x[q[0]]||[]).length){var r=el("div");r.appendChild(el("span",q[2],d[q[1]]));r.appendChild(el("span",null,x[q[0]].map(txt).join(" · ")));e.appendChild(r)}});return e}
function pageDecide(box,d){
  box.appendChild(stage(d,"throne","aq-mid"));var q=S().decisions;if(!q){box.appendChild(sub(t("aq_none"),"c"));return}
  if((q.running||[]).length)box.appendChild(head("calendar",q.runningTitle));
  (q.running||[]).forEach(function(x){var c=el("div","ps-c");c.appendChild(el("div",null,txt(x.name)));if(x.line)c.appendChild(el("div","sub",txt(x.line)));c.appendChild(css2(meter(Math.round((x.share||0)*100),BLUE),"margin-top:6px;flex:none"));box.appendChild(c)});
  var fit=(q.options||[]).filter(function(x){return x.fit}).sort(function(a,b){return!!b.advice-!!a.advice}),no=(q.options||[]).filter(function(x){return!x.fit});
  box.appendChild(head("seal",q.optionsTitle));if(q.busy)box.appendChild(hint(txt(q.busy)));if(!fit.length)box.appendChild(sub(q.noneFit,"c"));
  fit.slice(0,14).forEach(function(x){var k="o"+x.id+(x.target||"");act(box,k,{i:"edict",n:txt(x.name),off:q.busy},[x.advice?[txt(x.advice),"ps-gr"]:null,[txt(x.ratio),"ps-go"],[txt(x.cost),"sub"]],function(){D.send(x.id,x.target,null,txt(x.name))});if(D.armed(k))box.appendChild(weights(x,q))});
  if(no.length){var sh=D.pick().no;more(box,q.unfitMore.split("{0}").join(no.length),"lock",function(){D.pick().no=!sh;D.draw()});if(sh)no.slice(0,40).forEach(function(x){box.appendChild(row(sic("edict",22),txt(x.name),null,txt(x.state),null,"no"))})}
  if(q.last){box.appendChild(head("list",q.lastTitle,txt(q.last.by)));var won=q.last.options.filter(function(x){return x.tone==="good"})[0];box.appendChild(row(sic(won?"seal":"veto",22),won?txt(won.name):q.lastNothing,null,null))}
}
function pageOfficers(box,d){
  box.appendChild(stage(d,"study","aq-mid"));var dc=S().decrees||{},rv=(dc.review||{}).rows||[],staff=(dc.groups||[]).filter(function(g){return g.id==="staff"})[0],vac=staff?(staff.offices||[]).filter(function(o){return!o.holder}).length:0;
  if(staff)more(box,w("aq_staff"),"minister",function(){go("st:grp:staff",true)},vac?t("aq_vacant",vac):t("aq_full0"));
  box.appendChild(head("people",t("aq_officers"),t("d_count",rv.length)));if(!rv.length)box.appendChild(sub(t("aq_none"),"c"));
  rv.slice().sort(function(a,b){return(b.hits||[]).length-(a.hits||[]).length||(b.corr||0)-(a.corr||0)}).slice(0,D.pick().all?99:10).forEach(function(p){
    var n=(p.hits||[]).length;box.appendChild(row(face(p.look,p.pid||p.id),txt(p.name),[txt(p.post),txt(p.fac)].filter(Boolean).join(" · "),parts([n?[t("aq_hits",n),"ps-re"]:p.corr!=null?[t("aq_corr",Math.round(p.corr*100)),p.corr>=.3?"ps-re":"sub"]:null,["›",""]]),function(){EC.old.review(p)}))});
  if(rv.length>10&&!D.pick().all)more(box,t("rv_more",rv.length-10),"list",function(){D.pick().all=true;D.draw()});
}

// ───── ⑧ 施政 ─────
function grp(id){return((S().decrees||{}).groups||[]).filter(function(g){return g.id===id})[0]}
function pageGovern(box,d){
  var s=S(),dc=s.decrees||{},c=el("div","ps-c"),gv=s.govern;css2(c,"padding-bottom:5px");
  function opts(name,list,key){var r=el("div","aq-o"+wideLabel());r.appendChild(el("span",null,name));list.forEach(function(o){var k=key+o.label,hot=D.armed(k),b=button((o.on||hot?"on":"")+(!o.on&&!o.id?" no":""),function(){if(o.on){EC.toast(txt(o.note||o.label));return}if(!o.id||o.off){EC.toast(txt(o.off||o.note||o.label),true);return}EC.toast(txt(o.label+(o.note?"："+o.note:"")));D.twice(k,function(){D.send(o.id,null,null,name+"："+o.label)})});b.textContent=hot?t("aq_again2"):txt(o.label).replace(name,"");r.appendChild(b)});c.appendChild(r)}
  if(gv)gv.cards.forEach(function(q){(q.items||[]).forEach(function(x){
    if(x.t==="sl"&&x.id==="policy:tax"){var r=el("div","aq-o"+wideLabel());r.appendChild(el("span",null,txt(x.label)));
      [-1,1].forEach(function(z){var v=x.value+z*(x.step||5),k="tx"+z,b=button("pm"+(D.armed(k)?" on":""),function(){var off=z>0?d.upOff:d.downOff;if(off){EC.toast(off,true);return}D.twice(k,function(){D.send("policy:tax:"+v,null,null,t("aq_tax1",v))});if(D.armed(k))EC.toast(t("aq_tax1",v)+" · "+t("aq_again"))});b.textContent=z<0?"−":"+";if(z>0)r.appendChild(meter((x.value-x.min)/(x.max-x.min)*100,GOLD,x.mark==null?null:(x.mark-x.min)/(x.max-x.min)*100));r.appendChild(b)});
      r.appendChild(css2(el("span","ps-go",x.value+"%"),"width:40px;text-align:right;color:#E8BC55"));c.appendChild(r)}
    else if(x.t==="sl"&&!x.id&&x.icon!=="k_mandate"){var m=el("div","aq-o"+wideLabel()),hi=x.mark!=null&&x.value>=x.mark;m.appendChild(el("span",null,txt(x.label)));m.appendChild(meter(x.value/(x.max||100)*100,hi?RED:x.tone==="g"?GREEN:GOLD,x.mark));m.appendChild(css2(el("span",hi?"ps-re":"",txt(x.text!=null?x.text:x.value)),"width:40px;text-align:right"+(hi?";color:#D0604C":"")));c.appendChild(m)}
    else if(x.t==="seg"&&(x.opts||[]).length<=4)opts(txt(x.label),x.opts,"s"+x.label);
  })});
  if(c.children.length)box.appendChild(c);
  function tiles(icon,name,list){list=list.filter(Boolean);if(!list.length)return;box.appendChild(head(icon,name));var a=el("div","dq-ag aq-4");list.forEach(function(q){var b=button("",function(){typeof q.go==="function"?q.go():go(q.go,true)});b.appendChild(sic(q.i,24));b.appendChild(el("span",null,q.n));b.appendChild(el("small",q.k||"sub",txt(q.s)||"—"));if(q.b)b.appendChild(el("i",null,String(q.b)));a.appendChild(b)});box.appendChild(css2(a,"margin-bottom:8px"))}
  var st=grp("staff"),pa=grp("palace"),ct=grp("court"),hm=grp("home"),dv=grp("division"),sp=grp("spy"),lw=grp("law"),vac=st?(st.offices||[]).filter(function(o){return!o.holder}).length:0,cases=(dc.pending||[]).filter(function(p){return p.kind==="case"}).length,heir=((s.overview||{}).heir||{}).name;
  tiles("palace",w("aq_s_court"),[
    st&&{i:"minister",n:t("aq_g_staff"),s:vac?t("aq_vacant",vac):t("aq_full0"),k:vac?"ps-go":"",go:"st:officers"},
    (pa||s.palace)&&{i:"crown",n:w("aq_g_palace"),s:heir?t("aq_heir",txt(heir)):t("aq_noheir"),k:heir?"":"ps-go",go:pa?"st:grp:palace":"st:works"},
    ct&&{i:"hu",n:t("aq_g_court"),s:ct.busy?t("aq_inhand"):ct.items.length?t("aq_canraise",ct.items.length):t("aq_none"),k:ct.busy?"ps-gr":"",go:"st:grp:court"},
    {i:"sentencing",n:t("aq_g_law"),s:cases?t("aq_cases",cases):t("aq_nocase"),k:cases?"ps-go":"",b:cases,go:"st:law"}]);
  tiles("city",t("aq_s_home"),[
    hm&&{i:"farmland",n:t("aq_g_home"),s:t("aq_homes"),go:"st:grp:home"},dv&&{i:"title",n:t("aq_g_division"),s:t("aq_units",(dv.list||[]).length),go:"st:grp:division"},
    window.REFORM&&{i:"governance",n:t("aq_g_inst"),s:s.reforms?t("aq_reform"):t("aq_steady"),k:s.reforms?"ps-gr":"",b:s.reforms,go:"rf:inst"},window.FAITH&&{i:"temple",n:t("fq_tile"),s:d.faith||t("aq_nofaith"),b:s.faiths,go:"fa:state"}]);
  tiles("globe",t("aq_s_out"),[
    {i:"envoy",n:t("g_diplomacy"),s:s.envoys?t("aq_envoys"):t("aq_quiet"),k:s.envoys?"ps-go":"",b:s.envoys,go:s.envoys?"case":"hub"},sp&&{i:"eye",n:t("aq_g_spy"),s:sp.spies.length?t("aq_spies",sp.spies.length):t("aq_nospy"),go:"st:grp:spy"},
    window.REFORM&&{i:"bulb",n:t("rq_techs"),s:txt(((s.overview||{}).era||{}).name),go:"rf:era"},{i:"hall_stone",n:w("aq_g_works"),s:t("aq_works"),go:"st:works"}]);
  if(s.modern||gv&&gv.cards.some(function(q){return(q.items||[]).some(function(x){return x.t!=="sl"&&!(x.t==="seg"&&(x.opts||[]).length<=4)})}))more(box,t("aq_policymore"),"governance",function(){go("st:grp:policy",true)});
  var sent=(dc.orders||[]).filter(function(o){return o.state==="sent"}),done=(dc.orders||[]).filter(function(o){return o.state!=="sent"}).slice(0,4),now=s.year*12+s.month;
  box.appendChild(head("seal",t("aq_orders"),sent.length?t("aq_ordernote"):null));if(!sent.length&&!done.length)box.appendChild(sub(t("d_no_orders"),"c"));
  sent.forEach(function(o){var gone=Math.max(0,now-(o.year*12+o.month)),l=el("div","ps-l"),b=el("div","ps-op");l.appendChild(sic("token",22));l.firstChild.style.flex="none";l.appendChild(el("span","ps-grow",txt(o.text)));l.appendChild(css2(meter(gone/Math.max(1,gone+o.left)*100,BLUE),"flex:none;width:26%"));l.appendChild(css2(el("span","sub",o.left?t("tst_left_month_w",o.left):t("aq_soon")),"flex:none;width:52px;text-align:right"));b.appendChild(l);box.appendChild(b)});
  done.forEach(function(o){box.appendChild(row(sic(o.state==="done"?"seal":"veto",22),txt(o.text),txt(o.note)||null,parts([[t("o_"+o.state),o.state==="done"?"ps-gr":"ps-re"]])))});
}
function pageWorks(box,d){
  var s=S();if(s.rites)more(box,t("ri_title"),"ding",EC.old.rites);if(s.build)more(box,txt(s.build.title),"houses",function(){go("st:old:build",true)});if(s.palace)more(box,w("aq_g_palace"),"palace",EC.old.palace);if(s.ambition)more(box,t("am_title"),"tablet",EC.old.ambition);
}
function pageGroup(box,d,now){var id=now.split(":")[2],s=S();if(id==="palace"){if(s.palace)more(box,t("aq_inner"),"palace",EC.old.palace);if(s.ambition)more(box,t("am_title"),"tablet",EC.old.ambition)}if(id==="home"&&s.govern)more(box,t("aq_policymore"),"governance",function(){go("st:grp:policy",true)})}

// 旧的细页：在哪个页签、露出哪几块
var OLD={fiscal:["realm","fiscal-card"],purse:["realm","purse-card"],modern:["realm","modern-card"],military:["realm","military-card","wars"],law:["realm","law-card"],cities:["realm","cities","prov-card"],overview:["realm","ov","a2hs","adm-card"],build:["realm","build"],
  session:["court","session-card"],power:["court","courtp"],review:["court","review-card"]};
var OWNER={memo:"reports",news:"reports",files:"reports",realm:"realm",purse:"realm",cut:"realm",war:"realm",law:"realm",provs:"realm",court:"court",decide:"court",officers:"court",govern:"decrees",works:"decrees",grp:"decrees"};
var PAGES={memo:pageMemo,files:pageFiles,news:function(){},realm:pageRealm,purse:pagePurse,cut:pageCut,war:pageWar,law:pageLaw,provs:pageProvs,court:pageCourt,decide:pageDecide,officers:pageOfficers,govern:pageGovern,works:pageWorks,grp:pageGroup,old:function(){}};
function pending(){var s=S();return((s.decrees||{}).pending||[]).length+((s.event||{}).event?1:0)+(s.envoys||0)}
function fresh(){try{var s=S(),q=JSON.parse(localStorage.getItem("ec_seen_"+s.realm.name)||"null");return(s.reports||[]).filter(function(r){return!q||r.id>q.id}).length}catch(e){return 0}}
DIPLO.extend("st",{
  home:function(q){var p=part(q);return p==="old"?{reports:"st:memo",realm:"st:realm",court:"st:court"}[(OLD[q.split(":")[2]]||["realm"])[0]]:{reports:"st:memo",realm:"st:realm",court:"st:court",decrees:"st:govern"}[OWNER[p]]},
  owner:function(q){var p=part(q);return p==="old"?(OLD[q.split(":")[2]]||["realm"])[0]:OWNER[p]},
  root:function(q){return["old","grp","works","cut"].indexOf(part(q))<0},
  old:function(q){var p=part(q),id=q.split(":")[2];if(p==="news")return["since","reports"];if(p==="grp")return["decrees"];return p==="old"?(OLD[id]||[]).slice(1):null},
  sig:function(q){var s=S(),p=part(q);if(p==="old")return 0;return JSON.stringify(p==="purse"?[s.fiscal&&s.fiscal[0],s.figures,(s.decrees||{}).books]:p==="court"?s.session:p==="decide"?s.decisions:p==="officers"||p==="govern"?[s.decrees&&[s.decrees.groups,s.decrees.orders,s.decrees.review,(s.decrees.pending||[]).length],s.govern,s.envoys,s.reforms,s.faiths]:p==="memo"||p==="news"?[fresh(),pending(),s.month]:p==="war"?s.wars:0)},
  title:function(q,d){
    var p=part(q),s=S(),n,r="";if(d&&d.ready){last.modern=d.modern;last.line=d.line;last.flag=d.flag}if(d&&!d.realm)d=null;
    if(p==="memo"||p==="news"||p==="files"){n=w("aq_memo");r=t("date",s.year,s.month)}
    else if(p==="realm"){n=t("tab_realm");var k=d&&d.rank;r=k?t("aq_rank",k):""}
    else if(p==="purse"||p==="cut"){n=p==="cut"?t("aq_cut"):w("aq_purse");r=d&&d.years?d.deficit?t("aq_last",d.years):t("aq_surplus"):""}
    else if(p==="war"){n=t("aq_war");r=d?d.wars?t("aq_wars",d.wars):t("aq_nowar"):""}
    else if(p==="law"){n=w("aq_law");r=d&&d.docket?d.docket.length?t("aq_cases",d.docket.length):t("aq_nocase"):""}
    else if(p==="provs"){n=w("aq_provs");r=d&&d.total?t("aq_total",d.total)+(d.court?" · "+t("aq_direct",d.own):""):""}
    else if(p==="court"||p==="decide"||p==="officers"){n=p==="court"?t("tab_court"):w("aq_"+p);r=s.session?t("aq_next",s.session.next):""}
    else if(p==="govern"){n=t("tab_decrees");r=d&&d.authority!=null?t("aq_auth",d.authority):""}
    else if(p==="works")n=w("aq_g_works");
    else if(p==="grp"){var g=q.split(":")[2];n=t("g_"+g)}
    else{var o=q.split(":")[2];n=o==="purse"?w("aq_privy"):o==="modern"?t("aq_modern"):o==="military"?t("aq_form"):o==="law"?w("aq_law"):o==="cities"?t("aq_citylist"):o==="build"?txt((s.build||{}).title):o==="overview"?t("aq_detail"):o==="fiscal"?w("aq_purse"):t("tab_court")}
    return[n,r,last.flag?{flag:last.flag}:null,null];
  },
  tabs:function(q,d){
    var p=part(q),cases=((S().decrees||{}).pending||[]).filter(function(x){return x.kind==="case"}).length;function T(list){return list.map(function(x){return["st:"+x[0],x[1],x[2],x[0]===p]})}
    if(p==="memo"||p==="news"||p==="files")return T([["memo",t("aq_t_wait"),pending()],["news",t("aq_t_news"),fresh()],["files",t("aq_t_files")]]);
    if(["realm","purse","war","law","provs"].indexOf(p)>=0)return T([["realm",t("aq_t_all")],["purse",w("aq_purse")],["war",t("aq_war")],["law",w("aq_law"),cases],["provs",w("aq_provs")]]);
    if(p==="court"||p==="decide"||p==="officers"){var ss=S().session;return T([["court",w("aq_t_court"),ss&&ss.issues.length],["decide",w("aq_decide")],["officers",w("aq_officers0")]])}
    return null;
  },
  page:function(box,d,q){PAGES[part(q)](box,d,q)},
  after:function(box,q){if(part(q)==="grp")EC.old.group(q.split(":")[2]);var s=box.querySelector(".dq-strip .on");if(s)s.parentNode.scrollLeft=Math.max(0,s.offsetLeft-s.parentNode.offsetLeft-60)},
  every:function(q){var p=part(q);return p==="war"||p==="provs"?6000:4000}
});
// 旧处的去处：国势/朝局/施政的哪一块 → 新的哪一屏
var TO={"realm/overview":"st:realm","realm/fiscal":"st:purse","realm/purse":"st:old:purse","realm/modern":"st:old:modern","realm/military":"st:war","realm/war":"st:war","realm/law":"st:law","realm/cities":"st:provs","court/session":"st:court","court/power":"st:court","court/decisions":"st:decide","court/review":"st:officers","court/papacy":"fa:see",realm:"st:realm",court:"st:court",reports:"st:memo",decrees:"st:govern"};
window.AFFAIRS={
  // 领着一国、坐定了才换成新页；选人、扮皇子官员、管理员照旧
  ready:function(){var s=EC.state();return!!(s&&s.loaded&&!s.admin&&!s.vacant&&s.realm)},
  holder:function(){var s=S();return s.realm&&s.realm.name+"|"+s.seat+"|"+EC.lang()},
  to:function(g){if(!this.ready())return false;var q=String(g),x=TO[q]||(/^decrees\//.test(q)?q==="decrees/diplomacy"?"hub":"st:grp:"+q.slice(8):null);if(!x)return false;DIPLO.open(x);return true},
  badges:function(){if(!this.ready())return;var s=S();EC.badge("nb-reports",pending());EC.badge("nb-court",s.session?s.session.issues.length:0);EC.badge("nb-decrees",(s.envoys||0)+(s.reforms||0)+(s.faiths||0))}
};
})();
