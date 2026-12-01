function makeTrainingPanel(access,onPractice,onState,onTrial,onStoryChoice){
  const panel=document.getElementById('training-panel'),content=document.getElementById('training-content');
  const status=document.getElementById('training-status'),close=document.getElementById('training-close'),title=document.getElementById('training-title');
  const materials=document.getElementById('training-materials'),nav=panel.querySelector('nav');
  const samples=new Map();
  const tabs={practice:'修行',partners:'伙伴',gear:'装备',paths:'主修'};
  let tab='practice',state,busy=false,version=0,after=null,timer=0,prompt=null,promptTab,gearPick;
  const allowsItem=id=>!prompt||prompt.items?.includes(id);
  function allowsTab(key,unlocked){
    return unlocked[key]&&(!prompt||key===promptTab);
  }
  function button(text,run,disabled=false){
    const el=document.createElement('button');el.type='button';el.textContent=text;el.disabled=disabled;
    el.addEventListener('click',run);return el;
  }
  function row(title,description,buttons=[]){
    const article=document.createElement('section'),name=document.createElement('h3'),detail=document.createElement('p');
    name.textContent=title;detail.textContent=description;article.append(name,detail);
    if(buttons.length){const controls=document.createElement('div');controls.append(...buttons);article.append(controls);}
    content.append(article);return article;
  }
  function action(text,key,pick,disabled){
    const el=button(text,async()=>{
      if(busy)return;busy=true;status.textContent='正在保存…';
      panel.setAttribute('aria-busy','true');close.disabled=true;
      for(const control of content.querySelectorAll('button'))control.disabled=true;
      let saved=false;
      try{state=await access(key,pick);onState(state);status.textContent=state.martial?.receipt?.cultivation?idleReceipt(state.martial.receipt):'';saved=true;}
      catch(error){status.textContent=error.message;}
      finally{busy=false;close.disabled=false;panel.removeAttribute('aria-busy');if(panel.open)render();}
      if(saved&&(key==='borrowPath'||key==='choosePath'||key==='chooseGate')){dismiss(false);onStoryChoice(key);}
    },disabled||busy);
    el.dataset.action=key;
    if(pick!=null)el.dataset.value=String(pick);
    return el;
  }
  function idleReceipt(receipt){
    return '已领取 '+receipt.cultivation+' 修为、'+receipt.books+' 本武学书、'+receipt.orbs+' 颗武学经验珠';
  }
  function renderEquipment(items,s){
    const equipped=s.bead?'bead':s.mirrorEquipped?'mirror':null;
    const selected=items.find(item=>item.id===gearPick)??items.find(item=>item.id===equipped)??items[0];
    gearPick=selected?.id;
    materials.hidden=true;
    function element(tag,cls,text){
      const node=document.createElement(tag);node.className=cls;
      if(text!==undefined)node.textContent=text;
      return node;
    }
    if(!selected){content.append(element('p','gear-empty','尚未获得装备。'));return;}
    const art=id=>{
      const image=new Image();image.src='equipment-art/'+id+'.webp';image.alt='';image.draggable=false;return image;
    };
    const isTreasure=id=>id==='mirror'||id==='bead';
    function stateOf(id){
      if(id==='sword')return s.swordRank?'已温养 · '+s.swordRank+' 重':'已装备';
      if(id==='rune')return s.rune?'已刻印':'未刻印';
      const worn=id===equipped?'已佩戴':'未佩戴';
      return (id==='bead'?s.beadRank:s.mirrorRank)?worn+' · 已温养':worn;
    }
    function pick(item,focus){
      gearPick=item.id;render();
      content.querySelector(focus)?.focus({preventScroll:true});
    }
    const hero=element('div','gear-showcase');
    const portrait=element('div','gear-portrait');portrait.setAttribute('aria-hidden','true');
    const slots=element('div','gear-slots');slots.setAttribute('role','group');slots.setAttribute('aria-label','已装备槽位');
    for(const [id,label,active,options] of [
      ['sword','兵器',s.claimed.includes('delivery')?'sword':null,items.filter(item=>item.id==='sword')],
      ['treasure','法宝',equipped,items.filter(item=>isTreasure(item.id))],
      ['rune','铭纹',s.rune?'rune':null,items.filter(item=>item.id==='rune')]
    ]){
      if(!options.length)continue;
      const worn=options.find(item=>item.id===active),item=worn??options[0];
      const slot=button('',()=>pick(item,'[data-gear-slot="'+id+'"]'),busy);slot.className='gear-slot';
      slot.dataset.gearSlot=id;slot.setAttribute('aria-pressed',String(options.includes(selected)));
      const icon=element('span','gear-icon');icon.setAttribute('aria-hidden','true');
      if(worn){icon.dataset.item=worn.id;icon.append(art(worn.id));}else icon.textContent='◇';
      const caption=element('span','gear-slot-caption');caption.append(element('small','',label),element('strong','',worn?.name??'空位'));
      slot.append(icon,caption);slots.append(slot);
    }
    hero.append(portrait,slots);
    const detail=element('div','gear-detail');
    const itemHeader=element('div','gear-detail-top'),itemArt=element('span','gear-detail-icon');
    itemArt.append(art(selected.id));
    const itemName=element('div','gear-item-heading');
    itemName.append(element('h3','gear-name',selected.name),element('span','gear-state',stateOf(selected.id)));
    itemHeader.append(itemArt,itemName);
    detail.append(itemHeader,element('p','gear-effect',selected.detail));
    if(equipped&&selected.id!==equipped&&isTreasure(selected.id)){
      const worn=items.find(item=>item.id===equipped);
      if(worn)detail.append(element('p','gear-replacement','佩戴后将替换'+worn.name+'。'));
    }
    if(selected.controls.length){
      const actions=element('div','gear-actions');
      const primary=selected.controls.find(control=>control.dataset.value==='true')??
        selected.controls.find(control=>control.dataset.value!=='false');
      if(primary)primary.classList.add('gear-primary');
      actions.append(...selected.controls);detail.append(actions);
    }
    const wallet=element('div','gear-wallet');
    wallet.append(element('span','gear-currency','灵砂 '+s.sand));
    if(s.claimed.includes('delivery'))wallet.append(element('span','gear-currency','云髓 '+s.marrow));
    detail.append(wallet);
    const shelf=element('div','gear-collection'),heading=element('h4','gear-heading','选择装备');
    const picks=element('div','gear-picks');
    picks.setAttribute('role','group');picks.setAttribute('aria-label','选择随身装备');
    for(const item of items){
      const select=button('',()=>pick(item,'.gear-picks [aria-pressed="true"]'),busy);
      select.dataset.item=item.id;select.setAttribute('aria-pressed',String(item===selected));
      select.setAttribute('aria-label',item.name+'，'+stateOf(item.id));
      const tile=element('span','gear-tile');tile.append(art(item.id));
      select.append(tile,element('span','gear-item-name',item.name));
      picks.append(select);
    }
    shelf.append(heading,picks);content.append(hero,shelf,detail);
  }
  function render(){
    const s=state,has=key=>s.claimed.includes(key),unlocked=trainingRules.unlocks(s);
    const balances={cultivation:'修为 '+s.cultivation,pages:'伙伴心得 '+s.pages,orbs:s.martial?'一品武学经验珠 '+s.martial.orbs:''};
    if(unlocked.gear)balances.sand='灵砂 '+s.sand;
    if(has('delivery'))balances.marrow='云髓 '+s.marrow;
    materials.textContent=(prompt?prompt.materials??[]:tab==='gear'?['sand','marrow']:Object.keys(balances)).map(key=>balances[key]).filter(Boolean).join('　');
    materials.hidden=!materials.textContent;
    for(const el of nav.children){
      el.hidden=!allowsTab(el.dataset.tab,unlocked);
      el.setAttribute('aria-pressed',String(el.dataset.tab===tab));
    }
    nav.hidden=!!prompt;
    panel.classList.toggle('equipment-view',tab==='gear'&&!prompt);
    title.textContent=prompt?.title??(tab==='gear'?'装备':'外院修行');
    content.replaceChildren();
    if(tab==='practice'){
      if(allowsItem('realm')&&(s.realm>1||has('lampsDone'))){
        const current=trainingRules.realmInfo(s),next=trainingRules.breakthrough(s);
        const details='气血上限 +'+current.hp+'，攻击 +'+current.attack+'。';
        const condition=next?(next.open?'消耗 '+next.cost+' 修为可晋入'+next.name+'。':'晋入'+next.name+'前，先'+next.requirement+'。'):'';
        const label=s.realm===1?'突破二层':'突破至'+next?.name;
        row(current.name,details+condition,next?.open?[action(label,'breakthrough',null,s.cultivation<next.cost)]:[]);
      }
      if(allowsItem('meditate')&&has('outerCourt')){
        const n=trainingRules.meditation(s,Date.now());
        row('外院静修','每分钟积 1 修为，最多暂存 60 点。',[action('领取 '+n+' 修为','meditate',null,!n)]);
      }
      if(!prompt&&s.martial?.idle){
        const {tier,ticks}=s.martial.idle;
        row('章节挂机',tier.stage+' 档 · 每 '+skillInventory.config.idleSeconds+' 秒得 '+tier.cultivation+' 修为、'+
          tier.books+' 本武学书和 '+tier.orbs+' 颗经验珠。最多存 '+skillInventory.config.idleLimit+' 份。',
          [action('领取挂机所得（'+ticks+' 份）','claimBooks',null,!ticks)]);
      }
      if(allowsItem('breath'))row('行气诀'+(s.breath?' · 第一重':''),s.breath?'受冲击后 0.35 秒可再次出招。':'受冲击后需 1 秒稳住剑身。参悟可缩短到 0.35 秒。',
        !s.breath?[action('用 1 颗一品经验珠参悟','breath',null,!(s.martial?.orbs>0))]:[]);
      if(!allowsItem('yard'))return;
      const trial=(label,baseline)=>button(label,()=>{dismiss(false);onPractice(baseline);});
      const buttons=[trial('试打木人',false)];
      if(s.swordRank||s.breath){
        const label=s.swordRank?(s.breath?'未温养、未参悟':'未温养'):'未参悟';
        buttons.push(trial('对照'+label,true));
      }
      const results=[...samples.values()].map(s=>s.label+'（攻击 '+s.attack+'）受冲击后 '+s.secondsToCast.toFixed(2)+' 秒出招，首击扣血 '+Number(s.damage.toFixed(2)));
      row('剑坪试招',results.length?results.join('；'):'同一具木人、同一股云流，记录实际出招时间和首击扣血。',buttons);
    }else if(tab==='paths'){
      const selected=s.mainPath||s.borrowedPath;
      const canTrial=allowsItem('pathTrial')&&trainingRules.canStartPathTrial(s);
      // Older saves can have two passed trials without a recorded delivery choice.
      const canBorrow=allowsItem('borrowPath')&&!selected&&!s.deliveryCleared;
      if(canTrial){
        const guidance=document.createElement('p');
        guidance.textContent='试修通过后，你会带这门法门出山送药，回宗后拜入对应师门。';
        content.append(guidance);
      }
      if(prompt&&canBorrow&&s.triedPaths.length>1)title.textContent='选择出山法门';
      for(const [id,path] of Object.entries(trainingRules.paths)){
        if(selected&&selected!==id)continue;
        const passed=s.triedPaths.includes(id),chosen=s.mainPath===id;
        const controls=[];
        if(canTrial){
          const trial=button('试修'+path.name,()=>{dismiss(false);onTrial(id);});
          trial.dataset.pathTrial=id;
          controls.push(trial);
        }
        if(passed&&allowsItem('choosePath')&&has('pathMentor')&&s.deliveryCleared&&!s.mainPath)
          controls.push(action('拜师，学'+path.art,'choosePath',id));
        else if(passed&&canBorrow)controls.push(action('借'+path.art+'出山','borrowPath',id));
        if(controls.length||(id===selected&&allowsItem('mainPath')))
          row(path.name+' · '+path.art+(chosen?'（已习得）':id===selected?'（出山法门）':passed?'（试修通过）':''),path.detail,controls);
      }
    }else if(tab==='partners'){
      if(!unlocked.companionSetup){
        if(allowsItem('recruit'))row('外院招募帖','用帖随机结识巡山剑修或护阵弟子，结识后自动同行。',[action('用帖招募（'+s.tickets+'）','recruit',null,!s.tickets)]);
        return;
      }
      const owned=[...(has('ferry')&&s.gateRoute!=='hidden'?['adept']:[]),...(s.recruit?[s.recruit]:[])];
      for(const id of owned){
        const recruited=id===s.recruit,charges=1+(recruited?s.allyRank:0);
        if(!allowsItem(recruited?'recruited':'adept'))continue;
        const note=id==='blade'?'每战拦下前 '+charges+' 次雾鸢俯冲。':id==='ward'?'每战前 '+charges+' 次受击为主角各挡 5 点伤害。':'每战首次受击为主角挡 3 点伤害。';
        const buttons=[];
        if(allowsItem('ally'))buttons.push(s.ally===id?action('休整','ally',''):action('设为同行','ally',id));
        const cost=trainingRules.lessonCost(s);
        const canTeach=allowsItem('teach')&&recruited&&unlocked.companionTraining&&cost&&(!prompt||!s.allyRank);
        if(canTeach)buttons.push(action('用 '+cost+' 份伙伴心得指点','teach',null,s.pages<cost));
        const entry=row(trainingRules.companions[id]+(s.ally===id?' · 同行':''),note+(canTeach?' 指点后每战多生效一次。':''),buttons);
        const portrait=new Image();portrait.src='battle-art/pet-'+id+'.webp';portrait.alt='';portrait.className='partner-portrait';entry.prepend(portrait);
      }
    }else if(tab==='gate'){
      if(allowsItem('gateRoute'))for(const [id,route] of Object.entries(trainingRules.gateRoutes)){
        row(route.name,route.note,s.gateRoute?[]:[action('交给'+route.name,'chooseGate',id)]);
      }
    }else if(tab==='gear'){
      const equipment=[];
      const addGear=(id,name,detail,controls,suffix='')=>{
        if(prompt)row(name+suffix,detail,controls);
        else equipment.push({id,name,detail,controls});
      };
      const gateArt=trainingRules.learnedGateArt(s);
      if(prompt&&gateArt&&allowsItem(gateArt.id))row(gateArt.name+' · 已学会',gateArt.detail+' 在战斗中移到上排生效。');
      if(allowsItem('mirror')&&has('mirrorReceived')){
        const controls=!s.mirrorEquipped||!prompt?[action(s.mirrorEquipped?'卸下':'佩戴','mirror',!s.mirrorEquipped)]:[];
        if(!prompt&&!s.mirrorRank)controls.push(action('用 1 灵砂温养照隙镜','polishMirror',null,!s.sand));
        addGear('mirror','照隙镜','每战首次遇到云盾时，先削去最多 '+trainingRules.mirrorStrength(s)+' 点护盾。与定风珠共用一个法宝位。',controls,s.mirrorEquipped?' · 已佩戴':'');
      }
      if(has('stoneRoad')){
        if(allowsItem('bead')){
          const buttons=[];
          if(!s.bead||!prompt)buttons.push(action(s.bead?'卸下':'佩戴','bead',!s.bead));
          if(allowsItem('polish')&&!s.beadRank)buttons.push(action('用 1 灵砂温养','polish',null,!s.sand));
          addGear('bead','定风珠','每战首次震地为每位在场队员抵消 '+(s.beadRank?9:5)+' 点伤害。',buttons,s.bead?' · 已佩戴':'');
        }
        for(const key of prompt?['guard','seal']:[]){
          const name=trainingRules.arts[key];
          if(!allowsItem(key)||(key==='seal'&&!has('rearRoad')))continue;
          row(name+' · 已学会', (key==='guard'?'每战首次震地，为主角额外抵消 5 点伤害。':'每战封住第一次雾鸢俯冲。')+'在战斗中拖到上排生效。');
        }
      }
      if(allowsItem('sword')&&has('delivery')){
        const cost=trainingRules.swordCost(s);
        const controls=cost&&(!prompt||!s.swordRank)?[action('用 '+cost+' 云髓温养','temper',null,s.marrow<cost)]:[];
        const rank=s.swordRank===1?' · 已温养':s.swordRank?' · 温养 '+s.swordRank+' 重':'';
        addGear('sword','本命飞剑',s.swordRank?'温养已提高 '+2*s.swordRank+' 点攻击，可去剑坪试剑。':'温养一次提高 2 点攻击。',controls,rank);
        if(!prompt&&s.realm===4&&s.swordRank){
          const runeCost=trainingRules.runeCost;
          addGear('rune','破势铭纹','每战首次攻击带盾目标时，额外削去最多 '+trainingRules.runeCut+' 点云盾。',
            s.rune?[]:[action('用 '+runeCost+' 云髓刻印','etchRune',null,s.marrow<runeCost)]);
        }
      }
      if(!prompt)renderEquipment(equipment,s);
    }
  }
  for(const [key,label] of Object.entries(tabs)){
    const el=button(label,()=>{if(!state||!allowsTab(key,trainingRules.unlocks(state)))return;tab=key;status.textContent='';render();});el.dataset.tab=key;el.hidden=true;nav.append(el);
  }
  function dismiss(proceed){
    if(busy)return;
    clearInterval(timer);version++;
    const done=after;after=null;panel.close();
    if(proceed&&done)done();
  }
  close.onclick=()=>dismiss(true);
  panel.addEventListener('cancel',event=>{event.preventDefault();dismiss(false);});
  async function open(section,done=null,context=null){
    if(panel.open)return;
    const request=++version;tab=promptTab=section;prompt=context;after=done;state=null;
    content.replaceChildren();materials.textContent='';materials.hidden=true;status.textContent='';
    title.textContent=prompt?.title??'外院修行';
    close.textContent=prompt?.continueText??(done?'进入战斗':'返回舆图');
    try{
      const s=await access();
      if(request!==version||!trainingRules.unlocks(s)[section])return;
      state=s;onState(s);render();panel.showModal();
      timer=setInterval(()=>{
        const claim=content.querySelector('[data-action="meditate"]');
        if(!state||busy)return;
        const now=Date.now(),idle=content.querySelector('[data-action="claimBooks"]');
        if(claim){
          const n=trainingRules.meditation(state,now);claim.textContent='领取 '+n+' 修为';claim.disabled=!n;
        }
        if(idle){
          const offer=state.martial.idle,{idleLimit,idleSeconds}=skillInventory.config;
          const added=now<offer.nextAt?0:1+Math.floor((now-offer.nextAt)/(idleSeconds*1000));
          const n=Math.min(idleLimit,offer.ticks+added);
          idle.textContent='领取挂机所得（'+n+' 份）';idle.disabled=!n;
        }
      },1000);
    }catch(error){
      if(request!==version)return;
      nav.hidden=true;
      for(const el of nav.children)el.hidden=true;
      status.textContent='修行进度读取失败：'+error.message;
      if(!panel.open)panel.showModal();
    }
  }
  function recordTrial(sample){samples.set(sample.label,sample);}
  return {open,recordTrial};
}
