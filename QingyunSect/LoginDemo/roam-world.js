function makeRoamNavigation({grid,bounds,waypoints}){
  const {x0,z0,step,cols,rows,heights,walkable}=grid;
  const clamp=(n,min,max)=>Math.max(min,Math.min(max,n));
  function groundY(x,z){
    const gx=clamp((x-x0)/step,0,cols-1),gz=clamp((z-z0)/step,0,rows-1);
    const i=Math.min(Math.floor(gx),cols-2),j=Math.min(Math.floor(gz),rows-2);
    const tx=gx-i,tz=gz-j,k=j*cols+i;
    return (heights[k]*(1-tx)+heights[k+1]*tx)*(1-tz)
      +(heights[k+cols]*(1-tx)+heights[k+cols+1]*tx)*tz;
  }
  const cell=(x,z)=>Math.round((z-z0)/step)*cols+Math.round((x-x0)/step);
  const isWalkable=(x,z)=>x>=bounds.xMin&&x<=bounds.xMax&&z>=bounds.zMin&&z<=bounds.zMax&&Boolean(walkable[cell(x,z)]);
  const road=waypoints.map(([x,,z])=>[x,z]).filter(pos=>isWalkable(...pos));
  const distance=(a,b)=>Math.hypot(a[0]-b[0],a[1]-b[1]);
  function clear(from,to){
    const n=Math.ceil(distance(from,to)/(step*.25));
    for(let i=1;i<=n;i++){
      const t=i/n;
      if(!isWalkable(from[0]+(to[0]-from[0])*t,from[1]+(to[1]-from[1])*t))return false;
    }
    return true;
  }
  const cellPoint=i=>[x0+(i%cols)*step,z0+Math.floor(i/cols)*step];
  function connect(from,to){
    if(clear(from,to))return [to];
    const start=cell(...from),goal=cell(...to);
    const queue=[start],previous=new Map([[start,null]]);
    for(let i=0;i<queue.length;i++){
      const index=queue[i];
      if(index===goal){
        const points=[to];
        for(let current=goal;current!==start;current=previous.get(current))points.push(cellPoint(current));
        points.push(cellPoint(start));
        return points.reverse();
      }
      const x=index%cols,z=Math.floor(index/cols);
      for(const [dx,dz] of [[1,0],[-1,0],[0,1],[0,-1]]){
        if(x+dx<0||x+dx>=cols||z+dz<0||z+dz>=rows)continue;
        const next=index+dx+dz*cols;
        if(previous.has(next)||!isWalkable(...cellPoint(next)))continue;
        queue.push(next);previous.set(next,index);
      }
    }
    return [];
  }
  function path(from,to,followRoad){
    const nearest=pos=>road.reduce((best,point,i)=>distance(point,pos)<distance(road[best],pos)?i:best,0);
    if(!isWalkable(...to))to=road[nearest(to)];
    if(!followRoad){
      const direct=connect(from,to);
      if(direct.length)return direct;
    }
    const start=nearest(from),end=nearest(to);
    const entry=connect(from,road[start]);
    if(!entry.length)return [];
    const trunk=road.slice(Math.min(start,end),Math.max(start,end)+1);
    if(start>end)trunk.reverse();
    const result=[...entry];
    for(const point of trunk.slice(1)){
      const segment=connect(result.at(-1),point);
      if(!segment.length)break;
      result.push(...segment);
    }
    return [...result,...connect(result.at(-1),to)];
  }
  return {groundY,isWalkable,clear,path};
}

