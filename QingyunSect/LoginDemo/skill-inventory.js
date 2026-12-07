// Keep materials, recipes and chapter rewards atomic in the player store.
const skillInventory=(()=>{
  let database;
  const config=window.qingyunBookStart.progression;
  const interval=config.idleSeconds*1000;
  const qualityName=quality=>['','一品','二品','三品','四品','五品','六品','七品','八品','九品','十品'][quality]||quality+' 品';
  const isCollectibleBook=id=>id!==9999&&skillRules.books.has(id);
  const unlockedBooks=[...new Set(Object.values(config.bookPools).flat())].filter(isCollectibleBook);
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
    if(books.some(book=>!isCollectibleBook(book.id)))throw Error('这本书当前无法作为合成材料');
    const next=unlockedBooks.filter(id=>skillRules.books.get(id).quality===quality+1);
    if(!next.length)throw Error('该品阶已达上限，无法继续合书进阶');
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
    if(!state.books[id]?.count||!isCollectibleBook(id))return null;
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
          throw Error('这门功法尚未接入当前战场，可用于合书与藏书升重');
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
    qi:{name:'悟道参玄',place:'云松剑坪',encounter:'idleHidden'},
    mine:{name:'寻脉采矿',place:'星铁古涧',encounter:'idleStore'},
    herb:{name:'搜山觅种',place:'药溪古道',encounter:'idleCart'}
  };
  const specialties={adept:'qi',blade:'mine',ward:'herb'};
  const mineVeins=['表层玄铁脉','寒髓伴生脉','地心星纹母脉'];
  const mineThresholds=[100,260];
  const seasons=[['春霖','seed_dew'],['夏炎','seed_crimson'],['秋霜','seed_moon'],['冬雪','seed_lotus']];
  const ownedCompanions=state=>Object.keys(trainingRules.companions).filter(id=>
    trainingRules.ownsPartner(state,id)||((id==='blade'||id==='ward')&&state.claimed.includes('innerEntered')));
  function sanitizeSpecialties(idle,state,now){
    const owned=ownedCompanions(state),used=new Set();
    idle.stationed=Object.fromEntries(Object.keys(idleBiomes).map(realm=>{
      const id=idle.stationed?.[realm];
      if(!owned.includes(id)||used.has(id))return [realm,''];
      used.add(id);
      return [realm,id];
    }));
    idle.stationedDefaults=Array.isArray(idle.stationedDefaults)?idle.stationedDefaults.filter(id=>owned.includes(id)):[];
    for(const id of owned){
      const realm=specialties[id];
      if(!realm||idle.stationedDefaults.includes(id))continue;
      if(!used.has(id)&&!idle.stationed[realm])idle.stationed[realm]=id;
      idle.stationedDefaults.push(id);
    }
    for(const [key,max,initial] of [
      ['swordIntent',100,65],['temperCount',15,0],['mineExp',999,0],['mineLevel',3,1],
      ['rawOres',99,2],['herbClue',100,60],['herbSeason',3,0]
    ])idle[key]=Number.isSafeInteger(idle[key])?Math.max(key==='mineLevel'?1:0,Math.min(max,idle[key])):initial;
    idle.herbSeasonAt=Math.min(now,trainingRules.count(idle.herbSeasonAt)||now);
    rotateSeason(idle,now);
    state.temperCount=idle.temperCount;
  }
  function rotateSeason(idle,now){
    const steps=Math.floor((now-idle.herbSeasonAt)/180000);
    idle.herbSeason=(idle.herbSeason+steps)%seasons.length;
    idle.herbSeasonAt+=steps*180000;
  }
  function advanceSpecialty(idle,realm,shares){
    const specialist=specialties[idle.stationed[realm]]===realm;
    if(realm==='qi')idle.swordIntent=Math.min(100,idle.swordIntent+shares*(8+(specialist?6:0)));
    if(realm==='mine'){
      idle.mineExp=Math.min(999,idle.mineExp+shares*12);
      const chance=(22+(idle.mineLevel-1)*8)*(specialist?1.35:1);
      for(let i=0;i<shares&&idle.rawOres<99;i++)if(random(10000)<chance*100)idle.rawOres++;
    }
    if(realm==='herb')idle.herbClue=Math.min(100,idle.herbClue+shares*12);
  }
  function advancePatrolShares(idle,shares){
    for(const realm of Object.keys(idleBiomes)){
      if(realm===idle.focus||idle.stationed[realm])advanceSpecialty(idle,realm,shares);
    }
  }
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
    sanitizeSpecialties(idle,state,now);
    if(!idle.accruedLoot){
      const carry={dew:idle.dewCarry,star:idle.starCarry,...idle.focusCarry};
      idle.accruedLoot=idleTotals(idle,idle.pending,state,carry);
      idle.focusCarry=carry;
      idle.accruedOrbs=Object.fromEntries(config.idleTiers.map(row=>[row.stage,
        (idle.pending[row.stage]??0)*(row.orbs+(idle.focus==='qi'?1:0))]));
    }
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
      bankIdle(idle,state,stored,accrued);
      addEventShares(idle,accrued);
    }
    if(steps)advancePatrolShares(idle,Math.min(steps,config.idleLimit));
    if(steps)idle.since=now-elapsed%interval;
    if(idle.tier!==tier.stage){idle.tier=tier.stage;idle.since=now;}
    const merged=Math.min(idle.patrolReserve??0,Math.max(0,config.idleLimit-pendingCount(idle)));
    if(merged){
      bankIdle(idle,state,tier,merged);
      idle.patrolReserve-=merged;
      addEventShares(idle,merged);
      advancePatrolShares(idle,merged);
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
    const gear=trainingRules.gearBonus(state).idleQi,guard=idleCompanion(idle);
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
        const [,seed]=seasons[idle.herbSeason];
        const odds=[50,25,18,12][idle.herbSeason]*(idle.herbSeason&&guard?.id==='ward'?1.35:1);
        extra(seed,periodic('season:'+seed,steps*Math.round(odds*100),10000));
        if(!idle.herbSeason)extra('herb_mist',periodic('herbPair',steps,2));
      }else if(index>=dewTier)extra('seed_dew',periodic('dew',steps,3));
      if(idle.focus==='mine')extra('starstone',periodic('mineStar:'+tier.stage,steps,Math.max(2,(tier.starEvery||6)-2)));
      else if(tier.starEvery)extra('starstone',periodic('star',steps,tier.starEvery));
    }
    if(guard){
      const keys=idle.focus==='herb'?Object.keys(receipt).filter(key=>key.startsWith('seed_')):
        [idle.focus==='mine'?'iron':'cultivation'];
      for(const key of keys)extra(key,periodic('station:'+key,receipt[key]*guard.bonusPct,100));
    }
    return receipt;
  }
  function idleCompanion(idle){
    const id=idle.stationed[idle.focus];
    if(!id)return null;
    const specialist=specialties[id]===idle.focus;
    const yieldName={qi:'修为',mine:'玄铁',herb:'草种'}[idle.focus];
    const extra={qi:' · 每份剑意 +6',mine:' · 原石掉率 +35%',herb:' · 珍种掉率 +35%'};
    const bonusPct=specialist?25:12;
    return {id,name:trainingRules.companions[id],bonusPct,bonus:yieldName+' +'+bonusPct+'%'+(specialist?extra[idle.focus]:'')};
  }
  function combineLoot(loot,extra){
    for(const [key,amount] of Object.entries(extra))loot[key]=(loot[key]??0)+amount;
    return loot;
  }
  function bankIdle(idle,state,tier,shares){
    const reward=idleTotals(idle,{[tier.stage]:shares},state,idle.focusCarry);
    idle.pending[tier.stage]=(idle.pending[tier.stage]??0)+shares;
    idle.accruedOrbs[tier.stage]=(idle.accruedOrbs[tier.stage]??0)+reward.orbs;
    combineLoot(idle.accruedLoot,reward);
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
    rotateSeason(visible,now);
    addEventShares(visible,added);
    regenIdle(visible,'crystalEnergy',6,40000,now);
    regenIdle(visible,'wispEnergy',8,25000,now);
    const carry={...idle.focusCarry};
    const loot=idleTotals(visible,{[tier.stage]:ticks?added:1},state,carry);
    const boostUsed=idle.boostDay===idleDay(now)?idle.boostUsed:0;
    return {...offer,vein:idleVeins[tier.stage],focus:idle.focus,events:visible.events,
      companion:idleCompanion(idle),owned:ownedCompanions(state),stationed:idle.stationed,
      swordIntent:idle.swordIntent,temperCount:idle.temperCount,mineExp:idle.mineExp,mineLevel:idle.mineLevel,
      mineVein:mineVeins[idle.mineLevel-1],mineThreshold:mineThresholds[idle.mineLevel-1],
      rawOres:idle.rawOres,herbClue:idle.herbClue,season:seasons[visible.herbSeason],
      crystalEnergy:visible.crystalEnergy,wispEnergy:visible.wispEnergy,
      boostUsed,boostCost:boostCosts[boostUsed],coins:state.leisure.garden.bistro.coins,legacyShares:idle.patrolReserve??0,
      loot:ticks?combineLoot(loot,idle.accruedLoot):loot};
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
    const receipt=idle.accruedLoot;
    for(const tier of config.idleTiers){
      const steps=idle.pending[tier.stage]??0;
      if(steps)grantIdle(bag,state,{books:steps*tier.books,orbs:idle.accruedOrbs[tier.stage]},tier.quality);
    }
    const {books,orbs,...materials}=receipt;
    grantIdle(bag,state,materials);
    idle.pending={};
    idle.accruedLoot={cultivation:0,books:0,orbs:0,iron:0};
    idle.accruedOrbs={};
    trackIdle(bag,state,clears,now);
    return receipt;
  }
  const idleActions=new Set(['setIdleFocus','stationIdle','shatterIdleCrystal','absorbIdleWisp','resolveIdleEvent',
    'boostIdle','comprehendSword','temperBody','deepenMine','crackRawOre','harvestHerbSafe','challengeHerbBeast','finishHerbBeast']);
  function idleAction(bag,state,action,pick,clears,now){
    const idle=bag.idle,tier=idleTier(clears);
    if(!idle||!tier)throw Error('首次通关 1-3 后开放洞天。');
    let reward;
    const [,seasonalSeed]=seasons[idle.herbSeason];
    switch(action){
      case 'setIdleFocus':
        if(!Object.hasOwn(idleBiomes,pick))throw Error('请选择巡山路线。');
        idle.focus=pick;
        return;
      case 'stationIdle':
        if(pick!==''&&!ownedCompanions(state).includes(pick))throw Error('尚未结识这位伙伴。');
        for(const realm of Object.keys(idle.stationed))if(idle.stationed[realm]===pick)idle.stationed[realm]='';
        idle.stationed[idle.focus]=pick;
        return;
      case 'comprehendSword':
      case 'temperBody': {
        if(idle.swordIntent<100)throw Error('剑意感悟尚未圆满。');
        idle.swordIntent-=100;
        if(action==='comprehendSword'){
          const quality=unlockedBooks.reduce((best,id)=>{
            const grade=skillRules.books.get(id).quality;
            return grade<=tier.quality?Math.max(grade,best):best;
          },1);
          const pool=unlockedBooks.filter(id=>skillRules.books.get(id).quality===quality);
          const book=pool[random(pool.length)];
          addBook(bag,book);
          addOrbs(bag,1,2);
          return {text:skillRules.books.get(book).name+' ×1 · 经验珠 ×2'};
        }
        const improved=idle.temperCount<15;
        if(improved)state.temperCount=++idle.temperCount;
        else state.cultivation+=20;
        addOrbs(bag,Math.max(2,tier.quality),3);
        return {text:'高品经验珠 ×3 · '+(improved?'永久气血 +4 · 攻击 +1':'修为 +20')};
      }
      case 'deepenMine': {
        const threshold=mineThresholds[idle.mineLevel-1];
        if(!threshold||idle.mineExp<threshold)throw Error('尚未达到晋层要求。');
        return {text:'已掘至 · '+mineVeins[idle.mineLevel++]};
      }
      case 'crackRawOre': {
        if(!idle.rawOres)throw Error('矿篓中没有未剖原石。');
        idle.rawOres--;
        const roll=random(100),level=idle.mineLevel-1;
        if(roll<[8,14,22][level]){
          const slots=Object.keys(trainingRules.gearSlots);
          const item=trainingRules.bagItem(state,slots[random(slots.length)],3+random(2));
          return {text:'传世矿胎 · '+trainingRules.gearSlots[item.slot].name+' · '+trainingRules.gearQuality[item.quality]+' · 已收入工坊'};
        }
        reward=roll<[36,48,60][level]?{marrow:2,starstone:1+random(2)}:{iron:4+random(4)};
        break;
      }
      case 'harvestHerbSafe':
        if(idle.herbClue<100)throw Error('寻药线索尚未集齐。');
        idle.herbClue-=100;
        reward={seed_dew:2};
        reward[seasonalSeed]=(reward[seasonalSeed]??0)+(idle.herbSeason===3?2:3);
        break;
      case 'challengeHerbBeast':
        if(idle.herbClue<100)throw Error('寻药线索尚未集齐。');
        return idle.herbChallenge={id:crypto.randomUUID(),season:idle.herbSeason};
      case 'finishHerbBeast': {
        const challenge=idle.herbChallenge;
        if(!challenge||challenge.id!==pick||idle.herbClue<100||!seasons[challenge.season])throw Error('这场灵株争夺已结束。');
        delete idle.herbChallenge;
        idle.herbClue-=100;
        reward={[seasons[challenge.season][1]]:challenge.season===3?3:6,sand:2};
        break;
      }
      case 'shatterIdleCrystal':
        if(!idle.crystalEnergy)throw Error('晶簇尚未凝成。');
        idle.crystalEnergy--;
        advanceSpecialty(idle,'mine',2);
        idle.rawOres=Math.min(99,idle.rawOres+1);
        reward=idle.focus==='herb'?{herb_mist:2,seed_dew:1}:{iron:2,cultivation:4};
        if(random(10)<3)reward[idle.focus==='herb'||random(2)?'seed_crimson':'starstone']=1;
        break;
      case 'absorbIdleWisp':
        if(!idle.wispEnergy)throw Error('紫气尚未凝成。');
        idle.wispEnergy--;
        idle.since-=10000;
        trackIdle(bag,state,clears,now);
        idle.swordIntent=Math.min(100,idle.swordIntent+15);
        if(idle.focus==='mine')advanceSpecialty(idle,'mine',1);
        if(idle.focus==='herb')idle.herbClue=Math.min(100,idle.herbClue+15);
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
        const coins=state.leisure.garden.bistro,amount=Math.min(5,config.idleLimit-pendingCount(idle));
        if(used>=boostCosts.length)throw Error('今日催动次数已用完。');
        if(amount<=0)throw Error('灵蕴已满，请先启匣。');
        if(coins.coins<boostCosts[used])throw Error('丹坊灵钱不足。');
        coins.coins-=boostCosts[used];
        idle.boostDay=day;idle.boostUsed=used+1;
        idle.swordIntent=Math.min(100,idle.swordIntent+25);
        idle.herbClue=Math.min(100,idle.herbClue+40);
        advanceSpecialty(idle,'mine',amount);
        idle.rawOres=Math.min(99,idle.rawOres+1);
        idle.herbSeason=(idle.herbSeason+1)%seasons.length;
        idle.herbSeasonAt=now;
        bankIdle(idle,state,tier,amount);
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
      if(idleActions.has(action))
        return idleAction(bag,state,action,pick,clears,now);
      if(action==='claimBooks')return idleReward(bag,state,now,index,clears);
      if(action==='finishActivity')return trainingRules.finishActivity(state,pick,now);
      if(action==='claimActivity')return trainingRules.claimActivity(state,pick);
      if(action==='enterSecretRealm')return trainingRules.enterSecretRealm(state,now);
      if(action==='settleRealmRun'){
        trainingRules.settleRealmRun(state,pick);
        for(const item of pick.items){
          if(item.kind==='gear')continue;
          if(item.kind==='book'&&unlockedBooks.includes(item.id))addBook(bag,item.id);
          else if(item.kind==='orb'&&orbQualities.includes(item.quality))addOrbs(bag,item.quality,1);
          else throw Error('秘境武学战利品无效');
        }
        return true;
      }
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
