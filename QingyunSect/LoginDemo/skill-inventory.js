// Keep materials, recipes and chapter rewards atomic in the player store.
const skillInventory=(()=>{
  let database;
  const config=window.qingyunBookStart.progression;
  const interval=config.idleSeconds*1000;
  const qualityName=quality=>['','一品','二品','三品','四品','五品'][quality]||quality+' 品';
  const unlockedBooks=[...new Set(Object.values(config.bookPools).flat())].filter(id=>
    window.localBattleSkillIds.includes(skillRules.resolve(id,1,0)?.skill));
  const ownedRank=(state,id)=>state.books[id]?.rank??0;
  const orbs=(state,quality)=>state.orbs?.[quality]??0;
  function addOrbs(state,quality,count){
    (state.orbs??={})[quality]=orbs(state,quality)+count;
  }
  function addBook(state,id,count=1){
    const book=state.books[id]??={count:0,advance:1,level:0};
    book.count+=count;
  }
  function random(limit){
    const values=new Uint32Array(1),ceiling=2**32-(2**32%limit);
    do{crypto.getRandomValues(values);}while(values[0]>=ceiling);
    return values[0]%limit;
  }
  function open(){
    if(!database)database=new Promise((resolve,reject)=>{
      const req=indexedDB.open('qingyun-cultivation',1);
      req.onupgradeneeded=()=>req.result.createObjectStore('player');
      req.onsuccess=()=>{const db=req.result;db.onversionchange=()=>{db.close();database=null;};resolve(db);};
      req.onerror=()=>{database=null;reject(req.error);};
    });
    return database;
  }
  function initial(){
    const start=window.qingyunBookStart,slots=start.startingBooks;
    const books={};
    for(const id of slots)books[id]={count:1,advance:1,level:0};
    const state={books,slots:Array.from({length:6},(_,i)=>slots[i]||0),orbs:{}};
    for(const item of start.extraBooks)addBook(state,item.book,item.count);
    return state;
  }
  const bookKey='books-v1',trainingKey='training-v1';
  async function transaction(entries,change){
    const db=await open();
    return new Promise((resolve,reject)=>{
      const tx=db.transaction('player','readwrite'),store=tx.objectStore('player');
      const values=new Map(),states=[];let reason,result;
      for(const [key,create] of entries){
        const req=store.get(key);
        req.onsuccess=()=>{
          try{
            values.set(key,{fresh:!req.result,state:req.result??create()});
            if(values.size!==entries.length)return;
            for(const [key] of entries)states.push(values.get(key).state);
            result=change?.(...states);
            for(const [key,{fresh,state}] of values)if(change||fresh)store.put(state,key);
          }catch(err){reason=err;tx.abort();}
        };
      }
      tx.oncomplete=()=>resolve({states,result});
      tx.onabort=()=>reject(reason||tx.error||Error('背包未保存'));
    });
  }
  async function transact(change,key=bookKey,create=initial){
    const {states}=await transaction([[key,create]],change);
    return states[0];
  }
  function loadout(state){
    return state.slots.flatMap((book,slot)=>{
      if(!Number.isInteger(book)||!book)return [];
      const item=state.books[book];
      if(!item?.count)throw Error('出战功法缺少藏本 '+book);
      return [{book,slot,advance:item.advance,level:item.level,rank:ownedRank(state,book)}];
    });
  }
  function recipe(ids){
    const books=ids.map(id=>skillRules.books.get(id));
    if(books.length!==2||books.some(book=>!book))throw Error('请选择两本武学书');
    const quality=books[0].quality;
    if(books[1].quality!==quality)throw Error('两本书必须同品阶');
    if(books.some(book=>!unlockedBooks.includes(book.id)))throw Error('这本书当前无法作为合成材料');
    const next=unlockedBooks.filter(id=>skillRules.books.get(id).quality===quality+1);
    if(!next.length)throw Error('当前试玩尚未开放更高品阶书池');
    const fixed=skillRules.fixedRecipes(ids).concat(skillRules.fixedRecipes([...ids].reverse()))
      .find(row=>window.qingyunBookStart.openRecipeLevels.includes(row.level_id)&&row.success===1000&&
        !row.limited_time&&!row.requirement&&!row.add&&!row.special_prop&&!row.safety&&!row.item&&!row.number&&
        row.success_item?.length===1&&row.success_item[0][0]===4&&row.success_item[0][2]===1&&next.includes(row.success_item[0][1]));
    return {quality,next,chance:fixed?100:config.composeChance,fixed:fixed?.success_item[0][1]};
  }
  function ingredients(ids){
    const counts=new Map();
    for(const id of ids)counts.set(id,(counts.get(id)||0)+1);
    return counts;
  }
  function check(state,ids){
    const row=recipe(ids);
    for(const [id,count] of ingredients(ids))
      if(spare(state,id)<count)throw Error('可用材料不足，还需要'+skillRules.books.get(id).name+' × '+count);
    return row;
  }
  async function craft(ids){
    const {states:[state],result}=await transaction([[bookKey,initial]],state=>{
      const row=check(state,ids);
      for(const [id,count] of ingredients(ids)){
        state.books[id].count-=count;
        if(!state.books[id].count)delete state.books[id];
      }
      if(row.fixed||random(100)<row.chance){
        const book=row.fixed??row.next[random(row.next.length)];
        addBook(state,book);
        return {book};
      }
      addOrbs(state,row.quality,1);
      return {quality:row.quality};
    });
    return {state,...result};
  }
  function spare(state,id){
    return Math.max(0,(state.books[id]?.count||0)-(state.slots.includes(id)||ownedRank(state,id)>0?1:0));
  }
  const orbQualities=Object.keys(config.bookPools).map(Number);
  function mergeOrbs(quality){
    return transact(state=>{
      if(!orbQualities.includes(quality)||!orbQualities.includes(quality+1))throw Error('当前品阶无法继续合珠');
      if(orbs(state,quality)<2)throw Error('需要两颗'+qualityName(quality)+'经验珠');
      addOrbs(state,quality,-2);addOrbs(state,quality+1,1);
    });
  }
  function rankInfo(state,id){
    if(!state.books[id]?.count||!unlockedBooks.includes(id))return null;
    const rank=ownedRank(state,id),quality=skillRules.books.get(id).quality;
    return {rank,quality,cost:config.rankCosts[rank],power:rank*config.powerPerRank};
  }
  function feed(id,sourceQuality){
    return transact(state=>{
      const info=rankInfo(state,id);
      if(!info?.cost)throw Error('该武学当前无法继续升重');
      if(sourceQuality!==undefined&&sourceQuality!==info.quality)
        throw Error('这本书需要'+qualityName(info.quality)+'经验珠');
      if(orbs(state,info.quality)<info.cost)throw Error('需要 '+info.cost+' 颗'+qualityName(info.quality)+'经验珠');
      addOrbs(state,info.quality,-info.cost);
      state.books[id].rank=info.rank+1;
    });
  }
  function arrange(id,slot,arts=[],from){
    return transact(state=>{
      if(!Number.isInteger(slot)||slot<0||slot>=state.slots.length)throw Error('请选择有效的上排位置');
      if(from?.slot!==undefined&&state.slots[from.slot]!==from.id)throw Error('武学位置已变动');
      const old=state.slots.indexOf(id);
      if(typeof id==='string'){
        if(!arts.includes(id))throw Error('尚未学会这门武学');
      }else if(id){
        const item=state.books[id];
        if(!item?.count||!window.localBattleSkillIds.includes(skillRules.resolve(id,item.advance,item.level)?.skill))
          throw Error('这本书目前仅可用作合成材料');
      }
      if(id&&old>=0)state.slots[old]=state.slots[slot];
      state.slots[slot]=id;
    });
  }
  function readForBattle(arts,previousArt){
    if(!arts.includes(previousArt))return transact();
    return transact(state=>{
      if(state.boardVersion)return;
      const free=state.slots.indexOf(0);
      if(free>=0&&!state.slots.includes(previousArt))state.slots[free]=previousArt;
      state.boardVersion=1;
    });
  }
  async function reset(){
    const db=await open();
    return new Promise((resolve,reject)=>{
      const tx=db.transaction('player','readwrite'),store=tx.objectStore('player');
      store.delete('books-v1');store.delete('training-v1');
      tx.oncomplete=resolve;tx.onabort=()=>reject(tx.error||Error('清理失败'));
    });
  }
  const training=change=>transact(change,trainingKey,trainingRules.initial);
  function progress(){
    try{return JSON.parse(localStorage.getItem(trainingRules.storeKey))??{};}
    catch(_){return {};}
  }
  function idleTier(clears){
    return config.idleTiers.findLast(tier=>Object.hasOwn(clears,tier.stage)||
      (tier.stage==='2-2b'&&Object.hasOwn(clears,'2-2'))||(tier.stage==='3-2'&&Object.hasOwn(clears,'3-3')));
  }
  const idleBiomes={
    qi:{name:'悟道参玄',place:'云松境',art:'scene-art/diorama-qi.jpg',target:'山妖幻影',hint:'修为 ×1.35 · 经验珠 +1'},
    mine:{name:'寻脉采矿',place:'星铁涧',art:'scene-art/diorama-mine.jpg',target:'灵矿',hint:'玄铁增产 · 星纹石提速'},
    herb:{name:'搜山觅种',place:'药溪谷',art:'scene-art/diorama-herb.jpg',target:'仙草',hint:'双倍草种 · 结赤阳月兰'}
  };
  const idleVeins={'1-3':'旧渡雾滩 · 一阶灵脉','2-2':'古道松阴 · 二阶灵脉','2-2b':'古道松阴 · 二阶灵脉','3-2':'断碑剑坪 · 三阶灵脉',
    '3-3':'断碑剑坪 · 三阶灵脉','5-2':'云关石径 · 四阶灵脉','8-1':'紫霄云巅 · 五阶灵脉','8-3':'九霄剑阙 · 六阶灵脉'};
  const idleEvents={
    pineSword:['古松剑痕','松针无风自落，树下半截剑痕仍有剑鸣。',['循痕悟剑',{books:1,orbs:2}],['静坐听松',{cultivation:20,coins:20}]],
    ferryHermit:['雾渡散修','渡口有散修煮茶，案头放着一只旧药囊。',['与客论道',{orbs:4}],['替客拾薪',{coins:40,seed_dew:2}]],
    coldClam:['寒潭灵蚌','潭中灵蚌开合，吐出一线霜光。',['引水探蚌',{starstone:1,iron:3}],['沿岸采籽',{seed_dew:2,seed_moon:1}]],
    ruinStove:['荒祠残炉','祠中丹炉尚温，炉旁凝着火红的籽。',['收炉中残材',{iron:5,coins:15}],['拾炉旁火种',{seed_crimson:2}]],
    starFall:['断崖星陨','星屑落在崖腰，石缝中夹着片玉简。',['拾取星屑',{starstone:2}],['拓印玉简',{books:1,orbs:1}]],
    bambooCase:['竹林书箧','竹梢悬一竹箧，箧尾缀着两串灵钱。',['解箧读书',{books:1,orbs:2}],['取钱留箧',{coins:55}]]
  };
  const boostCosts=[0,35,60], idleDay=now=>Math.floor((now+8*3600000)/86400000);
  const pendingCount=idle=>Object.values(idle.pending).reduce((total,n)=>total+n,0);
  function addEventShares(idle,shares){
    idle.eventCarry+=shares;
    while(idle.eventCarry>=6&&idle.events.length<2){
      idle.eventCarry-=6;
      const order=idle.eventOrder??Object.keys(idleEvents);
      let index=idle.eventIndex??0;
      while(idle.events.includes(order[index]))index=(index+1)%order.length;
      idle.events.push(order[index]);
      idle.eventIndex=(index+1)%order.length;
    }
    idle.eventCarry%=6;
  }
  function regenIdle(idle,key,max,period,now){
    const clock=key+'At', steps=Math.floor(Math.max(0,now-idle[clock])/period);
    if(idle[key]>=max){idle[clock]=now;return;}
    idle[key]=Math.min(max,idle[key]+steps);
    idle[clock]=idle[key]===max?now:idle[clock]+steps*period;
  }
  function trackIdle(bag,state,clears,now){
    const tier=idleTier(clears);
    if(!tier)return;
    const idle=bag.idle??={since:now,tier:tier.stage,pending:{}};
    if(!idle.v2)Object.assign(idle,{v2:true,focus:'qi',events:['pineSword'],eventCarry:0,
      crystalEnergy:4,crystalEnergyAt:now,wispEnergy:5,wispEnergyAt:now,focusCarry:{}});
    if(!idle.eventOrder){
      const pool=Object.keys(idleEvents);
      idle.eventOrder=[];
      while(pool.length)idle.eventOrder.push(pool.splice(random(pool.length),1)[0]);
    }
    if(!idle.patrolMerged&&state.patrol){
      idle.patrolReserve=trainingRules.legacyPatrolShares(state.patrol,now);
      idle.patrolMerged=true;
    }
    delete state.patrol;
    const stored=config.idleTiers.find(candidate=>candidate.stage===idle.tier)??tier;
    const elapsed=Math.max(0,now-idle.since),steps=Math.floor(elapsed/interval);
    const accrued=Math.max(0,Math.min(steps,config.idleLimit-pendingCount(idle)));
    if(accrued){
      idle.pending[stored.stage]=(idle.pending[stored.stage]??0)+accrued;
      addEventShares(idle,accrued);
    }
    if(steps)idle.since=now-elapsed%interval;
    if(idle.tier!==tier.stage){idle.tier=tier.stage;idle.since=now;}
    const merged=Math.min(idle.patrolReserve??0,Math.max(0,config.idleLimit+5-pendingCount(idle)));
    if(merged){
      idle.pending[tier.stage]=(idle.pending[tier.stage]??0)+merged;
      idle.patrolReserve-=merged;
      addEventShares(idle,merged);
    }
    regenIdle(idle,'crystalEnergy',6,40000,now);
    regenIdle(idle,'wispEnergy',8,25000,now);
  }
  function idleTotals(idle,pending,state,carry){
    const receipt={cultivation:0,books:0,orbs:0,iron:0};
    const extra=(key,n)=>{if(n)receipt[key]=(receipt[key]??0)+n;};
    const periodic=(key,steps,every)=>{
      const total=steps+(carry[key]??0);
      carry[key]=total%every;
      return Math.floor(total/every);
    };
    const gear=trainingRules.gearBonus(state).idleQi,guard=idleCompanion(state);
    const dewTier=config.idleTiers.findIndex(tier=>tier.stage==='5-2');
    for(const [index,tier] of config.idleTiers.entries()){
      const steps=pending[tier.stage]??0;
      if(!steps)continue;
      const qi=Math.ceil((tier.cultivation+gear)*(idle.focus==='qi'?1.35:1));
      receipt.cultivation+=steps*qi;
      receipt.books+=steps*tier.books;
      receipt.orbs+=steps*(tier.orbs+(idle.focus==='qi'?1:0));
      receipt.iron+=steps*(idle.focus==='mine'?Math.max(tier.iron+1,Math.ceil(tier.iron*1.6)):tier.iron);
      extra('seed_mist',steps*(idle.focus==='herb'?2:1));
      if(idle.focus==='herb'){
        const herbs=periodic('herbPair',steps,2);
        extra('seed_dew',herbs);extra('herb_mist',herbs);
        extra('seed_crimson',periodic('herbCrimson',steps,5));
        if(index>=dewTier)extra('seed_moon',periodic('herbMoon',steps,8));
      }else if(index>=dewTier)extra('seed_dew',periodic('dew',steps,3));
      if(idle.focus==='mine')extra('starstone',periodic('mineStar:'+tier.stage,steps,Math.max(2,(tier.starEvery||6)-2)));
      else if(tier.starEvery)extra('starstone',periodic('star',steps,tier.starEvery));
    }
    if(guard)receipt.cultivation+=Math.ceil(receipt.cultivation*guard.bonusPct/100);
    return receipt;
  }
  function idleCompanion(state){
    const id=state.ally;
    if(Object.hasOwn(trainingRules.companions,id)){
      return {id,name:trainingRules.companions[id],portrait:'ui-art/companion-'+id+'.png',bonusPct:15+5*(state.allyRank||0)};
    }
  }
  function idleOffer(bag,now=Date.now(),state){
    const idle=bag?.idle;if(!idle)return null;
    const tier=config.idleTiers.find(tier=>tier.stage===idle.tier);
    const pending=pendingCount(idle),elapsed=Math.max(0,now-idle.since);
    const added=Math.max(0,Math.min(config.idleLimit-pending,Math.floor(elapsed/interval)));
    const ticks=pending+added,nextAt=now+interval-elapsed%interval;
    const offer={tier,ticks,nextAt,seconds:Math.ceil((nextAt-now)/1000)};
    if(!state)return offer;
    const visible={...idle,events:[...idle.events]};
    addEventShares(visible,added);
    regenIdle(visible,'crystalEnergy',6,40000,now);
    regenIdle(visible,'wispEnergy',8,25000,now);
    const carry={dew:idle.dewCarry,star:idle.starCarry,...idle.focusCarry};
    const shares=ticks?{...idle.pending,[tier.stage]:(idle.pending[tier.stage]??0)+added}:{[tier.stage]:1};
    const boostUsed=idle.boostDay===idleDay(now)?idle.boostUsed:0;
    return {...offer,vein:idleVeins[tier.stage],focus:idle.focus,events:visible.events,
      companion:idleCompanion(state),crystalEnergy:visible.crystalEnergy,wispEnergy:visible.wispEnergy,
      boostUsed,boostCost:boostCosts[boostUsed],coins:state.leisure.garden.bistro.coins,legacyShares:idle.patrolReserve??0,
      loot:idleTotals(idle,shares,state,carry)};
  }
  function previewIdle(state,now=Date.now()){
    const clock=state?.martial?.idle?.clock;
    return clock?idleOffer({idle:clock},now,state):null;
  }
  function grantIdle(bag,state,reward,quality){
    for(const [key,amount] of Object.entries(reward)){
      if(!amount)continue;
      if(key==='orbs'){addOrbs(bag,quality,amount);continue;}
      if(key==='books'){
        const pool=unlockedBooks.filter(id=>skillRules.books.get(id).quality===quality);
        for(let n=0;n<amount&&pool.length;n++)addBook(bag,pool[random(pool.length)]);
        continue;
      }
      if(key.startsWith('seed_'))leisureRules.addSeeds(state,key.slice(5),amount);
      else if(key==='herb_mist')state.leisure.garden.herbs.mist=(state.leisure.garden.herbs.mist??0)+amount;
      else if(key==='coins')state.leisure.garden.bistro.coins+=amount;
      else state[key]+=amount;
    }
  }
  function idleReward(bag,state,now,_index,clears){
    const idle=bag.idle;
    if(!idle)return {cultivation:0,books:0,orbs:0,iron:0};
    const carry={dew:idle.dewCarry,star:idle.starCarry,...idle.focusCarry};
    const receipt=idleTotals(idle,idle.pending,state,carry);
    for(const tier of config.idleTiers){
      const steps=idle.pending[tier.stage]??0;
      if(steps)grantIdle(bag,state,{books:steps*tier.books,orbs:steps*(tier.orbs+(idle.focus==='qi'?1:0))},tier.quality);
    }
    const {books,orbs,...materials}=receipt;
    grantIdle(bag,state,materials);
    idle.pending={};
    idle.focusCarry=carry;
    trackIdle(bag,state,clears,now);
    return receipt;
  }
  function idleAction(bag,state,action,pick,clears,now){
    const idle=bag.idle,tier=idleTier(clears);
    if(!idle||!tier)throw Error('首次通关 1-3 后开放洞天。');
    let reward;
    switch(action){
      case 'setIdleFocus':
        if(!Object.hasOwn(idleBiomes,pick))throw Error('请选择巡山路线。');
        idle.focus=pick;
        return;
      case 'shatterIdleCrystal':
        if(!idle.crystalEnergy)throw Error('晶簇尚未凝成。');
        idle.crystalEnergy--;
        reward=idle.focus==='herb'?{herb_mist:2,seed_dew:1}:{iron:2,cultivation:4};
        if(random(10)<3)reward[idle.focus==='herb'||random(2)?'seed_crimson':'starstone']=1;
        break;
      case 'absorbIdleWisp':
        if(!idle.wispEnergy)throw Error('紫气尚未凝成。');
        idle.wispEnergy--;
        idle.since-=10000;
        trackIdle(bag,state,clears,now);
        reward={cultivation:3};
        break;
      case 'resolveIdleEvent': {
        const id=idle.events[0], choice=pick?.choice;
        if(!id||id!==pick?.id||![0,1].includes(choice))throw Error('这桩奇遇已变动。');
        reward=idleEvents[id][2+choice][1];
        idle.events.shift();
        break;
      }
      case 'boostIdle': {
        const day=idleDay(now),used=idle.boostDay===day?idle.boostUsed:0;
        const coins=state.leisure.garden.bistro,amount=Math.min(5,config.idleLimit+5-pendingCount(idle));
        if(used>=boostCosts.length)throw Error('今日催动次数已用完。');
        if(amount<5)throw Error('灵蕴将满，请先启匣。');
        if(coins.coins<boostCosts[used])throw Error('丹坊灵钱不足。');
        coins.coins-=boostCosts[used];
        idle.boostDay=day;idle.boostUsed=used+1;
        idle.pending[tier.stage]=(idle.pending[tier.stage]??0)+amount;
        addEventShares(idle,amount);
        idle.crystalEnergy=Math.min(6,idle.crystalEnergy+2);
        idle.wispEnergy=Math.min(8,idle.wispEnergy+3);
        return {shares:amount};
      }
    }
    grantIdle(bag,state,reward,tier.quality);
    return reward;
  }
  function withProgress(change){
    return transaction([[bookKey,initial],[trainingKey,trainingRules.initial]],(bag,state)=>{
      const {progress:index=0,firstClears:clears={}}=progress(),now=Date.now();
      trainingRules.award(state,window.qingyunChapterTasks,index,clears,now);
      trainingRules.sanitize(state,now);
      trackIdle(bag,state,clears,now);
      if(trainingRules.unlocks(state).practice&&!state.breath&&!bag.breathGift){
        addOrbs(bag,1,1);bag.breathGift=true;
      }
      const result=change(bag,state,now,index,clears);
      for(const [quality,amount] of leisureRules.takeBistroOrbs(state))addOrbs(bag,quality,amount);
      return result;
    });
  }
  async function cultivate(action,pick){
    const {states:[bag,state],result}=await withProgress((bag,state,now,index,clears)=>{
      if(action!=='leisure')leisureRules.settleBistro(state,now);
      if(action==='leisure')return leisureRules.apply(state,pick,index,clears,window.qingyunChapterTasks,now);
      if(['setIdleFocus','shatterIdleCrystal','absorbIdleWisp','resolveIdleEvent','boostIdle'].includes(action))
        return idleAction(bag,state,action,pick,clears,now);
      if(action==='claimBooks')return idleReward(bag,state,now,index,clears);
      if(action==='finishActivity')return trainingRules.finishActivity(state,pick,now);
      if(action==='claimActivity')return trainingRules.claimActivity(state,pick);
      if(action==='breath'){
        if(orbs(bag,1)<1)throw Error('需要 1 颗一品武学经验珠');
        trainingRules.change(state,action,pick,now);
        addOrbs(bag,1,-1);
      }else if(action)return trainingRules.change(state,action,pick,now);
    });
    const workshopReceipt=typeof result==='string'&&action!=='leisure'?result:undefined;
    const idle=idleOffer(bag,Date.now(),state);
    if(idle)idle.clock=bag.idle;
    return {...state,workshopReceipt,leisureReceipt:action==='leisure'?(result?.text??result):undefined,
      excavation:action==='leisure'&&pick.action==='digVein'?result:undefined,
      activityReceipt:action==='finishActivity'||action==='claimActivity'?result:undefined,
      martial:{orbs:orbs(bag,1),idle,receipt:result}};
  }
  async function killDrop(quality){
    const pool=unlockedBooks.filter(id=>skillRules.books.get(id).quality===quality);
    if(!pool.length||random(100)>=config.killBookChance)return null;
    const book=pool[random(pool.length)];
    await transact(state=>addBook(state,book));
    return book;
  }
  async function claimIdle(){
    const {states:[state],result}=await withProgress(idleReward);
    return {state,receipt:result};
  }
  return {read:()=>transact(),craft,arrange,spare,readForBattle,check,loadout,training,cultivate,reset,
    unlockedBooks,qualityName,orbQualities,orbCount:orbs,mergeOrbs,rankInfo,feed,idleOffer,previewIdle,idleBiomes,idleEvents,claimIdle,killDrop,config};
})();
