function makeJourneyPanel(access,getChapters,art,openIdle){
  const panel=document.getElementById('journey-panel'),content=panel.querySelector('.journey-content');
  const title=panel.querySelector('h2'),status=panel.querySelector('output'),close=panel.querySelector('.journey-close');
  const numerals='一二三四五六七八九';
  const stageStates={current:'当前主线',cleared:'已完成',locked:'未到达'};
  let state,route,timer,request=0,activeChapter,selectedStage;
  function element(tag,classes,text){
    const entry=document.createElement(tag);
    if(classes)entry.className=classes;
    if(text!==undefined)entry.textContent=text;
    return entry;
  }
  function action(label,run,classes){
    const button=element('button',classes,label);button.type='button';
    button.onclick=run;
    return button;
  }
  function navigate(run){
    panel.close();run();
  }
  function updateIdle(){
    const label=content.querySelector('[data-idle-status]'),offer=skillInventory.previewIdle(state);
    if(label&&offer)label.textContent=offer.vein+' · '+offer.ticks+'/'+skillInventory.config.idleLimit+' 份 · '+offer.events.length+' 桩奇遇';
  }
  function loot(values,classes){
    const list=element('ul',classes);
    const materials={'修为':'cultivation','武学书':'books','经验珠':'orb','伙伴心得':'pages','灵砂':'sand','云髓':'marrow','玄铁精矿':'iron','星纹石':'starstone','拜访帖':'ticket','招募帖':'ticket'};
    for(const [name,amount] of values){
      const item=element('li');
      item.dataset.material=materials[name]??'cultivation';
      const icon=sheetMaterial(item.dataset.material);
      item.append(icon,element('span','chapter-loot-name',name),element('b','','×'+amount));
      list.append(item);
    }
    return list;
  }
  function idlePanel(){
    const row=element('section','chapter-idle');
    const heading=element('div','chapter-idle-top');
    const chest=element('img','chapter-idle-chest');chest.src='ui-art/idle-chest.png';chest.alt='';
    heading.append(chest,element('h3','','匣中洞天 · 乾坤聚灵匣'));
    const label=element('p','','首次通关 1-3 后开始累计。');label.dataset.idleStatus='';
    row.append(heading,label,action('进入匣中洞天',()=>navigate(openIdle)));
    return row;
  }
  function renderDetail(detail,stage){
    detail.replaceChildren();
    detail.append(element('p','chapter-synopsis',stage.synopsis));
    if(stage.objective)detail.append(element('p','',stage.objective));
    if(stage.rewards.length){
      const rewards=element('div','chapter-stage-reward');
      rewards.append(element('small','',stage.rewardLabel),loot(stage.rewards,'chapter-stage-loot'));
      detail.append(rewards);
    }
    const tier=skillInventory.config.idleTiers.find(candidate=>candidate.stage===stage.id);
    if(tier)detail.append(element('p','chapter-stage-rate',tier.stage+' 档每份 '+tier.cultivation+' 修为 · '+tier.books+' 本武学书 · '+tier.orbs+' 颗经验珠 · '+tier.iron+' 玄铁精矿'+(tier.starEvery?' · 每 '+tier.starEvery+' 份获星纹石 ×1':'')));
    if(stage.run)detail.append(action(stage.label,()=>navigate(stage.run),'chapter-go'));
  }
  function render(){
    content.replaceChildren();
    const options=element('nav','chapter-tabs');
    options.setAttribute('aria-label','选择主线章节');
    for(const number of route.chapters.keys()){
      const chapterName='第'+(numerals[number-1]??number)+'章';
      const pick=action(chapterName,()=>{
        if(activeChapter===number)return;
        activeChapter=number;selectedStage=null;render();
        content.querySelector('.chapter-tabs [aria-pressed=true]')?.focus({preventScroll:true});
      });
      pick.setAttribute('aria-pressed',String(number===activeChapter));
      options.append(pick);
    }
    content.append(options);
    const scene=element('section','chapter-map');
    scene.setAttribute('aria-label',route.names[activeChapter-1]??'关卡路线');
    const painting=element('img','chapter-map-art');
    painting.alt='';painting.draggable=false;
    const focus=element('div','chapter-focus');
    const tag=element('span','chapter-focus-status');
    const title=element('h3','chapter-focus-title');
    focus.append(tag,title);
    const name=element('h3','chapter-map-title',route.names[activeChapter-1]??'关卡路线');
    const epigraph=element('p','chapter-epigraph',route.epigraphs[activeChapter-1]);
    const track=element('ol','chapter-road');
    const detail=element('section','chapter-detail');
    const stages=route.chapters.get(activeChapter);
    const initial=stages.find(stage=>stage.key===selectedStage)??stages.find(stage=>stage.state==='current')??stages[0];
    selectedStage=initial.key;
    function showStage(stage){
      scene.dataset.place=stage.place;
      const source=stage.place==='ferry'?art.ferry:stage.place==='home'?'scene-art/outer-court.jpg':
        stage.place==='road'?'scene-art/ancient-road.jpg':'scene-art/roam-wilds.jpg';
      if(painting.getAttribute('src')!==source)painting.src=source;
      tag.textContent=[stage.id,stageStates[stage.state]].join(' · ');
      title.textContent=stage.title;
      renderDetail(detail,stage);
    }
    for(const stage of stages){
      const item=element('li'),pick=action(stage.id,()=>{
        selectedStage=stage.key;
        for(const button of track.querySelectorAll('button'))button.setAttribute('aria-pressed',String(button===pick));
        showStage(stage);
      },'chapter-stage');
      pick.dataset.state=stage.state;pick.setAttribute('aria-pressed',String(stage===initial));
      pick.setAttribute('aria-label',stage.id+'，'+stage.title+'，'+stageStates[stage.state]);
      item.append(pick);track.append(item);
    }
    const body=element('div','chapter-main');
    scene.append(painting,name,epigraph,focus,track);
    body.append(scene,detail);
    content.append(body,idlePanel());
    showStage(initial);
    track.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'nearest',inline:'nearest'});
    options.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'nearest',inline:'nearest'});
    updateIdle();
  }
  close.onclick=()=>panel.close();
  panel.addEventListener('close',()=>clearInterval(timer));
  return {async open(){
    if(panel.open)return;
    const token=++request;
    state=null;
    title.textContent='闯关';
    status.textContent='正在读取…';content.replaceChildren();panel.showModal();
    try{
      const saved=await access();
      if(token!==request||!panel.open)return;
      state=saved;route=getChapters();
      activeChapter=route.chapter;selectedStage=null;
      status.textContent='';render();
      clearInterval(timer);timer=setInterval(updateIdle,1000);
    }catch(error){if(token===request&&panel.open)status.textContent=error.message;}
  }};
}
