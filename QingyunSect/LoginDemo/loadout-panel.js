function makeLoadoutPanel(access,onPreview){
  const panel=document.getElementById('loadout-panel');
  const slots=panel.querySelector('.loadout-slots'),choices=panel.querySelector('.loadout-choices');
  const details=panel.querySelector('.loadout-details'),status=panel.querySelector('output');
  const orbs=document.createElement('div');orbs.className='backpack-grid';
  orbs.setAttribute('aria-label','可用武学经验珠');details.before(orbs);
  const links=document.createElement('div');links.className='loadout-links';
  slots.after(links);
  const filters=document.createElement('div');filters.className='loadout-filters';choices.before(filters);
  let schoolFilter='';
  const name=id=>trainingRules.arts[id]||skillRules.books.get(id)?.name;
  let bag,arts,selected,selectedOrb,busy=false,request=0;

  function skillId(id){
    const book=bag.books[id];
    const skill=book&&skillRules.resolve(id,book.advance,book.level)?.skill;
    return window.localBattleSkillIds.includes(skill)?skill:null;
  }
  function button(text,run){
    const el=document.createElement('button');
    el.type='button';el.textContent=text;el.disabled=busy;el.onclick=run;
    return el;
  }
  function card(id,run,slot){
    const label=name(id)||'空位',el=button(label,()=>{
      if(selectedOrb){if(id)useOrb(selectedOrb,{id,element:el});return;}
      run();
    });
    if(id)el.dataset.loadoutBook=id;
    el.setAttribute('aria-pressed',String(id!==0&&id===selected));
    const grade=showMartialBookGrade(el,skillRules.books.get(id),bag.books[id]?.rank);
    const school=showMartialSchool(el,id);
    const description=[label,school,grade].filter(Boolean).join(' · ');
    el.setAttribute('aria-label',slot===undefined?description:'上阵位 '+(slot+1)+'，'+description);
    const url=skillRules.bookIcon(id);
    if(url){
      const image=new Image();
      image.src=url;image.alt='';el.prepend(image);
    }
    return el;
  }
  async function equip(id,slot){
    if(busy)return;
    busy=true;render();
    try{
      bag=await skillInventory.arrange(id,slot,arts,{id:bag.slots[slot],slot});
      if(!id)selected=0;
      status.textContent=id?name(id)+'已设到第 '+(slot+1)+' 格。':'已卸下第 '+(slot+1)+' 格功法。';
    }catch(error){
      status.textContent=error.message;
      bag=await skillInventory.read().catch(()=>bag);
    }finally{busy=false;render();slots.children[slot]?.focus();}
  }
  async function grow(id,apply){
    if(busy)return;
    busy=true;selectedOrb=null;
    if(Number.isInteger(id))selected=id;
    render();
    try{
      const result=await apply();bag=result.state;status.textContent=result.text;
    }catch(error){
      status.textContent=error.message;
      bag=await skillInventory.read().catch(()=>bag);
    }finally{
      busy=false;render();
      choices.querySelector('[aria-pressed=true]')?.focus();
    }
  }
  function cellAt(target){
    const orb=target?.closest('[data-orb-quality]');
    if(orb&&orbs.contains(orb))return {orbQuality:+orb.dataset.orbQuality,element:orb};
    const book=target?.closest('[data-loadout-book]');
    if(book&&(slots.contains(book)||choices.contains(book))){
      const value=book.dataset.loadoutBook;
      return {id:Number(value)||value,element:book};
    }
    return null;
  }
  function useOrb(from,to){
    if(from.orbQuality&&from.element!==to.element)
      return grow(to.id,()=>useMartialOrb(from.orbQuality,to));
  }
  const drag=bindMartialPointer([orbs],{
    ready:()=>panel.open&&!!bag&&!busy,cellAt,drop:useOrb,
    tap(cell){
      if(!cell.orbQuality)return;
      if(selectedOrb&&selectedOrb.element!==cell.element){useOrb(selectedOrb,cell);return;}
      selectedOrb=selectedOrb?null:cell;
      cell.element.classList.toggle('picked',!!selectedOrb);
      cell.element.setAttribute('aria-pressed',String(!!selectedOrb));
      status.textContent=selectedOrb?'再点同品阶功法升重，或点另一颗同品阶经验珠合成。':'';
    },
    ghost:cell=>martialOrbGhost(cell.element),root:panel
  });
  panel.addEventListener('close',drag.cancel);
  function select(id){
    selected=id===selected?0:id;
    status.textContent='';render();
    choices.querySelector('[aria-pressed=true]')?.focus();
  }
  function render(){
    slots.replaceChildren();choices.replaceChildren();orbs.replaceChildren();details.replaceChildren();
    filters.replaceChildren();links.replaceChildren();
    if(!bag)return;
    bag.slots.forEach((id,slot)=>slots.append(card(id,()=>{
      if(selected&&selected!==id)equip(selected,slot);
      else if(id)select(id);
    },slot)));
    const available=[...Object.keys(bag.books).map(Number).filter(id=>bag.books[id].count&&skillId(id)),...arts];
    const progress=skillRules.schoolProgress(bag.slots);
    for(const entry of progress.filter(entry=>entry.count>0)){
      const row=document.createElement('p');
      row.textContent=martialSchoolStatus(entry);row.dataset.active=String(!!entry.tier);links.append(row);
    }
    const names=[...new Set(available.map(skillRules.schoolName))];
    if(names.length>1){
      for(const name of ['',...names]){
        const tab=button(name||'全部',()=>{schoolFilter=name;selected=0;selectedOrb=null;render();});
        tab.dataset.schoolFilter=name;
        tab.setAttribute('aria-pressed',String(name===schoolFilter));filters.append(tab);
      }
    }
    for(const id of available.filter(id=>!schoolFilter||skillRules.schoolName(id)===schoolFilter))
      choices.append(card(id,()=>select(id)));
    for(const orb of makeMartialOrbCards(bag)){orb.disabled=busy;orbs.append(orb);}
    if(!selected)return;
    const id=selected,skill=skillId(id),slot=bag.slots.indexOf(id);
    const book=skillRules.books.get(id),info=skillInventory.rankInfo(bag,id);
    const heading=document.createElement('h3'),text=document.createElement('p');
    heading.textContent=name(id);
    if(book){
      const cooldown=skillRules.combat.get(skill)?.cooldown;
      text.textContent=[
        skillInventory.qualityName(book.quality),
        info?.rank?info.rank+' 重':'未升重',
        cooldown===undefined?'':('冷却 '+cooldown/1000+' 秒')
      ].filter(Boolean).join(' · ');
    }else text.textContent=trainingRules.paths[id]?.detail||'剧情传授';
    const bond=document.createElement('p');
    bond.textContent=martialSchoolDetail(id,bag.slots);
    details.append(heading,text,bond);
    const actions=document.createElement('div');
    if(info?.cost){
      const count=skillInventory.orbCount(bag,info.quality),quality=skillInventory.qualityName(info.quality);
      const hint=document.createElement('p');
      hint.textContent='升重需 '+info.cost+' 颗'+quality+'经验珠，持有 '+count+' 颗。可直接使用，也可拖到该书。';
      details.insertBefore(hint,text.nextSibling);
      const upgrade=button('用 '+info.cost+' 颗'+quality+'经验珠升重',()=>grow(id,()=>useMartialOrb(info.quality,{id})));
      upgrade.disabled=busy||count<info.cost;
      actions.append(upgrade);
    }else if(info){
      const cap=document.createElement('p');cap.textContent='已满重';details.append(cap);
    }
    if(slot!==-1)actions.append(button('卸下',()=>equip(0,slot)));
    if(skill)actions.append(button('试放基础招式',()=>{panel.close();onPreview(skill);}));
    details.append(actions);
  }
  panel.querySelector('.journey-close').onclick=()=>{if(!busy)panel.close();};
  panel.addEventListener('cancel',event=>{if(busy)event.preventDefault();});
  return {async open(){
    if(panel.open)return;
    const token=++request;
    bag=null;selected=0;selectedOrb=null;schoolFilter='';status.textContent='正在读取…';render();panel.showModal();
    try{
      const training=trainingRules.snapshot(await access());
      const saved=await skillInventory.readForBattle(training.learnedArts,training.previousArt);
      if(token!==request||!panel.open)return;
      bag=saved;arts=training.learnedArts;status.textContent='';render();
    }catch(error){if(token===request&&panel.open)status.textContent=error.message;}
  }};
}
