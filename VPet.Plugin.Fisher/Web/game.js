'use strict';
const $=q=>document.querySelector(q),host=window.chrome.webview;
let viewId,roundId,revision=0;
const send=v=>host.postMessage(v==='ready'?v:`${viewId} ${roundId} ${v}`);
const act=$('#act'), card=$('#card'), menu=$('#menu');
const refusal=$('#refusal');
const setup=$('#setup'),bagDialog=$('#bagDialog');
let autoState={running:false},bagSort='time';
$('#auto').onclick=()=>{
 $('#water').textContent=[config.sites[info.site],$('#bait strong').textContent].join(' · ');
 setup.showModal();
};
$('#setup .close').onclick=()=>setup.close();
$('#begin').onclick=()=>{
 send(`auto ${$('input[name=length]:checked').value} ${Number($('#rare').checked)}`);
 setup.close();
};
$('#pause').onclick=()=>send(autoState.reason?'resume':'pause');
$('#stop').onclick=()=>send('stop');
function renderBag(){
 if(!bagDialog.open||!info.inventory)return;
 $('#bagSummary').textContent=`${info.bag}/${info.capacity}`+
  (info.bag>info.capacity?` · ${labels['超出容量，仅限制新增']}`:'')+
  (info.readOnly?` · ${info.readOnlyReason}`:'');
 document.querySelectorAll('#bagTools [data-sort]').forEach(btn=>btn.classList.toggle('selected',btn.dataset.sort===bagSort));
 const items=[...info.inventory];
 if(bagSort==='weight')items.sort((a,b)=>b.grams-a.grams||b.caughtAt-a.caughtAt);
 else if(bagSort==='species')items.sort((a,b)=>a.speciesId.localeCompare(b.speciesId)||b.grams-a.grams);
 else items.sort((a,b)=>b.caughtAt-a.caughtAt||b.grams-a.grams);
 const list=$('#bagList');list.replaceChildren();
 for(const fish of items){
  const row=document.createElement('div');row.className='bag-item';
  if(fish.image){const image=new Image();image.src=resource(fish.image);image.alt=fish.name;row.append(image)}
  else{const missing=document.createElement('span');missing.className='unknown';missing.textContent=labels['未安装的鱼种'];row.append(missing)}
  const meta=document.createElement('div');meta.className='bag-meta';
  const name=document.createElement('strong');name.textContent=fish.name;
  const details=document.createElement('small');
  details.textContent=[`${fish.grams} g`,fish.rank,fish.shiny&&labels['闪光'],fish.originName].filter(Boolean).join(' · ');
  meta.append(name,details);
  if(!fish.image){const id=document.createElement('small');id.textContent=fish.speciesId;meta.append(id)}
  const lock=document.createElement('button');lock.className='lock';lock.disabled=!!info.readOnly;
  lock.textContent=labels[fish.locked?'解锁':'锁定'];
  lock.onclick=()=>send(`lock ${fish.id} ${fish.locked?0:1}`);
  row.append(meta,lock);list.append(row);
 }
}
$('#bag').onclick=()=>{if(!config||!info.inventory)return;bagDialog.showModal();renderBag();};
$('#bagDialog .close').onclick=()=>bagDialog.close();
$('#bagTools').addEventListener('click',event=>{
 const button=event.target.closest('[data-sort]');if(!button)return;
 bagSort=button.dataset.sort;renderBag();
});
function renderAuto(d){
 const ended=autoState.running&&!d.running;
 syncAutoMotion(d);
 autoState=d;
 document.body.classList.toggle('auto',d.running);
 $('#session').hidden=!d.running;
 $('#pause').textContent=labels[d.reason?'继续':'暂停'];
 $('#autoNote').textContent=labels[d.available?'关闭钓场后继续':'无法读取桌宠状态'];
 const begin=$('#begin');begin.disabled=!d.available||info.full||info.readOnly;
 const seconds=Math.ceil(d.remaining||0);
 const left=d.remaining===null?labels['不限时']:`${Math.floor(seconds/60)}:${String(seconds%60).padStart(2,'0')}`;
 $('#timeLeft').textContent=d.running?left:'';
 $('#auto').title=d.running?`${labels['剩余']} ${left}`:labels['自动钓鱼'];
 const tally=`${labels['尝试']} ${d.attempts} · ${labels['渔获']} ${d.caught} · ${labels['稀有及以上']} ${d.rare}`;
 $('#progress').textContent=[d.reason||d.notice,tally].filter(Boolean).join('\n');
 $('#report').hidden=!d.report;
 $('#report').textContent=labels['自动钓鱼结束']+' · '+tally;
 if(ended||(!d.running&&d.report&&game.state==='Ready'&&!game.held))$('#hint').textContent=$('#report').textContent;
 updateButton();
}
const resource=id=>id.startsWith('assets/')?'https://assets.fisher.example/'+id:id;
function paintBand(element,edges){
 ['--a','--b','--c','--d'].forEach((key,i)=>element.style.setProperty(key,edges[i]+'%'));
}
const scenes=['Lake.png','Creek.png','CoastPainted.png'];
let game={state:'Ready'}, info={}, config, labels, photo, start=0, cast=-1000, ptr=null, loading=false;
function loadScene(site){
 const image=new Image();
 loading=true;act.disabled=true;
 image.onload=()=>{if(info.site!==site)return;photo=image;loading=false;updateButton();};
 image.onerror=()=>send('error');image.src=scenes[site];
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
function updateButton(){
 const busy=game.state!=='Ready'||game.held||game.confirm;
 for(const id of ['site','bait','rod'])$('#'+id).disabled=busy||autoState.running;
 $('#auto').disabled=busy||autoState.running||info.full||info.readOnly;
 $('#book').disabled=busy;
 act.disabled=loading||autoState.running||info.full||info.readOnly||(['Invalid','Empty'].includes(info.fit)&&game.state==='Ready');
}
function showMenu(kind){
 if(!config||game.state!=='Ready'||game.held)return;
 menu.className=kind;
 $('#menu strong').textContent=kind==='book'?`${config.sites[info.site]}  ·  ${labels['已收集']} ${info.unique}/${info.total}`:labels[{site:'钓场',rod:'钓竿',bait:'鱼饵'}[kind]];
 const list=$('.items');list.replaceChildren();
 const data=kind==='book'?[...info.cards,...info.missing]:info[kind+'s'];
 data.forEach((item,index)=>{
  const row=document.createElement(kind==='book'?'div':'button');
  if(kind==='book'){
   const image=new Image();if(item.image)image.src=resource(item.image);
   if(!item.count)image.className='unknown';
   const details=document.createElement('small');
   details.textContent=item.count?`×${item.count}  ·  ${item.best} g`:item.rank;
   if(item.image)row.append(image);else row.title=item.id;
   row.append(item.count?item.name:labels['未发现'],details);
  }else{
   if(kind==='site'){const image=new Image();image.src=scenes[index];row.append(image)}
   if(item.icon){const image=new Image();image.src=resource(item.icon);row.append(image)}
   row.append(kind==='site'?config.sites[index]:item.name);
   if(item.preview){const strip=document.createElement('small');strip.className='strip';paintBand(strip,item.preview);row.append(strip)}
   row.classList.toggle('selected',info[kind]===(kind==='site'?index:item.id));
   row.onclick=()=>{send(kind+' '+(item.id||item));menu.close()};
  }
  list.append(row);
 });
 menu.showModal();
}
for(const key of ['site','bait','rod','book'])$('#'+key).onclick=()=>showMenu(key);
function clock(){if(config && info.weatherName)$('#sky').textContent=[new Date().toTimeString().slice(0,5),info.weatherName,info.tide].filter(Boolean).join(' · ')}
setInterval(clock,10000);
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
  config=d;labels=d.labels;
  const duration=[...document.querySelectorAll('input[name=length]')].find(el=>el.value===d.duration);
  if(duration)duration.checked=true;
  $('#rare').checked=d.rareNotice;
  document.querySelectorAll('[data-t]').forEach(el=>el.textContent=labels[el.dataset.t]);
  document.querySelectorAll('.close').forEach(el=>el.ariaLabel=labels['关闭']);
  return;
 }
 if(d.type==='info'){
  if(menu.open&&info.version!==d.version)menu.close();
  const change=info.site!==d.site;info=d;
  if(change)loadScene(d.site);
  $('#site strong').textContent=config.sites[d.site];
  for(const kind of ['rod','bait']){
   const current=d[kind+'s'].find(x=>x.id===d[kind]),button=$('#'+kind),image=button.querySelector('img');
   button.querySelector('strong').textContent=current?.name||labels['请选择鱼饵'];
   button.title=labels[kind==='rod'?'钓竿':'鱼饵']+' · '+button.querySelector('strong').textContent;
   image.hidden=!current?.icon;if(current?.icon)image.src=resource(current.icon);
   if(current?.preview){paintBand($('#preview'),current.preview);$('#preview').title=labels['基础容错']}
  }
  $('#notice').textContent=d.notice;$('#notice').hidden=!d.notice;
  $('#total').textContent=d.unique+'/'+d.total;
  $('#bagCount').textContent=d.bag+'/'+d.capacity;
  clock();updateButton();
  if(bagDialog.open)renderBag();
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
 $('#gauge').hidden=state!=='Fighting';$('progress').value=Math.max(0,hp);$('i').style.left=tension+'%';
 if(d.edges)paintBand($('#range'),d.edges);
 act.textContent=labels[({Ready:'抛竿',NoBite:'收竿',Waiting:'等一等',Bite:'提竿！',Fighting:held?'收线中':'按住收线'})[state]||'抛竿'];
 $('#hint').textContent=d.guide||labels[({Ready:'按住蓄力，松开抛竿。',NoBite:'收竿',Waiting:test?'鱼儿在试探':'浮漂下沉再提竿。',Bite:'咬钩了，快提竿！'})[state]||'收起'];
 if(state==='Ready'&&card.open)card.close();
 if(['Caught','Broken','Escaped','Retrieved'].includes(state)&&!card.open){
  releasePointer();
  const won=state==='Caught'&&result!=null;
  $('#card strong').textContent=labels[won?'钓鱼成功':state==='Caught'?'渔获未保存':state==='Retrieved'?'已收竿':'鱼儿跑了'];
  $('#card img').hidden=!won;
  if(won)$('#card img').src=resource(result.image);
  $('h2').textContent=won?result.name:'';
  $('#card p').textContent=won?[result.grams+' g',result.rank,result.shiny&&labels['闪光'],result.record&&labels['新纪录']].filter(Boolean).join(' · '):reason;
  card.showModal();$('#ok').focus();
 }
});
