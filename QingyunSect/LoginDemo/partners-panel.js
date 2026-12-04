function makePartnersPanel(access,onState){
  const panel=document.getElementById('partners-panel'),body=panel.querySelector('.partner-content');
  const status=panel.querySelector('output'),nav=panel.querySelector('nav'),heading=panel.querySelector('h2');
  const closeButton=panel.querySelector('header button');
  let state,tab,prompt,after,busy=false,session=0,selected;
  const meta={
    adept:{
      role:'护持',skillName:'镇关玄阵',skillIcon:'ui-art/partner-skill-adept.png',
      effect:()=>'每战首次受击凝阵抵消 3 点伤害。',
      owned:s=>s.claimed.includes('ferry')&&s.gateRoute!=='hidden',
      lockTag:s=>s.gateRoute==='hidden'?'隐渡暂别':'旧渡结识',
      lockDetail:s=>s.gateRoute==='hidden'?'隐渡盟约路线下暂驻旧渡，不随行出战。':'第一章旧渡接应药舟后结识同行。'
    },
    blade:{
      role:'截击',skillName:'惊鸿截剑',skillIcon:'ui-art/partner-skill-blade.png',
      effect:charges=>'每战拦下前 '+charges+' 次雾鸢俯冲。',
      owned:s=>s.recruit==='blade',
      lockTag:s=>!s.recruit?'待寻访':'外院同门',
      lockDetail:s=>!s.recruit?'执外院招募帖寻访同门时可结识，结识后自动同行。':'本次外院寻访已与护阵弟子结契同行。'
    },
    ward:{
      role:'护持',skillName:'玄甲镇岳',skillIcon:'ui-art/partner-skill-ward.png',
      effect:charges=>'每战前 '+charges+' 次受击各抵消 5 点伤害。',
      owned:s=>s.recruit==='ward',
      lockTag:s=>!s.recruit?'待寻访':'外院同门',
      lockDetail:s=>!s.recruit?'执外院招募帖寻访同门时可结识，结识后自动同行。':'本次外院寻访已与巡山剑修结契同行。'
    }
  };
  const ids=Object.keys(meta);
  const wallet=panel.querySelector('.partner-header-wallet')??element('div',null,'partner-header-wallet');
  closeButton.before(wallet);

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
          reward=[trainingRules.companions[selected]+' · 结契同行','gold'];
        }
        if(key==='teach')reward=[trainingRules.companions[selected]+' · 晋升 '+companionRank(selected)+' 星','breakthrough'];
        onState(state);status.textContent='';
      }catch(error){status.textContent=error.message;}
      finally{busy=false;render();}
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
    const s=state,active=s.ally===selected;
    const stage=element('section',null,'partner-stage');
    stage.classList.toggle('partner-preview',!isOwned);
    const veil=element('span',null,'partner-mist-veil');
    veil.setAttribute('aria-hidden','true');
    const plaque=element('div',null,'partner-plaque');
    const badge=element('strong',active?'同行中':isOwned?'已结识':info.lockTag(s),'partner-active');
    badge.dataset.state=active?'active':isOwned?'owned':'locked';
    const rank=companionRank(selected);
    const stars=element('span',isOwned?'★'.repeat(rank):'☆','partner-stars');
    if(isOwned)stars.setAttribute('aria-label',rank+' 重');
    plaque.append(element('h3',trainingRules.companions[selected]),element('span','【'+info.role+'】'),badge,stars);
    stage.append(image('ui-art/partner-pedestal.png','partner-pedestal'),
      image('ui-art/companion-'+selected+'.png','partner-standee'),veil,plaque);
    if(showRecruit){
      const talisman=action(null,'recruit','partner-talisman',!canRecruit||!s.tickets);
      talisman.append(element('span','寻访同门'),element('small',s.recruit?'已结契':s.tickets?'可寻访':'缺帖'));
      if(s.recruit){
        talisman.dataset.settled='true';
        talisman.title='已完成外院同门寻访';
      }
      if(canRecruit&&s.tickets>0&&!busy)talisman.dataset.ready='true';
      stage.append(talisman);
    }
    return stage;
  }
  function roster(visibleIds){
    const s=state,group=element('div',null,'partner-roster');
    group.setAttribute('role','group');group.setAttribute('aria-label','选择同行弟子');
    for(const id of visibleIds){
      const info=meta[id],owned=info.owned(s),pick=element('button',null,'partner-pick');
      pick.type='button';pick.disabled=busy;pick.dataset.companion=id;
      pick.setAttribute('aria-pressed',String(id===selected));
      const caption=element('span',null,'partner-pick-caption');
      caption.append(element('strong',trainingRules.companions[id]),
        owned?element('small','★'.repeat(companionRank(id)),'partner-pick-stars'):
          element('small',info.lockTag(s),'partner-pick-lock'));
      pick.append(image('ui-art/companion-'+id+'.png'),caption);
      if(s.ally===id)pick.append(element('em','同行中','partner-pick-tag'));
      pick.onclick=()=>{
        selected=id;render();
        body.querySelector('[data-companion="'+id+'"]')?.focus({preventScroll:true});
      };
      group.append(pick);
    }
    return group;
  }
  function skillScroll(info,isOwned,unlocked){
    const s=state,scroll=element('section',null,'partner-skill-scroll');
    const main=element('div',null,'partner-skill-main'),next=element('div',null,'partner-skill-next');
    main.append(element('span','天赋技能','partner-pill-tag'),element('h3',info.skillName),
      element('p',info.effect(isOwned?companionRank(selected):1)));
    if(!isOwned)main.append(element('small',!unlocked.partners?'第二章领取外院招募帖后开放寻访':info.lockDetail(s),'partner-acquire-note'));
    let stars='★★★',caption='已臻圆满';
    if(!isOwned){
      stars='★☆☆';
      caption=selected==='adept'?'剧情结识':!s.recruit?'寻访后解锁':'同门图鉴';
    }else if(selected==='adept'){
      stars='★';caption='旧渡常驻护持';
    }else if(!s.allyRank){
      stars='★★☆';caption='升星后 2 次/战';
    }else if(s.allyRank===1){
      caption=s.claimed.includes('innerEntered')?'升星后 3 次/战':'入内门可升3星';
    }
    next.append(element('span','下一阶预览','partner-pill-tag'),element('div',stars,'partner-next-stars'),element('small',caption));
    scroll.append(image(info.skillIcon,'partner-skill-emblem'),main,next);
    return scroll;
  }
  function actions(isOwned,ownedIds,unlocked,allows,canRecruit){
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
    }else if(!unlocked.partners){
      disabledAction('第二章「云路上的灯」领帖后寻访',bronze);
    }else if(canRecruit&&selected!=='adept'){
      row.append(action('执帖寻访同门 · 消耗招募帖 ×1','recruit',jade,!s.tickets));
    }else{
      const current=ownedIds.find(id=>id===s.ally)??ownedIds[0];
      const button=element('button','查看当前同行伙伴',bronze);
      button.type='button';button.disabled=busy||!current;
      button.onclick=()=>{selected=current;render();};
      row.append(button);
    }
    return row;
  }
  function render(){
    closeButton.disabled=busy;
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
    const ownedIds=ids.filter(id=>meta[id].owned(s));
    const visibleIds=prompt?.items?ids.filter(id=>{
      if(id==='adept')return allows('adept')&&ownedIds.includes(id);
      return s.recruit?id===s.recruit&&allows('recruited'):allows('recruit');
    }):ids;
    const offeredIds=visibleIds.length?visibleIds:ids;
    if(!offeredIds.includes(selected)){
      const preferred=prompt?.items?s.recruit||'ward':s.ally;
      selected=offeredIds.find(id=>id===preferred)
        ??ownedIds.find(id=>offeredIds.includes(id))??offeredIds.find(id=>id==='ward')??offeredIds[0];
    }

    const info=meta[selected],isOwned=ownedIds.includes(selected);
    const showRecruit=allows('recruit')&&(unlocked.partners||!!s.recruit);
    const canRecruit=showRecruit&&unlocked.partners&&!s.recruit;
    const deck=element('div',null,'partner-deck');
    deck.append(roster(offeredIds),skillScroll(info,isOwned,unlocked),actions(isOwned,ownedIds.filter(id=>offeredIds.includes(id)),unlocked,allows,canRecruit));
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
    after=done;prompt=context;tab='companions';state=null;selected=null;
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
