function makeBackpack(){
  const panel=document.getElementById('backpack-panel');
  const content=panel.querySelector('.backpack-content'),status=panel.querySelector('output');
  const tabs=[...panel.querySelectorAll('[data-bag-tab]')];
  const {qualityName,orbCount}=skillInventory;
  const book=id=>skillRules.books.get(id);
  let bag,busy=false,tab,selected,first,second,session=0,selectedOrb;

  function control(text,run,disabled=false){
    const button=document.createElement('button');
    button.type='button';button.textContent=text;button.disabled=disabled||busy;
    button.onclick=run;
    return button;
  }
  function note(text){
    const p=document.createElement('p');p.textContent=text;return p;
  }
  async function change(apply){
    if(busy||!bag)return;
    busy=true;selectedOrb=null;render();
    try{
      const result=await apply();
      bag=result.state;status.textContent=result.text;
    }catch(error){
      status.textContent=error.message;
      bag=await skillInventory.read().catch(()=>bag);
    }finally{busy=false;render();}
  }
  function books(){
    const ids=Object.keys(bag.books).map(Number).filter(id=>bag.books[id].count&&book(id));
    if(!ids.includes(selected))selected=ids[0];
    const grid=document.createElement('div');grid.className='backpack-grid';
    for(const id of ids){
      const item=bag.books[id],card=control('',null);
      card.dataset.bagBook=id;
      card.setAttribute('aria-pressed',String(id===selected));
      card.dataset.quality=book(id).quality;
      const url=skillRules.bookIcon(id);
      if(url){
        const icon=new Image();icon.src=url;icon.alt='';card.append(icon);
      }
      const name=document.createElement('span'),count=document.createElement('small');
      name.textContent=book(id).name;count.textContent='×'+item.count;card.append(name,count);
      const grade=showMartialBookGrade(card,book(id),item.rank);
      const school=showMartialSchool(card,id);
      card.setAttribute('aria-label',[book(id).name,school,grade,item.count+' 本',bag.slots.includes(id)?'已上阵':''].filter(Boolean).join('，'));
      if(bag.slots.includes(id))card.classList.add('equipped');
      grid.append(card);
    }
    const orbs=makeMartialOrbCards(bag);
    for(const orb of orbs)orb.disabled=busy;
    grid.append(...orbs);
    if(!grid.childElementCount){content.append(note('藏书暂空'));return;}
    const hint=note('拖动同品阶经验珠合成，或拖到同品阶书卷上升重。');
    content.append(hint,grid);
    if(!selected)return;
    const info=skillInventory.rankInfo(bag,selected),detail=document.createElement('section');
    detail.className='backpack-detail';
    const name=document.createElement('h3');
    name.textContent=book(selected).name+' · '+qualityName(book(selected).quality);
    detail.append(name,note(martialSchoolDetail(selected,bag.slots)));
    if(bag.slots.includes(selected))detail.append(note('已上阵'));
    if(info){
      detail.append(note(info.rank?info.rank+' 重 · 伤害 +'+Math.round(info.power*100)+'%':'未升重'));
      if(info.cost){
        const count=orbCount(bag,info.quality);
        detail.append(control('用 '+info.cost+' 颗'+qualityName(info.quality)+'经验珠升重',async()=>{
          const id=selected;
          await change(async()=>({state:await skillInventory.feed(id),text:book(id).name+'已升至 '+(info.rank+1)+' 重。'}));
          if(panel.open)content.querySelector('.backpack-grid [aria-pressed=true]')?.focus();
        },count<info.cost),note('持有 '+count+' 颗同品阶经验珠'));
      }else detail.append(note('已满重'));
    }
    content.append(detail);
  }
  function picker(text,ids,value,set){
    const label=document.createElement('label'),select=document.createElement('select');
    select.add(new Option('请选择',''));
    for(const id of ids)select.add(new Option(book(id).name+' · '+qualityName(book(id).quality),id));
    select.value=value||'';select.disabled=busy||!ids.length;
    select.onchange=()=>{set(+select.value);render();content.querySelector('[data-pick="'+text+'"]')?.focus();};
    select.dataset.pick=text;label.append(text,select);return label;
  }
  function compose(){
    const materials=skillInventory.unlockedBooks.filter(id=>
      skillInventory.spare(bag,id)>0&&skillInventory.orbQualities.includes(book(id).quality+1));
    if(!materials.includes(first))first=0;
    const matches=materials.filter(id=>first&&book(id).quality===book(first).quality&&skillInventory.spare(bag,id)>(id===first?1:0));
    if(!matches.includes(second))second=0;
    const fields=document.createElement('div');fields.className='backpack-picks';
    fields.append(picker('第一本',materials,first,id=>{first=id;second=0;}),
      picker('第二本',matches,second,id=>{second=id;}));
    content.append(fields);
    let recipe;
    if(first&&second)recipe=skillInventory.check(bag,[first,second]);
    const description=recipe?.fixed?'固定配方，必得'+book(recipe.fixed).name+'。':
      recipe?'成功率 '+recipe.chance+'%，获得高一品的书。失败返 1 颗'+qualityName(recipe.quality)+'经验珠。':
      first&&!matches.length?'还缺一本可合成的同品阶书。':'用两本可用的同品阶藏书合成。';
    content.append(note(description),control('合成',()=>change(async()=>{
      const result=await skillInventory.craft([first,second]);
      return {state:result.state,text:result.book?'获得'+book(result.book).name+'。':'合成失败，获得 1 颗'+qualityName(result.quality)+'经验珠。'};
    }),!recipe));
  }
  function cellAt(element){
    const orb=element?.closest('[data-orb-quality]');
    if(orb&&content.contains(orb))return {orbQuality:+orb.dataset.orbQuality,element:orb};
    const book=element?.closest('[data-bag-book]');
    if(book&&content.contains(book))return {id:+book.dataset.bagBook,element:book};
    return null;
  }
  function useOrb(from,to){
    if(from.orbQuality&&from.element!==to.element)
      return change(()=>useMartialOrb(from.orbQuality,to));
  }
  function tap(cell){
    if(selectedOrb&&selectedOrb.element!==cell.element){useOrb(selectedOrb,cell);return;}
    if(cell.orbQuality){
      selectedOrb=selectedOrb?null:cell;
      cell.element.classList.toggle('picked',!!selectedOrb);
      cell.element.setAttribute('aria-pressed',String(!!selectedOrb));
      status.textContent=selectedOrb?'再点同品阶经验珠合成，或点同品阶书卷升重。':'';
      return;
    }
    selected=cell.id;render();
    content.querySelector('[data-bag-book][aria-pressed=true]')?.focus();
  }
  const drag=bindMartialPointer([content],{
    ready:()=>panel.open&&tab==='books'&&!!bag&&!busy,cellAt,tap,drop:useOrb,
    ghost(cell){
      if(cell.orbQuality)return martialOrbGhost(cell.element);
      const preview=document.createElement('span');preview.textContent=book(cell.id).name;
      return preview;
    },
    root:panel
  });
  panel.addEventListener('close',drag.cancel);
  function render(){
    content.replaceChildren();
    for(const button of tabs)button.setAttribute('aria-pressed',String(button.dataset.bagTab===tab));
    if(bag)({books,compose})[tab]();
  }
  for(const button of tabs)button.onclick=()=>{
    if(busy)return;
    drag.cancel();selectedOrb=null;tab=button.dataset.bagTab;status.textContent='';render();
  };
  panel.querySelector('.backpack-close').onclick=()=>{if(!busy)panel.close();};
  panel.addEventListener('cancel',event=>{if(busy)event.preventDefault();});
  return {async open(){
    if(panel.open)return;
    const token=++session;
    tab='books';selected=first=second=0;selectedOrb=null;bag=null;
    status.textContent='正在读取…';render();panel.showModal();
    try{
      const state=await skillInventory.read();
      if(!panel.open||token!==session)return;
      bag=state;status.textContent='';render();
    }catch(error){if(token===session)status.textContent='背包读取失败。'+error.message;}
  }};
}
