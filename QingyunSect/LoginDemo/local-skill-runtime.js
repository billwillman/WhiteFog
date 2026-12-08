// Operates in Unity world metres and seconds. Rendering observes events and never settles hits.
(function (scope) {
'use strict';
const axes = [[1,0,0],[0,1,0],[0,0,1]];
const add = (a,b) => a.map((v,i)=>v+b[i]);
const sub = (a,b) => a.map((v,i)=>v-b[i]);
const scale = (a,k) => a.map(v=>v*k);
const dot = (a,b) => a.reduce((s,v,i)=>s+v*b[i],0);
const length = a => Math.hypot(...a);
const unit = a => scale(a,1/(length(a)||1));
const cross = (a,b) => [a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
const xyz = v => v ? [v.x||0,v.y||0,v.z||0] : [0,0,0];
const hasVec = v => !!(v && (v.x || v.y || v.z));
function basis(forward) {
  const right = unit(cross(Math.abs(forward[1])>.999 ? axes[2] : axes[1],forward));
  return [right,unit(cross(forward,right)),forward];
}
function basisWithUp(forward,refUp) {
  if (!refUp) return basis(forward);
  const dir = unit(forward), projected = sub(refUp,scale(dir,dot(refUp,dir)));
  if (dot(projected,projected)<1e-6) return basis(dir);
  const up = unit(projected);
  return [unit(cross(up,dir)),up,dir];
}
const rotate = (v,b) => add(add(scale(b[0],v[0]),scale(b[1],v[1])),scale(b[2],v[2]));
const composeBasis = (a,b) => [rotate(b[0],a),rotate(b[1],a),rotate(b[2],a)];
function quatMul(a,b) {
  return [
    a[3]*b[0]+a[0]*b[3]+a[1]*b[2]-a[2]*b[1],
    a[3]*b[1]+a[1]*b[3]+a[2]*b[0]-a[0]*b[2],
    a[3]*b[2]+a[2]*b[3]+a[0]*b[1]-a[1]*b[0],
    a[3]*b[3]-a[0]*b[0]-a[1]*b[1]-a[2]*b[2]
  ];
}
function quatAngleAxis(deg,axis) {
  const half = deg*Math.PI/360, s = Math.sin(half), u = unit(axis);
  return [u[0]*s,u[1]*s,u[2]*s,Math.cos(half)];
}
function quatEuler([xDeg,yDeg,zDeg]) {
  return quatMul(quatMul(quatAngleAxis(yDeg,axes[1]),quatAngleAxis(xDeg,axes[0])),quatAngleAxis(zDeg,axes[2]));
}
function quatBasis([qx,qy,qz,qw]) {
  const x2=qx*2,y2=qy*2,z2=qz*2,xx=qx*x2,yy=qy*y2,zz=qz*z2,xy=qx*y2,xz=qx*z2,yz=qy*z2,wx=qw*x2,wy=qw*y2,wz=qw*z2;
  return [
    [1-(yy+zz),xy+wz,xz-wy],
    [xy-wz,1-(xx+zz),yz+wx],
    [xz+wy,yz-wx,1-(xx+yy)]
  ];
}
const localPoint = (actor,v) => add(actor.position,rotate(v,basis(actor.forward)));
function anchor(actor,bone,time) {
  if (!bone) return actor.position;
  return actor.anchor?.(bone,time) || localPoint(actor,[0,bone==='vfx_p_hit'?1.1:0,0]);
}
function anchorBasis(actor,bone,time) {
  if (!bone) return basis(actor.forward);
  return actor.anchorBasis?.(bone,time) || basis(actor.forward);
}
const live = actor => actor && actor.stats.chp>0 && actor.active!==false;

// Swept separating-axis test for a translating oriented hit box vs a live hurt box.
function contactFraction(origin, delta, a, aHalf, center, b, bHalf) {
  let lo=0, hi=1;
  const separation=sub(origin,center);
  for (const axis of [...a,...b,...a.flatMap(i=>b.map(j=>cross(i,j)))]) {
    if (dot(axis,axis)<1e-10) continue;
    const extent=a.reduce((s,dir,i)=>s+Math.abs(dot(dir,axis))*aHalf[i]+Math.abs(dot(b[i],axis))*bHalf[i],0);
    const start=dot(separation,axis), speed=dot(delta,axis);
    if (Math.abs(speed)<1e-9) { if (Math.abs(start)>extent) return null; continue; }
    const t0=(-extent-start)/speed, t1=(extent-start)/speed;
    lo=Math.max(lo,Math.min(t0,t1)); hi=Math.min(hi,Math.max(t0,t1));
    if(lo>hi) return null;
  }
  return lo;
}
const math = {
  Add:(a,b)=>a+b, Substract:(a,b)=>a-b, Multiply:(a,b)=>a*b, Divide:(a,b)=>b?a/b:0,
  Min:Math.min,Max:Math.max,Power:Math.pow,Sqrt:Math.sqrt,OneMinus:a=>1-a,DivRem:(a,b)=>a%b,
  Floor:Math.floor,Ceil:Math.ceil,Round:a=>Math.abs(a%1)===.5?2*Math.round(a/2):Math.round(a),
  Abs:Math.abs,Clamp:(a,b,c)=>Math.max(b,Math.min(c,a)),Lerp:(a,b,c)=>a+(b-a)*Math.max(0,Math.min(1,c))
};
// Modifiers belong to the receiver across skill packages. A replay replaces its stats object.
const movementByStats=new WeakMap();
const statusesByStats=new WeakMap(), modifiersByStats=new WeakMap();
let nextStatusLayerId=0;
function tableFor(store,stats){
  if(!store.has(stats))store.set(stats,new Map());
  return store.get(stats);
}
function normalizeStatusVar(type,raw){
  const num=Number.isFinite(raw)?raw:0;
  if(type===1)return Math.round(Math.max(-16777216,Math.min(16777216,num)));
  if(type===2)return num!==0?1:0;
  return Math.fround(num);
}
function buildStatusVars(def,overrides,contextVars){
  const vars={};
  const types=new Map();
  for(const v of def.variables||[])if(v?.uid&&v.uid!=='Layer'&&v.uid!=='TotalLayers')vars[v.uid]=v.value;
  for(const d of def.declaredVars||[]){
    if(!d?.uid||d.uid==='Layer'||d.uid==='TotalLayers')continue;
    types.set(d.uid,d.type);
    vars[d.uid]=normalizeStatusVar(d.type,d.defaultValue);
  }
  for(const ov of overrides||[]){
    if(!ov?.uid||ov.uid==='Layer'||ov.uid==='TotalLayers')continue;
    const src=ov.source?.trim();
    const raw=(src&&contextVars&&Object.prototype.hasOwnProperty.call(contextVars,src))?contextVars[src]:ov.value;
    vars[ov.uid]=types.has(ov.uid)?normalizeStatusVar(types.get(ov.uid),raw):raw;
  }
  return vars;
}
function resolveStatusDuration(def,vars){
  const key=def.durationVar?.trim();
  if(key&&vars&&Number.isFinite(vars[key])&&vars[key]>0)return vars[key];
  return def.duration;
}
function resolveAddLayers(def,n,contextVars){
  if(!def.layered)return 1;
  let layers=Math.max(1,n.buffAddLayers||1);
  const key=n.buffAddLayersVar?.trim();
  if(key&&contextVars&&Object.prototype.hasOwnProperty.call(contextVars,key)&&Number.isFinite(contextVars[key]))
    layers=Math.max(1,Math.round(contextVars[key]));
  return layers;
}
function removeModifierPrefix(stats,prefix){
  const all=modifiersByStats.get(stats);
  if(!all)return;
  for(const [attr,entries] of [...all.entries()]){
    for(const k of [...entries.keys()])if(typeof k==='string'&&k.startsWith(prefix))entries.delete(k);
    if(!entries.size)all.delete(attr);
  }
}
function writeStatusModifiers(stats,def,prefix,vars,count,until){
  if(!def.modifiers?.length)return;
  const all=tableFor(modifiersByStats,stats);
  def.modifiers.forEach((m,idx)=>{
    if(!m?.attribute||(m.op!==0&&m.op!==1))return;
    let base=m.value;
    const varKey=m.variableUid?.trim();
    if(m.readVariable&&varKey){
      if(vars&&Number.isFinite(vars[varKey]))base=vars[varKey];
      else{
        const decl=(def.declaredVars||[]).find(d=>d?.uid===varKey);
        if(decl)base=normalizeStatusVar(decl.type,decl.defaultValue);
      }
    }
    const val=Math.fround(m.op===0?base*count:Math.pow(base,count));
    if(!all.has(m.attribute))all.set(m.attribute,new Map());
    all.get(m.attribute).set(prefix+idx,{op:m.op,value:val,until,statusOwned:true});
  });
}
// Same UTF-16 FNV and SplitMix64 keys as Unity CombatRoll. Each named draw is independent.
function rollKey(seed,...parts){
  const u64=value=>BigInt.asUintN(64,value);
  for(let id of parts){
    if(typeof id==='string'){
      let hash=14695981039346656037n;
      for(let i=0;i<id.length;i++)hash=u64((hash^BigInt(id.charCodeAt(i)))*1099511628211n);
      id=hash;
    }
    let z=u64((seed^BigInt(id))+0x9e3779b97f4a7c15n);
    z=u64((z^(z>>30n))*0xbf58476d1ce4e5b9n);
    z=u64((z^(z>>27n))*0x94d049bb133111ebn);
    seed=z^(z>>31n);
  }
  return seed;
}
const actorKey=actor=>String(actor.randomId??actor.id);
const rollFloat=key=>Number(key>>40n)/16777216;
const passesRoll=(probability,key)=>probability>0 && (probability>=1||rollFloat(key)<probability);
function matchesSamplePointFilter(n,sp){
  if(!sp||!n.samplePointFilterMode)return true;
  if(sp.index<=0||sp.count<=0)return false;
  if(n.samplePointFilterMode===2)return sp.index===sp.count;
  const spec=(n.samplePointIndicesSpec||'').trim();
  if(!spec)return sp.index===1;
  for(const raw of spec.split(/[,，;；\s]+/)){
    if(!raw)continue;
    const m=raw.match(/^(-?\d+)\s*[-~]\s*(-?\d+)$/);
    if(m){
      let lo=Number(m[1]),hi=Number(m[2]);
      if(lo>hi)[lo,hi]=[hi,lo];
      if(sp.index>=lo&&sp.index<=hi)return true;
    }else if(Number(raw)===sp.index)return true;
  }
  return false;
}
function planarForward(v){
  if(!v)return [0,0,1];
  const len=Math.hypot(v[0]||0,v[2]||0);
  return len>1e-5?[(v[0]||0)/len,0,(v[2]||0)/len]:[0,0,1];
}
function rotateYaw(fwd,deg){
  if(!deg||Math.abs(deg)<=1e-4)return fwd;
  const rad=deg*Math.PI/180, cs=Math.cos(rad), sn=Math.sin(rad);
  return [fwd[0]*cs+fwd[2]*sn,0,-fwd[0]*sn+fwd[2]*cs];
}
function createCooldowns(catalog){
  const actors=new WeakMap(), durations=new Map((catalog?.skills||[]).map(s=>[s.id,s.seconds]));
  function remaining(actor,id,now){return Math.max(0,(actors.get(actor)?.get(id)??0)-now);}
  function start(actor,id,now,fallback=0,multiplier=1){
    const seconds=(durations.get(id)??fallback)*multiplier;
    if(seconds>0)tableFor(actors,actor).set(id,now+seconds);
    return seconds;
  }
  function apply(actor,uid,seconds,now){
    if(!Number.isFinite(seconds)||seconds<=0)return [];
    const changed=[];
    for(const id of catalog?.events.find(rule=>rule.uid===uid)?.skills||[]){
      const left=remaining(actor,id,now);
      if(left<=0)continue;
      const after=Math.max(0,left-seconds);
      actors.get(actor).set(id,now+after);
      changed.push({id,remaining:after});
    }
    return changed;
  }
  return {remaining,start,apply};
}
let tagDefinitions, tagsById=new Map(), tagsByStorage=new Map();
function tagDefinition(id){
  const definitions=scope.localBattleTagLibrary?.definitions;
  if(definitions!==tagDefinitions){
    tagDefinitions=definitions;
    tagsById=new Map((definitions||[]).map(tag=>[tag.Guid,tag]));
    tagsByStorage=new Map((definitions||[]).map(tag=>[tag.MccKey||tag.Guid,tag]));
  }
  return tagsById.get(id);
}
function side(actor){
  if(actor.tags?.includes('friendly'))return 1;
  if(actor.tags?.includes('hostile'))return -1;
  if(scope.localBattleTagLibrary?.units)return 0;
  return actor.tags?.includes('Player')?1:actor.tags?.includes('Enemy')?-1:0;
}
function tagMatches(actor,query){
  if(!actor || !query)return false;
  if(!query.guid && query.legacyKey)return !!query.exclude !== !!actor.tags?.includes(query.legacyKey);
  const wanted=tagDefinition(query.guid);
  if(!wanted)return false;
  const held=actor.tags;
  let found=held?.includes(wanted.MccKey||wanted.Guid)??false;
  if(held && !found && query.includeChildren){
    for(const id of held){
      if(tagsByStorage.get(id)?.Name.startsWith(wanted.Name+'.')){found=true;break;}
    }
  }
  return query.exclude ? !found : found;
}
function acceptsContact(n,caster,actor,aimed,fixedEnd=false){
  if(fixedEnd && n.recipients===0){
    if(actor===caster)return false;
    if(!n.hitTagMode)return side(caster)*side(actor)===-1;
  }else if(n.recipients===0 ? actor!==aimed : actor===caster)return false;
  if(!n.hitTagMode)return n.recipients===0||(n.tags||[]).some(t=>actor.tags.includes(t)||
    (t==='Player'&&side(actor)===1)||(t==='Enemy'&&side(actor)===-1));
  if(n.hitRelation && side(caster)*side(actor)!==(n.hitRelation===1?-1:1))return false;
  if(n.hitTagMode===3)return true;
  const filters=n.hitTagConditions||[];
  return filters.length>0 && (n.hitTagMode===2?filters.every(q=>tagMatches(actor,q)):filters.some(q=>tagMatches(actor,q)));
}
function vacantTagSlot(key){
  return '@unit-tag-empty/'+(key==='friendly'||key==='hostile'?'faction':'tag/'+encodeURIComponent(key))+'/';
}
function speed(actor,time){
  let result=actor.stats.speed??100;
  const active=movementByStats.get(actor.stats);
  if(active)for(const effect of active.values())result=Math.fround(result*effect.factor);
  const modifiers=modifiersByStats.get(actor.stats)?.get('speed');
  if(modifiers)for(const entry of modifiers.values()){
    if(time!==undefined?time>=entry.until:!entry.statusOwned)continue;
    const {op,value}=entry;
    result=Math.fround(op===1?result*value:op===2?value:result+value);
  }
  return result;
}
function attribute(actor,key,time){
  if(key==='speed')return speed(actor,time);
  let result=actor.stats[key];
  const modifiers=modifiersByStats.get(actor.stats)?.get(key);
  if(modifiers)for(const entry of modifiers.values()){
    if(time>=entry.until)continue;
    // MCC TempAttribute.GetValue uses a single sum for its Max and Min cases too.
    const {op,value}=entry;
    result=Math.fround(op===1?result*value:op===2?value:result+value);
  }
  return result;
}
function snapshot(actor,time){
  const snap={...actor.stats,speed:speed(actor,time)};
  for(const key of modifiersByStats.get(actor.stats)?.keys()||[])snap[key]=attribute(actor,key,time);
  return Object.freeze(snap);
}
let nextExternalRuntimeId=0;
function ensureRuntimeId(actor){
  if(!actor)return 0;
  if(!actor.runtimeId)actor.runtimeId=++nextExternalRuntimeId;
  return actor.runtimeId;
}
function createExternalScope(provider, caster){
  if(caster)ensureRuntimeId(caster);
  if(!provider)return null;
  function readCount(){
    if(Array.isArray(provider))return provider.length;
    if(typeof provider.getTargetCount==='function')return provider.getTargetCount();
    return Number(provider.targetCount||0);
  }
  function readAt(i){
    if(Array.isArray(provider))return provider[i]??null;
    return typeof provider.getTarget==='function'?provider.getTarget(i):null;
  }
  function readInfo(i, actor){
    if(!Array.isArray(provider)){
      if(typeof provider.tryGetTargetInfo==='function'){
        const res=provider.tryGetTargetInfo(i, actor);
        if(res)return res;
      }
      if(typeof provider.getTargetInfo==='function'){
        const res=provider.getTargetInfo(i, actor);
        if(res)return res;
      }
    }
    return {externalIndex:i};
  }
  function list(){
    const total=Math.max(0,readCount()), out=[], seen=new Set();
    for(let i=0;i<total;i++){
      const actor=readAt(i);
      if(!actor)continue;
      const id=ensureRuntimeId(actor);
      if(id && !seen.has(id)){seen.add(id);out.push(actor);}
    }
    return out;
  }
  function contains(actor){
    const targetId=ensureRuntimeId(actor);
    if(!targetId)return false;
    const total=Math.max(0,readCount());
    for(let i=0;i<total;i++){
      const item=readAt(i);
      if(item && ensureRuntimeId(item)===targetId)return true;
    }
    return false;
  }
  function getInfo(actor){
    const targetId=ensureRuntimeId(actor);
    if(!targetId)return null;
    const total=Math.max(0,readCount());
    for(let i=0;i<total;i++){
      const item=readAt(i);
      if(item && ensureRuntimeId(item)===targetId)return readInfo(i, item);
    }
    return null;
  }
  // Pre-assign RuntimeIds on initial capture so external entities immediately receive IDs.
  list();
  return {provider,list,contains,getInfo,get count(){return list().length;}};
}
function create(pkg, actors, notify=()=>{}, seed=0, externalTargetProvider=null) {
  if(pkg.version!==1) throw Error('不支持的技能包版本 '+pkg.version);
  let defaultExternalProvider=externalTargetProvider;
  const graphs=new Map(pkg.graphs.map(g=>[g.key,{...g,nodes:new Map(g.nodes.map(n=>[n.id,n]))}]));
  for(const g of graphs.values()) {
    for(const selection of g.selections||[]) g.nodes.get(selection.node).selection=selection;
  }
  const trackCastHits=[...graphs.values()].some(g=>g.selections?.length || [...g.nodes.values()].some(n=>n.aimRule?.maxTargets>0 || n.aimGates?.length));
  const main=graphs.get(pkg.entry), queue=[], shots=[], streams=new Map();
  let now=0, castNo=0, order=0;
  // Replay resets this skill instance. Only an actual random overflow advances its stream.
  let aimRandomState=pkg.id>>>0;
  function rosterTarget(targets, ordinal, shortfall){
    if(!targets.length)return null;
    const index=ordinal-1;
    if(index<targets.length)return targets[index];
    switch(shortfall){
      case 1:return targets[index%targets.length];
      case 2:return targets[targets.length-1];
      case 3:
        aimRandomState=(Math.imul(1664525,aimRandomState)+1013904223)>>>0;
        return targets[Math.floor(aimRandomState/4294967296*targets.length)];
      default:return null;
    }
  }
  function selectedListTarget(c, ordinal, shortfall, consumerId){
    const list=c.selectedTargets?.length?c.selectedTargets:(c.selectedTarget?[c.selectedTarget]:[]);
    if(!list.length)return null;
    const index=ordinal-1;
    if(index<list.length)return list[index];
    switch(shortfall){
      case 1:return list[index%list.length];
      case 2:return list[list.length-1];
      case 3:{
        const key=rollKey(c.roll,'selectedListOverflow',consumerId||'');
        return list[Number(key%BigInt(list.length))];
      }
      default:return null;
    }
  }
  const emit=(kind,c,n,detail={})=>notify({kind,cast:c.id,node:n?.id,elapsed:now-c.start,time:now,...detail},c.caster);
  const find=(g,id)=>{const n=g.nodes.get(id);if(!n)throw Error('缺少节点 '+id);return n;};
  const links=(n,i)=>n.inputs[i]?.links||[];
  function nextTarget(contact) {
    const candidate=contact?.next;
    return live(candidate)&&!contact.flight.visited.has(candidate)?candidate:null;
  }
  function entity(g,id,c){
    if(!id)return null;
    const n=find(g,id);
    if(n.op==='Branch')return entity(g,links(n,branchPort(g,n,c)+1)[0],c);
    if(n.type===3)return (c.externalScope?c.externalScope.list():actors).find(actor=>actor.id===n.key)||null;
    if(n.type===6 && (n.selectedListIndex||0)>0)return selectedListTarget(c,n.selectedListIndex,n.rosterShortfall||0,n.id);
    return [actors[0],c.caster,c.target,null,c.instance,nextTarget(c.contact),c.selectedTarget][n.type];
  }
  function matchesFilter(filter,c,actor,distanceSq,percent,refOrigin,refForward){
    switch(filter.kind){
      case 'TargetUnitTag':return tagMatches(actor,filter.tag);
      case 'TargetAlive':return live(actor);
      case 'TargetUnhit':return !c.contact?.flight.visited.has(actor);
      case 'TargetUnhitDuringCast':return !c.castHits?.has(actor);
      case 'TargetInRadius':return distanceSq<=filter.threshold*filter.threshold;
      case 'TargetInSector':{
        const origin=refOrigin||c.caster.position, fwd=refForward||c.caster.forward;
        const dx=actor.position[0]-origin[0], dz=actor.position[2]-origin[2];
        const squared=dx*dx+dz*dz;
        if(filter.threshold<0 || squared>filter.threshold*filter.threshold)return false;
        if(!squared || filter.angle>=360)return true;
        const [fx,,fz]=fwd;
        if(fx*fx+fz*fz<1e-10)return false;
        const bearing=Math.atan2(fz*dx-fx*dz,fx*dx+fz*dz)*180/Math.PI;
        const offset=((bearing-filter.yawOffset)%360+540)%360-180;
        return Math.abs(offset)<=Math.max(0,filter.angle)*.5+.0001;
      }
      case 'TargetLowHealth':return percent<=filter.threshold;
      default:throw Error('未知选目标筛选条件 '+filter.kind);
    }
  }
  function resolveCenter(rule,c,castEntry){
    const mode=castEntry?1:(rule.centerReference||0);
    if(mode===1)return {origin:c.caster.position,forward:c.caster.forward,excluded:null};
    if(mode===2){
      if(c.target)return {origin:c.target.position,forward:c.target.forward,excluded:rule.excludeCenterTarget?c.target:null};
      if(c.eventPoint)return {origin:c.eventPoint,forward:c.caster.forward,excluded:null};
      return null;
    }
    if(mode===3){
      if(!c.selectedTarget)return null;
      return {origin:c.selectedTarget.position,forward:c.selectedTarget.forward,excluded:rule.excludeCenterTarget?c.selectedTarget:null};
    }
    if(mode===4){
      if(!c.sampledPoint)return null;
      return {origin:c.sampledPoint.position,forward:c.sampledPoint.forward,excluded:null};
    }
    if(c.sampledPoint&&!c.contact)return {origin:c.sampledPoint.position,forward:c.sampledPoint.forward,excluded:null};
    return {origin:c.eventPoint||c.caster.position,forward:c.caster.forward,excluded:null};
  }
  function selectTargetCandidates(rule,c,extra,encounterOrder,castEntry=false) {
    const center=resolveCenter(rule,c,castEntry);
    if(!center)return {actors:[],distances:[]};
    const pool=rule.candidatePool||(rule.sceneEnemies?1:0), casterSide=side(c.caster);
    const hasExt=!!c.externalScope;
    const baseActors=hasExt?c.externalScope.list():actors;
    let list;
    if(hasExt && pool===0 && !castEntry && c.targets?.length){
      list=c.targets.filter(a=>c.externalScope.contains(a));
    }else{
      const effectivePool=hasExt&&pool===0?(casterSide?1:4):pool;
      list=effectivePool===1?(casterSide?baseActors.filter(actor=>actor!==c.caster&&casterSide*side(actor)===-1):[])
        :effectivePool===2?(casterSide?baseActors.filter(actor=>side(actor)===casterSide):[])
        :effectivePool===3?(casterSide?baseActors.filter(actor=>actor!==c.caster&&side(actor)===casterSide):[])
        :effectivePool===4?baseActors
        :c.targets;
    }
    const prioritySpecs=rule.priorityEntries?.length
      ?rule.priorityEntries
      :(rule.priorities||[]).map(kind=>({kind,descending:false,attributeUid:''}));
    const matches=[], seen=new Set();
    const maxDist=rule.centerMaxDistance>0?rule.centerMaxDistance:0;
    for(const actor of list){
      if(!actor||actor.active===false||actor===center.excluded||seen.has(actor))continue;
      seen.add(actor);
      const delta=sub(actor.position,center.origin), distanceSq=dot(delta,delta);
      if(maxDist>0 && distanceSq>maxDist*maxDist)continue;
      const health=actor.stats.chp, maxHealth=actor.stats.hp??actor.maxHp;
      const percent=maxHealth>0?100*health/maxHealth:Infinity;
      if(!(rule.filters||[]).every(filter=>matchesFilter(filter,c,actor,distanceSq,percent,center.origin,center.forward)) || (extra && !extra(actor)))continue;
      const keys=prioritySpecs.map(spec=>{
        switch(spec.kind){
          case 'TargetListOrder':{const i=c.targets.indexOf(actor);return i<0?Infinity:i;}
          case 'TargetNearest':return distanceSq;
          case 'TargetLeastHealth':return health;
          case 'TargetLeastHealthPercent':return percent;
          case 'TargetAttributePriority':{
            const val=spec.attributeUid?attribute(actor,spec.attributeUid,now):0;
            return Number.isFinite(val)?val:0;
          }
          default:throw Error('未知目标排序 '+spec.kind);
        }
      });
      encounterOrder?.set(actor,matches.length);
      matches.push({actor,keys,distance:Math.sqrt(Math.max(0,distanceSq))});
    }
    matches.sort((a,b)=>{
      for(let i=0;i<prioritySpecs.length;i++){
        if(a.keys[i]===b.keys[i])continue;
        const cmp=a.keys[i]<b.keys[i]?-1:1;
        return prioritySpecs[i].descending&&prioritySpecs[i].kind!=='TargetListOrder'?-cmp:cmp;
      }
      const left=String(a.actor.id), right=String(b.actor.id);
      return left<right?-1:left>right?1:0;
    });
    const sliced=rule.unlimitedTargets?matches:matches.slice(0,Math.max(1,rule.maxTargets||1));
    return {actors:sliced.map(m=>m.actor),distances:sliced.map(m=>m.distance)};
  }
  function selectTargets(rule,c,extra,encounterOrder,castEntry=false) {
    return selectTargetCandidates(rule,c,extra,encounterOrder,castEntry).actors;
  }
  function canSteer(g,n,seen=new Set()){
    if(n.op==='RedirectProjectile')return true;
    if((n.op!=='SelectTarget' && n.op!=='CountTargets' && n.op!=='SampleAreaPoints' && n.op!=='Branch')||seen.has(n.id))return false;
    seen.add(n.id);
    return n.outputs.some(p=>p.links.some(link=>canSteer(g,find(g,link),seen)));
  }
  function value(g,id,c) {
    const n=find(g,id);
    if(n.op==='Branch')return value(g,links(n,branchPort(g,n,c)+1)[0],c);
    if(n.op==='Math'){
      const fn=math[n.key];if(!fn)throw Error('不支持数学节点 '+n.key);
      return Math.fround(fn(...n.inputs.filter(p=>p.links.length).map(p=>value(g,p.links[0],c))));
    }
    if(n.type===0)return n.value;
    if(n.type===2)return c.vars[n.key]??n.value;
    if(n.type===3){
      const lo=Math.min(n.value??0,n.duration??0), hi=Math.max(n.value??0,n.duration??0);
      return lo===hi?lo:Math.fround(lo+rollFloat(rollKey(c.roll,'variable',n.id))*(hi-lo));
    }
    const owner=entity(g,links(n,0)[0],c);
    const result=owner===c.caster?c.snap[n.key]:attribute(owner,n.key,now);
    if(!Number.isFinite(result)) throw Error('缺少属性 '+n.key);
    return result;
  }
  function branchPort(g,n,c){return links(n,0).every(k=>condition(g,k,c))?0:1;}
  function condition(g,id,c) {
    const n=find(g,id);
    if(n.op==='Trigger')return links(n,0).every(k=>condition(g,k,c));
    if(n.op==='StatusCondition'){
      const target=entity(g,links(n,0)[0],c);
      if(!target)return false;
      const state=statusesByStats.get(target.stats)?.get(n.strings[0])||movementByStats.get(target.stats)?.get(n.strings[0]);
      const layers=state&&now<=state.expires?(state.vars?.Layer??1):0;
      return [layers>0,layers<=0,layers>n.ints[1],layers<n.ints[2]][n.ints[0]]===true;
    }
    if(n.op==='CheckUnitTag')return tagMatches(entity(g,links(n,0)[0],c),
      {guid:n.strings[0],exclude:n.ints[0]===1,includeChildren:n.ints[1]===1});
    if(n.op==='Tag'){
      const tags=entity(g,links(n,0)[0],c)?.tags;
      if(!tags)return false;
      if(n.ints[0]===0)return n.strings.every(key=>!key||tags.includes(key));
      const any=n.strings.some(key=>tags.includes(key));
      return n.ints[0]===1?any:!any;
    }
    if(n.op==='TagCompare'){
      const a=entity(g,links(n,0)[0],c)?.tags, b=entity(g,links(n,1)[0],c)?.tags, i=n.ints[0];
      if(!a||!b||i<0||i>=a.length||i>=b.length)return false;
      return n.ints[1]===0?a[i]===b[i]:a[i]!==b[i];
    }
    if(n.op==='ConditionGroup'){
      const values=links(n,0).map(k=>condition(g,k,c));
      switch(n.key){
        case 'And':return values.every(Boolean);
        case 'Or':return values.some(Boolean);
        case 'Nor':return !values.some(Boolean);
        case 'Xor':return values.some(Boolean)&&!values.every(Boolean);
      }
    }
    if(n.op==='EntityExist'){
      const actor=entity(g,links(n,0)[0],c);
      return n.ints[0]===2?!!actor&&actor.active!==false:n.ints[0]===1?!actor:!!actor;
    }
    if(n.op==='VariableCompare'){
      const a=value(g,links(n,0)[0],c), b=value(g,links(n,1)[0],c);
      return [a>b,a>=b,a===b,a<=b,a<b,a!==b][n.ints?.[0]??0]===true;
    }
    if(n.op==='VariableRange'){
      const x=value(g,links(n,0)[0],c), a=value(g,links(n,1)[0],c), b=value(g,links(n,2)[0],c);
      if(Number.isNaN(x)||Number.isNaN(a)||Number.isNaN(b))return false;
      const mode=n.ints?.[0]??0, scopeMode=n.ints?.[1]??0;
      const inside=[x>=a&&x<=b,x>a&&x<b,x>=a&&x<b,x>a&&x<=b][mode]===true;
      return scopeMode===1?!inside:inside;
    }
    if(n.op!=='AngleDifference')throw Error('未支持条件 '+n.op);
    const a=entity(g,links(n,0)[0],c), b=entity(g,links(n,1)[0],c);
    if(!a||!b)return false;
    const lhs=scale(a.forward,n.ints[0]===3?-1:1);
    const rhs=n.ints[0]<2?scale(b.forward,n.ints[0]===0?-1:1):sub(b.position,a.position);
    if(n.flags[0])rhs[1]=lhs[1];
    const deg=length(rhs)?Math.acos(Math.min(1,Math.max(-1,dot(unit(lhs),unit(rhs)))))*180/Math.PI:0;
    const limit=value(g,links(n,2)[0],c);
    return [deg>limit,Math.abs(deg-limit)<1,deg<limit][n.ints[1]];
  }
  function later(time,run) {queue.push({time,run,order:order++});queue.sort((a,b)=>a.time-b.time||a.order-b.order);}
  function schedule(g,ids,c,detached=false) {
    for(const id of ids) {
      const n=find(g,id);
      if(n.op==='Branch'){schedule(g,n.outputs[branchPort(g,n,c)].links,c,detached);continue;}
      const step=Math.max(.01,n.interval);
      const count=n.type===0?1:n.type===1?n.count:1+Math.floor(n.duration/step);
      const decision=c.contact&&canSteer(g,n)?c.contact:null;
      if(decision){
        decision.pending+=count;
        if(c.legHit)decision.legPending+=count;
      }
      for(let i=0;i<count;i++)later(now+n.at+i*step,()=>{
        try {
          if((!detached&&c.token.interrupted)||!matchesSamplePointFilter(n,c.sampledPoint)||
            !n.inputs.filter(p=>p.type==='ConditionIn').every(p=>p.links.every(k=>condition(g,k,c))))return;
          if(n.op==='FormulaImpact')settle(g,n,c,i);
          else execute(g,n,{...c,roll:rollKey(c.roll,'release',n.id,i)});
        } finally {
          if(decision){
            decision.pending--;
            if(c.legHit)decision.legPending--;
            resolveRedirect(decision);
          }
        }
      });
    }
  }
  function formula(key,c){const g=graphs.get(key);return value(g,g.output,c);}
  function settle(g,n,c,ordinal){
    const caster=entity(g,links(n,1)[0],c),target=entity(g,links(n,2)[0],c);
    if(!caster||!live(target))return;
    const level=Math.round(value(g,links(n,3)[0],c));
    const segment=n.segment+ordinal;
    const vars={...c.vars,'skill.level':level,'hit.index':segment,'hit.share':1};
    if(n.levels?.length){
      const row=n.levels.find(r=>r.level===level);
      if(!row)throw Error('缺少技能等级 '+level);
      for(const f of row.fields)vars['level.'+f.key]=f.value;
    }
    const settlement={...c,caster,target,vars,snap:caster===c.caster?c.snap:snapshot(caster,now)};
    const key=rollKey(c.roll,'formulaImpact',n.id,actorKey(target),ordinal);
    let damage=0,shield=0,power=c.power??1;
    for(const s of n.stages){
      // Rank applies once to this segment after its formula and before shield absorption.
      if(power!==1&&(s.kind==='Vulnerability'||s.kind==='Shield'||s.kind==='ApplyHealth')){
        damage*=power;
        power=1;
      }
      vars['hit.value']=vars['hit.raw']=damage;
      switch(s.kind){
        case 'BaseDamage': damage=vars['hit.total']=Math.max(0,formula(s.formula,settlement));break;
        case 'HitChance': {
          const chance=formula(s.formula,settlement);
          if(!passesRoll(chance,rollKey(key,'hit'))){
            emit('evade',c,n,{target:target.id,segment,chance});return;
          }
          break;
        }
        case 'SegmentShare': vars['hit.share']=Math.fround((n.shares?.[ordinal]??n.share)*Math.fround(.01)); damage=Math.fround(damage*vars['hit.share']);break;
        case 'ModifyDamage':
          if(!s.conditionChance||passesRoll(formula(s.conditionChance,settlement),rollKey(key,s.id,'apply')))
            damage=formula(s.formula,settlement);
          break;
        case 'Vulnerability': if(target.weakUntil>now)damage=Math.floor(damage*(1+target.weakPercent/100)+.5);break;
        case 'Shield': shield=target.shieldUntil>now?Math.min(target.shield,Math.max(0,damage)):0;damage-=shield;break;
        case 'ApplyHealth': {
          const before=target.stats.chp,amount=Math.max(0,damage);
          const loss=target.guardDamage?target.guardDamage(amount):amount;
          target.stats.chp=Math.fround(Math.max(0,before-loss));
          if(shield)target.shield-=shield;
          emit('hit',c,n,{sourceNode:c.sourceNode,projectileNode:c.projectileNode,target:target.id,segment,loss:before-target.stats.chp,shield,hp:target.stats.chp});
          if(n.outputs.length)dispatchContact(g,n,settlement,target,null,localPoint(target,target.hurtCenter));
          break;
        }
        default:throw Error('不支持的结算环节 '+s.kind);
      }
    }
  }
  function changeMovementStatus(child,def,n,c,target,vars,dur,addLayers){
    let states=movementByStats.get(target.stats);
    if(!states){states=new Map();movementByStats.set(target.stats,states);}
    const existing=states.get(def.key);
    const perLayer=Number.isFinite(vars['每层移速倍率'])?vars['每层移速倍率']:def.speedPerLayer;
    const maxLayer=Math.max(1,def.maxLayer||1);
    if(existing&&now<=existing.expires){
      for(let i=0;i<addLayers;i++){
        if(def.layered)existing.layer=Math.min(existing.layer+1,maxLayer);
        if(def.extendDuration)existing.expires+=dur;
        if(!def.disableRefresh)existing.expires=Math.max(existing.expires,now+dur);
      }
      existing.perLayer=perLayer;
      Object.assign(existing.vars,vars,{Layer:existing.layer,TotalLayers:existing.layer});
      existing.update();
      return;
    }
    let initLayer=1, initExpires=now+dur;
    for(let i=1;i<addLayers;i++){
      if(def.layered)initLayer=Math.min(initLayer+1,maxLayer);
      if(def.extendDuration)initExpires+=dur;
      if(!def.disableRefresh)initExpires=Math.max(initExpires,now+dur);
    }
    const stateVars={...vars,Layer:initLayer,TotalLayers:initLayer};
    const state={def,layer:initLayer,perLayer,vars:stateVars,factor:Math.fround(Math.pow(perLayer,initLayer)),
      expires:initExpires,update,dispelOne,removeAll};
    const context={...c,target,vars:stateVars,status:def.key,movement:state};
    function notifyChange(kind,layer){
      emit(kind,c,n,{target:target.id,status:def.key,layer,expires:state.expires});
    }
    function update(){
      state.vars.Layer=state.vars.TotalLayers=state.layer;
      state.factor=Math.fround(Math.pow(state.perLayer,state.layer));
      notifyChange('statusUpdate',state.layer);
    }
    function dispelOne(){
      if(states.get(def.key)!==state||now>state.expires||!def.dispellable)return 0;
      if(state.layer<=1)return removeAll();
      state.layer--;
      update();
      return 1;
    }
    function removeAll(){
      if(states.get(def.key)!==state)return 0;
      const removed=now<=state.expires?state.layer:0;
      states.delete(def.key);
      state.vars.Layer=state.vars.TotalLayers=0;
      notifyChange('statusEnd',0);
      return removed;
    }
    function tick(){
      if(states.get(def.key)!==state||now>state.expires+1e-7||!live(target))return;
      if(child)schedule(child,find(child,child.root).outputs[0].links,
        {...context,vars:{...state.vars,Layer:state.layer,TotalLayers:state.layer}},true);
      later(now+def.interval,tick);
    }
    function expire(){
      if(states.get(def.key)!==state)return;
      if(now<state.expires)later(state.expires+1e-6,expire);else removeAll();
    }
    states.set(def.key,state);
    notifyChange('statusStart',state.layer);
    later(now+def.interval,tick);later(state.expires+1e-6,expire);
  }
  function removeOrDispelStatuses(g,n,c,target,dispel){
    let removedLayers=0, removedCount=0;
    const statuses=statusesByStats.get(target.stats);
    const movements=movementByStats.get(target.stats);
    function applyEntry(entry){
      if(!entry||now>entry.expires)return;
      const delta=dispel?entry.dispelOne?.()??0:entry.removeAll?.()??0;
      if(delta>0){removedLayers+=delta;removedCount++;}
    }
    if(n.buffByTag){
      const wanted=n.buffTag?.trim();
      if(wanted){
        if(statuses)for(const entry of [...statuses.values()])if(entry.def?.tags?.includes(wanted))applyEntry(entry);
        if(movements)for(const entry of [...movements.values()])if(entry.def?.tags?.includes(wanted))applyEntry(entry);
      }
    }else if(links(n,2).length){
      const id=Math.floor(value(g,links(n,2)[0],c));
      const def=pkg.statuses.find(s=>s.id===id);
      if(def){
        applyEntry(statuses?.get(def.key));
        applyEntry(movements?.get(def.key));
      }
    }
    const outLinks=n.outputs?.[0]?.links||[];
    if(outLinks.length){
      schedule(g,outLinks,{...c,vars:{...c.vars,'status.removedLayers':removedLayers,'status.removedCount':removedCount}},!!c.sourceNode);
    }
  }
  function addStatus(g,n,c) {
    const target=entity(g,links(n,1)[0],c);
    if(!target)return;
    const op=n.ints?.[0]??0;
    if(op===1||op===2){removeOrDispelStatuses(g,n,c,target,op===1);return;}
    if(!live(target)||!links(n,2).length)return;
    const def=pkg.statuses.find(s=>s.id===Math.floor(value(g,links(n,2)[0],c)));
    if(!def)return;
    const addLayers=resolveAddLayers(def,n,c.vars);
    const vars=buildStatusVars(def,n.buffOverrides,c.vars);
    const dur=resolveStatusDuration(def,vars);
    if(def.movementSpeed){changeMovementStatus(def.graph?graphs.get(def.graph):null,def,n,c,target,vars,dur,addLayers);return;}
    const statuses=tableFor(statusesByStats,target.stats);
    const key=def.key, maxLayer=Math.max(1,def.maxLayer||1);
    const child=def.graph?graphs.get(def.graph):null;
    const old=statuses.get(key);
    if(def.layered&&def.stackingMode===1){
      const added=!(old&&old.independent&&old.layers.length>0&&now<=old.expires);
      const status=added?{def,independent:true,layers:[],expires:0,vars:{...vars,Layer:0,TotalLayers:0}}:old;
      if(added){
        removeModifierPrefix(target.stats,'status:'+key+'#');
        statuses.set(key,status);
      }
      function syncSummary(){
        status.layers=status.layers.filter(l=>!l.removed);
        if(!status.layers.length){
          removeModifierPrefix(target.stats,'status:'+key+'#');
          status.vars.Layer=status.vars.TotalLayers=0;
          status.expires=0;
          if(statuses.get(key)===status){
            statuses.delete(key);
            emit('statusEnd',c,n,{target:target.id,actor:target,status:key,vfx:def.vfx||''});
          }
          return;
        }
        status.expires=Math.max(...status.layers.map(l=>l.expires));
        const latest=status.layers[status.layers.length-1].vars;
        status.vars={...latest,Layer:status.layers.length,TotalLayers:status.layers.length};
        if(def.vulnPercent>0){
          target.weakPercent=Math.max(target.weakUntil>now?(target.weakPercent||0):0,def.vulnPercent);
          target.weakUntil=Math.max(target.weakUntil||0,status.expires);
        }
      }
      function evictEarliest(){
        if(!status.layers.length)return;
        const earliest=status.layers.reduce((best,cur)=>
          (cur.expires<best.expires||(cur.expires===best.expires&&cur.layerId<best.layerId))?cur:best);
        earliest.removed=true;
        removeModifierPrefix(target.stats,'status:'+key+'#L'+earliest.layerId+'#');
        status.layers=status.layers.filter(l=>!l.removed);
      }
      status.dispelOne=()=>{
        if(!def.dispellable||statuses.get(key)!==status||!status.layers.length)return 0;
        evictEarliest();
        syncSummary();
        if(status.layers.length)emit('statusUpdate',c,n,{target:target.id,actor:target,status:key,layer:status.layers.length,vfx:def.vfx||'',expires:status.expires});
        return 1;
      };
      status.removeAll=()=>{
        if(statuses.get(key)!==status)return 0;
        const prev=status.layers.length;
        for(const l of status.layers)l.removed=true;
        status.layers=[];
        syncSummary();
        return prev;
      };
      for(let i=0;i<addLayers;i++){
        if(status.layers.length>=maxLayer)evictEarliest();
        const layer={layerId:++nextStatusLayerId,expires:now+dur,vars:{...vars},caster:c.caster,snap:c.snap,removed:false};
        status.layers.push(layer);
        writeStatusModifiers(target.stats,def,'status:'+key+'#L'+layer.layerId+'#',layer.vars,1,layer.expires+1e-6);
        function tickLayer(){
          if(!child||layer.removed||statuses.get(key)!==status||now>layer.expires+1e-7||!live(target))return;
          const tickCtx={...c,caster:layer.caster,snap:layer.snap,target,status:key,
            vars:{...layer.vars,Layer:1,TotalLayers:status.layers.length}};
          schedule(child,find(child,child.root).outputs[0].links,tickCtx,true);
          later(now+def.interval,tickLayer);
        }
        function expireLayer(){
          if(layer.removed||statuses.get(key)!==status)return;
          if(layer.expires>now){later(layer.expires+1e-6,expireLayer);return;}
          layer.removed=true;
          removeModifierPrefix(target.stats,'status:'+key+'#L'+layer.layerId+'#');
          syncSummary();
        }
        if(child)later(now+def.interval,tickLayer);
        later(layer.expires+1e-6,expireLayer);
      }
      syncSummary();
      emit(added?'statusStart':'statusUpdate',c,n,{target:target.id,actor:target,status:def.key,layer:status.layers.length,vfx:def.vfx||'',expires:status.expires});
      return;
    }
    if(old&&!old.independent&&now<=old.expires){
      for(let i=0;i<addLayers;i++){
        if(def.layered)old.layer=Math.min(maxLayer,old.layer+1);
        if(def.extendDuration)old.expires+=dur;
        if(!def.disableRefresh)old.expires=Math.max(old.expires,now+dur);
      }
      if(!def.layered){old.caster=c.caster;old.snap=c.snap;}
      old.baseVars={...vars};
      old.refreshDeclarative();
      emit('statusUpdate',c,n,{target:target.id,actor:target,status:def.key,layer:old.layer,vfx:def.vfx||'',expires:old.expires});
      return;
    }
    removeModifierPrefix(target.stats,'status:'+key+'#');
    let initLayer=1, initExpires=now+dur;
    for(let i=1;i<addLayers;i++){
      if(def.layered)initLayer=Math.min(maxLayer,initLayer+1);
      if(def.extendDuration)initExpires+=dur;
      if(!def.disableRefresh)initExpires=Math.max(initExpires,now+dur);
    }
    const status={def,independent:false,layer:initLayer,expires:initExpires,caster:c.caster,snap:c.snap,
      baseVars:{...vars},vars:{...vars,Layer:initLayer,TotalLayers:initLayer},refreshDeclarative,dispelOne,removeAll};
    function refreshDeclarative(){
      status.vars={...status.baseVars,Layer:status.layer,TotalLayers:status.layer};
      removeModifierPrefix(target.stats,'status:'+key+'#');
      if(def.modifiers?.length){
        writeStatusModifiers(target.stats,def,'status:'+key+'#S#',status.baseVars,status.layer,status.expires+1e-6);
      }
      if(def.vulnPercent>0){
        target.weakPercent=Math.max(target.weakUntil>now?(target.weakPercent||0):0,def.vulnPercent);
        target.weakUntil=Math.max(target.weakUntil||0,status.expires);
      }
    }
    function dispelOne(){
      if(!def.dispellable||statuses.get(key)!==status||now>status.expires)return 0;
      if(status.layer<=1)return removeAll();
      status.layer--;
      refreshDeclarative();
      emit('statusUpdate',c,n,{target:target.id,actor:target,status:key,layer:status.layer,vfx:def.vfx||'',expires:status.expires});
      return 1;
    }
    function removeAll(){
      if(statuses.get(key)!==status)return 0;
      const prev=now<=status.expires?status.layer:0;
      statuses.delete(key);
      removeModifierPrefix(target.stats,'status:'+key+'#');
      status.vars.Layer=status.vars.TotalLayers=0;
      emit('statusEnd',c,n,{target:target.id,actor:target,status:def.key,vfx:def.vfx||''});
      return prev;
    }
    statuses.set(key,status);
    refreshDeclarative();
    emit('statusStart',c,n,{target:target.id,actor:target,status:def.key,layer:status.layer,vfx:def.vfx||'',expires:status.expires});
    function tick(){
      if(!child||statuses.get(key)!==status||now>status.expires+1e-7||!live(target))return;
      const tickCtx={...c,caster:status.caster,snap:status.snap,target,status:def.key,
        vars:{...status.baseVars,Layer:status.layer,TotalLayers:status.layer}};
      schedule(child,find(child,child.root).outputs[0].links,tickCtx,true);
      later(now+def.interval,tick);
    }
    function expire(){
      if(statuses.get(key)!==status)return;
      if(status.expires>now){later(status.expires+1e-6,expire);return;}
      removeAll();
    }
    if(child)later(now+def.interval,tick);
    later(status.expires+1e-6,expire);
  }
  function launch(g,n,c){
    const caster=entity(g,links(n,1)[0],c);
    if(!live(caster))return;
    const sp=c.sampledPoint, usage=sp?(n.sampledPointUsage||0):0;
    const toFixed=usage===2||usage===3;
    const ruleAim=n.aimRule?.maxTargets>0;
    let aimed=null;
    if(!toFixed){
      if(!ruleAim)aimed=n.castTargetIndex>0?rosterTarget(c.targets,n.castTargetIndex,n.rosterShortfall):entity(g,links(n,2)[0],c);
      if(ruleAim || n.aimGates?.length){
        const allowed=(n.aimGates||[]).map(gate=>gate.rule?.maxTargets>0 ? new Set(selectTargets(gate.rule,c)) : gate.filter);
        const eligible=actor=>allowed.every(gate=>{
          if(gate instanceof Set)return gate.has(actor);
          if(!gate?.kind)return false;
          const delta=sub(actor.position,c.eventPoint||caster.position), hp=actor.stats.hp??actor.maxHp;
          return matchesFilter(gate,c,actor,dot(delta,delta),hp>0?100*actor.stats.chp/hp:Infinity);
        });
        if(ruleAim){
          const targets=selectTargets(n.aimRule,c,eligible);
          aimed=rosterTarget(targets,Math.max(1,n.castTargetIndex||0),n.rosterShortfall);c={...c,targets};
        }else{
          if(!aimed || !eligible(aimed))return;
          c={...c,targets:c.targets.filter(eligible)};
        }
      }
      if(!live(aimed))return;
    }
    const socketBasis=anchorBasis(caster,n.bone,now);
    const launchBasis=n.offsetSpace===1?socketBasis:basis(caster.forward);
    let start;
    if(usage===3){
      const dropOff=hasVec(n.sampledPointSpawnOffset)?xyz(n.sampledPointSpawnOffset):[0,10,0];
      start=add(sp.position,dropOff);
    }else if(usage===1){
      const spBasis=basis(sp.forward);
      const off=hasVec(n.sampledPointSpawnOffset)?xyz(n.sampledPointSpawnOffset):xyz(n.from);
      start=add(sp.position,rotate(off,spBasis));
    }else{
      start=add(anchor(caster,n.bone,now),rotate(xyz(n.from),launchBasis));
    }
    const fixedEnd=toFixed?add(sp.position,rotate(xyz(n.to),basis(sp.forward))):null;
    const upRef=n.inheritSocketRoll?socketBasis[1]:null;
    const flight={g,n,c,caster,born:now,visited:new Set(),cursor:aimed?c.targets.indexOf(aimed):-1,contact:null,upRef,fixedEnd};
    startLeg(flight,start,aimed,false,fixedEnd);
    shots.push(flight);emit('launch',c,n,{target:aimed?.id??null,point:fixedEnd||undefined,shot:flight});
  }
  function shotFrame(f,from,to){
    const n=f.n, straight=!n.trajectory||n.trajectory===3;
    const useTangent=n.trajectory===3||(!straight&&n.pathFacing===1);
    let forward;
    if(useTangent){
      const step=to?sub(to,from):[0,0,0];
      forward=length(step)>1e-6?unit(step):f.dir;
    }else{
      const aim=sub(f.end,from);
      forward=n.trajectory&&length(aim)>1e-6?unit(aim):f.dir;
    }
    let frame=basisWithUp(forward,f.upRef);
    if(!straight&&n.syncVisualRoll&&Math.abs(n.trajectoryRoll||0)>1e-4)
      frame=composeBasis(frame,quatBasis(quatAngleAxis(-n.trajectoryRoll,axes[2])));
    if(hasVec(n.visualRotation))
      frame=composeBasis(frame,quatBasis(quatEuler(xyz(n.visualRotation))));
    return frame;
  }
  function startLeg(f,start,aimed,trackingUpdate=false,fixedEnd=null){
    if(!trackingUpdate)f.legBorn=now;
    const n=f.n, end=fixedEnd||add(anchor(aimed,n.targetBone,now),rotate(xyz(n.to),basis(aimed.forward)));
    const line=sub(end,start),dir=length(line)?unit(line):f.caster.forward;
    const distance=length(line),accel=n.acceleration;
    const speed=trackingUpdate?Math.max(0,n.speed+accel*(now-f.legBorn)):n.speed;
    const timed=n.progressMode===1&&n.trajectory!==3, duration=Math.max(.001,n.flightSeconds||0);
    if(!timed&&speed<=0&&!n.followTarget)throw Error('按速度推进的投射物需要正初速');
    const reach=!timed&&accel<0?Math.min(distance,-speed*speed/(2*accel)):distance;
    const timeAt=d=>timed?(distance?duration*d/distance:0):d===0?0:2*d/(speed+Math.sqrt(Math.max(0,speed*speed+2*accel*d)));
    const at=t=>timed?distance*Math.min(1,t/duration):Math.min(reach,Math.max(0,(speed+.5*accel*t)*t));
    Object.assign(f,{aimed,fixedEnd,start,end,dir,basis:basisWithUp(dir,f.upRef),legStart:now,reach,timeAt,at,endTime:now+(timed?duration:timeAt(reach)),contact:null});
    if(n.followTarget&&!fixedEnd){
      if(speed<=0){f.endTime=now;f.position=()=>f.contact?.point??start;return;}
      f.endTime=Math.min(f.endTime,f.legBorn+n.trackingTimeout);
    }
    f.position=t=>{
      if(f.contact)return f.contact.point;
      const elapsed=Math.max(0,Math.min(t,f.endTime)-f.legStart);
      const u=timed?elapsed/duration:distance?at(elapsed)/distance:1;
      const linePoint=add(start,scale(dir,at(elapsed)));
      if(!n.trajectory||u<=0||u>=1)return linePoint;
      let offset;
      if(n.trajectory===1){
        offset=scale(xyz(n.amplitude),Math.sin(Math.PI*Math.min(16,Math.max(1,n.halfWaves))*u));
      }else{
        let lo=0,hi=1,from=[0,0,0],to=[0,0,0];
        for(const point of n.pathPoints||[]){
          if(point.progress<=0||point.progress>=1)continue;
          if(point.progress<=u&&point.progress>=lo){lo=point.progress;from=xyz(point.offset);}
          if(point.progress>u&&point.progress<hi){hi=point.progress;to=xyz(point.offset);}
        }
        const k=(u-lo)/(hi-lo);
        offset=add(from,scale(sub(to,from),k*k*(3-2*k)));
      }
      return add(linePoint,rotate(offset,f.basis));
    };
  }
  function finishShot(f){
    const index=shots.indexOf(f);
    if(index<0)return;
    const point=f.position(now);
    shots.splice(index,1);
    f.contact=null;
    emit('projectileEnd',f.c,f.n,{shot:f,point});
  }
  function redirect(g,n,c){
    const contact=c.contact;
    if(!contact||contact.flight.contact!==contact)return;
    const next=entity(g,links(n,1)[0],c);
    if(!live(next)||contact.flight.visited.has(next)||(!c.targets.includes(next)&&next!==c.selectedTarget&&!c.selectedTargets?.includes(next)))return;
    const slot=c.legHit?'legChoice':'commonChoice';
    if(!contact[slot])contact[slot]={next,g,n,c};
  }
  function resolveRedirect(contact){
    const f=contact.flight;
    if(f.contact!==contact)return;
    const choice=live(contact.legChoice?.next)?contact.legChoice:
      !contact.legPending && live(contact.commonChoice?.next)?contact.commonChoice:null;
    if(!choice){
      if(!contact.pending)finishShot(f);
      return;
    }
    const {next,g,n,c}=choice;
    f.cursor=c.targets.indexOf(next);
    f.arrival=n.outputs.some(p=>p.type==='BranchOutAction'&&p.links.length)?{g,n,c}:null;
    startLeg(f,contact.point,next);
    emit('redirect',f.c,f.n,{shot:f,point:contact.point,target:next.id});
  }
  function nextContact(f,until){
    const n=f.n;
    if(f.contact)return null;
    if(!f.fixedEnd&&n.recipients===0&&!live(f.aimed))return {time:now};
    if(!f.fixedEnd&&n.followTarget&&live(f.aimed)&&now<f.legBorn+n.trackingTimeout){
      const aim=add(anchor(f.aimed,n.targetBone,now),rotate(xyz(n.to),basis(f.aimed.forward)));
      if(length(sub(aim,f.end))>1e-7)startLeg(f,f.position(now),f.aimed,true);
    }
    const lo=Math.max(now,f.legBorn+n.open), hi=Math.min(until,f.endTime,n.window>0?f.legBorn+n.open+n.window:Infinity);
    let best=null;
    if(hi>=lo && xyz(n.size).every(v=>v>0)){
      const collisionPool=f.c.externalScope?f.c.externalScope.list():actors;
      const eligible=collisionPool.filter(actor=>!f.visited.has(actor)&&live(actor)&&(n.mask&(1<<actor.layer))&&
        acceptsContact(n,f.caster,actor,f.aimed,!!f.fixedEnd));
      let begin=lo;
      while(eligible.length){
        let end=hi;
        if(n.trajectory&&f.reach>0){
          const total=length(sub(f.end,f.start));
          const u=f.at(begin-f.legStart)/total;
          const maxStep=n.trajectory===1?.125/Math.min(16,Math.max(1,n.halfWaves)):.0625;
          let next=Math.min(1,u+maxStep);
          for(const point of n.pathPoints||[])
            if(n.trajectory===2&&point.progress>u+1e-8&&point.progress<next)next=point.progress;
          const sample=f.legStart+f.timeAt(next*total);
          end=Math.min(hi,begin+1/120,sample>begin+1e-8?sample:hi);
        }
        const from=f.position(begin),to=f.position(end),delta=sub(to,from);
        const frame=shotFrame(f,from,to);
        const p=add(from,rotate(xyz(n.offset),frame));
        for(const actor of eligible){
          const fraction=contactFraction(p,delta,frame,scale(xyz(n.size),.5),localPoint(actor,actor.hurtCenter),basis(actor.forward),scale(actor.hurtSize,.5));
          if(fraction===null)continue;
          const time=n.trajectory?begin+(end-begin)*fraction:Math.max(begin,f.legStart+f.timeAt(f.at(begin-f.legStart)+length(delta)*fraction));
          if(!best||time<best.time)best={time,actor};
        }
        if(best||end>=hi)break;
        begin=end;
      }
    }
    return best||(until>=f.endTime?{time:f.endTime}:null);
  }
  function dispatchContact(g,n,c,recipient,contact=null,point=contact?.point,legHit=false) {
    const actions=n.outputs.filter(port=>port.type==='BranchOutAction').flatMap(port=>port.links)
      .filter(id=>{
        if(!contact)return true;
        const child=find(g,id);
        return !(child.projectileHitNumber>0) || child.projectileHitNumber===contact.number;
      });
    const roll=rollKey(c.roll,'contact',actorKey(recipient));
    schedule(g,actions,{...c,roll,target:recipient,selectedTarget:null,selectedTargets:null,eventPoint:point,sourceNode:n.id,contact,legHit,projectileNode:contact?contact.flight.n.id:null},true);
  }
  function presentationTargets(n,c,actor){
    return n.selection ? selectTargets(n.selection,c) : actor ? [actor] : [];
  }
  function cuePose(targetActor,n,time){
    const base=n.followRotation?anchorBasis(targetActor,n.bone,time):basis(targetActor.forward);
    const localRot=hasVec(n.visualRotation)?quatBasis(quatEuler(xyz(n.visualRotation))):null;
    const facing=localRot?composeBasis(base,localRot):base;
    const point=add(anchor(targetActor,n.bone,time),hasVec(n.offset)?rotate(xyz(n.offset),base):[0,0,0]);
    return {point,base,facing};
  }
  function playEffect(g,n,c) {
    const caster=entity(g,links(n,1)[0],c),target=entity(g,links(n,2)[0],c);
    const actor=n.onTarget?target:caster;
    const effectScale=n.effectScale>0?n.effectScale:1;
    const hasRot=hasVec(n.visualRotation), rotVec=xyz(n.visualRotation), offVec=xyz(n.offset);
    if(n.sampledPointUsage===1 && c.sampledPoint){
      const sp=c.sampledPoint, base=basis(sp.forward);
      const localRot=hasRot?quatBasis(quatEuler(rotVec)):null;
      const facing=localRot?composeBasis(base,localRot):base;
      const point=add(sp.position,hasVec(n.offset)?rotate(offVec,base):[0,0,0]);
      emit('effect',c,n,{effect:n.fx,bone:'',follow:false,followRotation:false,
        offset:offVec,rotation:rotVec,hasRotation:hasRot,scale:effectScale,facing,
        duration:n.value,actor:null,point});
      if(n.triggerHit){
        function testPoint(){
          const pool=target&&live(target)?[target]:(c.externalScope?c.externalScope.list():actors).filter(a=>live(a)&&a!==caster&&side(caster)*side(a)===-1);
          let hitAny=false;
          for(const cand of pool){
            const overlap=contactFraction(point,[0,0,0],facing,scale(xyz(n.size),.5),
              localPoint(cand,cand.hurtCenter),basis(cand.forward),scale(cand.hurtSize,.5));
            if(overlap!==null){hitAny=true;emit('contact',c,n,{point,target:cand.id});dispatchContact(g,n,c,cand,null,point);}
          }
          if(!hitAny)emit('miss',c,n,{point,target:target?.id??null});
        }
        if(n.hitDelay>0)later(now+n.hitDelay,testPoint);else testPoint();
      }
      return;
    }
    for(const shown of presentationTargets(n,c,actor)){
      if(!live(shown))continue;
      const pose=cuePose(shown,n,now);
      emit('effect',c,n,{effect:n.fx,bone:n.bone,follow:n.follow,followRotation:n.followRotation,
        offset:offVec,rotation:rotVec,hasRotation:hasRot,scale:effectScale,facing:pose.facing,
        duration:n.value,actor:shown,point:pose.point});
    }
    if(!n.triggerHit||!live(actor))return;
    const initial=cuePose(actor,n,now);
    function test() {
      if(!live(target))return;
      const livePose=n.follow&&live(actor)?cuePose(actor,n,now):initial;
      const center=livePose.point, hitFacing=livePose.facing;
      const overlap=contactFraction(center,[0,0,0],hitFacing,scale(xyz(n.size),.5),
        localPoint(target,target.hurtCenter),basis(target.forward),scale(target.hurtSize,.5));
      emit(overlap===null?'miss':'contact',c,n,{point:center,target:target.id});
      if(overlap!==null)dispatchContact(g,n,c,target,null,center);
    }
    if(n.hitDelay>0)later(now+n.hitDelay,test);else test();
  }
  function sampleUniformLocal(s,u1,u2){
    if(s.shape===0){
      const rMax=Math.max(0,s.outerRadius??4), rMin=Math.max(0,Math.min(rMax,s.innerRadius||0));
      const r=Math.sqrt(rMin*rMin+u1*(rMax*rMax-rMin*rMin)), th=u2*Math.PI*2;
      return [r*Math.sin(th),0,r*Math.cos(th)];
    }
    if(s.shape===1){
      const rx=Math.max(0,s.ellipseRadiusX??3), rz=Math.max(0,s.ellipseRadiusZ??5);
      const rho0=Math.max(0,Math.min(1,s.innerRatio||0));
      const rho=Math.sqrt(rho0*rho0+u1*(1-rho0*rho0)), th=u2*Math.PI*2;
      return [rx*rho*Math.sin(th),0,rz*rho*Math.cos(th)];
    }
    if(s.shape===2){
      const rMax=Math.max(0,s.outerRadius??4), rMin=Math.max(0,Math.min(rMax,s.innerRadius||0));
      const r=Math.sqrt(rMin*rMin+u1*(rMax*rMax-rMin*rMin));
      const half=Math.max(1,Math.min(360,s.sectorAngle??120))*0.5*Math.PI/180;
      const th=-half+(2*half)*u2;
      return [r*Math.sin(th),0,r*Math.cos(th)];
    }
    if(s.shape===3){
      const w=Math.max(0,s.rectWidth??4), l=Math.max(0,s.rectLength??6);
      return [(u1-0.5)*w,0,(u2-0.5)*l];
    }
    return [0,0,0];
  }
  function sampleStratifiedLocal(s,index,count,u1,u2){
    const jitter=Math.max(0,Math.min(1,s.jitterRatio??0.35));
    if(s.shape===3){
      const w=Math.max(0,s.rectWidth??4), l=Math.max(0,s.rectLength??6);
      const aspect=l>1e-4?Math.max(0.1,Math.min(10,w/l)):1;
      const cols=Math.max(1,Math.min(count,math.Round(Math.sqrt(count*aspect))));
      const rows=Math.ceil(count/cols), col=index%cols, row=Math.floor(index/cols);
      const colsInRow=row===rows-1?Math.max(1,count-row*cols):cols;
      const nx=Math.max(0,Math.min(1,(col+0.5+(u1-0.5)*jitter)/colsInRow));
      const nz=Math.max(0,Math.min(1,(row+0.5+(u2-0.5)*jitter)/rows));
      return [(nx-0.5)*w,0,(nz-0.5)*l];
    }
    const radialU=Math.max(0,Math.min(1,0.5+(u1-0.5)*Math.max(0.0001,jitter)));
    const angularU=(index+0.5+(u2-0.5)*jitter)/Math.max(1,count);
    const radWeight=jitter>0.0001?radialU:1;
    if(s.shape===2){
      const rMax=Math.max(0,s.outerRadius??4), rMin=Math.max(0,Math.min(rMax,s.innerRadius||0));
      const r=Math.sqrt(rMin*rMin+radWeight*(rMax*rMax-rMin*rMin));
      const half=Math.max(1,Math.min(360,s.sectorAngle??120))*0.5*Math.PI/180;
      const th=-half+(2*half)*Math.max(0,Math.min(1,angularU));
      return [r*Math.sin(th),0,r*Math.cos(th)];
    }
    const angle=angularU*Math.PI*2;
    if(s.shape===1){
      const rx=Math.max(0,s.ellipseRadiusX??3), rz=Math.max(0,s.ellipseRadiusZ??5);
      const rho0=Math.max(0,Math.min(1,s.innerRatio||0));
      const rho=Math.sqrt(rho0*rho0+radWeight*(1-rho0*rho0));
      return [rx*rho*Math.sin(angle),0,rz*rho*Math.cos(angle)];
    }
    const rMax=Math.max(0,s.outerRadius??4), rMin=Math.max(0,Math.min(rMax,s.innerRadius||0));
    const r=Math.sqrt(rMin*rMin+radWeight*(rMax*rMax-rMin*rMin));
    return [r*Math.sin(angle),0,r*Math.cos(angle)];
  }
  function sampleAreaPoints(g,n,c){
    const outLinks=n.outputs.flatMap(port=>port.links);
    if(!outLinks.length)return;
    const s=n.areaSample||{};
    const aimEntity=s.facingMode===2&&links(n,2).length?entity(g,links(n,2)[0],c):null;
    const casterPos=c.caster?.position||null, aimPos=aimEntity?.position||null;
    const buildBasis=(pos,rawFwd)=>{
      let fwd=[0,0,1];
      if((s.facingMode||0)===0){
        if(casterPos){
          const dx=pos[0]-casterPos[0], dz=pos[2]-casterPos[2], len=Math.hypot(dx,dz);
          fwd=len>1e-5?[dx/len,0,dz/len]:planarForward(rawFwd);
        }else fwd=planarForward(rawFwd);
      }else if(s.facingMode===1)fwd=planarForward(rawFwd);
      else if(s.facingMode===2){
        if(aimPos){
          const dx=aimPos[0]-pos[0], dz=aimPos[2]-pos[2], len=Math.hypot(dx,dz);
          fwd=len>1e-5?[dx/len,0,dz/len]:planarForward(rawFwd);
        }else fwd=planarForward(rawFwd);
      }
      return rotateYaw(fwd,s.yawOffsetDegrees||0);
    };
    const centers=[];
    const addCenter=(rawPos,rawFwd,centerEntity=null)=>{
      const fwd=buildBasis(rawPos,rawFwd);
      const b=basis(fwd);
      const origin=hasVec(s.localOffset)?add(rawPos,rotate(xyz(s.localOffset),b)):rawPos;
      centers.push({origin,forward:fwd,basis:b,centerEntity});
    };
    if(s.centerMode===1){
      if(c.sampledPoint)addCenter(c.sampledPoint.position,c.sampledPoint.forward,c.sampledPoint.centerEntity);
      else if(c.eventPoint)addCenter(c.eventPoint,c.caster?.forward,c.target||null);
    }else if(n.selection){
      for(const cand of selectTargets(n.selection,c)){
        if(!live(cand))continue;
        addCenter(cand.position,cand.forward,cand);
        if(s.onlyFirstRuleTarget)break;
      }
    }else{
      const centerEntity=links(n,1).length?entity(g,links(n,1)[0],c):(c.target||c.caster);
      if(centerEntity)addCenter(centerEntity.position,centerEntity.forward,centerEntity);
      else if(c.sampledPoint)addCenter(c.sampledPoint.position,c.sampledPoint.forward,c.sampledPoint.centerEntity);
      else if(c.eventPoint)addCenter(c.eventPoint,c.caster?.forward,null);
    }
    const useSpacing=(s.distribution||0)===0 && (s.minPointSpacing||0)>0.0001;
    const minSpacingSq=(s.minPointSpacing||0)*(s.minPointSpacing||0);
    centers.forEach((center,centerOrd)=>{
      let raw=4;
      const evalCtx=center.centerEntity&&n.selection?{...c,target:center.centerEntity,selectedTarget:center.centerEntity}:c;
      if(s.pointCountFormula)raw=formula(s.pointCountFormula,evalCtx);
      else if(links(n,3).length)raw=value(g,links(n,3)[0],evalCtx);
      if(!Number.isFinite(raw))return;
      const count=Math.max(0,Math.min(64,math.Round(raw)));
      if(count<=0)return;
      const baseRoll=rollKey(c.roll,'sampleArea',n.id,centerOrd);
      const locals=[];
      for(let i=0;i<count;i++){
        if(s.distribution===1){
          const r=rollKey(baseRoll,'strat',i);
          locals.push(sampleStratifiedLocal(s,i,count,rollFloat(rollKey(r,0)),rollFloat(rollKey(r,1))));
        }else if(!useSpacing||i===0){
          const r=rollKey(baseRoll,'pt',i);
          locals.push(sampleUniformLocal(s,rollFloat(rollKey(r,0)),rollFloat(rollKey(r,1))));
        }else{
          let best=[0,0,0], bestSq=-1;
          for(let attempt=0;attempt<24;attempt++){
            const r=rollKey(baseRoll,'cand',i,attempt);
            const cand=sampleUniformLocal(s,rollFloat(rollKey(r,0)),rollFloat(rollKey(r,1)));
            let nearestSq=Infinity;
            for(let prev=0;prev<i;prev++){
              const dx=cand[0]-locals[prev][0], dz=cand[2]-locals[prev][2], dSq=dx*dx+dz*dz;
              if(dSq<nearestSq)nearestSq=dSq;
            }
            if(nearestSq>=minSpacingSq){best=cand;bestSq=nearestSq;break;}
            if(nearestSq>bestSq){bestSq=nearestSq;best=cand;}
          }
          locals.push(best);
        }
      }
      const points=locals.map((local,i)=>{
        const world=add(center.origin,rotate(local,center.basis));
        const dist=Math.hypot(local[0],local[2]);
        let ptFwd=center.forward;
        if(dist>1e-4&&s.shape===2)ptFwd=planarForward(rotate(local,center.basis));
        return {position:world,forward:ptFwd,areaCenter:center.origin,index:i+1,count,distance:dist,centerEntity:center.centerEntity};
      });
      const emitPt=pt=>{
        const vars={...c.vars,'sample.index':pt.index,'sample.count':pt.count,'sample.distance':pt.distance};
        const branch={...c,sampledPoint:pt,eventPoint:pt.position,vars,
          selectedTarget:pt.centerEntity&&n.selection?pt.centerEntity:c.selectedTarget,
          roll:rollKey(c.roll,'samplePt',n.id,centerOrd,pt.index)};
        emit('sampleAreaPoint',branch,n,{point:pt.position,forward:pt.forward,index:pt.index,count:pt.count,distance:pt.distance});
        schedule(g,outLinks,branch,!!c.sourceNode);
      };
      emitPt(points[0]);
      if(points.length<=1)return;
      const interval=s.pointInterval||0, cancel=s.cancelRemainingOnInterrupt!==false;
      if(interval<=0.0001){
        for(let i=1;i<points.length;i++){
          if(cancel&&c.token.interrupted)break;
          emitPt(points[i]);
        }
      }else{
        const step=Math.max(0.01,interval);
        for(let i=1;i<points.length;i++){
          const pt=points[i];
          later(now+i*step,()=>{if(!(cancel&&c.token.interrupted))emitPt(pt);});
        }
      }
    });
  }
  function execute(g,n,c){
    switch(n.op){
      case 'Reference':
      case 'PlaySound': return;
      case 'Animation':
        for(const actor of presentationTargets(n,c,entity(g,links(n,1)[0],c)))
          emit('animation',c,n,{motion:n.motion,motionAsset:n.motionAsset,actor});
        return;
      case 'SetUnitTag':{
        const actor=entity(g,links(n,1)[0],c), id=n.strings[0];
        const def=tagDefinition(id);
        if(!actor||!def)return;
        const key=def.MccKey||def.Guid;
        const tags=(actor.tags ??= []);
        if(n.ints[0]===1){
          for(let i=tags.length-1;i>=0;i--)if(tags[i]===key)tags[i]=vacantTagSlot(key)+actor.id+'/'+i;
          while(tags.length&&tags[tags.length-1]?.startsWith('@unit-tag-empty/'))tags.pop();
        } else if(!tags.includes(key)){
          const slot=vacantTagSlot(key);
          const i=tags.findIndex(t=>t?.startsWith(slot));
          if(i<0)tags.push(key);else tags[i]=key;
        }
        return;
      }
      case 'Flash':{
        if(n.value<0)return;
        const targets=presentationTargets(n,c,entity(g,links(n,1)[0],c));
        for(const actor of targets){
          if(actor)emit('flash',c,n,{actor,target:actor.id,duration:n.value||.15});
        }
        return;
      }
      case 'Effect':playEffect(g,n,c);return;
      case 'SelectTarget':{
        const outLinks=n.outputs.flatMap(port=>port.links);
        const encounterOrder=new Map();
        const picked=selectTargetCandidates(n.selection,c,null,encounterOrder);
        const count=picked.actors.length;
        if(!count)return;
        let nearest=Infinity;
        for(const d of picked.distances)if(d<nearest)nearest=d;
        if(!Number.isFinite(nearest))nearest=-1;
        if(n.selection.executionMode===1){
          const first=picked.actors[0];
          const vars={...c.vars,'select.count':count,'select.distance':picked.distances[0]??-1,'select.nearestDistance':nearest};
          const branch={...c,selectedTarget:first,selectedTargets:picked.actors,vars,
            roll:rollKey(c.roll,'selectList',n.id,actorKey(first),count)};
          schedule(g,outLinks,branch,!!c.sourceNode);
          return;
        }
        const multi=n.selection.unlimitedTargets||(n.selection.maxTargets>1);
        for(let i=0;i<count;i++){
          const selectedTarget=picked.actors[i];
          const vars={...c.vars,'select.count':count,'select.distance':picked.distances[i]??-1,'select.nearestDistance':nearest};
          const branch={...c,selectedTarget,selectedTargets:picked.actors,vars};
          if(multi)branch.roll=rollKey(c.roll,'select',n.id,actorKey(selectedTarget),encounterOrder.get(selectedTarget));
          schedule(g,outLinks,branch,!!c.sourceNode);
        }
        return;
      }
      case 'CountTargets':{
        const outLinks=n.outputs.flatMap(port=>port.links);
        const picked=selectTargetCandidates(n.selection,c);
        const count=picked.actors.length;
        let nearest=Infinity;
        for(const d of picked.distances)if(d<nearest)nearest=d;
        const vars={...c.vars,'target.count':count,'target.nearestDistance':count>0&&Number.isFinite(nearest)?nearest:-1};
        const branch={...c,vars,roll:rollKey(c.roll,'countTargets',n.id,count)};
        schedule(g,outLinks,branch,!!c.sourceNode);
        return;
      }
      case 'SampleAreaPoints':sampleAreaPoints(g,n,c);return;
      case 'RedirectProjectile':redirect(g,n,c);return;
      case 'Projectile':launch(g,n,c);return;
      case 'OverTimeEffect':addStatus(g,n,c);return;
      case 'TempAttributeChange':{
        const target=entity(g,links(n,1)[0],c);
        if(!target)return;
        const key=n.strings[0],op=n.ints[0],amount=value(g,links(n,2)[0],c);
        if(c.movement&&key==='speed'&&op===1){
          if(movementByStats.get(target.stats)?.get(c.status)===c.movement)c.movement.factor=amount;
          return;
        }
        const all=tableFor(modifiersByStats,target.stats);
        if(!all.has(key))all.set(key,new Map());
        const entries=all.get(key),source=c.status||c.token;
        const entry={op,value:amount,until:Math.max(entries.get(source)?.until??now,now+n.value)};
        entries.set(source,entry);
        emit('modifier',c,n,{target:target.id,attribute:key,value:amount,until:entry.until});
        later(entry.until,()=>{
          if(entries.get(source)===entry)entries.delete(source);
          if(!entries.size)all.delete(key);
        });
        return;
      }
      case 'Event':{
        const recipient=entity(g,links(n,1)[0],c);
        if(!recipient)return;
        emit('signal',c,n,{name:n.strings[0],target:recipient.id,value:n.flags?.[0]?value(g,links(n,2)[0],c):0,
          entityArg:n.flags?.[1]?entity(g,links(n,3)[0],c)?.id:null,boolArg:!!(n.flags?.[2]&&n.flags[3])});
        return;
      }
      case 'AttributeChange':{
        const target=entity(g,links(n,1)[0],c);
        if(!target)return;
        const amount=value(g,links(n,2)[0],c),key=n.strings[0],before=target.stats[key];
        const after=[amount,before+amount,before*amount,before-amount][n.ints[0]];
        target.stats[key]=Math.fround(key==='chp'?Math.max(0,after):after);
        emit('statusTick',c,n,{status:c.status,target:target.id,attribute:key,loss:before-target.stats[key],hp:target.stats.chp});return;
      }
      case 'SkillVital':{
        const target=entity(g,links(n,1)[0],c);
        if(!live(target)||!links(n,2).length)return;
        const amount=Math.max(0,value(g,links(n,2)[0],c));
        if((n.ints?.[0]??0)===0){
          target.shield=amount;
          target.shieldUntil=now+Math.max(0,n.value||0);
          emit('signal',c,n,{name:'护盾',target:target.id,value:amount});
        }else{
          const before=target.stats.chp,maxHp=target.stats.hp??target.maxHp??before;
          const after=Math.fround(Math.min(maxHp,before+amount));
          target.stats.chp=after;
          emit('statusTick',c,n,{status:'heal',target:target.id,attribute:'chp',loss:before-after,hp:after});
        }
        return;
      }
      case 'AreaWarning':{
        const facingMode=n.ints?.[0]??0, shapeMode=n.ints?.[1]??0;
        const fl=n.floats||[];
        const yawOffset=fl[0]||0, ox=fl[1]||0, oy=fl[2]??.3, oz=fl[3]||0;
        const range=Math.max(.01,fl[4]||5), coneAngle=fl[5]??120, rectWidth=Math.max(.01,fl[6]||2), customScale=fl[7]>0?fl[7]:1;
        const duration=Math.max(.01,n.duration||fl[8]||1.5);
        const cancelOnInterrupt=n.flags?.length?!!n.flags[0]:true;
        const aim=facingMode===0&&links(n,2).length?entity(g,links(n,2)[0],c):null;
        if(n.sampledPointUsage===1 && c.sampledPoint){
          const sp=c.sampledPoint;
          let dir=planarForward(sp.forward);
          if(aim){
            const dx=aim.position[0]-sp.position[0], dz=aim.position[2]-sp.position[2], len=Math.hypot(dx,dz);
            if(len>1e-5)dir=[dx/len,0,dz/len];
          }
          const fwd=rotateYaw(dir,yawOffset);
          const right=[fwd[2],0,-fwd[0]];
          const at=[sp.position[0]+right[0]*ox+fwd[0]*oz, sp.position[1]+oy, sp.position[2]+right[2]*ox+fwd[2]*oz];
          emit('areaWarning',c,n,{
            actor:null, fx:n.fx||'', shape:shapeMode, point:at, forward:fwd,
            range, coneAngle, rectWidth, customScale, start:now, end:now+duration, duration,
            cancelOnInterrupt, castToken:c.token
          });
          return;
        }
        for(const origin of presentationTargets(n,c,entity(g,links(n,1)[0],c))){
          if(!origin)continue;
          let dir=origin.facing||[0,0,1];
          if(aim&&aim!==origin){
            const dx=aim.position[0]-origin.position[0], dz=aim.position[2]-origin.position[2], len=Math.hypot(dx,dz);
            if(len>1e-5)dir=[dx/len,0,dz/len];
          }
          const rad=yawOffset*Math.PI/180, cs=Math.cos(rad), sn=Math.sin(rad);
          const fwd=[dir[0]*cs+dir[2]*sn,0,-dir[0]*sn+dir[2]*cs];
          const right=[fwd[2],0,-fwd[0]];
          const at=[origin.position[0]+right[0]*ox+fwd[0]*oz, origin.position[1]+oy, origin.position[2]+right[2]*ox+fwd[2]*oz];
          emit('areaWarning',c,n,{
            actor:origin, fx:n.fx||'', shape:shapeMode, point:at, forward:fwd,
            range, coneAngle, rectWidth, customScale, start:now, end:now+duration, duration,
            cancelOnInterrupt, castToken:c.token
          });
        }
        return;
      }
      default:throw Error('未支持动作 '+n.op);
    }
  }
  function advance(end){
    if(!Number.isFinite(end)||end<now)throw Error('无效的战斗时钟');
    do{
      const horizon=Math.min(end,queue[0]?.time??Infinity);
      let first=null;
      for(const f of shots){const hit=nextContact(f,horizon);if(hit&&(!first||hit.time<first.time))first={...hit,f};}
      if(first){
        const {f,actor}=first;now=Math.min(horizon,Math.max(now,first.time));
        const point=f.position(now);
        emit(actor?'contact':'miss',f.c,f.n,{point,target:actor?.id,shot:f});
        if(!actor){
          if(f.fixedEnd){
            emit('pointArrival',f.c,f.n,{point,shot:f});
            if(f.n.triggerOnPointArrival){
              const actions=f.n.outputs.filter(port=>port.type==='BranchOutAction').flatMap(port=>port.links);
              if(actions.length)schedule(f.g,actions,{...f.c,eventPoint:point,sourceNode:f.n.id,contact:null,projectileNode:f.n.id},true);
            }
          }
          finishShot(f);continue;
        }
        f.visited.add(actor);
        f.c.castHits?.add(actor);
        f.hitNumber=(f.hitNumber||0)+1;
        f.cursor=f.cursor<0?-1:f.cursor+1;
        const arrival=actor===f.aimed?f.arrival:null;
        f.arrival=null;
        const contact={flight:f,point,number:f.hitNumber,next:f.cursor<0?null:f.c.targets[f.cursor],pending:0,legPending:0};
        f.contact=contact;
        dispatchContact(f.g,f.n,f.c,actor,contact);
        if(arrival)dispatchContact(arrival.g,arrival.n,arrival.c,actor,contact,point,true);
        if(!f.c.castHits && f.visited.size>=f.c.targets.length)finishShot(f);
        else resolveRedirect(contact);
      }else if(queue[0]&&queue[0].time<=end){const e=queue.shift();now=e.time;e.run();}
      else{now=end;break;}
    }while(true);
  }
  function cast(caster,target,level=1,additionalTargets=[],power=1,commandId=null,externalTargetProvider=defaultExternalProvider){
    const externalScope=createExternalScope(externalTargetProvider,caster);
    const hasCastRule=pkg.castRule&&(pkg.castRule.maxTargets>0||pkg.castRule.unlimitedTargets);
    if(!live(caster)||(!live(target)&&!hasCastRule&&!pkg.castWithoutTarget))return null;
    const poolActors=externalScope?externalScope.list():actors;
    const targets=target&&(!externalScope||externalScope.contains(target))?[target]:[];
    const limit=Math.max(1,pkg.targetLimit||1);
    for(const candidate of additionalTargets){
      if(targets.length>=limit)break;
      if(candidate&&poolActors.includes(candidate)&&!targets.includes(candidate))targets.push(candidate);
    }
    const normalizedLevel=Math.max(1,Math.round(level));
    const vars={'skill.level':normalizedLevel};
    for(const d of pkg.declaredVars||[]){
      if(d?.uid&&d.uid!=='skill.level')vars[d.uid]=normalizeStatusVar(d.type,d.defaultValue);
    }
    const sharedRow=pkg.levels?.find(r=>r.level===normalizedLevel);
    if(sharedRow)for(const f of sharedRow.fields)vars['level.'+f.key]=f.value;
    const c={targets,externalScope,castHits:trackCastHits?new Set():null,id:++castNo,start:now,caster,target,instance:caster,token:{interrupted:false},
      snap:snapshot(caster,now),power,vars};
    if(hasCastRule){
      const roster=[...new Set([target,...additionalTargets].filter(Boolean))];
      const picked=selectTargetCandidates(pkg.castRule,{...c,targets:roster},null,null,true);
      c.targets=picked.actors;c.target=c.targets[0];
      if(!c.target&&!pkg.castWithoutTarget)return null;
      target=c.target;
    } else if(!c.target&&!pkg.castWithoutTarget){
      return null;
    }
    const primaryDistance=target?length(sub(target.position,caster.position)):-1;
    vars['cast.targetCount']=c.targets.length;
    vars['cast.targetDistance']=primaryDistance;
    vars['external.targetCount']=externalScope?externalScope.count:-1;
    c.targetCount=c.targets.length;
    c.primaryDistance=primaryDistance;
    c.hasExternalTargets=!!externalScope;
    c.externalTargetCount=externalScope?externalScope.count:0;
    c.getExternalTargetInfo=actor=>externalScope?externalScope.getInfo(actor):null;
    const stream=rollKey(BigInt(seed),'cast',actorKey(caster),String(pkg.randomId||pkg.name),target?actorKey(target):'none');
    const ordinal=streams.get(stream)??0;
    c.roll=commandId==null?rollKey(stream,ordinal):rollKey(stream,'command',commandId);
    if(commandId==null)streams.set(stream,ordinal+1);
    const root=find(main,main.root);
    if(!links(root,0).every(k=>condition(main,k,c)))return null;
    emit('cast',c,root,{target:target?.id||caster.id});schedule(main,root.outputs.flatMap(p=>p.links),c);advance(now);return c;
  }
  return {advance,cast,shots,get time(){return now;},
    setExternalTargets(provider){defaultExternalProvider=provider||null;},
    interrupt(c){if(c){c.token.interrupted=true;emit('interrupt',c,null);}}};
}
scope.LocalSkillRuntime={create,createCooldowns,speed,quatEuler,quatAngleAxis,quatBasis,composeBasis};
})(globalThis);
