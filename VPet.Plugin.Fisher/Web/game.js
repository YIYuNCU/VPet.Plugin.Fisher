'use strict';
const $=q=>document.querySelector(q),host=window.chrome.webview,send=v=>host.postMessage(v);
const act=$('#act'), card=$('#card'), menu=$('#menu');
const scenes=['Lake.png','Creek.png','CoastPainted.png'];
let game={state:'Ready'}, info={}, config, labels, photo, start=0, cast=-1000, ptr=null, loading=false;
function loadScene(site){
 const image=new Image();
 loading=true;act.disabled=true;
 image.onload=()=>{if(info.site!==site)return;photo=image;loading=false;act.disabled=false;};
 image.onerror=()=>send('error');image.src=scenes[site];
}
function releasePointer(){
 const id=ptr;ptr=null;
 if(id!==null && act.hasPointerCapture(id))act.releasePointerCapture(id);
}
function cancel(){releasePointer();send('cancel')}
act.onpointerdown=e=>{
 if(e.button!==0||ptr!==null||card.open||menu.open||loading)return;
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
function showMenu(kind){
 if(!config||game.state!=='Ready'||game.held)return;
 menu.className=kind;
 $('#menu strong').textContent=kind==='book'?`${config.sites[info.site]}  ·  ${labels['已收集']} ${info.unique}/30`:labels[kind==='site'?'钓场':'鱼饵'];
 const list=$('.items');list.replaceChildren();
 const data=kind==='book'?info.cards:config[kind+'s'];
 data.forEach((item,index)=>{
  const row=document.createElement(kind==='book'?'div':'button');
  if(kind==='book'){
   const image=new Image();image.src=`Fish/${item.id}.png`;
   if(!item.count)image.className='unknown';
   const details=document.createElement('small');
   details.textContent=item.count?`×${item.count}  ·  ${item.best} g`:item.rank;
   row.append(image,item.count?item.name:labels['未发现'],details);
  }else{
   if(kind==='site'){const image=new Image();image.src=scenes[index];row.append(image)}
   row.append(item);row.classList.toggle('selected',info[kind]===index);
   row.onclick=()=>{send(kind+index);menu.close()};
  }
  list.append(row);
 });
 menu.showModal();
}
for(const key of ['site','bait','book'])$('#'+key).onclick=()=>showMenu(key);
function clock(){if(config && info.weatherName)$('#sky').textContent=[new Date().toTimeString().slice(0,5),info.weatherName,info.tide].filter(Boolean).join(' · ')}
setInterval(clock,10000);
host.addEventListener('message',({data:d})=>{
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
  document.querySelectorAll('[data-t]').forEach(el=>el.textContent=labels[el.dataset.t]);
  document.querySelectorAll('.close').forEach(el=>el.ariaLabel=labels['关闭']);
  return;
 }
 if(d.type==='info'){
  const change=info.site!==d.site;info=d;
  if(change)loadScene(d.site);
  $('#site strong').textContent=config.sites[d.site];$('#bait strong').textContent=config.baits[d.bait];
  $('#total').textContent=d.unique+'/30';clock();
  $('aside').hidden=!d.unsaved;$('aside').textContent=labels['渔获未保存'];return;
 }
 const old=game;game=d;
 const {state,held,reason,result,test,tension,hp}=game;
 if(state==='Ready'&&held&&!old.held)start=performance.now();
 if(state==='Waiting'&&old.state==='Ready')cast=performance.now();
 if(old.state!==state||old.held!==held){
  document.querySelectorAll('button.panel').forEach(b=>b.disabled=state!=='Ready'||held);
 }
 $('#gauge').hidden=state!=='Fighting';$('progress').value=Math.max(0,hp);$('i').style.left=tension+'%';
 act.textContent=labels[({Ready:'抛竿',Waiting:'等一等',Bite:'提竿！',Fighting:held?'收线中':'按住收线'})[state]||'抛竿'];
 $('#hint').textContent=labels[({Ready:'按住蓄力，松开抛竿。',Waiting:test?'鱼儿在试探':'浮漂下沉再提竿。',Bite:'咬钩了，快提竿！',Fighting:'按住收线，松开放线。保持在绿色或金色区域。'})[state]||'收起'];
 if(state==='Ready'&&card.open)card.close();
 if(['Caught','Broken','Escaped'].includes(state)&&!card.open){
  releasePointer();
  const won=state==='Caught';
  $('#card strong').textContent=labels[won?'钓鱼成功':'鱼儿跑了'];
  $('#card img').hidden=!won;
  if(won)$('#card img').src=`Fish/${result.id}.png`;
  $('h2').textContent=won?result.name:'';
  $('p').textContent=won?[result.grams+' g',result.rank,result.shiny&&labels['闪光'],result.record&&labels['新纪录']].filter(Boolean).join(' · '):reason;
  card.showModal();$('#ok').focus();
 }
});
