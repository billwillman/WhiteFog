function makeLoadoutPanel(access,onPreview){
  const panel=document.getElementById('loadout-panel');
  const slots=panel.querySelector('.loadout-slots'),choices=panel.querySelector('.loadout-choices');
  const details=panel.querySelector('.loadout-details'),status=panel.querySelector('output');
  const equipPage=panel.querySelector('.loadout-equip'),composePage=panel.querySelector('.loadout-compose');
  const tabs=[...panel.querySelectorAll('[data-loadout-tab]')];
  let tab='equip',ingredients=[0,0];
  const links=document.createElement('div');links.className='loadout-links';
  slots.after(links);
  const filters=document.createElement('div');filters.className='loadout-filters';choices.before(filters);
  let schoolFilter='';
  const name=id=>trainingRules.arts[id]||skillRules.books.get(id)?.name;
  let bag,arts,selected,selectedOrb,busy=false,request=0,slotSelection=false;

  function isNativeSkill(id){
    const book=bag.books[id];
    const skill=book&&skillRules.resolve(id,book.advance,book.level)?.skill;
    return Boolean(skill&&window.localBattleSkillIds.includes(skill));
  }
  function skillId(id){
    const book=bag.books[id];
    const skill=book&&skillRules.resolve(id,book.advance,book.level)?.skill;
    if(!skill)return null;
    if(window.localBattleSkillIds.includes(skill))return skill;
    return typeof resolvePlayableSkill==='function'?resolvePlayableSkill(id,skill,skillRules,window.localBattleSkillIds).id:null;
  }
  function button(text,run){
    const el=document.createElement('button');
    el.type='button';el.textContent=text;el.disabled=busy;el.onclick=run;
    return el;
  }
  function card(id,run,slot,inventory=false,countOverride=null){
    const label=name(id)||'空位',el=button('',()=>{
      if(inventory)return;
      if(selectedOrb){if(id)useOrb(selectedOrb,{id,element:el});return;}
      run();
    });
    el.className='skill-tile';
    if(id)el.dataset.loadoutBook=id;
    if(slot!==undefined)el.dataset.loadoutSlot=slot;
    const book=skillRules.books.get(id);
    const shownCount=Number.isInteger(countOverride)?countOverride:inventory&&id?(book?(bag.books[id]?.count??0):1):null;
    if(book)el.dataset.quality=book.quality;
    const ui=window.qingyunBattleUi??{};
    const qualityKey=book?.quality?String(book.quality).padStart(2,'0'):'';
    const frame=ui['quality_skill_new_'+qualityKey]??(!id?ui.worldcombat_skill_state_bg01:null);
    if(frame)el.style.setProperty('--skill-frame','url("'+frame+'")');
    const caption=document.createElement('span');caption.className='skill-caption';caption.textContent=label;el.append(caption);
    if(inventory&&book&&!isNativeSkill(id)){
      const badge=document.createElement('small');badge.className='material-book';badge.textContent='通式';el.append(badge);
    }
    el.setAttribute('aria-pressed',String(id!==0&&id===selected));
    const grade=showMartialBookGrade(el,skillRules.books.get(id),bag.books[id]?.rank);
    const school=showMartialSchool(el,id);
    const description=[label,school,grade,shownCount!==null?'×'+shownCount:''].filter(Boolean).join(' · ');
    el.title=description;
    el.setAttribute('aria-label',slot===undefined?description:'上阵位 '+(slot+1)+'，'+description);
    const url=skillRules.bookIcon(id);
    if(url){
      const image=new Image();
      image.src=url;image.alt='';image.draggable=false;el.prepend(image);
    }else if(id)el.prepend(sheetMaterial('books'));
    if(shownCount!==null&&shownCount>=0){
      const count=document.createElement('small');count.className='skill-count';count.setAttribute('aria-hidden','true');
      if(shownCount===0)count.dataset.empty='true';
      count.textContent='×'+shownCount;el.append(count);
    }
    return el;
  }
  async function equip(id,slot){
    if(busy)return;
    busy=true;render();
    try{
      bag=await skillInventory.arrange(id,slot,arts,{id:bag.slots[slot],slot});
      if(!id){selected=0;slotSelection=false;}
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
    let revealed;
    try{
      const result=await apply();bag=result.state;status.textContent=result.text;revealed=result.revealed;
    }catch(error){
      status.textContent=error.message;
      bag=await skillInventory.read().catch(()=>bag);
    }finally{
      busy=false;render();
      const stage=composePage.querySelector('.compose-stage');
      if(revealed&&stage){
        stage.classList.add('compose-revealing');
        const reveal=card(revealed);reveal.disabled=true;reveal.classList.add('compose-result');
        stage.append(reveal);
        spawnUiFloat(stage,'新武学凝成 · '+name(revealed),'compose');
        setTimeout(()=>{reveal.remove();stage.classList.remove('compose-revealing');},1700);
      }
      choices.querySelector('[aria-pressed=true]')?.focus();
    }
  }
  function cellAt(target){
    const orb=target?.closest('[data-orb-quality]');
    if(orb&&choices.contains(orb))return {orbQuality:+orb.dataset.orbQuality,element:orb};
    const book=target?.closest('[data-loadout-book], [data-loadout-slot]');
    if(book&&(slots.contains(book)||choices.contains(book))){
      const value=book.dataset.loadoutBook;
      return {id:Number(value)||value,slot:book.hasAttribute('data-loadout-slot')?+book.dataset.loadoutSlot:undefined,element:book};
    }
    return null;
  }
  function useOrb(from,to){
    if(from.orbQuality&&from.element!==to.element)
      return grow(to.id,()=>useMartialOrb(from.orbQuality,to));
  }
  const canEquip=id=>arts.includes(id)||!!skillId(id);
  const drag=bindMartialPointer([choices],{
    ready:()=>panel.open&&tab==='equip'&&!!bag&&!busy,cellAt,
    drop(from,to){
      if(from.orbQuality)return useOrb(from,to);
      if(to.slot!==undefined&&canEquip(from.id))return equip(from.id,to.slot);
    },
    tap(cell){
      if(!cell.orbQuality){
        if(selectedOrb)useOrb(selectedOrb,cell);
        else select(cell.id);
        return;
      }
      if(selectedOrb&&selectedOrb.element!==cell.element){useOrb(selectedOrb,cell);return;}
      selectedOrb=selectedOrb?null:cell;
      cell.element.classList.toggle('picked',!!selectedOrb);
      cell.element.setAttribute('aria-pressed',String(!!selectedOrb));
      status.textContent=selectedOrb?'再点同品阶功法升重，或点另一颗同品阶经验珠合成。':'';
    },
    ghost:cell=>cell.orbQuality?martialOrbGhost(cell.element):cell.element.cloneNode(true),root:panel
  });
  panel.addEventListener('close',drag.cancel);
  function select(id){
    slotSelection=id!==selected||!slotSelection;
    selected=id;
    status.textContent='';render();
    choices.querySelector('[aria-pressed=true]')?.focus();
  }
  function renderCompose(){
    composePage.replaceChildren();
    const candidateIds=[...new Set([...Object.keys(bag.books).map(Number),...skillInventory.unlockedBooks])];
    const materials=candidateIds.filter(id=>id!==9999&&skillRules.books.has(id)&&skillInventory.spare(bag,id)>0&&
      skillInventory.orbQualities.includes(skillRules.books.get(id).quality+1));
    for(let i=0;i<2;i++)if(!materials.includes(ingredients[i]))ingredients[i]=0;
    const open=ingredients.indexOf(0),fixedSlot=open===0?ingredients[1]:ingredients[0];
    let recipe;
    if(open===-1){try{recipe=skillInventory.check(bag,ingredients);}catch(_){ingredients[1]=0;return renderCompose();}}
    const stage=document.createElement('div');stage.className='compose-stage';
    const disc=new Image();disc.className='compose-disc';disc.src='ui-art/compose-array.png';disc.alt='';
    const array=document.createElement('div');array.className='compose-array';
    const eyes=ingredients.map((id,i)=>{
      const eye=card(id,()=>{ingredients[i]=0;renderCompose();});
      const label=document.createElement('small');label.className='compose-eye';label.textContent=i?'右阵眼':'左阵眼';eye.prepend(label);
      if(!id)eye.disabled=true;
      return eye;
    });
    const forge=button('凝印合书',()=>grow(null,async()=>{
      const result=await skillInventory.craft(ingredients);
      ingredients=[0,0];
      return {state:result.state,revealed:result.book,text:result.book?'获得【'+name(result.book)+'】':'合书未进阶，返还 1 颗'+skillInventory.qualityName(result.quality)+'经验珠。'};
    }));
    forge.disabled=busy||!recipe;forge.className='compose-seal';array.append(...eyes);
    const hint=document.createElement('p');hint.className='compose-recipe';
    hint.textContent=recipe?.fixed?'固定配方：必得【'+name(recipe.fixed)+'】':recipe?
      '同品推演：'+recipe.chance+'% 进阶高一品武学，失败返 1 颗同品经验珠':'点选两本同品阶藏书入阵。';
    const grid=document.createElement('div');grid.className='backpack-grid';
    for(const id of materials){
      const used=(ingredients[0]===id?1:0)+(ingredients[1]===id?1:0);
      const remaining=Math.max(0,skillInventory.spare(bag,id)-used);
      const book=card(id,()=>{ingredients[open]=id;renderCompose();},undefined,false,remaining);
      let compatible=!fixedSlot;
      if(fixedSlot){try{skillInventory.check(bag,[fixedSlot,id]);compatible=true;}catch(_){}}
      book.disabled=busy||open===-1||remaining<=0||!compatible;
      book.classList.toggle('compose-compatible',!book.disabled);
      grid.append(book);
    }
    if(!materials.length)hint.textContent='目前没有可用于合书的富余藏书。';
    stage.append(disc,array,hint,forge);
    composePage.append(stage,grid);
  }
  function render(){
    equipPage.hidden=tab!=='equip';composePage.hidden=tab!=='compose';
    for(const button of tabs){button.disabled=busy;button.setAttribute('aria-pressed',String(button.dataset.loadoutTab===tab));}
    if(bag&&tab==='compose'){renderCompose();return;}
    composePage.replaceChildren();
    slots.replaceChildren();choices.replaceChildren();details.replaceChildren();
    filters.replaceChildren();links.replaceChildren();
    if(!bag)return;
    const available=[...Object.keys(bag.books).map(Number).filter(id=>bag.books[id].count),...arts];
    const visible=available.filter(id=>!schoolFilter||skillRules.schoolName(id)===schoolFilter);
    selected ||= schoolFilter?(bag.slots.find(id=>visible.includes(id))||visible[0]||0):(bag.slots.find(Boolean)||available[0]||0);
    bag.slots.forEach((id,slot)=>slots.append(card(id,()=>{
      if(slotSelection&&selected!==id&&canEquip(selected))equip(selected,slot);
      else if(id)select(id);
    },slot)));
    const progress=skillRules.schoolProgress(bag.slots);
    for(const entry of progress){
      const row=document.createElement('p');
      row.textContent=martialSchoolStatus(entry,true);row.dataset.active=String(!!entry.tier);links.append(row);
    }
    for(const name of ['','剑修','体修','符修']){
      const tab=button(name||'全部',()=>{schoolFilter=name;selected=0;selectedOrb=null;slotSelection=false;render();});
      tab.dataset.schoolFilter=name;
      tab.setAttribute('aria-pressed',String(name===schoolFilter));filters.append(tab);
    }
    for(const id of visible)
      choices.append(card(id,null,undefined,true));
    for(const orb of makeMartialOrbCards(bag)){orb.disabled=busy;orb.querySelector('.martial-orb-mark').replaceWith(sheetMaterial('orb'));choices.append(orb);}
    if(!selected)return;
    const id=selected,skill=skillId(id),slot=bag.slots.indexOf(id);
    const book=skillRules.books.get(id),info=skillInventory.rankInfo(bag,id);
    const heading=document.createElement('h3'),text=document.createElement('p');
    heading.textContent=name(id);
    if(book){
      const resolvedSkill=skill??skillRules.resolve(id,bag.books[id]?.advance??1,bag.books[id]?.level??0)?.skill;
      const cooldown=skillRules.combat.get(resolvedSkill)?.cooldown;
      text.textContent=[
        skillInventory.qualityName(book.quality),
        info?.rank?info.rank+' 重':'未升重',
        cooldown===undefined?'':('冷却 '+cooldown/1000+' 秒'),
        skill?'':'战场招式待实装'
      ].filter(Boolean).join(' · ');
    }else text.textContent=trainingRules.paths[id]?.detail||'剧情传授';
    const bond=document.createElement('p');
    bond.textContent=martialSchoolDetail(id,bag.slots);
    details.append(heading,text,bond);
    if(book&&!skill){
      const note=document.createElement('p');
      note.textContent='当前战场尚未收录该招式表现，可正常藏书、升重与合书推演。';
      details.append(note);
    }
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
    if(canEquip(id)&&slot===-1){
      const free=bag.slots.indexOf(0);
      if(free!==-1)actions.append(button('上阵',()=>equip(id,free)));
    }
    if(slot!==-1)actions.append(button('卸下',()=>equip(0,slot)));
    if(skill)actions.append(button('试放基础招式',()=>{panel.close();onPreview(skill);}));
    details.append(actions);
  }
  panel.querySelector('.journey-close').onclick=()=>{if(!busy)panel.close();};
  panel.addEventListener('cancel',event=>{if(busy)event.preventDefault();});
  for(const button of tabs)button.onclick=()=>{
    if(busy)return;
    drag.cancel();selectedOrb=null;tab=button.dataset.loadoutTab;status.textContent='';render();
  };
  return {async open(section='equip'){
    if(panel.open)return;
    const token=++request;
    tab=section;ingredients=[0,0];bag=null;selected=0;selectedOrb=null;slotSelection=false;schoolFilter='';status.textContent='正在读取…';render();panel.showModal();
    try{
      const training=trainingRules.snapshot(await access());
      const saved=await skillInventory.readForBattle(training.learnedArts,training.previousArt);
      if(token!==request||!panel.open)return;
      bag=saved;arts=training.learnedArts;status.textContent='';render();
    }catch(error){if(token===request&&panel.open)status.textContent=error.message;}
  }};
}
