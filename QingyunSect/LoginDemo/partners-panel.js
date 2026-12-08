const partnerProfiles={
    adept:{
      name:'沈砚舟',role:'护持',skillName:'镇关玄阵',skillIcon:'ui-art/partner-skill-adept.png',
      effect:()=>'每战首次受击凝阵抵消 3 点伤害。'
    },
    blade:{
      name:'顾长风',role:'截击',skillName:'惊鸿截剑',skillIcon:'ui-art/partner-skill-blade.png',
      effect:charges=>'每战拦下前 '+charges+' 次雾鸢俯冲。'
    },
    ward:{
      name:'陆怀山',role:'护持',skillName:'玄甲镇岳',skillIcon:'ui-art/partner-skill-ward.png',
      effect:charges=>'每战前'+charges+'次受击各减伤5点。'
    },
    healer:{
      name:'苏白芷',identity:'青衣药修',role:'疗愈',skillName:'玉露回春',skillIcon:'ui-art/herb-lotus.png',
      effect:stars=>'每战首次气血降至一半或以下时，回复气血上限的 '+(18+6*(stars-1))+'%。'
    },
    rune:{
      name:'裴照野',identity:'赤符弟子',role:'符法',skillName:'丹书引焰',skillIcon:'ui-art/compose-array.png',
      effect:stars=>'每波首次命中追加攻击力 '+(35+15*(stars-1))+'% 的灼烧伤害（至少 3 点）。'
    },
    seer:{
      name:'叶星澜',identity:'观星仙子',role:'观星',skillName:'星河护命',skillIcon:'ui-art/mat-starstone.png',
      effect:stars=>'每战挡下首次致命伤害，保留气血上限的 '+(10+6*(stars-1))+'%（至少 1 点）。'
    },
    bell:{
      name:'唐小棠',identity:'摇铃师妹',role:'清心',skillName:'双铃清音',skillIcon:'ui-art/gear-pendant.png',
      effect:stars=>'开战获得 '+stars+' 次护持，每次抵消 3 点伤害并解除本次冲击后的出招受限。'
    },
    rabbit:{
      name:'林小满',identity:'灵兔师妹',role:'疗愈',skillName:'玉兔衔草',skillIcon:'ui-art/herb-crimson.png',
      effect:stars=>'进入后续波次时，回复气血上限的 '+(12+5*(stars-1))+'%。'
    },
    lantern:{
      name:'许秋禾',identity:'执灯师妹',role:'照影',skillName:'枫灯照雾',skillIcon:'ui-art/mat-orb.png',
      effect:stars=>'每波首次命中追加本次实际伤害的 '+(25+12*(stars-1))+'%（至少 2 点）。'
    }
  };
function partnerPortrait(id,style){
  const original=['adept','blade','ward'].includes(id);
  const portrait=document.createElement(original?'img':'span');
  portrait.className=style;
  portrait.dataset.companion=id;
  if(original){portrait.src='ui-art/companion-'+id+'.png';portrait.alt='';}
  else portrait.setAttribute('aria-hidden','true');
  return portrait;
}

