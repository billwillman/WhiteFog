function makeActivityPanel(access,getEntries,onVisibility,onExit,art,leisureGates){
  const page=document.getElementById('activities-page');
  const content=page.querySelector('.activity-body'),status=page.querySelector('output');
  const tabs=[...page.querySelectorAll('[data-activity-group]')],exit=page.querySelector('.activity-exit');
  let group='travel',state,busy=false,request=0,towerFloor,towerResize;
  const activeEntries=new Map();
  const leisure=makeLeisureView(playLeisure,art);
  leisure.onSelect(()=>{if(!busy){status.textContent='';render(true);}});
  const labels={available:'可挑战',pending:'待领赏',claimed:'已领赏',locked:'未开放'};
  const uses={cultivation:'在「修行」消耗，用于突破境界。',pages:'在「伙伴」消耗，用于指点同行伙伴。',
    sand:'在「装备」温养定风珠或照隙镜。',marrow:'在「装备」温养本命飞剑，筑基后也可刻铭纹。'};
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
  function entriesFor(entries,group){return entries.filter(entry=>entry.group===group);}
  function activityLoot(rewards,title){
    const inventory=element('div','tower-loot'),list=element('ul','tower-loot-list');
    const use=element('p','tower-loot-use');use.hidden=true;use.setAttribute('aria-live','polite');
    inventory.append(element('h4','',title),list,use);
    for(const reward of rewards){
      const slot=element('li'),item=element('button','tower-loot-item'),image=element('span','tower-loot-image');
      item.type='button';item.dataset.material=reward.key;item.setAttribute('aria-pressed','false');
      image.setAttribute('aria-hidden','true');
      item.append(image,element('span','tower-loot-name',reward.name),element('b','tower-loot-count','×'+reward.amount));
      item.onclick=()=>{
        const open=item.getAttribute('aria-pressed')==='false';
        for(const button of list.querySelectorAll('button'))button.setAttribute('aria-pressed',String(open&&button===item));
        use.textContent=uses[reward.key]??'';use.hidden=!open||!use.textContent;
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
    if(!entry.floor&&entry.state!=='available')top.append(element('span','activity-stamp',labels[entry.state]));
    const copy=element('div','activity-copy');
    if(!titleInScene)copy.append(top);
    copy.append(element('p','',entry.detail));
    if(entry.reward?.length){
      const title=entry.floor?'首通奖励':entry.group==='duties'?'差事奖励':'挑战奖励';
      copy.append(activityLoot(entry.reward,title));
    }
    if(entry.run||entry.action){
      const action=element('button','activity-action',entry.label);
      action.type='button';action.disabled=busy;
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
    artwork.src=group==='realm'?'activity-art/thunder-passage.webp':group==='duties'?art.court:art.region;
    scene.append(artwork);
    if(group==='duties'){
      const complete=list.filter(entry=>entry.state==='claimed').length;
      scene.append(headline('今日差事',complete+' / '+list.length+' 已领赏'));
    }else if(group==='realm'){
      scene.append(headline(selected.title,labels[selected.state]));
    }
    layout.append(scene);
    if(list.length>1||group==='duties'){
      const choices=element('div','activity-choices');
      choices.setAttribute('role','group');
      choices.setAttribute('aria-label',group==='travel'?'选择游历地点':'选择活动');
      for(const entry of list){
        const pick=element('button','activity-choice');
        pick.type='button';pick.disabled=busy;
        pick.dataset.choice=entry.key;pick.dataset.state=entry.state;
        pick.setAttribute('aria-pressed',String(selected===entry));
        pick.append(element('strong','',entry.title),element('span','',group==='travel'&&entry.state==='available'?'可前往':labels[entry.state]));
        if(group==='duties'&&entry.reward?.length){
          const loot=element('span','duty-rewards');
          for(const reward of entry.reward){
            const icon=element('i','duty-loot');icon.dataset.material=reward.key;
            icon.append(element('i','tower-loot-image'),element('b','','×'+reward.amount));
            icon.setAttribute('aria-label',reward.name+' '+reward.amount);
            loot.append(icon);
          }
          pick.append(loot);
        }
        pick.onclick=()=>{
          if(selected===entry)return;
          activeEntries.set(group,entry.key);status.textContent='';render(true);
          content.querySelector('[data-choice][aria-pressed=true]')?.focus({preventScroll:true});
        };
        choices.append(pick);
      }
      (group==='duties'?layout:scene).append(choices);
    }
    layout.append(card(selected,busy,group==='realm'));
    content.append(layout);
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
    pick.append(marker,plaque);
    pick.onclick=()=>{
      if(towerFloor===entry.key)return;
      towerFloor=entry.key;status.textContent='';render(true);
      content.querySelector('[data-floor][aria-pressed=true]')?.focus({preventScroll:true});
    };
    row.append(pick);
    return row;
  }
  function renderTower(list,offset){
    if(!list.length)return;
    const previewAbove=2;
    const frontier=Math.max(0,list.findLastIndex(entry=>entry.state!=='locked'));
    const visible=list.slice(0,frontier+1+previewAbove);
    const selected=visible.find(entry=>entry.key===towerFloor)??visible.find(entry=>entry.state==='pending')??
      visible.find(entry=>entry.state==='available')??visible.find(entry=>entry.state==='locked')??visible.at(-1);
    towerFloor=selected.key;
    const complete=list.filter(entry=>entry.state==='claimed').length;
    const progress=headline('登塔进度',complete+' / '+list.length+' 层已领赏');
    progress.classList.add('tower-progress');

    const layout=element('div','tower-layout');layout.dataset.activityView='tower';
    const scene=element('div','tower-scene'),viewport=element('div','tower-viewport');
    viewport.tabIndex=0;
    viewport.setAttribute('role','region');
    viewport.setAttribute('aria-label','历练塔楼层，向上滚动查看');
    const stair=element('ol','tower-stair');stair.setAttribute('aria-label','选择历练塔层');
    viewport.append(stair);
    const hasMore=visible.length<list.length;
    const limit=element('div','tower-limit',hasMore?'通关后可查看更多楼层':'');
    limit.hidden=true;
    scene.append(viewport,progress,limit);
    layout.append(scene,card(selected,busy));
    content.append(layout);

    // All floors use the same artwork. Keep only the rows around the viewport mounted.
    const rows=new Map();
    let step,ground;
    const levelBottom=index=>index===0?0:ground+(index-1)*step;
    const levelAt=distance=>distance<ground?0:1+Math.floor((distance-ground)/step);
    const distanceFromBase=()=>viewport.scrollHeight-viewport.clientHeight-viewport.scrollTop;
    function paint(){
      if(!step)return;
      const distance=distanceFromBase();
      const first=Math.max(0,levelAt(distance)-1);
      const last=Math.min(visible.length-1,levelAt(distance+viewport.clientHeight)+1);
      limit.hidden=!hasMore||viewport.scrollTop>4;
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
      if(!viewport.clientHeight)return;
      const previousDistance=step?distanceFromBase():offset;
      step=Math.round(viewport.clientHeight*.25);
      ground=Math.round(viewport.clientHeight*.42);
      const top=Math.round(viewport.clientHeight*.13);
      stair.style.height=Math.max(viewport.clientHeight,ground+(visible.length-1)*step+top)+'px';
      for(const row of rows.values())row.remove();
      rows.clear();
      const selectedIndex=visible.indexOf(selected);
      const selectedMiddle=levelBottom(selectedIndex)+(selectedIndex===0?ground*.4:step*.69);
      const distance=previousDistance??Math.max(0,selectedMiddle-viewport.clientHeight*.5);
      viewport.scrollTop=viewport.scrollHeight-viewport.clientHeight-distance;
      paint();
    }
    viewport.addEventListener('scroll',paint,{passive:true});
    fit();
    towerResize=new ResizeObserver(()=>{
      if(step!==Math.round(viewport.clientHeight*.25)||ground!==Math.round(viewport.clientHeight*.42))fit();
    });
    towerResize.observe(viewport);
  }
  function render(restoreScroll=false){
    const lastScroll=content.scrollTop,entries=state?getEntries(state):[];
    const oldViewport=content.querySelector('.tower-viewport');
    const towerOffset=restoreScroll&&oldViewport?oldViewport.scrollHeight-oldViewport.clientHeight-oldViewport.scrollTop:null;
    towerResize?.disconnect();
    leisure.close();
    for(const tab of tabs){
      const key=tab.dataset.activityGroup,pending=entriesFor(entries,key).filter(entry=>entry.state==='pending').length;
      tab.classList.toggle('has-reward',pending>0);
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
    status.textContent='';
    try{
      const saved=await access('leisure',pick);
      if(token!==request)return;
      state=saved;status.textContent=pick.action==='cast'?'':state.leisureReceipt??'';
    }catch(error){
      if(token!==request)return;
      status.textContent=error.message;
    }finally{
      if(token===request){busy=false;render(true);}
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
      state=saved;
      advanceTower=towerFloor===id;
      if(advanceTower)towerFloor=null;
      status.textContent='已领取 · '+trainingRules.rewardText(state.activityReceipt);
    }catch(error){
      if(token!==request)return;
      status.textContent=error.message;
    }finally{
      if(token===request){busy=false;render(!advanceTower);content.focus({preventScroll:true});}
    }
  }
  function close(){
    if(page.hidden)return;
    request++;busy=false;towerResize?.disconnect();leisure.close();page.hidden=true;onVisibility(false);
  }
  function exitPage(){
    if(busy)return;
    close();onExit();
  }
  exit.onclick=exitPage;
  page.addEventListener('keydown',event=>{
    if(event.key==='Escape'){event.preventDefault();exitPage();}
  });
  for(const tab of tabs)tab.onclick=()=>{
    if(busy||tab.dataset.activityGroup===group)return;
    group=tab.dataset.activityGroup;status.textContent='';render();
  };
  return {close,async open({resume=false,leisureKey}={}){
    if(!page.hidden)return;
    if(!resume){group=leisureKey?'leisure':'travel';towerFloor=null;activeEntries.clear();leisure.select(leisureKey);}
    const token=++request;
    state=null;status.textContent='正在读取活动…';render();
    page.hidden=false;onVisibility(true);exit.focus({preventScroll:true});
    try{
      const saved=await access();
      if(token!==request)return;
      state=saved;status.textContent='';render();
    }catch(error){if(token===request)status.textContent=error.message;}
  }};
}
