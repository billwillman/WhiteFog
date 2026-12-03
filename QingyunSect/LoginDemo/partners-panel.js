function makePartnersPanel(access,onState){
  const panel=document.getElementById('partners-panel'),body=panel.querySelector('.partner-content');
  const status=panel.querySelector('output'),nav=panel.querySelector('nav'),heading=panel.querySelector('h2');
  const closeButton=panel.querySelector('header button');
  let state,tab,prompt,after,busy=false,session=0,selected;
  const portraits={adept:'ui-art/companion-adept.png',blade:'ui-art/companion-blade.png',ward:'ui-art/companion-ward.png'};
  function element(tag,text,style){
    const el=document.createElement(tag);
    if(text)el.textContent=text;
    if(style)el.className=style;
    return el;
  }
  function action(label,key,pick,disabled=false){
    const button=element('button',label);button.type='button';button.disabled=disabled||busy;
    button.onclick=async()=>{
      if(busy)return;
      busy=true;status.textContent='正在保存…';render();
      try{state=await access(key,pick);onState(state);status.textContent='';}
      catch(error){status.textContent=error.message;}
      finally{busy=false;render();}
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
    banner.append(element('h3','青云宗晋升阶梯'),element('p','当前身份 · '+trainingRules.title(state)),ladder);body.append(banner);
    const features=element('div',null,'sect-features');
    for(const [name,detail] of [
      ['广纳门徒','从外院选拔与古道奇遇中招收剑、体、阵符各脉弟子'],
      ['剑坪传功','将主角已习得的专修绝学与富余藏书、残页传授门徒'],
      ['据点驻守','派弟子常驻旧渡、古道、云关，自动接管日常差事并修缮渡灯阵眼'],
      ['掌门宗令','统筹各脉产能，履行栖霞观公渡或伏阴宗隐渡盟约']
    ]){
      const feature=element('section');feature.append(element('h3',name),element('p',detail));features.append(feature);
    }
    body.append(features,element('p','当前阶段请先精进个人修为与内门差事，晋升青云宗长老后正式执掌一脉。'));
  }
  function showcase(id,preview){
    const stage=element('section',null,'partner-stage');
    stage.classList.toggle('partner-preview',preview);
    const art=element('img',null,'partner-standee');art.src=portraits[id];art.alt='';
    const plaque=element('div',null,'partner-plaque');
    plaque.append(element('h3',trainingRules.companions[id]),
      element('span',id==='blade'?'【截击】':'【护持】'));
    if(!preview){
      if(state.ally===id)plaque.append(element('strong','同行中','partner-active'));
      const rank=1+(id===state.recruit?state.allyRank:0);
      const stars=element('span','★'.repeat(rank),'partner-stars');stars.setAttribute('aria-label',rank+' 重');
      plaque.append(stars);
    }
    stage.append(art,plaque);return stage;
  }
  function render(){
    closeButton.disabled=busy;
    nav.hidden=!!prompt;
    for(const button of nav.children){
      button.disabled=busy||!state;
      button.setAttribute('aria-pressed',String(button.dataset.partnerTab===tab));
    }
    body.replaceChildren();
    if(!state)return;
    if(tab==='sect'){renderSect();return;}
    const s=state,unlocked=trainingRules.unlocks(s),has=key=>s.claimed.includes(key);
    const allows=key=>!prompt||prompt.items?.includes(key);
    const owned=[...(has('ferry')&&s.gateRoute!=='hidden'?['adept']:[]),...(s.recruit?[s.recruit]:[])];
    if(!owned.includes(selected))selected=owned.find(id=>id===s.ally)??owned[0];
    if(!prompt)body.append(showcase(selected??'adept',!unlocked.partners||!selected));
    const wallet=element('div',null,'partner-wallet');
    wallet.append(sheetChip('ticket','招募帖',s.tickets),sheetChip('pages','伙伴心得',s.pages));body.append(wallet);
    if(!unlocked.partners){
      body.append(element('p','第二章「云路上的灯」领取外院招募帖后，可在此寻访同门结伴同行。'+
        (has('ferry')?' 守关阵修已在旧渡结识。':''),'partner-hint'));return;
    }
    if(!prompt&&owned.length){
      const roster=element('div',null,'partner-roster');roster.setAttribute('role','group');roster.setAttribute('aria-label','选择同行弟子');
      for(const id of owned){
        const pick=element('button',null,'partner-pick');pick.type='button';pick.disabled=busy;pick.dataset.companion=id;
        const portrait=element('img');portrait.src=portraits[id];portrait.alt='';
        pick.setAttribute('aria-pressed',String(id===selected));
        pick.append(portrait,element('span',trainingRules.companions[id]));
        pick.onclick=()=>{selected=id;render();body.querySelector('[data-companion="'+id+'"]')?.focus({preventScroll:true});};
        roster.append(pick);
      }
      body.append(roster);
    }
    if(allows('recruit')&&(s.tickets>0||!s.recruit)){
      const recruit=element('section',null,'partner-card');
      recruit.append(element('h3','寻访同门'),element('p','用帖可结识巡山剑修或护阵弟子，首次结识后自动同行。'),
        action('用帖招募','recruit',null,!s.tickets||!!s.recruit));
      body.append(recruit);
    }
    for(const id of prompt?owned:owned.filter(id=>id===selected)){
      const recruited=id===s.recruit,charges=1+(recruited?s.allyRank:0);
      if(!allows(recruited?'recruited':'adept'))continue;
      const card=element('section',null,'partner-card'),portrait=element('img',null,'partner-portrait');
      portrait.src=portraits[id];portrait.alt='';
      const effect=id==='blade'?'每战拦下前 '+charges+' 次雾鸢俯冲。':
        id==='ward'?'每战前 '+charges+' 次受击各抵消 5 点伤害。':'每战首次受击抵消 3 点伤害。';
      if(prompt)card.append(portrait);
      card.append(element('h3',trainingRules.companions[id]),
        element('small',(id==='blade'?'截击':'护持')+(s.ally===id?' · 同行中':'')),element('p',effect));
      if(allows('ally')&&unlocked.companionSetup)
        card.append(action(s.ally===id?'休整':'设为同行','ally',s.ally===id?'':id));
      const cost=trainingRules.lessonCost(s);
      if(allows('teach')&&recruited&&unlocked.companionTraining&&cost&&(!prompt||!s.allyRank))
        card.append(action('心得指点 · '+cost+' 份','teach',null,s.pages<cost));
      body.append(card);
    }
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
