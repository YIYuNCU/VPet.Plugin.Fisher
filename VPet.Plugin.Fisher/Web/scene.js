'use strict';
const canvas=$('canvas'),pen=canvas.getContext('2d');
function resize(){canvas.width=innerWidth*devicePixelRatio;canvas.height=innerHeight*devicePixelRatio}
window.onresize=resize;
function line(color,width,...coords){pen.beginPath();pen.moveTo(...coords.slice(0,2));pen.quadraticCurveTo(...coords.slice(2));pen.lineWidth=width;pen.strokeStyle=color;pen.stroke()}
function oval(x,y,w,h,c){pen.beginPath();pen.ellipse(x,y,w,h,0,0,Math.PI*2);pen.fillStyle=c;pen.fill()}
let lastFrame=-100, paused=false, nextFrame;
let autoMotion=null;
// Built-in page sprite actions are described in Pet/vup/actions.js. Each frame carries its
// normalized measured rod-tip anchor; external pack frames arrive through setPetActions().
const petFeet=[385/1536,900/1024];
const petScale=.48;
const petPage=window.PET_PAGE||{actions:{}};
let petMode='builtin',petReady=false;
let builtinReady=false,builtinLoaded=0,builtinTotal=0;
for(const action of Object.values(petPage.actions||{})){
 for(const frame of action.frames||[]){
  const image=new Image();
  builtinTotal++;
  image.onload=()=>{if(++builtinLoaded===builtinTotal){builtinReady=true;updatePetReady();}};
  image.onerror=()=>{builtinReady=false;updatePetReady();};
  image.src=frame.src;
  frame.img=image;
  frame.feet=frame.feet||petFeet;
 }
}
function updatePetReady(){petReady=petMode==='builtin'?builtinReady:petMode==='external'?externalReady:false;}
let externalGen=0,externalPet='',externalActions=null,externalReady=false,externalBuiltinFallback=false;
function setPetActions(d){
 const gen=++externalGen,mode=d&&d.mode;
 externalPet=d&&d.pet||'';
 if(mode==='builtin'||mode==='none'){
  petMode=mode;externalActions=null;externalReady=false;
  updatePetReady();return;
 }
 if(mode!=='external')return;
 petMode='external';externalActions=null;externalReady=false;
 externalBuiltinFallback=!!d.builtinFallback;
 const source=d.actions||{},built={},pending=[];
 for(const [key,clip] of Object.entries(source)){
  if(!clip||!Array.isArray(clip.frames)||!clip.frames.length)continue;
  const frames=[];
  for(const f of clip.frames){
   if(!f||!f.src)continue;
   const img=new Image();
   const frame={src:f.src,ms:f.ms||200,feet:f.feet||petFeet,tip:f.tip||petFeet,img,baseTipX:null};
   frames.push(frame);pending.push(frame);
  }
  if(frames.length)built[key]={frames};
 }
 if(!pending.length){
  petMode=externalBuiltinFallback?'builtin':'none';
  updatePetReady();return;
 }
 const baseTip=built.wait&&built.wait.frames[0]?built.wait.frames[0].tip[0]:
  Object.values(built)[0].frames[0].tip[0];
 for(const action of Object.values(built))for(const frame of action.frames)frame.baseTipX=baseTip;
 externalActions=built;petReady=false;
 let loaded=0;
 for(const frame of pending){
  frame.img.onload=()=>{
   if(gen!==externalGen||petMode!=='external')return;
   if(++loaded===pending.length){externalReady=true;updatePetReady();}
  };
  frame.img.onerror=()=>{
   if(gen!==externalGen)return;
   externalActions=null;externalReady=false;
   petMode=externalBuiltinFallback?'builtin':'none';
   updatePetReady();
  };
  frame.img.src=(typeof resource==='function')?resource(frame.src):frame.src;
 }
}
function petLoop(key,ms){
 const action=petPage.actions&&petPage.actions[key];
 if(!action||!action.frames.length)return null;
 const total=action.frames.reduce((sum,f)=>sum+(f.ms||200),0);
 let t=((ms%total)+total)%total;
 for(let i=0;i<action.frames.length;i++){t-=(action.frames[i].ms||200);if(t<0)return {key,index:i,frame:action.frames[i]};}
 return {key,index:0,frame:action.frames[0]};
}
function petFrame(key,index){
 const action=petPage.actions&&petPage.actions[key];
 if(!action||!action.frames.length)return null;
 const i=Math.max(0,Math.min(action.frames.length-1,index|0));
 return {key,index:i,frame:action.frames[i]};
}
let petLastState='',petLastHeld=false,petLastTest=false,petLastNibbleIndex=-1,petStateAt=0,petCastAt=-2000,petTestAt=-2000;
function petTrack(ms,state,held,test,auto,nibbleIndex){
 if(state!==petLastState||held!==petLastHeld){
  if(!auto&&petLastState==='Ready'&&state!=='Ready')petCastAt=ms;
  petLastState=state;petLastHeld=held;petStateAt=ms;
 }
 const ni=typeof nibbleIndex==='number'?nibbleIndex:-1;
 if(test&&(!petLastTest||ni!==petLastNibbleIndex))petTestAt=ms;
 petLastTest=test;petLastNibbleIndex=ni;
}
function petChoiceBuiltin(ms,state,held,test,tension,auto){
 if(auto)return petLoop('P10',ms);
 if(state==='Ready')return held?petFrame('P01',ms-start<140?0:1):petLoop('P00',ms);
 if(state==='Waiting'||state==='NoBite'||state==='Bite'){
  if(ms-petCastAt<420)return petFrame('P02',Math.floor((ms-petCastAt)/140));
  if(state==='Waiting'&&test&&ms-petTestAt<300)return petFrame('P04',Math.floor((ms-petTestAt)/150));
  return petLoop('P03',ms);
 }
 if(state==='Fighting'){
  if(ms-petStateAt<220)return petFrame('P05',Math.floor((ms-petStateAt)/110));
  return petFrame('P06',tension<34?0:tension<67?1:2);
 }
 if(state==='Caught')return petFrame('P07',ms-petStateAt<220?0:ms-petStateAt<440?1:2);
 if(state==='Escaped'||state==='Broken')return petFrame('P08',ms-petStateAt<250?0:1);
 if(state==='Retrieved')return petFrame('P09',ms-petStateAt<160?0:1);
 return petLoop('P03',ms);
}
function clipTotal(action){return action.frames.reduce((sum,f)=>sum+(f.ms||200),0);}
function clipFrameAt(key,action,elapsed,loop){
 if(!action||!action.frames.length)return null;
 const total=clipTotal(action);
 let t=loop?((elapsed%total)+total)%total:Math.max(0,Math.min(elapsed,total-.001));
 for(let i=0;i<action.frames.length;i++){
  t-=(action.frames[i].ms||200);
  if(t<0)return {key,index:i,frame:action.frames[i],baseTipX:action.frames[i].baseTipX};
 }
 const i=action.frames.length-1;
 return {key,index:i,frame:action.frames[i],baseTipX:action.frames[i].baseTipX};
}
function petExternalChoice(ms,state,held,test,tension,auto,pose){
 if(!externalActions)return null;
 if(auto){
  if(externalPet==='vup'&&builtinReady)return petChoiceBuiltin(ms,state,held,test,tension,true);
  const key=state==='Fighting'?'reel':'wait';
  const action=externalActions[key]||externalActions.wait||externalActions.reel;
  return action?clipFrameAt(key,action,ms,true):null;
 }
 let key='wait',elapsed=ms,loop=true;
 if(state==='Ready'){
  if(held){key='charge';elapsed=ms-start;loop=false;}
  else{key='ready';elapsed=ms;loop=true;}
 }else if(state==='Waiting'||state==='NoBite'||state==='Bite'){
  const cast=externalActions.cast;
  if(cast){const dur=clipTotal(cast),ce=ms-petCastAt;if(ce>=0&&ce<dur){key='cast';elapsed=ce;loop=false;}}
  if(key==='wait'&&state==='Waiting'&&test){
   const nib=externalActions.nibble;
   if(nib){const dur=clipTotal(nib),te=ms-petTestAt;if(te>=0&&te<dur){key='nibble';elapsed=te;loop=false;}}
  }
 }else if(state==='Fighting'){
  const hook=externalActions.hook;
  if(hook){const dur=clipTotal(hook),se=ms-petStateAt;if(se>=0&&se<dur){key='hook';elapsed=se;loop=false;}}
  if(key==='wait'){key='reel';elapsed=ms;loop=true;}
 }else if(state==='Caught'){key='land';elapsed=ms-petStateAt;loop=false;}
 else if(state==='Escaped'||state==='Broken'){key='miss';elapsed=ms-petStateAt;loop=false;}
 else if(state==='Retrieved'){key='end';elapsed=ms-petStateAt;loop=false;}
 let action=externalActions[key];
 if(!action||!action.frames.length){
  if(externalPet==='vup')return null;
  action=externalActions.wait||externalActions.reel;
  if(!action)return null;
  elapsed=ms;loop=true;key='wait';
 }
 return clipFrameAt(key,action,elapsed,loop);
}
function syncAutoMotion(d){
 if(!d.duration){autoMotion=null;return}
 // Only a live transition can land a fish. Reattaching shows the current cast.
 const start=performance.now()-1000*d.elapsed;
 if(autoMotion&&!paused&&d.attempts===autoState.attempts&&d.elapsed>=0){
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
 const t=ms/1000,{state,held,tension,test,power,lift=0,nibbleIndex=-1}=pose||game;
 if(typeof updateChargeDom==='function')updateChargeDom(ms);
 // Keep both the pier and the landing area visible even at extreme aspect ratios.
 const scale=Math.max(canvas.width/1536,canvas.height/1024);
 const sx=Math.min(scale,canvas.width/1110),sy=Math.min(scale,canvas.height/860);
 pen.setTransform(sx,0,0,sy,(canvas.width-1536*sx)/2,(canvas.height-1024*sy)/2);
 pen.drawImage(photo,0,0,1536,1024);
 const reducedMotion=!!(config&&config.reduceMotion);
 if(info.weather===2||info.weather===3){
  pen.fillStyle='#30446028';pen.fillRect(0,0,1536,1024);
  if(!reducedMotion)for(let n=0;n<(info.weather===3?180:75);n++){
   const rx=(n*781)%1536,ry=(ms*.63+n*93)%1040;
   line('#ffffff88',1.6,rx,ry,rx-1,ry+7,rx-2,ry+14);
  }
 }else if(info.weather===4){pen.fillStyle='#eefafa48';pen.fillRect(0,0,1536,1024)}
 if(!reducedMotion){
  for(let i=0;i<30;i++){
   const x=760+i*229%733,y=480+i*137%290;
   oval(x,y,3+3*Math.sin(2*t+i),1,'#fffffaaa');
  }
  for(let i=0;i<3;i++){
   const a=t*.39+2*i,x=1020+195*Math.sin(a),y=624+74*i+16*Math.cos(t+i);
   pen.save();pen.translate(x,y);pen.scale(Math.cos(a)<0?-1:1,1);pen.globalAlpha=.18;
   oval(0,0,33,8,'#094558');line('#094558',7,-28,0,-38,4*Math.sin(7*t),-46,6*Math.sin(7*t));pen.restore();
  }
  const siteLayout=info.siteLayouts&&info.siteLayouts[info.site];
  const petalCount=siteLayout?.petalCount??16;
  const petalColor=siteLayout?.petalColor||'#ffccdbd9';
  for(let i=0;i<petalCount;i++){
   pen.save();pen.translate((i*233+ms*.045)%1620-30+26*Math.sin(t+i),(ms*.04+i*211)%1050);pen.rotate(t+i);oval(0,0,7,3,petalColor);pen.restore();
  }
 }
 const fight=state==='Fighting', waiting=['Bite','Waiting','Fighting','NoBite'].includes(state);
 const bend=fight?tension*.95:0;
 const siteLayout=info.siteLayouts&&info.siteLayouts[info.site];
 const offset=siteLayout?.petOffset??0;
 let tx,ty,waterBaseX;
 const autoActive=typeof autoState!=='undefined'&&autoState.running;
 let choice=null;
 if(petReady){
  petTrack(ms,state,held,test,autoActive,nibbleIndex);
  if(petMode==='external'){
   choice=petExternalChoice(ms,state,held,test,tension,autoActive,pose);
   if(!choice&&externalPet==='vup'&&builtinReady)choice=petChoiceBuiltin(ms,state,held,test,tension,autoActive);
  }else if(petMode==='builtin')choice=petChoiceBuiltin(ms,state,held,test,tension,autoActive);
 }
 const petImg=choice&&choice.frame&&choice.frame.img;
 if(petImg&&petImg.complete&&petImg.naturalWidth>0){
  const [px,py]=(siteLayout&&siteLayout.petPlace)||[258,658];
  const h=1024*petScale,fw=petImg.naturalWidth||1536,fh=petImg.naturalHeight||1024;
  const w=h*fw/fh;
  const feet=choice.frame.feet||petFeet;
  const dx=px-feet[0]*w,dy=py-feet[1]*h;
  pen.drawImage(petImg,dx,dy,w,h);
  tx=dx+choice.frame.tip[0]*w;
  ty=dy+choice.frame.tip[1]*h;
  let baseTip=choice.baseTipX;
  if(baseTip==null){
   if(petMode==='external')baseTip=choice.frame.baseTipX!=null?choice.frame.baseTipX:choice.frame.tip[0];
   else{
    const idle=petPage.actions&&petPage.actions.P03&&petPage.actions.P03.frames&&petPage.actions.P03.frames[0];
    baseTip=idle?idle.tip[0]:choice.frame.tip[0];
   }
  }
  waterBaseX=dx+baseTip*w;
 }else{
  tx=805-bend*.36-lift*.6;ty=398+bend+offset*.4-lift;
  waterBaseX=805;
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
 }
 const u=pose?pose.u:waiting?Math.max(0,Math.min(1,(ms-cast)/420)):0;
 // Keep the float anchored to the water surface regardless of the current rod-tip
 // sprite frame; only its small tug/bob motion follows tension and state.
 const castPower=pose?.5:(game.state==='Ready'
  ?(held?Math.max(0,Math.min(1,(ms-start)/1000)):0)
  :Math.max(0,Math.min(1,typeof game.castPower==='number'?game.castPower:.5)));
 // Nearest cast clears the wooden pier deck and pillars; distance grows continuously with charge.
 const landingMinX=waterBaseX+260;
 const landingMaxX=Math.min(768+canvas.width/sx*.44,waterBaseX+560);
 const landingSpan=Math.max(0,landingMaxX-landingMinX);
 const landingX=landingMinX+landingSpan*castPower;
 const landingY=704-128*castPower;
 const x=Math.min(768+canvas.width/sx*.44,tx+(landingX-tx)*u+(fight?Math.sin(t*3)*20:0));
 const arc=state==='Reel'?65:150;
 const bob=fight?bend*.12+Math.sin(t*3)*3:test?Math.sin(t*30)*10:Math.sin(t*3)*4;
 const y=ty+124+(landingY+bob-(ty+124))*u-arc*Math.sin(u*Math.PI);
 let cx=(x+tx)/2,cy=(y+ty)/2+(fight?48+42*(1-tension/100):72);
 const tipDir=choice&&choice.frame&&choice.frame.dir;
 if(fight&&tipDir){
  // Start the taut line along the rod-tip tangent so it continues the bent rod.
  const len=Math.min(80,Math.hypot(x-tx,y-17-ty)*.16);
  cx=tx+tipDir[0]*len;
  cy=ty+tipDir[1]*len;
 }
 line('#264155bd',3,tx,ty,cx,cy,x,y-17);
 const showRing=!pose&&game.state==='Ready'&&!!game.held&&!!(config&&config.showPredictionRing);
 if(showRing){
  pen.save();pen.strokeStyle='rgba(255,255,255,.9)';pen.lineWidth=3.5;pen.setLineDash([12,9]);
  pen.beginPath();pen.ellipse(landingX,landingY+8,42+3*Math.sin(t*4),14,0,0,Math.PI*2);pen.stroke();pen.setLineDash([]);
  pen.beginPath();pen.arc(landingX,landingY+8,10,0,Math.PI*2);pen.stroke();pen.restore();
 }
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
}
resize();nextFrame=requestAnimationFrame(draw);send('ready');
