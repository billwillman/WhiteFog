function makeIdleDiorama(access,onState,launchBattle){
  const panel=document.getElementById('idle-panel');
  const find=selector=>panel.querySelector(selector);
  const stage=find('.diorama-viewport'),frame=find('iframe'),hud=find('.diorama-hud');
  const status=find('output'),meter=find('.diorama-meter span'),array=find('.diorama-array');
  const wisp=find('.diorama-wisp'),stele=find('.diorama-stele'),encounter=find('.diorama-encounter');
  const loot=find('.diorama-loot'),claim=find('.diorama-claim'),battle=find('.diorama-battle');
  const tabs=find('.diorama-biomes'),specialty=find('.diorama-specialty'),controls=find('.diorama-controls');
  const limit=skillInventory.config.idleLimit;
  const materials={books:'武学书',orbs:'经验珠',coins:'丹坊灵钱',herb_mist:'青雾草'};
  const names=reward=>Object.entries(reward).filter(([,amount])=>Number.isFinite(amount)&&amount>0)
    .map(([key,amount])=>({key,amount,name:materials[key]??rewardName(key)}));
  function rewardName(key){
    if(key.startsWith('seed_'))return (leisureRules.herbs[key.slice(5)]?.name??key)+'种';
    return trainingRules.rewardName(key);
  }
  const describe=reward=>reward.text??names(reward).map(({name,amount})=>name+' ×'+amount).join(' · ');
  let state,board,busy=false,timer,dashTimer,dashUntil=0,patrolStatus='',stageKey='',cardKey='',lootKey='';
  let session=0,toastTimer;

  function element(tag,label,className){
    const node=document.createElement(tag);
    if(label)node.textContent=label;
    if(className)node.className=className;
    return node;
  }
  function button(label,onclick,disabled=false){
    const node=element('button',label);
    node.type='button';node.onclick=onclick;node.disabled=disabled;
    return node;
  }
  function setText(node,label){
    if(node.textContent!==label)node.textContent=label;
  }
  function sendPatrol(){
    frame.contentWindow?.postMessage({type:'qingyun-diorama',paused:!panel.open||document.hidden,
      speed:Date.now()<dashUntil?2.5:1},'*');
  }
  frame.addEventListener('load',sendPatrol);
  document.addEventListener('visibilitychange',sendPatrol);
  window.addEventListener('message',({source,data})=>{
    if(source!==frame.contentWindow||data?.type!=='qingyun-local-skill')return;
    if(data.data.kind==='ready')patrolStatus='神游巡山中';
    else if(data.data.kind==='error')patrolStatus=data.data.text;
    else return;
    sendPatrol();
    if(panel.open)refresh();
  });

  function syncViewport(offer){
    const snapshot=trainingRules.snapshot(state);
    const ally=offer.companion?.id||state.ally||'';
    snapshot.ally=ally;
    snapshot.allyRank=ally===state.recruit?state.allyRank:0;
    snapshot.arts=board.slots.filter(id=>snapshot.learnedArts.includes(id));
    const biome=skillInventory.idleBiomes[offer.focus];
    const params=new URLSearchParams({diorama:'1',biome:offer.focus,encounter:biome.encounter,
      dioramaAlly:ally,loadout:JSON.stringify(skillInventory.loadout(board)),training:JSON.stringify(snapshot)});
    const url='local-battle.html?'+params;
    // Cultivation and the latest action receipt do not affect the viewport.
    snapshot.cultivation=0;
    const signature=JSON.stringify([offer.focus,ally,params.get('loadout'),snapshot]);
    if(stageKey!==signature){
      stageKey=signature;
      patrolStatus='正在载入三维实景…';
      frame.src=url;
    }
  }
  function progress(label,value,max){
    const row=element('div',null,'diorama-progress');
    const bar=element('progress');bar.max=max;bar.value=value;
    bar.setAttribute('aria-label',label);
    row.append(element('span',label+' '+Math.min(value,max)+' / '+max),bar);
    return row;
  }
  function showReward(label,reward,node){
    const text=label+' · '+describe(reward);
    status.textContent=text;
    clearTimeout(toastTimer);
    toastTimer=setTimeout(()=>{if(status.textContent===text)status.textContent='';},3800);
    if(node)node.animate([
      {boxShadow:'inset 0 0 0 #ffe3a400'},
      {boxShadow:'inset 0 0 25px #ffe3a4ad'},
      {boxShadow:'inset 0 0 0 #ffe3a400'}
    ],{duration:520,easing:'ease-out'});
    spawnUiFloat(stage,text);
  }
  function drawSpecialty(offer){
    const {focus,owned,stationed,companion,swordIntent,temperCount,mineLevel,mineVein,mineExp,mineThreshold,
      rawOres,crystalEnergy,season,herbClue}=offer;
    const key=JSON.stringify([focus,owned,stationed,busy,swordIntent,temperCount,mineLevel,mineExp,rawOres,crystalEnergy,season,herbClue]);
    if(cardKey===key)return;
    cardKey=key;
    const title={qi:'周天剑意',mine:'地脉深掘',herb:'四时灵候'};
    const station=element('div',null,'diorama-station');
    station.setAttribute('role','group');station.setAttribute('aria-label','驻守指派');
    for(const id of ['',...owned]){
      const option=button(trainingRules.companions[id]??'空置',()=>act('stationIdle',id),busy);
      option.setAttribute('aria-pressed',String(stationed[focus]===id));
      const assigned=Object.keys(stationed).find(realm=>id&&stationed[realm]===id);
      if(assigned&&assigned!==focus)option.title='移自'+skillInventory.idleBiomes[assigned].place;
      station.append(option);
    }
    specialty.replaceChildren(element('h3',title[focus]),
      element('p','驻守指派 · '+(companion?.bonus??'当前境域空置')),station);
    const actions=element('div',null,'diorama-options');
    const reward=(label,action,enabled=true)=>button(label,()=>act(action,null,result=>showReward(label,result,specialty)),busy||!enabled);
    if(focus==='qi'){
      specialty.append(progress('剑意感悟',swordIntent,100),element('p','已淬体 '+temperCount+'/15 次'));
      actions.append(reward('循锋悟剑','comprehendSword',swordIntent>=100),reward('引气淬体','temperBody',swordIntent>=100));
    }else if(focus==='mine'){
      specialty.append(element('p','Lv.'+mineLevel+' '+mineVein),progress('勘脉进度',mineExp,mineThreshold??999));
      if(mineThreshold)actions.append(reward('深掘晋层','deepenMine',mineExp>=mineThreshold));
      actions.append(reward('未剖原石 ×'+rawOres+' · 挥剑解石','crackRawOre',rawOres>0),
        reward('采掘晶簇（余 '+crystalEnergy+'）','shatterIdleCrystal',crystalEnergy>0));
    }else{
      specialty.append(element('p',season[0]+' · 主产'+rewardName(season[1]),'diorama-season'),progress('寻药线索',herbClue,100));
      actions.append(reward('敛息稳采','harvestHerbSafe',herbClue>=100),
        button('拔剑夺株 · 战护药兽',()=>act('challengeHerbBeast',null,challenge=>{
          panel.close();launchBattle(null,challenge);
        }),busy||herbClue<100));
    }
    specialty.append(actions);
  }
  function refresh(){
    const offer=skillInventory.previewIdle(state);
    stage.hidden=controls.hidden=!offer;
    if(!offer)return null;
    if(panel.open&&board)syncViewport(offer);
    const count=Math.min(limit,offer.ticks)+'/'+limit;
    setText(hud.children[0],offer.vein);
    setText(hud.children[1],offer.companion?offer.companion.name+' · '+offer.companion.bonus:'本境无人驻守');
    setText(hud.children[2],Date.now()<dashUntil&&patrolStatus==='神游巡山中'?'周天催动 · 2.5× 疾行':patrolStatus);
    setText(meter,count);
    setText(wisp,'先天紫气 ×'+offer.wispEnergy);
    wisp.hidden=!offer.wispEnergy;wisp.disabled=busy;
    stele.hidden=!offer.events.length;stele.disabled=busy;
    setText(array.querySelector('span'),offer.boostUsed>=3?'今日 3/3':offer.boostCost?offer.boostCost+' 灵钱':'免费');
    array.disabled=busy||offer.boostUsed>=3||offer.ticks>=limit;
    setText(claim,'启匣纳宝 · '+count);
    claim.disabled=busy||!offer.ticks;
    battle.disabled=busy;
    for(const tab of tabs.children){
      tab.setAttribute('aria-pressed',String(tab.dataset.focus===offer.focus));
      tab.disabled=busy;
    }
    drawSpecialty(offer);
    const key=JSON.stringify([!offer.ticks,offer.loot,offer.legacyShares]);
    if(key!==lootKey){
      lootKey=key;
      loot.replaceChildren(element('strong','乾坤匣灵蕴盘'+(offer.ticks?'':' · 单份预览')));
      for(const {key,name,amount} of names(offer.loot)){
        const chip=element('span',name+' ×'+amount,'diorama-chip');
        if(!['coins','herb_mist'].includes(key))chip.prepend(sheetMaterial(key));
        loot.append(chip);
      }
      if(offer.legacyShares)loot.append(element('small','旧游历余存 '+offer.legacyShares+' 份 · 启匣后补入'));
    }
    return offer;
  }
  async function act(action,pick,onSuccess){
    if(busy)return;
    busy=true;
    const current=session;
    if(action)status.textContent='';
    if(action)refresh();
    try{
      const saved=await access(action,pick);
      onState(saved);
      if(current!==session||!panel.open)return;
      state=saved;
      onSuccess?.(saved.martial?.receipt);
    }catch(error){
      if(current===session)status.textContent=error.message;
    }finally{
      if(current===session){busy=false;if(panel.open)refresh();}
    }
  }
  for(const [id,biome] of Object.entries(skillInventory.idleBiomes)){
    const tab=button(biome.name,()=>act('setIdleFocus',id));
    tab.dataset.focus=id;tab.append(element('span',biome.place));tabs.append(tab);
  }
  wisp.onclick=()=>act('absorbIdleWisp',null,result=>showReward('吸收先天紫气',result,wisp));
  stele.onclick=()=>{
    const id=skillInventory.previewIdle(state)?.events[0];
    if(!id||busy)return;
    const [title,story,...choices]=skillInventory.idleEvents[id];
    encounter.replaceChildren(element('h3',title),element('p',story));
    for(const [choice,[label,reward]] of choices.entries()){
      encounter.append(button(label+' · '+describe(reward),()=>act('resolveIdleEvent',{id,choice},result=>{
        encounter.hidden=true;showReward(title,result);array.focus();
      })));
    }
    encounter.append(button('稍后探查',()=>{encounter.hidden=true;stele.focus();}));
    encounter.hidden=false;encounter.querySelector('button').focus();
  };
  array.onclick=()=>act('boostIdle',null,result=>{
    dashUntil=Date.now()+6000;
    sendPatrol();
    clearTimeout(dashTimer);
    dashTimer=setTimeout(()=>{sendPatrol();if(panel.open)refresh();},6000);
    showReward('周天阵眼催动',{text:'灵蕴 +'+result.shares+' 份 · 四时灵候轮转'},array);
  });
  claim.onclick=()=>act('claimBooks',null,result=>showReward('启匣纳宝',result,claim));
  battle.onclick=()=>{
    const tier=state?.martial?.idle?.tier;
    if(busy||!tier)return;
    panel.close();launchBattle(tier);
  };
  find('.diorama-close').onclick=()=>panel.close();
  panel.addEventListener('close',()=>{
    if(panel.open)return;
    session++;busy=false;
    clearInterval(timer);sendPatrol();
  });
  return {async open(receipt){
    if(panel.open)return;
    const current=++session;
    busy=false;state=null;board=null;stage.hidden=controls.hidden=encounter.hidden=true;
    panel.showModal();status.textContent='正在寻访灵脉…';
    try{
      state=await access();
      if(current!==session||!panel.open)return;
      onState(state);
      const snapshot=trainingRules.snapshot(state);
      board=await skillInventory.readForBattle(snapshot.learnedArts,snapshot.previousArt);
      if(current!==session||!panel.open)return;
      if(!refresh()){status.textContent='首次通关 1-3 后开放洞天。';return;}
      status.textContent=receipt??'';
      if(receipt)spawnUiFloat(stage,receipt);
      sendPatrol();
      timer=setInterval(()=>{
        const offer=refresh();
        const saved=state?.martial?.idle;
        if(offer&&saved&&Date.now()>=saved.nextAt)act();
      },1000);
    }catch(error){if(current===session)status.textContent=error.message;}
  }};
}
