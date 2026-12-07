function makeMartialOrbCards(bag){
  const cards=[];
  for(const quality of skillInventory.orbQualities){
    const count=skillInventory.orbCount(bag,quality);
    if(!count)continue;
    for(const quantity of count===1?[1]:[1,count-1]){
      const button=document.createElement('button'),mark=document.createElement('span'),label=document.createElement('span');
      const name=skillInventory.qualityName(quality)+'经验珠';
      button.type='button';button.className='martial-orb';button.dataset.orbQuality=quality;
      button.setAttribute('aria-label',name+' × '+quantity);button.title=name;
      mark.className='martial-orb-mark';mark.setAttribute('aria-hidden','true');
      label.textContent=name;
      button.append(mark,label);
      if(quantity>1){const amount=document.createElement('small');amount.textContent='×'+quantity;button.append(amount);}
      cards.push(button);
    }
  }
  return cards;
}

function showMartialBookGrade(card,book,rank=0){
  card.querySelector('.martial-book-grade')?.remove();
  if(!book)return '';

  const badge=document.createElement('span'),quality=document.createElement('i');
  badge.className='martial-book-grade';
  quality.textContent=skillInventory.qualityName(book.quality);
  badge.append(quality);
  if(rank>0){
    const stars=document.createElement('strong');
    stars.textContent=rank<=3?'★'.repeat(rank):'★'+rank;
    badge.append(stars);
  }
  const description=quality.textContent+' · '+(rank?rank+' 重':'未升重');
  badge.setAttribute('aria-hidden','true');
  badge.title=description;
  card.append(badge);
  return description;
}

function showMartialSchool(card,id){
  let badge=card.querySelector(':scope > .martial-school');
  if(!id){badge?.remove();return '';}
  if(!badge){
    badge=document.createElement('span');
    badge.className='martial-school';
    badge.setAttribute('aria-hidden','true');
    card.append(badge);
  }
  const name=skillRules.schoolName(id);
  badge.dataset.school=name;
  badge.dataset.schoolShort=name[0]||"通";
  badge.textContent=name;
  return name;
}

function martialSchoolStatus({school,count,tier,next},compact=false){
  const progress=next?count+'/'+next.count+' 招':count+' 招';
  if(!tier)return school.name+' '+progress+' · 未激活';
  const active=school.name+' '+progress+' · '+tier.count+' 招已激活';
  return compact?active:active+' · '+skillRules.schoolEffect(tier);
}

function martialSchoolDetail(id,slots){
  const school=skillRules.schoolOf(id);
  if(!school)return '通用功法';
  const stats=skillRules.schoolProgress(slots).find(entry=>entry.school===school);
  const names=school.books.filter(book=>book!==id).map(book=>skillRules.books.get(book)?.name??trainingRules.arts[book]).filter(Boolean);
  const summary=names.length>6?names.slice(0,6).join('、')+'等 '+names.length+' 招':names.join('、');
  return [martialSchoolStatus(stats),'同系：'+summary,
    stats.next?'上阵 '+stats.next.count+' 招：'+skillRules.schoolEffect(stats.next):''].filter(Boolean).join('。');
}

function martialOrbGhost(card){
  const preview=document.createElement('span');
  preview.className=card.className;preview.dataset.orbQuality=card.dataset.orbQuality;
  preview.append(...[...card.children].map(child=>child.cloneNode(true)));
  return preview;
}

async function useMartialOrb(quality,target){
  const name=skillInventory.qualityName;
  if(target.orbQuality){
    if(quality!==target.orbQuality)throw Error('只能合成两颗同品阶经验珠');
    const state=await skillInventory.mergeOrbs(quality);
    return {state,text:'合成获得 1 颗'+name(quality+1)+'经验珠。'};
  }
  if(!Number.isInteger(target.id)||!target.id)throw Error('请放到同品阶的书卷上');
  const state=await skillInventory.feed(target.id,quality);
  const info=skillInventory.rankInfo(state,target.id);
  return {state,text:skillRules.books.get(target.id).name+'升至 '+info.rank+' 重。',loadout:true};
}

function bindMartialPointer(regions,{ready,cellAt,tap,drop,ghost,root=document.body}){
  let pointer,preview;
  function cancel(){
    const current=pointer;pointer=null;
    if(current?.region.hasPointerCapture(current.id))current.region.releasePointerCapture(current.id);
    preview?.remove();preview=null;
  }
  for(const region of regions){
    region.addEventListener('pointerdown',event=>{
      if(!ready()||pointer||event.button!==0)return;
      const from=cellAt(event.target);
      if(!from)return;
      pointer={from,region,id:event.pointerId,x:event.clientX,y:event.clientY};
      region.setPointerCapture(event.pointerId);
    });
    region.addEventListener('pointermove',event=>{
      if(event.pointerId!==pointer?.id)return;
      if(!preview&&Math.hypot(event.clientX-pointer.x,event.clientY-pointer.y)>6){
        preview=ghost(pointer.from);
        preview.classList.add('battle-drag-book');preview.setAttribute('aria-hidden','true');
        root.append(preview);
      }
      if(preview){preview.style.left=event.clientX+'px';preview.style.top=event.clientY+'px';}
    });
    region.addEventListener('pointerup',event=>{
      if(event.pointerId!==pointer?.id)return;
      const {from,x,y}=pointer,to=cellAt(document.elementFromPoint(event.clientX,event.clientY));
      cancel();
      if(!ready()||!to)return;
      if(Math.hypot(event.clientX-x,event.clientY-y)>6)drop(from,to);
      else tap(to);
    });
    for(const name of ['pointercancel','lostpointercapture'])
      region.addEventListener(name,event=>{if(event.pointerId===pointer?.id)cancel();});
    region.addEventListener('click',event=>{
      if(!ready()||event.detail!==0)return;
      const cell=cellAt(event.target);
      if(cell)tap(cell);
    });
    region.addEventListener('dragstart',event=>{if(cellAt(event.target))event.preventDefault();});
  }
  return {cancel,get active(){return !!pointer;}};
}
