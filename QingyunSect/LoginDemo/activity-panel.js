function makeActivityPanel(access,getEntries,onState,art,leisureGates,openIdle){
  const page=document.getElementById('activities-panel');
  const content=page.querySelector('.activity-body'),status=page.querySelector('output');
  const tabs=[...page.querySelectorAll('[data-activity-group]')],exit=page.querySelector('.activity-exit');
  let group='travel',state,busy=false,request=0,towerFloor,towerChapter=null,towerResize,patrolTimer,tributeTimer;
  const activeEntries=new Map();
  const leisure=makeLeisureView(playLeisure,art);
  leisure.onSelect(()=>{if(!busy){status.textContent='';render(true);}});
  const labels={available:'可挑战',pending:'待领赏',claimed:'已领赏',locked:'未开放'};
  const uses={cultivation:'在「修行」消耗，用于突破境界。',pages:'在「伙伴」消耗，用于指点同行伙伴。',tickets:'在「伙伴」或「宗门」用于招募与结交同门。',
    sand:'在「装备」温养定风珠或照隙镜。',marrow:'在百炼工坊温养飞剑、强化装备或精炼器魂。',
    iron:'在百炼工坊用于强化、锻造和器魂精炼。',starstone:'在百炼工坊用于双宝融炼或星纹精炼。'};
  function element(tag,classes,text){
    const el=document.createElement(tag);
    if(classes)el.className=classes;
    if(text!==undefined)el.textContent=text;
    return el;
  }
  function headline(name,text){
    const header=element('div','activity-heading');
    header.append(element('h3','',name),element('span','',text));
    return header;
  }
  function entriesFor(entries,group){
    const list=entries.filter(entry=>entry.group===group);
    if(group!=='tower')return list;
    // Published bundles may still supply the older tower card shape.
    return list.map(entry=>{
      if(entry.chapterId)return entry;
      const floorNumber=Number(entry.key.slice(5));
      return {...entry,floorNumber,chapterId:trainingRules.towerChapterId(floorNumber),
        bossKind:trainingRules.towerBossKind(floorNumber)};
    });
  }
  function activityLoot(rewards,title){
    const inventory=element('div','tower-loot'),list=element('ul','tower-loot-list');
    const use=element('p','tower-loot-use');use.hidden=true;use.setAttribute('aria-live','polite');
    inventory.append(element('h4','',title),list,use);
    for(const reward of rewards){
      const slot=element('li'),item=element('button','tower-loot-item'),image=sheetMaterial(reward.key);
      item.type='button';item.dataset.material=reward.key;item.setAttribute('aria-pressed','false');
      image.setAttribute('aria-hidden','true');
      item.append(image,element('span','tower-loot-name',reward.name),element('b','tower-loot-count','×'+reward.amount));
      item.onclick=()=>{
        const open=item.getAttribute('aria-pressed')==='false';
        for(const button of list.querySelectorAll('button'))button.setAttribute('aria-pressed',String(open&&button===item));
        use.textContent=uses[reward.key]??(reward.key.startsWith('seed_')?'在「闲修 → 灵田种药」播种或培育。':'');use.hidden=!open||!use.textContent;
      };
      slot.append(item);list.append(slot);
    }
    return inventory;
  }
  function card(entry,busy,titleInScene=false){
    const row=element('section',entry.floor?'tower-detail':'activity-detail');
    row.dataset.activity=entry.key;row.dataset.state=entry.state;
    const top=element('div','activity-row-top');
    top.append(element('h3','',entry.floor??entry.title));
    if(!entry.floor&&(entry.group==='duties'||entry.state!=='available'))top.append(element('span','activity-stamp',labels[entry.state]));
    const copy=element('div','activity-copy');
    if(!titleInScene)copy.append(top);
    if(entry.stamp&&!titleInScene)copy.append(element('span','activity-stamp',entry.stamp));
    copy.append(element('p','',entry.detail));
    if(entry.requirement)copy.append(element('p','',entry.requirement));
    if(entry.reward?.length){
      const title=entry.stamp?'掉落预览':entry.floor?'首通奖励':entry.group==='duties'?'差事奖励':'挑战奖励';
      copy.append(activityLoot(entry.reward,title));
    }
    if(entry.run||entry.action||entry.stamp||entry.label){
      const action=element('button','activity-action',entry.label);
      action.type='button';action.disabled=busy||(!entry.run&&!entry.action);
      action.onclick=entry.action?()=>claim(entry.action):()=>{
        if(busy)return;
        close();entry.run();
      };
      copy.append(action);
    }
    row.append(copy);
    return row;
  }
  function renderActivity(list){
    const selected=list.find(entry=>entry.key===activeEntries.get(group))??list.find(entry=>entry.state==='pending')??
      list.find(entry=>entry.state==='available')??list[0];
    if(!selected)return;
    activeEntries.set(group,selected.key);
    const layout=element('div','activity-view');
    layout.dataset.activityView=group;
    const scene=element('div','activity-feature');
    const artwork=element('img','activity-feature-art');
    artwork.alt='';artwork.draggable=false;
    const travelArt={mountainHunt:'roam-wilds.jpg',yard:'roam-swordyard.jpg',duel:'ancient-road.jpg'};
    artwork.src=group==='travel'?'scene-art/'+(travelArt[selected.key]??travelArt.mountainHunt):
      group==='realm'?'scene-art/thunder-realm.jpg':group==='duties'?'scene-art/outer-court.jpg':art.region;
    scene.append(artwork);
    if(group==='duties'){
      const complete=list.filter(entry=>entry.state==='claimed').length;
      scene.append(headline('今日宗务悬赏',complete+' / '+list.length+' 已领赏'));
      const board=element('div','duty-board');
      board.append(...list.map(entry=>card(entry,busy)));
      layout.append(scene,board);content.append(layout);return;
    }else{
      scene.append(headline(selected.title,selected.stamp??(group==='travel'&&selected.state==='available'?'可前往':labels[selected.state])));
    }
    layout.append(scene);
    if(list.length>1){
      const choices=element('div','activity-choices');
      choices.setAttribute('role','group');
      choices.setAttribute('aria-label',group==='travel'?'选择游历地点':'选择活动');
      for(const entry of list){
        const pick=element('button','activity-choice');
        pick.type='button';pick.disabled=busy;
        pick.dataset.choice=entry.key;pick.dataset.state=entry.state;
        pick.setAttribute('aria-pressed',String(selected===entry));
        pick.append(element('strong','',entry.title),element('span','',group==='travel'&&entry.state==='available'?'可前往':labels[entry.state]));
        pick.onclick=()=>{
          if(selected===entry)return;
          activeEntries.set(group,entry.key);status.textContent='';render(true);
          content.querySelector('[data-choice][aria-pressed=true]')?.focus({preventScroll:true});
        };
        choices.append(pick);
      }
      scene.append(choices);
    }
    const detail=card(selected,busy,true);
    if(group==='travel'&&state.claimed.includes('outerCourt'))detail.prepend(renderPatrol());
    layout.append(detail);
    content.append(layout);
  }
  function renderPatrol(){
    const bar=element('section','hosted-patrol'),heading=element('h3','','匣中洞天 · 神游巡山');
    const balance=element('p','hosted-patrol-balance');
    const enter=element('button','leisure-action','进入匣中洞天');
    enter.type='button';enter.onclick=()=>{if(!busy){close();openIdle();}};
    const tick=()=>{
      const offer=skillInventory.previewIdle(state);
      const biome=offer&&skillInventory.idleBiomes[offer.focus];
      balance.textContent=offer?[offer.vein,biome.name+' · '+biome.place,
        offer.ticks+'/'+skillInventory.config.idleLimit+' 份',offer.events.length+' 桩奇遇'].join(' · '):'首次通关 1-3 后开放。';
    };
    bar.append(heading,balance,enter);
    tick();patrolTimer=setInterval(tick,1000);
    return bar;
  }
  function towerLevel(entry){
    const row=element('li','tower-step');
    const pick=element('button','tower-pick');
    pick.type='button';pick.disabled=busy;pick.dataset.floor=entry.key;pick.dataset.state=entry.state;
    pick.setAttribute('aria-pressed',String(entry.key===towerFloor));
    pick.setAttribute('aria-label',entry.floor+'，'+labels[entry.state]);
    const marker=element('span','tower-door');
    marker.setAttribute('aria-hidden','true');
    const plaque=element('span','tower-plaque');
    plaque.append(element('strong','',entry.floor),element('span','tower-state',labels[entry.state]));
    if(entry.bossKind){
      pick.dataset.boss=entry.bossKind;
      const badge={elite:'首领',major:'大关',apex:'镇阁'}[entry.bossKind];
      plaque.append(element('span','tower-boss-badge',badge));
    }
    pick.append(marker,plaque);
    pick.onclick=()=>{
      if(towerFloor===entry.key)return;
      towerFloor=entry.key;status.textContent='';render(true);
      content.querySelector('[data-floor][aria-pressed=true]')?.focus({preventScroll:true});
    };
    row.append(pick);
    return row;
  }
  function towerFrontier(list){
    return list.find(entry=>entry.state==='pending'||entry.state==='available')??list.at(-1);
  }
  function renderTowerBoons(){
    const bar=element('div','tower-boons');
    function boon(title,description){
      const row=element('section','tower-boon'),copy=element('div');
      const text=element('p','',description);
      copy.append(element('h4','',title),text);row.append(copy);bar.append(row);
      return {row,text};
    }
    const info=trainingRules.previewTowerTribute(state);
    if(!info){
      boon('镇塔供奉','首通第 1 层后开启每 5 分钟挂机津贴（上限 24 小时）');
    }else{
      const {hourly}=info;
      const title='镇塔供奉（第 '+info.floor+' 层 · 每小时 +'+hourly.cultivation+' 修为 / +'+hourly.iron+' 玄铁'+
        (hourly.marrow?' / +'+hourly.marrow+' 云髓':'')+'）';
      const {row,text}=boon(title);
      const button=element('button','tower-boon-action','领取供奉');
      button.type='button';button.onclick=()=>runTowerAction('claimTowerTribute');row.append(button);
      const tick=()=>{
        const current=trainingRules.previewTowerTribute(state);
        text.textContent=current.reward?trainingRules.rewardText(current.reward):'凝聚中（'+current.nextSeconds+'s）';
        button.disabled=busy||!current.ticks;
      };
      tick();tributeTimer=setInterval(tick,1000);
    }
    const m=trainingRules.nextTowerMilestone(state);
    if(m.allClaimed){
      boon('登塔秘匣','三百层镇塔秘匣已尽数开启');
    }else{
      const gear=m.gearQuality?'、'+trainingRules.gearQuality[m.gearQuality]+'装备':'';
      const {row}=boon('第 '+m.floor+' 层镇塔秘匣（'+m.cleared+'/'+m.floor+'）',trainingRules.rewardText(m.reward)+gear);
      const button=element('button','tower-boon-action',m.ready?'开启秘匣':'差 '+(m.floor-m.cleared)+' 层');
      button.type='button';button.disabled=busy||!m.ready;button.onclick=()=>runTowerAction('claimTowerChest');row.append(button);
    }
    return bar;
  }
  async function runTowerAction(action){
    if(busy)return;
    busy=true;status.textContent='';render(true);
    const token=request;
    let receipt;
    try{
      const saved=await access(action);
      if(token!==request)return;
      state=saved;onState(saved);
      receipt=saved.workshopReceipt;
      status.textContent=receipt;
    }catch(error){
      if(token===request)status.textContent=error.message;
    }finally{
      if(token===request){
        busy=false;render(true);
        if(receipt)spawnUiFloat(content.querySelector('.tower-boons'),receipt);
      }
    }
  }
  function renderTower(list,offset){
    if(!list.length)return;
    const frontier=towerFrontier(list);
    towerChapter??=frontier.chapterId;
    const chapterMeta=trainingRules.towerChapters.find(chapter=>chapter.id===towerChapter);
    const visible=list.filter(entry=>entry.chapterId===towerChapter);
    const selected=visible.find(entry=>entry.key===towerFloor)??
      (frontier.chapterId===towerChapter?frontier:visible.at(-1));
    towerFloor=selected.key;
    const complete=list.filter(entry=>entry.state==='claimed'||entry.state==='pending').length;
    const progress=headline('登塔进度','已通 '+complete+' / '+list.length+' 层 · '+chapterMeta.name);
    progress.classList.add('tower-progress');

    const layout=element('div','tower-layout');layout.dataset.activityView='tower';
    const scene=element('div','tower-scene'),viewport=element('div','tower-viewport');
    viewport.tabIndex=0;
    viewport.setAttribute('role','region');
    viewport.setAttribute('aria-label','历练塔楼层，向上滚动查看');
    const stair=element('ol','tower-stair');stair.setAttribute('aria-label','选择历练塔层');
    viewport.append(stair);
    const chapters=element('div','tower-chapters');
    chapters.setAttribute('role','group');chapters.setAttribute('aria-label','选择历练塔重数');
    for(const chapter of trainingRules.towerChapters){
      const pick=element('button','',chapter.short);
      pick.type='button';pick.disabled=busy;
      pick.setAttribute('aria-label',chapter.name+' · 第 '+chapter.start+' 至 '+chapter.end+' 层');
      pick.setAttribute('aria-pressed',String(chapter.id===towerChapter));
      pick.classList.toggle('is-locked',list.find(entry=>entry.floorNumber===chapter.start)?.state==='locked');
      pick.onclick=()=>{
        if(chapter.id===towerChapter)return;
        towerChapter=chapter.id;towerFloor=null;status.textContent='';render();
        content.querySelector('.tower-chapters [aria-pressed=true]')?.focus({preventScroll:true});
      };
      chapters.append(pick);
    }
    const locate=element('button','tower-locate','定位当前');
    locate.type='button';locate.disabled=busy;
    locate.onclick=()=>{
      towerChapter=frontier.chapterId;towerFloor=frontier.key;status.textContent='';render();
      content.querySelector('[data-floor][aria-pressed=true]')?.focus({preventScroll:true});
    };
    chapters.append(locate);
    scene.append(viewport,progress,chapters);
    // Published bundles can still pass the unlock requirement as locked tower copy.
    const preview=selected.state==='locked'?
      {...selected,detail:trainingRules.activities[selected.key]?.detail??selected.detail}:selected;
    const detail=card(preview,busy);
    detail.prepend(renderTowerBoons());
    layout.append(scene,detail);
    content.append(layout);

    // All floors use the same artwork. Keep only the rows around the viewport mounted.
    const rows=new Map();
    let step,ground,usedHeight;
    const levelBottom=index=>index===0?0:ground+(index-1)*step;
    const levelAt=distance=>distance<ground?0:1+Math.floor((distance-ground)/step);
    const distanceFromBase=()=>viewport.scrollHeight-viewport.clientHeight-viewport.scrollTop;
    function paint(){
      if(!step)return;
      const distance=distanceFromBase();
      const first=Math.max(0,levelAt(distance)-1);
      const last=Math.min(visible.length-1,levelAt(distance+viewport.clientHeight)+1);
      for(const [index,row] of rows){
        if(index<first||index>last){row.remove();rows.delete(index);}
      }
      for(let index=first;index<=last;index++){
        if(rows.has(index))continue;
        const row=towerLevel(visible[index]);
        row.classList.toggle('tower-ground',index===0);
        row.value=visible[index].floorNumber;
        row.style.bottom=levelBottom(index)+'px';
        row.style.height=(index===0?ground:step)+'px';
        stair.insertBefore(row,rows.get(index-1)??null);
        rows.set(index,row);
      }
    }
    function fit(){
      const height=viewport.clientHeight;
      if(!height)return;
      const previousDistance=step?viewport.scrollHeight-usedHeight-viewport.scrollTop:offset;
      usedHeight=height;
      scene.style.setProperty('--tower-used-height',height+'px');
      step=Math.round(height*.25);
      ground=Math.round(height*.42);
      const top=Math.max(98,Math.round(height*.28));
      stair.style.height=Math.max(height,ground+(visible.length-1)*step+top)+'px';
      for(const row of rows.values())row.remove();
      rows.clear();
      const selectedIndex=visible.indexOf(selected);
      const selectedMiddle=levelBottom(selectedIndex)+(selectedIndex===0?ground*.4:step*.69);
      const distance=previousDistance??Math.max(0,selectedMiddle-height*.5);
      viewport.scrollTop=viewport.scrollHeight-height-distance;
      paint();
    }
    viewport.addEventListener('scroll',paint,{passive:true});
    fit();
    towerResize=new ResizeObserver(()=>{
      if(usedHeight!==viewport.clientHeight)fit();
    });
    towerResize.observe(viewport);
  }
  function render(restoreScroll=false){
    const lastScroll=content.scrollTop,entries=state?getEntries(state):[];
    const oldViewport=content.querySelector('.tower-viewport');
    const towerOffset=restoreScroll&&oldViewport?oldViewport.scrollHeight-oldViewport.clientHeight-oldViewport.scrollTop:null;
    towerResize?.disconnect();
    clearInterval(patrolTimer);clearInterval(tributeTimer);leisure.close();
    for(const tab of tabs){
      const key=tab.dataset.activityGroup,pending=entriesFor(entries,key).filter(entry=>entry.state==='pending').length;
      tab.classList.toggle('has-reward',pending>0||key==='tower'&&!!state&&trainingRules.nextTowerMilestone(state).ready);
      tab.setAttribute('aria-pressed',String(key===group));
      tab.setAttribute('aria-label',tab.textContent+(pending?'，'+pending+' 项待领赏':''));
      tab.disabled=busy||!state;
    }
    exit.disabled=busy;
    content.replaceChildren();
    if(!state)return;
    const list=entriesFor(entries,group);
    if(group==='leisure'){
      content.append(leisure.render(state,leisureGates(state),busy));
      content.scrollTop=restoreScroll?lastScroll:0;
      return;
    }
    if(group==='tower'){
      renderTower(list,towerOffset);
      content.scrollTop=restoreScroll?lastScroll:0;
      return;
    }
    renderActivity(list);
    content.scrollTop=restoreScroll?lastScroll:0;
  }
  async function playLeisure(pick){
    if(busy)return;
    busy=true;
    const token=request;
    let effect;
    let reward,excavation;
    if(pick.action!=='bistroTick')status.textContent='';
    try{
      const saved=await access('leisure',pick);
      if(token!==request)return;
      state=saved;
      if(pick.action!=='bistroTick'||state.leisureReceipt)status.textContent=pick.action==='cast'?'':state.leisureReceipt??'';
      onState(saved);
      excavation=state.excavation;
      if(pick.action==='harvest')reward=state.leisureReceipt;
      if(pick.action==='plant'||pick.action==='waterPlot')effect=pick.action;

    }catch(error){
      if(token!==request)return;
      status.textContent=error.message;
    }finally{
      if(token===request){
        const focused=pick.action==='bistroTick'&&content.contains(document.activeElement)?document.activeElement.dataset:null;
        busy=false;render(true);
        if(excavation){
          leisure.showExcavation(content,pick,excavation);
          content.querySelector('[data-leisure-action=digVein]')?.focus({preventScroll:true});
        }
        if(pick.action==='brew'&&Number.isInteger(pick.slot)){
          content.querySelector('[data-bistro-stove="'+pick.slot+'"]')?.focus({preventScroll:true});
        }else if(focused?.bistroStove!==undefined){
          content.querySelector('[data-bistro-stove="'+focused.bistroStove+'"]')?.focus({preventScroll:true});
        }else if(focused?.leisureCommand){
          content.querySelector('[data-leisure-command='+CSS.escape(focused.leisureCommand)+']')?.focus({preventScroll:true});
        }else if(focused?.leisureControl){
          content.querySelector('[data-leisure-control="'+focused.leisureControl+'"]')?.focus({preventScroll:true});
        }
        const scene=content.querySelector('.leisure-scene');
        const tile=Number.isInteger(pick.bed)?scene?.querySelector('.iso-plot[data-bed="'+pick.bed+'"]')?.parentElement:null;
        if(effect)tile?.classList.add(effect==='plant'?'iso-planted':'iso-watered');
        if(reward){
          spawnUiFloat(tile??scene,reward,pick.action);
        }
      }
    }
  }
  async function claim(id){
    if(busy)return;
    let advanceTower=false;
    busy=true;status.textContent='正在交差…';render(true);
    const token=request;
    try{
      const saved=await access('claimActivity',id);
      if(token!==request)return;
      state=saved;onState(state);
      advanceTower=towerFloor===id;
      if(advanceTower){towerFloor=null;towerChapter=null;}
      status.textContent='已领取 · '+trainingRules.rewardText(state.activityReceipt);
    }catch(error){
      if(token!==request)return;
      status.textContent=error.message;
    }finally{
      if(token===request){busy=false;render(!advanceTower);content.focus({preventScroll:true});}
    }
  }
  function close(){
    if(!page.open)return;
    request++;busy=false;towerResize?.disconnect();clearInterval(patrolTimer);clearInterval(tributeTimer);leisure.close();page.close();
  }
  exit.onclick=()=>{if(!busy)close();};
  page.addEventListener('cancel',event=>{event.preventDefault();if(!busy)close();});
  for(const tab of tabs)tab.onclick=()=>{
    if(busy||tab.dataset.activityGroup===group)return;
    group=tab.dataset.activityGroup;status.textContent='';render();
  };
  return {close,async open({resume=false,leisureKey}={}){
    if(page.open)return;
    if(!resume){group=leisureKey?'leisure':'travel';towerFloor=null;towerChapter=null;activeEntries.clear();leisure.select(leisureKey);}
    const token=++request;
    state=null;status.textContent='正在读取活动…';render();
    page.showModal();exit.focus({preventScroll:true});
    try{
      const saved=await access();
      if(token!==request)return;
      state=saved;
      if(resume&&group==='tower'&&towerFloor){
        const floors=entriesFor(getEntries(state),'tower'),selected=floors.find(entry=>entry.key===towerFloor);
        if(selected?.state==='claimed'){
          const frontier=towerFrontier(floors);
          towerChapter=frontier.chapterId;towerFloor=frontier.key;
        }
      }
      status.textContent='';render();
    }catch(error){if(token===request)status.textContent=error.message;}
  }};
}
