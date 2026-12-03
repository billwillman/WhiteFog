(async function () {
'use strict';
const params=new URLSearchParams(location.search),embedded=parent!==window;
const autoCast=params.has('diorama');
const biome=['qi','mine','herb'].includes(params.get('biome'))?params.get('biome'):'qi';
let patrolPaused=false,patrolSpeed=1,resumePatrol;
if(autoCast){
  document.body.classList.add('diorama-mode');
  window.addEventListener('message',({source,data})=>{
    if(!embedded||source!==parent||data?.type!=='qingyun-diorama')return;
    if(typeof data.paused==='boolean')patrolPaused=data.paused;
    if(data.speed===1||data.speed===2.5)patrolSpeed=data.speed;
    resumePatrol?.();
  });
}
let single=params.get('skill')||'25090';
let ids=[...new Set((params.get('skills')||single).split(','))];
const $=id=>document.getElementById(id), canvas=$('field'),overlay=$('overlay'),ctx=overlay.getContext('2d');
const send=data=>{if(embedded)parent.postMessage({type:'qingyun-local-skill',data},'*');};
if(embedded)document.body.classList.add('embedded');
const standby=embedded&&params.has('standby');
const entrance=standby||autoCast?null:makeBattleTransition($('battle-transition'));
if(entrance)entrance.wait('正在载入本地技能包…');
function failed(error){entrance?.close();document.body.classList.add('failed');$('status').textContent=error.message;send({kind:'error',text:error.message});}
function loadScript(path){
  return new Promise((resolve,reject)=>{const s=document.createElement('script');s.src=path;
    s.onload=resolve;s.onerror=()=>reject(Error('无法读取本地资源 '+path));document.head.append(s);});
}
try {
  const encounter=autoCast?(biome==='qi'?'idleHidden':'idleCart'):params.get('encounter');
  const formal=encounter!==null&&encounter!=='skills';
  // Match the elevation used by the Unity workbench and the baked particle colour/depth.
  // Lift the duel center above the bottom-docked controls.
  let speedRate=params.get("speed")==="2"?2:1;
  const sceneFraction=formal&&!autoCast ? .88 : 1;
  let party=null;
  const training=Object.assign(trainingRules.snapshot(trainingRules.initial()),formal&&embedded?JSON.parse(params.get('training')||'null'):null);
  if(autoCast&&Object.hasOwn(trainingRules.companions,params.get('dioramaAlly')))training.ally=params.get('dioramaAlly');
  const previewEscortLevel=embedded?0:Number(params.get('escortLevel'));
  const graphLevels=new Map();
  let cooldowns;
  if(formal){
    await loadScript('battle-art/skill-tables.js');
    await Promise.all([loadScript('skill-rules.js'),loadScript('battle-art/encounters.js'),loadScript('battle-art/book-start.js')]);await loadScript('battle-parties.js');
    if(encounter==='herbBoss')trainingRules.addHerbBeastEncounter(battleParties);
    if(autoCast){
      const base=battleParties[encounter];
      const allowed={qi:['独臂木侠',''],mine:['野猪王','野狗'],herb:['金莲玉兔','野狗']}[biome];
      battleParties[encounter]={...base,fixedSkills:false,escort:undefined,endless:true,
        waves:allowed.map(model=>base.waves.find(wave=>wave.enemyModel===model))};
    }
    const usePartySkills=!params.has('skill')&&!params.has('skills');
    const loadout=embedded&&params.has('loadout')?JSON.parse(params.get('loadout')):null;
    party=resolveBattleParty(encounter,skillRules,usePartySkills?window.localBattleSkillIds:ids.map(Number),
      autoCast&&!loadout?.length?null:loadout,training.arts,Number.isSafeInteger(previewEscortLevel)&&previewEscortLevel>0?previewEscortLevel:training.escortLevel);
    if(usePartySkills){
      ids=[...new Set([...party.player,...party.enemy].map(slot=>String(slot.id)))];
      single=ids[0];
    }
  }
  if(!ids.includes(single)||!ids.every(id=>/^\d+$/.test(id)))throw Error('无效的技能 ID');
  await Promise.all(ids.map(id=>loadScript('battle-art/skills/'+id+'.js')));
  const packages=ids.map(id=>window.localBattlePackages[id]);
  if(formal)bindLevels();
  function bindLevels(){
    for(const slot of [...party.player,...party.enemy]){
      const p=packages.find(p=>p.id===slot.id),isEnemy=party.enemy.includes(slot);
      if(p.opponent!==isEnemy||(isEnemy&&party.waves.some(w=>(w.members??[w]).some(member=>member.enemy.some(m=>m.id===p.id)&&member.model!==p.enemyModel))))throw Error('技能包施放方与出战配置不符 '+p.id);
      if(isEnemy){graphLevels.set(p.id,1);continue;}
      const impacts=p.graphs.find(g=>g.key===p.entry).nodes.filter(n=>n.op==='FormulaImpact');
      const match=n=>n.levels.find(row=>{
        const fields=Object.fromEntries(row.fields.map(f=>[f.key,f.value]));
        if(fields['source.advance']!==undefined)return fields['source.advance']===slot.advance&&fields['source.level']===slot.level;
        return slot.advance===1&&slot.level===0&&row.level===1;
      });
      const levels=impacts.map(n=>match(n)?.level);
      if(levels.some(v=>v===undefined||v!==levels[0]))throw Error('工作台待导出对应阶级 '+p.name);
      graphLevels.set(p.id,levels[0]??1);
    }
  }
  const sceneKey=party?.scene??encounter;
  const inRealm=encounter==='thunderGlen'&&sceneKey==='secretCavern';
  const minePatrol=autoCast&&biome==='mine';
  const mineScene={view:[0,0],center:[0,0],floor:0,phase:'combat',forks:[]};
  const sceneMode=inRealm||minePatrol?'secretCavern':/^tower(?:[1-9]|1[0-9]|20)$/.test(sceneKey)||sceneKey==='towerHall'?'towerHall':
    ['escortRoad','rearCart','idleCart'].includes(sceneKey)?'escortRoad':'clouds';
  const isGroundScene=sceneMode!=='clouds',onRoad=sceneMode==='escortRoad';
  const convoy=onRoad&&(autoCast||party?.escort?.invincible);
  const timeLimit=party?.escort?.timeLimit??(convoy&&!autoCast?90:null);
  const marchDuration=1.5,marchSpeed=4.1,marchAccel=.24,marchBrake=.30,poseBlend=.15;
  // Integral of a smoothstep ramp, expressed in seconds at full speed.
  const rampIntegral=x=>x*x*x*(1-x/2);
  const marchTravel=marchDuration-(marchAccel+marchBrake)/2;
  function marchDistance(age){
    if(age<marchAccel)return marchAccel*rampIntegral(age/marchAccel);
    const remaining=marchDuration-age;
    if(remaining<marchBrake)return marchTravel-marchBrake*rampIntegral(remaining/marchBrake);
    return age-marchAccel/2;
  }
  let realm;
  const camera=makeBattleCamera(inRealm?54:onRoad?36:isGroundScene?31:38,inRealm ? .18 : formal ? .09 : 0,
    inRealm?20:onRoad?16:isGroundScene?13:0,onRoad?24:0);
  if(inRealm){
    const {resize,matrix}=camera;
    const base=new Float32Array(matrix);
    camera.resize=(aspect,span)=>{
      matrix.set(base);resize(aspect,span);
      const [x,z]=realm.status.view;
      for(let i=0;i<4;i++)matrix[12+i]-=x*matrix[i]+z*matrix[8+i];
    };
    camera.project=([x,y,z])=>{
      const w=x*matrix[3]+y*matrix[7]+z*matrix[11]+matrix[15];
      return [(x*matrix[0]+z*matrix[8]+matrix[12])/w,
        (x*matrix[1]+y*matrix[5]+z*matrix[9]+matrix[13])/w];
    };
    camera.depth=([x,y,z])=>(x*matrix[2]+y*matrix[6]+z*matrix[10]+matrix[14])*camera.scaleAt([x,y,z]);
    camera.scaleAt=([x,y,z])=>1/(x*matrix[3]+y*matrix[7]+z*matrix[11]+matrix[15]);
  }
  document.body.dataset.sceneMode=sceneMode;
  if(onRoad)canvas.setAttribute('aria-label','山道护运战斗');
  if(inRealm)canvas.setAttribute('aria-label','雷云秘境三维石窟');
  let scrollZ=0,marchStartScrollZ=0,sceneReady=false,roadPhase='ready',marchAt=0,roadPoseAt=0;
  let openingCast=null;
  function setRoadPhase(phase){
    roadPhase=phase;
    if(phase==='marching'||phase==='fighting')roadPoseAt=time;
    document.body.dataset.roadPhase=phase;
  }
  const art=window.localBattleArt,gl=canvas.getContext('webgl',{alpha:false,antialias:true});if(!gl)throw Error('设备无法建立 H5 图形上下文');
  const effects=new Map(),requests=new Map();
  const keyFor=(key,reversed)=>key+(reversed?'-back':'-front');
  function loadFx(key,reverse){
    if(!key)return;
    const k=keyFor(key,reverse);
    if(requests.has(k))return requests.get(k);
    const task=loadScript('battle-art/effects/'+encodeURIComponent(k)+'.js').then(async()=>{
      const info=window.localBattleSheets[k];
      if(!info.light)throw Error('粒子图集需要重新烘焙 '+k);
      const [coverage,radiance]=await Promise.all([info.image,info.light].map(url=>texture(gl,url,false,false)));
      effects.set(k,{...info,coverage,radiance});
    }).catch(error=>{
      effects.set(k,null);
      send({kind:'visualWarning',effect:k,text:error.message});
    });
    requests.set(k,task);
    return task;
  }
  async function loadActor(binding,path=window.localBattleGlbFiles?.[binding]){
    if(!path)throw Error('未配置角色 GLB '+binding);
    if(location.protocol==='file:'){
      await loadScript('battle-art/'+path+'.js');
      const encoded=window.localBattleGlbs?.[binding];
      if(!encoded)throw Error('缺少角色 GLB 数据 '+binding);
      delete window.localBattleGlbs[binding];
      const raw=atob(encoded),data=new Uint8Array(raw.length);
      for(let i=0;i<raw.length;i++)data[i]=raw.charCodeAt(i);
      return loadBattleGlb(data.buffer,gl);
    }
    const response=await fetch('battle-art/'+path);
    if(!response.ok)throw Error('无法读取角色 GLB '+path);
    return loadBattleGlb(await response.arrayBuffer(),gl);
  }
  const rigFiles=new Map(window.localBattleActors.opponents.map(entry=>[entry.model,entry]));
  const rigs=new Map([['player',await loadActor('localSwordsman')]]);
  for(const model of new Set([...packages.map(p=>p.enemyModel),...(party?.waves??[]).flatMap(w=>(w.members??[w]).map(member=>member.model))].filter(Boolean))){
    const entry=rigFiles.get(model);if(!entry)throw Error('未配置角色模型 '+model);
    rigs.set(model,await loadActor(entry.binding));
  }
  let companionRig;
  if(training.ally && Object.hasOwn(trainingRules.companions,training.ally)){
    const binding='pet-'+training.ally;
    companionRig=await loadActor(binding,'actors/'+binding+'.glb');
  }
  const program=makeProgram(gl,`
    attribute vec3 pos;attribute vec2 coords;uniform float size;uniform vec2 facing;uniform vec3 origin;uniform mat4 clipFromWorld;varying vec2 uv;
    void main(){vec3 p=pos*size;p.xz=vec2(p.x*facing.y+p.z*facing.x,p.z*facing.y-p.x*facing.x);
      gl_Position=clipFromWorld*vec4(p+origin,1.);
      uv=coords/4096.;}`,`uniform sampler2D tex;uniform float cutoff,brightness;varying vec2 uv;
      void main(){vec4 c=texture2D(tex,uv);if(c.a<cutoff)discard;gl_FragColor=vec4(c.rgb*brightness,1.);}`,['pos','coords']);
  const uniform=Object.fromEntries(['origin','facing','size','cutoff','brightness','clipFromWorld'].map(k=>[k,gl.getUniformLocation(program,k)]));
  const amber=['yard','duel','pathTrial','rearCart','stonePass','tower1','tower2','tower3','mountainHunt','idleCart'];
  const thunder=['thunderGlen','hiddenFerry','idleHidden'];
  const clouds=isGroundScene?null:await makeBattleClouds(gl,art,autoCast?'celadon':party?.clouds??(thunder.includes(encounter)?'thunder':amber.includes(encounter)?'amber':'celadon'));
  const ground=isGroundScene?makeBattleScene(gl,sceneMode,Number(encounter?.slice(5))||1,party?.escortLevel??1,()=>{if(sceneReady&&!begun)draw();},autoCast):null;
  const cavernFog=inRealm?await makeCavernFog(gl,art):null;
  const needsFlyingTarget=formal
    ?party.waves.some(w=>!w.members&&!w.model)
    :packages.some(p=>!p.enemyModel);
  let flyingRig;
  if(needsFlyingTarget){
    flyingRig=await loadActor('localFlyingTarget');
  }
  const presentation=makeBattlePresentation(gl),drawParticle=makeParticleRenderer(gl,presentation);
  const drawWard=training.ally||training.bead||party?.escort||inRealm?makeWardRenderer(gl):null;
  const packageFx=new Map();
  function preloadPackageFx(p){
    if(packageFx.has(p.id))return packageFx.get(p.id);
    const rig=rigs.get(p.opponent?p.enemyModel:'player');
    const tasks=p.graphs.flatMap(g=>g.nodes.flatMap(n=>{
      if(n.op==='Projectile')return [loadFx(n.fx,p.opponent),loadFx(n.trail,p.opponent),loadFx(n.impact,false)];
      if(n.op==='Effect'){
        if(g.selections?.some(rule=>rule.node===n.id))return [loadFx(n.fx,false),loadFx(n.fx,true)];
        if(!rig?.parts.some(part=>part.p.attachment===n.fx&&part.p.bone===n.bone))
          return [loadFx(n.fx,p.opponent!==n.onTarget)];
      }
      return [];
    }));
    const ready=Promise.all(tasks);
    packageFx.set(p.id,ready);
    return ready;
  }
  for(const p of packages){
    const rig=rigs.get(p.opponent?p.enemyModel:'player');
    for(const g of p.graphs)for(const n of g.nodes){
      if(n.op==='Animation'&&!rig?.clips.has(n.motionAsset||n.motion))
        throw Error('角色 GLB 缺少动作 '+n.motion);
    }
  }
  const activeIds=new Set(formal?[...party.player,...party.enemy].map(slot=>slot.id):ids.map(Number));
  await Promise.all(packages.filter(p=>activeIds.has(p.id)).map(preloadPackageFx));
  const headLayer=document.querySelector('.duel-heads');
  const distance=inRealm?8:Math.min(20,Math.max(2,Number(params.get('distance')||8))),level=Math.max(1,Number(params.get('level')||1));
  const hero={id:'player',name:'男角色 001',rig:rigs.get('player'),position:onRoad?[-1.25,0,-.25]:[0,0,-distance/2],forward:[0,0,1],hurtCenter:[0,1,0],hurtSize:[.85,1.95,.8],layer:0,tags:['Player']};
  const targetLimit=formal||packages.some(p=>p.opponent||p.enemyModel)?1:Math.max(1,...packages.map(p=>p.targetLimit));
  const targetCount=Math.max(1,Math.min(targetLimit,Number.parseInt(params.get('targets'),10)||targetLimit));
  const previewFormation=Array.from({length:targetCount},(_,i)=>({x:targetCount===1?0:3*i/(targetCount-1)-1.5,z:0}));
  const targetLetter=i=>String.fromCharCode(65+i);
  const waves=party?.waves??[{}];
  let enemyCount=0;
  const groups=waves.map(wave=>{
    const formation=wave.members?.map((_,i)=>({x:2*i-(wave.members.length-1),z:0}))??wave.flock?.formation??previewFormation;
    return formation.map((slot,index)=>{
      const home=[slot.x,0,distance/2+slot.z],spec=wave.members?.[index]??wave;
      const rig=rigs.get(spec.model),maxGroundHeight=onRoad?2.45:2.75;
      const autoSize=isGroundScene&&rig?.height>maxGroundHeight?maxGroundHeight/rig.height:1;
      const roadX=formation.length===1?-.55:-1.4+1.85*index/(formation.length-1);
      return {id:'EnemyBot'+String(++enemyCount).padStart(2,'0'),name:spec.name||spec.model||spec.flock?.name||(targetCount>1?'小雕 '+targetLetter(index):'小雕'),
        spec,roadX,marchTargetZ:null,model:spec.model,rig,size:spec.size??autoSize,slam:spec.slam,firstDive:slot.firstDive,home,position:[...home],forward:[0,0,-1],
        hurtCenter:[0,spec.slam?1.15:1,0],hurtSize:spec.slam?[1.9,2.3,1.25]:[1.15,1.4,1.25],layer:0,tags:['Enemy']};
    });
  });
  const ally=companionRig?{id:'companion',name:trainingRules.companions[training.ally],rig:companionRig,size:1,
    position:onRoad?[-2.05,0,-.85]:[-1.65,0,hero.position[2]-.65],forward:[0,0,1],hurtCenter:[0,.9,0],hurtSize:[.75,1.6,.7],layer:0,tags:['Player']}:null;
  const actors=[hero,...groups.flat(),...(ally?[ally]:[])];
  const units=window.localBattleTagLibrary?.units||[];
  const unitTemplates=new Map(units.map(u=>[u.uid,u]));
  const modelTemplates=new Map(units.flatMap(u=>(u.models||[]).map(model=>[model,u])));
  let waveIndex=0,round=1,nextWaveAt=null,enemies=groups[0],enemy=enemies[0],flock=waves[0].flock;
  const heads=[];
  let statusBottom=0;
  if(formal){
    const template=headLayer.children[1];
    heads.push(headLayer.children[0]);template.remove();
    for(const [i,wave] of waves.entries()){
      groups[i].forEach((actor,j)=>{
        const head=template.cloneNode(true);
        if(wave.flock)head.className='duel-head player-head flock-head';
        head.querySelector('.head-name').textContent=actor.name;
        head.setAttribute('aria-label',actor.name+(wave.flock?' '+(j+1):'')+' 生命');
        heads.push(head);headLayer.append(head);
      });
    }
    if(ally){
      const head=heads[0].cloneNode(true);head.querySelector('.head-name').textContent=ally.name;
      head.setAttribute('aria-label',ally.name+' 生命');heads.push(head);headLayer.append(head);
    }
    for(const [i,actor] of actors.entries()){
      actor.head=heads[i];
      actor.castTip=document.createElement('span');actor.castTip.className='world-cast-tip';actor.castTip.hidden=true;
      headLayer.append(actor.castTip);
    }
    headLayer.hidden=false;document.body.classList.add('world-duel');
  }
  let begun=false,ended=false,current,span,time=0,last=null,frame=0,particles=[],numbers=[],attachments=[],runtimes,casts=new Map(),buffs=new Set();
  const lastDamageSegment=new Map();
  for(const pkg of packages){
    const segments=pkg.graphs.flatMap(graph=>graph.nodes.filter(n=>n.op==='FormulaImpact').map(n=>{
      const repeats=n.type===0?1:n.type===1?n.count:1+Math.floor(n.duration/Math.max(.01,n.interval));
      return [n.segment,n.segment+repeats-1];
    }));
    if(!segments.length)continue;
    const last=Math.max(...segments.map(([,end])=>end));
    if(segments.some(([start])=>start<last))lastDamageSegment.set(pkg.id,last);
  }
  const nextDamageLabel=new Map();
  const numberStyles={
    heal:{size:34,fill:'#bbffc3',stroke:'#153626',pop:1.35},
    normal:{size:36,fill:'#ffeaa8',stroke:'#2b1608',pop:1.38},
    heavy:{size:44,fill:'#ffcc4d',stroke:'#5e1408',pop:1.52},
    dot:{size:32,fill:'#ff9e5e',stroke:'#2d1226',pop:1.38},
    ward:{size:30,fill:'#aef6ff',stroke:'#0e2c33',pop:1.38}
  };
  const displayAmount=value=>Number(value<.01?value.toPrecision(2):value.toFixed(2));
  function floatNumber(actor,start,style,text){
    const slot=nextDamageLabel.get(actor)??0;
    nextDamageLabel.set(actor,(slot+1)%8);
    numbers=numbers.filter(n=>n.actor!==actor||n.slot!==slot);
    numbers.push({actor,slot,start,style,text});
  }
  function samplePose(clip,age){
    return {clip,age:Math.min(clip.duration,Math.max(0,age))};
  }
  function smoothWeight(value){
    const x=Math.max(0,Math.min(1,value));
    return x*x*(3-2*x);
  }
  function pose(actor,t){
    const rig=actor.rig,motion=actor.motion,idle=rig.clips.get((isGroundScene&&rig.groundIdle)||rig.idle);
    const friendly=actor===hero||actor===ally;
    const realmRun=inRealm&&friendly&&actor.realmStride!=null;
    const approaching=realmRun||onRoad&&(convoy?roadPhase==='marching':
      actor.marchTargetZ!=null&&actor.position[2]>actor.marchTargetZ);
    const walk=(onRoad||realmRun)&&(rig.clips.get(rig.run)||[...rig.clips.values()].find(c=>/@(?:run|walk)/i.test(c.name)));
    const loop=(clip,age)=>samplePose(clip,Math.max(0,age)%clip.duration);
    const idleFrame=loop(idle,t);
    let runFrame={...loop(walk||idle,t),stridePhase:walk?null:t*13};
    if(convoy||realmRun){
      const distance=realmRun?actor.realmStride:friendly?scrollZ-marchStartScrollZ:actor.roadRunDist;
      const stride=actor.hopStride??(rig.escortStride||2.1)*(actor.size??1);
      const cycle=distance/stride;
      const frame=loop(walk||idle,cycle*(walk||idle).duration);
      runFrame={...frame,time:frame.age,escortCycle:cycle,escortStrideOverride:actor.hopStride/(actor.size??1)||undefined};
    }
    let rest={time:t,...(approaching?runFrame:idleFrame),grounded:isGroundScene,
      escortGround:convoy&&friendly};
    if(convoy&&roadPhase==='fighting'&&t-roadPoseAt<poseBlend){
      const weight=smoothWeight((t-roadPoseAt)/poseBlend);
      rest={...rest,from:runFrame,weight,escortSettle:weight,escortCycle:runFrame.escortCycle,
        escortStrideOverride:runFrame.escortStrideOverride};
    }
    if(actor.deathAt!=null&&rig.death)return {...samplePose(rig.clips.get(rig.death),t-actor.deathAt),time:t,grounded:isGroundScene};
    const clip=rig.clips.get(motion?.name),age=t-(motion?.start||0);
    if((convoy&&approaching)||!clip||age>=clip.duration)return rest;
    let sample={...samplePose(clip,age),time:t,grounded:isGroundScene};
    if(actor!==hero)return sample;
    const entry=Math.min(poseBlend,clip.duration/2),exit=Math.min(poseBlend,clip.duration/2);
    const entryAge=t-(motion.blendStart??motion.start);
    if(entryAge<entry)sample={...sample,from:motion.previous??rest,weight:smoothWeight(entryAge/entry)};
    if(age>clip.duration-exit)sample={...rest,from:sample,weight:smoothWeight((age-clip.duration+exit)/exit)};
    return sample;
  }
  for(const actor of actors)actor.anchor=(bone,t)=>{
    let sample;
    if(actor.rig){
      const frame=pose(actor,t);
      sample=actor.rig.gltf.anchor(bone,frame.clip,frame.age,frame);
    }
    const [x,y,z]=actor.position,[fx,,fz]=actor.forward;
    return sample?[x+fz*sample.x+fx*sample.z,y+sample.y,z+fz*sample.z-fx*sample.x]:[x,y+(bone==='vfx_p_hit'?1.1:0),z];
  };
  const point=(actor,y)=>[actor.position[0],actor.position[1]+y,actor.position[2]];
  const modelTop=actor=>actor.rig?actor.rig.height*(actor.size??1):actor.hurtCenter[1]+actor.hurtSize[1]/2;
  function project(p){
    const [x,y]=camera.project(p);
    return [(1+x)*overlay.width/2,(1-y)*overlay.height/2];
  }
  // Place the nearest bars first. Use the actual DOM size so clamping also works after rotation.
  function updateHead(actor,occupied,topLimit){
    const element=actor.head;
    const anchor=camera.project(point(actor,modelTop(actor)+.08));
    if(actor.headSizeAt!==canvas.width||actor.headHeightAt!==canvas.height){
      const rect=element.getBoundingClientRect();
      actor.headWidth=rect.width/canvas.clientWidth;actor.headHeight=rect.height/canvas.clientHeight;
      actor.headSizeAt=canvas.width;actor.headHeightAt=canvas.height;
    }
    const w=actor.headWidth,h=actor.headHeight,gap=.004;
    const x=Math.max(w/2,Math.min(1-w/2,(anchor[0]+1)/2));
    const minBottom=h+Math.max(gap,topLimit);
    const wanted=Math.max(minBottom,Math.min(1-gap,(1-anchor[1])/2));
    const neighbors=occupied.filter(r=>Math.abs(r.x-x)<(r.w+w)/2+gap);
    let bottom=wanted;
    for(const r of neighbors.sort((a,b)=>b.bottom-a.bottom)){
      if(bottom>r.bottom-r.h-gap&&bottom-h<r.bottom+gap)bottom=r.bottom-r.h-gap;
    }
    if(bottom<minBottom){
      bottom=wanted;
      for(const r of neighbors.reverse()){
        if(bottom>r.bottom-r.h-gap&&bottom-h<r.bottom+gap)bottom=r.bottom+gap+h;
      }
    }
    occupied.push({x,w,h,bottom});
    const left=(100*x).toFixed(3)+'%',top=(100*bottom).toFixed(3)+'%';
    if(element.style.left!==left)element.style.left=left;
    if(element.style.top!==top)element.style.top=top;
    const tip=actor.castTip;
    tip.hidden=!(time<actor.tipUntil);
    if(!tip.hidden){
      const center=camera.project(point(actor,actor.hurtCenter[1]));
      const side=actor===hero||actor===ally?-.18:.18;
      tip.style.left=(100*Math.max(.035,Math.min(.965,(1+center[0])/2+side)))+'%';
      tip.style.top=(100*(1-center[1])/2)+'%';
    }
    const shield=actor===enemy&&escort?.shieldOpened&&party.escort.shield>0
      ?Math.max(0,Math.min(1,escort.shield/party.escort.shield)):0;
    element.style.setProperty('--shield-missing',(100-100*shield)+'%');
    const hp=actor.stats.chp;
    if(Number(element.getAttribute('aria-valuenow'))!==hp||!element.hasAttribute('aria-valuenow')){
      element.setAttribute('aria-valuenow',hp);
      element.style.setProperty('--missing',(100-100*Math.max(0,Math.min(1,hp/actor.maxHp)))+'%');
    }
  }
  // The two atlases were baked facing world +Z and -Z. Rotate each projected
  // projectile around its own anchor, in screen pixels so portrait aspect is preserved.
  function shotHeading(shot,at,reverse){
    const a=project(at),b=project(shot.end);
    const sign=reverse?-1:1,dx=(b[0]-a[0])*sign,dy=(a[1]-b[1])*sign;
    const length=Math.hypot(dx,dy);
    return length>.001?[dx/length,dy/length]:shot.lastHeading;
  }
  function stamp(key,age,p,scale=1,loop=false,heading,shot){
    const fx=effects.get(key);if(!fx||age<0)return;
    let i=Math.floor(age*fx.rate+1e-6);if(loop)i%=fx.count;else if(i>=fx.count)return;
    const perspective=camera.scaleAt?.(p)??1;
    const [x,y]=project(p),side=overlay.height*fx.metres/(2*span)*scale*perspective;
    const clipDepth=camera.depth(p);
    let bendAt;
    if(heading&&fx.bakedFlightSpeed>0&&shot&&!shot.contact&&(shot.n.trajectory===1||shot.n.trajectory===2)){
      const sign=shot.caster===hero?1:-1,origin=camera.project(p);
      const projectedSpeed=sign*fx.bakedFlightSpeed*camera.matrix[9];
      // In the moving Unity bake, each row behind the bolt represents an earlier
      // point on a straight flight. Place it back on this shot's authored path.
      bendAt=row=>{
        const seconds=Math.min(time-shot.legStart,-(row-.5)*fx.metres/(span*projectedSpeed));
        if(seconds<=0)return [0,0];
        const previous=camera.project(shot.position(time-seconds)),dy=-seconds*projectedSpeed;
        return [previous[0]-origin[0]-dy*heading[0]*overlay.height/overlay.width,previous[1]-origin[1]-dy*heading[1]];
      };
    }
    drawParticle(fx,i,2*x/overlay.width-1,1-2*y/overlay.height,2*side/overlay.width,2*side/overlay.height,clipDepth,camera.depthScale*fx.metres*scale*perspective**2,heading,bendAt);
  }
  function record(pkg,e,source=pkg.opponent?enemy:hero){
    const t=e.time,name=e.kind,recipient=actors.find(a=>a.id===e.target)||(pkg.opponent?hero:enemy);
    keepPatrolAlive();
    if(inRealm&&hero.stats.chp<=0&&realm.relics.turtleArmor&&!realmRevived){
      realmRevived=true;hero.stats.chp=hero.maxHp*.25;hero.deathAt=null;
      wards.set(hero,time+1.2);
      floatNumber(hero,time,'heal','玄龟回生 +'+displayAmount(hero.stats.chp));
    }
    if(name==='signal'){
      for(const change of cooldowns.apply(recipient,e.name,e.value,t)){
        send({kind:'cooldown',actor:recipient.id,skillId:change.id,remaining:change.remaining});
      }
    }
    if(name==='flash')e.actor.flashUntil=t+e.duration;
    if(name==='animation'){
      const clips=e.actor.rig?.clips, key=clips?.has(e.motionAsset)?e.motionAsset:e.motion;
      const clip=clips?.get(key);
      if(clip){
        const previous=e.actor===hero?pose(e.actor,time):undefined;
        e.actor.motion={name:key,start:t,blendStart:time,previous};
      }
      else send({kind:'visualWarning',text:e.actor.name+' 缺少可播放的动作 '+e.motion});
      if(formal&&clip&&e.actor===source&&source.tipUntil>t)source.tipUntil=t+clip.duration;
    }
    if(name==='effect'){
      if(e.actor.rig?.parts.some(part=>part.p.attachment===e.effect&&part.p.bone===e.bone))
        attachments.push({actor:e.actor,bone:e.bone,key:e.effect,end:t+e.duration});
      else particles.push({key:keyFor(e.effect,e.actor!==hero),start:t,p:e.point,owner:e.follow?e.actor:null,bone:e.bone,
        scale:1,end:e.duration>0?t+e.duration:null});
    }
    if(name==='contact'&&e.shot){
      const n=e.shot.n;
      if(n.impact)particles.push({key:keyFor(n.impact,false),start:t,p:e.point,scale:n.impactScale});
    }
    if(name==='projectileEnd'&&e.shot){
      const n=e.shot.n,reverse=e.shot.caster!==hero;
      if(n.trail&&n.trailSeconds>0)particles.push({key:keyFor(n.trail,reverse),start:e.shot.born,p:e.point,scale:1,end:t+n.trailSeconds,heading:shotHeading(e.shot,e.point,reverse)});
    }
    if(name==='statusStart')buffs.add(e.status);if(name==='statusEnd')buffs.delete(e.status);
    const finisher=name==='hit'&&(recipient.finisher||lastDamageSegment.has(pkg.id)&&e.segment===lastDamageSegment.get(pkg.id));
    if(name==='hit')recipient.finisher=false;
    if((name==='hit'||(name==='statusTick'&&e.attribute==='chp'))&&e.loss>0){
      const style=name==='statusTick'?'dot':e.loss>=12||finisher?'heavy':'normal';
      floatNumber(recipient,t,style,(e.relic?'雷殛 -':style==='dot'?'灼烧 -':'-')+displayAmount(e.loss));
    }
    const data={kind:name,skillId:pkg.id,node:e.node,sourceNode:e.sourceNode,projectileNode:e.projectileNode,cast:e.cast,time:t,elapsed:e.elapsed,
      frameSeconds:time-(t-e.elapsed),text:name==='cast'?pkg.name:(e.target||''),motion:e.motion,effect:e.effect||e.shot?.n.fx,bone:e.bone,
      impact:e.shot?.n.impact,target:e.target,attribute:e.attribute,actor:e.actor?.id||source.id,enemyModel:waves[waveIndex].members?(pkg.opponent?source.name:recipient.name):enemy.name,
      segment:e.segment||0,loss:e.loss||0,shield:e.shield||0,casterHp:source.stats.chp,targetHp:recipient.stats.chp,targetStates:[...buffs].join('、')};
    if(party?.practice&&source===hero&&name==='cast'&&practiceImpactAt!==null){
      const seconds=t-practiceImpactAt;
      practiceImpactAt=null;
      trainingLog('practiceResume','云流冲击后 '+seconds.toFixed(2)+' 秒，基础剑法实际出手',seconds);
    }
    if(party?.practice&&name==='hit'&&source===hero&&e.loss>0&&!practiceHit){
      practiceHit=true;trainingLog('practiceHit','基础剑法首次命中木人，实际扣血 '+Number(e.loss.toFixed(2))+' 点',e.loss);
    }
    if(name==='flash')data.duration=e.duration;
    if(name==='cast'&&formal){
      source.castTip.textContent=pkg.name;source.tipUntil=t+(e.duration??1.5);
      data.duration=e.duration;
      const [x,y]=project(point(source,source.hurtCenter[1]));
      data.hudPoint=[100*x/overlay.width,100*y/overlay.height];
    }
    if(['launch','contact','hit','miss','evade','statusTick'].includes(name)){
      const li=document.createElement('li'),label={launch:'发射',contact:'碰撞',hit:'命中',miss:'落空',evade:'未命中',statusTick:e.status==='burn'?'灼烧':e.status}[name];
      li.textContent=e.elapsed.toFixed(3)+' 秒 · '+(e.sourceNode?e.sourceNode+' → ':'')+e.node+' · '+label+
        (['hit','statusTick'].includes(name)?'　'+(targetCount>1?targetLetter(enemies.indexOf(recipient))+' ':'')+'扣血 '+e.loss+'，剩余 '+recipient.stats.chp:'');
      const events=$('events');
      events.append(li);
      if(party?.endless&&events.childElementCount>64)events.firstElementChild.remove();
    }
    canvas.dispatchEvent(new CustomEvent('skill-readout',{detail:data,bubbles:true}));send(data);
    if(formal&&(name==='hit'||(name==='statusTick'&&e.attribute==='chp'))&&e.loss>0&&
      recipient.stats.chp<=0&&!recipient.deathRecorded&&enemies.includes(recipient)){
      recipient.deathRecorded=true;
      if(recipient.rig?.death&&!recipient.slam&&!party.practice){
        recipient.deathAt=time;
        for(const move of recipient.spec.enemy){
          const cast=casts.get(recipient.id+':'+move.id);
          if(cast)runtimes.get(move.id).interrupt(cast);
        }
      }
      if(convoy)showEscort();
      if(party.endless)send({kind:'enemyDefeated',actor:recipient.id,enemy:recipient.name,round,wave:waveIndex+1,time});
    }
    if(inRealm&&hero.stats.chp<=0){realm.settle(false);return;}
    if(formal&&!inRealm&&!ended&&(hero.stats.chp<=0||(!party.endless&&waveIndex===waves.length-1&&enemies.every(actor=>actor.stats.chp<=0&&actor.deathAt==null)))){
      ended=true;send({kind:'battleEnd',winner:hero.stats.chp>0?'player':'enemy'});
    }
  }
  function keepPatrolAlive(){
    if(!autoCast)return;
    hero.stats.chp=Math.max(hero.maxHp*.38,hero.stats.chp);
    if(ally)ally.stats.chp=Math.max(ally.maxHp*.38,ally.stats.chp);
  }
  function brightness(actor){return time<actor.flashUntil?2:1;}
  function drawRig(actor,rig=actor.rig,sample=pose(actor,time),facing=actor.forward){
    const approaching=!convoy&&actor.marchTargetZ!=null&&actor.position[2]>actor.marchTargetZ;
    const origin=approaching?[actor.position[0],actor.position[1]+.09*Math.abs(Math.sin(time*9)),actor.position[2]]:actor.position;
    gl.uniform3fv(uniform.origin,origin);
    gl.uniform1f(uniform.brightness,brightness(actor));
    gl.uniform2f(uniform.facing,facing[0],facing[2]);
    rig.gltf.pose(sample.clip,sample.age,sample);
    gl.uniform1f(uniform.size,actor.size??1);
    for(const part of rig.parts){
      if(isGroundScene&&part.isMount)continue;
      if(part.p.attachment&&!attachments.some(a=>a.actor===actor&&a.key===part.p.attachment&&a.bone===part.p.bone))continue;
      const vertices=rig.gltf.vertices(part);
      gl.bindBuffer(gl.ARRAY_BUFFER,part.vertex);gl.bufferData(gl.ARRAY_BUFFER,vertices,gl.DYNAMIC_DRAW);
      gl.enableVertexAttribArray(0);gl.vertexAttribPointer(0,3,gl.FLOAT,false,0,0);
      gl.bindBuffer(gl.ARRAY_BUFFER,part.uv);gl.enableVertexAttribArray(1);gl.vertexAttribPointer(1,2,gl.SHORT,false,0,0);
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,part.index);bindTexture(gl,0,part.tex);gl.uniform1f(uniform.cutoff,Math.max(.01,part.p.cutoff));
      gl.drawElements(gl.TRIANGLES,part.count,part.indexType??gl.UNSIGNED_SHORT,0);
    }
  }
  function draw(){
    const w=Math.max(1,Math.round(canvas.clientWidth*Math.min(devicePixelRatio,1.5))),h=Math.max(1,Math.round(canvas.clientHeight*Math.min(devicePixelRatio,1.5)));
    if(canvas.width!==w||canvas.height!==h){canvas.width=overlay.width=w;canvas.height=overlay.height=h;}
    camera.resize(w/h,span);presentation.begin(w,h);
    if(ground){gl.depthMask(true);gl.clearColor(...(minePatrol?[.12,.15,.21,1]:inRealm?[.34,.37,.42,1]:[.50,.49,.43,1]));}
    gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);
    if(ground)ground(camera.matrix,time,scrollZ,[hero,...(ally?.stats.chp>0?[ally]:[]),...enemies.filter(actor=>actor.stats.chp>0)],minePatrol?mineScene:realm?.status);
    else clouds(time,w/h);
    gl.enable(gl.DEPTH_TEST);gl.depthFunc(gl.LESS);gl.useProgram(program);gl.uniformMatrix4fv(uniform.clipFromWorld,false,camera.matrix);
    for(let i=2;i<4;i++)gl.disableVertexAttribArray(i);
    if(flyingRig){
      const clip=flyingRig.clips.get(flyingRig.idle);
      for(const [i,actor] of enemies.entries()){
        if(actor.rig||(formal&&actor.stats.chp<=0))continue;
        const age=time+(flock?i*.43:0);
        drawRig(actor,flyingRig,samplePose(clip,age%clip.duration),[0,0,1]);
      }
    }
    attachments=attachments.filter(a=>a.end>time);drawRig(hero);
    if(ally&&ally.stats.chp>0)drawRig(ally);
    for(const actor of enemies)if(actor.rig)drawRig(actor);
    if(cavernFog){
      const view=realm.status.view;
      const [vx,vz]=view,[tx,ty,tz]=camera.towardEye;
      cavernFog.draw(camera.matrix,time,view,[vx+tx*20,1.05+ty*20,vz+tz*20]);
    }
    presentation.particles();ctx.clearRect(0,0,w,h);
    if(thunderStrike&&time<thunderStrike.until){
      const [x,y]=project(thunderStrike.at),strength=(thunderStrike.until-time)/.34;
      ctx.save();
      ctx.globalAlpha=Math.min(1,strength*1.6);
      ctx.shadowColor='#a27cff';ctx.shadowBlur=18;
      ctx.strokeStyle='#e4ceff';ctx.lineWidth=3.4;
      ctx.beginPath();ctx.moveTo(x-w*.06,y-h*.34);
      ctx.lineTo(x+w*.035,y-h*.23);ctx.lineTo(x-w*.027,y-h*.17);
      ctx.lineTo(x+w*.018,y-h*.088);ctx.lineTo(x,y);ctx.stroke();
      ctx.restore();
    }
    if(autoCast&&speedRate===2.5){
      const [x,y]=project(point(hero,1)),radius=h*.20,glow=ctx.createRadialGradient(x,y,radius*.45,x,y,radius);
      glow.addColorStop(0,'#ffc96600');glow.addColorStop(.74,'#ffd78190');glow.addColorStop(1,'#ffb62c00');
      ctx.fillStyle=glow;ctx.fillRect(x-radius,y-radius,2*radius,2*radius);
    }
    particles=particles.filter(f=>{
      const fx=effects.get(f.key);
      // Late sheets start at the current age. Their export is capped at six seconds.
      return fx!==null&&time<(f.end??f.start+(fx?fx.count/fx.rate:6));
    });
    const transparent=particles.map(f=>({key:f.key,age:time-f.start,at:f.owner?f.owner.anchor(f.bone,time):f.p,scale:f.scale,heading:f.heading}));
    for(const rt of runtimes.values())for(const shot of rt.shots){
      const age=time-shot.born,rev=shot.caster!==hero;
      const at=shot.position(time);
      const heading=shotHeading(shot,at,rev);
      shot.lastHeading=heading;
      if(shot.n.trail)transparent.push({key:keyFor(shot.n.trail,rev),age,at,loop:true,heading,shot});
      transparent.push({key:keyFor(shot.n.fx,rev),age,at,loop:true,heading,shot});
    }
    for(const [actor,until] of wards){
      if(until<=time){wards.delete(actor);continue;}
      const height=modelTop(actor);
      const center=isGroundScene?Math.min(1.6,Math.max(.95,height*.52)):1.05;
      const wardScale=isGroundScene?Math.max(1,height/2.1):1;
      const at=point(actor,center);
      if(onRoad&&actor.size<1)at[2]-=.24;
      transparent.push({ward:Math.min(.8,(until-time)*1.7),at,wardScale});
    }
    for(const item of transparent)item.depth=camera.depth(item.at);
    transparent.sort((a,b)=>b.depth-a.depth);
    for(const item of transparent){
      presentation.transparentTarget(item.ward);
      if(item.ward)drawWard(camera,item.at,item.ward,item.wardScale);
      else stamp(item.key,item.age,item.at,item.scale,item.loop,item.heading,item.shot);
    }
    presentation.present();
    realm?.layout();
    if(formal){
      const visible=[];
      for(const actor of actors){
        actor.head.hidden=actor.active===false||actor.stats.chp<=0;
        if(actor.head.hidden)actor.castTip.hidden=true;
        else visible.push(actor);
      }
      visible.sort((a,b)=>camera.depth(a.position)-camera.depth(b.position));
      const topLimit=statusBottom>0?(statusBottom+20)/canvas.clientHeight:0;
      const occupied=[];for(const actor of visible)updateHead(actor,occupied,topLimit);
    }
    // Match the world-space canvas, lanes and fade in Unity's SkillDamageNumbers.
    numbers=numbers.filter(n=>time-n.start<.85);
    const unit=.012*h/(2*span);
    const impactAge=time-(enemy.slamImpactAt??-Infinity);
    if(impactAge<.32){
      const [x,y]=project(point(hero,.75)),progress=impactAge/.32;
      ctx.fillStyle='#ffdc9e';ctx.globalAlpha=.65*(1-progress);
      for(let i=0;i<9;i++){
        const angle=i*2.4,radius=(18+26*progress)*unit;
        ctx.beginPath();ctx.arc(x+Math.cos(angle)*radius,y+Math.sin(angle)*radius*.65-22*unit*progress,2.4*unit*(1-progress),0,Math.PI*2);ctx.fill();
      }
      ctx.globalAlpha=1;
    }
    for(const n of numbers){
      const height=isGroundScene?Math.min(2.35,Math.max(1.55,modelTop(n.actor)*.85)):1.9;
      const age=(time-n.start)/.85,[x,y]=project(point(n.actor,height));
      const lane=[0,-64,64][n.slot%3],screenX=x+lane*unit,screenY=y-age*58*unit;
      const style=numberStyles[n.style],pop=1+(style.pop-1)*(1-Math.min(1,(time-n.start)/.14))**2;
      ctx.font='bold '+style.size*unit*pop+'px Arial, sans-serif';ctx.textAlign='center';ctx.textBaseline='middle';
      ctx.lineWidth=3.6*unit*pop;ctx.strokeStyle=style.stroke;ctx.fillStyle=style.fill;
      const fade=Math.min(1,Math.max(0,(age-.48)/.52));
      ctx.globalAlpha=1-fade*fade*(3-2*fade);
      ctx.strokeText(n.text,screenX,screenY);ctx.fillText(n.text,screenX,screenY);
    }
    ctx.globalAlpha=1;
    if(time>=cueUntil)trainingCue.hidden=true;
    const target=current.opponent?hero:enemy;
    $('health').textContent=formal?[hero,...enemies].map(a=>(a===hero?'我方':a.name)+' '+a.stats.chp+' / '+a.maxHp).join('　'):
      targetCount>1?enemies.map((actor,i)=>targetLetter(i)+' '+actor.stats.chp+' / '+actor.maxHp).join('　'):target.name+'　'+target.stats.chp+' / '+target.maxHp;
  }
  // Each bird commits to its own dive. Damage is resolved once at contact;
  // the return leg neither hits again nor survives a kill on the approach.
  const trainingCue=$('training-cue');
  const allyImpact=packages.flatMap(p=>p.opponent?[]:p.graphs.find(g=>g.key===p.entry).nodes)
    .find(n=>n.op==='Projectile'&&n.impact&&effects.has(keyFor(n.impact,false)));
  const wards=new Map();
  let thunderCasts=0,thunderStrike,realmRevived=false;
  let escort,bodyCharged=false;
  const activePath=()=>training.lessonPath||(training.arts?.includes(training.mainPath)?training.mainPath:null);
  function showEscort(){
    const alive=convoy?enemies.filter(actor=>actor.stats.chp>0).length:0;
    const summary=convoy?`采髓护运·第${party.escortLevel}阶 ｜ 波次 ${waveIndex+1}/${waves.length} · 余怪 ${alive}`:undefined;
    if(convoy&&!embedded)$('escort-progress').textContent=summary+' · '+escort.remaining+'秒';
    send({kind:'escort',summary,label:party.escort.label,hp:escort.hp,maxHp:party.escort.hp,shield:escort.shield,shieldOpened:escort.shieldOpened,remaining:escort.remaining,path:activePath()});
  }
  function defendEnemy(actor,damage){
    if(damage<=0)return damage;
    const path=activePath();
    let advance=false,bonus=4;
    if(path==='sword'){
      actor.swordMarks++;
      if(actor.swordMarks===2){
        actor.swordMarks=0;advance=true;
        bonus+=training.swordQi??0;
        trainingLog('swordArt','归锋 · 剑印已满，收锋追加 '+bonus+' 点伤害',bonus);
      }else trainingLog('swordMark','留痕 · 剑印 1/2',1);
    }
    if(path==='body'&&bodyCharged){
      bodyCharged=false;advance=true;
      trainingLog('bodyArt','震岳 · 释放蓄劲，追加 4 点伤害',4);
    }
    if(advance){damage+=bonus;actor.finisher=true;}
    if(!escort||actor!==enemy||escort.shield<=0)return damage;
    if(training.rune&&!defenses.rune&&!party.fixedSkills){
      const shaved=Math.min(training.rune,escort.shield);
      defenses.rune=true;
      escort.shield-=shaved;
      trainingLog('swordRune','破势铭纹 · 削去 '+shaved+' 点云盾',shaved);
    }
    const absorption=advance?0:Math.min(damage,escort.shield);
    const spent=advance?escort.shield:absorption;
    if(spent>0)floatNumber(actor,time,'ward','护盾 -'+displayAmount(spent));
    escort.shield=advance?0:escort.shield-absorption;
    if(escort.shield<=0){wards.delete(actor);trainingLog('escortShield','云盾已破',0);}
    showEscort();
    return damage-absorption;
  }
  function strikeEscort(){
    if(activePath()==='body'){
      bodyCharged=true;
      trainingLog('bodyGuard',escort?'蓄劲 · 迎住震地，护住'+party.escort.label:'蓄劲 · 迎住震地',1);
      return;
    }
    if(escort)damageEscort(party.escort.strikeDamage,'震地冲击');
  }
  function damageEscort(amount,source){
    if(party.escort.invincible||!amount)return;
    const damage=Math.min(escort.hp,amount);
    escort.hp-=damage;
    trainingLog('cargoHit',party.escort.label+'受'+source+'，损失 '+damage+' 点耐久',damage);
    showEscort();
    if(escort.hp>0)return;
    ended=true;
    trainingLog('cargoLost',party.escort.label+'受损，护送失败',0);
    send({kind:'battleEnd',winner:'enemy'});
  }
  let cueUntil=0,defenses,recoverAt=0,gustDone=false,practiceHit=false,practiceImpactAt=null;
  function trainingLog(key,text,amount){
    send({kind:'training',key,text,amount,time});
    if(!embedded){trainingCue.textContent=text;trainingCue.hidden=false;cueUntil=time+1.25;}
  }
  function recoverFromImpact(){
    const base=training.breath ? .35:1,bonus=party?.fixedSkills?0:training.impactRecovery??0;
    const seconds=Math.max(.2,Math.round((base-bonus)*100)/100);
    recoverAt=time+seconds;
    if(party?.practice)practiceImpactAt=time;
    trainingLog('recovery',(training.breath?'行气诀':'平息云流')+' · 受冲击后 '+seconds+' 秒可再次出招',seconds);
  }
  function guardDamage(damage){
    if(inRealm)damage=realmWard(hero,damage);
    const gear=party?.fixedSkills?0:training.directReduction??0;
    const reduced=Math.min(Math.max(0,damage-1),(party?.directReduction??0)+gear);
    if(reduced>0){
      damage-=reduced;
      trainingLog('schoolGuard',(gear?'护具与羁绊':'体修羁绊')+' · 主角抵消 '+reduced+' 点直接伤害',reduced);
    }
    if(!ally||ally.stats.chp<=0||defenses.wards<=0||damage<=0)return damage;
    const blocked=Math.min(damage,training.ally==='adept'?3:5);
    ally.motion={name:'attack',start:time};defenses.wards--;wards.set(hero,time+.7);
    floatNumber(hero,time,'ward','抵消 '+displayAmount(blocked));
    trainingLog('allyWard',ally.name+'护持 · 本次为主角抵消 '+blocked+' 点伤害',blocked);
    return damage-blocked;
  }
  function realmWard(actor,damage){
    const blocked=Math.min(damage,actor.realmShield??0);
    if(blocked>0){
      actor.realmShield-=blocked;
      wards.set(actor,time+.55);
    }
    return damage-blocked;
  }
  const diveMove={name:'俯冲',opponent:true};
  function advanceDives(){
    const approach=.85,recover=1.05;
    for(const actor of enemies){
      if(ended||actor.stats.chp<=0)continue;
      if(!actor.dive&&time>=actor.nextDive){
        actor.nextDive=time+flock.diveInterval;
        if(defenses.seal<1+party.extraDiveBlocks&&training.arts?.includes('seal')){
          defenses.seal++;
          trainingLog('seal','镇行符 · 封住第 '+defenses.seal+' 次'+actor.name+'俯冲',defenses.seal);continue;
        }
        if(ally&&ally.stats.chp>0&&defenses.intercepts>0){
          defenses.intercepts--;
          ally.motion={name:'attack',start:time};
          if(allyImpact)particles.push({key:keyFor(allyImpact.impact,false),start:time,p:point(actor,1),scale:allyImpact.impactScale});
          trainingLog('intercept',ally.name+' · 截住第 '+(++defenses.intercepted)+' 次俯冲',defenses.intercepted);continue;
        }
        actor.dive={start:time,target:[...hero.position],hit:false};
        record(diveMove,{kind:'cast',time,elapsed:0,duration:approach,target:hero.id},actor);
      }
      const dive=actor.dive;
      if(!dive)continue;
      const elapsed=time-dive.start;
      const progress=elapsed<approach?elapsed/approach:Math.max(0,1-(elapsed-approach)/recover);
      const t=progress*progress*(3-2*progress);
      actor.position=actor.home.map((v,i)=>v+(dive.target[i]-v)*t);
      if(!dive.hit&&elapsed>=approach){
        dive.hit=true;
        const contact=hero.position.every((v,i)=>Math.abs(v-dive.target[i])<=(hero.hurtSize[i]+actor.hurtSize[i])/2);
        if(contact){
          const loss=Math.min(hero.stats.chp,guardDamage(Math.max(1,actor.stats.atk-hero.stats.def)));
          hero.stats.chp-=loss;if(loss>0)recoverFromImpact();
          record(diveMove,{kind:'hit',node:'俯冲',time,elapsed,target:hero.id,loss},actor);
          if(!ended&&escort&&party.escort.diveDamage)damageEscort(party.escort.diveDamage,'雾鸢俯冲');
        }
      }
      if(elapsed>=approach+recover)actor.dive=null;
    }
  }
  const slamMove={name:'震地',opponent:true};
  function advanceSlam(){
    const slam=enemy.slam;
    if(!slam||enemy.stats.chp<=0||(onRoad&&enemy.position[2]>enemy.marchTargetZ+1.2))return;
    if(time>=enemy.strikeAt){
      strikeEscort();
      if(ended)return;
      enemy.slamImpactAt=time;
      const bead=defenses.bead,guard=!defenses.guard&&training.arts?.includes('guard');defenses.bead=0;if(guard)defenses.guard=true;
      for(const target of (ally&&ally.stats.chp>0?[ally,hero]:[hero])){
        let damage=Math.max(1,enemy.stats.atk-target.stats.def);
        if(bead){
          const blocked=Math.min(damage,bead);damage-=blocked;wards.set(target,time+.85);
          floatNumber(target,time,'ward','抵消 '+displayAmount(blocked));
          trainingLog('bead-'+target.id,'定风珠 · 震地为'+(target===hero?'主角':target.name)+'抵消 '+blocked+' 点伤害',blocked);
        }
        if(target===hero&&guard){
          const blocked=Math.min(5,damage);damage-=blocked;trainingLog('guard','护脉 · 震地为主角抵消 '+blocked+' 点伤害',blocked);
        }
        if(target===hero)damage=guardDamage(damage);
        else if(inRealm)damage=realmWard(target,damage);
        if(target===ally&&damage>=ally.stats.chp&&!defenses.substitute&&training.arts?.includes('substitute')){
          defenses.substitute=true;
          const loss=Math.min(hero.stats.chp,damage);
          hero.stats.chp-=loss;
          trainingLog('substitute','代受符 · 主角替'+ally.name+'承受 '+loss+' 点震地伤害',loss);
          if(loss>0)recoverFromImpact();
          record(slamMove,{kind:'hit',node:'代受符',time,elapsed:slam.windup,target:hero.id,loss},enemy);
          if(ended)return;
          damage=0;
        }
        const loss=Math.min(target.stats.chp,damage);target.stats.chp-=loss;
        if(target===hero&&loss>0)recoverFromImpact();
        record(slamMove,{kind:'hit',node:'震地',time,elapsed:slam.windup,target:target.id,loss},enemy);
      }
      enemy.strikeAt+=slam.interval;enemy.winding=false;
    }else if(!enemy.winding&&time>=enemy.strikeAt-slam.windup){
      enemy.winding=true;
      const slamClip=['jy_yezhuwang001@skill01_201011','boss_dubi@skill02_102412'].find(clip=>enemy.rig?.clips.has(clip));
      if(slamClip)enemy.motion={name:slamClip,start:time};
      record(slamMove,{kind:'cast',time,elapsed:0,duration:slam.windup,target:hero.id},enemy);
    }
  }
  function advanceConvoy(){
    if(roadPhase==='ready'&&time>=marchAt)setRoadPhase('marching');
    if(roadPhase!=='marching')return;
    const age=Math.min(marchDuration,time-marchAt),distance=marchDistance(age);
    scrollZ=marchStartScrollZ+marchSpeed*distance;
    for(const actor of enemies)if(actor.stats.chp>0){
      actor.roadRunDist=actor.roadSpeed*distance;
      actor.position[2]=actor.marchTargetZ+(marchSpeed+actor.roadSpeed)*(marchTravel-distance);
    }
    if(age===marchDuration){
      setRoadPhase('fighting');
      if(openingCast!==null){
        const id=openingCast;
        openingCast=null;
        release(id);
      }
    }
  }
  let nextPatrolCast=0,nextAllyStrike=0,patrolSlot=0;
  const patrolStrike={name:'协守剑击',opponent:false};
  function advancePatrol(){
    if(convoy&&roadPhase!=='fighting')return;
    const target=enemies.find(actor=>actor.stats.chp>0);
    if(!target)return;
    if(time>=nextPatrolCast&&time>=recoverAt){
      for(let i=0;i<party.player.length;i++){
        const slot=(patrolSlot+i)%party.player.length,move=party.player[slot];
        if(cooldowns.remaining(hero,move.id,time))continue;
        release(move.id);
        patrolSlot=(slot+1)%party.player.length;
        nextPatrolCast=time+1.15;
        break;
      }
    }
    if(ally&&target.stats.chp>0&&time>=nextAllyStrike){
      ally.motion={name:'attack',start:time};
      if(allyImpact)particles.push({key:keyFor(allyImpact.impact,false),start:time,p:point(target,1),scale:allyImpact.impactScale});
      const loss=Math.min(target.stats.chp,Math.max(4,Math.round(training.attack*.22)));
      target.stats.chp-=loss;
      record(patrolStrike,{kind:'hit',node:'协守剑击',time,elapsed:0,target:target.id,loss},ally);
      nextAllyStrike=time+2.1;
    }
  }
  function tick(ts){
    try{
      frame=0;
      if(autoCast&&patrolPaused)return;
      if(realm?.paused){last=ts;frame=requestAnimationFrame(tick);return;}
      const dt=last===null||document.hidden?0:Math.min(.12*speedRate,(ts-last)/1000*speedRate);
      time+=dt;
      if(convoy&&begun){if(!ended)advanceConvoy();}
      else if(onRoad&&begun){
        const marching=enemies.every(actor=>actor.stats.chp<=0||actor.position[2]>actor.marchTargetZ+1.2);
        scrollZ+=dt*(marching?3.2:1.05);
        for(const actor of enemies)if(actor.stats.chp>0)
          actor.position[2]=Math.max(actor.marchTargetZ,actor.position[2]-4.2*dt);
        const clip=hero.rig.clips.get(hero.motion?.name);
        if(clip&&time>=hero.motion.start+clip.duration)hero.motion=null;
      }
      last=document.hidden?null:ts;
      if(begun&&escort?.remaining!=null)time=Math.min(time,timeLimit);
      for(const rt of runtimes.values()){if(!ended)rt.advance(time);}
      if(begun&&!ended)realm?.advance(dt,time);
      if(begun&&flock)advanceDives();
      if(begun&&!ended&&party&&(!inRealm||realm.status.phase==='combat')){
        advanceWave();
        if(inRealm&&realm.status.phase!=='combat'){draw();if(!ended)frame=requestAnimationFrame(tick);return;}
        if(party.practice&&!gustDone&&time>=.1){gustDone=true;recoverFromImpact();}
        if(!convoy||roadPhase==='fighting')advanceSlam();
        if(!ended&&escort?.remaining!=null){
          const remaining=Math.max(0,Math.ceil(timeLimit-time));
          if(remaining!==escort.remaining){escort.remaining=remaining;showEscort();}
          if(!remaining){
            ended=true;
            trainingLog(convoy?'escortTimeout':'gateClosed',convoy?'护送时间已到':'守阵人完成合阵，夺取阵眼失败',0);
            send({kind:'battleEnd',winner:'enemy'});
          }
        }
        for(const actor of enemies){
          if(actor.stats.chp<=0||ended||(convoy&&roadPhase!=='fighting')||(onRoad&&actor.position[2]>actor.marchTargetZ+1.2))continue;
          const move=actor.spec.enemy.find(m=>!cooldowns.remaining(actor,m.id,time));
          const motion=actor.motion,clip=actor.rig?.clips.get(motion?.name);
          if(move&&(!clip||time>=motion.start+clip.duration))release(move.id,actor);
        }
        if(autoCast)advancePatrol();
      }
      draw();if(!ended)frame=requestAnimationFrame(tick);
    }catch(err){failed(err);}
  }
  function select(pkg){
    current=pkg;
    if(!formal){enemy.model=pkg.enemyModel;enemy.rig=rigs.get(pkg.enemyModel);enemy.name=pkg.enemyModel||'小雕';}
    const unitySpan=Math.max(enemy.rig||enemy.slam||party?.practice||flock?5.9:3.75,distance*.32+2.3);
    span=(minePatrol?5.9:inRealm?10.4:onRoad?Math.max(6.6,unitySpan):unitySpan)/sceneFraction;
    $('skill-name').textContent=document.title=pkg.name;
  }
  function advanceWave(){
    if(enemies.some(actor=>actor.stats.chp>0))return;
    if(inRealm){
      if(enemies.some(actor=>actor.deathAt!=null&&time<actor.deathAt+(actor.rig.clips.get(actor.rig.death)?.duration??0)))return;
      realm.win();return;
    }
    if(convoy){
      if(nextWaveAt===null){
        nextWaveAt=time+.45;
        setRoadPhase('idle_run');
      }
      if(time<nextWaveAt)return;
      if(!party.endless)nextWaveAt=null;
    }
    if(!party.endless){
      if(!convoy&&enemies.some(actor=>actor.deathAt!=null&&time<actor.deathAt+actor.rig.clips.get(actor.rig.death).duration))return;
      if(waveIndex+1<waves.length)enterWave(waveIndex+1);
      else if(!ended){ended=true;send({kind:'battleEnd',winner:'player'});}
      return;
    }
    if(nextWaveAt===null)nextWaveAt=time+.8;
    if(time<nextWaveAt)return;
    nextWaveAt=null;
    const next=(waveIndex+1)%waves.length;
    const newRound=next===0;
    if(newRound){
      round++;
      recoverAt=0;bodyCharged=false;
      resetDefenses();
    }
    resetAllies(newRound?hero.maxHp:hero.stats.chp,ally?(newRound?ally.maxHp:ally.stats.chp):0);
    particles=[];numbers=[];attachments=[];buffs.clear();casts.clear();wards.clear();nextDamageLabel.clear();
    resetRuntimes();
    enterWave(next);
  }
  function enterWave(index){
    for(const actor of enemies)actor.active=false;
    waveIndex=index;enemies=groups[index];enemy=enemies[0];flock=waves[index].flock;
    if(convoy){
      marchAt=time+(time===0?.35:0);
      hero.forward=[0,0,1];
      marchStartScrollZ=scrollZ;
      setRoadPhase(time===0?'ready':'marching');
    }
    for(const [memberIndex,actor] of enemies.entries()){
      if(party?.endless)prepareEnemy(actor);
      actor.active=true;
      if(onRoad){
        if(convoy)actor.forward=[0,0,-1];
        actor.marchTargetZ=(convoy?1.55:3.25)+(memberIndex%2)*.55;
        actor.roadRunDist=0;
        actor.roadSpeed=2.6;
        actor.hopStride=convoy&&actor.rig?.escortHop?actor.roadSpeed*marchTravel/3:undefined;
        actor.marchFromZ=convoy?actor.marchTargetZ+(marchSpeed+actor.roadSpeed)*marchTravel:13.5+index*1.1;
        actor.position=[actor.roadX,0,actor.marchFromZ];
      }
      if(flock)actor.nextDive=time+actor.firstDive;
      if(actor.slam){actor.strikeAt=time+actor.slam.first+(convoy?marchAt-time+marchDuration:onRoad?(actor.marchFromZ-actor.marchTargetZ)/4.2:0);actor.winding=false;}
    }
    if(formal&&begun&&!inRealm)send({kind:'waveStart',wave:index+1,total:waves.length,round:party.endless?round:undefined,
      time,enemies:enemies.map(actor=>({id:actor.id,name:actor.name,health:actor.stats.chp,position:onRoad?[...actor.position]:undefined})),playerHp:hero.stats.chp});
    if(!escort)return;
    if(party.escort.shield>0&&!escort.shieldOpened&&index+1===(party.escort.shieldWave??1)){
      escort.shieldOpened=true;
      escort.shield=party.escort.shield;
      if(begun)trainingLog('escortStart',enemy.name+'抬起云盾',escort.shield);
      const cut=Math.min(escort.shield,party.fixedSkills?0:training.mirror);
      if(cut>0){
        escort.shield-=cut;
        if(begun)trainingLog('mirror','照隙镜 · 削去 '+cut+' 点云盾',cut);
      }
      const erosion=trainingRules.erosion;
      if(begun&&escort.shield>0&&training.arts?.includes('erosion')&&hero.stats.chp>erosion.cost){
        const eroded=Math.min(escort.shield,erosion.cut);
        escort.shield-=eroded;
        hero.stats.chp-=erosion.cost;
        trainingLog('erosion','蚀甲印 · 消耗 '+erosion.cost+' 点气血，削去 '+eroded+' 点云盾',eroded);
      }
      if(escort.shield>0)wards.set(enemy,Infinity);
    }
    if(begun)showEscort();
  }
  function resetUnit(actor){
    // The rig swap for slam and practice fixtures leaves their combat template intact.
    const rigTemplate=actor.slam||(party?.practice&&actor===enemy)?null:modelTemplates.get(actor.model);
    const template=rigTemplate||unitTemplates.get(actor.id.startsWith('EnemyBot')?'EnemyBot01':actor.id);
    actor.tags=[...(template?.tags||[actor===hero||actor===ally?'friendly':'hostile','character'])];
    actor.stats=Object.fromEntries((template?.attributes||[]).map(a=>[a.uid,a.value]));
  }
  function resetAllies(heroHp,allyHp){
    resetUnit(hero);
    if(formal||!Number.isFinite(hero.stats.chp))Object.assign(hero.stats,{atk:training.attack,def:hero.stats.def??5,hp:training.hp,chp:heroHp});
    hero.motion=null;hero.tipUntil=0;hero.flashUntil=0;hero.guardDamage=guardDamage;
    if(ally){
      resetUnit(ally);
      ally.motion=null;ally.tipUntil=0;ally.flashUntil=0;Object.assign(ally.stats,{atk:0,def:4,hp:ally.maxHp??allyHp,chp:allyHp});
    }
    // Retain the equipped link attributes when transient wave effects are cleared.
    for(const link of party?.links||[])for(const [id,amount] of link.attribute||[]){
      const key='zszs.attr.'+id;hero.stats[key]=(hero.stats[key]||0)+amount;
    }
  }
  function prepareEnemy(actor){
    const wave=actor.spec;
    resetUnit(actor);
    if(formal||!Number.isFinite(actor.stats.chp)){
      const hp=wave.flock?.health??wave.health??actor.stats.chp??80;
      Object.assign(actor.stats,{atk:wave.flock?.attack??wave.attack??actor.stats.atk??20,def:actor.stats.def??1,hp,chp:hp});
    }
    actor.position=[...actor.home];actor.motion=null;actor.dive=null;actor.active=false;actor.tipUntil=0;actor.flashUntil=0;
    actor.slamImpactAt=null;actor.finisher=false;actor.swordMarks=0;actor.deathRecorded=false;actor.deathAt=null;
    actor.guardDamage=party&&(escort||training.mainPath)?damage=>defendEnemy(actor,damage):null;
  }
  function resetDefenses(){
    defenses={bead:training.bead===2?9:training.bead===1?5:0,guard:false,seal:0,substitute:false,rune:false,
      wards:training.ally==='adept'?1:training.ally==='ward'?1+training.allyRank:0,
      intercepts:training.ally==='blade'?1+training.allyRank:0,intercepted:0};
  }
  function resetRuntimes(){
    runtimes=new Map(packages.map(p=>[p.id,LocalSkillRuntime.create(p,actors,(e,source)=>{
      record(p,e,source);
    })]));
    for(const runtime of runtimes.values())runtime.advance(time);
  }
  function reset(){
    cooldowns=LocalSkillRuntime.createCooldowns(window.localBattleCooldowns);
    openingCast=null;ended=false;round=1;nextWaveAt=null;nextDamageLabel.clear();time=0;scrollZ=0;last=null;hero.motion=enemy.motion=null;particles=[];numbers=[];attachments=[];buffs.clear();casts.clear();
    resetAllies(training.hp,65);
    resetDefenses();
    recoverAt=0;gustDone=false;practiceHit=false;practiceImpactAt=null;cueUntil=0;trainingCue.hidden=true;wards.clear();
    escort=party?.escort?{hp:party.escort.hp,shield:0,shieldOpened:false,remaining:timeLimit}:null;bodyCharged=false;
    groups.forEach(group=>group.forEach(prepareEnemy));
    enterWave(0);
    $('events').replaceChildren();
    for(const [index,actor] of actors.entries()){
      actor.tipUntil=0;actor.flashUntil=0;actor.maxHp=actor.stats.chp;
      if(heads.length)heads[index].setAttribute('aria-valuemax',actor.maxHp);
    }
    resetRuntimes();
    if(inRealm)clearRealmCombat();
  }
  function clearRealmCombat(){
    for(const actor of enemies)actor.active=false;
    enemies=[];
    particles=[];attachments=[];buffs.clear();casts.clear();wards.clear();nextDamageLabel.clear();
    hero.motion=null;if(ally)ally.motion=null;
    resetRuntimes();
  }
  function startRealmCombat(kind,floor,[x,z],relics,debuffs){
    const alert=realmThreat(realm.status.threat).enemy;
    const index=kind==='boss'?floor+2:Math.floor(Math.random()*(floor===0?2:3));
    for(const actor of groups[index])prepareEnemy(actor);
    enterWave(index);
    for(const actor of enemies){
      actor.position=[x+actor.home[0],0,z+4];
      actor.stats.atk=Math.round(actor.stats.atk*(1+floor*.21)*alert);
      actor.stats.chp=actor.stats.hp=Math.round(actor.stats.hp*(1+floor*.24)*alert);
      actor.maxHp=actor.stats.hp;actor.head.setAttribute('aria-valuemax',actor.maxHp);
    }
    resetAllies(hero.stats.chp,ally?.stats.chp??0);
    resetDefenses();recoverAt=0;bodyCharged=false;
    cooldowns=LocalSkillRuntime.createCooldowns(window.localBattleCooldowns);
    if(ally)ally.guardDamage=damage=>realmWard(ally,damage);
    if(debuffs.has('curse')){
      hero.stats.def*=.8;
      const loss=hero.stats.chp*.1;hero.stats.chp-=loss;
      floatNumber(hero,time,'dot','蚀脉瘴 −'+displayAmount(loss));
    }
    for(const actor of [hero,ally].filter(Boolean)){
      actor.realmShield=relics.turtleArmor?actor.maxHp*.35:0;
      if(actor.realmShield&&actor.stats.chp>0)wards.set(actor,time+1.2);
    }
    $('events').replaceChildren();
  }
  function release(id,opponent=null){
    const p=packages.find(p=>p.id===Number(id));
    if(convoy&&roadPhase!=='fighting'||inRealm&&realm.status.phase!=='combat')return;
    if(!p||ended||(!opponent&&time<recoverAt)||(formal&&!enemies.some(actor=>actor.stats.chp>0)))return;
    const move=party&&(opponent?opponent.spec.enemy:party.player).find(slot=>slot.id===p.id);
    const caster=p.opponent?(opponent??enemy):hero;
    if((party&&(!begun||!move||p.opponent!==!!opponent))||cooldowns.remaining(caster,p.id,time)>0)return;
    preloadPackageFx(p);
    select(p);
    const rt=runtimes.get(p.id);
    const targets=flock||waves[waveIndex].members?enemies.filter(actor=>actor.stats.chp>0):enemies;
    const target=p.opponent?hero:targets[0];
    if(convoy&&target){
      const x=target.position[0]-caster.position[0],z=target.position[2]-caster.position[2];
      const distance=Math.hypot(x,z);
      if(distance)caster.forward=[x/distance,0,z/distance];
    }
    const realmPower=inRealm&&!opponent&&realm.relics.greedOrder
      ?1+.12*Math.floor(realm.status.threat/20):1;
    const c=rt.cast(caster,target,graphLevels.get(p.id)??level,p.opponent?[]:targets.slice(1),(move?.power??1)*realmPower);
    if(c){
      casts.set(caster.id+':'+p.id,c);
      const rate=inRealm&&!opponent?(realm.relics.windBoots?.80:1)*(realm.debuffs.has('paralysis')?1.2:1):1;
      const remaining=cooldowns.start(caster,p.id,time,move?.cooldown,rate);
      if(move)send({kind:'cooldown',actor:caster.id,skillId:p.id,remaining});
      if(inRealm&&caster===hero&&realm.relics.thunderBox&&++thunderCasts%2===0){
        const victim=targets.find(actor=>actor.stats.chp>0);
        if(victim){
          const loss=Math.min(victim.stats.chp,hero.stats.atk*.45*realm.relics.thunderBox);
          victim.stats.chp-=loss;
          victim.flashUntil=time+.22;wards.set(victim,time+.34);
          thunderStrike={at:point(victim,1),until:time+.34};
          record(p,{kind:'hit',node:'雷殛剑匣',target:victim.id,time,elapsed:0,loss,relic:true},hero);
        }
      }
    }else send({kind:'denied',skillId:p.id,text:'当前无法施放'});
  }
  function play(id,clear){
    const p=packages.find(p=>p.id===Number(id));if(!p)throw Error('技能未装载 '+id);
    if(clear)reset();
    if(convoy)openingCast=p.id;else release(p.id);
    cancelAnimationFrame(frame);last=null;frame=requestAnimationFrame(tick);
  }
  async function preview(id,entry=false){
    const replay=$('replay');
    replay.disabled=true;
    try{
      if(!entry){cancelAnimationFrame(frame);await entrance.cover();}
      begun=false;select(packages.find(p=>p.id===Number(id)));reset();draw();
      await entrance.reveal();
      begun=true;
      // A formal start emits the initial wave event with the battle clock still at zero.
      if(inRealm){realm.begin();frame=requestAnimationFrame(tick);}
      else play(id,formal);
    }finally{replay.disabled=false;}
  }
  if(convoy&&!embedded&&!autoCast){
    $('escort-progress').hidden=false;
    for(const move of party.player){
      const button=document.createElement('button');
      button.textContent=packages.find(p=>p.id===move.id).name;
      button.onclick=()=>release(move.id);
      $('escort-skills').append(button);
    }
  }
  if(entrance)$('replay').onclick=()=>preview(current.id).catch(failed);
  window.addEventListener('message',({source,data})=>{
    if(autoCast||!embedded||source!==parent||data?.type!=='qingyun-local-input')return;
    if(data.action==='statusLayout'){statusBottom=data.bottom;return;}
    try{
      if(data.action==='speed'){speedRate=data.rate===2?2:1;return;}
      if(inRealm&&data.action==='realmBag'){realm.toggleBag();return;}
      if(inRealm&&data.action==='realmRetreat'){realm.retreat();return;}
      if(data.action==='stage'&&standby&&!begun){draw();send({kind:'staged'});return;}
      if(data.action==='begin'&&(!formal||!begun)){
        cancelAnimationFrame(frame);begun=true;reset();realm?.begin();frame=requestAnimationFrame(tick);
      }
      if(formal){
        if(data.action==='board'&&begun&&!ended&&!party.fixedSkills){
          const arts=data.arts.filter(id=>training.learnedArts?.includes(id));
          const updated=resolveBattleParty(encounter,skillRules,packages.map(p=>p.id),data.loadout,arts,training.escortLevel);
          for(const link of party.links)for(const [id,amount] of link.attribute||[])hero.stats['zszs.attr.'+id]-=amount;
          for(const link of updated.links)for(const [id,amount] of link.attribute||[]){
            const key='zszs.attr.'+id;hero.stats[key]=(hero.stats[key]||0)+amount;
          }
          for(const entry of updated.schoolProgress){
            const threshold=entry.tier?.count??0;
            const previous=party.schoolProgress.find(candidate=>candidate.school.id===entry.school.id)?.tier?.count??0;
            if(threshold!==previous)trainingLog('school-'+entry.school.id,entry.school.name+'羁绊 · '+
              (threshold?threshold+' 招生效':'已解除'),threshold);
          }
          party=updated;bindLevels();training.arts=arts;
          for(const slot of party.player)preloadPackageFx(packages.find(p=>p.id===slot.id));
        }
        if(data.action==='cast')release(data.skill);
        return;
      }
      if(data.action==='interrupt')runtimes.get(current.id).interrupt(casts.get((current.opponent?enemy:hero).id+':'+current.id));
      if(data.action==='replay'||data.action==='cast')play(data.skill||current.id,data.action==='replay');
      if(data.action==='pause')cancelAnimationFrame(frame);
    }catch(err){failed(err);}
  });
  window.addEventListener('pagehide',()=>cancelAnimationFrame(frame),{once:true});
  $('status').textContent='';$('replay').hidden=standby;
  if(inRealm){
    const {bookPools}=window.qingyunBookStart.progression;
    const books=[...new Set(Object.values(bookPools).flat())].filter(id=>
      window.localBattleSkillIds.includes(skillRules.resolve(id,1,0)?.skill));
    realm=makeSecretRealm({hero,ally,send,fog:cavernFog,combat:startRealmCombat,clearCombat:clearRealmCombat,
      healFloat:(actor,amount)=>floatNumber(actor,time,'heal','+'+displayAmount(amount)),
      finish:()=>{ended=true;},project:camera.project,books,orbQualities:Object.keys(bookPools).map(Number)});
    $('replay').hidden=true;
  }
  sceneReady=true;
  if(autoCast){
    begun=true;
    select(packages.find(p=>p.id===Number(single)));
    reset();
    resumePatrol=()=>{
      speedRate=patrolSpeed;
      if(patrolPaused){cancelAnimationFrame(frame);frame=0;last=null;}
      else if(!frame)frame=requestAnimationFrame(tick);
    };
    resumePatrol();
  }else if(standby){select(packages.find(p=>p.id===Number(single)));reset();draw();}
  else await preview(single,true);
  const moves=packages.map(p=>{
    const rig=rigs.get(p.opponent?p.enemyModel:'player');
    const animations=p.graphs.find(g=>g.key===p.entry).nodes.filter(n=>n.op==='Animation');
    const previewSeconds=Math.max(0,...animations.map(n=>n.at+(rig.clips.get(n.motionAsset||n.motion)?.duration??0)));
    return {id:p.id,name:p.name,opponent:p.opponent,enemyModel:p.enemyModel,previewSeconds};
  });
  send({kind:'ready',moves});
}catch(err){failed(err);}
})();
