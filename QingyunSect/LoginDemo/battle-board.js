// The lower row holds spare copies. The upper row belongs to the ongoing battle.
function makeBattleBoard(bar,onChange){
  const shelf=document.getElementById('battle-books'),list=shelf.querySelector('.martial-books'),notice=shelf.querySelector('output');
  const toggle=document.getElementById('battle-bag-toggle'),closeButton=shelf.querySelector('.battle-books-close');
  function setExpanded(expanded){
    if(!expanded)drag.cancel();
    shelf.hidden=!expanded;toggle.hidden=expanded||!bag;
    toggle.setAttribute('aria-expanded',String(expanded));
  }
  toggle.onclick=()=>{setExpanded(true);closeButton.focus({preventScroll:true});};
  closeButton.onclick=()=>{setExpanded(false);toggle.focus({preventScroll:true});};
  const actions=shelf.querySelector('.martial-actions'),idle=shelf.querySelector('.martial-idle');
  const links=document.createElement('p');links.className='martial-links';list.before(links);
  const quality=skillInventory.qualityName;
  const name=id=>trainingRules.arts[id]||skillRules.books.get(id)?.name||'';
  let bag,arts=[],selected=null,busy=false,session=0,timer,pendingDrop=null;
  function readCell(target){
    const orb=target?.closest('[data-orb-quality]');
    if(orb&&list.contains(orb))return {orbQuality:+orb.dataset.orbQuality,element:orb};
    const slot=target?.closest('#battle-bar li');
    if(slot && bar.contains(slot)){
      const index=Array.from(bar.children).indexOf(slot);
      return {slot:index,id:bag.slots[index]||0,element:slot};
    }
    const book=target?.closest('[data-shelf-book]');
    if(book && shelf.contains(book))return {id:JSON.parse(book.dataset.shelfBook),element:book};
    return target?.closest('.martial-books')?{}:null;
  }
  const hint='书卷拖到上排上阵。经验珠拖到同品阶珠子上合成，或拖到同品阶书卷上升重。';
  function button(text,run,disabled=false){
    const el=document.createElement('button');
    el.type='button';el.textContent=text;el.disabled=disabled;
    el.addEventListener('click',run);
    return el;
  }
  function select(cell){
    selected=cell;
    for(const el of [...bar.children,...list.children])
      el.classList.toggle('picked',cell?.element===el);
    actions.replaceChildren();
    if(cell?.orbQuality){
      notice.textContent=quality(cell.orbQuality)+'经验珠 · 点另一颗同品阶珠子合成，或点同品阶书卷升重。';
      actions.append(button('取消选择',()=>select(null)));return;
    }
    const info=cell&&skillInventory.rankInfo(bag,cell.id);
    if(!info){notice.textContent=cell?name(cell.id)+' · '+martialSchoolDetail(cell.id,bag.slots):hint;return;}
    const percent=Math.round(info.power*100);
    const entry=bag.books[cell.id];
    const playable=window.localBattleSkillIds.includes(skillRules.resolve(cell.id,entry?.advance??1,entry?.level??0)?.skill);
    const spare=cell.slot===undefined&&skillInventory.spare(bag,cell.id)>0&&
      skillInventory.orbQualities.includes(info.quality+1);
    const craftHint=spare?'。再点同品阶书合成，固定配方必成，其余 '+skillInventory.config.composeChance+'%。':'';
    const deployHint=playable?'':' · 通用招式代放（按品阶增伤）';
    notice.textContent=name(cell.id)+' · '+quality(info.quality)+' · '+(info.rank?info.rank+' 重 · 伤害 +'+percent+'%':'未升重')+deployHint+'。'+martialSchoolDetail(cell.id,bag.slots)+craftHint;
    if(info.cost)actions.append(button('用 '+info.cost+' 颗'+quality(info.quality)+'经验珠升重',
      ()=>update(async()=>({state:await skillInventory.feed(cell.id),text:name(cell.id)+'升至 '+(info.rank+1)+' 重，下次出招生效。',loadout:true})),
      skillInventory.orbCount(bag,info.quality)<info.cost));
    else actions.textContent='已满重';
    if(cell.slot!==undefined)
      actions.append(button('移回藏书',()=>move(cell,{})));
    else actions.append(button('取消选择',()=>select(null)));
  }
  function draw(){
    const items=Object.keys(bag.books).map(Number).flatMap(id=>{
      const count=bag.books[id].count-(bag.slots.includes(id)?1:0);
      return count>1?[[id,1],[id,count-1]]:[[id,count]];
    })
      .concat(arts.filter(id=>!bag.slots.includes(id)).map(id=>[id,1]));
    let count=items.reduce((sum,[id,copies])=>sum+(typeof id==='number'?Math.max(0,copies):0),0);
    let ready=false;
    const spareByQuality=new Map();
    for(const [id,copies] of items){
      const q=id!==9999?skillRules.books.get(id)?.quality:0;
      if(q&&copies>0)spareByQuality.set(q,(spareByQuality.get(q)||0)+copies);
    }
    for(const q of skillInventory.orbQualities){
      const orbs=skillInventory.orbCount(bag,q);
      count+=orbs;
      if(spareByQuality.get(q)>=2&&skillInventory.unlockedBooks.some(id=>skillRules.books.get(id).quality===q+1))ready=true;
      if(orbs>=2&&skillInventory.orbQualities.includes(q+1))ready=true;
    }
    for(const id of Object.keys(bag.books).map(Number)){
      const info=skillInventory.rankInfo(bag,id);
      if(info?.cost&&skillInventory.orbCount(bag,info.quality)>=info.cost)ready=true;
    }
    toggle.textContent='藏书匣 · '+count;
    toggle.classList.toggle('has-upgrade',ready);
    list.replaceChildren();
    const active=skillRules.schoolProgress(bag.slots).filter(entry=>entry.count>0);
    links.textContent=active.map(entry=>martialSchoolStatus(entry,true)).join('　');
    links.hidden=!links.textContent;
    for(const [id,count] of items){
      if(count<=0)continue;
      const button=document.createElement('button');button.type='button';button.dataset.shelfBook=JSON.stringify(id);
      const book=skillRules.books.get(id);
      if(book){
        button.dataset.quality=book.quality;
        const frame=window.qingyunBattleUi?.['quality_skill_new_'+String(book.quality).padStart(2,'0')];
        if(frame)button.style.setProperty('--skill-frame','url("'+frame+'")');
      }
      const grade=showMartialBookGrade(button,book,bag.books[id]?.rank);
      const school=showMartialSchool(button,id);
      const title=[name(id),school,grade].filter(Boolean).join(' · ');
      button.setAttribute('aria-label',title+' × '+count);button.title=title;
      const url=skillRules.bookIcon(id);
      if(url){const img=new Image();img.src=url;img.alt='';img.draggable=false;button.append(img);}
      else button.append(name(id));
      if(count>1){const quantity=document.createElement('b');quantity.textContent=count;button.append(quantity);}
      list.append(button);
    }
    list.append(...makeMartialOrbCards(bag));
    select(null);
  }
  async function update(run,retainSelection=false){
    if(busy||!bag)return;
    const token=session;busy=true;
    try{
      const {state,text,loadout}=await run();
      if(token!==session)return;
      const previous=selected;
      bag=state;
      if(loadout)onChange(bag);
      draw();
      if(retainSelection&&previous){
        const el=[...bar.children,...list.children].find(el=>{
          const cell=readCell(el);
          return cell&&cell.orbQuality===previous.orbQuality&&cell.id===previous.id&&cell.slot===previous.slot;
        });
        if(el)select(readCell(el));
      }
      if(text&&!(retainSelection&&previous))notice.textContent=text;
    }catch(err){if(token===session){select(null);notice.textContent=err.message;}}
    finally{if(token===session)busy=false;}
  }
  function tick(){
    if(!bag||document.hidden)return;
    const offer=skillInventory.idleOffer(bag);
    idle.textContent=offer?'洞天灵蕴 · '+offer.ticks+'/'+skillInventory.config.idleLimit:'首通 1-3 开启洞天';
    if(!busy&&!drag.active&&pendingDrop!==null){
      const book=pendingDrop;pendingDrop=null;
      update(async()=>({state:await skillInventory.read(),text:'击败敌人 · 获得 '+name(book)+'。'}),true);
      return;
    }
  }
  async function move(from,to){
    if(from.orbQuality){
      if(from.element===to.element)return;
      return update(()=>useMartialOrb(from.orbQuality,to));
    }
    if(!from.id||to.orbQuality)return;
    if(to.slot!==undefined){
      return update(async()=>({state:await skillInventory.arrange(from.id,to.slot,arts,from),text:name(from.id)+'已在上排生效',loadout:true}));
    }
    if(from.slot!==undefined){
      return update(async()=>({state:await skillInventory.arrange(0,from.slot,arts,from),text:name(from.id)+'已移回藏书',loadout:true}));
    }
    if(to.id){
      return update(async()=>{
        const {state,book,quality:q}=await skillInventory.craft([from.id,to.id]);
        return {state,text:book?'合成获得'+name(book)+'。':'合成失败，获得 1 颗'+quality(q)+'武学经验珠。'};
      });
    }
  }
  function tap(cell){
    if(busy)return;
    if(selected?.orbQuality){
      if(selected.element===cell.element)select(null);
      else move(selected,cell);
    }else if(cell.orbQuality)select(cell);
    else if(selected&&!(cell.slot!==undefined&&cell.slot===selected.slot))move(selected,cell);
    else if(cell.id)select(cell);
  }
  const drag=bindMartialPointer([bar,shelf],{
    ready:()=>!!bag&&!busy,cellAt:readCell,tap,drop:move,
    ghost(cell){
      if(cell.orbQuality)return martialOrbGhost(cell.element);
      const preview=document.createElement('span'),url=skillRules.bookIcon(cell.id);
      if(url){const img=new Image();img.src=url;img.alt='';preview.append(img);}
      else preview.textContent=name(cell.id);
      return preview;
    }
  });
  function close(){
    session++;clearInterval(timer);
    bag=null;selected=null;pendingDrop=null;busy=false;setExpanded(false);
  }
  return {open(state,learned,expanded){
    close();bag=state;arts=learned;setExpanded(expanded);draw();tick();timer=setInterval(tick,1000);
  },close,async defeated(quality){
    const token=session;
    try{
      const book=await skillInventory.killDrop(quality);
      if(token===session&&book){
        pendingDrop=book;
        tick();
      }
    }catch(error){if(token===session)notice.textContent=error.message;}
  }};
}
