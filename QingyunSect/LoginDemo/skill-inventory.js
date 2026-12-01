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
    return config.idleTiers.findLast(tier=>Object.hasOwn(clears,tier.stage));
  }
  function trackIdle(bag,clears,now){
    const tier=idleTier(clears);
    if(!tier)return;
    const idle=bag.idle??={since:now,tier:tier.stage,pending:{}};
    const stored=idle.tier===tier.stage?tier:config.idleTiers.find(candidate=>candidate.stage===idle.tier)??tier;
    const elapsed=Math.max(0,now-idle.since),steps=Math.floor(elapsed/interval);
    const pending=Object.values(idle.pending).reduce((total,n)=>total+n,0);
    const accrued=Math.max(0,Math.min(steps,config.idleLimit-pending));
    if(accrued)idle.pending[stored.stage]=(idle.pending[stored.stage]??0)+accrued;
    if(steps)idle.since=now-elapsed%interval;
    if(idle.tier!==tier.stage){idle.tier=tier.stage;idle.since=now;}
  }
  function idleOffer(bag,now=Date.now()){
    const idle=bag?.idle;if(!idle)return null;
    const tier=config.idleTiers.find(tier=>tier.stage===idle.tier);
    const pending=Object.values(idle.pending).reduce((total,n)=>total+n,0);
    const elapsed=Math.max(0,now-idle.since);
    return {tier,ticks:Math.min(config.idleLimit,pending+Math.floor(elapsed/interval)),
      nextAt:now+interval-elapsed%interval,seconds:Math.ceil((interval-elapsed%interval)/1000)};
  }
  function idleReward(bag,state){
    const receipt={cultivation:0,books:0,orbs:0};
    for(const tier of config.idleTiers){
      const steps=bag.idle?.pending[tier.stage]??0;
      if(!steps)continue;
      const pool=unlockedBooks.filter(id=>skillRules.books.get(id).quality===tier.quality);
      for(let i=0;i<steps*tier.books&&pool.length;i++){addBook(bag,pool[random(pool.length)]);receipt.books++;}
      receipt.orbs+=steps*tier.orbs;receipt.cultivation+=steps*tier.cultivation;
      addOrbs(bag,tier.quality,steps*tier.orbs);
    }
    if(receipt.cultivation){bag.idle.pending={};state.cultivation+=receipt.cultivation;}
    return receipt;
  }
  function withProgress(change){
    return transaction([[bookKey,initial],[trainingKey,trainingRules.initial]],(bag,state)=>{
      const {progress:index=0,firstClears:clears={}}=progress(),now=Date.now();
      trainingRules.award(state,window.qingyunChapterTasks,index,clears,now);
      trackIdle(bag,clears,now);
      if(trainingRules.unlocks(state).practice&&!state.breath&&!bag.breathGift){
        addOrbs(bag,1,1);bag.breathGift=true;
      }
      return change(bag,state,now,index,clears);
    });
  }
  async function cultivate(action,pick){
    const {states:[bag,state],result}=await withProgress((bag,state,now,index,clears)=>{
      if(action==='leisure')return leisureRules.apply(state,pick,index,clears,window.qingyunChapterTasks,now);
      if(action==='claimBooks')return idleReward(bag,state);
      if(action==='finishActivity')return trainingRules.finishActivity(state,pick,now);
      if(action==='claimActivity')return trainingRules.claimActivity(state,pick);
      if(action==='breath'){
        if(orbs(bag,1)<1)throw Error('需要 1 颗一品武学经验珠');
        trainingRules.change(state,action,pick,now);
        addOrbs(bag,1,-1);
      }else if(action)trainingRules.change(state,action,pick,now);
    });
    return {...state,leisureReceipt:action==='leisure'?result:undefined,activityReceipt:action==='finishActivity'||action==='claimActivity'?result:undefined,
      martial:{orbs:orbs(bag,1),idle:idleOffer(bag),receipt:action==='claimBooks'?result:undefined}};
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
    unlockedBooks,qualityName,orbQualities,orbCount:orbs,mergeOrbs,rankInfo,feed,idleOffer,claimIdle,killDrop,config};
})();
