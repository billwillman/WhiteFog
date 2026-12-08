function roamElement(tag,text,style){
  const node=document.createElement(tag);
  if(text)node.textContent=text;
  if(style)node.className=style;
  return node;
}
function roamButton(label,click,style='partner-btn-jade'){
  const node=roamElement('button',label,style);
  node.type='button';node.onclick=click;return node;
}
function roamImage(name,style){
  const img=roamElement('img',null,style);
  img.src='ui-art/'+name;img.alt='';return img;
}
function roamPortraitBadge(state,npc,progress){
  const badge=roamElement('span',null,'roam-portrait-badge');
  badge.title=npc.name;
  badge.classList.toggle('roam-portrait-visitable',progress.visitable.includes(npc.id)&&!progress.owned.includes(npc.id));
  badge.append(partnerPortrait(npc.id,'roam-portrait'),
    roamElement('small',progress.owned.includes(npc.id)?'★':progress.visitable.includes(npc.id)?'帖':'锁'));
  return badge;
}
const roamRewardIcons={
  tickets:'mat-ticket.png',pages:'mat-pages.png',cultivation:'mat-cultivation.png',
  iron:'mat-iron.png',sand:'mat-sand.png',marrow:'mat-marrow.png',starstone:'mat-starstone.png'
};
const roamSpireCoords={
  crimsonGate:[25,24],starStele:[79,23],
  frostPalace:[15,48],mapleCourt:[82,46],
  swordTerrace:[34,70],goldenSand:[74,70],
  lotusPond:[17,96],pineRoad:[60,96]
};
function roamRewardChips(reward){
  const row=roamElement('div',null,'roam-reward-row');
  row.append(roamElement('span','首通赏赐','roam-reward-label'));
  const list=roamElement('div',null,'roam-reward-chips');
  for(const item of trainingRules.rewardItems(reward)){
    const icon=roamRewardIcons[item.key]??(item.key.startsWith('seed_')?'seed-rare.png':'mat-books.png');
    const chip=roamElement('span',null,'roam-reward-chip');
    chip.title=item.name+' ×'+item.amount;
    chip.append(roamImage(icon),roamElement('b','×'+item.amount));
    list.append(chip);
  }
  row.append(list);return row;
}
function makeRoamAtlas(state,initialId,travel,{visit,header}={}){
  const stage=roamElement('div',null,'roam-atlas roam-atlas-stage');
  const pins=roamElement('div',null,'roam-atlas-pins');
  const dock=roamElement('section',null,'roam-atlas-detail roam-atlas-dock');
  const regions=Object.values(trainingRules.roamRegions),plaques=new Map();
  let selected=initialId??regions[0].id;
  function render(){
    const region=trainingRules.roamRegions[selected],p=trainingRules.roamProgress(state,selected);
    for(const [id,plaque] of plaques)plaque.setAttribute('aria-pressed',String(id===selected));
    const title=roamElement('div',null,'roam-atlas-title');
    const titleLeft=roamElement('div',null,'roam-atlas-name');
    titleLeft.append(roamElement('strong',region.name),roamElement('small',region.subtitle));
    title.append(titleLeft,roamElement('span','探索 '+p.done.length+'/'+p.total+' · '+p.percent+'%','roam-atlas-seal'));
    const people=roamElement('div',null,'roam-atlas-people');
    const npc=region.npcs[0],profile=partnerProfiles[npc.id];
    const rank=trainingRules.partnerRank(state,npc.id),owned=p.owned.includes(npc.id);
    const bond=region.affinity;
    const status=owned?'已结识 ★':'免费结缘 · '+bond.badge;
    const copy=roamElement('div',null,'roam-atlas-person-copy');
    const line=roamElement('div',null,'roam-atlas-person-head');
    line.append(roamElement('strong',npc.name+' · '+npc.title),roamElement('small',status,'roam-affinity-pill'));
    copy.append(line,roamElement('small',owned?(profile.skillName+' · '+profile.effect(rank+1)):bond.summary,'roam-atlas-talent'));
    people.append(roamPortraitBadge(state,npc,p),copy);
    const actions=roamElement('div',null,'roam-atlas-actions');
    actions.append(roamButton(owned?'踏云游历':'踏云 · '+bond.badge,()=>travel(region.id),'partner-btn-jade'));
    if(visit&&(!owned||(rank<2&&(rank===0||state.claimed.includes('innerEntered'))))){
      const action=roamButton(owned?'持帖升星 · 1帖':'持帖直结 · 1帖',()=>visit(npc.id),'partner-btn-bronze');
      action.disabled=!state.tickets;
      actions.append(action);
    }
    dock.replaceChildren(title,people,roamRewardChips(region.reward),actions);
  }
  for(const region of regions){
    const p=trainingRules.roamProgress(state,region.id);
    const pos=roamSpireCoords[region.id]??region.atlasPos;
    const spire=roamButton('',()=>{selected=region.id;render();},'roam-atlas-pin roam-spire');
    spire.style.left=pos[0]+'%';spire.style.top=pos[1]+'%';
    spire.dataset.side=pos[0]>50?'right':'left';
    const plaque=roamElement('span',null,'roam-spire-plaque');
    plaque.append(roamElement('em','✦'),roamElement('strong',region.name),roamElement('em','✦'));
    const ribbon=roamElement('span','✦ 探索 '+p.percent+'% ✦','roam-spire-ribbon');
    spire.append(roamPortraitBadge(state,region.npcs[0],p),plaque,
      roamElement('span',null,'roam-spire-stem'),roamElement('span',null,'roam-spire-dot'),ribbon);
    plaques.set(region.id,spire);pins.append(spire);
  }
  render();
  if(header){header.classList.add('roam-atlas-top');stage.append(header);}
  stage.append(pins,dock);
  return stage;
}

