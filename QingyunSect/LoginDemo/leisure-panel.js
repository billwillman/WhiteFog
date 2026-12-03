function makeLeisureView(onAction,art){
  const rules=leisureRules;
  let selected,station='plots',spot='shallow',bait='rice',bed=0,herb='mist',seedTab='sow',bistroTab='menu';
  let payment='auto',reportOpen=false,timer,frame,redraw,compassResize;
  let stovePicker=null,fireSlot=null;
  const bistroFishTiers=[['凡鱼','silver'],['灵鱼','carp'],['宝鱼','bellfish'],['仙神鱼','golden']];
  function sprite(src,classes,alt=''){
    const img=element('img',classes);img.src=src;img.alt=alt;img.draggable=false;
    return img;
  }
  function element(tag,classes,text){
    const el=document.createElement(tag);
    if(classes)el.className=classes;
    if(text!==undefined)el.textContent=text;
    return el;
  }
  function select(key,nextStation=station){
    selected=key==='herb'?'garden':key;
    station=nextStation;
  }
  function close(){clearInterval(timer);cancelAnimationFrame(frame);compassResize?.disconnect();}
  function bountyBanner(garden,fishing,action,choice){
    const {fishId,needed,rewardCoins,rewardExp,bonusSeed}=garden.bistro.fishBounty;
    const banner=element('div','leisure-banner fish-bounty');
    const stock=rules.fishCount(fishing,[fishId]);
    banner.append(element('p','','丹阁急收：富商点名要【'+rules.fish[fishId].name+' ×'+needed+'】 · 交货赏 '+
      rewardCoins+' 灵钱 + '+rewardExp+' 声望 + '+rules.herbs[bonusSeed].seed+' ×1'));
    if(choice)banner.append(element('strong','fish-bounty-stock','（鱼篓现有 '+stock+' / 需 '+needed+' 尾）'));
    if(stock>=needed)banner.append(action('交付悬赏','deliverBounty'));
    else if(choice)banner.append(choice('去旧渡垂钓',false,()=>select('fishing')));
    return banner;
  }
  function bistroPantry(garden,fishing,choice){
    const pantry=element('section','bistro-pantry');
    const heading=element('div','bistro-pantry-heading');
    heading.append(element('strong','','药匣与鱼篓'),
      choice('灵田',false,()=>select('garden','plots')),choice('垂钓',false,()=>select('fishing')));
    const herbs=element('div','bistro-stock'),fish=element('div','bistro-stock');
    for(const [id,herb] of Object.entries(rules.herbs)){
      const item=element('span');
      item.append(sprite('ui-art/'+(herb.sprite??'herb-mature')+'.png',''),
        element('span','',herb.name+' ×'+(garden.herbs[id]??0)));
      herbs.append(item);
    }
    fish.append(element('b','','鱼篓共 '+rules.fishCount(fishing)+' 尾'));
    for(const [index,[name,icon]] of bistroFishTiers.entries()){
      const ids=Object.keys(rules.fish).filter(id=>Math.min(rules.fish[id].quality,4)===index+1);
      const item=element('span');
      item.append(sprite(rules.fishImage(icon),''),element('span','',name+' ×'+rules.fishCount(fishing,ids)));
      fish.append(item);
    }
    pantry.append(heading,herbs,fish);
    return pantry;
  }
  function renderBistro(state,scene,detail,{action,choice,picker,updates,busy}){
    const {garden,fishing}=state.leisure,b=garden.bistro;
    const {name,stoves,tables}=rules.layoutFor(b);
    const hasFreeStove=Array.from({length:stoves},(_,slot)=>!b.jobs[slot]).some(Boolean);
    const stage=element('div','bistro-stage'),now=Date.now();
    const ribbon=element('div','bistro-ribbon');
    ribbon.append(element('b','','青云丹阁 Lv.'+b.level+' · '+name),
      element('span','','丹坊灵钱 '+b.coins+' · 声望 ★'+b.exp));
    scene.append(stage,ribbon);
    detail.append(bountyBanner(garden,fishing,action,choice),bistroPantry(garden,fishing,choice));
    if(b.offlineReport){
      const report=element('details','bistro-report');
      report.open=reportOpen;
      report.ontoggle=()=>{reportOpen=report.open;};
      const dismiss=action('清除账本提示','dismissBistroReport');
      dismiss.addEventListener('click',()=>{reportOpen=false;});
      report.append(element('summary','','离线账本'),element('p','',b.offlineReport),dismiss);
      scene.append(report);
    }
    const position=(el,[x,y])=>{el.style.left=x+'%';el.style.top=y+'%';return el;};
    const hearths=[[21,34],[35,28],[48,22]],seats=[[27,68],[58,56],[54,83],[81,70]];
    const craftable=Object.keys(rules.recipes).filter(id=>rules.canBrew(garden,fishing,id));
    if(b.jobs[stovePicker]||!craftable.length)stovePicker=null;
    const freshFire=b.lastFire&&now-b.lastFire.at<2400?b.lastFire:null;
    for(let slot=0;slot<stoves;slot++){
      const job=b.jobs[slot],recent=b.lastBrew?.slot===slot&&now-b.lastBrew.at<1700?b.lastBrew:null;
      const hearth=position(element('div','bistro-hearth'),hearths[slot]);
      hearth.dataset.stove=slot;
      const image=sprite('ui-art/alchemy-furnace.png','bistro-furnace',rules.furnaces[b.furnaceLevel-1].name);
      if(job||craftable.length){
        const label=job?'第 '+(slot+1)+' 炉 · '+rules.recipes[job.recipe].name:'第 '+(slot+1)+' 炉 · 点炉开炼';
        const stove=choice('',stovePicker===slot||fireSlot===slot,()=>{
          stovePicker=!job&&stovePicker!==slot?slot:null;
          if(job)fireSlot=slot;
        });
        stove.classList.add('bistro-stove-control');
        stove.dataset.bistroStove=slot;
        stove.setAttribute('aria-label',label);
        stove.append(image);
        if(!job)stove.append(element('span','bistro-stove-badge','🔥 点炉开炼'));
        hearth.append(stove);
      }else hearth.append(image);
      if(job){
        const ring=element('progress','bistro-fire-ring');
        ring.max=job.end-job.start;ring.setAttribute('aria-label',rules.recipes[job.recipe].name+' 炼制进度');
        updates.push(time=>{
          ring.value=Math.max(0,time-job.start);
          ring.style.setProperty('--brewed',Math.min(1,ring.value/(ring.max||1))*360+'deg');
        });
        hearth.append(ring);
      }
      if(recent?.amount===2)hearth.append(element('b','bistro-speech bistro-double','双倍出丹！'));
      if(freshFire?.slot===slot&&freshFire.gold){
        const sparks=element('div','bistro-sparks');
        for(let index=0;index<8;index++){
          const spark=element('i');
          spark.style.setProperty('--angle',index*45+'deg');
          sparks.append(spark);
        }
        hearth.append(sparks);
        updates.push(time=>{sparks.hidden=time-freshFire.at>=950;});
      }
      stage.append(hearth);
    }
    if(stovePicker!==null){
      const recipes=element('div','bistro-stove-picker');
      recipes.setAttribute('role','group');
      recipes.setAttribute('aria-label','第 '+(stovePicker+1)+' 炉 · 选择丹方');
      for(const id of craftable)recipes.append(action(rules.recipes[id].name,'brew',{recipe:id,slot:stovePicker}));
      stage.append(position(recipes,hearths[stovePicker]));
    }
    const untendedSlot=b.jobs.findIndex(job=>job&&!job.tended);
    const chefSlot=b.jobs[fireSlot]?fireSlot:untendedSlot>=0?untendedSlot:b.jobs.findIndex(Boolean);
    const chefSpot=hearths[Math.max(0,chefSlot)];
    const chef=position(element('div','bistro-actor bistro-chef'),[chefSpot[0]+6,chefSpot[1]+9]);
    chef.append(sprite('ui-art/paper-chef.png','','炼丹师'));
    if(chefSlot>=0){
      chef.classList.add('bistro-working');
    }
    stage.append(chef);
    const counter=[72,42],door=[82,28],orderTime=[];
    const walkway=(from,to,t)=>from.map((n,i)=>n+(to[i]-n)*Math.max(0,Math.min(1,t)));
    for(let table=0;table<tables;table++){
      const seat=seats[table],guest=b.guests[table];
      const tableArt=position(sprite('ui-art/bistro-table-iso.png','bistro-table','品丹木案 '+(table+1)),seat);
      tableArt.dataset.table=table;
      stage.append(tableArt);
      if(!guest)continue;
      const chair=[seat[0]-8,seat[1]-2],npc=element('div','bistro-actor bistro-guest');
      npc.dataset.guest=guest.kind;
      npc.style.setProperty('--seat-depth',2+Math.round(seat[1]/10));
      npc.append(sprite('ui-art/npc-'+guest.kind+'.png','',rules.visitors[guest.kind].name));
      if(guest.servedAt!=null){
        const review=element('div','bistro-speech bistro-review');
        review.title=rules.visitors[guest.kind].review+
          (rules.tipText(guest.tips)?' · '+rules.tipText(guest.tips):'');
        review.append(element('b','','好丹！ +'+guest.coins+' 灵钱'));
        npc.append(review);
        updates.push(time=>{
          const leaving=time>guest.servedAt+850;
          review.hidden=leaving;
          npc.classList.toggle('bistro-walking',leaving);
          position(npc,walkway(chair,door,(time-guest.servedAt-850)/1250));
        });
      }else{
        const id=guest.recipe,pill=rules.recipes[id];
        const sellable=rules.sellable(garden,id),stocked=garden.pills[id]>0;
        const canBrew=rules.canBrew(garden,fishing,id);
        let label='点单：',tag,command,options,navigate,disabled=false;
        if(stocked&&sellable){
          label='上丹：';command='serveGuest';options={table};
        }else if(!sellable&&(stocked||canBrew)){
          label='想点：';tag='点此上架';
          command=b.selfLock[id]?'toggleSelfLock':'toggleMenu';options={recipe:id};
        }else if(canBrew){
          disabled=!hasFreeStove;
          tag=disabled?'丹炉炼制中':'点此开炉';command='brew';options={recipe:id};
        }else if(garden.herbs[pill.herb]>=1&&pill.fish&&!rules.fishCount(fishing,pill.fish)){
          tag='缺鲜鱼·去钓';navigate=()=>select('fishing');
        }else{
          tag='缺'+rules.herbs[pill.herb].name+'·去采';navigate=()=>select('garden','plots');
        }
        const text=label+pill.name;
        const bubble=command?action(text,command,options,disabled):element('button','leisure-action',text);
        if(navigate){
          bubble.type='button';
          bubble.onclick=()=>{navigate();redraw?.();};
        }
        bubble.classList.add('bistro-speech','bistro-order');
        if(tag)bubble.append(element('small','bistro-order-tag',tag));
        const patience=element('progress','bistro-patience');
        patience.max=guest.patienceAt-guest.arriveAt;patience.setAttribute('aria-label','客人耐心');
        bubble.append(patience);npc.append(bubble);
        orderTime.push(time=>{
          const walking=time<guest.arriveAt;
          npc.classList.toggle('bistro-walking',walking);
          position(npc,walkway(door,chair,(time-guest.enteredAt)/(guest.arriveAt-guest.enteredAt)));
          bubble.hidden=walking;bubble.disabled=walking||busy||disabled;
          patience.value=Math.max(0,guest.patienceAt-time);
        });
      }
      stage.append(npc);
    }
    const waiter=position(element('div','bistro-actor bistro-waiter'),counter);
    waiter.append(sprite('ui-art/paper-waiter.png','','侍丹员'));stage.append(waiter);
    if(b.serving){
      const target=seats[b.serving.table];
      if(target){
        const destination=[target[0]+9,target[1]-1];
        position(waiter,walkway(counter,destination,(now-b.serving.start)/650));
        requestAnimationFrame(()=>requestAnimationFrame(()=>position(waiter,destination)));
      }
    }else{
      const served=b.guests.map((guest,table)=>({guest,table})).filter(({guest})=>guest?.servedAt!=null)
        .sort((a,b)=>b.guest.servedAt-a.guest.servedAt)[0];
      if(served&&now-served.guest.servedAt<650){
        const [x,y]=seats[served.table];
        position(waiter,walkway([x+9,y-1],counter,(now-served.guest.servedAt)/650));
        requestAnimationFrame(()=>requestAnimationFrame(()=>position(waiter,counter)));
      }
    }
    const fireJob=b.jobs[chefSlot];
    if(fireJob||freshFire){
      const hud=element('div','bistro-fire-hud');
      hud.append(element('strong','','丹火温控'+(fireJob?' · 第 '+(chefSlot+1)+' 炉':'')));
      if(freshFire){
        const response=element('output','bistro-fire-result',freshFire.message);
        hud.append(response);
        updates.push(time=>{
          response.hidden=time-freshFire.at>=2400;
          if(!fireJob)hud.hidden=response.hidden;
        });
      }
      if(fireJob?.tended)hud.append(element('span','','本炉已扇风'));
      if(fireJob&&!fireJob.tended){
        const labels=element('div','bistro-fire-labels');
        labels.append(...['文火','金丹温区','燥火'].map(label=>element('span','',label)));
        const track=element('div','bistro-fire-track'),needle=element('span','bistro-fire-needle','🔥');
        track.append(needle);
        const command={slot:chefSlot,start:fireJob.start};
        const fan=action('扇风催丹','tendFire',command);
        let paintedCursor=rules.fireCursor(fireJob,now);
        const paint=()=>{
          const time=Date.now();
          paintedCursor=rules.fireCursor(fireJob,time);
          needle.style.left=paintedCursor*100+'%';
          fan.disabled=busy||time>=fireJob.end;
          if(time<fireJob.end)frame=requestAnimationFrame(paint);
        };
        paint();
        fan.onclick=()=>onAction({action:'tendFire',...command,cursor:paintedCursor});
        hud.append(labels,track,fan);
      }
      stage.append(hud);
    }
    let ticking=false;
    updates.push(...orderTime,time=>{
      if(!busy&&!ticking&&scene.isConnected&&rules.bistroNeedsTick(garden,fishing,time)){
        ticking=true;
        onAction({action:'bistroTick'});
      }
    });
    const tabs=picker('丹阁管理',[['menu','丹柜 · 菜单'],['staff','丹师 · 侍者'],['upgrade','扩建 · 升炉']]
      .map(([id,label])=>choice(label,bistroTab===id,()=>{bistroTab=id;})));
    tabs.classList.add('bistro-tabs');
    detail.append(tabs);
    const cards=element('div','bistro-cards');
    detail.append(cards);
    const costText=materials=>trainingRules.rewardItems(materials??{}).map(({name,amount})=>name+' ×'+amount).join(' · ');
    const buttons=(...items)=>{
      const row=element('div','bistro-buttons');row.append(...items);return row;
    };
    const card=(title,description)=>{
      const node=element('article','bistro-card');
      node.append(element('h3','',title),element('p','',description));
      cards.append(node);
      return node;
    };
    if(bistroTab==='menu'){
      const stats=state.elixirStats;
      cards.append(element('p','leisure-progression','丹药累计：气血 +'+stats.hp+' · 攻击 +'+stats.attack+
        '　已招待 '+b.servedCount+' 位'));
      for(const [id,item] of Object.entries(rules.recipes)){
        const stock=garden.pills[id]??0,unlocked=rules.readyRecipe(garden,id);
        if(!unlocked&&!stock)continue;
        const owned=garden.herbs[item.herb]??0,herbName=rules.herbs[item.herb].name;
        const acceptedFish=item.fish??item.optionalFish;
        const fishOwned=rules.fishCount(fishing,acceptedFish??[]);
        const fishName=acceptedFish&&bistroFishTiers[Math.min(rules.fish[acceptedFish[0]].quality,4)-1][0];
        const ingredients=herbName+' '+owned+'/1'+(item.fish?' + '+fishName+' '+fishOwned+'/1':
          item.optionalFish?' · 可合炼 '+fishName+' '+fishOwned+'/1':'');
        const node=card(item.name,'成品丹柜 ×'+stock+' · '+ingredients+' · '+item.seconds+'秒');
        if(acceptedFish)node.append(element('p','','可用鱼种 · '+acceptedFish.map(id=>rules.fish[id].name).join('／')));
        node.append(element('p','','赏银 '+item.coins+' 灵钱 · 声望 +'+item.exp+
          (item.optionalFish?' · 仙鱼合炼 240 灵钱、18 声望':'')),
          element('p','','掌柜自服 · '+rules.effectText(item,stats)));
        const onMenu=b.menu.includes(id),locked=!!b.selfLock[id];
        const menu=action(onMenu?'已上架':'上架迎客','toggleMenu',{recipe:id},!unlocked);
        const lock=action(locked?'🔒已自留':'🔓自留锁','toggleSelfLock',{recipe:id},!unlocked);
        menu.setAttribute('aria-pressed',String(onMenu));lock.setAttribute('aria-pressed',String(locked));
        const blocked=!unlocked?'丹方未解锁':owned<1?'缺'+herbName:item.fish&&!fishOwned?'缺鲜鱼':!hasFreeStove?'丹炉忙':'';
        const brew=action(blocked||'开炉炼制','brew',{recipe:id},!!blocked);
        if(blocked)brew.setAttribute('aria-label','开炉炼制 · '+blocked);
        const controls=buttons(menu,lock,brew,action('掌柜自服','prepare',{recipe:id},!stock));
        controls.classList.add('bistro-recipe-buttons');
        node.append(controls);
      }
    }
    if(bistroTab==='staff'){
      let needsRefill=false;
      for(const [role,tiers] of Object.entries(rules.staff)){
        const tier=b[role+'Tier'],active=tiers[tier-1],energy=b[role+'Stamina'],name=role==='chef'?'炼丹师':'侍丹员';
        const rest=tier>1&&!energy;
        const node=card(name+' · '+active.name,rest?active.name+'歇息中（'+tiers[0].name+'顶班）':
          tier===1?'精力不限':'精力 '+energy+' / '+active.cap);
        node.prepend(sprite('ui-art/paper-'+role+'.png','bistro-staff-portrait',name));
        if(tier>1){
          needsRefill||=energy<active.cap;
          const stamina=element('progress','bistro-stamina');stamina.max=active.cap;stamina.value=energy;
          stamina.setAttribute('aria-label',name+'精力');node.append(stamina);
        }
        for(const [index,item] of tiers.entries()){
          const n=index+1,owned=b[role+'Unlocked'].includes(n);
          const cost=owned?'已聘用':item.coins+' 灵钱'+(item.materials?' · '+costText(item.materials):'');
          const bonuses=item.double?' · 双丹 '+Math.round(item.double*100)+'%':
            item.pay>1?' · 赏银 +'+Math.round((item.pay-1)*100)+'%'+(n===3?' · 贵客率加倍':''):'';
          const label=n===tier?'当前上岗':owned?'切换上岗':b.level<n?'丹阁 Lv.'+n+' 开放':'聘用';
          node.append(element('p','',item.name+' · '+item.speed+'×速度'+bonuses+' · '+cost),
            buttons(action(label,'hireStaff',{role,tier:n},n===tier||b.level<n||
              (!owned&&(b.coins<item.coins||!rules.canPay(state,item.materials??{}))))));
        }
      }
      const commonStock=rules.fishCount(fishing,rules.commonFish);
      cards.append(buttons(action('灵钱补精力 · 18','refillStaff',{payment:'coins'},!needsRefill||b.coins<18),
        action('灵鱼犒劳补满 · 1尾（现有 '+commonStock+' 尾）','refillStaff',{payment:'fish'},!needsRefill||!commonStock)));
    }
    if(bistroTab==='upgrade'){
      const next=rules.bistroLevels[b.level],furnace=rules.furnaces[b.furnaceLevel];
      const nextUnlock=['灵鲤培元膏、赤阳锻骨丹 · 中级员工','月华凝神丹、钟鲈破障金丹 · 首席员工',
        '贵客迎宾 · 九转化龙仙丹 · 全场赏银 +25%'];
      const hall=card('扩建青云丹阁 · Lv.'+b.level+(next?' → Lv.'+(b.level+1):''),
        next?next.name+' · '+next.stoves+' 尊炉、'+next.tables+' 张木案 · '+nextUnlock[b.level-1]:'已扩建至最高等级');
      if(next)hall.append(element('p','','所需 '+next.coins+' 灵钱 · 声望 '+next.exp),
        buttons(action('扩建丹阁','upgradeBistro',{},b.coins<next.coins||b.exp<next.exp)));
      const forge=card('升级炼丹炉灶 · Lv.'+b.furnaceLevel+(furnace?' → Lv.'+(b.furnaceLevel+1):''),
        furnace?furnace.name+' · 炼制速度 +'+Math.round((furnace.speed-1)*100)+'% · 双倍出丹 '+Math.round(furnace.double*100)+'%':
          '九龙神火炉 · 炼制速度 +65% · 双倍出丹 25%');
      if(furnace)forge.append(element('p','','所需 '+furnace.coins+' 灵钱 · '+costText(furnace.materials)),
        buttons(action('升级炼丹炉','upgradeFurnace',{},b.coins<furnace.coins||!rules.canPay(state,furnace.materials))));
    }
  }
  let compassPosition={x:49,y:62};
  function renderSeeking(state,scene,detail,{action,updates,busy}){
    const seeking=state.leisure.seeking,vein=seeking.vein;
    const lens=element('div','luopan-map');
    const scenery=scene.querySelector('.leisure-art');
    lens.append(scenery);
    scene.append(lens);
    const aperture=element('i','luopan-aperture');
    aperture.style.left=vein.x+'%';aperture.style.top=vein.y+'%';
    const compass=element('button','luopan-compass');
    compass.type='button';
    compass.setAttribute('aria-label','寻龙罗盘，用方向键移动');
    const image=element('img','luopan-art');image.src='ui-art/fengshui-compass.png';image.alt='';image.draggable=false;
    const rings=element('span','luopan-rings');rings.append(element('i'),element('i'));
    const needle=document.createElementNS('http://www.w3.org/2000/svg','svg');
    needle.setAttribute('viewBox','-30 -30 60 60');needle.setAttribute('aria-hidden','true');
    needle.classList.add('luopan-needle');
    needle.innerHTML='<path d="M-24 0 0 -5 26 0 0 5Z" fill="#56352a" stroke="#ffdc75"/><path d="M0 -5 26 0 0 5Z" fill="#fff2a0"/><circle r="3" fill="#fff7da"/>';
    compass.append(rings,image,needle);
    const gauge=element('output','luopan-gauge');
    lens.append(aperture,compass,gauge);

    const tools=element('div','luopan-tools'),energy=element('strong','luopan-energy');
    const dig=action('落铲寻脉','digVein');
    const shovel=element('img');shovel.src='ui-art/treasure-shovel.png';shovel.alt='';dig.prepend(shovel);
    const warning=element('p','luopan-warning');warning.setAttribute('role','status');
    const coin=action('注灵 · 25 丹坊灵钱','refillSeeking',{payment:'coins'});
    const sand=action('注灵 · 1 灵砂','refillSeeking',{payment:'sand'});
    tools.append(energy,dig,coin,sand);
    const movement=element('div','luopan-movement');
    movement.setAttribute('role','group');movement.setAttribute('aria-label','移动寻龙罗盘');
    const directions=[['←','左',-6,0],['↑','上',0,-6],['↓','下',0,6],['→','右',6,0]];
    for(const [symbol,direction,dx,dy] of directions){
      const move=element('button','leisure-choice',symbol);move.type='button';
      move.setAttribute('aria-label','向'+direction+'移动罗盘');
      move.onclick=()=>shift(dx,dy);movement.append(move);
    }
    const title=element('div','seeking-title');
    title.append(element('h3','','风水寻龙罗盘探脉'),movement);
    detail.append(title,tools,warning);
    const story=element('details','leisure-collection');
    const found=seeking.notes.length,total=rules.trail.length;
    story.append(element('summary','','渡灯旧事归档 · '+found+'/'+total));
    story.open=found===total&&!seeking.storyRead;
    if(found<total)story.append(element('p','',rules.landmarks[rules.trail[found]].clue));
    else if(!seeking.storyRead)story.append(action('翻阅渡灯旧事','readStory'));
    else story.append(element('p','','两盏灯分挂两岸。涨水时，船家先认旧渡的钟，再循云关那一点亮光靠岸。'),
      element('p','leisure-progression','归档奖励 · 云髓 +2 · 灵砂 +1 · 玄冰月兰种 +1 · 静修上限 90'));
    for(const place of seeking.notes){
      const entry=rules.landmarks[place];
      if(entry)story.append(element('p','',entry.name+' · '+entry.note));
    }
    const display=element('section','luopan-relics');
    display.append(element('h3','','古道奇珍录'));
    const shelf=element('ul','luopan-shelf');
    for(const [key,relic] of Object.entries(rules.relics)){
      const count=seeking.relics[key]??0,slot=element('li');
      slot.classList.toggle('is-found',count>0);
      slot.append(sheetMaterial(relic.icon),element('span','',relic.name),element('b','',count?'×'+count:'待寻'));
      shelf.append(slot);
    }
    display.append(shelf);detail.append(story,display);

    const messages=['气脉幽微 · 循针移盘','龙脉渐温 · 灵气汇聚','灵气激荡 · 可落铲寻脉！','★ 紫气冲霄 · 正中龙穴！（落铲必暴击）'];
    const wobble=[26,11,4,0],speed=[.002,.005,.012,0];
    const reduced=matchMedia('(prefers-reduced-motion: reduce)').matches;
    let x=compassPosition.x,y=compassPosition.y,drag=null,resonance=-1;
    const clamp=(value,min,max)=>Math.max(min,Math.min(max,value));
    function moveTo(nextX,nextY,direct=false){
      compassPosition={x:clamp(nextX,10,90),y:clamp(nextY,14,86)};
      if(direct){x=compassPosition.x;y=compassPosition.y;}
      warning.textContent='';
    }
    function shift(dx,dy){if(!busy)moveTo(compassPosition.x+dx,compassPosition.y+dy);}
    function position(event){
      const box=lens.getBoundingClientRect();
      return {x:(event.clientX-box.left)*100/box.width,y:(event.clientY-box.top)*100/box.height};
    }
    compass.addEventListener('pointerdown',event=>{
      if(busy||drag||event.button!==0)return;
      const point=position(event);
      drag={id:event.pointerId,x:x-point.x,y:y-point.y};
      compass.setPointerCapture(event.pointerId);
    });
    compass.addEventListener('pointermove',event=>{
      if(drag?.id!==event.pointerId)return;
      const point=position(event);moveTo(point.x+drag.x,point.y+drag.y,true);
    });
    compass.addEventListener('lostpointercapture',()=>{drag=null;});
    lens.addEventListener('click',event=>{
      if(busy||compass.contains(event.target))return;
      const point=position(event);moveTo(point.x,point.y);
    });
    compass.addEventListener('keydown',event=>{
      const index=['ArrowLeft','ArrowUp','ArrowDown','ArrowRight'].indexOf(event.key);
      if(index>=0){event.preventDefault();shift(...directions[index].slice(2));}
    });
    function tick(now){
      const {charges,seconds}=rules.seekingEnergy(seeking,now),limit=rules.seekingLimit;
      const label='寻龙灵力 '+charges+'/'+limit+(charges<limit?' · '+seconds+'秒':'');
      if(energy.textContent!==label)energy.textContent=label;
      dig.disabled=busy||!charges;
      coin.disabled=busy||charges>=limit||state.leisure.garden.bistro.coins<25;
      sand.disabled=busy||charges>=limit||state.sand<1;
    }
    updates.push(tick);
    dig.onclick=()=>{
      if(Math.hypot(vein.x-x,vein.y-y)>20){
        warning.textContent='此处灵气太淡，请移至「灵气激荡」再落铲。';
        return;
      }
      compassPosition={x,y};
      onAction({action:'digVein',x,y,id:vein.id});
    };
    let previous=performance.now(),width=0,height=0;
    compassResize=new ResizeObserver(([entry])=>({width,height}=entry.contentRect));
    compassResize.observe(lens);
    function paint(now){
      const mix=reduced?1:1-Math.exp(-Math.max(0,now-previous)/68);
      previous=now;
      x+=(compassPosition.x-x)*mix;y+=(compassPosition.y-y)*mix;
      const dx=vein.x-x,dy=vein.y-y,distance=Math.hypot(dx,dy);
      const level=distance>34?0:distance>18?1:distance>8.5?2:3;
      compass.style.transform='translate3d('+(x*width/100)+'px,'+(y*height/100)+'px,0)';
      const bearing=Math.atan2(dy*height,dx*width)*180/Math.PI;
      needle.style.transform='rotate('+((level===3?0:bearing)+(reduced?0:wobble[level]*Math.sin(now*speed[level])))+'deg)';
      if(level!==resonance){
        resonance=level;lens.dataset.resonance=level;gauge.textContent=messages[level];
      }
      frame=requestAnimationFrame(paint);
    }
    paint(previous);
  }
  function showExcavation(host,pick,result){
    const map=host.querySelector('.luopan-map');
    if(!map)return;
    const impact=element('div','luopan-impact');
    impact.style.left=pick.x+'%';impact.style.top=pick.y+'%';
    impact.classList.toggle('is-critical',result.critical);
    const shovel=element('img','luopan-strike');shovel.src='ui-art/treasure-shovel.png';shovel.alt='';
    const treasure=sheetMaterial(result.icon);treasure.classList.add('luopan-treasure');
    impact.append(shovel,treasure,element('b','',result.name));
    for(let i=0;i<12;i++){
      const spark=element('i');spark.style.setProperty('--angle',i*30+'deg');impact.append(spark);
    }
    map.append(impact);setTimeout(()=>impact.remove(),1600);
  }

  function render(state,gates,busy){
    close();
    selected??=Object.keys(rules.locations).find(key=>gates[key])??'fishing';
    const data=state.leisure??rules.initial(),updates=[];
    let controlIndex=0;
    const layout=element('div','leisure-layout');layout.dataset.leisure=selected;
    const choice=(label,active,choose)=>{
      const el=element('button','leisure-choice',label);el.type='button';el.disabled=busy;
      el.setAttribute('aria-pressed',String(active));
      el.dataset.leisureControl=String(controlIndex++);
      el.onclick=()=>{
        const host=layout.parentElement;
        choose();redraw();
        host?.querySelector('[data-leisure-control="'+el.dataset.leisureControl+'"]')?.focus({preventScroll:true});
      };
      return el;
    };
    const action=(label,command,options={},disabled=false)=>{
      const el=element('button','leisure-action',label);el.type='button';el.disabled=busy||disabled;
      el.dataset.leisureAction=command;
      el.dataset.leisureCommand=JSON.stringify({action:command,...options});
      el.onclick=()=>onAction({action:command,...options});
      return el;
    };
    const picker=(label,set)=>{
      const el=element('div','leisure-picker');el.setAttribute('role','group');el.setAttribute('aria-label',label);
      el.append(...set);return el;
    };
    const locations=[['fishing','旧渡垂钓'],['garden','灵田种药','plots'],
      ['garden','青云丹阁','furnace'],['seeking','古道寻踪']];
    const options=picker('选择闲修活动',locations.map(([id,label,view])=>{
      const el=choice(label,selected===id&&(!view||view===station),()=>select(id,view));
      el.dataset.leisureChoice=id;
      if(!gates[id]){el.classList.add('leisure-locked');el.setAttribute('aria-label',label+' · 未开放');}
      return el;
    }));
    options.classList.add('leisure-nav');
    const scene=element('div','leisure-scene');
    const image=element('img','leisure-art');image.alt='';image.draggable=false;
    image.src=selected==='fishing'?art.ferry:selected==='garden'?(station==='plots'?'scene-art/herb-farm-iso.jpg':'scene-art/alchemy-bistro-iso.jpg'):'scene-art/ancient-road.jpg';
    const location=rules.locations[selected];
    scene.append(image,options);
    if(selected!=='garden'||station!=='furnace')scene.append(element('strong','leisure-placard',location.place));
    const detail=element('section','leisure-detail');
    layout.append(scene,detail);
    if(!gates[selected]){
      detail.append(element('h3','',location.name),element('p','',location.locked));
      return layout;
    }
    if(selected==='fishing'){
      const fishing=data.fishing,cast=fishing.cast;
      scene.classList.add('fishing-stage');
      const rod=sprite('ui-art/fishing-rod-fg.png','fishing-rod-fg');
      const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
      svg.setAttribute('class','fishing-line-svg');svg.setAttribute('viewBox','0 0 100 100');
      svg.setAttribute('preserveAspectRatio','none');svg.setAttribute('aria-hidden','true');
      const line=document.createElementNS(svg.namespaceURI,'path');line.setAttribute('class','fishing-line-path');
      svg.append(line);
      const float=element('span','fishing-float');
      float.setAttribute('aria-hidden','true');
      float.append(sprite('ui-art/fishing-float.png','fishing-float-img'));
      const prompt=element('p','fishing-prompt','浮漂平稳');prompt.setAttribute('role','status');
      scene.append(rod,svg,float,prompt);
      const result=fishing.result;
      if(result?.outcome==='edge'&&Date.now()-result.at<900){
        const splash=element('span','fishing-slip-splash');
        splash.dataset.spot=result.spot;
        scene.append(splash);
      }
      if(result?.id&&Date.now()-result.at<1850){
        const reveal=element('div','fishing-reveal');
        reveal.dataset.outcome=result.outcome;
        reveal.style.animationDelay=-(Date.now()-result.at)+'ms';
        reveal.append(sprite(rules.fishImage(result.id),'',rules.fish[result.id].name),
          element('b','',result.outcome==='crit'?(rules.fish[result.id].quality>=4?'★ 鱼王绝杀暴击':'★ 暴击起竿！双倍渔获'):'稳妥起竿'),
          element('span','','【'+rules.fish[result.id].name+'】×'+result.amount+' · 已入鱼篓供丹阁入药'));
        scene.append(reveal);
        updates.push(now=>{if(now-result.at>=1850)reveal.remove();});
      }
      detail.append(bountyBanner(data.garden,fishing,action));
      if(fishing.trap){
        const trap=element('div','leisure-banner fish-trap'),label=element('p','');
        const claim=action('一键收篓','claimTrap');
        trap.append(label,claim);detail.append(trap);
        updates.push(now=>{
          const stock=rules.trapStock(fishing.trap,now);
          const text='岸边竹筌 · 已入篓 '+stock+'/10 尾';
          if(label.textContent!==text)label.textContent=text;
          claim.disabled=busy||!stock;
        });
      }
      detail.append(element('h3','','下竿地点'));
      const spotOptions=Object.entries(rules.spots).map(([id,item])=>{
        const available=rules.hasSpot(fishing,id);
        const el=choice(item.name,spot===id,()=>{spot=id;});el.dataset.spot=id;
        el.disabled=busy||!available;
        if(!available)el.setAttribute('aria-label',item.name+' · 未开放');
        return el;
      });
      const spotPicker=picker('下竿地点',spotOptions);spotPicker.classList.add('fishing-spots');
      detail.append(spotPicker,element('p','',rules.spots[spot].hint));
      const baitOptions=Object.entries(rules.baits).map(([id,item])=>{
        const available=rules.hasBait(fishing,id);
        const el=choice(item.name,bait===id,()=>{bait=id;});el.dataset.bait=id;
        el.disabled=busy||!available;
        if(!available)el.textContent+=' · 未开放';
        return el;
      });
      detail.append(picker('鱼饵',baitOptions));
      if(bait==='paste')detail.append(picker('灵香丹饵支付方式',[
        choice('自动支付',payment==='auto',()=>{payment='auto';}),
        choice('8 丹坊灵钱',payment==='coins',()=>{payment='coins';}),
        choice('4 修为',payment==='cultivation',()=>{payment='cultivation';})
      ]));
      const pickHint=Object.keys(fishing.caught).length?'选好钓点和鱼饵再甩竿':'许舟说，浅滩先用碎米试一竿。';
      const active=cast&&Date.now()<cast.endsAt;
      const canPayBait=bait!=='paste'||(payment!=='cultivation'&&(data.garden.bistro?.coins??0)>=8)||
        (payment!=='coins'&&state.cultivation>=4);
      detail.append(element('p','','鱼饵：'+(bait==='paste'?'每竿 8 丹坊灵钱或 4 修为 · 灵钱 '+(data.garden.bistro?.coins??0):
        '免费')+(rules.canCast(spot,bait)?'':' · 此处鱼群不吃该饵')));
      const castButton=action('甩竿','cast',{spot,bait,payment},!rules.canCast(spot,bait)||!canPayBait);
      const profile=active?rules.qteProfile(cast):null;
      const boss=active&&cast.hooked.quality>=4;
      if(boss)scene.dataset.bossStage=cast.stage;
      const reelButton=action(boss?(cast.stage===1?'刺鱼定钩！':'绝杀收线！'):'起竿！','reel');
      let paintedCursor=0;
      reelButton.onclick=()=>cast&&onAction({action:'reel',cursor:paintedCursor});
      const qte=element('div','fishing-qte');
      const track=element('div','fishing-qte-track'),cursor=element('i','fishing-qte-cursor');
      if(profile?.crit){
        const [start,end]=profile.crit;
        const zone=element('span','fishing-qte-crit',boss?'★ 绝杀':'★ 暴击');
        zone.style.insetInline=start*100+'% '+(1-end)*100+'%';
        track.append(zone);
      }
      track.append(cursor);
      const time=element('progress','fishing-qte-time');
      time.max=2800;time.setAttribute('aria-label','起竿剩余时间');
      qte.append(element('b','fishing-qte-heading',profile?.prompt??''),track,time,reelButton);
      scene.append(qte);
      const control=element('div','leisure-actions');control.append(castButton);detail.append(control);
      const points={shallow:[66,67],bend:[49,72],pool:[81,61]};
      let tip=[85,54];
      function animate(now){
        const inWater=cast&&now<cast.endsAt;
        const age=cast?now-cast.startedAt:0;
        const mode=!inWater?'idle':age<420?'casting':now>=cast.biteAt?'bite':'nibble';
        const remaining=cast?cast.biteAt-now:0;
        const twitch=(remaining>540&&remaining<670)||(remaining>190&&remaining<300);
        if(scene.dataset.float!==mode){
          scene.dataset.float=mode;
          qte.hidden=mode!=='bite';
          castButton.hidden=!!inWater;
          for(const option of [...spotOptions,...baitOptions]){
            const available=option.dataset.spot?rules.hasSpot(fishing,option.dataset.spot):rules.hasBait(fishing,option.dataset.bait);
            option.disabled=busy||!!inWater||!available;
          }
        }
        const message=mode==='casting'?'甩竿入水':mode==='nibble'?(twitch?'轻啄试探…莫急':'等浮漂下沉'):
          mode==='bite'?profile.prompt:result?.outcome==='edge'&&now-result.at<2000?'擦钩脱线 · 大鱼摆尾溜走！':
          active?'鱼脱钩了，可以再甩一竿':pickHint;
        if(prompt.textContent!==message)prompt.textContent=message;
        if(!inWater)return;
        // The rod artwork points from the handle at the lower right to the upper left.
        if(scene.clientWidth&&rod.offsetWidth){
          const transform=getComputedStyle(rod).transform;
          const matrix=new DOMMatrix(transform==='none'?undefined:transform);
          const originX=rod.offsetWidth*.85,originY=rod.offsetHeight*.90;
          const point=matrix.transformPoint(new DOMPoint(rod.offsetWidth*.015-originX,rod.offsetHeight*.03-originY));
          tip=[(rod.offsetLeft+originX+point.x)*100/scene.clientWidth,(rod.offsetTop+originY+point.y)*100/scene.clientHeight];
        }
        let [x,y]=points[cast.spot];
        const flight=Math.max(0,Math.min(1,age/420));
        if(mode==='casting'){
          x=tip[0]+(x-tip[0])*flight;
          y=tip[1]+(y-tip[1])*flight-Math.sin(flight*Math.PI)*22;
        }else if(mode==='bite'){
          y+=Math.min(1,(now-cast.biteAt)/160)*3+Math.sin(now/58)*.3;
          paintedCursor=rules.qteCursor(cast,now);
          qte.style.setProperty('--qte-pos',paintedCursor*100+'%');
          time.value=Math.max(0,cast.endsAt-now);
        }else y+=Math.sin(age/120)*.65+(twitch?1.8:0);
        float.style.left=x+'%';float.style.top=y+'%';
        const [rx,ry]=tip;
        line.setAttribute('d',mode==='bite'?'M '+rx+' '+ry+' L '+x+' '+y:
          'M '+rx+' '+ry+' Q '+((rx+x)/2)+' '+((ry+y)/2+(mode==='casting'?-15:9))+' '+x+' '+y);
      }
      animate(Date.now());
      if(active||result?.outcome==='edge'){
        const loop=()=>{
          const now=Date.now();animate(now);
          if(now<Math.max(cast?.endsAt??0,(result?.at??0)+2000))frame=requestAnimationFrame(loop);
        };
        frame=requestAnimationFrame(loop);
      }
      const bonus=rules.fishBonus(fishing),stock=rules.fishCount(fishing);
      const basket=element('div','fish-basket');
      for(const [id,item] of Object.entries(rules.fish)){
        if(!fishing.inventory[id])continue;
        const entry=element('span','fish-basket-item');
        entry.dataset.quality=item.quality;
        entry.append(sprite(rules.fishImage(id),'',item.name),element('b','','×'+fishing.inventory[id]));
        entry.title=item.name+' · '+rules.fishGrades[item.quality];
        basket.append(entry);
      }
      detail.append(element('h3','','鱼篓库存 · '+stock+' 尾'),basket,
        element('p','','鱼篓灵鱼可直接供给【青云丹阁】合炼高价鱼珍灵丹，也可换铁矿或投喂同门。'),
        element('p','leisure-progression','鱼谱加成：永久气血 +'+bonus.hp+' · 永久攻击 +'+bonus.attack));
      if(stock>0)detail.append(action('灵鱼换种 · 2 尾换 1 玄冰月兰种','exchangeFishSeed',{},stock<2),
        action('灵鱼换材 · 1 尾换 1 玄铁精矿','exchangeFish'),
        action('投喂同门 · 2 尾得心得、修为和灵砂','feedFish',{},stock<2));
      const collection=element('details','leisure-collection');
      collection.append(element('summary','','旧渡鱼谱 · '+Object.keys(fishing.caught).length+' / '+Object.keys(rules.fish).length));
      for(const [id,area] of Object.entries(rules.spots)){
        const line=element('p','');
        line.append(element('b','',area.name+'　'),document.createTextNode(area.fish.map(fishId=>
          rules.fish[fishId].name+'（'+rules.fishGrades[rules.fish[fishId].quality]+'）'+(fishing.caught[fishId]?' ×'+fishing.caught[fishId]:' · 未收录')+
          (fishing.records[fishId]?' · 最佳 '+rules.fishSize(fishing.records[fishId]):'')).join('、')));
        if(!rules.hasSpot(fishing,id))line.append(document.createTextNode(id==='bend'?' · 浅滩有渔获后开放':' · 钓到回纹鲤和芦影鳊后开放'));
        collection.append(line);
      }
      if(!rules.hasBait(fishing,'reed'))collection.append(element('p','','集齐钟亭浅滩鱼谱，解锁芦苇虫和岸边竹筌。'));
      detail.append(collection);
    }
    if(selected==='garden'){
      const garden=data.garden;
      scene.dataset.gardenTab=station==='plots'?'beds':'brew';
      if(station==='plots'){
        const fields=element('div','iso-farm-field');
        fields.setAttribute('role','group');fields.setAttribute('aria-label','灵田');
        const hint=element('p','seed-hint');hint.setAttribute('role','status');
        garden.plots.slice(0,12).forEach((crop,index)=>{
          const row=Math.floor(index/3),col=index%3;
          const tile=element('div','iso-tile'),field=element('button','iso-plot');
          tile.style.setProperty('--iso-column',col-row+.5);
          tile.style.setProperty('--iso-row',col+row);
          field.type='button';field.disabled=busy;field.dataset.bed=String(index);
          field.setAttribute('aria-pressed',String(bed===index));
          const name='第 '+(index+1)+' 畦',open=rules.plotOpen(state,index);
          const soil=sprite(open?'ui-art/soil-tile-iso.png':'ui-art/soil-locked-iso.png','iso-soil');
          field.setAttribute('aria-label',name+' · '+(crop?rules.herbs[crop.herb].name:open?'待播种':'待开垦荒畦'));
          field.append(soil);
          tile.append(field);fields.append(tile);
          if(!crop)tile.append(element('span','iso-status',open?name:'待开垦'));
          if(!open)tile.classList.add('iso-locked');
          field.onclick=()=>{
            const already=bed===index;
            bed=index;
            if(crop&&Date.now()>=crop.readyAt)return onAction({action:'harvest',bed});
            if(crop&&!crop.watered&&already)return onAction({action:'waterPlot',bed});
            if(!crop&&open&&garden.seeds[herb]>0)return onAction({action:'plant',bed,herb});
            const host=layout.parentElement;
            redraw();
            host?.querySelector('.iso-plot[data-bed="'+index+'"]')?.focus({preventScroll:true});
          };
          if(!crop)return;
          const item=rules.herbs[crop.herb];
          const cropWrap=element('div','iso-crop-wrap'),plant=element('img','iso-crop');
          const ring=element('i','herb-growth-ring'),time=element('span','iso-status');
          ring.setAttribute('aria-hidden','true');plant.alt='';plant.draggable=false;
          const water=action('💧灵泉','waterPlot',{bed:index});
          water.classList.add('iso-water');water.setAttribute('aria-label',name+' 灵泉浇灌');
          water.onclick=()=>{bed=index;return onAction({action:'waterPlot',bed});};
          cropWrap.append(ring,plant);tile.append(cropWrap,time,water);
          cropWrap.dataset.tone=item.tone??'';
          updates.push(now=>{
            const ready=now>=crop.readyAt;
            tile.dataset.growth=ready?'ready':'growing';
            const sprite=ready?item.sprite??'herb-mature':'herb-sprout';
            const src='ui-art/'+sprite+'.png';
            if(plant.getAttribute('src')!==src)plant.src=src;
            time.textContent=ready?'可采收':Math.ceil((crop.readyAt-now)/1000)+'s';
            field.setAttribute('aria-label',name+' · '+item.name+' · '+time.textContent);
            ring.hidden=ready;water.hidden=ready||!!crop.watered;
            const duration=rules.growthDuration(index,crop.herb);
            ring.style.setProperty('--growth',Math.max(0,Math.min(1,1-(crop.readyAt-now)/duration))*360+'deg');
          });
        });
        scene.append(fields);
        const crop=garden.plots[bed],open=rules.plotOpen(state,bed);
        const materialCost=cost=>trainingRules.rewardItems(cost).map(({name,amount})=>name+' ×'+amount).join(' + ');
        const fertility=rules.reclamation[bed]?.speed;
        if(!open){
          const {coins,cost,fish,source}=rules.reclamation[bed];
          const inputs=['丹坊灵钱 ×'+coins];
          if(cost)inputs.push(materialCost(cost));
          if(fish)inputs.push(rules.fishGrades[rules.fish[fish.ids[0]].quality]+'灵鱼 ×'+fish.amount+
            '（'+fish.ids.map(id=>rules.fish[id].name).join('／')+'）');
          const reclaim=element('div','leisure-banner plot-reclamation');
          reclaim.append(element('h3','','第 '+(bed+1)+' 畦 · 待开垦荒畦'),element('p','',inputs.join(' + ')),
            element('p','','材料来源 · '+source),
            element('p','',fertility?(fertility===25?'仙脉沃土':'灵脉沃土')+' · 生长提速 '+fertility+'%':'普通灵田 · 标准生长速度'),
            action('开垦第 '+(bed+1)+' 畦','reclaimPlot',{bed},!rules.canReclaim(state,bed)));
          detail.append(reclaim);
        }else if(fertility)detail.append(element('p','seed-hint',(fertility===25?'仙脉沃土':'灵脉沃土')+' · 生长提速 '+fertility+'%'));
        detail.append(picker('灵田操作',[
          choice('灵种囊 · 播种',seedTab==='sow',()=>{seedTab='sow';}),
          choice('育种台 · 领种',seedTab==='breed',()=>{seedTab='breed';})
        ]));
        if(seedTab==='sow'){
          const cards=picker('选择灵种',Object.entries(rules.herbs).map(([id,item])=>{
            const el=choice('',herb===id,()=>{herb=id;});
            el.dataset.herb=id;el.dataset.quality=item.quality;
            const icon=sheetMaterial('seed_'+id);
            el.append(icon,element('span','seed-quality',item.quality),element('strong','',item.seed),
              element('span','seed-stock','×'+garden.seeds[id]+' · '+Math.ceil(rules.growthDuration(bed,id)/1000)+'秒'),element('small','',item.source));
            return el;
          }));
          cards.classList.add('seed-cards');detail.append(cards);
          if(open&&!crop&&!garden.seeds[herb]){
            hint.textContent=rules.herbs[herb].seed+'已用完。可到育种台领种，或通过'+rules.herbs[herb].source+'获取。';
            detail.append(hint);
          }
        }else{
          const rows=element('div','seed-recipes');
          for(const [id,item] of Object.entries(rules.seedRecipes)){
            const inputs=Object.entries(item.seeds??{}).map(([key,amount])=>rules.herbs[key].seed+' ×'+amount);
            if(item.resources)inputs.push(materialCost(item.resources));
            if(item.fish)inputs.push(item.fish+' 尾富余灵鱼');
            const row=element('div','seed-recipe'),button=action(item.name,'breedSeed',{herb:id},!rules.canBreed(state,id));
            row.append(button,element('span','',inputs.join(' + ')+' → '+rules.herbs[item.herb??id].seed+' ×'+item.amount));
            rows.append(row);
          }
          detail.append(rows,element('p','seed-hint','灵种产出总览 · 挂机、差事与游历产凡灵种；历练塔、深潭垂钓与育种台产宝品灵种。'),
            element('p','seed-hint','雷云秘境、高层历练塔、宝品收获变异（25%）及仙种凝育产九叶紫芝种。'));
        }
        const controls=element('div','leisure-actions iso-actions');
        const harvestAll=action('一键全收','harvestAll');
        updates.push(now=>{harvestAll.disabled=busy||!garden.plots.some(crop=>crop&&now>=crop.readyAt);});
        if(crop){
          const harvest=action('收获','harvest',{bed}),water=action('灵泉浇灌（提速35%）','waterPlot',{bed});
          water.title='减少剩余时间的 35%，至少缩短 10 秒，最多直接催熟。';
          controls.append(water,harvest);
          updates.push(now=>{
            const ready=now>=crop.readyAt;
            harvest.hidden=!ready;water.hidden=ready||!!crop.watered;
          });
        }else if(open)controls.append(action('播种','plant',{bed,herb},!garden.seeds[herb]));
        controls.append(harvestAll,action('一键补种','plantAll',{herb},
          !garden.seeds[herb]||!garden.plots.some((crop,index)=>!crop&&rules.plotOpen(state,index))));
        detail.append(controls);
      }else renderBistro(state,scene,detail,{action,choice,picker,updates,busy});
    }
    if(selected==='seeking')renderSeeking(state,scene,detail,{action,updates,busy});
     if(updates.length){
      const tick=()=>{const now=Date.now();for(const update of updates)update(now);};
      tick();timer=setInterval(tick,100);
    }
    return layout;
  }
  return {render,close,select,showExcavation,onSelect(callback){redraw=callback;}};
}