function makePartnersPanel(access,onState,openRoam){
  const panel=document.getElementById('partners-panel'),body=panel.querySelector('.partner-content');
  const status=panel.querySelector('output'),nav=panel.querySelector('nav'),heading=panel.querySelector('h2');
  const closeButton=panel.querySelector('header button:not(.partner-motion)');
  let state,tab,prompt,after,busy=false,session=0,selected,rosterOffset=0;
  const meta=partnerProfiles;
  const ids=Object.keys(meta);
  const identity=id=>meta[id].identity??trainingRules.companions[id];
  const owns=id=>trainingRules.ownsPartner(state,id);
  const wallet=panel.querySelector('.partner-header-wallet')??element('div',null,'partner-header-wallet');
  closeButton.before(wallet);
  const motion=panel.querySelector('.partner-motion')??element('button',null,'partner-motion');
  motion.type='button';
  heading.after(motion);
  function setMotion(paused){
    panel.classList.toggle('partner-paused',paused);
    motion.textContent=paused?'▶':'Ⅱ';
    motion.title=paused?'播放伙伴动画':'暂停伙伴动画';
    motion.setAttribute('aria-label',motion.title);
  }
  motion.onclick=()=>setMotion(!panel.classList.contains('partner-paused'));
  setMotion(panel.classList.contains('partner-paused'));

  function element(tag,text,style){
    const el=document.createElement(tag);
    if(text)el.textContent=text;
    if(style)el.className=style;
    return el;
  }
  function image(src,style){
    const img=element('img',null,style);
    img.src=src;img.alt='';
    return img;
  }
  function companionRank(id){
    return 1+trainingRules.partnerRank(state,id);
  }
  function action(label,key,style,disabled=false,pick=null){
    const button=element('button',label,style);button.type='button';button.disabled=disabled||busy;
    button.onclick=async()=>{
      if(busy)return;
      busy=true;status.textContent='正在保存…';render();
      let reward;
      try{
        state=await access(key,pick);
        if(key==='recruit'){
          selected=state.ally;
          reward=[meta[selected].name+' · 结契同行','gold'];
        }
        if(key==='visitPartner'){
          selected=pick;
          const stars=companionRank(selected);
          reward=[meta[selected].name+(stars===1?' · 结契同行':' · 晋升 '+stars+' 星'),stars===1?'gold':'breakthrough'];
        }
        if(key==='teach')reward=[meta[selected].name+' · 晋升 '+companionRank(selected)+' 星','breakthrough'];
        onState(state);status.textContent='';
      }catch(error){status.textContent=error.message;}
      finally{busy=false;render();}
      if(reward&&key==='teach')body.querySelector('.partner-stars')?.classList.add('partner-promoted');
      if(reward&&typeof spawnUiFloat==='function')spawnUiFloat(body.querySelector('.partner-stage'),...reward);
    };
    return button;
  }
  function renderSect(){
    const banner=element('section',null,'sect-preview');
    const ladder=element('ol',null,'sect-ladder');
    const ranks=['外门弟子','内门弟子','执事','长老（开启宗门经营）','掌门'];
    ranks.forEach((rank,index)=>{
      const step=element('li',rank);
      if(index===trainingRules.rank(state))step.setAttribute('aria-current','step');
      ladder.append(step);
    });
    banner.append(element('h3','青云宗晋升阶梯'),element('p','当前身份 · '+trainingRules.title(state),'sect-rank'),ladder);body.append(banner);
    const features=element('div',null,'sect-features');
    for(const [name,detail] of [
      ['广纳门徒','从外院选拔与古道奇遇中招收剑、体、阵符各脉弟子'],
      ['剑坪传功','将主角已习得的专修绝学与富余藏书、残页传授门徒'],
      ['据点驻守','派弟子常驻旧渡、古道、云关，自动接管日常差事并修缮渡灯阵眼'],
      ['掌门宗令','统筹各脉产能，履行栖霞观公渡或伏阴宗隐渡盟约']
    ]){
      const feature=element('section');feature.append(element('h3',name),element('p',detail));features.append(feature);
    }
    body.append(features,element('p','当前阶段请先精进个人修为与内门差事，晋升青云宗长老后正式执掌一脉。','sect-note'));
  }
  function showcase(info,isOwned){
    const s=state,active=isOwned&&s.ally===selected;
    const stage=element('section',null,'partner-stage');
    stage.dataset.companion=selected;
    const plaque=element('div',null,'partner-plaque');
    const badge=element('strong',active?'同行中':isOwned?'已结识':'未结识','partner-active');
    badge.dataset.state=active?'active':isOwned?'owned':'locked';
    const rank=companionRank(selected);
    const stars=element('span',isOwned?'★'.repeat(rank):'☆','partner-stars');
    if(isOwned)stars.setAttribute('aria-label',rank+' 星');
    plaque.append(element('h3',info.name),element('span',identity(selected)),element('span','【'+info.role+'】'),badge,stars);
    const portrait=partnerPortrait(selected,'partner-standee');
    stage.append(element('span',null,'partner-halo'),portrait,element('span',null,'partner-glow'),element('span',null,'partner-sparks'),plaque);
    if(isOwned){
      const bond=trainingRules.bondInfo(s,selected);
      const badge=element('button',null,'partner-bond-badge');
      badge.type='button';badge.disabled=busy;
      const bar=element('i');bar.style.width=Math.round(bond.progress*100)+'%';
      const track=element('span',null,'partner-bond-track');track.append(bar);
      badge.append(element('small','情谊'),element('strong',bond.name),track,
        element('em',bond.next?bond.bond+' / '+bond.next.at:'圆满'));
      badge.classList.toggle('has-notice',bond.chatLeft>0||bond.keepsakeReady||bond.tributeReady);
      badge.onclick=()=>showBond(selected);
      stage.append(badge);
    }
    if(!prompt){
      const talisman=element('button',null,'partner-talisman');
      talisman.type='button';
      talisman.append(element('span','寻访同门'));
      talisman.classList.toggle('has-notice',s.tickets>0||Object.values(trainingRules.roamRegions).some(region=>!trainingRules.roamProgress(s,region.id).done.length));
      talisman.onclick=showSearch;
      stage.append(talisman);
    }else stage.append(element('span','同行伙伴','partner-talisman'));
    return stage;
  }
  function roster(visibleIds){
    const s=state,frame=element('div',null,'partner-roster'),group=element('div',null,'partner-list');
    group.setAttribute('role','group');group.setAttribute('aria-label','选择同行弟子');
    for(const id of visibleIds){
      const owned=owns(id),pick=element('button',null,'partner-pick');
      pick.type='button';pick.disabled=busy;pick.dataset.companion=id;
      pick.setAttribute('aria-pressed',String(id===selected));
      const caption=element('span',null,'partner-pick-caption');
      caption.append(element('strong',meta[id].name));
      if(owned&&id!=='adept')caption.append(element('small','★'.repeat(companionRank(id)),'partner-pick-stars'));
      pick.title=identity(id)+' · '+meta[id].name;
      pick.setAttribute('aria-label',pick.title+(owned?(s.ally===id?'，同行中':'，已结识'):'，未结识，查看天赋'));
      pick.append(element('span',null,'partner-portrait'),caption);
      if(s.ally===id)pick.append(element('em','同行中','partner-pick-tag'));
      pick.onclick=()=>{
        rosterOffset=group.scrollLeft;selected=id;status.textContent='';render();
        body.querySelector('button[data-companion="'+id+'"]')?.focus({preventScroll:true});
      };
      group.append(pick);
    }
    frame.append(group);
    if(visibleIds.length>3){
      const back=element('button','‹','partner-prev'),forward=element('button','›','partner-next');
      back.setAttribute('aria-label','上一组伙伴');forward.setAttribute('aria-label','下一组伙伴');
      const update=()=>{
        rosterOffset=group.scrollLeft;
        back.disabled=busy||group.scrollLeft<1;
        forward.disabled=busy||group.scrollLeft+group.clientWidth>=group.scrollWidth-1;
      };
      back.onclick=()=>group.scrollBy(-group.clientWidth,0);
      forward.onclick=()=>group.scrollBy(group.clientWidth,0);
      group.onscroll=update;
      frame.append(back,forward);
      requestAnimationFrame(()=>{
        if(!group.isConnected)return;
        group.scrollLeft=rosterOffset;
        const pick=group.querySelector('[aria-pressed=true]');
        if(pick){
          const card=pick.getBoundingClientRect(),list=group.getBoundingClientRect();
          if(card.left<list.left||card.right>list.right)group.scrollLeft+=card.left-list.left;
        }
        update();
      });
    }
    return frame;
  }
  function skillScroll(info,isOwned){
    const s=state,scroll=element('section',null,'partner-skill-scroll');
    const main=element('div',null,'partner-skill-main'),next=element('div',null,'partner-skill-next');
    main.append(element('span','天赋技能','partner-pill-tag'),element('h3',info.skillName),
      element('p',info.effect(isOwned?companionRank(selected):1)));
    let stars='★★★',caption='已臻圆满';
    if(!isOwned){
      stars='★☆☆';
      caption=trainingRules.partnerRegion(selected)?.name??'剧情结识';
    }else if(selected==='adept'){
      stars='★';caption='旧渡常驻护持';
    }else if(companionRank(selected)===1){
      stars='★★☆';caption=info.effect(2);
    }else if(companionRank(selected)===2){
      caption=s.claimed.includes('innerEntered')?info.effect(3):'入内门可升3星';
    }
    next.append(element('span',isOwned?'下一阶预览':'结识方式','partner-pill-tag'));
    if(isOwned)next.append(element('div',stars,'partner-next-stars'));
    next.append(element('small',caption));
    scroll.append(selected==='ward'?element('span',null,'partner-skill-emblem'):image(info.skillIcon,'partner-skill-emblem'),main,next);
    return scroll;
  }
  const overlay=panel.querySelector('.partner-modal');
  function button(label,style,click){
    const el=element('button',label,style);el.type='button';el.onclick=click;return el;
  }
  function showModal(title){
    const card=element('section',null,'partner-modal-card');
    card.setAttribute('role','dialog');card.setAttribute('aria-label',title);
    card.append(element('h3',title));
    overlay.replaceChildren(card);overlay.hidden=false;
    return card;
  }
  function hideModal(){overlay.hidden=true;overlay.onclick=null;overlay.classList.remove('partner-modal-full');overlay.replaceChildren();}
  function go(region){
    if(busy)return;
    hideModal();close(false);
    openRoam(region.id,()=>open());
  }
  const ticketSources='山河游历首通、历练塔秘匣、云关竞演、宗务功绩匣';
  function showDetails(id,title='同门结识详情',notice=''){
    const info=meta[id],region=trainingRules.partnerRegion(id);
    const card=showModal(title);
    card.classList.add('roam-partner-details');
    const profile=element('div',null,'partner-modal-profile');
    const heading=element('div');
    heading.append(element('strong',info.name),element('p',identity(id)+' · '+info.role),element('p','天赋 · '+info.skillName));
    profile.append(partnerPortrait(id,'partner-detail-portrait'),heading);
    const talent=element('p',null,'roam-talent');
    talent.append(roamImage(info.skillIcon.replace('ui-art/','')),element('span',info.effect(id==='adept'?1:3)));
    card.append(profile,talent);
    if(region){
      const p=trainingRules.roamProgress(state,region.id),bond=region.affinity;
      const sources=element('div',null,'roam-source-tags');
      for(const source of ticketSources.split('、'))sources.append(element('small',source));
      card.append(
        element('p','专属结缘 · 【'+bond.name+'】：'+bond.summary,'roam-bond-note'),
        element('p',region.name+' · 探索 '+p.done.length+'/'+p.total+' · 拜访帖 ×'+state.tickets+'（可免费完成结缘，或持 1 帖直结/升星）'),
        sources);
    }else card.append(element('p',state.gateRoute==='hidden'?'隐渡盟约路线下，沈砚舟暂驻旧渡。':'第一章接应药舟后结识沈砚舟。'));
    if(notice)card.append(element('p',notice,'roam-notice'));
    if(region)card.append(button('前往【'+region.affinity.badge+'】 · '+region.name,'partner-btn-jade',()=>go(region)));
    card.append(button('我知道了','partner-btn-bronze',hideModal));
  }
  function canDeepen(id){
    const rank=trainingRules.partnerRank(state,id);
    return rank<2&&(rank===0||state.claimed.includes('innerEntered')&&trainingRules.bondInfo(state,id).tier>=3);
  }
  const giftNames={iron:'玄铁精矿',sand:'灵砂',marrow:'云髓',starstone:'星纹石',pages:'伙伴心得'};
  const giftIcons={iron:'mat-iron.png',sand:'mat-sand.png',marrow:'mat-marrow.png',starstone:'mat-starstone.png',pages:'mat-pages.png'};
  async function bondAct(id,key,pick){
    if(busy)return;
    busy=true;
    let receipt='';
    try{state=await access(key,pick);onState(state);receipt=state.workshopReceipt??'';status.textContent='';}
    catch(error){receipt=error.message;}
    finally{busy=false;render();showBond(id,receipt);}
  }
  function showBond(id,notice=''){
    const info=meta[id],bond=trainingRules.bondInfo(state,id);
    const card=showModal('同门情谊 · '+info.name);
    card.classList.add('partner-bond-card');
    const closeX=button('×','roam-close-card partner-bond-close',hideModal);
    closeX.setAttribute('aria-label','关闭情谊');
    card.querySelector('h3').append(closeX);
    overlay.onclick=event=>{if(event.target===overlay)hideModal();};
    const head=element('div',null,'partner-bond-head');
    head.append(partnerPortrait(id,'partner-detail-portrait'));
    const copy=element('div');
    const bar=element('progress');bar.max=1;bar.value=bond.progress;
    copy.append(element('strong',bond.name),
      element('p',bond.next?'情谊 '+bond.bond+' / '+bond.next.at+' · 下一档「'+bond.next.name+'」':'情谊 '+bond.bond+' · 已臻至交'),bar);
    head.append(copy);
    const ladder=element('ol',null,'partner-bond-ladder');
    trainingRules.bondTiers.forEach((tier,index)=>{
      const step=element('li');
      step.dataset.state=index+1<bond.tier?'done':index+1===bond.tier?'current':'locked';
      step.append(element('b',tier.name),element('small',tier.at+' · '+tier.unlock));
      ladder.append(step);
    });
    card.append(head,ladder);
    const today=element('p','今日 · 雅叙 '+(bond.chatLeft?'未叙':'已叙')+' · 赠礼余 '+bond.giftsLeft+' 次 · 同行出战余 +'+bond.battleLeft,'partner-bond-today');
    card.append(today);
    const acts=element('div',null,'partner-bond-actions');
    const chat=button(bond.chatLeft?'雅叙闲谈 · +5':'今日已雅叙','partner-btn-jade',()=>bondAct(id,'chatPartner',id));
    chat.disabled=busy||!bond.chatLeft;acts.append(chat);
    if(bond.keepsakeReady)acts.append(button('领取专属信物','partner-btn-jade',()=>bondAct(id,'claimBondKeepsake',id)));
    if(bond.tributeReady)acts.append(button('至交赠礼 · 修为 +40','partner-btn-jade',()=>bondAct(id,'claimBondTribute',id)));
    card.append(acts);
    const gifts=element('div',null,'partner-bond-gifts');
    gifts.append(element('h4',bond.tier>=2?'赠礼（心喜之物情谊 +10，其余 +4）':'赠礼 · 情谊达「同门道友」后开启'));
    const grid=element('div',null,'partner-bond-gift-grid');
    for(const [item,amount] of Object.entries(trainingRules.bondGifts)){
      const liked=bond.like===item;
      const g=button('','partner-bond-gift',()=>bondAct(id,'giftPartner',{id,item}));
      g.disabled=busy||bond.tier<2||!bond.giftsLeft||(state[item]??0)<amount;
      g.dataset.liked=String(liked);
      g.append(roamImage(giftIcons[item]),element('span',giftNames[item]+' ×'+amount),element('small',liked?'心喜':'持有 '+(state[item]??0)));
      grid.append(g);
    }
    gifts.append(grid);card.append(gifts);
    if(notice)card.append(element('p',notice,'roam-notice'));
    const done=button('合上','partner-btn-bronze partner-bond-done',hideModal);
    card.append(done);
  }
  function showSearch(){
    const card=showModal('');
    overlay.classList.add('partner-modal-full');
    card.classList.add('partner-modal-atlas');
    const head=element('div',null,'roam-atlas-top-bar');
    const ticket=element('strong','拜访帖 ×'+state.tickets,'roam-ticket');
    ticket.prepend(roamImage('mat-ticket.png'));
    const right=element('div',null,'roam-heading-tools');
    right.append(ticket,button('×','roam-close-card',hideModal));
    head.append(element('h3','青云山河访仙图'),right);
    card.replaceChildren(
      makeRoamAtlas(state,trainingRules.partnerRegion(selected)?.id,id=>go(trainingRules.roamRegions[id]),{
        header:head,
        visit:id=>{
          const request=action('','visitPartner','partner-btn-jade',false,id);
          hideModal();request.click();
        }
      }));
  }
  function actions(isOwned,unlocked,allows,canRecruit){
    const s=state,id=selected,row=element('div',null,'partner-actions');
    const bronze='partner-btn-bronze',jade='partner-btn-jade';
    const cost=trainingRules.partnerLessonCost(s,id),region=trainingRules.partnerRegion(id);
    if(prompt){
      if(isOwned&&allows('ally')&&unlocked.companionSetup)
        row.append(action(s.ally===id?'休整待命':'同行出战','ally',bronze,false,s.ally===id?'':id));
      if(isOwned&&allows('teach')&&unlocked.companionTraining&&cost&&!trainingRules.partnerRank(s,id))
        row.append(action('心得指点 · '+cost+'份','teach',jade,s.pages<cost,id));
      else if(canRecruit&&id!=='adept')row.append(action('寻访同门 · 1帖','recruit',jade,!s.tickets));
      return row;
    }
    if(isOwned){
      row.append(action(s.ally===id?'休整待命':'同行出战','ally',bronze,false,s.ally===id?'':id));
      if(cost&&unlocked.companionTraining&&s.pages>=cost&&(trainingRules.partnerRank(s,id)===0||trainingRules.bondInfo(s,id).tier>=3))
        row.append(action('心得指点 · '+cost+'份','teach',jade,false,id));
      else if(region&&canDeepen(id)&&s.tickets>0)
        row.append(trainingRules.canVisitPartner(s,id)?action('持帖论道 · 1帖','visitPartner',jade,false,id):
          button('持帖论道 · 1帖',jade,()=>showDetails(id,'同门论道','完成该同门的探索前置后即可持帖论道。')));
      else {
        const note=id==='adept'?'旧渡护道同门':trainingRules.partnerRank(s,id)===2?'星级已臻三星圆满':
          !cost?'晋升内门后可升 3 星':trainingRules.partnerRank(s,id)===1&&trainingRules.bondInfo(s,id).tier<3?'情谊达「相知同修」后可升 3 星':
          !unlocked.companionTraining?'完成首轮巡灯后开放心得指点。':
          '伙伴心得不足。可通过历练与宗务获取心得，或完成本域游历后持拜访帖论道。';
        const bondGate=note.startsWith('情谊');
        row.append(button(bondGate?'情谊未足 · 查看':cost?'心得指点 · '+cost+'份':note,jade,()=>bondGate?showBond(id,note):showDetails(id,'同门论道',note)));
      }
    }else{
      row.append(button(region?'前往游历':'主线结识',bronze,()=>region?go(region):showDetails(id)));
      row.append(trainingRules.canVisitPartner(s,id)&&s.tickets>0?action('持帖拜访 · 1帖','visitPartner',jade,false,id):
        button('结识详情',jade,()=>showDetails(id)));
    }
    return row;
  }
  function render(){
    closeButton.disabled=busy;
    motion.hidden=!!prompt||tab==='sect';
    if(closeButton.textContent==='×')delete closeButton.dataset.mode;
    else closeButton.dataset.mode='text';
    nav.hidden=!!prompt;
    for(const button of nav.children){
      button.disabled=busy||!state;
      button.setAttribute('aria-pressed',String(button.dataset.partnerTab===tab));
    }
    wallet.replaceChildren();
    body.replaceChildren();
    if(!state)return;
    const s=state;
    wallet.append(sheetChip('ticket','拜访帖',s.tickets),sheetChip('pages','伙伴心得',s.pages));
    if(tab==='sect'){renderSect();return;}

    const unlocked=trainingRules.unlocks(s);
    const allows=key=>!prompt||prompt.items?.includes(key);
    const ownedIds=ids.filter(owns);
    const visibleIds=prompt?.items?ids.filter(id=>{
      if(id==='adept')return allows('adept')&&ownedIds.includes(id);
      return s.recruit?id===s.recruit&&(allows('recruited')||allows('recruit')):allows('recruit')&&(id==='blade'||id==='ward');
    }):ids;
    const offeredIds=visibleIds.length?visibleIds:ids.filter(id=>['adept','blade','ward'].includes(id));
    if(!offeredIds.includes(selected)){
      const preferred=prompt?.items?s.recruit||'ward':s.ally;
      selected=offeredIds.find(id=>id===preferred)
        ??ownedIds.find(id=>offeredIds.includes(id))??offeredIds.find(id=>id==='ward')??offeredIds[0];
    }

    const info=meta[selected],isOwned=ownedIds.includes(selected);
    const canRecruit=allows('recruit')&&unlocked.partners&&!s.recruit;
    const deck=element('div',null,'partner-deck');
    deck.append(roster(offeredIds),skillScroll(info,isOwned),actions(isOwned,unlocked,allows,canRecruit));
    body.append(showcase(info,isOwned),deck);
  }
  function close(proceed){
    if(busy)return;
    session++;hideModal();panel.close();
    const done=after;after=null;
    if(proceed)done?.();
  }
  closeButton.onclick=()=>close(true);
  panel.addEventListener('cancel',event=>{event.preventDefault();if(!overlay.hidden)hideModal();else close(false);});
  for(const button of nav.children)button.onclick=()=>{tab=button.dataset.partnerTab;status.textContent='';render();};
  async function open(done=null,context=null){
    if(panel.open)return;
    const token=++session;
    after=done;prompt=context;tab='companions';state=null;selected=null;rosterOffset=0;
    heading.textContent=prompt?.title??'同行 · 宗门';
    closeButton.textContent=prompt?.continueText??(done?'进入战斗':prompt?'返回舆图':'×');
    closeButton.setAttribute('aria-label',closeButton.textContent==='×'?'关闭同行':closeButton.textContent);
    status.textContent='正在读取…';render();panel.showModal();
    try{
      const saved=await access();
      if(token!==session)return;
      state=saved;status.textContent='';render();
    }catch(error){if(token===session)status.textContent=error.message;}
  }
  return {open:()=>open(),openPrompt:(done,context)=>open(done,context??{})};
}