function makeRoamPanel(access,onState,getLoadout){
  const panel=document.getElementById('roam-panel');
  const find=selector=>panel.querySelector(selector);
  const viewport=find('.roam-viewport'),dialogue=find('.roam-dialogue'),receipt=find('.roam-receipt');
  const minimap=find('.roam-minimap'),explore=find('.roam-btn-explore'),visit=find('.roam-btn-visit');
  const dash=find('.roam-dash'),skillRow=find('.roam-skills'),gain=find('.roam-gain-pill'),guide=find('.roam-task-card');
  const regions=trainingRules.roamRegions;
  const greetings={
    blade:'剑坪云起时，最宜试剑。道友既至，且听一听这云海剑鸣。',
    ward:'边驿的阵旗刚换过。沙风虽急，阵眼无碍。',
    healer:'雪舍寒泉正好入药。道友且坐，我为你斟一盏热茶。',
    rabbit:'你看，方才那只灵兔又探头了。它记得给它青草的人呢！',
    rune:'云台金灯映出一道古符。道友可愿一同参详？',
    bell:'风吹松针，双铃便跟着响。道友若累了，且在灯下歇一歇。',
    seer:'北斗星纹已与天河相应。难得同观此景，道友可愿留步一叙？',
    lantern:'这盏枫灯借你照路。若他日山中有雾，也好认得归途。'
  };
  let state,region,frame,loadout,returnTo,modal,selectedNpc,activeRiddle,receiptTimer,bagTimer;
  let session=0,pending=false,ready=false,auto=true,mapTab='atlas',telemetry=null,mapGeometry=null,atlasSelection=null;
  const completions=[],skillButtons=new Map();
  const progress=()=>trainingRules.roamProgress(state,region.id);
  const element=roamElement,button=roamButton;
  function send(action,detail={}){
    frame?.contentWindow?.postMessage({type:'qingyun-roam-input',region:region.id,action,...detail},'*');
  }
  function announce(text,celebrate=false){
    clearTimeout(receiptTimer);
    receipt.textContent=text;
    receipt.classList.toggle('roam-celebrate',celebrate);
    receiptTimer=setTimeout(()=>{receipt.textContent='';receipt.classList.remove('roam-celebrate');},4200);
  }
  function walk(target,action='spot'){
    if(!ready){announce('场景载入中，请稍候');return;}
    closeModal();
    send(action,{id:target.id});
  }
  function nextTask(p){
    const missing=region.spots.filter(spot=>!p.done.includes(spot.id));
    return missing[0];
  }
  function renderBag(){
    if(!state||!region)return;
    const bag=trainingRules.previewRoamBag(state);
    gain.replaceChildren(roamImage('idle-chest.png'),element('span',bag.ticks?'云游拾遗 · 可领 '+bag.reward.cultivation+' 修为':
      '云游拾遗 · '+Math.ceil(bag.nextIn/1000)+' 秒'));
    gain.title=bag.ticks?trainingRules.rewardText(bag.reward):'拾遗积攒中';
    gain.disabled=pending||!bag.ticks;
  }
  function update(render=true){
    const p=progress();
    find('.roam-ticket b').textContent=state.tickets;
    find('#roam-title').textContent=region.name;
    find('.roam-area').textContent=telemetry?.activeAreaName??(ready?region.subtitle:'云雾散开中…');
    explore.style.setProperty('--explored',p.percent+'%');
    explore.dataset.notice=String(region.milestones.some(m=>m.pct<=p.percent&&!p.milestonesClaimed.includes(m.pct)));
    const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
    svg.setAttribute('viewBox','0 0 52 52');
    svg.setAttribute('aria-hidden','true');
    const ring=document.createElementNS(svg.namespaceURI,'circle');
    for(const [key,value] of Object.entries({cx:26,cy:26,r:23,pathLength:100,'stroke-dasharray':p.percent+' 100'}))ring.setAttribute(key,value);
    svg.append(ring);
    explore.replaceChildren(svg,element('b','访仙录'),element('small','探秘 '+p.percent+'%'));
    visit.dataset.notice=String(p.visitable.some(id=>trainingRules.partnerRank(state,id)<2&&
      (trainingRules.partnerRank(state,id)===0||state.claimed.includes('innerEntered')))&&state.tickets>0);
    const npc=region.npcs.find(npc=>p.visitable.includes(npc.id))??region.npcs[0];
    visit.replaceChildren(roamPortraitBadge(state,npc,p),element('small','同门'));
    const task=nextTask(p),resident=region.npcs[0],owned=p.owned.includes(resident.id);
    const bond=region.affinity;
    const trialFirst=!owned&&bond?.mode==='trial';
    guide.replaceChildren(element('small',trialFirst?'专属结缘 · '+bond.badge:'仙缘引路'),
      element('strong',trialFirst?'【缘】'+bond.name+' · 寻访'+resident.name:
        task?'【'+task.tag+'】'+task.title+' 0/1':
        !owned?'【缘】找'+resident.name+'免费结识':'本境探索圆满'),
      element('span',trialFirst?bond.summary:
        task?task.prompt:!owned?'专属结缘已成，前往雅叙即可免费结识':'山河舆图可前往其他游历区域'),
      element('small',trialFirst?'前往结缘 ›':(task||!owned?'寻路 ›':'舆图 ›')));
    guide.onclick=()=>trialFirst?openModal('trial',resident.id):task?walk(task):!owned?walk(resident,'npc'):openModal('map');
    renderBag();drawMinimap(p);
    send('progress',{progress:{done:p.done,owned:p.owned}});
    if(render&&modal)renderModal();
  }
  function drawMinimap(p){
    const ctx=minimap.getContext('2d'),size=minimap.width,center=size/2;
    ctx.clearRect(0,0,size,size);ctx.save();
    ctx.beginPath();ctx.arc(center,center,center-4,0,Math.PI*2);ctx.clip();
    ctx.fillStyle='#23463f';ctx.fillRect(0,0,size,size);
    if(!mapGeometry){ctx.restore();return;}
    const {waypoints,spots,npc}=mapGeometry;
    const points=[...waypoints,...spots,npc];
    const xs=points.map(point=>point[0]),zs=points.map(point=>point[2]);
    const midX=(Math.min(...xs)+Math.max(...xs))/2,midZ=(Math.min(...zs)+Math.max(...zs))/2;
    const scale=(center-15)/Math.max(1,...points.map(([x,,z])=>Math.hypot(x-midX,z-midZ)));
    const coords=(x,z)=>[center+(x-midX)*scale,center-(z-midZ)*scale];
    ctx.strokeStyle='#cbb479';ctx.lineWidth=7;ctx.lineCap='round';ctx.lineJoin='round';ctx.beginPath();
    waypoints.forEach(([x,,z],i)=>i?ctx.lineTo(...coords(x,z)):ctx.moveTo(...coords(x,z)));
    ctx.stroke();
    spots.forEach(([x,,z],i)=>{
      const [px,py]=coords(x,z);
      ctx.fillStyle=p.done.includes(region.spots[i].id)?'#b5bbb0':['#ffe294','#dfac61','#f57b54'][i];
      ctx.beginPath();ctx.arc(px,py,4,0,Math.PI*2);ctx.fill();
    });
    const [nx,ny]=coords(npc[0],npc[2]);
    ctx.fillStyle='#8effcc';ctx.beginPath();ctx.moveTo(nx,ny-6);ctx.lineTo(nx+5,ny);
    ctx.lineTo(nx,ny+6);ctx.lineTo(nx-5,ny);ctx.fill();
    const [x,z,angle]=telemetry?.hero??[waypoints[0][0],waypoints[0][2],0];
    ctx.translate(...coords(x,z));ctx.rotate(angle);
    ctx.fillStyle='#f6d989';ctx.beginPath();ctx.moveTo(0,-11);ctx.lineTo(6,4);ctx.lineTo(0,1);ctx.lineTo(-6,4);ctx.fill();
    ctx.restore();
  }
  function openModal(kind,id,extra){
    if(!region||pending)return;
    modal=kind;selectedNpc=id;activeRiddle=extra??null;dialogue.hidden=false;
    send('pause',{paused:true});renderModal();
    dialogue.querySelector('button')?.focus();
  }
  function closeModal(){
    modal=null;selectedNpc=null;activeRiddle=null;dialogue.hidden=true;dialogue.classList.remove('roam-dialogue-full');dialogue.replaceChildren();
    send('pause',{paused:false});
  }
  function areaCards(p,exploration){
    const card=element('section',null,'roam-area-card');
    card.append(element('h4',region.name+' · '+p.done.length+'/'+p.total));
    const npc=region.npcs[0];
    const resident=button(npc.name+' · '+npc.title,()=>openModal('npc',npc.id),'roam-area-npc');
    resident.prepend(roamPortraitBadge(state,npc,p));card.append(resident);
    for(const spot of region.spots){
      const done=p.done.includes(spot.id),row=element('div',null,'roam-area-task');
      const info=element('div');
      info.append(element('strong','【'+spot.tag+'】'+spot.title+(done?' ✓':'')));
      if(exploration)info.append(element('small',trainingRules.rewardText(spot.stepReward)));
      row.append(info);
      if(!done)row.append(button('寻路前往',()=>walk(spot),'partner-btn-bronze'));
      card.append(row);
    }
    return [card];
  }
  function renderModal(){
    const p=progress();
    const titles={map:'山河舆图',explore:'访仙录 · 区域探索卷',visit:'本境同门名帖',npc:'同门雅叙',
      trial:'专属结缘 · '+(region.affinity?.name??''),riddle:'枫亭猜灯 · 仙门灯谜'};
    const heading=element('div',null,'roam-scroll-heading');
    const closeButton=button('×',closeModal,'roam-close-card');closeButton.setAttribute('aria-label','合上卷轴');
    heading.append(element('h3',titles[modal]),closeButton);
    dialogue.replaceChildren(heading);
    dialogue.classList.toggle('roam-dialogue-full',modal==='map'&&mapTab==='atlas');
    if(modal==='map'){
      const tabs=element('div',null,'roam-map-tabs');
      for(const [key,label] of [['atlas','九州山河总图'],['local','本境分域详图']]){
        const tab=button(label,()=>{mapTab=key;renderModal();});
        tab.setAttribute('aria-pressed',String(mapTab===key));tabs.append(tab);
      }
      if(mapTab==='atlas'){
        const head=element('div',null,'roam-atlas-top-stack');
        heading.className='roam-atlas-top-bar';
        head.append(heading,tabs);
        dialogue.replaceChildren(makeRoamAtlas(state,atlasSelection??region.id,id=>{if(!pending)enter(id);},{
          header:head,
          visit:id=>{atlasSelection=trainingRules.partnerRegion(id).id;apply('visitPartner',id);}
        }));
      }else{
        dialogue.append(tabs,...areaCards(p,false));
      }
    }else if(modal==='explore'){
      const milestones=element('div',null,'roam-milestones');
      milestones.style.setProperty('--explored',p.percent+'%');
      for(const m of region.milestones){
        const claimed=p.milestonesClaimed.includes(m.pct),available=p.percent>=m.pct&&!claimed;
        const chest=button('',()=>apply('claimRoamMilestone',{region:region.id,pct:m.pct}),'roam-milestone');
        chest.disabled=pending||!available;chest.dataset.notice=String(available);
        chest.title=trainingRules.rewardText(m.reward);
        chest.append(roamImage('idle-chest.png'),element('small',m.pct+'%'+(claimed?' ✓':'')));
        milestones.append(chest);
      }
      dialogue.append(milestones,...areaCards(p,true));
    }else if(modal==='visit'){
      const people=element('div',null,'roam-roster');
      for(const npc of region.npcs){
        const card=button('',()=>openModal('npc',npc.id),'roam-roster-card');
        card.append(partnerPortrait(npc.id,'roam-roster-portrait'),element('strong',npc.name),
          element('small',npc.title+' · '+(p.owned.includes(npc.id)?'已结识':p.visitable.includes(npc.id)?'可递帖':'待探索')));
        people.append(card);
      }
      dialogue.append(people);
    }else if(modal==='trial'){
      const id=selectedNpc??region.npcs[0].id;
      const host=element('div',null,'affinity-host');
      dialogue.append(host);
      roamAffinity.renderTrial(region.affinity.kind,host,()=>{
        closeModal();apply('completeAffinity',id);
      });
    }else if(modal==='riddle'&&activeRiddle){
      const spot=region.spots.find(s=>s.id===activeRiddle.spot);
      const host=element('div',null,'affinity-host');
      dialogue.append(host);
      roamAffinity.renderLanternRiddle(host,activeRiddle.riddleIndex,spot?.title??'枫亭石灯',()=>{
        closeModal();send('solveRiddle',{spot:activeRiddle.spot});
      });
    }else if(modal==='npc'){
      const id=selectedNpc,npc=region.npcs.find(npc=>npc.id===id),profile=partnerProfiles[id];
      const owned=p.owned.includes(id),rank=trainingRules.partnerRank(state,id),bond=region.affinity;
      const portrait=element('div',null,'roam-dialogue-portrait');
      portrait.append(partnerPortrait(id,'roam-roster-portrait'));
      const talent=element('p',null,'roam-talent');
      talent.append(roamImage(profile.skillIcon.replace('ui-art/','')),element('span',profile.skillName+' · '+profile.effect(rank+1)));
      const bondBox=element('p','专属结缘 · 【'+bond.name+'】：'+bond.summary,'roam-bond-note');
      dialogue.append(portrait,element('h4',npc.name+' · '+npc.title+(owned?' · '+'★'.repeat(rank+1):'')),
        element('p','「'+greetings[id]+'」'),talent,bondBox);
      const missing=npc.requiredSpots.filter(spotId=>!p.done.includes(spotId));
      if(!owned){
        if(bond.mode==='trial'){
          dialogue.append(button('开始【'+bond.name+'】· 免费结识',()=>openModal('trial',id),'partner-btn-jade'));
        }else if(missing.length){
          const bar=element('progress');
          bar.max=npc.requiredSpots.length;bar.value=bar.max-missing.length;
          bar.setAttribute('aria-label','结缘考验进度');
          dialogue.append(element('p','【'+bond.name+'】进度 '+bar.value+'/'+bar.max+' · 待完成：'+missing.map(sid=>region.spots.find(spot=>spot.id===sid).title).join('、')),
            bar,button('前往【'+bond.name+'】',()=>walk(region.spots.find(spot=>spot.id===missing[0])),'partner-btn-jade'));
        }else{
          dialogue.append(button('【'+bond.name+'】功成 · 免费结识',()=>apply('completeAffinity',id),'partner-btn-jade'));
        }
        const fast=button('持拜访帖直结 · 1帖',()=>apply('visitPartner',id),'partner-btn-bronze');
        fast.prepend(roamImage('mat-ticket.png'));fast.disabled=pending||!state.tickets;
        dialogue.append(fast);
      }else{
        const bondInfo=trainingRules.bondInfo(state,id);
        const bondLine=element('p','情谊 · 「'+bondInfo.name+'」 '+(bondInfo.next?bondInfo.bond+' / '+bondInfo.next.at:bondInfo.bond),'roam-bond-note');
        dialogue.append(bondLine);
        const chat=button(bondInfo.chatLeft?'雅叙闲谈 · 情谊 +5':'今日已雅叙',()=>apply('chatPartner',id),'partner-btn-jade');
        chat.disabled=pending||!bondInfo.chatLeft;dialogue.append(chat);
        if(bond.mode==='trial'){
          dialogue.append(button('重温【'+bond.name+'】',()=>openModal('trial',id),'partner-btn-bronze'));
        }
        if(rank>=2)dialogue.append(element('p','星级已臻三星圆满。'));
        else if(rank===1&&!state.claimed.includes('innerEntered'))dialogue.append(element('p','晋升内门弟子后可论道升至三星。'));
        else if(rank===1&&bondInfo.tier<3)dialogue.append(element('p','情谊达「相知同修」（80）后可论道升至三星。'));
        else{
          const up=button('持帖论道升星 · 1帖',()=>apply('visitPartner',id),'partner-btn-jade');
          up.prepend(roamImage('mat-ticket.png'));up.disabled=pending||!state.tickets;
          dialogue.append(up);
        }
        const active=state.ally===id,action=button(active?'已设为同行 · 休整待命':'设为同行出战',
          ()=>apply('ally',active?'':id),'partner-btn-bronze');
        action.disabled=pending;dialogue.append(action);
      }
    }
  }
  async function apply(action,pick){
    if(pending)return;
    pending=true;renderBag();
    if(modal)renderModal();
    try{
      state=await access(action,pick);onState(state);
      if(action==='ally')announce(pick?'已设为同行出战':'同门已休整待命');
      else{
        announce(state.workshopReceipt,true);
        if(action==='claimRoamBag'||action==='visitPartner'||action==='completeAffinity')spawnUiFloat(viewport,state.workshopReceipt,'gold');
      }
    }catch(error){
      if(action==='completeRoamTask')send('progress',{progress:progress(),rejectedSpot:pick.spot});
      announce(error.message);
    }
    finally{
      pending=false;update();
      if(completions.length)apply('completeRoamTask',completions.shift());
    }
  }
  function enter(id){
    closeModal();frame?.remove();
    region=regions[id];ready=false;telemetry=null;mapGeometry=null;atlasSelection=id;skillButtons.clear();skillRow.replaceChildren();
    dash.disabled=true;dash.style.setProperty('--cooldown','0%');
    frame=element('iframe',null,'roam-stage-frame');
    frame.title=region.name+' · 3D 游历';
    const p=progress(),snapshot=trainingRules.snapshot(state);
    gain.disabled=true;
    const params=new URLSearchParams({roam:id,training:JSON.stringify(snapshot),progress:JSON.stringify({done:p.done,owned:p.owned})});
    if(loadout?.length)params.set('loadout',JSON.stringify(loadout));
    frame.src='local-battle.html?v=fast2&'+params;viewport.prepend(frame);update();
  }
  async function open(id,back){
    if(panel.open)return;
    const token=++session;
    returnTo=back;region=null;find('#roam-title').textContent='山河云游';find('.roam-area').textContent='正在读取游历记录…';
    find('.roam-ticket b').textContent='';guide.replaceChildren();gain.replaceChildren();
    explore.replaceChildren();visit.replaceChildren();panel.showModal();
    try{
      const [saved,slots]=await Promise.all([access(),getLoadout()]);
      if(token!==session)return;
      state=saved;loadout=slots;enter(Object.hasOwn(regions,id)?id:Object.keys(regions)[0]);
      bagTimer=setInterval(renderBag,1000);
    }catch(error){if(token===session)announce(error.message);}
  }
  function close(){
    if(pending||completions.length)return;
    ++session;closeModal();frame?.remove();frame=null;ready=false;
    clearInterval(bagTimer);clearTimeout(receiptTimer);receipt.textContent='';panel.close();
    const back=returnTo;returnTo=null;back?.();
  }
  find('.roam-back').onclick=close;
  find('.roam-minimap-btn').onclick=()=>openModal('map');
  explore.onclick=()=>openModal('explore');
  visit.onclick=()=>openModal('visit');
  gain.onclick=()=>{if(region)apply('claimRoamBag');};
  dash.onclick=()=>send('qinggongDash');
  find('.roam-auto').onclick=event=>{
    auto=!auto;event.currentTarget.setAttribute('aria-pressed',String(auto));send('auto',{enabled:auto});
  };
  panel.addEventListener('cancel',event=>{event.preventDefault();if(modal)closeModal();else close();});
  for(const eventName of ['keydown','keyup'])panel.addEventListener(eventName,event=>{
    if(!ready||modal||!(/^(Key[WASD]|Arrow(?:Up|Down|Left|Right))$/.test(event.code)))return;
    event.preventDefault();send('moveInput',{code:event.code,down:eventName==='keydown'});
  });
  window.addEventListener('message',({source,data})=>{
    if(!frame||source!==frame.contentWindow||!panel.open)return;
    if(data?.type==='qingyun-local-skill'&&data.data?.kind==='error'){
      find('.roam-area').textContent='场景载入失败';
      announce(data.data.text);guide.replaceChildren(button('重试载入',()=>enter(region.id)));return;
    }
    if(data?.type!=='qingyun-roam-event'||data.region!==region.id)return;
    if(data.kind==='ready'){mapGeometry=data.map;ready=true;send('auto',{enabled:auto});update();}
    if(data.kind==='dismiss'&&modal)closeModal();
    if(data.kind==='talkNpc'&&region.partners.includes(data.partnerId))openModal('npc',data.partnerId);
    if(data.kind==='openRiddle'&&region.spots.some(spot=>spot.id===data.spot))openModal('riddle',null,data);
    if(data.kind==='spotDone'&&region.spots.some(spot=>spot.id===data.spot)){
      completions.push({region:region.id,spot:data.spot});
      if(!pending)apply('completeRoamTask',completions.shift());
    }
    if(data.kind==='telemetry'){
      telemetry=data;find('.roam-area').textContent=data.activeAreaName;
      dash.disabled=data.qinggongCd>0||data.fighting;
      dash.style.setProperty('--cooldown',data.qinggongCd/1.0*100+'%');
      drawMinimap(progress());
      for(const skill of data.skills.slice(0,4)){
        if(!skillButtons.has(skill.id)){
          const orb=button('',()=>send('cast',{id:skill.id}),'roam-skill');
          const icon=element('img');icon.src=window.skillIcons?.[skill.id]??('battle-art/'+skill.id+'.png');icon.alt=skill.name;
          icon.onerror=()=>{icon.replaceWith(element('span',skill.name));};
          orb.append(icon,element('small'));skillButtons.set(skill.id,orb);skillRow.append(orb);
        }
        const orb=skillButtons.get(skill.id);
        orb.disabled=!data.fighting||skill.remaining>0;
        orb.lastElementChild.textContent=skill.remaining>0?Math.ceil(skill.remaining):'';
      }
    }
  });
  return {open};
}
