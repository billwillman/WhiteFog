(async function () {
'use strict';
const params=new URLSearchParams(location.search), single=params.get('skill')||'25090';
const ids=[...new Set((params.get('skills')||single).split(','))], embedded=parent!==window;
const $=id=>document.getElementById(id), canvas=$('field'),overlay=$('overlay'),ctx=overlay.getContext('2d');
const send=data=>{if(embedded)parent.postMessage({type:'qingyun-local-skill',data},'*');};
if(embedded)document.body.classList.add('embedded');
const standby=embedded&&params.has('standby');
const entrance=standby?null:makeBattleTransition($('battle-transition'));
if(entrance)entrance.wait('正在载入本地技能包…');
function failed(error){entrance?.close();document.body.classList.add('failed');$('status').textContent=error.message;send({kind:'error',text:error.message});}
function loadScript(path){
  return new Promise((resolve,reject)=>{const s=document.createElement('script');s.src=path;
    s.onload=resolve;s.onerror=()=>reject(Error('无法读取本地资源 '+path));document.head.append(s);});
}
try {
  if(!ids.includes(single)||!ids.every(id=>/^\d+$/.test(id)))throw Error('无效的技能 ID');
  await Promise.all(ids.map(id=>loadScript('battle-art/skills/'+id+'.js')));
  const packages=ids.map(id=>window.localBattlePackages[id]);
  const encounter=params.get('encounter'),formal=encounter!==null&&encounter!=='skills';
  // Match the elevation used by the Unity workbench and the baked particle colour/depth.
  // In chapters the skill bar begins at 60% of the screen. Fit the same view above it.
  const sceneFraction=formal ? .60 : 1;
  const camera=makeBattleCamera(38,1-sceneFraction);
  let party=null;
  const training=Object.assign(trainingRules.snapshot(trainingRules.initial()),formal&&embedded?JSON.parse(params.get('training')||'null'):null);
  const graphLevels=new Map(),nextReady=new Map();
  if(formal){
    await loadScript('battle-art/skill-tables.js');
    await Promise.all([loadScript('skill-rules.js'),loadScript('battle-art/encounters.js'),loadScript('battle-art/book-start.js')]);await loadScript('battle-parties.js');
    party=resolveBattleParty(encounter,skillRules,packages.map(p=>p.id),
      embedded&&params.has('loadout')?JSON.parse(params.get('loadout')):null,training.arts);
    bindLevels();
  }
  function bindLevels(){
    for(const slot of [...party.player,...party.enemy]){
      const p=packages.find(p=>p.id===slot.id),isEnemy=party.enemy.includes(slot);
      if(p.opponent!==isEnemy||(isEnemy&&party.waves.some(w=>w.enemy.some(m=>m.id===p.id)&&w.model!==p.enemyModel)))throw Error('技能包施放方与出战配置不符 '+p.id);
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
  for(const p of packages)for(const n of p.graphs.find(g=>g.key===p.entry).nodes){
    if(n.op==='Projectile'){
      loadFx(n.fx,p.opponent);loadFx(n.trail,p.opponent);loadFx(n.impact,false);
    }
  }
  const bytes=s=>Uint8Array.from(atob(s),v=>v.charCodeAt(0));
  async function unpack(encoded){
    return new Response(new Blob([bytes(encoded)]).stream().pipeThrough(new DecompressionStream('gzip'))).json();
  }
  function decodeClip(clip){
    return {...clip,vertices:clip.vertices.map((v,i)=>clip.floatVertices?.[i]
      ?new Float32Array(bytes(v).buffer):new Int16Array(bytes(v).buffer))};
  }
  async function loadRig(encoded){
    const data=await unpack(encoded);
    const clips=new Map(data.clips.map(c=>[c.name,decodeClip(c)]));
    const parts=await Promise.all(data.parts.map(async p=>{
      const uv=new Int16Array(bytes(p.uv).buffer),idx=new Uint16Array(bytes(p.indices).buffer);
      return {p,uv:buffer(gl,gl.ARRAY_BUFFER,uv),index:buffer(gl,gl.ELEMENT_ARRAY_BUFFER,idx),count:idx.length,
        frameSize:uv.length/2*3,vertex:gl.createBuffer(),tex:await texture(gl,p.texture,true,false)};
    }));
    const idle=data.clips[0].name,rest=clips.get(idle);
    let height=0;
    parts.forEach((part,i)=>{
      if(part.p.attachment)return;
      const vertices=rest.vertices[i];
      const units=vertices instanceof Float32Array?1:1/2048;
      for(let y=1;y<part.frameSize;y+=3)height=Math.max(height,vertices[y]*units);
    });
    return {parts,clips,idle,height,death:data.clips.find(c=>c.name.endsWith('@die'))?.name};
  }
  const rigFiles=new Map(window.localBattleActors.opponents.map(entry=>[entry.model,entry]));
  const rigs=new Map([['player',await loadRig(window.localSwordsman)]]);
  for(const model of new Set([...packages.map(p=>p.enemyModel),...(party?.waves??[]).filter(w=>!w.slam&&!party.practice).map(w=>w.model)].filter(Boolean))){
    const entry=rigFiles.get(model);if(!entry)throw Error('未烘焙角色 '+model);
    await loadScript('battle-art/'+entry.file);rigs.set(model,await loadRig(window[entry.binding]));
  }
  let companionRig;
  if(training.ally && Object.hasOwn(trainingRules.companions,training.ally)){
    await loadScript('battle-art/pet-'+training.ally+'.js');
    companionRig=await loadRig(window.localCompanionSkin);
  }
  // Two Unity clips can have the same name. External clips are bound by the exported asset GUID.
  const motionLoads=new Map();
  async function loadMotion(rig,node){
    if(!node.motionAsset){
      if(!rig?.clips.has(node.motion))throw Error('缺少本地动作 '+node.motion);
      return;
    }
    const id=node.motionAsset;
    if(!motionLoads.has(id)){
      motionLoads.set(id,loadScript('battle-art/motions/'+id+'.js')
        .then(()=>unpack(window.localBattleMotions[id])).then(decodeClip));
    }
    rig.clips.set(id,await motionLoads.get(id));
  }
  const program=makeProgram(gl,`
    attribute vec3 pos,nextPos;attribute vec2 coords;uniform float facing,size,poseMix;uniform vec3 origin;uniform mat4 clipFromWorld;varying vec2 uv;
    void main(){vec3 p=mix(pos,nextPos,poseMix)*size/2048.;p.xz*=facing;
      gl_Position=clipFromWorld*vec4(p+origin,1.);
      uv=coords/4096.;}`,`uniform sampler2D tex;uniform float cutoff,brightness;varying vec2 uv;
      void main(){vec4 c=texture2D(tex,uv);if(c.a<cutoff)discard;gl_FragColor=vec4(c.rgb*brightness,1.);}`,['pos','coords','nextPos']);
  const uniform=Object.fromEntries(['origin','facing','size','poseMix','cutoff','brightness','clipFromWorld'].map(k=>[k,gl.getUniformLocation(program,k)]));
  const clouds=await makeBattleClouds(gl,art);
  const needsFlyingTarget=formal
    ?party.waves.some(w=>!w.model&&!w.slam)&&!party.practice
    :packages.some(p=>!p.enemyModel);
  let flyingRig;
  if(needsFlyingTarget){
    await loadScript('battle-art/local-flying-target.js');
    flyingRig=await loadRig(window.localFlyingTarget);
  }
  const presentation=makeBattlePresentation(gl),drawParticle=makeParticleRenderer(gl,presentation);
  const drawWard=training.ally||training.bead||party?.escort?makeWardRenderer(gl):null;
  const drawStone=party?.practice||party?.waves.some(w=>w.slam)?makeStoneGuardian(gl,party.practice):null;
  await Promise.all(packages.flatMap(p=>{
    const rig=rigs.get(p.opponent?p.enemyModel:'player');
    return p.graphs.flatMap(g=>g.nodes.flatMap(n=>{
      if(n.op==='Animation')return [loadMotion(rig,n)];
      if(n.op==='Effect'){
        if(g.selections?.some(rule=>rule.node===n.id))return [loadFx(n.fx,false),loadFx(n.fx,true)];
        if(!rig?.parts.some(part=>part.p.attachment===n.fx&&part.p.bone===n.bone))
          loadFx(n.fx,p.opponent!==n.onTarget);
      }
      return [];
    }));
  }));
  const headLayer=document.querySelector('.duel-heads');
  const distance=Math.min(20,Math.max(2,Number(params.get('distance')||8))),level=Math.max(1,Number(params.get('level')||1));
  const hero={id:'player',name:'男角色 001',rig:rigs.get('player'),position:[0,0,-distance/2],forward:[0,0,1],hurtCenter:[0,1,0],hurtSize:[.85,1.95,.8],layer:0,tags:['Player']};
  const pair=!formal && packages.every(p=>!p.opponent&&!p.enemyModel) &&
    packages.some(p=>p.targetLimit>1) && params.get('targets')!=='1';
  const waves=party?.waves??[{}];
  let enemyCount=0;
  const groups=waves.map(wave=>{
    const formation=wave.flock?.formation??(pair?[{x:-1.5,z:0},{x:1.5,z:0}]:[{x:0,z:0}]);
    return formation.map((slot,index)=>{
      const home=[slot.x,0,distance/2+slot.z];
      return {id:'EnemyBot'+String(++enemyCount).padStart(2,'0'),name:wave.model||wave.flock?.name||(index?'小雕 B':'小雕'),
        model:wave.model,rig:rigs.get(wave.model),slam:wave.slam,firstDive:slot.firstDive,home,position:[...home],forward:[0,0,-1],
        hurtCenter:[0,wave.slam?1.15:1,0],hurtSize:wave.slam?[1.9,2.3,1.25]:[1.15,1.4,1.25],layer:0,tags:['Enemy']};
    });
  });
  const ally=companionRig?{id:'companion',name:trainingRules.companions[training.ally],rig:companionRig,size:1,
    position:[-1.65,0,hero.position[2]-.65],forward:[0,0,1],hurtCenter:[0,.9,0],hurtSize:[.75,1.6,.7],layer:0,tags:['Player']}:null;
  const actors=[hero,...groups.flat(),...(ally?[ally]:[])];
  const units=window.localBattleTagLibrary?.units||[];
  const tagTemplates=new Map(units.map(u=>[u.uid,u.tags]));
  const modelTags=new Map(units.flatMap(u=>(u.models||[]).map(model=>[model,u.tags])));
  let waveIndex=0,round=1,nextWaveAt=null,enemies=groups[0],enemy=enemies[0],flock=waves[0].flock;
  const heads=[];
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
  const nextDamageLabel=new Map();
  function samplePose(clip,age){
    const frame=Math.max(0,Math.min(clip.frames-1,age/clip.duration*(clip.frames-1)));
    return {clip,index:Math.floor(frame),fraction:frame-Math.floor(frame)};
  }
  function pose(actor,t){
    const rig=actor.rig,motion=actor.motion;
    if(actor.deathAt!=null&&rig.death)return samplePose(rig.clips.get(rig.death),t-actor.deathAt);
    let clip=rig.clips.get(motion?.name),age=t-(motion?.start||0);
    if(!clip||age>=clip.duration){clip=rig.clips.get(rig.idle);age=t%clip.duration;}
    return samplePose(clip,age);
  }
  for(const actor of actors)actor.anchor=(bone,t)=>{
    let sample;
    if(actor.rig){
      const {clip,index,fraction}=pose(actor,t),track=clip.anchors?.find(b=>b.name===bone)?.positions;
      if(track){
        const a=track[index],b=track[index+1]??a;
        sample={x:a.x+(b.x-a.x)*fraction,y:a.y+(b.y-a.y)*fraction,z:a.z+(b.z-a.z)*fraction};
      }
    }
    const [x,y,z]=actor.position,f=actor.forward[2];return sample?[x+f*sample.x,y+sample.y,z+f*sample.z]:[x,y+(bone==='vfx_p_hit'?1.1:0),z];
  };
  const point=(actor,y)=>[actor.position[0],actor.position[1]+y,actor.position[2]];
  function project(p){
    const [x,y]=camera.project(p);
    return [(1+x)*overlay.width/2,(1-y)*overlay.height/2];
  }
  // Place the nearest bars first. Use the actual DOM size so clamping also works after rotation.
  function updateHead(actor,occupied){
    const element=actor.head,modelTop=actor.rig?actor.rig.height*(actor.size??1):actor.hurtCenter[1]+actor.hurtSize[1]/2;
    const anchor=camera.project(point(actor,modelTop+.08));
    if(actor.headSizeAt!==canvas.width||actor.headHeightAt!==canvas.height){
      const rect=element.getBoundingClientRect();
      actor.headWidth=rect.width/canvas.clientWidth;actor.headHeight=rect.height/canvas.clientHeight;
      actor.headSizeAt=canvas.width;actor.headHeightAt=canvas.height;
    }
    const w=actor.headWidth,h=actor.headHeight,gap=.004;
    const x=Math.max(w/2,Math.min(1-w/2,(anchor[0]+1)/2));
    const wanted=Math.max(h+gap,Math.min(1-gap,(1-anchor[1])/2));
    const neighbors=occupied.filter(r=>Math.abs(r.x-x)<(r.w+w)/2+gap);
    let bottom=wanted;
    for(const r of neighbors.sort((a,b)=>b.bottom-a.bottom)){
      if(bottom>r.bottom-r.h-gap&&bottom-h<r.bottom+gap)bottom=r.bottom-r.h-gap;
    }
    if(bottom<h+gap){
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
    const [x,y]=project(p),side=overlay.height*fx.metres/(2*span)*scale;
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
    drawParticle(fx,i,2*x/overlay.width-1,1-2*y/overlay.height,2*side/overlay.width,2*side/overlay.height,clipDepth,camera.depthScale*fx.metres*scale,heading,bendAt);
  }
  function record(pkg,e,source=pkg.opponent?enemy:hero){
    const t=e.time,name=e.kind,recipient=actors.find(a=>a.id===e.target)||(pkg.opponent?hero:enemy);
    if(name==='flash')e.actor.flashUntil=t+e.duration;
    if(name==='animation'){
      const clips=e.actor.rig?.clips, key=clips?.has(e.motionAsset)?e.motionAsset:e.motion;
      const clip=clips?.get(key);
      if(clip)e.actor.motion={name:key,start:t};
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
    if((name==='hit'||(name==='statusTick'&&e.attribute==='chp'))&&e.loss>0){
      const slot=nextDamageLabel.get(recipient)??0;
      nextDamageLabel.set(recipient,(slot+1)%8);
      numbers=numbers.filter(n=>n.actor!==recipient||n.slot!==slot);
      numbers.push({actor:recipient,slot,start:t,text:'-'+Number(e.loss<.01?e.loss.toPrecision(2):e.loss.toFixed(2))});
    }
    const data={kind:name,skillId:pkg.id,node:e.node,sourceNode:e.sourceNode,projectileNode:e.projectileNode,cast:e.cast,time:t,elapsed:e.elapsed,
      frameSeconds:time-(t-e.elapsed),text:name==='cast'?pkg.name:(e.target||''),motion:e.motion,effect:e.effect||e.shot?.n.fx,bone:e.bone,
      impact:e.shot?.n.impact,target:e.target,attribute:e.attribute,actor:e.actor?.id||source.id,enemyModel:enemy.name,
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
    if(['launch','contact','hit','miss','statusTick'].includes(name)){
      const li=document.createElement('li'),label={launch:'发射',contact:'碰撞',hit:'命中',miss:'落空',statusTick:e.status==='burn'?'灼烧':e.status}[name];
      li.textContent=e.elapsed.toFixed(3)+' 秒 · '+(e.sourceNode?e.sourceNode+' → ':'')+e.node+' · '+label+
        (['hit','statusTick'].includes(name)?'　'+(pair?(recipient===enemies[1]?'B ':'A '):'')+'扣血 '+e.loss+'，剩余 '+recipient.stats.chp:'');
      const events=$('events');
      events.append(li);
      if(party?.endless&&events.childElementCount>64)events.firstElementChild.remove();
    }
    canvas.dispatchEvent(new CustomEvent('skill-readout',{detail:data,bubbles:true}));send(data);
    if(formal&&(name==='hit'||(name==='statusTick'&&e.attribute==='chp'))&&e.loss>0&&
      recipient.stats.chp<=0&&!recipient.deathRecorded&&enemies.includes(recipient)){
      recipient.deathRecorded=true;
      if(recipient.rig?.death){
        recipient.deathAt=time;
        for(const move of waves[waveIndex].enemy){
          const cast=casts.get(move.id);
          if(cast)runtimes.get(move.id).interrupt(cast);
        }
      }
      if(party.endless)send({kind:'enemyDefeated',actor:recipient.id,enemy:recipient.name,round,wave:waveIndex+1,time});
    }
    if(formal&&!ended&&(hero.stats.chp<=0||(!party.endless&&waveIndex===waves.length-1&&enemies.every(actor=>actor.stats.chp<=0&&actor.deathAt==null)))){
      ended=true;send({kind:'battleEnd',winner:hero.stats.chp>0?'player':'enemy'});
    }
  }
  function brightness(actor){return time<actor.flashUntil?2:1;}
  function drawRig(actor,rig=actor.rig,sample=pose(actor,time),facing=actor.forward[2]){
    gl.uniform3fv(uniform.origin,actor.position);
    gl.uniform1f(uniform.brightness,brightness(actor));
    gl.uniform1f(uniform.facing,facing);
    const {clip,index,fraction}=sample;
    gl.uniform1f(uniform.poseMix,fraction);
    for(const [i,part] of rig.parts.entries()){
      if(part.p.attachment&&!attachments.some(a=>a.actor===actor&&a.key===part.p.attachment&&a.bone===part.p.bone))continue;
      const vertices=clip.vertices[i],off=vertices.length===part.frameSize?0:index*part.frameSize;
      const worldUnits=vertices instanceof Float32Array;
      const next=off+part.frameSize<vertices.length?part.frameSize:0;
      gl.uniform1f(uniform.size,(actor.size??1)*(worldUnits?2048:1));
      gl.bindBuffer(gl.ARRAY_BUFFER,part.vertex);gl.bufferData(gl.ARRAY_BUFFER,vertices.subarray(off,off+part.frameSize+next),gl.DYNAMIC_DRAW);
      gl.enableVertexAttribArray(0);gl.vertexAttribPointer(0,3,worldUnits?gl.FLOAT:gl.SHORT,false,0,0);
      gl.enableVertexAttribArray(2);gl.vertexAttribPointer(2,3,worldUnits?gl.FLOAT:gl.SHORT,false,0,next*vertices.BYTES_PER_ELEMENT);
      gl.bindBuffer(gl.ARRAY_BUFFER,part.uv);gl.enableVertexAttribArray(1);gl.vertexAttribPointer(1,2,gl.SHORT,false,0,0);
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,part.index);bindTexture(gl,0,part.tex);gl.uniform1f(uniform.cutoff,Math.max(.01,part.p.cutoff));
      gl.drawElements(gl.TRIANGLES,part.count,gl.UNSIGNED_SHORT,0);
    }
  }
  function draw(){
    const w=Math.max(1,Math.round(canvas.clientWidth*Math.min(devicePixelRatio,1.5))),h=Math.max(1,Math.round(canvas.clientHeight*Math.min(devicePixelRatio,1.5)));
    if(canvas.width!==w||canvas.height!==h){canvas.width=overlay.width=w;canvas.height=overlay.height=h;}
    camera.resize(w/h,span);presentation.begin(w,h);gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);clouds(time,w/h);
    gl.enable(gl.DEPTH_TEST);gl.depthFunc(gl.LESS);gl.useProgram(program);gl.uniformMatrix4fv(uniform.clipFromWorld,false,camera.matrix);
    for(let i=2;i<4;i++)gl.disableVertexAttribArray(i);
    if(flyingRig){
      const clip=flyingRig.clips.get(flyingRig.idle);
      for(const [i,actor] of enemies.entries()){
        if(actor.rig||actor.slam||party?.practice||(formal&&actor.stats.chp<=0))continue;
        const age=time+(flock?i*.43:0);
        drawRig(actor,flyingRig,samplePose(clip,age%clip.duration),1);
      }
    }
    attachments=attachments.filter(a=>a.end>time);drawRig(hero);if(ally&&ally.stats.chp>0)drawRig(ally);if(enemy.rig)drawRig(enemy);
    gl.disableVertexAttribArray(2);
    if(party?.practice)drawStone(camera.matrix,enemy.position,0,1,1,brightness(enemy));
    if(enemy.slam&&enemy.stats.chp>0)drawStone(camera.matrix,enemy.position,time,enemy.strikeAt,enemy.slam.windup,brightness(enemy));
    presentation.particles();ctx.clearRect(0,0,w,h);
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
      transparent.push({ward:Math.min(.8,(until-time)*1.7),at:point(actor,1.05)});
    }
    for(const item of transparent)item.depth=camera.depth(item.at);
    transparent.sort((a,b)=>b.depth-a.depth);
    for(const item of transparent){
      presentation.transparentTarget(item.ward);
      if(item.ward)drawWard(camera,item.at,item.ward);
      else stamp(item.key,item.age,item.at,item.scale,item.loop,item.heading,item.shot);
    }
    presentation.present();
    if(formal){
      const visible=[];
      for(const actor of actors){
        actor.head.hidden=actor.active===false||actor.stats.chp<=0;
        if(actor.head.hidden)actor.castTip.hidden=true;
        else visible.push(actor);
      }
      visible.sort((a,b)=>camera.depth(a.position)-camera.depth(b.position));
      const occupied=[];for(const actor of visible)updateHead(actor,occupied);
    }
    // Match the world-space canvas, lanes and fade in Unity's SkillDamageNumbers.
    numbers=numbers.filter(n=>time-n.start<.85);
    const unit=.012*h/(2*span);
    for(const n of numbers){
      const age=(time-n.start)/.85,[x,y]=project(point(n.actor,1.9));
      const lane=[0,-64,64][n.slot%3],screenX=x+lane*unit,screenY=y-age*58*unit;
      ctx.font='bold '+36*unit+'px Arial, sans-serif';ctx.textAlign='center';ctx.textBaseline='middle';
      ctx.lineWidth=3.6*unit;ctx.strokeStyle='#2e1a0a';ctx.fillStyle='#ffde7d';
      const fade=Math.min(1,Math.max(0,(age-.48)/.52));
      ctx.globalAlpha=1-fade*fade*(3-2*fade);
      ctx.strokeText(n.text,screenX,screenY);ctx.fillText(n.text,screenX,screenY);
    }
    ctx.globalAlpha=1;
    if(time>=cueUntil)trainingCue.hidden=true;
    const target=current.opponent?hero:enemy;
    $('health').textContent=formal?[hero,...enemies].map(a=>(a===hero?'我方':a.name)+' '+a.stats.chp+' / '+a.maxHp).join('　'):
      pair?'A '+enemy.stats.chp+' / 80　B '+enemies[1].stats.chp+' / 80':target.name+'　'+target.stats.chp+' / '+(target===hero?100:80);
  }
  // Each bird commits to its own dive. Damage is resolved once at contact;
  // the return leg neither hits again nor survives a kill on the approach.
  const trainingCue=$('training-cue');
  const allyImpact=packages.flatMap(p=>p.opponent?[]:p.graphs.find(g=>g.key===p.entry).nodes)
    .find(n=>n.op==='Projectile'&&n.impact&&effects.has(keyFor(n.impact,false)));
  const wards=new Map();
  let escort,bodyCharged=false;
  const activePath=()=>training.lessonPath||(training.arts?.includes(training.mainPath)?training.mainPath:null);
  function showEscort(){
    send({kind:'escort',label:party.escort.label,hp:escort.hp,maxHp:party.escort.hp,shield:escort.shield,shieldOpened:escort.shieldOpened,remaining:escort.remaining,path:activePath()});
  }
  function defendEnemy(actor,damage){
    if(damage<=0)return damage;
    const path=activePath();
    let advance=false;
    if(path==='sword'){
      actor.swordMarks++;
      if(actor.swordMarks===2){
        actor.swordMarks=0;advance=true;
        trainingLog('swordArt','归锋 · 剑印已满，收锋追加 4 点伤害',4);
      }else trainingLog('swordMark','留痕 · 剑印 1/2',1);
    }
    if(path==='body'&&bodyCharged){
      bodyCharged=false;advance=true;
      trainingLog('bodyArt','震岳 · 释放蓄劲，追加 4 点伤害',4);
    }
    if(advance)damage+=4;
    if(!escort||actor!==enemy||escort.shield<=0)return damage;
    if(training.rune&&!defenses.rune&&!party.fixedSkills){
      const shaved=Math.min(training.rune,escort.shield);
      defenses.rune=true;
      escort.shield-=shaved;
      trainingLog('swordRune','破势铭纹 · 削去 '+shaved+' 点云盾',shaved);
    }
    const absorption=advance?0:Math.min(damage,escort.shield);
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
    const seconds=training.breath?0.35:1;
    recoverAt=time+seconds;
    if(party?.practice)practiceImpactAt=time;
    trainingLog('recovery',(training.breath?'行气诀':'平息云流')+' · 受冲击后 '+seconds+' 秒可再次出招',seconds);
  }
  function guardDamage(damage){
    const reduced=Math.min(Math.max(0,damage-1),party?.directReduction??0);
    if(reduced>0){
      damage-=reduced;
      trainingLog('schoolGuard','体修羁绊 · 主角抵消 '+reduced+' 点直接伤害',reduced);
    }
    if(!ally||ally.stats.chp<=0||defenses.wards<=0||damage<=0)return damage;
    const blocked=Math.min(damage,training.ally==='adept'?3:5);
    ally.motion={name:'attack',start:time};defenses.wards--;wards.set(hero,time+.7);
    trainingLog('allyWard',ally.name+'护持 · 本次为主角抵消 '+blocked+' 点伤害',blocked);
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
    if(!slam||enemy.stats.chp<=0)return;
    if(time>=enemy.strikeAt){
      strikeEscort();
      if(ended)return;
      const bead=defenses.bead,guard=!defenses.guard&&training.arts?.includes('guard');defenses.bead=0;if(guard)defenses.guard=true;
      for(const target of (ally&&ally.stats.chp>0?[ally,hero]:[hero])){
        let damage=Math.max(1,enemy.stats.atk-target.stats.def);
        if(bead){
          const blocked=Math.min(damage,bead);damage-=blocked;wards.set(target,time+.85);
          trainingLog('bead-'+target.id,'定风珠 · 震地为'+(target===hero?'主角':target.name)+'抵消 '+blocked+' 点伤害',blocked);
        }
        if(target===hero&&guard){
          const blocked=Math.min(5,damage);damage-=blocked;trainingLog('guard','护脉 · 震地为主角抵消 '+blocked+' 点伤害',blocked);
        }
        if(target===hero)damage=guardDamage(damage);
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
      record(slamMove,{kind:'cast',time,elapsed:0,duration:slam.windup,target:hero.id},enemy);
    }
  }
  function tick(ts){
    try{if(last!==null&&!document.hidden)time+=Math.min(.12,(ts-last)/1000);
      last=document.hidden?null:ts;
      if(begun&&escort?.remaining!=null)time=Math.min(time,party.escort.timeLimit);
      for(const rt of runtimes.values()){if(!ended)rt.advance(time);}
      if(begun&&flock)advanceDives();
      if(begun&&!ended&&party){
        advanceWave();
        if(party.practice&&!gustDone&&time>=.1){gustDone=true;recoverFromImpact();}
        advanceSlam();
        if(!ended&&escort?.remaining!=null){
          const remaining=Math.max(0,Math.ceil(party.escort.timeLimit-time));
          if(remaining!==escort.remaining){escort.remaining=remaining;showEscort();}
          if(!remaining){
            ended=true;
            trainingLog('gateClosed','守阵人完成合阵，夺取阵眼失败',0);
            send({kind:'battleEnd',winner:'enemy'});
          }
        }
        const move=waves[waveIndex].enemy.find(m=>time>=(nextReady.get(m.id)||0));
        const motion=enemy.motion,clip=enemy.rig?.clips.get(motion?.name);
        if(move&&(!clip||time>=motion.start+clip.duration))release(move.id,true);
      }
      draw();if(!ended)frame=requestAnimationFrame(tick);
    }catch(err){failed(err);}
  }
  function select(pkg){
    current=pkg;
    if(!formal){enemy.model=pkg.enemyModel;enemy.rig=rigs.get(pkg.enemyModel);enemy.name=pkg.enemyModel||'小雕';}
    const unitySpan=Math.max(enemy.rig||enemy.slam||party?.practice||flock?5.9:3.75,distance*.32+2.3);
    span=unitySpan/sceneFraction;
    $('skill-name').textContent=document.title=pkg.name;
  }
  function advanceWave(){
    if(enemies.some(actor=>actor.stats.chp>0))return;
    if(!party.endless){
      if(enemies.some(actor=>actor.deathAt!=null&&time<actor.deathAt+actor.rig.clips.get(actor.rig.death).duration))return;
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
    for(const actor of enemies){
      if(party?.endless)prepareEnemy(actor,waves[index]);
      actor.active=true;
      if(flock)actor.nextDive=time+actor.firstDive;
      if(actor.slam){actor.strikeAt=time+actor.slam.first;actor.winding=false;}
    }
    if(formal&&begun)send({kind:'waveStart',wave:index+1,total:waves.length,round:party.endless?round:undefined,
      time,enemies:enemies.map(actor=>({id:actor.id,name:actor.name,health:actor.stats.chp})),playerHp:hero.stats.chp});
    if(!escort)return;
    if(!escort.shieldOpened&&index+1===(party.escort.shieldWave??1)){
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
  function resetTags(actor){
    const template=modelTags.get(actor.model)||tagTemplates.get(actor.id)||(actor.id.startsWith('EnemyBot')&&tagTemplates.get('EnemyBot01'))
      ||[actor===hero||actor===ally?'friendly':'hostile','character'];
    actor.tags=[...template];
  }
  function resetAllies(heroHp,allyHp){
    resetTags(hero);
    hero.stats={atk:training.attack,def:5,chp:heroHp};
    hero.motion=null;hero.tipUntil=0;hero.flashUntil=0;hero.guardDamage=guardDamage;
    if(ally){
      resetTags(ally);
      ally.motion=null;ally.tipUntil=0;ally.flashUntil=0;ally.stats={atk:0,def:4,chp:allyHp};
    }
    // Retain the equipped link attributes when transient wave effects are cleared.
    for(const link of party?.links||[])for(const [id,amount] of link.attribute||[]){
      const key='zszs.attr.'+id;hero.stats[key]=(hero.stats[key]||0)+amount;
    }
  }
  function prepareEnemy(actor,wave){
    resetTags(actor);
    actor.stats={atk:wave.flock?.attack??wave.attack??20,def:1,chp:wave.flock?.health??wave.health??80};
    actor.position=[...actor.home];actor.motion=null;actor.dive=null;actor.active=false;actor.tipUntil=0;actor.flashUntil=0;
    actor.swordMarks=0;actor.deathRecorded=false;actor.deathAt=null;
    actor.guardDamage=party&&(escort||training.mainPath)?damage=>defendEnemy(actor,damage):null;
  }
  function resetDefenses(){
    defenses={bead:training.bead===2?9:training.bead===1?5:0,guard:false,seal:0,substitute:false,rune:false,
      wards:training.ally==='adept'?1:training.ally==='ward'?1+training.allyRank:0,
      intercepts:training.ally==='blade'?1+training.allyRank:0,intercepted:0};
  }
  function resetRuntimes(){
    runtimes=new Map(packages.map(p=>[p.id,LocalSkillRuntime.create(p,actors,e=>record(p,e))]));
    for(const runtime of runtimes.values())runtime.advance(time);
  }
  function reset(){
    ended=false;round=1;nextWaveAt=null;nextReady.clear();nextDamageLabel.clear();time=0;last=null;hero.motion=enemy.motion=null;particles=[];numbers=[];attachments=[];buffs.clear();casts.clear();
    resetAllies(training.hp,65);
    resetDefenses();
    recoverAt=0;gustDone=false;practiceHit=false;practiceImpactAt=null;cueUntil=0;trainingCue.hidden=true;wards.clear();
    escort=party?.escort?{hp:party.escort.hp,shield:0,shieldOpened:false,remaining:party.escort.timeLimit}:null;bodyCharged=false;
    groups.forEach((group,index)=>group.forEach(actor=>prepareEnemy(actor,waves[index])));
    enterWave(0);
    $('events').replaceChildren();
    for(const [index,actor] of actors.entries()){
      actor.tipUntil=0;actor.flashUntil=0;actor.maxHp=actor.stats.chp;
      if(heads.length)heads[index].setAttribute('aria-valuemax',actor.maxHp);
    }
    resetRuntimes();
  }
  function release(id,ai=false){
    const p=packages.find(p=>p.id===Number(id));
    if(!p||ended||(!ai&&time<recoverAt)||(formal&&!enemies.some(actor=>actor.stats.chp>0)))return;
    const move=party&&(ai?waves[waveIndex].enemy:party.player).find(slot=>slot.id===p.id);
    if(party&&(!begun||!move||p.opponent!==ai||time<(nextReady.get(p.id)||0)))return;
    select(p);
    const rt=runtimes.get(p.id);
    const targets=flock?enemies.filter(actor=>actor.stats.chp>0):enemies;
    const c=rt.cast(p.opponent?enemy:hero,p.opponent?hero:targets[0],graphLevels.get(p.id)??level,p.opponent?[]:targets.slice(1),move?.power??1);
    if(c){
      casts.set(p.id,c);
      if(move)nextReady.set(p.id,time+move.cooldown);
    }else send({kind:'denied',skillId:p.id,text:'当前无法施放'});
  }
  function play(id,clear){
    const p=packages.find(p=>p.id===Number(id));if(!p)throw Error('技能未装载 '+id);
    if(clear)reset();release(p.id);
    cancelAnimationFrame(frame);last=null;frame=requestAnimationFrame(tick);
  }
  async function preview(id,entry=false){
    const replay=$('replay');
    replay.disabled=true;
    try{
      if(!entry){cancelAnimationFrame(frame);await entrance.cover();}
      begun=false;reset();select(packages.find(p=>p.id===Number(id)));draw();
      await entrance.reveal();
      begun=true;
      // A formal start emits the initial wave event with the battle clock still at zero.
      play(id,formal);
    }finally{replay.disabled=false;}
  }
  if(entrance)$('replay').onclick=()=>preview(current.id).catch(failed);
  window.addEventListener('message',({source,data})=>{
    if(!embedded||source!==parent||data?.type!=='qingyun-local-input')return;
    try{
      if(data.action==='stage'&&standby&&!begun){draw();send({kind:'staged'});return;}
      if(data.action==='begin'&&(!formal||!begun)){
        cancelAnimationFrame(frame);begun=true;reset();frame=requestAnimationFrame(tick);
      }
      if(formal){
        if(data.action==='board'&&begun&&!ended&&!party.fixedSkills){
          const arts=data.arts.filter(id=>training.learnedArts?.includes(id));
          const updated=resolveBattleParty(encounter,skillRules,packages.map(p=>p.id),data.loadout,arts);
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
        }
        if(data.action==='cast')release(data.skill,false);
        return;
      }
      if(data.action==='interrupt')runtimes.get(current.id).interrupt(casts.get(current.id));
      if(data.action==='replay'||data.action==='cast')play(data.skill||current.id,data.action==='replay');
      if(data.action==='pause')cancelAnimationFrame(frame);
    }catch(err){failed(err);}
  });
  window.addEventListener('pagehide',()=>cancelAnimationFrame(frame),{once:true});
  $('status').textContent='';$('replay').hidden=standby;
  if(standby){reset();select(packages.find(p=>p.id===Number(single)));draw();}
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
