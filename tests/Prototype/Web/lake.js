'use strict';
const $=q=>document.querySelector(q), canvas=$('canvas'),pen=canvas.getContext('2d'),photo=new Image();
const act=$('#act'),card=$('dialog'),host=window.chrome.webview;
let game={state:'Ready'},start=0,power=.48,cast=-5000,ptr=null,frames=0;
const send=v=>host.postMessage(v);
act.onpointerdown=e=>{
 if(e.button!==0||ptr!==null||card.open)return;
 ptr=e.pointerId;act.setPointerCapture(ptr);send('down');
};
act.onpointerup=e=>{if(ptr===e.pointerId){ptr=null;send('up')}};
act.onlostpointercapture=()=>{if(ptr!==null){ptr=null;send('cancel')}};
window.onblur=()=>{ptr=null;send('cancel')};
$('#x').onclick=$('#ok').onclick=()=>send('close');
card.oncancel=e=>{e.preventDefault();send('close')};
host.addEventListener('message',e=>{
 const old=game;game=e.data;
 const {state,held,count,grams,reason,test,tension,hp}=game;
 if(state==='Ready'&&held&&!old.held)start=performance.now();
 if(state==='Waiting'&&old.state==='Ready'){cast=performance.now();power=Math.min(1,(cast-start)/1000)}
 $('#count').textContent=count;
 $('#gauge').hidden=state!=='Fighting';$('progress').value=hp;$('i').style.left=tension+'%';
 act.textContent=({Ready:held?'松开抛竿':'抛竿',Waiting:'等待',Bite:'提竿！',Fighting:held?'收线中':'收线'})[state]||'抛竿';
 $('#hint').textContent=({Ready:'按住蓄力，松开抛竿',Waiting:test?'鱼儿在试探，先别提竿':'留意浮漂，等它下沉',Bite:'咬钩了！快提竿',Fighting:'按住收线，松开放线'})[state]||'本轮结束';
 if(state==='Ready'&&card.open)card.close();
 if(['Caught','Broken','Escaped'].includes(state)&&!card.open){
  const won=state==='Caught';
  $('#label').textContent=won?'钓鱼成功':'本轮结束';$('dialog img').hidden=!won;
  $('h2').textContent=won?'鲫鱼':'鱼儿跑了';$('p').textContent=won?grams+' g　·　普通':reason;
  card.showModal();$('#ok').focus();
 }
});
function resize(){canvas.width=innerWidth*devicePixelRatio;canvas.height=innerHeight*devicePixelRatio}
window.onresize=resize;
function line(color,width,...coords){pen.beginPath();pen.moveTo(...coords.slice(0,2));pen.quadraticCurveTo(...coords.slice(2));pen.lineWidth=width;pen.strokeStyle=color;pen.stroke()}
function oval(x,y,w,h,c){pen.beginPath();pen.ellipse(x,y,w,h,0,0,Math.PI*2);pen.fillStyle=c;pen.fill()}
let lastFrame=-100;
function draw(ms){
 const interval=game.state==="Ready"&&!game.held||card.open?1000/24:1000/60;
 if(ms-lastFrame<interval){requestAnimationFrame(draw);return}
 lastFrame=ms;
 frames++;const t=ms/1000,{state,held,tension,test}=game;
 const scale=Math.max(canvas.width/1536,canvas.height/1024);
 pen.setTransform(scale,0,0,scale,(canvas.width-1536*scale)/2,(canvas.height-1024*scale)/2);
 pen.drawImage(photo,0,0,1536,1024);
 for(let i=0;i<30;i++){
  const x=760+i*229%733,y=480+i*137%290;
  oval(x,y,3+3*Math.sin(2*t+i),1,'#fffffaaa');
 }
 for(let i=0;i<3;i++){
  const a=t*.39+2*i,x=1020+195*Math.sin(a),y=624+74*i+16*Math.cos(t+i);
  pen.save();pen.translate(x,y);pen.scale(Math.cos(a)<0?-1:1,1);pen.globalAlpha=.18;
  oval(0,0,33,8,'#094558');line('#094558',7,-28,0,-38,4*Math.sin(7*t),-46,6*Math.sin(7*t));pen.restore();
 }
 for(let i=0;i<20;i++){
  pen.save();pen.translate((i*233+ms*.045)%1620-30+26*Math.sin(t+i),(ms*.04+i*211)%1050);pen.rotate(t+i);oval(0,0,7,3,'#ffccdbd9');pen.restore();
 }
 const fight=state==='Fighting', waiting=['Bite','Waiting','Fighting'].includes(state);
 const bend=fight?tension*.95:0;
 const tx=805-bend*.36,ty=398+bend;
 pen.lineCap='round';
 for(const [color,w] of [['#412b23',12],['#efbe72',6]])line(color,w,359,665,610,385,tx,ty);
 line('#49382d',24,332,700,364,656,409,611);line('#bb814b',13,334,697,367,653,406,615);
 oval(408,637,23,23,'#253d48');oval(408,637,16,16,'#d6b16a');oval(408,637,9,9,'#385561');
 let u=waiting?Math.min(1,(ms-cast)/420):0;
 const x=Math.min(768+canvas.width/scale*.44,tx+(100+420*power)*u+(fight?Math.sin(t*3)*42:0));
 const y=ty+124+(186-106*power)*u-150*Math.sin(u*Math.PI)+(test?Math.sin(t*30)*10:Math.sin(t*3)*4);
 line('#264155bd',3,tx,ty,(x+tx)/2,(y+ty)/2+(fight?55*(1-tension/100):72),x,y-17);
 if(u===1){
  for(let i=0;i<3;i++){
   const k=((ms-cast)/2100+i/3)%1;
   oval(x,y,10+66*k,3+13*k,'transparent');pen.strokeStyle=`rgba(255,255,248,${.92*(1-k)})`;pen.lineWidth=2.4;pen.stroke();
  }
  oval(x,y+9,6,14,'#ab4c423e');
 }
 if(state!=='Bite'){
  oval(x,y-14,10,20,'#492e2b');oval(x,y-14,8,18,'#ff6038');oval(x,y-9,8,6,'#fff5ca');oval(x-3,y-23,2,5,'white');
 }else{oval(x,y-60,27,27,'#f66942');pen.fillStyle='white';pen.font='bold 42px Arial';pen.fillText('!',x-7,y-46)}
 if(state==='Ready'&&held)$('#hint').textContent='抛竿力度　'+Math.min(100,Math.round((ms-start)/10))+'%';
 requestAnimationFrame(draw);
}
function clock(){ $('time').textContent=new Date().toTimeString().slice(0,5) }
clock();setInterval(clock,10000);resize();photo.onload=()=>{requestAnimationFrame(draw);send('ready')};photo.src='Lake.png';

