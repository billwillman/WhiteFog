function makeTrainingPanel(access,onPractice,onState,onTrial,onStoryChoice,openPartnerPrompt){
  const panel=document.getElementById('training-panel'),content=document.getElementById('training-content');
  const status=document.getElementById('training-status'),close=document.getElementById('training-close'),title=document.getElementById('training-title');
  const materials=document.getElementById('training-materials'),nav=panel.querySelector('nav');
  const samples=new Map();
  const tabs={practice:'境界静修',gear:'神兵法宝',paths:'主修道途'};
  let tab='practice',state,busy=false,version=0,after=null,timer=0,prompt=null,promptTab,gearPick='weapon',workbench='enhance',synthQuality=0;
  const allowsItem=id=>!prompt||prompt.items?.includes(id);
  function allowsTab(key,unlocked){
    return unlocked[key]&&(!prompt||key===promptTab);
  }
  function button(text,run,disabled=false){
    const el=document.createElement('button');el.type='button';el.textContent=text;el.disabled=disabled;
    el.addEventListener('click',run);return el;
  }
  function row(title,description,buttons=[],icon){
    const article=document.createElement('section'),name=document.createElement('h3'),detail=document.createElement('p');
    name.textContent=title;detail.textContent=description;article.append(name,detail);
    if(buttons.length){const controls=document.createElement('div');controls.append(...buttons);article.append(controls);}
    if(icon){
      const art=new Image();art.src=icon;art.alt='';art.className='training-prompt-icon';article.prepend(art);
    }
    (content.querySelector('.training-plaque-grid')??content).append(article);return article;
  }
  function pathCard(title,description,crestText,controls){
    const inheritance=row(title,description,controls);
    inheritance.className='path-inheritance';
    const crest=document.createElement('span');crest.className='path-crest';crest.textContent=crestText;
    crest.setAttribute('aria-hidden','true');inheritance.prepend(crest);
  }
  function action(text,key,pick,disabled){
    const el=button(text,async()=>{
      if(busy)return;busy=true;status.textContent='正在保存…';
      panel.setAttribute('aria-busy','true');close.disabled=true;
      for(const control of content.querySelectorAll('button'))control.disabled=true;
      let saved=false;
      const before=trainingRules.snapshot(state);
      const origin=key==='meditate'?el.getBoundingClientRect():null;
      try{state=await access(key,pick);onState(state);status.textContent=state.workshopReceipt??'';saved=true;}
      catch(error){status.textContent=error.message;}
      finally{busy=false;close.disabled=false;panel.removeAttribute('aria-busy');if(panel.open)render();}
      if(saved)playReward(key,before,origin);
      if(saved&&(key==='borrowPath'||key==='choosePath'||key==='chooseGate')){dismiss(false);onStoryChoice(key);}
    },disabled||busy);
    el.dataset.action=key;
    if(pick!=null)el.dataset.value=String(pick);
    return el;
  }
  function element(tag,cls,text){
    const node=document.createElement(tag);node.className=cls;
    if(text!==undefined)node.textContent=text;
    return node;
  }
  function picture(src,cls=''){
    const image=new Image();image.src=src;image.alt='';image.className=cls;image.draggable=false;return image;
  }
  function playReward(key,before,origin){
    const practice=content.querySelector('.cultivation-stage');
    const plaque=content.querySelector('.breakthrough-plaque');
    const hero=practice??plaque;
    if(key==='meditate')spawnUiFloat(hero,'+'+(state.cultivation-before.cultivation)+' 修为','qi',origin);
    if(key==='breakthrough')spawnUiFloat(plaque??hero,'恭喜破境 · 晋入'+trainingRules.realmInfo(state).name+'！','breakthrough');
    if(!['forgeGear','synthesizeGear','fuseTreasure','refineGear','enhanceGear','equipGear'].includes(key))return;
    const after=trainingRules.snapshot(state),gains=[
      ['攻击',after.attack-before.attack],['气血',after.hp-before.hp],
      ['破盾',after.mirror+after.rune-before.mirror-before.rune],['减伤',after.directReduction-before.directReduction]
    ].filter(([,n])=>n>0).map(([label,n])=>label+' +'+n);
    const workshop=content.querySelector('.workbench');
    const anchor=content.querySelector(key==='forgeGear'?'.forge-center':'.gear-slot[aria-pressed=true]');
    const stage=key==='forgeGear'?anchor:content.querySelector('.gear-showcase');
    const newItems=content.querySelector('.forge-bag');
    if(key==='forgeGear'||key==='synthesizeGear')newItems?.classList.add('forge-reveal');
    const label=gains.length?gains.join(' · '):state.workshopReceipt;
    const bounds=stage?.getBoundingClientRect(),panelBounds=panel.getBoundingClientRect();
    const center=bounds&&(bounds.top+bounds.bottom)/2;
    const target=bounds&&center>=panelBounds.top+50&&center<=panelBounds.bottom?stage:workshop;
    spawnUiFloat(target,label,'forge');
    if(anchor!==target)anchor?.classList.add('gear-pulse');
  }
  function renderEquipment(items,s){
    const rules=trainingRules,{gearSlots,gearQuality,spiritAffixes}=rules;
    const visibleSlots=Object.entries(gearSlots).filter(([id,slot])=>
      !slot.realmDrop||s.gearEquipped[id]||s.gearBag.some(item=>item.slot===id));
    if(!visibleSlots.some(([id])=>id===gearPick))gearPick='weapon';
    const selected=gearSlots[gearPick];
    const treasure=s.mirrorEquipped&&items.some(item=>item.id==='mirror');
    const treasureName=s.dualTreasure?'混元镇海镜':treasure?'照隙镜':'定风珠';
    const gear=rules.gearBonus(s),stats=rules.snapshot(s);
    const total=element('p','gear-totals','神兵总加成 · 气血 +'+gear.hp+' · 攻击 +'+(gear.attack+2*s.swordRank)+
      ' · 破盾 +'+(stats.rune+stats.mirror)+' · 减伤 +'+gear.directReduction);
    const hero=element('div','gear-showcase');
    hero.setAttribute('role','group');hero.setAttribute('aria-label','装备槽位');
    hero.append(picture('ui-art/protagonist-standee.png','gear-standee'));
    for(const [id,slot] of visibleSlots){
      const equipped=s.gearEquipped[id],level=s.gearGrowth[id]?.level??0;
      const name=id==='treasure'?treasureName:slot.name;
      const tile=button('',()=>{
        gearPick=id;render();content.querySelector('[data-gear-slot="'+id+'"]')?.focus({preventScroll:true});
      },busy);
      tile.className='gear-slot';tile.dataset.gearSlot=id;
      if(equipped)tile.dataset.quality=equipped.quality;
      tile.setAttribute('aria-pressed',String(id===gearPick));
      const icon=element('span','gear-icon'),caption=element('span','gear-slot-caption');
      icon.append(picture(id==='treasure'&&(s.dualTreasure||treasure)?'equipment-art/mirror.webp':slot.art));
      caption.append(element('small','',slot.label+(equipped?' · '+gearQuality[equipped.quality]:'')),
        element('strong','',name+(level?' +'+level:'')));
      tile.append(icon,caption);hero.append(tile);
    }
    content.append(total,hero);
    const workshop=element('section','workbench');
    const verbs=element('div','workbench-tabs');
    for(const [id,label] of [['enhance','强化温养'],['forge','百炼锻造'],['synth','升品合成'],['refine','器魂精炼']]){
      const tab=button(label,()=>{workbench=id;render();content.querySelector('[data-workbench="'+id+'"]')?.focus();},busy);
      tab.dataset.workbench=id;
      tab.setAttribute('aria-pressed',String(workbench===id));verbs.append(tab);
    }
    workshop.append(element('h3','gear-heading','百炼工坊'),verbs);
    const growth=s.gearGrowth[gearPick]??{level:0,affixes:[]};
    const details={
      weapon:'提高攻击，积蓄剑气以增强归锋。',
      armor:'提高气血上限，强化至一定等级可抵消直接伤害。',
      rune:'提高破盾。佩戴照隙镜时，追加到开盾削减。其余情况下在首击云盾时生效。',
      treasure:'提高破盾。温养定风珠或照隙镜可增强各自的传承效果。',
      pendant:'提高攻击，强化至一定等级可加快吐纳并增加每份挂机修为。',
      boots:'提高气血上限并缩短受冲击后的恢复时间。',
      ring:'提高攻击，从雷云秘境带回。',
      helm:'提高气血上限，从雷云秘境带回。'
    };
    const spendButton=(label,key,pick,cost)=>action(label+' · '+rules.costText(cost),key,pick,!rules.canPay(s,cost));
    const selection=element('h4','workbench-selection',selected.label+' · '+(gearPick==='treasure'?treasureName:selected.name));
    if(workbench==='enhance'){
      const cost=rules.enhanceCost(growth.level);
      workshop.append(selection,element('p','',details[gearPick]),element('p','','槽位强化 +'+growth.level+' / +12'));
      if(cost)workshop.append(spendButton('温养强化','enhanceGear',{slot:gearPick},cost));
      const legacy=items.filter(item=>gearPick==='weapon'?item.id==='sword':gearPick==='rune'?item.id==='rune':
        gearPick==='treasure'&&['mirror','bead'].includes(item.id));
      if(legacy.length){
        const records=element('div','gear-legacy');
        for(const item of legacy){
          const card=element('div','gear-legacy-card');
          const active=item.id==='bead'?(s.bead||s.dualTreasure):item.id==='mirror'?(s.mirrorEquipped||s.dualTreasure):false;
          card.append(element('strong','',item.name+(active?' · 已生效':'')),element('p','',item.detail));
          card.append(...item.controls.filter(control=>!s.dualTreasure||!['bead','mirror'].includes(control.dataset.action)));
          records.append(card);
        }
        workshop.append(records);
      }
    }else if(workbench==='forge'){
      const center=element('div','forge-center');
      center.append(picture('ui-art/forge-anvil.png'),element('strong','','百炼剑炉'));
      workshop.append(center);
      if(selected.forge){
        workshop.append(selection,element('p','','品阶由凡、灵、宝、仙至神。上品炉火更易打造高品装备。'));
        for(const high of [false,true])workshop.append(spendButton(high?'上品开炉':'开炉锻造','forgeGear',
          {slot:gearPick,high},rules.forgeCost(high)));
      }else workshop.append(element('p','','请选择兵器、玄甲、玉佩或战靴开炉。'));
    }else if(workbench==='synth'){
      const qualities=element('div','workbench-tabs');
      const available=[1,2,3,4].filter(quality=>rules.spareGear(s,quality).length>=2);
      if(!available.includes(synthQuality))synthQuality=available[0]??0;
      for(const quality of available){
        const pick=button(gearQuality[quality],()=>{synthQuality=quality;render();},busy);
        pick.dataset.quality=quality;pick.setAttribute('aria-pressed',String(quality===synthQuality));qualities.append(pick);
      }
      const stock=rules.spareGear(s,synthQuality);
      workshop.append(element('h4','','装备升品'),qualities);
      if(stock.length){
        workshop.append(element('p','','按入匣顺序取材，必得'+gearQuality[synthQuality+1]+' · '+gearSlots[stock[0].slot].name+'。'));
        for(const amount of [3,2]){
          const inputs=stock.slice(0,amount).map(item=>gearSlots[item.slot].name).join('、');
          if(stock.length>=amount)workshop.append(element('p','',inputs),action(amount+' 合一 · 升品合成',
            'synthesizeGear',{quality:synthQuality,amount,ingredients:stock.slice(0,amount).map(item=>item.id)}));
        }
      }else workshop.append(element('p','','锻造匣中至少需要 2 件同品备用装备，最高可合成神品。'));
      workshop.append(element('h4','','双宝融炼'));
      if(s.dualTreasure)workshop.append(element('p','','混元镇海镜已觉醒，震地减伤与云盾削减同时生效。'));
      else if(s.claimed.includes('mirrorReceived'))workshop.append(element('p','','融合定风珠与照隙镜，觉醒混元镇海镜。'),
        spendButton('双宝融炼','fuseTreasure',null,{starstone:2}));
      else workshop.append(element('p','','取得照隙镜后，可消耗星纹石融炼双宝。'));
    }else{
      workshop.append(selection,element('p','','逐次开启至多 3 条器魂，锁定词条在淬炼时保留。'));
      const list=element('ul','spirit-affixes');
      growth.affixes.forEach((affix,index)=>{
        const info=spiritAffixes[affix.kind],line=element('li','spirit-affix');
        line.dataset.quality=affix.quality;
        const lock=action(affix.locked?'解锁':'锁定','lockAffix',{slot:gearPick,index},
          !affix.locked&&growth.affixes.filter(item=>item.locked).length>=2);
        lock.setAttribute('aria-pressed',String(affix.locked));
        line.append(element('strong','',gearQuality[affix.quality]+' · '+info.name+' · '+info.label+' +'+affix.value),lock);
        list.append(line);
      });
      workshop.append(list);
      for(const high of [false,true])workshop.append(spendButton(high?'星纹精炼':'器魂精炼','refineGear',
        {slot:gearPick,high},rules.refineCost(high)));
    }
    const bag=element('div','forge-bag');
    bag.append(element('h4','gear-heading','百宝锻造匣'));
    if(!s.gearBag.length)bag.append(element('p','','开炉所得的装备会收入匣中。'));
    for(const item of s.gearBag){
      const slot=gearSlots[item.slot],row=element('div','forge-bag-item');
      row.dataset.quality=item.quality;
      row.append(picture(slot.art),element('strong','',gearQuality[item.quality]+' · '+slot.name));
      if(item.quality>(s.gearEquipped[item.slot]?.quality??0))row.append(action('装备','equipGear',{slot:item.slot,id:item.id}));
      else row.append(element('span','',item.quality<5?'可作升品材料':'神品备用'));
      bag.append(row);
    }
    content.append(workshop,bag);
  }
  function updateMeditation(){
    const stage=content.querySelector('.cultivation-stage');
    const claim=content.querySelector('.cultivation-meditation [data-action="meditate"]');
    const n=trainingRules.meditation(state,Date.now());
    if(!stage||!claim)return;
    claim.textContent=n?'吐纳收功 · '+n+' 修为':'吐纳收功';
    claim.disabled=busy||!n;
    let ring=stage.querySelector('.qi-orbit');
    if(n&&!ring){
      ring=element('div','qi-orbit');stage.append(ring);
      for(let i=0;i<4;i++){
        const orb=action('','meditate');orb.className='qi-orb';orb.style.setProperty('--orb',i);
        orb.setAttribute('aria-label','收取灵气');
        ring.append(orb);
      }
    }else if(!n)ring?.remove();
  }
  function render(){
    const s=state,has=key=>s.claimed.includes(key),unlocked=trainingRules.unlocks(s);
    const balances={cultivation:['修为',s.cultivation],pages:['伙伴心得',s.pages],
      orbs:['经验珠',s.martial?.orbs??0],sand:['灵砂',s.sand],marrow:['云髓',s.marrow],iron:['玄铁精矿',s.iron],starstone:['星纹石',s.starstone]};
    const wallet=(prompt?prompt.materials??[]:['cultivation','orbs','sand','marrow','iron','starstone'])
      .filter(key=>balances[key]).map(key=>sheetChip(key,...balances[key]));
    materials.replaceChildren(...wallet);materials.hidden=!wallet.length;
    let visibleTabs=0;
    for(const el of nav.children){
      const show=allowsTab(el.dataset.tab,unlocked);
      el.hidden=!show;
      if(show)visibleTabs++;
      el.setAttribute('aria-pressed',String(el.dataset.tab===tab));
    }
    nav.hidden=!!prompt||visibleTabs<=1;
    title.textContent=prompt?.title??'修行';
    content.replaceChildren();
    content.dataset.trainingView=prompt?'prompt':tab;
    if(tab==='practice'){
      let dock=content;
      if(!prompt){
        const snapshot=trainingRules.snapshot(s),stage=element('section','cultivation-stage');
        const realmInfo=trainingRules.realmInfo(s),nextRealm=trainingRules.breakthrough(s);
        const topHud=element('div','cultivation-top-hud');
        const core=element('div','cultivation-core');
        const ratio=nextRealm?(nextRealm.cost>0?Math.min(1,s.cultivation/nextRealm.cost):1):1;
        const ring=document.createElementNS('http://www.w3.org/2000/svg','svg');
        ring.setAttribute('viewBox','0 0 120 120');ring.classList.add('cultivation-ring');
        for(const [cls,len] of [['ring-track',100],['ring-fill',Math.round(ratio*100)]]){
          const c=document.createElementNS(ring.namespaceURI,'circle');
          for(const [a,b] of Object.entries({cx:60,cy:60,r:54,pathLength:100,'stroke-dasharray':len+' 100',transform:'rotate(-90 60 60)'}))c.setAttribute(a,b);
          c.setAttribute('class',cls);ring.append(c);
        }
        const seal=element('div','cultivation-seal');
        seal.append(element('small','','境界'),element('strong','',realmInfo.name),
          element('span','',nextRealm?(nextRealm.open?s.cultivation+' / '+nextRealm.cost:'待破境'):'圆满'));
        core.append(ring,seal,element('span','cultivation-rank-seal',trainingRules.title(s)));
        topHud.append(core);
        const statsCard=element('div','cultivation-stats-hud');
        for(const [k,v] of [['气血',snapshot.hp],['攻击',snapshot.attack],['道途',trainingRules.paths[s.mainPath]?.name??'未定']]){
          const pill=element('span','cultivation-stat-pill');
          pill.append(element('small','',k),element('b','',String(v)));
          statsCard.append(pill);
        }
        topHud.append(statsCard);
        stage.append(topHud);
        if(has('outerCourt')){
          const meditation=element('div','cultivation-meditation'),n=trainingRules.meditation(s,Date.now());
          const claim=action('吐纳收功 · '+n+' 修为','meditate',null,!n);
          claim.title=trainingRules.meditationText(s);
          meditation.append(claim);
          stage.append(meditation);
        }
        dock=element('div','cultivation-dock');
        stage.append(dock);
        content.append(stage);updateMeditation();
      }
      if(allowsItem('realm')&&(!prompt||s.realm>1||has('lampsDone'))){
        const current=trainingRules.realmInfo(s),next=trainingRules.breakthrough(s);
        const details='本境加成 · 气血 +'+current.hp+'　攻击 +'+current.attack;
        const condition=next?(next.open?'消耗 '+next.cost+' 修为晋入'+next.name:'晋入'+next.name+'前，需先'+next.requirement):'已臻当前境界圆满';
        const label=s.realm===1?'破境 · 晋入二层':'破境 · '+next?.name;
        const card=row(prompt?current.name:'破境晋升',prompt?details+condition:details+'\n'+condition,
          next?.open?[action(label,'breakthrough',null,s.cultivation<next.cost)]:[],prompt?'ui-art/mat-orb.png':null);
        card.className='breakthrough-plaque';
        if(!prompt){card.prepend(picture('ui-art/mat-cultivation.png','dock-icon'));dock.append(card);}
      }
      if(prompt&&allowsItem('meditate')&&has('outerCourt')){
        const n=trainingRules.meditation(s,Date.now());
        row('外院静修',trainingRules.meditationText(s),[action('领取 '+n+' 修为','meditate',null,!n)]);
      }
      if(!prompt){
        const plaques=element('div','training-plaque-grid');dock.append(plaques);
      }
      if(allowsItem('breath')){
        const card=row('行气诀'+(s.breath?' · 一重':''),s.breath?'受冲击后 0.35 秒即可再出招':'受冲击后需 1 秒稳剑，参悟后缩至 0.35 秒',
          !s.breath?[action('1 颗一品珠参悟','breath',null,!(s.martial?.orbs>0))]:[],prompt?'ui-art/mat-orb.png':null);
        if(!prompt)card.prepend(picture('ui-art/mat-orb.png','dock-icon'));
      }
      if(!allowsItem('yard'))return;
      const trial=(label,baseline)=>button(label,()=>{dismiss(false);onPractice(baseline);});
      const buttons=[trial('试打木人',false)];
      if(s.swordRank||s.breath){
        const label=s.swordRank?(s.breath?'未温养、未参悟':'未温养'):'未参悟';
        buttons.push(trial('对照'+label,true));
      }
      const results=[...samples.values()].map(s=>s.label+'（攻 '+s.attack+'）'+s.secondsToCast.toFixed(2)+'s 出招 · 首击 '+Number(s.damage.toFixed(2)));
      const yardCard=row('剑坪试招',results.length?results.join('；'):'同一具木人、同一股云流，实测出招与首击',buttons,prompt?'equipment-art/sword.webp':null);
      if(!prompt)yardCard.prepend(picture('equipment-art/sword.webp','dock-icon'));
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
        if(prompt&&selected&&selected!==id)continue;
        const passed=s.triedPaths.includes(id),chosen=s.mainPath===id;
        const controls=[];
        if(canTrial&&(!selected||selected===id)){
          const trial=button('试修'+path.name,()=>{dismiss(false);onTrial(id);});
          trial.dataset.pathTrial=id;
          controls.push(trial);
        }
        if(passed&&allowsItem('choosePath')&&has('pathMentor')&&s.deliveryCleared&&!s.mainPath)
          controls.push(action('拜师，学'+path.art,'choosePath',id));
        else if(passed&&canBorrow)controls.push(action('借'+path.art+'出山','borrowPath',id));
        if(controls.length||(id===selected&&allowsItem('mainPath'))||!prompt){
          pathCard(path.name+' · '+path.art+(chosen?'（已习得）':id===selected?'（出山法门）':passed?'（试修通过）':''),path.detail,path.name[0],controls);
        }
      }
      if(!prompt&&!Object.values(trainingRules.paths).some(path=>path.name==='符修'))
        pathCard('符修 · 镇行符','镇行符可在战斗中封住第一次雾鸢俯冲。符修师承尚未开放。','符');
    }else if(tab==='gate'){
      if(allowsItem('gateRoute'))for(const [id,route] of Object.entries(trainingRules.gateRoutes)){
        row(route.name,route.note,s.gateRoute?[]:[action('交给'+route.name,'chooseGate',id)],prompt?'ui-art/mat-orb.png':null);
      }
    }else if(tab==='gear'){
      const equipment=[];
      const addGear=(id,name,detail,controls,suffix='')=>{
        if(prompt)row(name+suffix,detail,controls,'equipment-art/'+id+'.webp');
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
    const el=button(label,()=>{if(busy||!state||!allowsTab(key,trainingRules.unlocks(state)))return;tab=key;status.textContent='';render();});el.dataset.tab=key;el.hidden=true;nav.append(el);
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
    if(section==='partners')return openPartnerPrompt(done,context);
    if(panel.open)return;
    const request=++version;tab=promptTab=section;prompt=context;after=done;state=null;
    content.replaceChildren();materials.textContent='';materials.hidden=true;status.textContent='';
    title.textContent=prompt?.title??'外院修行';
    close.setAttribute('aria-label',prompt?.continueText??(done?'进入战斗':'返回舆图'));
    try{
      const s=await access();
      const unlocked=trainingRules.unlocks(s);
      section??=Object.keys(tabs).find(key=>unlocked[key]);
      if(request!==version||!unlocked[section])return;
      tab=promptTab=section;
      state=s;onState(s);render();panel.showModal();
      timer=setInterval(()=>{
        const claim=content.querySelector('[data-action="meditate"]');
        if(!state||busy)return;
        const now=Date.now();
        if(claim){
          if(prompt){
            const n=trainingRules.meditation(state,now);claim.textContent='领取 '+n+' 修为';claim.disabled=!n;
          }else updateMeditation();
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
