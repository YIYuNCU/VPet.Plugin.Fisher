'use strict';
const canvas=$('canvas'),pen=canvas.getContext('2d');
function resize(){canvas.width=innerWidth*devicePixelRatio;canvas.height=innerHeight*devicePixelRatio}
window.onresize=resize;
function line(color,width,...coords){pen.beginPath();pen.moveTo(...coords.slice(0,2));pen.quadraticCurveTo(...coords.slice(2));pen.lineWidth=width;pen.strokeStyle=color;pen.stroke()}
function oval(x,y,w,h,c){pen.beginPath();pen.ellipse(x,y,w,h,0,0,Math.PI*2);pen.fillStyle=c;pen.fill()}
let lastFrame=-100, paused=false, nextFrame;
let autoMotion=null;
function syncAutoMotion(d){
 if(!d.duration){autoMotion=null;return}
 // Only a live transition can land a fish. Reattaching shows the current cast.
 const start=performance.now()-1000*d.elapsed;
 if(autoMotion&&!paused&&d.attempts===autoState.attempts&&d.elapsed>0){
  autoMotion.start=start;
  if(d.elapsed>=.85)autoMotion.fish=null;
  return;
 }
 const reel=autoMotion&&!paused&&d.attempts===autoState.attempts+1;
 let fish=null;
 if(reel&&d.landed){fish=new Image();fish.src=resource(d.landed)}
 autoMotion={start,duration:1000*d.duration,reel:reel?850:0,fish};
}
function autoPose(ms){
 if(!autoMotion)return null;
 const {start,duration,reel,fish}=autoMotion;
 const age=Math.max(0,ms-start),left=duration-age;
 // Reserve the first part of the next wait for retrieval, never advance the session here.
 if(age<reel){
  const p=age/reel;
  return {state:'Reel',power:.72,u:(1+Math.cos(Math.PI*p))/2,lift:80*Math.sin(Math.PI*p),fish,p};
 }
 const strike=Math.min(1800,duration*.33);
 const state=left>strike?'Waiting':left>strike*.72?'Bite':'Fighting';
 const u=Math.min(1,(age-reel)/420);
 return {state,power:.72,u,lift:45*Math.sin(Math.PI*u),test:left<strike*1.35,
  tension:57+23*Math.sin(ms*.011),cast:start+reel};
}
function setPaused(value){
 if(paused===value)return;
 paused=value;
 if(paused)cancelAnimationFrame(nextFrame);
 else nextFrame=requestAnimationFrame(draw);
}
function draw(ms){
 if(paused)return;
 nextFrame=requestAnimationFrame(draw);
 const pose=autoPose(ms);
 const idle=pose?pose.state==='Waiting'&&pose.u===1&&!pose.test:game.state==='Ready'&&!game.held;
 const interval=idle||card.open||menu.open?1000/24:1000/60;
 if(ms-lastFrame<interval)return;
 lastFrame=ms;
 if(!photo||loading)return;
 const t=ms/1000,{state,held,tension,test,power,lift=0}=pose||game;
 // Keep both the pier and the landing area visible even at extreme aspect ratios.
 const scale=Math.max(canvas.width/1536,canvas.height/1024);
 const sx=Math.min(scale,canvas.width/1110),sy=Math.min(scale,canvas.height/860);
 pen.setTransform(sx,0,0,sy,(canvas.width-1536*sx)/2,(canvas.height-1024*sy)/2);
 pen.drawImage(photo,0,0,1536,1024);
 if(info.weather===2||info.weather===3){
  pen.fillStyle='#30446028';pen.fillRect(0,0,1536,1024);
  for(let n=0;n<(info.weather===3?180:75);n++){
   const rx=(n*781)%1536,ry=(ms*.63+n*93)%1040;
   line('#ffffff88',1.6,rx,ry,rx-1,ry+7,rx-2,ry+14);
  }
 }else if(info.weather===4){pen.fillStyle='#eefafa48';pen.fillRect(0,0,1536,1024)}
 for(let i=0;i<30;i++){
  const x=760+i*229%733,y=480+i*137%290;
  oval(x,y,3+3*Math.sin(2*t+i),1,'#fffffaaa');
 }
 for(let i=0;i<3;i++){
  const a=t*.39+2*i,x=1020+195*Math.sin(a),y=624+74*i+16*Math.cos(t+i);
  pen.save();pen.translate(x,y);pen.scale(Math.cos(a)<0?-1:1,1);pen.globalAlpha=.18;
  oval(0,0,33,8,'#094558');line('#094558',7,-28,0,-38,4*Math.sin(7*t),-46,6*Math.sin(7*t));pen.restore();
 }
 for(let i=0;i<(info.site===2?0:16);i++){
  pen.save();pen.translate((i*233+ms*.045)%1620-30+26*Math.sin(t+i),(ms*.04+i*211)%1050);pen.rotate(t+i);oval(0,0,7,3,info.site===1?'#eb6a26dd':'#ffccdbd9');pen.restore();
 }
 const fight=state==='Fighting', waiting=['Bite','Waiting','Fighting','NoBite'].includes(state);
 const bend=fight?tension*.95:0;
 const offset=[-24,-12,-133][info.site];
 const tx=805-bend*.36-lift*.6,ty=398+bend+offset*.4-lift;
 pen.save();pen.translate(0,offset);
 pen.lineCap='round';
 pen.save();pen.translate(344,700);pen.rotate(-.17);
 oval(15,0,53,7,'#4e2d262c');oval(4,0,26,6,'#40262855');pen.restore();
 // Build the taper and bamboo joints along the same Bézier as the moving tip.
 const point=k=>[(1-k)**2*359+2*k*(1-k)*610+k*k*tx,(1-k)**2*665+2*k*(1-k)*385+k*k*(ty-offset)];
 for(const [color,w] of [['#563523',16],['#db9953',11],['#ffe4a2',4]]){
  for(let j=0;j<40;j++){
   const k=j/40;
   line(color,w*(1-.68*k),...point(k),...point(k+.0125),...point(k+.025));
  }
 }
 for(const k of [.18,.38,.58,.76,.92]){
  line('#654633',17-10*k,...point(k),...point(k+.006),...point(k+.012));
  line('#e7b66d',15-10*k,...point(k+.004),...point(k+.005),...point(k+.006));
 }
 line('#49382d',24,332,700,364,656,409,611);line('#bb814b',13,334,697,367,653,406,615);
 for(let k=0;k<7;k++)line('#ffe6b780',2,332+8*k,684-9*k,340+8*k,690-9*k,347+8*k,691-9*k);
 oval(408,637,23,23,'#253d48');oval(408,637,16,16,'#d6b16a');oval(408,637,9,9,'#385561');
 line('#35424d',5,408,637,414,642,421,647);oval(422,647,5,5,'#f8da96');
 pen.restore();
 const u=pose?pose.u:waiting?Math.max(0,Math.min(1,(ms-cast)/420)):0;
 const x=Math.min(768+canvas.width/sx*.44,tx+(100+420*power)*u+(fight?Math.sin(t*3)*42:0));
 const arc=state==='Reel'?65:150;
 const y=ty+124+(186-106*power-offset*.4-bend*.85)*u-arc*Math.sin(u*Math.PI)+(test?Math.sin(t*30)*10:Math.sin(t*3)*4);
 line('#264155bd',3,tx,ty,(x+tx)/2,(y+ty)/2+(fight?55*(1-tension/100):72),x,y-17);
 if(u===1&&state!=='Reel'){
  for(let i=0;i<3;i++){
   const k=((ms-(pose?.cast??cast))/2100+i/3)%1;
   oval(x,y,10+66*k,3+13*k,'transparent');pen.strokeStyle=`rgba(255,255,248,${.92*(1-k)})`;pen.lineWidth=2.4;pen.stroke();
  }
  oval(x,y+9,6,14,'#ab4c423e');
 }
 if(state!=='Bite'){
  oval(x,y-14,10,20,'#492e2b');oval(x,y-14,8,18,'#ff6038');oval(x,y-9,8,6,'#fff5ca');oval(x-3,y-23,2,5,'white');
 }else{oval(x,y-60,27,27,'#f66942');pen.fillStyle='white';pen.font='bold 42px Arial';pen.fillText('!',x-7,y-46)}
 if(pose?.fish?.naturalWidth){
  const {fish,p}=pose;
  const size=170/Math.max(fish.naturalWidth,fish.naturalHeight);
  pen.save();pen.translate(x,y+42);pen.rotate(.26*Math.sin(p*16));
  pen.globalAlpha=Math.min(1,(1-p)*5);pen.scale(size,size);
  pen.drawImage(fish,-fish.naturalWidth/2,-fish.naturalHeight/2);pen.restore();
 }
 if(state==='Ready'&&held)$('#hint').textContent=labels['抛竿力度']+' '+Math.max(0,Math.min(100,Math.round((ms-start)/10)))+'%';
}
resize();nextFrame=requestAnimationFrame(draw);send('ready');
