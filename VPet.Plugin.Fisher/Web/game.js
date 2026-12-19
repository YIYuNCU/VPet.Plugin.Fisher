'use strict';
const $=q=>document.querySelector(q),host=window.chrome.webview;
let viewId,roundId,revision=0;
const send=v=>host.postMessage(v==='ready'?v:`${viewId} ${roundId} ${v}`);
const act=$('#act'), card=$('#card'), menu=$('#menu');
const refusal=$('#refusal');
const setup=$('#setup'),bagDialog=$('#bagDialog'),sellDialog=$('#sellDialog'),shopDialog=$('#shopDialog'),tradeDialog=$('#tradeDialog');
let autoState={running:false},bagSort='time',sellSelection=new Set(),pendingTrade=null;
let scenes=[];
let game={state:'Ready'}, info={}, config, labels, photo, start=0, cast=-1000, ptr=null, loading=false;
const resource=id=>id.startsWith('assets/')?'https://assets.fisher.example/'+id:id;
const fmt=(key,...args)=>{let s=labels&&labels[key]!=null?labels[key]:key;args.forEach((a,i)=>{s=s.split('{'+i+'}').join(String(a))});return s};
function chargeColor(p){
 const hue=188+42*p;
 const light=68-24*p;
 return `hsl(${hue} 82% ${light}%)`;
}
function applyUiSettings(d){
 if(!config)config={};
 config.showChargePercent=d.showChargePercent!==false;
 config.chargeColorHint=d.chargeColorHint!==false;
 config.showOperationHints=d.showOperationHints!==false;
 config.showPredictionRing=!!d.showPredictionRing;
 config.reduceMotion=!!d.reduceMotion;
 config.highContrastHints=!!d.highContrastHints;
 document.body.classList.toggle('reduce-motion',config.reduceMotion);
 document.body.classList.toggle('high-contrast',config.highContrastHints);
 if(!config.showOperationHints)$('#hint').hidden=true;
}
function updateChargeDom(now){
 const el=$('#charge');if(!el)return;
 const charging=game.state==='Ready'&&!!game.held;
 el.hidden=!charging;
 if(!charging)return;
 const p=Math.max(0,Math.min(1,(now-start)/1000));
 const fill=$('#chargeFill'),value=$('#chargeValue');
 fill.style.width=(p*100).toFixed(1)+'%';
 fill.style.background=config?.chargeColorHint===false?'#7fdfe8':chargeColor(p);
 value.hidden=config?.showChargePercent===false;
 if(!value.hidden)value.textContent=Math.round(p*100)+'%';
}
function canTrade(){return !!info&&!info.readOnly&&((autoState.running&&!!autoState.reason)||(!autoState.running&&game.state==='Ready'&&!game.held&&!game.confirm))}
function paintBand(element,edges){
 if(!element||!edges)return;
 ['--a','--b','--c','--d'].forEach((key,i)=>element.style.setProperty(key,edges[i]+'%'));
}
function loadScene(site){
 const image=new Image();
 loading=true;act.disabled=true;
 const source=scenes[site]||config?.siteImages?.[site]||'Lake.png';
 image.onload=()=>{if(info.site!==site)return;photo=image;loading=false;updateButton();};
 image.onerror=()=>send('error');image.src=resource(source);
}
function releasePointer(){
 const id=ptr;ptr=null;
 if(id!==null && act.hasPointerCapture(id))act.releasePointerCapture(id);
}
function cancel(){releasePointer();send('cancel')}
act.onpointerdown=e=>{
 if(e.button!==0||ptr!==null||card.open||menu.open||refusal.open||loading)return;
 ptr=e.pointerId;act.setPointerCapture(ptr);send('down');
};
act.onpointerup=e=>{
 if(ptr!==e.pointerId)return;
 const inside=act.contains(document.elementFromPoint(e.clientX,e.clientY));
 releasePointer();send(inside?'up':'cancel');
};
act.onpointercancel=act.onlostpointercapture=e=>{if(ptr===e.pointerId)cancel()};
window.onblur=cancel;
$('#card .close').onclick=$('#ok').onclick=()=>send('close');
card.oncancel=e=>{e.preventDefault();send('close')};
$('#menu .close').onclick=()=>menu.close();
refusal.oncancel=e=>{e.preventDefault();send('cancel')};
$('#force').onclick=()=>send('force');
$('#change').onclick=()=>{send('cancel');refusal.close();showMenu('bait')};
$('#setup .close').onclick=()=>setup.close();
$('#auto').onclick=()=>{
 if(!config)return;
 $('#water').textContent=[config.siteNames?.[info.site]??config.sites?.[info.site],$('#bait strong').textContent].join(' · ');
 setup.showModal();renderAuto(autoState);
};
$('#begin').onclick=()=>{
 send(`auto ${$('input[name=length]:checked').value} ${Number($('#rare').checked)}`);
 setup.close();
};
$('#pause').onclick=()=>send(autoState.reason?'resume':'pause');
$('#stop').onclick=()=>send('stop');
function updateButton(){
 const busy=game.state!=='Ready'||game.held||game.confirm;
 for(const id of ['site','bait','rod'])if($('#'+id))$('#'+id).disabled=busy||autoState.running;
 if($('#auto'))$('#auto').disabled=busy||autoState.running||info.full||info.readOnly;
 if($('#book'))$('#book').disabled=busy||autoState.running;
 if($('#shop'))$('#shop').disabled=busy||(autoState.running&&!autoState.reason)||!!info.readOnly;
 if(!act)return;
 const rods=info.rods||[],baits=info.baits||[];
 const rod=rods.find(r=>r.id===info.rod),bait=baits.find(b=>b.id===info.bait);
 const resourceBlocked=!info.siteUnlocked?.[info.site]||(rod&&(!rod.owned||rod.durability<=0))||(bait&&bait.uses<=0);
 act.disabled=loading||autoState.running||!!info.readOnly||!!info.full||resourceBlocked||(['Invalid','Empty'].includes(info.fit)&&game.state==='Ready');
}
function showMenu(kind){
 if(!config||game.state!=='Ready'||game.held||autoState.running)return;
 menu.className=kind;
 const names=config.siteNames||config.sites||[];
 $('#menu strong').textContent=kind==='book'?`${names[info.site]} · ${labels['图鉴']} ${info.unique}/${info.total}`:labels[{site:'钓场',rod:'钓竿',bait:'鱼饵'}[kind]];
 const list=$('.items');list.replaceChildren();
 const data=kind==='book'?[...info.cards,...info.missing]:(kind==='site'?names.map((name,index)=>({name,index})):info[kind+'s']||[]);
 data.forEach((item,index)=>{
  const row=document.createElement(kind==='book'||kind==='site'?'button':'button');
  if(kind==='book'){
   const image=new Image();if(item.image)image.src=resource(item.image);
   if(!item.count)image.className='unknown';
   const details=document.createElement('small');
   details.textContent=item.count?`×${item.count} · ${item.best} g`:(item.rank||'');
   if(item.image)row.append(image);else row.title=item.id;
   row.append(item.count?item.name:labels['未发现'],details);
  }else if(kind==='site'){
   const i=item.index;const image=new Image();image.src=resource(scenes[i]);row.append(image);
   const name=document.createElement('strong');name.textContent=names[i];row.append(name);
   const locked=info.siteUnlocked&&info.siteUnlocked[i]===false;
   if(locked){
    row.disabled=true;row.classList.add('locked');
    const req=info.siteRequirement?.[i]||1;
    const msg=document.createElement('small');
    msg.textContent=(info.level||1)<req?fmt('需要 Lv.{0}',req):labels['还需完成前置章节'];
    row.append(msg);
   }
  }else{
   if(item.icon){const image=new Image();image.src=resource(item.icon);row.append(image)}
   row.append(item.name);
   if(item.preview){const strip=document.createElement('small');strip.className='strip';paintBand(strip,item.preview);row.append(strip)}
   const details=document.createElement('small');
   if(kind==='rod')details.textContent=(item.owned?fmt('耐久 {0}/{1}',item.durability,item.maxDurability):labels['未拥有'])+(item.low?' · '+labels['耐久预警']:'');
   else details.textContent=fmt('余量 {0}',item.uses)+((item.freeRefill||item.price===0)?'':' · '+fmt('价格 {0}',item.price));
   row.append(details);
   if(kind==='rod')row.classList.toggle('selected',info.rod===item.id);
   else if(kind==='bait')row.classList.toggle('selected',info.bait===item.id);
   row.onclick=()=>{send(kind+' '+(item.id));menu.close()};
  }
  if(kind==='site'){
   row.classList.toggle('selected',info.site===item.index);
   if(!row.disabled)row.onclick=()=>{send('site '+(info.sites?.[item.index]??item.index));menu.close()};
  }
  list.append(row);
 });
 menu.showModal();
}
for(const key of ['site','bait','rod','book'])$('#'+key).onclick=()=>showMenu(key);
function clock(){if(config && info.weatherName)$('#sky').textContent=[new Date().toTimeString().slice(0,5),info.weatherName,info.tide].filter(Boolean).join(' · ')}
setInterval(clock,10000);
function pruneSellSelection(){
 if(!info.inventory){sellSelection.clear();return}
 const byId=new Map(info.inventory.map(f=>[f.id,f]));
 for(const id of [...sellSelection]){const f=byId.get(id);if(!f||!f.sellable||f.locked)sellSelection.delete(id)}
}
function selectedSellFish(){return (info.inventory||[]).filter(f=>sellSelection.has(f.id)&&f.sellable&&!f.locked)}
function updateSellSummary(){
 const selected=selectedSellFish();
 const total=selected.reduce((s,f)=>s+(f.price||0),0);
 $('#sellSummary').textContent=`${labels['出售所选']}: ${selected.length} · ${labels['售价']} ${total}`;
 $('#sellOpen').disabled=!selected.length||!canTrade();
 $('#sellDefault').disabled=!canTrade()||!info.inventory;
}
function renderBag(){
 if(!bagDialog.open||!info.inventory)return;
 pruneSellSelection();
 $('#bagSummary').textContent=`${info.bag}/${info.capacity}`+
  (info.bag>info.capacity?` · ${labels['超出容量，仅限制新增']}`:'')+
  (info.readOnly?` · ${info.readOnlyReason}`:'');
 document.querySelectorAll('#bagTools [data-sort]').forEach(btn=>btn.classList.toggle('selected',btn.dataset.sort===bagSort));
 const items=[...info.inventory];
 if(bagSort==='weight')items.sort((a,b)=>b.grams-a.grams||b.caughtAt-a.caughtAt);
 else if(bagSort==='species')items.sort((a,b)=>a.speciesId.localeCompare(b.speciesId)||b.grams-a.grams);
 else items.sort((a,b)=>b.caughtAt-a.caughtAt||b.grams-a.grams);
 const list=$('#bagList');list.replaceChildren();
 const trade=canTrade();
 for(const fish of items){
  const row=document.createElement('div');row.className='bag-item';
  const check=document.createElement('input');check.type='checkbox';check.className='sell-check';
  check.checked=sellSelection.has(fish.id);check.disabled=!(fish.sellable&&!fish.locked&&trade);
  check.onchange=()=>{if(check.checked)sellSelection.add(fish.id);else sellSelection.delete(fish.id);updateSellSummary()};
  row.append(check);
  if(fish.image){const image=new Image();image.src=resource(fish.image);image.alt=fish.name;row.append(image)}
  else{const missing=document.createElement('span');missing.className='unknown';missing.textContent=labels['未安装的鱼种'];row.append(missing)}
  const meta=document.createElement('div');meta.className='bag-meta';
  const name=document.createElement('strong');name.textContent=fish.name;
  const details=document.createElement('small');
  details.textContent=[`${fish.grams} g`,fish.rank,fish.shiny&&labels['闪光'],fish.originName].filter(Boolean).join(' · ');
  const price=document.createElement('small');price.className='bag-price';
  price.textContent=fish.sellable?`${labels['售价']} ${fish.price}`:(fish.origin==='Legacy'?labels['旧档不可出售']:labels['不可出售']);
  meta.append(name,details,price);
  if(!fish.image){const id=document.createElement('small');id.textContent=fish.speciesId;meta.append(id)}
  const lock=document.createElement('button');lock.className='lock';lock.disabled=!!info.readOnly||!trade;
  lock.textContent=labels[fish.locked?'解锁':'锁定'];
  lock.onclick=()=>send(`lock ${fish.id} ${fish.locked?0:1}`);
  row.append(meta,lock);list.append(row);
 }
 updateSellSummary();
}
$('#bag').onclick=()=>{if(!config||!info.inventory)return;bagDialog.showModal();renderBag();};
$('#bagDialog .close').onclick=()=>bagDialog.close();
$('#bagTools').addEventListener('click',event=>{
 const button=event.target.closest('[data-sort]');if(!button)return;
 bagSort=button.dataset.sort;renderBag();
});
$('#sellDefault').onclick=()=>{
 if(!canTrade()||!info.inventory)return;
 sellSelection=new Set(info.inventory.filter(f=>f.sellable&&!f.locked&&!f.record&&!f.shiny).map(f=>f.id));
 renderBag();
};
$('#sellOpen').onclick=()=>{
 const selected=selectedSellFish();if(!selected.length||!canTrade())return;
 const total=selected.reduce((s,f)=>s+(f.price||0),0);
 const protectedCount=(info.inventory||[]).filter(f=>f.locked).length;
 $('#sellText').textContent=fmt('将出售 {0} 条，总价 {1} 渔币；受保护 {2} 条。',selected.length,total,protectedCount);
 sellDialog.showModal();
};
$('#sellDialog .close').onclick=$('#sellDialog .sellCancel').onclick=()=>sellDialog.close();
$('#sellConfirm').onclick=()=>{
 const ids=selectedSellFish().map(f=>f.id);
 sellDialog.close();
 if(ids.length&&canTrade()){sellSelection.clear();send('sell '+ids.join(','));}
};
function renderAuto(d){
 const ended=autoState.running&&!d.running;
 syncAutoMotion(d);
 autoState=d;
 document.body.classList.toggle('auto',d.running);
 $('#session').hidden=!d.running;
 $('#pause').textContent=labels[d.reason?'继续':'暂停'];
 const owned=!!(info.device&&info.device.owned);
 let note;
 if(!owned)note=labels['未获得：完成湖畔第一章后发放。'];
 else if(d.available)note=labels['关闭钓场后继续'];
 else note=(d.reason||labels['无法读取桌宠状态']);
 $('#autoPreview').textContent=(d.roundsMin!=null&&owned)?fmt('预计 {0}–{1} 轮 · 按实际鱼种磨损结算',d.roundsMin,d.roundsMax):'';
 $('#autoNote').textContent=note;
 const begin=$('#begin');begin.disabled=!d.available||!!info.full||!!info.readOnly||!owned;
 const seconds=Math.ceil(d.remaining||0);
 const left=d.remaining===null||d.remaining===undefined?labels['不限时']:`${Math.floor(seconds/60)}:${String(seconds%60).padStart(2,'0')}`;
 $('#timeLeft').textContent=d.running?left:'';
 $('#auto').title=d.running?`${labels['剩余']} ${left}`:labels['自动钓鱼'];
 const tally=`${labels['尝试']} ${d.attempts} · ${labels['渔获']} ${d.caught} · ${labels['稀有及以上']} ${d.rare}`;
 $('#progress').textContent=[d.reason||d.notice,tally].filter(Boolean).join('\\n');
 $('#report').hidden=!d.report;
 $('#report').textContent=labels['自动钓鱼结束']+' · '+tally;
 if(ended||(!d.running&&d.report&&game.state==='Ready'&&!game.held))$('#hint').textContent=$('#report').textContent;
 updateButton();
}
function openTrade(command,text,title){
 pendingTrade=command;
 $('#tradeTitle').textContent=title||labels['确认'];
 $('#tradeText').textContent=text;
 tradeDialog.showModal();$('#tradeConfirm').focus();
}
function closeTrade(){pendingTrade=null;if(tradeDialog.open)tradeDialog.close()}
document.querySelectorAll('#tradeDialog .tradeCancel, #tradeDialog .close').forEach(el=>el.onclick=closeTrade);
tradeDialog.oncancel=e=>{e.preventDefault();closeTrade()};
$('#tradeConfirm').onclick=()=>{const cmd=pendingTrade;closeTrade();if(cmd&&canTrade())send(cmd)};
function shopSection(title){
 const section=document.createElement('section');const h=document.createElement('h3');h.textContent=title;section.append(h);return section;
}
function shopItem(icon,name,detail,lowText,stripEdges){
 const row=document.createElement('div');row.className='shopItem';
 if(icon){const img=new Image();img.src=resource(icon);img.alt=name;row.append(img)}
 const meta=document.createElement('div');meta.className='shopMeta';
 const strong=document.createElement('strong');strong.textContent=name;
 const small=document.createElement('small');small.textContent=detail;
 meta.append(strong,small);
 if(lowText){const low=document.createElement('small');low.className='warn';low.textContent=lowText;meta.append(low)}
 row.append(meta);
 if(stripEdges){const strip=document.createElement('div');strip.className='strip';paintBand(strip,stripEdges);row.append(strip)}
 return row;
}
function renderShop(){
 if(!shopDialog.open||!info.rods)return;
 const trade=canTrade();
 $('#shopWallet').textContent=`${fmt('当前余额 {0} 渔币',info.coins)} · ${labels['等级']} ${info.level} · ${labels['经验']} ${info.intoLevel}/${info.nextLevelExp}`;
 const body=$('#shopBody');body.replaceChildren();
 const rodSection=shopSection(labels['钓竿']);
 for(const r of info.rods){
  const low=(r.owned&&r.low)?labels['钓竿耐久预警']:'';
  const row=shopItem(r.icon,r.name,r.owned?fmt('耐久 {0}/{1}',r.durability,r.maxDurability):`${labels['未拥有']} · ${fmt('价格 {0}',r.price)}`,low,r.preview);
  if(r.owned){
   if(r.durability<r.maxDurability){
    const btn=document.createElement('button');btn.textContent=labels['修理']+(r.repairCost>0?` (${r.repairCost})`:'');
    btn.disabled=!trade||info.coins<r.repairCost;
    btn.onclick=()=>openTrade(`repairrod ${r.id}`,`${labels['确认修理']} · ${r.name} · ${fmt('耐久 {0}/{1}',r.durability,r.maxDurability)} → ${r.maxDurability} · ${fmt('价格 {0}',r.repairCost)}`,labels['确认修理']);
    row.append(btn);
   }else{const done=document.createElement('small');done.textContent=labels['耐久已满'];row.append(done)}
  }else{
   const btn=document.createElement('button');btn.textContent=`${labels['购买']} (${r.price})`;
   btn.disabled=!trade||info.coins<r.price;
   btn.onclick=()=>openTrade(`buyrod ${r.id}`,`${labels['确认购买']} · ${r.name} · ${fmt('价格 {0}',r.price)} · ${labels['耐久']} ${r.maxDurability}`,labels['确认购买']);
   row.append(btn);
  }
  rodSection.append(row);
 }
 body.append(rodSection);
 const baitSection=shopSection(labels['鱼饵']);
 for(const b of info.baits){
  const detail=`${fmt('余量 {0}',b.uses)} · ${fmt('每份 {0} 次',b.maxUses)}`+(b.freeRefill?'':' · '+fmt('价格 {0}',b.price));
  const row=shopItem(b.icon,b.name,detail,'');
  if(b.freeRefill){
   const btn=document.createElement('button');btn.textContent=b.claimable?labels['免费领取']:labels['余量未用尽'];
   btn.disabled=!b.claimable||!trade;
   btn.onclick=()=>openTrade(`claimbait ${b.id}`,`${labels['确认领取']} · ${b.name} · ${fmt('新增 {0} 次',b.maxUses)}`,labels['确认领取']);
   row.append(btn);
  }else{
   const btn=document.createElement('button');btn.textContent=`${labels['购买']} (${b.price})`;
   btn.disabled=!trade||info.coins<b.price;
   btn.onclick=()=>openTrade(`buybait ${b.id}`,`${labels['确认购买']} · ${b.name} · ${fmt('价格 {0}',b.price)} · ${fmt('新增 {0} 次',b.maxUses)} · ${fmt('购买后余量 {0} 次',b.uses+b.maxUses)}`,labels['确认购买']);
   row.append(btn);
  }
  baitSection.append(row);
 }
 body.append(baitSection);
 const deviceSection=shopSection(labels['自动钓鱼装置']);
 if(!info.device||!info.device.owned){
  const note=document.createElement('div');note.className='shopMeta';const small=document.createElement('small');small.textContent=labels['未获得：完成湖畔第一章后发放。'];note.append(small);deviceSection.append(note);
 }else{
  const d=info.device,low=d.low?labels['装置耐久预警']:'';
  const row=shopItem(null,labels['自动钓鱼装置'],fmt('耐久 {0}/{1}',d.durability,d.max),low);
  if(d.durability<d.max){
   const btn=document.createElement('button');btn.textContent=`${labels['修理']} (${d.repairCost})`;
   btn.disabled=!trade||info.coins<d.repairCost;
   btn.onclick=()=>openTrade('repairdevice',`${labels['确认修理']} · ${labels['自动钓鱼装置']} · ${fmt('耐久 {0}/{1}',d.durability,d.max)} → ${d.max} · ${fmt('价格 {0}',d.repairCost)}`,labels['确认修理']);
   row.append(btn);
  }else{const done=document.createElement('small');done.textContent=labels['耐久已满'];row.append(done)}
  deviceSection.append(row);
 }
 body.append(deviceSection);
}
$('#shop').onclick=()=>{if(!config||!info.rods)return;shopDialog.showModal();renderShop();};
$('#shopDialog .close').onclick=()=>shopDialog.close();
function syncAutoMotion(d){
 if(!d.duration){autoMotion=null;return}
 // Only a live transition can land a fish. Reattaching shows the current cast.
 const autoStart=performance.now()-1000*d.elapsed;
 if(autoMotion&&!paused&&d.attempts===autoState.attempts&&d.elapsed>=0){
  autoMotion.start=autoStart;
  if(d.elapsed>=.85)autoMotion.fish=null;
  return;
 }
 const reel=autoMotion&&!paused&&d.attempts===autoState.attempts+1;
 let fish=null;
 if(reel&&d.landed){fish=new Image();fish.src=resource(d.landed)}
 autoMotion={start:autoStart,duration:1000*d.duration,reel:reel?850:0,fish};
}
host.addEventListener('message',({data:packet})=>{
 if(packet.revision<=revision||viewId&&viewId!==packet.viewId)return;
 ({viewId,roundId,revision}=packet);
 const d=packet.payload;
 if(d.type==='actions'){if(typeof setPetActions==='function')setPetActions(d);return}
 if(d.type==='auto'){renderAuto(d);return}
 if(d.type==='visibility'){
  if(d.paused)releasePointer();
  setPaused(d.paused);return;
 }
 if(d.type==='theme'){
  for(const key of ['primary','light','accent','ink','text'])document.documentElement.style.setProperty('--'+key,d[key]);
  return;
 }
 if(d.type==='init'){
  config=d;labels=d.labels;scenes=d.siteImages||scenes;applyUiSettings(d);
  const duration=[...document.querySelectorAll('input[name=length]')].find(el=>el.value===d.duration);
  if(duration)duration.checked=true;
  $('#rare').checked=d.rareNotice;
  document.querySelectorAll('[data-t]').forEach(el=>el.textContent=labels[el.dataset.t]);
  document.querySelectorAll('.close').forEach(el=>el.ariaLabel=labels['关闭']);
  return;
 }
 if(d.type==='settings'){
  applyUiSettings(d);
  const duration=[...document.querySelectorAll('input[name=length]')].find(el=>el.value===d.duration);
  if(duration&&!setup.open)duration.checked=true;
  if(!setup.open)$('#rare').checked=d.rareNotice;
  if(!config.showOperationHints){$('#hint').textContent='';$('#hint').hidden=true;}
  updateChargeDom(performance.now());
  return;
 }
 if(d.type==='info'){
  if(menu.open&&info.version!==d.version)menu.close();
  if(d.siteImages)scenes=d.siteImages;
  if(d.siteNames)config.siteNames=d.siteNames;
  if(d.siteLayouts)config.siteLayouts=d.siteLayouts;
  const change=info.site!==d.site;info=d;
  if(change)loadScene(d.site);
  $('#site strong').textContent=(config.siteNames||config.sites)[d.site];
  for(const kind of ['rod','bait']){
   const current=d[kind+'s'].find(x=>x.id===d[kind]),button=$('#'+kind),image=button.querySelector('img');
   button.querySelector('strong').textContent=current?.name||labels['请选择鱼饵'];
   button.title=labels[kind==='rod'?'钓竿':'鱼饵']+' · '+(current?.name||'')+(current?(kind==='rod'?' · '+fmt('耐久 {0}/{1}',current.durability,current.maxDurability):' · '+fmt('余量 {0}',current.uses)):'');
   image.hidden=!current?.icon;if(current?.icon)image.src=resource(current.icon);
   if(kind==='rod'&&current?.preview){paintBand($('#preview'),current.preview);$('#preview').title=labels['基础容错']}
  }
  const curBait=d.baits.find(b=>b.id===d.bait);$('#baitStock').textContent=curBait?fmt('余量 {0}',curBait.uses):'';
  const activeRod=d.rods.find(r=>r.id===d.rod);
  let noticeText=d.notice||'';
  if(!noticeText&&activeRod&&activeRod.owned&&activeRod.low)noticeText=labels['装备耐久预警']+' · '+labels['钓竿']+' '+fmt('耐久 {0}/{1}',activeRod.durability,activeRod.maxDurability);
  if(!noticeText&&d.device&&d.device.owned&&d.device.low)noticeText=labels['装备耐久预警']+' · '+labels['自动钓鱼装置']+' '+fmt('耐久 {0}/{1}',d.device.durability,d.device.max);
  $('#notice').textContent=noticeText;$('#notice').hidden=!noticeText;
  $('#coins').textContent=d.coins;$('#shop').title=fmt('当前余额 {0} 渔币',d.coins);
  $('#total').textContent=d.unique+'/'+d.total;
  $('#bagCount').textContent=d.bag+'/'+d.capacity;
  clock();updateButton();
  if(bagDialog.open)renderBag();
  if(shopDialog.open)renderShop();
  $('aside').hidden=!(d.unsaved||d.readOnly);
  $('aside').textContent=d.readOnly?d.readOnlyReason:labels['渔获未保存'];return;
 }
 const old=game;game=d;
 updateButton();
 if(d.confirm&&!refusal.open){
  releasePointer();
  $('#refusal p').textContent=labels['当前场地和时段，使用【{0}】咬钩率为 0%。'].replace('{0}',()=>$('#bait strong').textContent);
  refusal.showModal();$('#change').focus();
 }else if(!d.confirm&&refusal.open)refusal.close();
 const {state,held,reason,result,test,tension,hp}=game;
 if(state==='Ready'&&held&&!old.held)start=performance.now();
 if(['NoBite','Waiting'].includes(state)&&old.state==='Ready')cast=performance.now();
 updateChargeDom(performance.now());
 $('#gauge').hidden=state!=='Fighting';$('progress').value=Math.max(0,hp);$('i').style.left=tension+'%';
 if(d.edges)paintBand($('#range'),d.edges);
 let warningText='';
 if(state==='Fighting'&&d.warning)warningText=labels[d.warning==='sprint'?'将冲刺':'将卸力']||'';
 $('#warning').hidden=!warningText;if(warningText)$('#warning strong').textContent=warningText;
 act.textContent=labels[({Ready:'抛竿',NoBite:'收竿',Waiting:'等一等',Bite:'提竿！',Fighting:held?'按住收线':'按住收线'})[state]||'抛竿'];
 let hintText=d.guide||labels[({Ready:'按住蓄力，松开抛竿。',NoBite:'已收竿',Waiting:test?'鱼儿在试探':'浮漂下沉再提竿。',Bite:'咬钩了，快提竿！'})[state]]||'';
 if(state==='Fighting'&&warningText)hintText=warningText+' · '+hintText;
 if(config?.showOperationHints===false)hintText='';
 $('#hint').textContent=hintText;$('#hint').hidden=!hintText;
 if(state==='Ready'&&card.open)card.close();
 if(['Caught','Broken','Escaped','Retrieved'].includes(state)&&!card.open){
  releasePointer();
  const won=state==='Caught'&&result!=null;
  $('#card strong').textContent=labels[won?'钓鱼成功':state==='Caught'?'渔获未保存':state==='Retrieved'?'已收竿':'鱼儿跑了'];
  $('#card img').hidden=!won;
  if(won)$('#card img').src=resource(result.image);
  $('h2').textContent=won?result.name:'';
  $('#card p').textContent=won?[result.grams+' g',result.rank,result.shiny&&labels['闪光'],result.record&&labels['新纪录'],`${labels['售价']} ${result.price}`,`${labels['经验']} +${result.xp}`].filter(Boolean).join(' · '):reason;
  card.showModal();$('#ok').focus();
 }
});
