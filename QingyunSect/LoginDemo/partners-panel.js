function makePartnersPanel(access,onState){
  const panel=document.getElementById('partners-panel'),body=panel.querySelector('.partner-content');
  const status=panel.querySelector('output'),nav=panel.querySelector('nav'),heading=panel.querySelector('h2');
  const closeButton=panel.querySelector('header button:not(.partner-motion)');
  let state,tab,prompt,after,busy=false,session=0,selected,rosterOffset=0;
  const meta={
    adept:{
      name:'沈砚舟',role:'护持',skillName:'镇关玄阵',skillIcon:'ui-art/partner-skill-adept.png',
      effect:()=>'每战首次受击凝阵抵消 3 点伤害。',
      owned:s=>s.claimed.includes('ferry')&&s.gateRoute!=='hidden',
      lockDetail:s=>s.gateRoute==='hidden'?'隐渡盟约路线下暂驻旧渡，不随行出战。':'第一章旧渡接应药舟后结识同行。'
    },
    blade:{
      name:'顾长风',role:'截击',skillName:'惊鸿截剑',skillIcon:'ui-art/partner-skill-blade.png',
      effect:charges=>'每战拦下前 '+charges+' 次雾鸢俯冲。',
      owned:s=>s.recruit==='blade',
      lockDetail:s=>!s.recruit?'执外院招募帖寻访同门时可结识，结识后自动同行。':'本次外院寻访已与护阵弟子结契同行。'
    },
    ward:{
      name:'陆怀山',role:'护持',skillName:'玄甲镇岳',skillIcon:'ui-art/partner-skill-ward.png',
      effect:charges=>'每战前'+charges+'次受击各减伤5点。',
      owned:s=>s.recruit==='ward',
      lockDetail:s=>!s.recruit?'执外院招募帖寻访同门时可结识，结识后自动同行。':'本次外院寻访已与巡山剑修结契同行。'
    },
    healer:{
      name:'苏白芷',identity:'青衣药修',role:'疗愈',skillName:'玉露回春',skillIcon:'ui-art/herb-lotus.png',
      effect:()=>'主角气血首次低于一半时，回复气血。'
    },
    rune:{
      name:'裴照野',identity:'赤符弟子',role:'符法',skillName:'丹书引焰',skillIcon:'ui-art/compose-array.png',
      effect:()=>'主角首次命中时，为受击者附加灼烧。'
    },
    seer:{
      name:'叶星澜',identity:'观星仙子',role:'观星',skillName:'星河护命',skillIcon:'ui-art/mat-starstone.png',
      effect:()=>'主角首次受到致命伤害时，保留一点气血。'
    },
    bell:{
      name:'唐小棠',identity:'摇铃师妹',role:'清心',skillName:'双铃清音',skillIcon:'ui-art/gear-pendant.png',
      effect:()=>'铃声响起，解除主角本场首次受到的沉默。'
    },
    rabbit:{
      name:'林小满',identity:'灵兔师妹',role:'疗愈',skillName:'玉兔衔草',skillIcon:'ui-art/herb-crimson.png',
      effect:()=>'每波结束时，玉兔衔来灵草，为主角恢复气血。'
    },
    lantern:{
      name:'许秋禾',identity:'执灯师妹',role:'照影',skillName:'枫灯照雾',skillIcon:'ui-art/mat-orb.png',
      effect:()=>'每波首次出招时，灯火照破迷雾，提高命中率。'
    }
  };
  const ids=Object.keys(meta);
  const identity=id=>meta[id].identity??trainingRules.companions[id];
  const owns=id=>meta[id].owned?.(state)??false;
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
    return 1+(id===state.recruit?state.allyRank:0);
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
          selected=state.recruit;
          reward=[meta[selected].name+' · 结契同行','gold'];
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
  function showcase(info,isOwned,canRecruit,showRecruit){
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
    const portrait=info.owned?image('ui-art/companion-'+selected+'.png','partner-standee'):element('span',null,'partner-standee');
    stage.append(element('span',null,'partner-halo'),portrait,element('span',null,'partner-glow'),element('span',null,'partner-sparks'),plaque);
    if(showRecruit){
      const canSpend=canRecruit&&s.tickets&&info.owned;
      const talisman=canSpend?action(null,'recruit','partner-talisman'):element('button',null,'partner-talisman');
      talisman.type='button';talisman.disabled=busy;
      talisman.append(element('span','寻访同门'));
      if(canRecruit&&!info.owned){
        talisman.onclick=()=>{
          selected='ward';rosterOffset=0;render();
          status.textContent='本次寻访可结识巡山剑修或护阵弟子，消耗 1 张招募帖。';
        };
      }else if(!canSpend){
        const reason=s.recruit?'已与'+meta[s.recruit].name+'结契，本次外院寻访已完成。':'寻访同门需要 1 张招募帖。';
        talisman.title=reason;
        talisman.onclick=()=>{status.textContent=status.textContent===reason?'':reason;};
      }else talisman.title='消耗 1 张招募帖，结识巡山剑修或护阵弟子';
      stage.append(talisman);
    }else stage.append(element('span',prompt?'同行伙伴':'待开放','partner-talisman'));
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
        body.querySelector('[data-companion="'+id+'"]')?.focus({preventScroll:true});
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
      caption=!info.owned?'暂未开放':selected==='adept'?'剧情结识':!s.recruit?'寻访后解锁':'同门图鉴';
    }else if(selected==='adept'){
      stars='★';caption='旧渡常驻护持';
    }else if(!s.allyRank){
      stars='★★☆';caption='升星后 2 次/战';
    }else if(s.allyRank===1){
      caption=s.claimed.includes('innerEntered')?'升星后 3 次/战':'入内门可升3星';
    }
    next.append(element('span',isOwned?'下一阶预览':'结识方式','partner-pill-tag'));
    if(isOwned)next.append(element('div',stars,'partner-next-stars'));
    next.append(element('small',caption));
    scroll.append(selected==='ward'?element('span',null,'partner-skill-emblem'):image(info.skillIcon,'partner-skill-emblem'),main,next);
    return scroll;
  }
  function actions(isOwned,unlocked,allows,canRecruit){
    const s=state,row=element('div',null,'partner-actions');
    const bronze='partner-btn-bronze',jade='partner-btn-jade';
    function disabledAction(label,style){
      const button=element('button',label,style);
      button.type='button';button.disabled=true;row.append(button);
    }
    if(isOwned){
      if(allows('ally')&&unlocked.companionSetup){
        const active=s.ally===selected;
        row.append(action(active?'休整待命':'同行出战','ally',bronze,false,active?'':selected));
      }else if(!unlocked.companionSetup&&!prompt)disabledAction('首募后可切换',bronze);
      const cost=selected===s.recruit?trainingRules.lessonCost(s):0;
      if(allows('teach')&&unlocked.companionTraining&&cost&&(!prompt||!s.allyRank)){
        row.append(action('心得指点 · '+cost+'份','teach',jade,s.pages<cost));
      }else if(canRecruit){
        row.append(action('寻访同门 · 1帖','recruit',jade,!s.tickets));
      }else if(!prompt){
        disabledAction(selected==='adept'?'旧渡护道同门':s.allyRank>=2?'指点已圆满':
          !unlocked.companionTraining?'巡灯后开放指点':'入内门后精进',jade);
      }
    }else{
      if(!prompt)disabledAction('暂不可出战',bronze);
      if(canRecruit&&meta[selected].owned&&selected!=='adept'){
        row.append(action('寻访同门 · 1帖','recruit',jade,!s.tickets));
      }else if(!prompt){
        const button=element('button','结识详情',jade);
        button.type='button';button.disabled=busy;
        const detail=!meta[selected].owned?'这位同门暂供预览，尚未开放结识。':
          !unlocked.partners&&selected!=='adept'?'第二章领取外院招募帖后开放寻访。':meta[selected].lockDetail(s);
        button.onclick=()=>{status.textContent=status.textContent===detail?'':detail;};
        row.append(button);
      }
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
    wallet.append(sheetChip('ticket','招募帖',s.tickets),sheetChip('pages','伙伴心得',s.pages));
    if(tab==='sect'){renderSect();return;}

    const unlocked=trainingRules.unlocks(s);
    const allows=key=>!prompt||prompt.items?.includes(key);
    const ownedIds=ids.filter(owns);
    const visibleIds=prompt?.items?ids.filter(id=>meta[id].owned).filter(id=>{
      if(id==='adept')return allows('adept')&&ownedIds.includes(id);
      return s.recruit?id===s.recruit&&(allows('recruited')||allows('recruit')):allows('recruit');
    }):ids;
    const offeredIds=visibleIds.length?visibleIds:ids.filter(id=>meta[id].owned);
    if(!offeredIds.includes(selected)){
      const preferred=prompt?.items?s.recruit||'ward':s.ally;
      selected=offeredIds.find(id=>id===preferred)
        ??ownedIds.find(id=>offeredIds.includes(id))??offeredIds.find(id=>id==='ward')??offeredIds[0];
    }

    const info=meta[selected],isOwned=ownedIds.includes(selected);
    const showRecruit=allows('recruit')&&(unlocked.partners||!!s.recruit);
    const canRecruit=showRecruit&&unlocked.partners&&!s.recruit;
    const deck=element('div',null,'partner-deck');
    deck.append(roster(offeredIds),skillScroll(info,isOwned),actions(isOwned,unlocked,allows,canRecruit));
    body.append(showcase(info,isOwned,canRecruit,showRecruit),deck);
  }
  function close(proceed){
    if(busy)return;
    session++;panel.close();
    const done=after;after=null;
    if(proceed)done?.();
  }
  closeButton.onclick=()=>close(true);
  panel.addEventListener('cancel',event=>{event.preventDefault();close(false);});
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
