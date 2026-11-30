// The lower row holds spare copies. The upper row belongs to the ongoing battle.
function makeBattleBoard(bar,art,onChange){
  const shelf=document.getElementById('battle-books'),list=shelf.querySelector('.martial-books'),notice=shelf.querySelector('output');
  const orbs=shelf.querySelector('.martial-orbs'),actions=shelf.querySelector('.martial-actions'),idle=shelf.querySelector('.martial-idle');
  const tabs=[...shelf.querySelectorAll('[data-book-page]')];
  const quality=skillInventory.qualityName;
  const name=id=>trainingRules.arts[id]||skillRules.books.get(id)?.name||'';
  let bag,arts=[],selected=null,pointer=null,ghost=null,busy=false,session=0,page='books',timer;
  function readCell(target){
    const slot=target?.closest('#battle-bar li');
    if(slot && bar.contains(slot)){
      const index=Array.from(bar.children).indexOf(slot);
      return {slot:index,id:bag.slots[index]||0};
    }
    const book=target?.closest('[data-shelf-book]');
    if(book && shelf.contains(book))return {id:JSON.parse(book.dataset.shelfBook)};
    return target?.closest('.martial-books')?{}:null;
  }
  const hint='拖到上排上阵，或点两本同品阶书合成。点选书卷可升重。';
  function button(text,run,disabled=false){
    const el=document.createElement('button');
    el.type='button';el.textContent=text;el.disabled=disabled;
    el.addEventListener('click',run);
    return el;
  }
  function select(cell){
    selected=cell;
    for(const el of [...bar.children,...list.children]){
      const item=readCell(el);
      el.classList.toggle('picked',!!cell&&cell.slot===item.slot&&cell.id===item.id);
    }
    actions.replaceChildren();
    const info=cell&&skillInventory.rankInfo(bag,cell.id);
    if(!info){notice.textContent=cell?name(cell.id)+' · 选择上排位置':page==='books'?hint:'两颗同品阶经验珠可合成一颗高一品经验珠。';return;}
    const percent=Math.round(info.power*100);
    const spare=cell.slot===undefined&&skillInventory.spare(bag,cell.id)>0&&
      skillInventory.orbQualities.includes(info.quality+1);
    const craftHint=spare?'。再点同品阶书合成，固定配方必成，其余 '+skillInventory.config.composeChance+'%。':'';
    notice.textContent=name(cell.id)+' · '+quality(info.quality)+' · '+(info.rank?info.rank+' 重 · 伤害 +'+percent+'%':'未升重')+craftHint;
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
    list.hidden=page!=='books';orbs.hidden=page!=='orbs';
    list.replaceChildren();orbs.replaceChildren();
    for(const [id,count] of items){
      if(count<=0)continue;
      const button=document.createElement('button');button.type='button';button.dataset.shelfBook=JSON.stringify(id);
      const info=skillInventory.rankInfo(bag,id);
      const title=name(id)+(info?' · '+quality(info.quality)+(info.rank?' · '+info.rank+' 重':''):'');
      button.setAttribute('aria-label',title+' × '+count);button.title=title;
      const url=art.ui[id];
      if(url){const img=new Image();img.src=url;img.alt='';img.draggable=false;button.append(img);}
      else button.append(name(id));
      if(count>1){const quantity=document.createElement('b');quantity.textContent=count;button.append(quantity);}
      list.append(button);
    }
    for(const q of skillInventory.orbQualities){
      const group=document.createElement('section'),count=skillInventory.orbCount(bag,q);
      const label=document.createElement('span');
      label.textContent=quality(q)+'经验珠 × '+count;group.append(label);
      if(skillInventory.orbQualities.includes(q+1))
        group.append(button('两颗合成'+quality(q+1),
          ()=>update(async()=>({state:await skillInventory.mergeOrbs(q),text:'获得 1 颗'+quality(q+1)+'经验珠。'})),count<2));
      orbs.append(group);
    }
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
      if(retainSelection&&previous)select(previous);
      if(text&&!(retainSelection&&previous))notice.textContent=text;
    }catch(err){if(token===session){select(null);notice.textContent=err.message;}}
    finally{if(token===session)busy=false;}
  }
  function tick(start=false){
    if(!bag||document.hidden)return;
    const offer=skillInventory.idleOffer(bag);
    idle.textContent=offer?offer.tier.stage+' 档挂机 · '+(offer.ticks?'领取中':offer.seconds+' 秒'):'首通 1-3 开启挂机';
    if(!pointer&&(start||offer?.ticks))update(async()=>{
      const {state,receipt}=await skillInventory.claimIdle();
      return {state,text:receipt.cultivation?'挂机获得 '+receipt.cultivation+' 修为、'+receipt.books+' 本书、'+receipt.orbs+' 颗经验珠。':''};
    },true);
  }
  async function move(from,to){
    if(!from?.id||!to)return;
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
    if(!cell||busy)return;
    if(selected&&!(cell.slot!==undefined&&cell.slot===selected.slot))move(selected,cell);
    else if(cell.id)select(cell);
  }
  function endDrag(){
    ghost?.remove();ghost=null;pointer=null;
  }
  for(const region of [bar,shelf]){
    region.addEventListener('pointerdown',e=>{
      if(!bag||busy||e.button!==0||pointer||e.target.closest('.martial-actions,.martial-orbs,[data-book-page]'))return;
      const from=readCell(e.target);
      if(from?.id){pointer={from,id:e.pointerId,x:e.clientX,y:e.clientY};region.setPointerCapture(e.pointerId);}
    });
    region.addEventListener('pointermove',e=>{
      if(!pointer||pointer.id!==e.pointerId)return;
      if(!ghost&&Math.hypot(e.clientX-pointer.x,e.clientY-pointer.y)>6){
        const id=pointer.from.id;
        ghost=document.createElement('span');ghost.className='battle-drag-book';ghost.setAttribute('aria-hidden','true');
        if(art.ui[id]){const img=new Image();img.src=art.ui[id];ghost.append(img);}
        else ghost.textContent=name(id);
        document.body.append(ghost);
      }
      if(ghost){ghost.style.left=e.clientX+'px';ghost.style.top=e.clientY+'px';}
    });
    region.addEventListener('pointerup',e=>{
      if(!bag||busy||(!pointer&&e.target.closest('.martial-actions,.martial-orbs,[data-book-page]')))return;
      if(pointer && pointer.id!==e.pointerId)return;
      const to=readCell(document.elementFromPoint(e.clientX,e.clientY));
      const start=pointer;endDrag();
      if(start&&Math.hypot(e.clientX-start.x,e.clientY-start.y)>6)move(start.from,to);
      else tap(to);
    });
    region.addEventListener('pointercancel',endDrag);
    region.addEventListener('click',e=>{if(bag&&e.detail===0)tap(readCell(e.target));});
    region.addEventListener('dragstart',e=>{if(bag)e.preventDefault();});
  }
  for(const tab of tabs)tab.addEventListener('click',()=>{
    if(!bag||busy)return;
    page=tab.dataset.bookPage;
    for(const other of tabs)other.setAttribute('aria-pressed',String(other===tab));
    draw();
  });
  function close(){
    session++;clearInterval(timer);
    bag=null;endDrag();selected=null;busy=false;shelf.hidden=true;
  }
  return {open(state,learned){
    close();bag=state;arts=learned;shelf.hidden=false;draw();tick(true);timer=setInterval(tick,1000);
  },close};
}
