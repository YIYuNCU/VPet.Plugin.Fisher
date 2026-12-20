'use strict';
const $=q=>document.querySelector(q),host=window.chrome.webview;
let viewId,roundId,revision=0;
const send=v=>host.postMessage(v==='ready'?v:`${viewId} ${roundId} ${v}`);
const act=$('#act'), card=$('#card'), menu=$('#menu');
const refusal=$('#refusal');
const setup=$('#setup'),bagDialog=$('#bagDialog'),sellDialog=$('#sellDialog'),shopDialog=$('#shopDialog'),tradeDialog=$('#tradeDialog');
const diaryDialog=$('#diaryDialog'),storyDialog=$('#storyDialog'),modeDialog=$('#modeDialog');
let autoState={running:false},bagSort='time',sellSelection=new Set(),pendingTrade=null;
let storyEvent=null,storyIndex=0,storyHandledId=null,storyStageKey='',fightStartAt=0,catchSfxTimer=null;
const sfxSurface=new Audio('Audio/fish_surface.mp3');
const sfxCaught=new Audio('Audio/fish_caught.mp3');
sfxSurface.preload='auto';sfxCaught.preload='auto';
function playClip(clip){
 if(!clip||config?.soundEnabled===false)return;
 const vol=Math.max(0,Math.min(1,(typeof config?.soundVolume==='number'?config.soundVolume:70)/100));
 if(vol<=0)return;
 try{clip.pause();clip.currentTime=0;clip.volume=vol;const p=clip.play();if(p&&typeof p.catch==='function')p.catch(()=>{})}catch{}
}
function playCatchAudio(){
 if(catchSfxTimer){clearTimeout(catchSfxTimer);catchSfxTimer=null}
 playClip(sfxSurface);
 catchSfxTimer=setTimeout(()=>{catchSfxTimer=null;playClip(sfxCaught)},220);
}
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
 config.soundEnabled=d.soundEnabled!==false;
 config.soundVolume=typeof d.soundVolume==='number'?d.soundVolume:70;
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
 if(e.button!==0||ptr!==null||card.open||menu.open||refusal.open||storyDialog.open||diaryDialog.open||modeDialog.open||loading)return;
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
 for(const id of ['site','bait','rod','mode'])if($('#'+id))$('#'+id).disabled=busy||autoState.running;
 const modeAllowsAuto=info.mode?info.mode.allowsAuto!==false:true;
 if($('#auto'))$('#auto').disabled=busy||autoState.running||info.full||info.readOnly||!modeAllowsAuto;
 if($('#book'))$('#book').disabled=busy||autoState.running;
 if($('#shop'))$('#shop').disabled=busy||(autoState.running&&!autoState.reason)||!!info.readOnly;
 if(!act)return;
 const rods=info.rods||[],baits=info.baits||[];
 const rod=rods.find(r=>r.id===info.rod),bait=baits.find(b=>b.id===info.bait);
 const resourceBlocked=!info.siteUnlocked?.[info.site]||(rod&&(!rod.owned||rod.durability<=0))||(bait&&bait.uses<=0);
 act.disabled=loading||autoState.running||!!info.readOnly||!!info.full||resourceBlocked||(['Invalid','Empty'].includes(info.fit)&&game.state==='Ready');
}
function showMenu(kind){
 if(!config||game.state!=='Ready'||game.held||autoState.running||storyDialog.open||diaryDialog.open)return;
 menu.className=kind;
 const names=config.siteNames||config.sites||[];
 const header=(info.bookHeader!=null&&info.bookHeader!=='')?info.bookHeader:`${names[info.site]} · ${labels['图鉴']} ${info.unique}/${info.total}`;
 $('#menu strong').textContent=kind==='book'?header:labels[{site:'钓场',rod:'钓竿',bait:'鱼饵'}[kind]];
 const list=$('.items');list.replaceChildren();
 const cards=info.cards||[];
 const data=kind==='book'?[...cards,...(info.missing||[])]:(kind==='site'?names.map((name,index)=>({name,index})):info[kind+'s']||[]);
 data.forEach((item,index)=>{
  const row=document.createElement(kind==='book'||kind==='site'?'button':'button');
  if(kind==='book'){
   const isCard=index<cards.length;
   const stage=isCard?(item.stage!=null?item.stage:(item.count?2:(item.encountered?1:0))):0;
   const image=new Image();if(item.image)image.src=resource(item.image);
   if(isCard){
    const addSmall=(cls,text)=>{if(!text)return;const small=document.createElement('small');small.className=cls;small.textContent=text;row.append(small)};
    if(stage>=2){
     if(!item.count)image.className='unknown';
     if(item.image)row.append(image);else row.title=item.id;
     const name=document.createElement('strong');name.className='cardName';name.textContent=item.name;
     if(item.native){const badge=document.createElement('span');badge.className='badge soft';badge.textContent=labels['首卷原生'];name.append(badge)}
     row.append(name);
     const stats=document.createElement('small');stats.className='cardStats';
     const parts=[item.count?`×${item.count} · ${item.best} g`:(item.rank||'')];
     if(item.recordAt)parts.push(`${labels['重量纪录']} ${item.recordAt}`);
     stats.textContent=parts.filter(Boolean).join(' · ');
     row.append(stats);
     addSmall('cardNote',item.note||'');
     addSmall('cardHint',item.hint?`${labels['钓法提示']} ${item.hint}`:'');
    }else if(stage===1){
     if(item.image){image.className='encountered';row.append(image)}else row.title=item.id;
     row.classList.add('stage-1');
     const name=document.createElement('strong');name.className='cardName';name.textContent=labels['未发现'];
     const badge=document.createElement('span');badge.className='badge';badge.textContent=labels['已遭遇'];name.append(badge);
     row.append(name);
     addSmall('cardClue',item.clue||'');
     addSmall('cardHint',item.hint?`${labels['钓法提示']} ${item.hint}`:'');
     addSmall('cardStars','★'.repeat(Math.max(1,Number(item.star)||1)));
    }else{
     if(item.image){image.className='unknown';row.append(image)}else row.title=item.id;
     row.classList.add('stage-0');
     const name=document.createElement('strong');name.className='cardName';name.textContent=labels['未发现'];
     row.append(name);
     addSmall('cardClue',item.clue||'');
    }
   }else{
    // Missing/legacy entries keep the previous fallback rendering.
    if(!item.count)image.className='unknown';
    const details=document.createElement('small');
    details.textContent=item.count?`×${item.count} · ${item.best} g`:(item.rank||'');
    if(item.image)row.append(image);else row.title=item.id;
    row.append(item.count?item.name:labels['未发现'],details);
   }
  }else if(kind==='site'){
   const i=item.index;const image=new Image();image.src=resource(scenes[i]);row.append(image);
   const name=document.createElement('strong');name.textContent=names[i];row.append(name);
   const locked=info.siteUnlocked&&info.siteUnlocked[i]===false;
   if(locked){
    row.disabled=true;row.classList.add('locked');
    const req=info.siteRequirement?.[i]||1;
    const msg=document.createElement('small');
    const reason=info.siteLockReasons&&info.siteLockReasons[i];
    msg.textContent=(typeof reason==='string'&&reason)?reason:((info.level||1)<req?fmt('需要 Lv.{0}',req):labels['还需完成前置章节']);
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
 const guide=$('#bagGuide');
 if(guide){const text=info.sellGuide||'';guide.textContent=text;guide.hidden=!text;}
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
 const modeAllowsAuto=d.allowsAuto!==false&&(info.mode?info.mode.allowsAuto!==false:true);
 let note;
 if(!modeAllowsAuto)note=labels['当前钓鱼模式不支持自动钓鱼'];
 else if(!owned)note=labels['未获得：完成湖畔第一章后发放。'];
 else if(d.available)note=labels['关闭钓场后继续'];
 else note=(d.reason||labels['无法读取桌宠状态']);
 $('#autoPreview').textContent=(d.roundsMin!=null&&owned&&modeAllowsAuto)?fmt('预计 {0}–{1} 轮 · 按实际鱼种磨损结算',d.roundsMin,d.roundsMax):'';
 $('#autoNote').textContent=note;
 const begin=$('#begin');begin.disabled=!d.available||!!info.full||!!info.readOnly||!owned||!modeAllowsAuto;
 const seconds=Math.ceil(d.remaining||0);
 const left=d.remaining===null||d.remaining===undefined?labels['不限时']:`${Math.floor(seconds/60)}:${String(seconds%60).padStart(2,'0')}`;
 $('#timeLeft').textContent=d.running?left:'';
 $('#auto').title=!modeAllowsAuto?labels['当前钓鱼模式不支持自动钓鱼']:(d.running?`${labels['剩余']} ${left}`:labels['自动钓鱼']);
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
const MODE_PRESETS=[
 {id:'Story',nameKey:'剧情模式',wait:'5–13s',unhook:0,nibbles:'1',auto:true,bonus:''},
 {id:'Easy',nameKey:'简单模式',wait:'6–18s',unhook:8,nibbles:'5',auto:true,bonus:''},
 {id:'Hard',nameKey:'困难模式',wait:'10–30s',unhook:16,nibbles:'10',auto:false,bonus:'×1.10 / ×1.15'},
 {id:'Nightmare',nameKey:'噩梦模式',wait:'15–45s',unhook:26,nibbles:null,auto:false,bonus:'×1.25 / ×1.30'},
 {id:'Custom',nameKey:'自定义模式',wait:null,unhook:null,nibbles:null,auto:false,bonus:''}
];
function renderModeDialog(){
 const list=$('#modeList');if(!list||!labels)return;
 const cur=info.mode||{id:'Story',customWaitMin:8,customWaitMax:20,customUnhookBase:8};
 list.replaceChildren();
 for(const p of MODE_PRESETS){
  const btn=document.createElement('button');
  btn.className='modeOption'+(cur.id===p.id?' selected':'');
  const head=el('div','modeOptionHead');
  head.append(el('strong','',labels[p.nameKey]||p.nameKey));
  const waitText=p.wait||`${cur.customWaitMin??8}–${cur.customWaitMax??20}s`;
  head.append(el('span','badge soft',waitText));
  const unhookVal=p.unhook!=null?p.unhook:(cur.customUnhookBase??8);
  const nibText=p.nibbles!=null?p.nibbles:labels['不限'];
  const autoText=labels[p.auto?'允许自动钓鱼':'禁止自动钓鱼'];
  let desc=`${labels['脱钩基础值']} ${unhookVal} · ${labels['试探上限']} ${nibText} · ${autoText}`;
  if(p.bonus)desc+=` · ${labels['渔币']}/${labels['经验']} ${p.bonus}`;
  btn.append(head,el('small','',desc));
  btn.onclick=()=>{
   if(p.id==='Custom'){
    $('#customModeBox').hidden=false;
    $('#customMinInput').value=cur.customWaitMin??8;
    $('#customMaxInput').value=cur.customWaitMax??20;
    $('#customUnhookInput').value=String(cur.customUnhookBase??8);
    list.querySelectorAll('.modeOption').forEach(b=>b.classList.remove('selected'));
    btn.classList.add('selected');
   }else{
    send('mode '+p.id);
    modeDialog.close();
   }
  };
  list.append(btn);
 }
 const isCustom=cur.id==='Custom';
 $('#customModeBox').hidden=!isCustom;
 if(isCustom){
  $('#customMinInput').value=cur.customWaitMin??8;
  $('#customMaxInput').value=cur.customWaitMax??20;
  $('#customUnhookInput').value=String(cur.customUnhookBase??8);
 }
}
$('#mode').onclick=()=>{
 if(!config||game.state!=='Ready'||game.held||autoState.running||storyDialog.open||diaryDialog.open)return;
 renderModeDialog();
 modeDialog.showModal();
};
$('#modeDialog .close').onclick=()=>modeDialog.close();
$('#customApply').onclick=()=>{
 let mn=Math.max(2,Math.min(120,parseInt($('#customMinInput').value,10)||8));
 let mx=Math.max(2,Math.min(120,parseInt($('#customMaxInput').value,10)||20));
 if(mn>mx){const t=mn;mn=mx;mx=t;}
 const ub=Math.max(0,Math.min(40,parseInt($('#customUnhookInput').value,10)||0));
 send(`custom ${mn} ${mx} ${ub}`);
 modeDialog.close();
};
$('#shop').onclick=()=>{if(!config||!info.rods)return;shopDialog.showModal();renderShop();};
$('#shopDialog .close').onclick=()=>shopDialog.close();
function el(tag,cls,text){
 const node=document.createElement(tag);
 if(cls)node.className=cls;
 if(text!=null)node.textContent=text;
 return node;
}
const collectibleKindLabel=kind=>({keepsake:labels['信物'],postcard:labels['明信片'],title:labels['称号']}[kind]);
function renderDiary(){
 const body=$('#diaryBody');if(!body)return;
 body.replaceChildren();
 const story=info.story;
 if(!story){body.append(el('p','empty',labels['暂无记录']));return}
 const chapters=Array.isArray(story.chapters)?story.chapters:[];
 const total=story.chaptersTotal??chapters.length;
 const head=el('div','diaryHead');
 head.append(el('strong','volumeTitle',story.volumeTitle||labels['远游渔记']));
 head.append(el('span','chapterProgress',`${labels['章节进度']} ${story.chaptersDone??0}/${total}`));
 body.append(head);
 const chapterSection=el('section','diarySection chapters');
 chapterSection.append(el('h3','',labels['当前章节']));
 if(!chapters.length)chapterSection.append(el('p','empty',labels['暂无记录']));
 for(const ch of chapters){
  const locked=!ch.unlocked;
  const card=el('article','diaryChapter'+(ch.completed?' completed':ch.active?' active':' locked'));
  const chHead=el('div','chapterHead');
  chHead.append(el('strong','chapterTitle',locked?labels['未解锁']:(ch.title||'')));
  chHead.append(el('span','badge'+(ch.completed?'':' soft'),locked?labels['未解锁']:(ch.completed?labels['已完成']:ch.active?labels['当前章节']:labels['未完成'])));
  card.append(chHead);
  if(locked){chapterSection.append(card);continue}
  if(ch.siteName)card.append(el('small','chapterSite',ch.siteName));
  if(ch.npc)card.append(el('div','diaryNpc',ch.npc));
  if(ch.clue)card.append(el('p','diaryClue',`${labels['传闻']} · ${ch.clue}`));
  if(ch.review)card.append(el('p','diaryReview',`${labels['回顾']} · ${ch.review}`));
  const objectives=Array.isArray(ch.objectives)?ch.objectives:[];
  if(objectives.length){
   const box=el('div','objectiveBox');
   box.append(el('h4','',labels['章节目标']));
   const ul=el('ul','objectives');
   for(const o of objectives){
    const li=el('li','objective'+(o.done?' done':''));
    li.append(el('span','objMark',o.done?'✓':'○'));
    li.append(el('span','objText',o.text||o.id||''));
    if(o.manualOnly){const mark=el('span','manualOnly','✎');mark.setAttribute('aria-hidden','true');li.append(mark)}
    li.append(el('span','objProgress',`${o.progress??0}/${o.target??0}`));
    li.append(el('span','objState',o.done?labels['已完成']:labels['未完成']));
    ul.append(li);
   }
   box.append(ul);card.append(box);
  }
  const rewards=Array.isArray(ch.rewards)?ch.rewards:[];
  if(rewards.length){
   const box=el('div','rewardBox');
   box.append(el('h4','',labels['获得奖励']));
   const ul=el('ul','rewards');
   for(const r of rewards)ul.append(el('li','',String(r)));
   box.append(ul);card.append(box);
  }
  chapterSection.append(card);
 }
 body.append(chapterSection);
 const ep=story.epilogue;
 const epSection=el('section','diarySection epilogue');
 const epVisible=!!(ep&&(ep.unlocked||ep.completed));
 const epHead=el('div','chapterHead');
 epHead.append(el('h3','',epVisible&&ep.title?ep.title:labels['未解锁']));
 if(ep)epHead.append(el('span','badge'+(ep.completed?'':' soft'),ep.completed?labels['已完成']:ep.unlocked?labels['未完成']:labels['未解锁']));
 epSection.append(epHead);
 if(!epVisible)epSection.append(el('p','empty',labels['暂无记录']));
 else{
  if(ep.clue)epSection.append(el('p','diaryClue',`${labels['传闻']} · ${ep.clue}`));
  if(ep.review)epSection.append(el('p','diaryReview',`${labels['回顾']} · ${ep.review}`));
  if(Array.isArray(ep.lines))for(const line of ep.lines)epSection.append(el('p','epilogueLine',line));
 }
 body.append(epSection);
 const collectibles=Array.isArray(story.collectibles)?story.collectibles:[];
 const colSection=el('section','diarySection collectibles');
 colSection.append(el('h3','',labels['旅途收集']));
 if(!collectibles.length)colSection.append(el('p','empty',labels['暂无记录']));
 else{
  const grid=el('div','collectibleGrid');
  for(const c of collectibles){
   const card=el('div','collectible'+(c.owned?' owned':' unowned'));
   const top=el('div','collectibleHead');
   if(c.owned){
    top.append(el('strong','',c.name||''));
    const kind=collectibleKindLabel(c.kind);
    if(kind)top.append(el('span','badge soft',kind));
    card.append(top);
    if(c.description)card.append(el('small','collectibleDesc',c.description));
    card.append(el('span','badge ownedBadge',labels['已获得']));
   }else{
    top.append(el('strong','',labels['未获得']));
    card.append(top);
    card.append(el('span','badge soft',labels['未获得']));
   }
   grid.append(card);
  }
  colSection.append(grid);
 }
 body.append(colSection);
}
function updateDiaryBadge(){
 const badge=$('#diaryBadge');if(!badge)return;
 const s=info&&info.story;
 if(!s){badge.textContent='';return}
 const total=s.chaptersTotal??(Array.isArray(s.chapters)?s.chapters.length:0);
 badge.textContent=`${s.chaptersDone??0}/${total}`;
}
$('#diary').onclick=()=>{if(!config)return;renderDiary();diaryDialog.showModal();};
$('#diaryDialog .close').onclick=()=>diaryDialog.close();
function storyAnimKind(ev){
 const text=String((ev&&(ev.anim||ev.id))||'').toLowerCase();
 for(const key of ['prologue','epilogue','keepsake','postcard','title','ch1','ch2','ch3'])if(text.includes(key))return key;
 return 'default';
}
function ensureStoryCard(){
 const stage=$('#storyStage');
 if(stage.querySelector('.storyFrame')||stage.querySelector('.storyCard'))return;
 const ev=storyEvent||{};
 const card=el('div','storyCard');
 const seal=el('span','storySeal','✦');seal.setAttribute('aria-hidden','true');
 card.append(seal);
 const name=ev.npc||ev.title||labels['远游渔记'];
 card.append(el('strong','',name));
 if(ev.npc&&ev.title&&ev.title!==ev.npc)card.append(el('small','',ev.title));
 stage.append(card);
}
function renderStoryStage(ev){
 const stage=$('#storyStage');
 const kind=storyAnimKind(ev);
 stage.className='storyStage anim-'+kind;
 stage.dataset.anim=ev.anim||kind;
 const frames=Array.isArray(ev.frames)?ev.frames:[];
 const key=JSON.stringify([ev.anim||'',ev.npc||'',ev.title||'',frames]);
 if(key===storyStageKey)return;
 storyStageKey=key;
 stage.replaceChildren();
 if(frames.length){
  frames.forEach((frame,index)=>{
   const img=new Image();
   img.className='storyFrame';
   img.alt='';
   img.style.animationDelay=(index*.4)+'s';
   img.onerror=()=>{img.remove();if(!stage.querySelector('.storyFrame'))ensureStoryCard()};
   img.src=resource(String(frame));
   stage.append(img);
  });
 }else ensureStoryCard();
}
function renderStory(keepIndex){
 const ev=storyEvent;if(!ev)return;
 const lines=Array.isArray(ev.lines)?ev.lines:[];
 if(!keepIndex)storyIndex=0;
 if(storyIndex>=lines.length)storyIndex=Math.max(0,lines.length-1);
 $('#storyTitle').textContent=ev.title||ev.npc||labels['远游渔记'];
 renderStoryStage(ev);
 const box=$('#storyLines');box.replaceChildren();
 if(lines.length)box.append(el('p','storyLine current',String(lines[storyIndex])));
 box.scrollTop=0;
 const rewards=Array.isArray(ev.rewards)?ev.rewards:[];
 $('#storyRewards').hidden=!rewards.length;
 const list=$('#storyRewardList');list.replaceChildren();
 for(const r of rewards)list.append(el('li','',String(r)));
 $('#storyNext').disabled=false;
}
function finishStory(skipped){
 const id=storyEvent?storyEvent.id:null;
 if(storyDialog.open)storyDialog.close();
 storyEvent=null;storyStageKey='';
 if(id!=null){
  storyHandledId=id;
  send(`storyseen ${id} ${skipped?1:0}`);
 }
}
function applyStory(event){
 if(!event){
  storyEvent=null;storyHandledId=null;storyStageKey='';
  if(storyDialog.open)storyDialog.close();
  return;
 }
 if(event.id===storyHandledId){
  if(storyDialog.open&&storyEvent&&storyEvent.id===event.id){storyEvent=event;renderStory(true)}
  return;
 }
 if(storyEvent&&storyEvent.id===event.id){
  storyEvent=event;
  if(storyDialog.open){renderStory(true);return}
 }
 storyEvent=event;storyIndex=0;storyHandledId=null;
 const open=storyDialog.open;
 if(ptr!==null)cancel();
 renderStory(false);
 if(!open)storyDialog.showModal();
}
$('#storyNext').onclick=()=>{
 if(!storyEvent)return;
 const lines=Array.isArray(storyEvent.lines)?storyEvent.lines:[];
 if(storyIndex<lines.length-1){storyIndex++;renderStory(true)}
 else finishStory(false);
};
$('#storySkipBtn').onclick=()=>finishStory(true);
$('#storySkip').onclick=()=>finishStory(true);
storyDialog.addEventListener('cancel',e=>{e.preventDefault();finishStory(true)});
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
  if(d.mode){
   $('#modeName').textContent=d.mode.shortName||d.mode.name||'';
   $('#modeMeta').textContent=`${d.mode.waitMin}–${d.mode.waitMax}s`;
   $('#mode').title=`${labels['钓鱼模式']} · ${d.mode.name} · ${d.mode.waitMin}–${d.mode.waitMax}s`;
   if(modeDialog.open)renderModeDialog();
  }
  $('#total').textContent=d.unique+'/'+d.total;
  $('#bagCount').textContent=d.bag+'/'+d.capacity;
  updateDiaryBadge();applyStory(d.storyEvent);
  clock();updateButton();
  if(bagDialog.open)renderBag();
  if(shopDialog.open)renderShop();
  if(diaryDialog.open)renderDiary();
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
 if(state==='Fighting'&&old.state!=='Fighting')fightStartAt=performance.now();
 if(state==='Caught'&&old.state!=='Caught'&&result!=null)playCatchAudio();
 updateChargeDom(performance.now());
 $('#gauge').hidden=state!=='Fighting';$('progress').value=Math.max(0,hp);$('i').style.left=tension+'%';
 if(d.edges)paintBand($('#range'),d.edges);
 const unhookRow=$('#unhookRow');
 if(unhookRow){
  const showUnhook=state==='Fighting'&&!!d.unhookEnabled;
  unhookRow.hidden=!showUnhook;
  if(showUnhook){
   const uVal=Math.max(0,Math.min(100,Number(d.unhook)||0));
   $('#unhookFill').style.width=uVal.toFixed(1)+'%';
   unhookRow.classList.toggle('danger',uVal>=70);
  }
 }
 let warningText='';
 if(state==='Fighting'&&d.warning)warningText=labels[d.warning==='sprint'?'将冲刺':'将卸力']||'';
 $('#warning').hidden=!warningText;if(warningText)$('#warning strong').textContent=warningText;
 act.textContent=labels[({Ready:'抛竿',NoBite:'收竿',Waiting:'等一等',Bite:'提竿！',Fighting:held?'按住收线':'按住收线'})[state]||'抛竿'];
 let hintText=d.guide||labels[({Ready:'按住蓄力，松开抛竿。',NoBite:'已收竿',Waiting:test?'鱼儿在试探':'浮漂下沉再提竿。',Bite:'咬钩了，快提竿！'})[state]]||'';
 if(state==='Fighting'&&(d.hookQuality==='Perfect'||d.hookQuality==='Shallow')&&performance.now()-fightStartAt<1600){
  const hq=labels[d.hookQuality==='Perfect'?'精准刺鱼':'浅钩'];
  if(hq)hintText=hq+' · '+hintText;
 }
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
