function makeIdleDiorama(access,onState,launchBattle){
  const panel=document.getElementById('idle-panel');
  const stage=panel.querySelector('.diorama-viewport'),status=panel.querySelector('output');
  const find=selector=>panel.querySelector(selector);
  const belt=find('.diorama-belt'),hero=find('.diorama-hero'),companion=find('.diorama-companion');
  const hud=find('.diorama-hud'),meter=find('.diorama-meter'),array=find('.diorama-array');
  const crystal=find('.diorama-crystal'),wisp=find('.diorama-wisp'),stele=find('.diorama-stele');
  const encounter=find('.diorama-encounter'),loot=find('.diorama-loot'),claim=find('.diorama-claim');
  const battle=find('.diorama-battle'),cards=find('.diorama-biomes'),target=find('.diorama-target');
  const patrolArt={qi:'npc-male-cultivator.png',mine:'diorama-crystal.png',herb:'herb-mature.png'};
  const targetArt=new Image();targetArt.alt='';
  const targetLabel=document.createElement('span');target.append(targetArt,targetLabel);
  const art={cultivation:'修为',books:'武学书',orbs:'经验珠',coins:'丹坊灵钱',herb_mist:'青雾草'};
  const names=reward=>trainingRules.rewardItems(reward).filter(item=>item.amount)
    .map(({key,name,amount})=>({key,name:art[key]??name,amount}));
  const describe=reward=>names(reward).map(({name,amount})=>name+' +'+amount).join(' · ');
  const limit=skillInventory.config.idleLimit;
  let state,busy=false,openedEvent,hp=3,clock,last=0,scroll=0,dashUntil=0,strikeAt=0,frame=0;
  let displayKey='',wispSwipe,trailEvent,pauseUntil=0;

  const element=(tag,text,className)=>{
    const node=document.createElement(tag);
    if(text)node.textContent=text;
    if(className)node.className=className;
    return node;
  };
  function setText(node,value){
    if(node.textContent!==value)node.textContent=value;
  }
  function button(label,run){
    const node=element('button',label);node.type='button';node.onclick=run;
    return node;
  }
  function pulse(node,name){
    node.getAnimations().filter(animation=>animation.id===name).forEach(animation=>animation.cancel());
    const motions={
      hit:[{translate:'0'},{translate:'-5px 2px'},{translate:'5px -2px'},{translate:'0'}],
      strike:[{translate:'0'},{translate:'27px -12px',rotate:'-8deg'},{translate:'0'}],
      chest:[{scale:1},{scale:1.6,filter:'brightness(2)'},{scale:1}]
    };
    const animation=node.animate(motions[name],350);animation.id=name;
  }
  function arc(x,y){
    const node=element('i',null,'diorama-arc');
    node.style.left=x+'%';node.style.top=y+'%';stage.append(node);
    setTimeout(()=>node.remove(),360);
  }
  function scatter(x,y,keys=['iron','orbs','cultivation']){
    const width=stage.clientWidth,height=stage.clientHeight;
    for(let i=0;i<8;i++){
      const key=keys[i%keys.length],icon=key==='coins'||key==='herb_mist'?
        element('i','✦','diorama-spark'):sheetMaterial(key);
      icon.classList.add('diorama-flight');icon.style.left=x+'%';icon.style.top=y+'%';
      stage.append(icon);
      const spread=(i-3.5)*12;
      const animation=icon.animate([
        {transform:'translate(0,0) scale(.5)',opacity:0},
        {transform:'translate('+spread+'px,-38px) scale(1)',opacity:1,offset:.28},
        {transform:'translate('+(spread*1.2)+'px,6px) scale(.9)',opacity:1,offset:.55},
        {transform:'translate('+((.91-x/100)*width)+'px,'+((.21-y/100)*height)+'px) scale(.15)',opacity:0}
      ],{duration:750+i*36,easing:'ease-out'});
      animation.finished.then(()=>{icon.remove();if(i===7)pulse(meter,'chest');},()=>icon.remove());
    }
  }
  function refresh(now=Date.now()){
    const offer=skillInventory.previewIdle(state,now);
    stage.hidden=!offer;
    find('.diorama-controls').hidden=!offer;
    if(!offer)return null;
    const biome=skillInventory.idleBiomes[offer.focus],ally=offer.companion;
    if(stage.dataset.biome!==offer.focus){
      stage.dataset.biome=offer.focus;
      for(const tile of belt.children)tile.style.backgroundImage='url("'+biome.art+'")';
      targetLabel.textContent=biome.target;
      targetArt.src='ui-art/'+patrolArt[offer.focus];
      belt.animate([{opacity:.35},{opacity:1}],350);
    }
    if(ally&&companion.dataset.id!==ally.id){companion.src=ally.portrait;companion.dataset.id=ally.id;}
    companion.parentElement.hidden=!ally;
    const count=offer.ticks+'/'+limit;
    setText(hud.children[0],offer.vein);
    setText(hud.children[1],ally?ally.name+'协守 · 修为 +'+ally.bonusPct+'%':'独行巡山');
    setText(hud.children[2],'可劈晶簇 '+offer.crystalEnergy+' · 紫气团 '+offer.wispEnergy);
    setText(meter.querySelector('span'),count);
    crystal.hidden=!offer.crystalEnergy;
    crystal.setAttribute('aria-label','伴生星纹寒铁晶簇 · 耐久 '+hp+'/3');
    for(const [index,pip] of [...crystal.querySelectorAll('i')].entries())pip.classList.toggle('spent',index>=hp);
    wisp.hidden=!offer.wispEnergy;
    stele.hidden=!offer.events.length;
    if(trailEvent!==offer.events[0]){
      trailEvent=offer.events[0];
      pauseUntil=trailEvent?performance.now()+1550:0;
    }
    setText(array.querySelector('span'),offer.boostUsed>=3?'今日 3/3':offer.boostCost?offer.boostCost+'灵钱':'免费');
    array.disabled=busy||offer.boostUsed>=3;
    setText(claim,'启匣纳宝 · '+count);
    claim.disabled=busy||!offer.ticks;
    battle.disabled=busy;
    for(const card of cards.children){
      card.setAttribute('aria-pressed',String(card.dataset.focus===offer.focus));
      card.disabled=busy;
    }
    const key=JSON.stringify([offer.ticks===0,offer.loot,offer.legacyShares]);
    if(key!==displayKey){
      displayKey=key;
      loot.replaceChildren(element('strong',offer.ticks?'乾坤匣灵蕴盘':'单份产出预览'));
      for(const {key,name,amount} of names(offer.loot)){
        const chip=element('span',name+' ×'+amount,'diorama-chip');
        if(!['coins','herb_mist'].includes(key))chip.prepend(sheetMaterial(key));
        loot.append(chip);
      }
      if(offer.legacyShares)loot.append(element('small','旧游历余存 '+offer.legacyShares+' 份 · 启匣后补入'));
    }
    return offer;
  }
  function animate(now){
    if(!panel.open)return;
    const dt=last?Math.min(50,now-last):0;last=now;
    const dash=now<dashUntil,waiting=!dash&&(now<pauseUntil||!encounter.hidden);
    stage.classList.toggle('at-encounter',waiting);
    stage.classList.toggle('is-overdrive',dash);
    scroll=(scroll+dt*.034*(dash?3.5:waiting?0.3:1))%(stage.clientWidth||1);
    belt.style.transform='translate3d('+(-scroll)+'px,0,0)';
    if(!stage.hidden&&!waiting&&now>=strikeAt){
      strikeAt=now+(dash?650:3500);
      pulse(hero,'strike');arc(59,72);pulse(target,'hit');
      scatter(63,76,stage.dataset.biome==='herb'?['seed_mist','seed_dew']:undefined);
    }
    if(now>=clock){clock=now+250;refresh();}
    frame=requestAnimationFrame(animate);
  }
  async function act(action,pick,onSuccess){
    if(busy)return false;
    busy=true;refresh();status.textContent='';
    try{
      const saved=await access(action,pick);
      state=saved;onState(saved);
      if(panel.open)onSuccess?.(saved.martial?.receipt);
      return true;
    }catch(error){status.textContent=error.message;return false;}
    finally{busy=false;refresh();}
  }
  for(const [id,biome] of Object.entries(skillInventory.idleBiomes)){
    const card=button(biome.name,()=>act('setIdleFocus',id));
    card.dataset.focus=id;
    const hint=element('small');
    for(const part of biome.hint.split(' · '))hint.append(element('span',part));
    card.append(element('span',biome.place),hint);
    cards.append(card);
  }
  crystal.onclick=async()=>{
    if(busy||hp===0)return;
    hp--;pulse(crystal,'hit');pulse(hero,'strike');arc(78,77);refresh();
    if(hp)return;
    await act('shatterIdleCrystal',null,reward=>{
      for(let i=0;i<9;i++){
        const shard=element('i',null,'diorama-shard');stage.append(shard);
        const angle=i*Math.PI*2/9;
        shard.animate([{transform:'translate(0,0) rotate(0)',opacity:1},
          {transform:'translate('+Math.cos(angle)*60+'px,'+Math.sin(angle)*60+'px) rotate(180deg)',opacity:0}],490)
          .finished.then(()=>shard.remove(),()=>shard.remove());
      }
      scatter(83,79,Object.keys(reward));
      spawnUiFloat(stage,describe(reward));
      status.textContent='晶簇已碎 · '+describe(reward);
    });
    hp=3;refresh();
  };
  function absorb(){
    act('absorbIdleWisp',null,()=>{
      const from=wisp.getBoundingClientRect(),to=hero.getBoundingClientRect(),box=stage.getBoundingClientRect();
      const ribbon=element('i',null,'diorama-ribbon');
      ribbon.style.left=from.x+from.width/2-box.x+'px';ribbon.style.top=from.y+from.height/2-box.y+'px';
      ribbon.style.width=Math.hypot(to.x+to.width/2-from.x-from.width/2,to.y+to.height*.3-from.y-from.height/2)+'px';
      ribbon.style.rotate=Math.atan2(to.y+to.height*.3-from.y-from.height/2,to.x+to.width/2-from.x-from.width/2)+'rad';
      stage.append(ribbon);setTimeout(()=>ribbon.remove(),550);
      status.textContent='+10 秒聚灵提速 · 修为 +3';
      spawnUiFloat(stage,status.textContent);
    });
  }
  wisp.onclick=absorb;
  stage.addEventListener('pointerdown',event=>{
    if(event.pointerType!=='mouse'&&!event.target.closest('button'))wispSwipe=event.pointerId;
  });
  stage.addEventListener('pointermove',event=>{
    if(event.pointerId!==wispSwipe||!event.buttons||wisp.hidden||busy)return;
    const box=wisp.getBoundingClientRect();
    if(event.clientX>=box.left&&event.clientX<=box.right&&event.clientY>=box.top&&event.clientY<=box.bottom){
      wispSwipe=null;absorb();
    }
  });
  for(const type of ['pointerup','pointercancel'])stage.addEventListener(type,()=>{wispSwipe=null;});
  stele.onclick=()=>{
    if(busy)return;
    const id=skillInventory.previewIdle(state)?.events[0];
    if(!id)return;
    const [name,story,...choices]=skillInventory.idleEvents[id];
    const dismiss=button('稍后探查',()=>{encounter.hidden=true;stele.focus();});
    encounter.replaceChildren(element('h3',name),element('p',story));
    for(const [index,[label,reward]] of choices.entries()){
      const choice=button(label+' · '+describe(reward),()=>act('resolveIdleEvent',{id,choice:index},drops=>{
        encounter.hidden=true;scatter(13,65,Object.keys(drops));status.textContent=name+' · '+describe(drops);
        spawnUiFloat(stage,describe(drops));array.focus();
      }));
      encounter.append(choice);
    }
    encounter.append(dismiss);encounter.hidden=false;encounter.querySelector('button').focus();
  };
  array.onclick=()=>act('boostIdle',null,result=>{
    dashUntil=performance.now()+6000;strikeAt=0;
    status.textContent='周天阵眼催动 · 御风疾行 · 灵蕴 +'+result.shares+' 份';
    scatter(42,68);spawnUiFloat(stage,status.textContent);
  });
  claim.onclick=()=>act('claimBooks',null,reward=>{
    if(!reward?.cultivation)return;
    status.textContent='启匣纳宝 · '+describe(reward);
    scatter(52,71,names(reward).map(item=>item.key));
    spawnUiFloat(stage,status.textContent);
  });
  battle.onclick=()=>{
    const tier=state?.martial?.idle?.tier;
    if(busy||!tier)return;
    panel.close();launchBattle(tier);
  };
  find('.diorama-close').onclick=()=>panel.close();
  panel.addEventListener('close',()=>{if(!panel.open)cancelAnimationFrame(frame);});
  return {async open(){
    if(panel.open)return;
    trailEvent=undefined;pauseUntil=0;state=null;stage.hidden=true;find('.diorama-controls').hidden=true;encounter.hidden=true;
    panel.showModal();status.textContent='正在寻访灵脉…';
    try{
      state=await access();onState(state);
      if(!panel.open)return;
      status.textContent=refresh()?'':'首次通关 1-3 后开放洞天。';
      last=0;clock=0;strikeAt=performance.now()+1400;
      frame=requestAnimationFrame(animate);
    }catch(error){status.textContent=error.message;}
  }};
}