﻿function makeRoamWorld({region,nav,navigation,canvas,camera,hero,enemy,residents,progress,inspectMotion,cast,engage,retaliate,skills,manualCast}){
  const stage=canvas.parentElement;
  const layer=document.createElement('div');
  layer.className='roam-world-labels';
  const toast=document.createElement('output');
  toast.className='roam-world-toast';
  toast.setAttribute('aria-live','polite');
  const joystick=document.createElement('div');
  joystick.className='roam-joystick';
  joystick.setAttribute('aria-label','移动摇杆');
  const knob=document.createElement('span');
  joystick.append(knob);
  stage.append(layer,toast,joystick);

  const done=new Set(progress.done),owned=new Set(progress.owned),awaitingSave=new Set();
  const keys=new Set();
  const controls={KeyA:[-1,0],ArrowLeft:[-1,0],KeyD:[1,0],ArrowRight:[1,0],
    KeyW:[0,1],ArrowUp:[0,1],KeyS:[0,-1],ArrowDown:[0,-1]};
  const {groundY,clear,path}=navigation;
  const view=[hero.position[0],hero.position[2]];
  let viewY=hero.position[1];
  const openedAt=new Map();
  const sceneStatus={done,fightingSpot:null};
  let route=[],destination=null,task=null,dash=null,afterDash=null,dashReady=0,lastTelemetry=-1;
  let time=0,toastUntil=0,stick=[0,0],pointer=null,paused=false,auto=true;
  const nearby=new Set();
  const distance=pos=>Math.hypot(pos[0]-hero.position[0],pos[1]-hero.position[2]);
  function send(kind,detail={}){
    if(parent!==window)parent.postMessage({type:'qingyun-roam-event',kind,region:region.id,...detail},'*');
  }
  function notify(message,seconds=2.6){
    toast.textContent=message;toast.hidden=false;toastUntil=time+seconds;
  }
  function walk(pos,target=null,followRoad=true){
    if(task||paused)return;
    if(dash){afterDash={pos,target,followRoad};return;}
    route=path([hero.position[0],hero.position[2]],pos,followRoad);
    destination=target;
    if(route.length&&followRoad)notify('寻路 · '+(target?.title??region.name));

  }
  function dashForward(){
    if(task||paused||dash||time<dashReady)return;
    const [x,,z]=hero.position,[dx,,dz]=hero.forward;
    const from=[x,z];
    let to=from;
    for(let length=.25;length<=11.05;length+=.25){
      const next=[x+dx*length,z+dz*length];
      if(!clear(from,next))break;
      to=next;
    }
    if(to===from)return;
    route=[];destination=null;dashReady=time+1.0;
    dash={from,to,start:time};
  }
  function face(pos,dt){
    const length=distance(pos);
    if(length<.001)return;
    const desired=Math.atan2(pos[0]-hero.position[0],pos[1]-hero.position[2]);
    const angle=Math.atan2(hero.forward[0],hero.forward[2]);
    const turn=Math.atan2(Math.sin(desired-angle),Math.cos(desired-angle));
    const heading=angle+turn*(1-Math.exp(-dt*18));
    hero.forward=[Math.sin(heading),0,Math.cos(heading)];
  }
  const isCombat=spot=>spot.kind==='skirmish'||spot.kind==='duel';
  function interact(spot){
    if(task||paused||done.has(spot.id))return;
    if(spot.kind==='pillar'&&spot.order>1){
      const missing=region.spots.find(s=>s.kind==='pillar'&&s.order<spot.order&&!done.has(s.id));
      if(missing){
        route=[];destination=null;hero.roamMoving=false;
        notify('阵势未通：须先归位【'+missing.title+'】！',3.2);
        return;
      }
    }
    if(spot.kind==='riddle'){
      route=[];destination=null;hero.roamMoving=false;face(spot.pos,1);
      send('openRiddle',{spot:spot.id,riddleIndex:spot.riddleIndex??0});
      return;
    }
    route=[];destination=null;hero.roamMoving=false;face(spot.pos,1);
    notify(spot.prompt);
    task={spot,started:time,attackAt:time+1.05};
    if(isCombat(spot)){
      engage(spot);task.enemySize=enemy.size;sceneStatus.fightingSpot=spot.id;
    }else if(hero.rig.clips.has(inspectMotion))hero.motion={name:inspectMotion,start:time,rate:.63};
  }
  function finishTask(){
    const {spot}=task;
    if(isCombat(spot)){enemy.active=false;enemy.size=task.enemySize;}
    hero.motion=null;task=null;sceneStatus.fightingSpot=null;
    done.add(spot.id);awaitingSave.add(spot.id);
    if(spot.kind==='chest')openedAt.set(spot.id,time);
    refresh();
    notify(spot.doneText);
    send('spotDone',{spot:spot.id});
  }
  function talk(npc){
    route=[];destination=null;hero.roamMoving=false;
    nearby.add(npc.id);
    send('talkNpc',{partnerId:npc.id});
  }
  function marker(action,style){
    const button=document.createElement('button');
    button.type='button';button.className=style;button.onclick=action;
    layer.append(button);return button;
  }
  function choose(target){
    if(task||paused)return;
    if(residents.includes(target)){
      if(distance(target.pos)<=2.4)talk(target);
      else walk(target.pos,target);
    }else if(done.has(target.id))notify(target.doneText);
    else if(distance(target.pos)<=(isCombat(target)?1.05:2.4))interact(target);
    else walk(target.pos,target);
  }
  const verbs={collect:'采撷',chest:'开启',skirmish:'挑战',duel:'试剑',rabbit:'捉住',pillar:'点亮',riddle:'猜灯'};
  const spotMarkers=region.spots.map(spot=>marker(()=>choose(spot),'roam-spot-marker'));
  const npcMarkers=residents.map(npc=>{
    const plaque=marker(()=>choose(npc),'roam-npc-plaque');
    plaque.append(document.createElement('strong'),document.createElement('small'));
    plaque.firstElementChild.textContent=npc.name+' · '+npc.title;
    return plaque;
  });
  let contextTarget=null;
  const contextual=marker(()=>{if(contextTarget)choose(contextTarget);},'roam-context-btn');
  function visitable(npc){return npc.requiredSpots.every(id=>done.has(id));}
  function refresh(){
    region.spots.forEach((spot,i)=>{
      const button=spotMarkers[i];
      button.setAttribute('aria-label',spot.title);
      button.title=spot.title;
      button.textContent='【'+spot.tag+'】'+spot.title;
    });
    residents.forEach((npc,i)=>{
      const badge=owned.has(npc.id)?'已结识 ★':visitable(npc)?'可拜访':'待游历解锁';
      npcMarkers[i].dataset.seal=badge;
      npcMarkers[i].lastElementChild.textContent=badge;
    });
  }
  refresh();
  notify('轻点地面前行 · 摇杆 / WASD 移动',4);

  // Solve the two clip equations at a trial height, then refine against the terrain.
  function groundPoint(x,y,height){
    const m=camera.matrix;
    const a=m[0]-x*m[3],b=m[8]-x*m[11],c=x*(m[15]+height*m[7])-m[12];
    const d=m[1]-y*m[3],e=m[9]-y*m[11],f=y*(m[15]+height*m[7])-m[13]-height*m[5];
    const det=a*e-b*d;
    if(Math.abs(det)<1e-6)return null;
    return [(c*e-b*f)/det,(a*f-c*d)/det];
  }
  canvas.addEventListener('pointerdown',event=>{
    if(event.button!==0)return;
    canvas.focus({preventScroll:true});
    const rect=canvas.getBoundingClientRect();
    const x=2*(event.clientX-rect.left)/rect.width-1,y=1-2*(event.clientY-rect.top)/rect.height;
    let point=groundPoint(x,y,hero.position[1]);
    for(let i=0;point&&i<4;i++)point=groundPoint(x,y,groundY(...point));
    if(point)walk(point,null,false);
  });
  canvas.tabIndex=0;
  window.addEventListener('keydown',event=>{
    if(!controls[event.code])return;
    event.preventDefault();keys.add(event.code);
  });
  window.addEventListener('keyup',event=>keys.delete(event.code));
  window.addEventListener('blur',()=>{keys.clear();stick=[0,0];pointer=null;knob.style.transform='';});
  function moveStick(event){
    if(pointer!==event.pointerId)return;
    const rect=joystick.getBoundingClientRect();
    const x=event.clientX-rect.left-rect.width/2,y=event.clientY-rect.top-rect.height/2;
    const radius=rect.width*.34,scale=Math.max(radius,Math.hypot(x,y));
    stick=[x/scale,-y/scale];
    knob.style.transform='translate('+stick[0]*radius+'px,'+(-stick[1]*radius)+'px)';
  }
  joystick.addEventListener('pointerdown',event=>{
    if(pointer!==null||event.button!==0)return;
    pointer=event.pointerId;joystick.setPointerCapture(pointer);moveStick(event);
  });
  joystick.addEventListener('pointermove',moveStick);
  joystick.addEventListener('lostpointercapture',event=>{
    if(event.pointerId!==pointer)return;
    pointer=null;stick=[0,0];knob.style.transform='';
  });
  window.addEventListener('message',({source,data})=>{
    if(source!==parent||data?.type!=='qingyun-roam-input'||data.region!==region.id)return;
    if(data.action==='spot'||data.action==='npc'){
      const target=(data.action==='spot'?region.spots:residents).find(point=>point.id===data.id);
      if(target)choose(target);
    }
    if(data.action==='qinggongDash')dashForward();
    if(data.action==='auto')auto=Boolean(data.enabled);
    if(data.action==='cast'&&sceneStatus.fightingSpot)manualCast(data.id);
    if(data.action==='pause'){
      paused=Boolean(data.paused);
      if(paused){keys.clear();route=[];destination=null;afterDash=null;stick=[0,0];knob.style.transform='';}
    }
    if(data.action==='progress'){
      done.clear();owned.clear();
      if(data.rejectedSpot){awaitingSave.delete(data.rejectedSpot);openedAt.delete(data.rejectedSpot);}
      for(const id of data.progress.done){done.add(id);awaitingSave.delete(id);}
      for(const id of awaitingSave)done.add(id);
      for(const id of data.progress.owned)owned.add(id);
      refresh();
    }
    if(data.action==='solveRiddle'){
      const spot=region.spots.find(s=>s.id===data.spot);
      if(spot&&!done.has(spot.id)){
        done.add(spot.id);awaitingSave.add(spot.id);refresh();
        notify(spot.doneText,3);send('spotDone',{spot:spot.id});
      }
    }
    if(data.action==='moveInput'){
      if(!controls[data.code])return;
      if(data.down)keys.add(data.code);else keys.delete(data.code);
    }
  });

  function advance(dt,now){
    time=now;
    if(time>=toastUntil)toast.hidden=true;
    if(!paused)advanceWorld(dt);
    else hero.roamMoving=false;
    hero.position[1]=groundY(hero.position[0],hero.position[2]);
    viewY+=(hero.position[1]-viewY)*(1-Math.exp(-dt*12));
    view[0]+=(hero.position[0]-view[0])*(1-Math.exp(-dt*12));
    view[1]+=(hero.position[2]-view[1])*(1-Math.exp(-dt*12));
    if(now-lastTelemetry>=1/14){
      lastTelemetry=now;
      send('telemetry',{hero:[hero.position[0],hero.position[2],Math.atan2(hero.forward[0],hero.forward[2])],
        activeAreaName:region.subtitle,
        fighting:Boolean(sceneStatus.fightingSpot),qinggongCd:Math.max(0,dashReady-now),skills:skills()});
    }
  }
  function advanceWorld(dt){
    for(const spot of region.spots){
      if(spot.kind!=='rabbit'||done.has(spot.id))continue;
      const dist=distance(spot.pos);
      if(!dash&&dist<3.6&&dist>1.25){
        const awayX=(spot.pos[0]-hero.position[0])/dist,awayZ=(spot.pos[1]-hero.position[2])/dist;
        const speed=5.2*dt;
        const nx=spot.pos[0]+awayX*speed,nz=spot.pos[1]+awayZ*speed;
        if(clear(spot.pos,[nx,nz])){
          spot.pos[0]=nx;spot.pos[1]=nz;
          spot.position[0]=nx;spot.position[2]=nz;
        }
      }
      spot.position[1]=groundY(spot.pos[0],spot.pos[1])+Math.abs(Math.sin(time*7.5+(spot.pos[0]||0)))*.18;
    }
    if(task){
      if(!isCombat(task.spot)){
        if(time-task.started>=(task.spot.kind==='rabbit'?.45:.85))finishTask();
      }else if(enemy.stats.chp<=0){
        const deathTime=enemy.rig.clips.get(enemy.rig.death)?.duration??.45;
        task.defeatedAt??=time;
        const age=time-task.defeatedAt;
        if(!enemy.rig.death)enemy.size=task.enemySize*Math.max(.04,1-age/deathTime);
        if(age>=Math.min(1.15,deathTime))finishTask();
      }else{
        if(auto)cast();
        if(time>=task.attackAt){
          const attack=[...enemy.rig.clips.keys()].find(key=>/@(?:attack|skill)/i.test(key));
          if(attack)enemy.motion={name:attack,start:time};
          retaliate();task.attackAt=time+1.25;
        }
      }
      return;
    }
    if(dash){
      const t=Math.min(1,(time-dash.start)/.28),ease=t*t*(3-2*t);
      const nx=dash.from[0]+(dash.to[0]-dash.from[0])*ease;
      const nz=dash.from[1]+(dash.to[1]-dash.from[1])*ease;
      hero.roamStride=(hero.roamStride??0)+Math.hypot(nx-hero.position[0],nz-hero.position[2]);
      hero.position[0]=nx;
      hero.position[2]=nz;
      hero.roamMoving=true;
      if(t===1){
        dash=null;
        const caught=region.spots.find(spot=>spot.kind==='rabbit'&&!done.has(spot.id)&&distance(spot.pos)<=2.25);
        if(caught){interact(caught);return;}
        if(afterDash){
          const {pos,target,followRoad}=afterDash;
          afterDash=null;walk(pos,target,followRoad);
        }
      }
      return;
    }
    let [dx,dz]=stick;
    for(const key of keys){dx+=controls[key][0];dz+=controls[key][1];}
    if(Math.hypot(dx,dz)>.08){
      route=[];destination=null;
      const length=Math.max(1,Math.hypot(dx,dz));
      const x=hero.position[0]+dx/length*11.5*dt,z=hero.position[2]+dz/length*11.5*dt;
      const from=[hero.position[0],hero.position[2]];
      const next=[[x,z],[x,from[1]],[from[0],z]].find(point=>clear(from,point));
      if(next)moveTo(next,dt);else hero.roamMoving=false;
    }else if(route.length){
      let budget=11.5*dt;
      hero.roamMoving=budget>0;
      while(route.length&&budget>0){
        const target=route[0],dist=distance(target);
        if(dist<.025){route.shift();continue;}
        face(target,dt);
        const take=Math.min(dist,budget);
        const ratio=take/dist;
        hero.position[0]+=(target[0]-hero.position[0])*ratio;
        hero.position[2]+=(target[1]-hero.position[2])*ratio;
        hero.roamStride=(hero.roamStride??0)+take;
        budget-=take;
        if(dist-take<.025)route.shift();
      }
    }else hero.roamMoving=false;
    for(const npc of residents)if(distance(npc.pos)>2.4)nearby.delete(npc.id);
    const spot=region.spots.find(spot=>!done.has(spot.id)&&
      distance(spot.pos)<=1.05&&(!destination||destination===spot));
    if(spot){interact(spot);return;}
    const npc=residents.find(npc=>!nearby.has(npc.id)&&
      distance(npc.pos)<=1.05&&(!destination||destination===npc));
    if(npc)talk(npc);
    if(!route.length)destination=null;
  }
  function moveTo(pos,dt){
    const length=distance(pos);
    hero.roamMoving=length>.001&&dt>0;
    if(!hero.roamMoving)return;
    face(pos,dt);
    const step=Math.min(1,11.5*dt/length);
    const dx=(pos[0]-hero.position[0])*step,dz=(pos[1]-hero.position[2])*step;
    hero.position[0]+=dx;
    hero.position[2]+=dz;
    hero.roamStride=(hero.roamStride??0)+Math.hypot(dx,dz);
  }
  function pin(button,point){
    const [x,y]=camera.project(point);
    button.style.left=(x+1)*50+'%';button.style.top=(1-y)*50+'%';
    return 1/camera.scaleAt(point)>.2&&Math.abs(x)<1.21&&Math.abs(y)<1.5;
  }
  function draw(){
    const targets=[];
    region.spots.forEach((spot,i)=>{
      const [x,y,z]=spot.position;
      const height=spot.kind==='skirmish'?1.95:spot.prop==='roamCrystal'?1.48:1.22;
      const button=spotMarkers[i];
      button.hidden=done.has(spot.id)||task?.spot===spot||!pin(button,[x,y+height,z]);
      if(!button.hidden)targets.push(spot);
    });
    residents.forEach((npc,i)=>{
      const [x,y,z]=npc.position;
      npcMarkers[i].hidden=distance(npc.pos)>22||!pin(npcMarkers[i],[x,y+1.92,z]);
      if(!npcMarkers[i].hidden)targets.push(npc);
    });
    contextTarget=task||paused?null:targets.reduce((closest,target)=>
      distance(target.pos)<(closest?distance(closest.pos):2.5)?target:closest,null);
    contextual.hidden=!contextTarget;
    if(contextTarget){
      const npc=residents.includes(contextTarget),[x,y,z]=contextTarget.position;
      contextual.hidden=!pin(contextual,[x,y+(npc?1.36:.68),z]);
      contextual.textContent=npc?'雅叙 · '+contextTarget.name:verbs[contextTarget.kind]+' · '+contextTarget.title;
    }
  }
  function markers(){
    const rings=[];
    for(const spot of region.spots)if(!done.has(spot.id))rings.push({position:spot.position,size:.52});
    for(const npc of residents)rings.push({position:npc.position,size:.63,celadon:true});
    let previous=[hero.position[0],hero.position[2]];
    let distanceToStep=.25+(time*1.1%.55);
    for(const point of route){
      const length=Math.hypot(point[0]-previous[0],point[1]-previous[1]);
      for(;distanceToStep<length;distanceToStep+=.55){
        const t=distanceToStep/length;
        const x=previous[0]+(point[0]-previous[0])*t,z=previous[1]+(point[1]-previous[1])*t;
        rings.push({position:[x,groundY(x,z),z],size:.09,footstep:true});
      }
      distanceToStep-=length;previous=point;
    }
    return rings;
  }
  send('ready',{map:{waypoints:nav.waypoints,spots:region.spots.map(spot=>spot.position),npc:residents[0].position}});
  return {advance,draw,view,get viewY(){return viewY;},sceneStatus,markers,
    get fighting(){return Boolean(sceneStatus.fightingSpot);},
    openAge:id=>done.has(id)&&region.spots.some(spot=>spot.id===id&&spot.kind==='chest')
      ?time-(openedAt.get(id)??-Infinity):null};
}
