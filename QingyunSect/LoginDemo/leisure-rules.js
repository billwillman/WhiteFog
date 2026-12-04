const leisureRules=(()=>{
  const locations={
    fishing:{name:'旧渡垂钓',place:'旧渡钟亭',locked:'第一章药舟靠岸后开放。'},
    garden:{name:'药园与炼丹',place:'青云宗外院',locked:'带许舟回宗后开放。'},
    seeking:{name:'古道寻踪',place:'古道驿亭',locked:'推进到第五章「再下云关」后开放。'}
  };
  const baits={rice:{name:'碎米'},reed:{name:'芦苇虫'},paste:{name:'灵香丹饵'}};
  const spots={
    shallow:{name:'钟亭浅滩',hint:'水浅鱼多，碎米即可引鱼。',fish:['silver','tail']},
    bend:{name:'石阶回水湾',hint:'芦苇虫或灵香丹饵能引来金须赤鳞王。',fish:['carp','reedfish','golden']},
    pool:{name:'桥下钟影潭',hint:'寒潭月魄鱼偶尔咬钩，灵香丹饵更易引来它。',fish:['bellfish','blackcarp','frost']}
  };
  const fish={
    silver:{name:'银线鲦',icon:'silver',quality:1,baits:['rice']},
    tail:{name:'青尾鲫',icon:'tail',quality:1,baits:['rice']},
    carp:{name:'回纹鲤',icon:'carp',quality:2,baits:['rice','reed']},
    reedfish:{name:'芦影鳊',icon:'reed',quality:2,baits:['reed']},
    bellfish:{name:'钟影鲈',icon:'perch',quality:3,baits:['reed','paste']},
    blackcarp:{name:'墨背玄鲤',icon:'blackcarp',quality:3,baits:['reed','paste']},
    golden:{name:'金须赤鳞王',icon:'golden',quality:4,baits:['paste']},
    frost:{name:'寒潭月魄鱼',icon:'frost',quality:5,baits:['paste']}
  };
  const fishGrades=['','凡品','灵品','宝品','仙品','神品'];
  const fishImage=id=>'ui-art/fish-'+fish[id].icon+'.png';
  const curios={chest:'沉江玄铁匣',bottle:'封蜡漂流瓶'};
  const qteProfile=cast=>{
    const boss=cast.hooked.quality>=4;
    if(boss&&cast.stage===1)return {period:1050,prompt:'⚠ 鱼王咬钩！第一段：刺鱼定钩！'};
    if(boss)return {period:850,struggle:true,crit:[.41,.59],prompt:'⚡ 巨物脱缰！第二段：绝杀收线！'};
    if(cast.hooked.quality===1)return {period:1350,crit:[.37,.63],prompt:'咬钩吃竿！看准金圈起竿'};
    return {period:1150,struggle:true,crit:[.40,.60],
      prompt:cast.hooked.type==='curio'?'竿头死沉，不像活鱼…… 看准变速游标':'水下力道不小！看准变速游标'};
  };
  function qteCursor(cast,now){
    const {period,struggle}=qteProfile(cast);
    const t=Math.max(0,now-(cast.stageAt??cast.biteAt))/period*Math.PI*2;
    const phase=(t+(struggle ? .18*Math.sin(t*4.5) : 0))/(Math.PI*2);
    return 1-Math.abs((phase%1)*2-1);
  }
  function qteHit(cast,cursor){
    const {crit}=qteProfile(cast);
    return crit&&cursor>=crit[0]&&cursor<=crit[1]?'crit':cursor>=.12&&cursor<=.88?'hit':'edge';
  }
  const chineseDigits='零一二三四五六七八九';
  const fishSize=size=>(size>=10?chineseDigits[Math.floor(size/10)]+'尺':'')+
    (size%10?chineseDigits[size%10]+'寸':'');
  const herbs={
    mist:{name:'青雾草',seconds:16,quality:'凡',source:'挂机/药篓',roll:.5,bonus:'mist'},
    dew:{name:'霞露叶',seconds:36,quality:'灵',source:'差事/古道',roll:.35,bonus:'dew',tone:'dew'},
    crimson:{name:'赤阳朱果',seconds:55,quality:'宝',source:'爬塔/育种',roll:.25,bonus:'lotus',sprite:'herb-crimson'},
    moon:{name:'玄冰月兰',seconds:60,quality:'宝',source:'深钓/育种',roll:.25,bonus:'lotus',tone:'moon'},
    lotus:{name:'九叶紫芝',seconds:85,quality:'仙',source:'秘境/变异/凝育',sprite:'herb-lotus',starstone:1}
  };
  for(const [id,item] of Object.entries(herbs)){
    item.yield=2;item.seed=item.name+'种';
    item.icon=id==='mist'||id==='dew'?'seed-pouch':'seed-rare';
  }
  const commonFish=['silver','tail'];
  const recipes={
    clear:{name:'清心凝气散',herb:'mist',level:1,seconds:6,coins:15,exp:1,cultivation:12,orb:1,orbs:1},
    silverPill:{name:'银鲦醒神丸',herb:'mist',fish:commonFish,level:1,seconds:7,coins:28,exp:2,cultivation:18,iron:1},
    guard:{name:'霞露培元散',herb:'dew',level:1,seconds:8,coins:30,exp:2,hp:5,cultivation:8,uses:'guardUses',cap:10},
    carpPaste:{name:'灵鲤培元膏',herb:'dew',fish:['carp','reedfish'],level:2,seconds:9,coins:52,exp:4,
      hp:6,cultivation:15,uses:'carpUses',cap:8,tip:.25,tips:[{iron:1},{orb1:1}]},
    crimsonPill:{name:'赤阳锻骨丹',herb:'crimson',level:2,seconds:10,coins:64,exp:5,
      attack:2,iron:2,uses:'crimsonUses',cap:8,tip:.30,tips:[{iron:2}]},
    moonPill:{name:'月华凝神丹',herb:'moon',level:3,seconds:11,coins:76,exp:6,
      cultivation:28,orb:2,orbs:2,pages:1,tip:.35,tips:[{pages:1},{orb2:1}]},
    perchGold:{name:'钟鲈破障金丹',herb:'crimson',fish:['bellfish','blackcarp'],level:3,seconds:12,coins:115,exp:9,
      attack:2,hp:8,uses:'perchUses',cap:6,tip:.50,tips:[{starstone:1},{sand:1},{seed_crimson:1}]},
    elixir:{name:'九转化龙仙丹',herb:'lotus',optionalFish:['golden','frost'],level:4,seconds:14,coins:150,exp:12,
      hp:12,attack:2,cultivation:35,orb:3,orbs:1,tip:1,tips:[{starstone:1,marrow:1},{orb3:1}]}
  };
  const bistroLevels=[
    {name:'外院丹寮',stoves:1,tables:2},
    {name:'青云丹轩',stoves:2,tables:3,coins:80,exp:12},
    {name:'紫金丹阁',stoves:3,tables:4,coins:220,exp:45},
    {name:'仙门丹阙',stoves:3,tables:4,coins:480,exp:110}
  ];
  const furnaces=[
    {name:'青铜小炉',speed:1,double:0},
    {name:'赤铜双火炉',speed:1.20,double:.08,coins:60,materials:{iron:2}},
    {name:'八卦紫金炉',speed:1.40,double:.16,coins:150,materials:{iron:5}},
    {name:'九龙神火炉',speed:1.65,double:.25,coins:320,materials:{iron:8,starstone:1}}
  ];
  const staff={
    chef:[
      {name:'火工道童',speed:1,cap:0,double:0},
      {name:'执火丹师',speed:1.45,cap:24,double:.15,coins:80},
      {name:'紫火丹尊',speed:2,cap:36,double:.30,coins:220,materials:{sand:2}}
    ],
    waiter:[
      {name:'外院杂役童',speed:1,cap:0,pay:1},
      {name:'伶俐茶侍',speed:1.5,cap:24,pay:1.20,coins:70},
      {name:'霓裳仙侍',speed:2.1,cap:36,pay:1.40,coins:200,materials:{sand:2}}
    ]
  };
  const visitors={
    'male-cultivator':{name:'游方剑修',review:'丹气纯正，剑意也畅快了。',orders:['carpPaste','crimsonPill','guard']},
    'female-cultivator':{name:'云游女修',review:'一缕丹香，清明如月。',orders:['moonPill','perchGold','clear']},
    child:{name:'采药道童',review:'这丸甜香，我还要来！',orders:['silverPill','clear']},
    elder:{name:'过路长老',review:'火候甚佳。此礼且收下。',orders:['elixir','perchGold','moonPill']},
    farmer:{name:'山下药农',review:'一丸下肚，赶路也有劲！',orders:['silverPill','clear','guard']},
    merchant:{name:'云路商贾',review:'丹香留齿，下回还来。',orders:['moonPill','perchGold','crimsonPill']}
  };
  const seedRecipes={
    mist:{name:'药篓领种',amount:3,resources:{cultivation:4}},
    dew:{name:'外院兑种',amount:2,resources:{cultivation:10}},
    fish:{name:'灵鱼换种',herb:'moon',amount:1,fish:2},
    crimson:{name:'赤阳育种',amount:1,seeds:{mist:2,dew:1},resources:{sand:1}},
    moon:{name:'月兰育种',amount:1,seeds:{dew:2},resources:{sand:1}},
    lotus:{name:'九叶仙种凝育',amount:1,seeds:{crimson:1,moon:1},resources:{marrow:1}}
  };
  const reclamation={
    3:{coins:30,cost:{cultivation:20},source:'洞府静修、青云丹阁'},
    4:{coins:55,cost:{iron:3},source:'丹阁营业、挂机与游历采矿'},
    5:{coins:85,fish:{ids:commonFish,amount:2},source:'丹阁营业、钟亭浅滩垂钓与岸边竹筌'},
    6:{coins:120,cost:{sand:2,iron:5},source:'丹阁营业、宗务差事、挂机与游历采矿'},
    7:{coins:170,cost:{sand:2},fish:{ids:['carp','reedfish'],amount:2},source:'丹阁营业、石阶回水湾垂钓、宗务差事'},
    8:{coins:230,cost:{marrow:2,starstone:1},source:'丹阁营业、历练塔、古道寻踪与水底奇物'},
    9:{coins:310,cost:{starstone:2},fish:{ids:['bellfish','blackcarp'],amount:1},speed:15,source:'丹阁营业、钟影潭垂钓与水底奇物'},
    10:{coins:420,cost:{marrow:3,iron:10},speed:15,source:'丹阁营业、雷云秘境、挂机与游历采矿'},
    11:{coins:560,cost:{marrow:4,starstone:3},speed:25,source:'丹阁营业、雷云秘境、高阶丹阁长老重赏'}
  };
  const bounties=[
    {fishId:'silver',needed:2,rewardCoins:40,rewardExp:3,bonusSeed:'mist'},
    {fishId:'tail',needed:2,rewardCoins:45,rewardExp:4,bonusSeed:'mist'},
    {fishId:'carp',needed:2,rewardCoins:65,rewardExp:6,bonusSeed:'dew'},
    {fishId:'reedfish',needed:2,rewardCoins:70,rewardExp:6,bonusSeed:'dew'},
    {fishId:'bellfish',needed:1,rewardCoins:95,rewardExp:8,bonusSeed:'crimson'},
    {fishId:'blackcarp',needed:1,rewardCoins:105,rewardExp:9,bonusSeed:'moon'},
    {fishId:'golden',needed:1,rewardCoins:160,rewardExp:13,bonusSeed:'lotus'},
    {fishId:'frost',needed:1,rewardCoins:180,rewardExp:15,bonusSeed:'lotus'}
  ];
  const landmarks={
    road:{name:'松阴驿亭',clue:'松阴下的驿亭旁有半截石碑。',note:'碑背刻的不是路程，是旧渡见到第一盏灯的位置。'},
    ferry:{name:'石桥桩脚',clue:'沿驿亭的石阶往下，听桥脚的水声。',note:'许舟指向上游。水涨时，舟人靠第二盏灯判断哪里能靠岸。'},
    pass:{name:'望关坡石',clue:'回身向坡上走，背阴的望关石还能看见旧刻。',note:'三处刻记合在一起，是一份用水位写成的引航图。'}
  };
  const trail=Object.keys(landmarks);
  const initial=()=>({fishing:{caught:{},inventory:{},records:{},cast:null},garden:{plots:Array(12).fill(null),unlockedPlots:[0,1,2],seeds:{},herbs:{},pills:{},mastery:{}},
    seeking:{notes:[],storyRead:false}});
  function unlocks(state,index,clears,tasks){
    const fifth=tasks.findIndex(task=>task.section==='5-1');
    const ferry=tasks.findIndex(task=>task.stageId==='1-3');
    return {fishing:Object.hasOwn(clears,'1-3')||(ferry>=0&&index>ferry),garden:state.claimed.includes('outerCourt'),
      seeking:fifth>=0&&index>=fifth};
  }
  function requireState(check,message){if(!check)throw Error(message);}
  const spotComplete=(state,key)=>spots[key].fish.every(id=>state.caught[id]>0);
  const hasSpot=(state,key)=>key==='shallow'||(key==='bend'&&(state.caught.silver>0||state.caught.tail>0))||
    (key==='pool'&&state.caught.carp>0&&state.caught.reedfish>0);
  const hasBait=(state,key)=>key==='rice'||(key==='reed'&&spotComplete(state,'shallow'))||
    (key==='paste'&&spots.bend.fish.some(id=>state.caught[id]>0));
  const canCast=(spot,bait)=>spots[spot]?.fish.some(id=>fish[id].baits.includes(bait));
  const readyRecipe=(garden,key)=>Object.hasOwn(recipes,key)&&
    ((garden.bistro?.level??1)>=recipes[key].level||(key==='elixir'&&garden.mastery.guard>=2));
  const fishCount=(state,ids=Object.keys(fish))=>ids.reduce((sum,id)=>sum+(state.inventory?.[id]??0),0);
  function spendFish(state,amount,ids=Object.keys(fish)){
    for(const id of ids){
      if(!amount)break;
      const used=Math.min(amount,state.inventory[id]??0);
      if(used)state.inventory[id]-=used;
      amount-=used;
    }
  }
  function plotOpen(player,bed){
    return player.leisure.garden.unlockedPlots.includes(bed);
  }
  const growthDuration=(bed,herb)=>Math.round(herbs[herb].seconds*1000/(1+(reclamation[bed]?.speed??0)/100));
  const canPay=(wallet,cost)=>Object.entries(cost).every(([key,amount])=>wallet[key]>=amount);
  function spend(wallet,cost){
    for(const [key,amount] of Object.entries(cost))wallet[key]-=amount;
  }
  function seedGarden(player){
    const garden=(player.leisure??=initial()).garden??=initial().garden;
    garden.seeds??={};
    for(const key of Object.keys(herbs))garden.seeds[key]=trainingRules.count(garden.seeds[key]);
    if(!garden.seedStarterGiven){
      garden.seeds.mist+=6;garden.seeds.dew+=3;garden.seeds.crimson++;
      garden.seedStarterGiven=true;
    }
    return garden;
  }
  function addSeeds(player,key,amount){
    if(amount>0&&Object.hasOwn(herbs,key))seedGarden(player).seeds[key]+=amount;
  }
  function fishBonus(state){
    const species=Object.keys(fish).filter(id=>state?.caught?.[id]>0).length;
    return {species,hp:species*4,attack:species>=8?4:species>=6?2:species>=4?1:0};
  }
  function sanitize(player,now,{openBistro=false}={}){
    const data=player.leisure??=initial(),count=trainingRules.count;
    const fishing=data.fishing??=initial().fishing;
    fishing.caught=Object.fromEntries(Object.keys(fish).flatMap(id=>{
      const n=count(fishing.caught?.[id]);return n?[[id,n]]:[];
    }));
    if(!fishing.inventory){
      const surplus=Object.values(fishing.caught).reduce((sum,n)=>sum+n-1,0);
      const stock=count(fishing.fishStock??surplus);
      const tail=Math.min(stock,Math.max(0,(fishing.caught.tail??0)-1));
      fishing.inventory={silver:stock-tail,tail};
    }
    delete fishing.fishStock;
    for(const id of Object.keys(fish))fishing.inventory[id]=count(fishing.inventory[id]);
    fishing.records??={};
    if(fishing.cast&&(!Object.hasOwn(spots,fishing.cast.spot)||!canCast(fishing.cast.spot,fishing.cast.bait)))fishing.cast=null;
    if(fishing.cast&&fishing.cast.startedAt==null)fishing.cast.startedAt=fishing.cast.biteAt-1500;
    if(fishing.cast&&!fishing.cast.hooked){
      fishing.cast.hooked=rollHook(fishing,fishing.cast.spot,fishing.cast.bait);
      fishing.cast.stage=1;
    }
    updateTrap(fishing,now);
    const garden=seedGarden(player);
    garden.plots??=[];
    while(garden.plots.length<12)garden.plots.push(null);
    garden.unlockedPlots=Array.from({length:12},(_,bed)=>bed).filter(bed=>
      bed<3||garden.plots[bed]!=null||garden.unlockedPlots?.includes(bed)||garden.reclaimed?.[bed]===true);
    delete garden.reclaimed;
    garden.pills??={};garden.herbs??={};garden.mastery??={};
    if(garden.prepared?.expiresAt>now&&Object.hasOwn(recipes,garden.prepared.recipe)){
      const id=garden.prepared.recipe;
      garden.pills[id]=(garden.pills[id]??0)+1;
    }
    delete garden.prepared;
    sanitizeBistro(garden,now,openBistro);
    const seeking=data.seeking??=initial().seeking;
    settleSeeking(seeking,now);
    seeking.storyRead=seeking.storyRead===true;
    if(seeking.storyRead&&!player.claimed.includes('twoLampsArchived')){
      player.claimed.push('twoLampsArchived');
      player.marrow+=2;player.sand++;
    }
    if(seeking.storyRead&&!seeking.moonSeedGiven){
      seeking.moonSeedGiven=true;addSeeds(player,'moon',1);
    }
  }
  function pillEffects(recipe,stats){
    const capped=recipe.uses&&(stats[recipe.uses]??0)>=recipe.cap;
    return {hp:capped?0:recipe.hp??0,attack:capped?0:recipe.attack??0};
  }
  const effectText=(recipe,stats)=> {
    const {hp,attack}=pillEffects(recipe,stats);
    return [
      attack&&'永久攻击 +'+attack,hp&&'永久气血 +'+hp,
      recipe.uses&&'永久加成 '+(stats[recipe.uses]??0)+' / '+recipe.cap,
      recipe.cultivation&&'修为 +'+recipe.cultivation,
      recipe.orb&&['','一','二','三'][recipe.orb]+'品经验珠 +'+recipe.orbs,
      recipe.iron&&'玄铁精矿 +'+recipe.iron,
      recipe.pages&&'伙伴心得 +'+recipe.pages
    ].filter(Boolean).join(' · ');
  };
  const rollInt=(min,max)=>min+Math.floor(Math.random()*(max-min+1));
  const rollCurio=()=>Math.random()<.5?'chest':'bottle';
  function rollHook(state,spot,bait){
    if(Math.random()<.14)return {type:'curio',id:rollCurio(),quality:2};
    const candidates=spots[spot].fish.filter(id=>fish[id].baits.includes(bait)||(fish[id].quality>=4&&bait==='reed'));
    const weights=candidates.map(id=>fish[id].quality>=4?(bait==='paste'?9:1.5):(state.caught[id]?1:3));
    let roll=Math.random()*weights.reduce((sum,weight)=>sum+weight,0);
    const id=candidates.find((_,index)=>(roll-=weights[index])<0)??candidates.at(-1);
    return {type:'fish',id,quality:fish[id].quality};
  }
  function openCurio(player,id){
    if(id==='chest'){
      const iron=rollInt(2,3),star=Math.random()<.25;
      player.iron+=iron;
      if(star)player.starstone++;
      return '开启【'+curios[id]+'】 · 玄铁精矿 ×'+iron+(star?' · 星纹石 ×1':'');
    }
    const seed=Math.random()<.25?'lotus':Math.random()<.5?'crimson':'moon';
    player.leisure.garden.bistro.coins+=35;
    addSeeds(player,seed,1);
    return '开启【'+curios[id]+'】 · 丹坊灵钱 ×35 · '+herbs[seed].seed+' ×1。瓶里有行旧字：「若第三声钟未回，就把岸灯再挑高一些。」';
  }
  const trapInterval=45000,trapCapacity=10;
  const trapStock=(trap,now)=>Math.min(trapCapacity,trap.banked+Math.floor(Math.max(0,now-trap.updatedAt)/trapInterval));
  function updateTrap(state,now){
    if(!spotComplete(state,'shallow'))return;
    const trap=state.trap??={updatedAt:now,banked:0};
    const stock=trapStock(trap,now);
    trap.updatedAt=stock===trapCapacity?now:trap.updatedAt+(stock-trap.banked)*trapInterval;
    trap.banked=stock;
  }
  function claimTrap(state,_pick,now){
    requireState(spotComplete(state,'shallow'),'集齐钟亭浅滩鱼谱后开放岸边竹筌。');
    const trap=state.trap,amount=trap.banked;
    requireState(amount>0,'竹筌里还没有鱼。');
    for(let i=0;i<amount;i++)state.inventory[commonFish[rollInt(0,1)]]++;
    trap.banked=0;
    if(amount===trapCapacity)trap.updatedAt=now;
    return '岸边竹筌 · 收取凡品灵鱼 '+amount+' 尾。';
  }
  function deliverBounty(state,_pick,_now,player){
    const b=player.leisure.garden.bistro,{fishId,needed,rewardCoins,rewardExp,bonusSeed}=b.fishBounty;
    requireState(state.inventory[fishId]>=needed,'鱼篓里的指定鲜鱼不足。');
    spendFish(state,needed,[fishId]);
    b.coins+=rewardCoins;b.exp+=rewardExp;
    addSeeds(player,bonusSeed,1);
    b.fishBounty={...bounties[(bounties.findIndex(entry=>entry.fishId===fishId)+1)%bounties.length]};
    return '鲜鱼悬赏已交付 · 丹坊灵钱 +'+rewardCoins+' · 声望 +'+rewardExp+' · '+herbs[bonusSeed].seed+' ×1';
  }
  function startCast(state,{spot,bait,payment},now,player){
    requireState(hasSpot(state,spot)&&hasBait(state,bait),'这处钓点或鱼饵还未开放。');
    requireState(!state.cast||now>=state.cast.endsAt,'这竿已经下水。观察浮漂。');
    requireState(canCast(spot,bait),'这处水里的鱼不吃该鱼饵，换一种再下竿。');
    if(bait==='paste'){
      const bistro=player.leisure.garden.bistro;
      if(payment==='cultivation'||(payment!=='coins'&&bistro.coins<8)){
        requireState(player.cultivation>=4,'需要 4 修为购买灵香丹饵。');
        player.cultivation-=4;
      }else{
        requireState(bistro.coins>=8,'需要 8 丹坊灵钱购买灵香丹饵。');
        bistro.coins-=8;
      }
    }
    const biteAt=now+1450+Math.floor(Math.random()*650);
    state.cast={spot,bait,startedAt:now,biteAt,endsAt:biteAt+2800,hooked:rollHook(state,spot,bait),stage:1};
    delete state.result;
    return '鱼饵已入水，等浮漂下沉再起竿。';
  }
  function reel(state,{cursor,qteHit:hit},now,player){
    const cast=state.cast;
    requireState(cast,'先选钓点下竿。');
    state.cast=null;
    if(now<cast.biteAt)return '收竿早了，鱼还没咬钩。';
    if(now>=cast.endsAt)return '鱼脱钩了，再来一竿。';
    const outcome=Number.isFinite(cursor)?qteHit(cast,cursor):['crit','hit','edge'].includes(hit)?hit:qteHit(cast,qteCursor(cast,now));
    const {type,id,quality}=cast.hooked,boss=quality>=4;
    if(boss&&cast.stage===1&&outcome!=='edge'){
      state.cast={...cast,stage:2,stageAt:now,endsAt:now+2800};
      return qteProfile(state.cast).prompt;
    }
    state.result={outcome,at:now,spot:cast.spot};
    if(outcome==='edge')return '擦钩脱线 · 力道偏了半分，大鱼摆尾溜走，再抛一竿！';
    if(type==='curio'){
      const message=openCurio(player,id);
      Object.assign(state.result,{curio:id,message});
      return message;
    }
    const crit=outcome==='crit',amount=crit?2:1;
    const isNew=!state.caught[id],reedBefore=hasBait(state,'reed'),poolBefore=hasSpot(state,'pool');
    state.caught[id]=(state.caught[id]??0)+amount;
    state.inventory[id]+=amount;
    updateTrap(state,now);
    const range=[[3,7],[11,19],[20,32],[36,49],[45,58]][quality-1];
    const units=Array.from({length:amount},()=>Math.round(rollInt(...range)*(crit?1.25:1)));
    const largest=Math.max(...units),b=player.leisure.garden.bistro;
    const record=largest>(state.records[id]??0);
    if(record){
      state.records[id]=largest;b.coins+=20;
      if(boss)player.starstone++;
    }
    const bonus=[];
    if(record)bonus.push('新尺码纪录！丹坊灵钱 +20'+(boss?' · 星纹石 +1':''));
    if(boss&&crit){
      player.starstone++;player.iron+=2;
      bonus.push('鱼王伴生奇珍【'+(id==='golden'?'赤鳞精铁':'月魄星砂')+'】 · 星纹石 +1 · 玄铁精矿 +2');
    }
    const curio=crit&&Math.random()<.32?rollCurio():null;
    if(curio)bonus.push(openCurio(player,curio));
    const seed=crit&&Math.random()<.55?(Math.random()<.5?'moon':'crimson'):null;
    if(seed)addSeeds(player,seed,1);
    const unlock=!reedBefore&&hasBait(state,'reed')?' · 芦苇虫已开放':!poolBefore&&hasSpot(state,'pool')?' · 桥下钟影潭已开放':'';
    const message=(crit?(boss?'★ 鱼王绝杀暴击':'★ 暴击起竿！双倍渔获')+' · ':'')+
      '钓获【'+fish[id].name+'】×'+amount+' · '+units.map(fishSize).join('、')+(boss?' · 冠绝旧渡':'')+
      ' · 已入鱼篓供丹阁入药'+(isNew?' · 初入鱼谱':'')+unlock+(seed?' · 捞起【'+herbs[seed].seed+'】':'')+
      (bonus.length?' · '+bonus.join(' · '):'');
    Object.assign(state.result,{id,amount,curio,message});
    return message;
  }
  function plant(garden,{bed,herb},now,player){
    requireState(plotOpen(player,bed)&&!garden.plots[bed],'请选择已开垦的空畦。');
    requireState(Object.hasOwn(herbs,herb)&&garden.seeds[herb]>0,'种子不足，可到育种台领种。');
    garden.seeds[herb]--;
    garden.plots[bed]={herb,readyAt:now+growthDuration(bed,herb),watered:false};
    return '已种下'+herbs[herb].name+'。';
  }
  function plantAll(garden,{herb},now,player){
    const open=garden.plots.map((crop,bed)=>!crop&&plotOpen(player,bed)?bed:-1).filter(bed=>bed>=0);
    const beds=open.slice(0,garden.seeds[herb]??0);
    requireState(beds.length,'需要空畦和可用种子。');
    for(const bed of beds)plant(garden,{bed,herb},now,player);
    return '已补种 '+beds.length+' 畦'+herbs[herb].name+'。';
  }
  function waterPlot(garden,{bed},now){
    const crop=Number.isInteger(bed)?garden.plots[bed]:null;
    requireState(crop&&!crop.watered&&now<crop.readyAt,'请选择尚未浇灌的生长期灵草。');
    const saved=Math.min(crop.readyAt-now,Math.max(10000,Math.floor((crop.readyAt-now)*.35)));
    crop.readyAt-=saved;crop.watered=true;
    return '灵泉浇灌 · 提前 '+Math.ceil(saved/1000)+' 秒成熟';
  }
  function harvest(garden,{bed},now,player){
    const crop=Number.isInteger(bed)?garden.plots[bed]:null;
    requireState(crop&&now>=crop.readyAt,'这块田还未成熟。');
    const herb=herbs[crop.herb];
    garden.herbs[crop.herb]=(garden.herbs[crop.herb]??0)+herb.yield;
    garden.plots[bed]=null;
    const gains=['+'+herb.yield+' '+herb.name];
    if(herb.bonus&&Math.random()<herb.roll){
      addSeeds(player,herb.bonus,1);
      gains.push((herb.bonus==='lotus'?'灵脉变异 ':'自留种 ')+'+1 '+herbs[herb.bonus].seed);
    }
    if(herb.starstone){player.starstone+=herb.starstone;gains.push('+1 星纹石');}
    return gains.join(' · ');
  }
  function harvestAll(garden,_pick,now,player){
    const gains=garden.plots.flatMap((crop,bed)=>crop&&now>=crop.readyAt?[harvest(garden,{bed},now,player)]:[]);
    requireState(gains.length,'暂无成熟的灵草。');
    return gains.join('；');
  }
  function reclaimShortage(player,bed){
    if(!Number.isInteger(bed)||!Object.hasOwn(reclamation,bed)||plotOpen(player,bed))return '';
    const entry=reclamation[bed],{garden,fishing}=player.leisure,missing=[];
    const haveCoins=garden.bistro?.coins??0;
    if(haveCoins<entry.coins)missing.push('丹坊灵钱差 '+(entry.coins-haveCoins)+'（现有 '+haveCoins+'/'+entry.coins+'）');
    for(const [key,need] of Object.entries(entry.cost??{})){
      const have=player[key]??0;
      if(have<need)missing.push(trainingRules.rewardName(key)+'差 '+(need-have)+'（现有 '+have+'/'+need+'）');
    }
    if(entry.fish){
      const haveFish=fishCount(fishing,entry.fish.ids),needFish=entry.fish.amount;
      const grade=fishGrades[fish[entry.fish.ids[0]].quality]+'灵鱼';
      const names=entry.fish.ids.map(id=>fish[id].name).join('／');
      if(haveFish<needFish)missing.push(grade+'差 '+(needFish-haveFish)+' 尾（现有 '+haveFish+'/'+needFish+'，需'+names+'）');
    }
    if(!missing.length)return '';
    return '暂无法开垦第 '+(bed+1)+' 畦：'+missing.join('、')+' · 可通过'+entry.source+'获取';
  }
  function canReclaim(player,bed){
    return Number.isInteger(bed)&&!!reclamation[bed]&&!plotOpen(player,bed)&&reclaimShortage(player,bed)==='';
  }
  function reclaimPlot(garden,{bed},_now,player){
    requireState(Number.isInteger(bed)&&Object.hasOwn(reclamation,bed)&&!plotOpen(player,bed),'这畦灵田已开放。');
    const shortage=reclaimShortage(player,bed);
    requireState(!shortage,shortage);
    const {coins,cost,fish}=reclamation[bed];
    garden.bistro.coins-=coins;
    spend(player,cost??{});
    if(fish)spendFish(player.leisure.fishing,fish.amount,fish.ids);
    garden.unlockedPlots.push(bed);
    return '已开垦第 '+(bed+1)+' 畦灵田。';
  }
  function canBreed(player,key){
    const recipe=seedRecipes[key];
    return !!recipe&&canPay(player,recipe.resources??{})&&canPay(player.leisure.garden.seeds,recipe.seeds??{})&&
      fishCount(player.leisure.fishing)>=(recipe.fish??0);
  }
  function breedSeed(_garden,{herb},_now,player){
    requireState(Object.hasOwn(seedRecipes,herb)&&canBreed(player,herb),'领种或培育所需材料不足。');
    const recipe=seedRecipes[herb],id=recipe.herb??herb;
    spend(player,recipe.resources??{});
    spend(player.leisure.garden.seeds,recipe.seeds??{});
    spendFish(player.leisure.fishing,recipe.fish??0);
    addSeeds(player,id,recipe.amount);
    return recipe.name+' · '+herbs[id].seed+' +'+recipe.amount;
  }
  function sanitizeBistro(garden,now,open){
    const b=garden.bistro??={},count=trainingRules.count;
    if(open&&!b.pantryStarterGiven){
      garden.herbs.mist=(garden.herbs.mist??0)+3;
      garden.herbs.dew=(garden.herbs.dew??0)+1;
      garden.pills.clear=(garden.pills.clear??0)+2;
      b.pantryStarterGiven=true;
      if(!b.jobs?.some(Boolean)&&!b.guests?.some(Boolean))b.lastSettledAt=now;
    }
    b.coins=count(b.coins??40);
    b.exp=count(b.exp);
    if(!bounties.some(entry=>Object.keys(entry).every(key=>entry[key]===b.fishBounty?.[key])))b.fishBounty={...bounties[0]};
    b.servedCount=count(b.servedCount);
    for(const key of ['level','furnaceLevel'])b[key]=Math.max(1,Math.min(4,count(b[key])));
    b.staffEnergy??={};
    for(const [role,tiers] of Object.entries(staff)){
      const unlocked=role+'Unlocked',tier=role+'Tier',energy=role+'Stamina';
      b[unlocked]=[1,2,3].filter(n=>n===1||(Array.isArray(b[unlocked])&&b[unlocked].includes(n)));
      b[tier]=b[unlocked].includes(b[tier])?b[tier]:1;
      const record=b.staffEnergy[role]??={};
      for(const n of b[unlocked]){
        record[n]=Math.min(tiers[n-1].cap,count(n===b[tier]?(b[energy]??record[n]):record[n]));
      }
      b[energy]=record[b[tier]];
    }
    b.menu=[...new Set((Array.isArray(b.menu)?b.menu:['clear','silverPill','guard']).filter(id=>Object.hasOwn(recipes,id)))];
    b.selfLock??={};
    if(!sellable(garden,b.featured))b.featured=b.menu.find(id=>sellable(garden,id))??'';
    delete b.lastFire;
    b.jobs??=[];
    for(const job of b.jobs)if(job)delete job.tended;
    b.guests??=[];
    b.serving??=null;
    b.pendingOrbs??={};
    b.premiumElixirs=Math.min(count(b.premiumElixirs),count(garden.pills.elixir));
    b.lastSettledAt=Math.min(now,count(b.lastSettledAt??now));
    b.offlineReport??='';
  }
  const layoutFor=b=>bistroLevels[b.level-1];
  const sellable=(garden,id)=>garden.bistro.menu.includes(id)&&!garden.bistro.selfLock[id]&&readyRecipe(garden,id);
  const canBrew=(garden,fishing,id)=>readyRecipe(garden,id)&&garden.herbs[recipes[id].herb]>=1&&
    (!recipes[id].fish||fishCount(fishing,recipes[id].fish)>0);
  function activeStaff(b,role){
    const tier=b[role+'Tier'];
    if(tier===1)return tier;
    const reserved=role==='chef'?b.jobs.filter(job=>job?.staff===tier).length:Number(b.serving?.staff===tier);
    return b[role+'Stamina']>reserved?tier:1;
  }
  function setStaffEnergy(b,role,tier,value){
    b.staffEnergy[role][tier]=value;
    if(b[role+'Tier']===tier)b[role+'Stamina']=value;
  }
  function useStaffEnergy(b,role,tier){
    if(tier>1)setStaffEnergy(b,role,tier,Math.max(0,b.staffEnergy[role][tier]-1));
  }
  function startBrew(garden,fishing,id,slot,now){
    const b=garden.bistro,pill=recipes[id],level=activeStaff(b,'chef');
    const chef=staff.chef[level-1],furnace=furnaces[b.furnaceLevel-1];
    const mastery=garden.mastery?.[id]??0;
    const masteryDouble=Math.min(.20,mastery*.02);
    garden.herbs[pill.herb]--;
    if(pill.fish)spendFish(fishing,1,pill.fish);
    const premium=!!pill.optionalFish&&fishCount(fishing,pill.optionalFish)>0;
    if(premium)spendFish(fishing,1,pill.optionalFish);
    b.jobs[slot]={recipe:id,start:now,end:now+Math.ceil(pill.seconds*1000/(chef.speed*furnace.speed)),
      staff:level,doubleRate:Math.min(.85,chef.double+furnace.double+masteryDouble),premium};
  }
  function finishBrew(garden,slot,now){
    const b=garden.bistro,job=b.jobs[slot],id=job.recipe,amount=Math.random()<job.doubleRate?2:1;
    garden.pills[id]=(garden.pills[id]??0)+amount;
    garden.mastery[id]=(garden.mastery[id]??0)+1;
    if(job.premium)b.premiumElixirs+=amount;
    useStaffEnergy(b,'chef',job.staff);
    b.jobs[slot]=null;
    b.lastBrew={at:now,slot,recipe:id,amount};
    return (amount===2?'双倍出丹！':'丹成！')+recipes[id].name+' ×'+amount;
  }
  function takePill(garden,id){
    const b=garden.bistro,premium=id==='elixir'&&garden.pills[id]<=b.premiumElixirs;
    if(premium)b.premiumElixirs--;
    garden.pills[id]--;
    return premium;
  }
  const tipOrbNames={orb1:'一品经验珠',orb2:'二品经验珠',orb3:'三品经验珠'};
  const tipText=tips=>Object.entries(tips).map(([key,n])=>'+'+n+' '+(tipOrbNames[key]??trainingRules.rewardItems({[key]:n})[0].name)).join(' · ');
  function serve(garden,table,level,now,player){
    const b=garden.bistro,guest=b.guests[table],id=guest.recipe,pill=recipes[id];
    const premium=takePill(garden,id),waiter=staff.waiter[level-1];
    const isFeatured=b.featured===id;
    const coins=Math.round((premium?240:pill.coins)*waiter.pay*(b.level===4?1.25:1)*(isFeatured?1.2:1));
    const exp=(premium?18:pill.exp)+(isFeatured?1:0);
    useStaffEnergy(b,'waiter',level);
    b.coins+=coins;
    b.exp+=exp;
    b.servedCount++;
    const tips=pill.tips&&Math.random()<pill.tip?pill.tips[Math.floor(Math.random()*pill.tips.length)]:{};
    for(const [key,n] of Object.entries(tips)){
      if(Object.hasOwn(tipOrbNames,key))b.pendingOrbs[key]=(b.pendingOrbs[key]??0)+n;
      else if(key.startsWith('seed_'))addSeeds(player,key.slice(5),n);
      else player[key]+=n;
    }
    Object.assign(guest,{servedAt:now,leaveAt:now+2100,coins,exp,tips});
    return visitors[guest.kind].review+' · +'+coins+' 灵钱 · +'+exp+' 声望'+(tipText(tips)?' · '+tipText(tips):'');
  }
  function seatGuests(garden,fishing,now){
    const b=garden.bistro;
    const sellableMenu=b.menu.filter(id=>sellable(garden,id));
    const browsingMenu=sellableMenu.length?sellableMenu:Object.keys(recipes).filter(id=>readyRecipe(garden,id));
    const seatedKinds=new Set(b.guests.filter(Boolean).map(guest=>guest.kind));
    for(let table=0;table<layoutFor(b).tables;table++){
      if(b.guests[table])continue;
      const readyOptions=sellableMenu.filter(id=>{
        const orders=b.guests.filter(guest=>guest&&guest.servedAt==null&&guest.recipe===id).length;
        const supply=(garden.pills[id]??0)+b.jobs.filter(job=>job?.recipe===id).length;
        const pill=recipes[id];
        const raw=Math.min(garden.herbs[pill.herb]??0,pill.fish?fishCount(fishing,pill.fish):99);
        return supply+raw>orders;
      });
      const options=readyOptions.length?readyOptions:browsingMenu;
      const vipRate=(b.level===4?.28:b.level===3?.20:.12)*(activeStaff(b,'waiter')===3?2:1);
      const vip=Math.random()<vipRate;
      const preferred=options.includes('elixir')&&(options.length===1||vip)?['elder']:
        vip?['elder','merchant']:['male-cultivator','female-cultivator','child','farmer'];
      let available=preferred.filter(kind=>!seatedKinds.has(kind));
      if(!available.length)available=Object.keys(visitors).filter(kind=>!seatedKinds.has(kind));
      const kind=available[Math.floor(Math.random()*available.length)];
      const recipe=b.featured&&options.includes(b.featured)&&Math.random()<.45?b.featured:
        visitors[kind].orders.find(id=>options.includes(id))??options[0];
      b.guests[table]={kind,recipe,enteredAt:now,arriveAt:now+950,patienceAt:now+(readyOptions.length?30000:42000)};
      seatedKinds.add(kind);
    }
  }
  function dispatch(garden,fishing,now){
    const b=garden.bistro;
    seatGuests(garden,fishing,now);
    for(let slot=0;slot<layoutFor(b).stoves;slot++){
      if(b.jobs[slot])continue;
      const id=b.menu.find(id=>sellable(garden,id)&&canBrew(garden,fishing,id)&&
        b.guests.filter(guest=>guest?.recipe===id&&guest.servedAt==null).length>
        (garden.pills[id]??0)+b.jobs.filter(job=>job?.recipe===id).length);
      if(id)startBrew(garden,fishing,id,slot,now);
    }
    if(!b.serving){
      const table=b.guests.findIndex(guest=>guest&&guest.servedAt==null&&guest.arriveAt<=now&&
        sellable(garden,guest.recipe)&&garden.pills[guest.recipe]>0);
      if(table>=0){
        const level=activeStaff(b,'waiter');
        b.serving={table,staff:level,start:now,end:now+Math.ceil(3000/staff.waiter[level-1].speed)};
      }
    }
  }
  function workAt(garden,now,player){
    const b=garden.bistro;
    for(const [slot,job] of b.jobs.entries())if(job&&job.end<=now)finishBrew(garden,slot,now);
    let sale;
    if(b.serving?.end<=now){
      const {table,staff:level}=b.serving;
      b.serving=null;
      const guest=b.guests[table];
      if(guest&&sellable(garden,guest.recipe)&&garden.pills[guest.recipe]>0){
        const text=serve(garden,table,level,now,player);
        sale={text,guest};
      }
    }
    for(const [table,guest] of b.guests.entries()){
      if(guest&&(guest.leaveAt??guest.patienceAt)<=now&&b.serving?.table!==table)b.guests[table]=null;
    }
    return sale;
  }
  function nextBistroAt(b,after){
    const times=[b.serving?.end,...b.jobs.map(job=>job?.end)];
    for(const guest of b.guests){
      if(!guest)continue;
      if(guest.servedAt!=null)times.push(guest.leaveAt);
      else times.push(guest.arriveAt,guest.patienceAt);
    }
    return Math.min(...times.filter(time=>time>after));
  }
  function bistroNeedsTick(garden,fishing,now){
    const b=garden.bistro;
    if(!b.pantryStarterGiven)return true;
    const deadlines=[b.serving?.end,...b.jobs.map(job=>job?.end)];
    for(const guest of b.guests){
      if(!guest)continue;
      if(guest.servedAt!=null)deadlines.push(guest.leaveAt);
      else deadlines.push(guest.patienceAt,guest.arriveAt>b.lastSettledAt?guest.arriveAt:undefined);
    }
    return deadlines.some(time=>time<=now)||b.guests.filter(Boolean).length<layoutFor(b).tables;
  }
  function settleBistro(player,now,{live=false}={}){
    const {garden,fishing}=player.leisure,b=garden.bistro;
    if(!player.claimed.includes('outerCourt')||(!live&&now-b.lastSettledAt<20000))return '';
    const tally={coins:0,exp:0,served:0,tips:{}};
    // Live activation starts idle work now. Offline replay resumes from the saved simulation clock.
    let time=live&&!b.guests.some(Boolean)&&!b.jobs.some(Boolean)?now:b.lastSettledAt,lastSale;
    let sale=workAt(garden,time,player);
    while(true){
      if(sale){
        const {guest}=sale;
        lastSale=sale.text;
        tally.served++;
        tally.coins+=guest.coins;
        tally.exp+=guest.exp;
        for(const [key,n] of Object.entries(guest.tips))tally.tips[key]=(tally.tips[key]??0)+n;
      }
      if(tally.served>=25){
        // Carry in-flight work into the present so repeated reads cannot settle the same absence.
        const skip=now-time;
        for(const job of b.jobs)if(job){job.start+=skip;job.end+=skip;}
        for(const guest of b.guests)if(guest){
          for(const key of ['enteredAt','arriveAt','patienceAt','servedAt','leaveAt'])if(guest[key]!=null)guest[key]+=skip;
        }
        if(b.serving){b.serving.start+=skip;b.serving.end+=skip;}
        break;
      }
      dispatch(garden,fishing,time);
      // Skip historical browsing cycles when no listed recipe can produce a sale.
      if(time<now&&!b.serving&&!b.jobs.some(Boolean)&&
        !b.menu.some(id=>sellable(garden,id)&&(garden.pills[id]>0||canBrew(garden,fishing,id)))){
        workAt(garden,now,player);
        seatGuests(garden,fishing,now);
        break;
      }
      time=nextBistroAt(b,time);
      if(time>now)break;
      sale=workAt(garden,time,player);
    }
    b.lastSettledAt=now;
    if(live)return lastSale??'';
    if(!tally.served)return '';
    b.offlineReport='招待 '+tally.served+' 位 · +'+tally.coins+' 灵钱 · +'+tally.exp+' 声望'+
      (tipText(tally.tips)?' · '+tipText(tally.tips):'');
    return b.offlineReport;
  }
  function brew(garden,{recipe,slot},now,player){
    const b=garden.bistro,fishing=player.leisure.fishing;
    requireState(readyRecipe(garden,recipe),'这张丹方尚未解锁。');
    requireState(canBrew(garden,fishing,recipe),'所需灵草或灵鱼不足。');
    if(slot===undefined)slot=Array.from({length:layoutFor(b).stoves},(_,i)=>i).find(i=>!b.jobs[i]);
    requireState(Number.isInteger(slot)&&slot>=0&&slot<layoutFor(b).stoves&&!b.jobs[slot],
      '这尊丹炉暂不可用，请选择空炉。');
    startBrew(garden,fishing,recipe,slot,now);
    return '开炉：'+recipes[recipe].name;
  }
  function serveGuest(garden,{table},now,player){
    const b=garden.bistro,guest=Number.isInteger(table)?b.guests[table]:null;
    requireState(guest&&guest.servedAt==null&&guest.arriveAt<=now,'请等客人入座。');
    requireState(sellable(garden,guest.recipe)&&garden.pills[guest.recipe]>0,'这位客人点的丹药还未备好。');
    const level=b.serving?.table===table?b.serving.staff:activeStaff(b,'waiter');
    if(b.serving?.table===table)b.serving=null;
    return serve(garden,table,level,now,player);
  }
  function readyTables(garden,now){
    const stock={...garden.pills},tables=[];
    for(const [table,guest] of garden.bistro.guests.entries()){
      if(guest&&guest.servedAt==null&&guest.arriveAt<=now&&sellable(garden,guest.recipe)&&stock[guest.recipe]>0){
        tables.push(table);
        stock[guest.recipe]--;
      }
    }
    return tables;
  }
  function serveAllGuests(garden,_pick,now,player){
    const tables=readyTables(garden,now),tips={};
    requireState(tables.length,'堂前暂无可奉丹的客人。');
    let totalCoins=0,totalExp=0;
    for(const table of tables){
      serveGuest(garden,{table},now,player);
      const guest=garden.bistro.guests[table];
      totalCoins+=guest.coins;
      totalExp+=guest.exp;
      for(const [key,n] of Object.entries(guest.tips))tips[key]=(tips[key]??0)+n;
    }
    const tipStr=tipText(tips);
    return '堂前奉丹 '+tables.length+' 席 · 共得 +'+totalCoins+' 灵钱 · +'+totalExp+' 声望'+(tipStr?' · '+tipStr:'');
  }
  function upgradeBistro(garden){
    const b=garden.bistro,next=bistroLevels[b.level];
    requireState(next&&b.coins>=next.coins&&b.exp>=next.exp,'扩建所需丹坊灵钱或声望不足。');
    b.coins-=next.coins;
    b.level++;
    return '已扩建至'+next.name+' · '+next.stoves+' 尊炉 · '+next.tables+' 张木案';
  }
  function upgradeFurnace(garden,_pick,_now,player){
    const b=garden.bistro,next=furnaces[b.furnaceLevel];
    requireState(next&&b.coins>=next.coins&&canPay(player,next.materials),'升炉所需丹坊灵钱或材料不足。');
    b.coins-=next.coins;
    spend(player,next.materials);
    b.furnaceLevel++;
    return '炼丹炉已升为'+next.name;
  }
  function hireStaff(garden,{role,tier},_now,player){
    const b=garden.bistro,wanted=Object.hasOwn(staff,role)&&Number.isInteger(tier)?staff[role][tier-1]:null;
    requireState(wanted&&b.level>=tier,'请先扩建丹阁以开放该员工。');
    const unlocked=b[role+'Unlocked'];
    if(!unlocked.includes(tier)){
      const materials=wanted.materials??{};
      requireState(b.coins>=wanted.coins&&canPay(player,materials),'聘用所需丹坊灵钱或材料不足。');
      b.coins-=wanted.coins;
      spend(player,materials);
      unlocked.push(tier);
      setStaffEnergy(b,role,tier,wanted.cap);
    }
    b[role+'Tier']=tier;
    b[role+'Stamina']=b.staffEnergy[role][tier];
    return wanted.name+'已上岗。';
  }
  function refillStaff(garden,{payment},_now,player){
    const b=garden.bistro,fishing=player.leisure.fishing;
    requireState(Object.keys(staff).some(role=>b[role+'Stamina']<staff[role][b[role+'Tier']-1].cap),'当前上岗员工的精力已满。');
    if(payment==='fish'){
      requireState(fishCount(fishing,commonFish)>0,'需要 1 尾银线鲦或青尾鲫。');
      spendFish(fishing,1,commonFish);
    }else{
      requireState(b.coins>=18,'需要 18 丹坊灵钱。');
      b.coins-=18;
    }
    for(const role of Object.keys(staff)){
      const cap=staff[role][b[role+'Tier']-1].cap;
      if(cap)setStaffEnergy(b,role,b[role+'Tier'],cap);
    }
    return '炼丹师与侍丹员精力已补满。';
  }
  function changeMenu(garden,{recipe},_now,_player,lock=false){
    const b=garden.bistro;
    requireState(readyRecipe(garden,recipe),'这张丹方尚未解锁。');
    if(lock)b.selfLock[recipe]=!b.selfLock[recipe];
    else if(b.menu.includes(recipe))b.menu=b.menu.filter(id=>id!==recipe);
    else b.menu.push(recipe);
    if(!sellable(garden,recipe)){
      if(b.guests[b.serving?.table]?.recipe===recipe)b.serving=null;
      b.guests=b.guests.map(guest=>guest?.recipe===recipe&&guest.servedAt==null?null:guest);
    }
    if(!sellable(garden,b.featured))b.featured=b.menu.find(id=>sellable(garden,id))??'';
    return recipes[recipe].name+(lock?(b.selfLock[recipe]?'已自留':'已解除自留'):(b.menu.includes(recipe)?'已上架':'已下架'));
  }
  function setFeatured(garden,{recipe}){
    requireState(readyRecipe(garden,recipe),'这张丹方尚未解锁。');
    const b=garden.bistro;
    if(!b.menu.includes(recipe))b.menu.push(recipe);
    b.selfLock[recipe]=false;
    b.featured=recipe;
    return '今日招牌已定为「'+recipes[recipe].name+'」（食客偏爱 · 赏银 +20% · 声望 +1）';
  }
  function takeBistroOrbs(player){
    const b=player.leisure.garden.bistro,pending=b.pendingOrbs;
    b.pendingOrbs={};
    return Object.entries(pending).map(([key,n])=>[Number(key.slice(3)),n]);
  }
  function prepare(state,{recipe},_now,player){
    requireState(Object.hasOwn(recipes,recipe)&&state.pills[recipe]>0,'手上没有这枚丹药。');
    const pill=recipes[recipe],stats=player.elixirStats;
    const {hp,attack}=pillEffects(pill,stats);
    const gains=effectText(pill,stats);
    if(pill.uses&&(hp||attack))stats[pill.uses]=(stats[pill.uses]??0)+1;
    takePill(state,recipe);
    const cultivation=pill.cultivation??0;
    stats.hp+=hp;stats.attack+=attack;stats.cultivation+=cultivation;
    player.cultivation+=cultivation;player.iron+=pill.iron??0;player.pages+=pill.pages??0;
    return {text:'已服用'+pill.name+' · '+gains,orb:pill.orb,orbs:pill.orbs};
  }
  function feedFish(state,_pick,_now,player){
    requireState(fishCount(state)>=2,'需要 2 尾可投喂的灵鱼。');
    spendFish(state,2);player.pages++;player.cultivation+=6;player.sand++;
    return '已投喂同门 · 伙伴心得 +1 · 修为 +6 · 灵砂 +1';
  }
  function exchangeFish(state,_pick,_now,player){
    requireState(fishCount(state)>=1,'需要 1 尾富余灵鱼。');
    spendFish(state,1);player.iron++;
    return '灵鱼换材 · 玄铁精矿 +1';
  }
  const veinSites=[[72,43],[25,57],[85,67]];
  const seekingLimit=5,seekingPeriod=45000;
  const relics={
    array:{name:'残缺阵盘',reward:{sand:1,iron:3,coins:35},icon:'sand'},
    coin:{name:'前朝渡钱',reward:{marrow:1,coins:45},icon:'marrow'},
    jade:{name:'剑意碎玉',reward:{sand:2,coins:50},icon:'sand'},
    pestle:{name:'青铜药杵',reward:{seed_crimson:1,iron:4,coins:55},icon:'seed_crimson'},
    arrow:{name:'寒铁古镞',reward:{starstone:1,iron:5,coins:60},icon:'iron'},
    compass:{name:'星陨罗经',reward:{starstone:2,seed_moon:1,coins:70},icon:'starstone'}
  };
  function nextVein(seeking){
    const [x,y]=veinSites[seeking.notes.length]??[16+Math.random()*68,22+Math.random()*56];
    seeking.vein={x,y,id:(seeking.vein?.id??0)+1};
  }
  function seekingEnergy(seeking,now){
    const elapsed=Math.max(0,now-seeking.chargeAt);
    const charges=Math.min(seekingLimit,seeking.charges+Math.floor(elapsed/seekingPeriod));
    return {charges,seconds:Math.ceil((seekingPeriod-elapsed%seekingPeriod)/1000)};
  }
  function settleSeeking(seeking,now){
    seeking.notes??=[];
    seeking.relics??={};
    seeking.charges??=seekingLimit;
    seeking.chargeAt??=now;
    const {charges}=seekingEnergy(seeking,now);
    seeking.chargeAt=charges===seekingLimit?now:seeking.chargeAt+(charges-seeking.charges)*seekingPeriod;
    seeking.charges=charges;
    if(!seeking.vein)nextVein(seeking);
  }
  function digVein(seeking,{x,y,id},now,player){
    requireState(id===seeking.vein.id,'此处灵穴已迁移，请重新探脉。');
    const distance=Math.hypot(x-seeking.vein.x,y-seeking.vein.y);
    requireState(Number.isFinite(x)&&Number.isFinite(y)&&x>=0&&x<=100&&y>=0&&y<=100&&distance<=20,
      '此处灵气太淡，请移至「灵气激荡」再落铲。');
    requireState(seeking.charges>0,'寻龙灵力不足。');
    const critical=distance<=8.5;
    let name, reward, icon, note;
    if(seeking.notes.length<trail.length){
      const place=trail[seeking.notes.length];
      seeking.notes.push(place);
      name=landmarks[place].name+' · 渡灯刻记';
      note=landmarks[place].note;
      reward={iron:3,sand:1};
      icon='sand';
    }else{
      const pool=Object.keys(relics);
      const key=pool[Math.floor(Math.random()*pool.length)];
      const relic=relics[key];
      ({name,icon}=relic);
      reward={...relic.reward};
      seeking.relics[key]=(seeking.relics[key]??0)+1;
    }
    if(critical)for(const key of Object.keys(reward))reward[key]*=2;
    const {coins,...materials}=reward;
    if(coins)player.leisure.garden.bistro.coins+=coins;
    trainingRules.grantReward(player,materials);
    seeking.charges--;
    nextVein(seeking);
    const text=[critical?'正中龙穴 · 双倍暴击出土':null,name,trainingRules.rewardText(materials),
      coins?'丹坊灵钱 +'+coins:null,note].filter(Boolean).join(' · ');
    return {text,name,icon,critical,reward};
  }
  function refillSeeking(seeking,{payment},now,player){
    requireState(seeking.charges<seekingLimit,'寻龙灵力已满。');
    const bistro=player.leisure.garden.bistro;
    if(payment==='coins'){
      requireState(bistro.coins>=25,'需要 25 丹坊灵钱。');
      bistro.coins-=25;
    }else{
      requireState(payment==='sand'&&player.sand>=1,'需要 1 灵砂。');
      player.sand--;
    }
    seeking.charges=seekingLimit;
    seeking.chargeAt=now;
    return '寻龙灵力已注满。';
  }
  function readStory(state,_pick,now,player){
    requireState(state.notes.length===trail.length,'请先找齐三条引渡线索。');
    if(state.storyRead)return '这段见闻已归档。';
    const accrued=trainingRules.meditation(player,now);
    const oldRate=trainingRules.meditationRate(player);
    state.storyRead=true;
    if(player.meditatingSince){
      const rate=trainingRules.meditationRate(player);
      const fraction=(Math.max(0,now-player.meditatingSince)%oldRate)/oldRate;
      player.meditatingSince=now-Math.floor((accrued+fraction)*rate);
    }
    sanitize(player,now);
    return '已归档《两灯引渡》 · 云髓 +2 · 灵砂 +1 · 玄冰月兰种 +1 · 外院静修上限提升至 90';
  }
  const actions={
    deliverBounty:['fishing',deliverBounty],claimTrap:['fishing',claimTrap],
    cast:['fishing',startCast],feedFish:['fishing',feedFish],exchangeFish:['fishing',exchangeFish],reel:['fishing',reel],exchangeFishSeed:['fishing',(state,_pick,now,player)=>breedSeed(state,{herb:'fish'},now,player)],
    plant:['garden',plant],plantAll:['garden',plantAll],waterPlot:['garden',waterPlot],harvest:['garden',harvest],harvestAll:['garden',harvestAll],
    reclaimPlot:['garden',reclaimPlot],breedSeed:['garden',breedSeed],brew:['garden',brew],prepare:['garden',prepare],consume:['garden',prepare],
    bistroTick:['garden',(_garden,_pick,now,player)=>settleBistro(player,now,{live:true})],
    serveGuest:['garden',serveGuest],serveAll:['garden',serveAllGuests],upgradeBistro:['garden',upgradeBistro],
    upgradeFurnace:['garden',upgradeFurnace],hireStaff:['garden',hireStaff],refillStaff:['garden',refillStaff],
    toggleMenu:['garden',changeMenu],toggleSelfLock:['garden',(garden,pick,now,player)=>changeMenu(garden,pick,now,player,true)],
    setFeatured:['garden',setFeatured],
    dismissBistroReport:['garden',garden=>{garden.bistro.offlineReport='';return '';}],
    digVein:['seeking',digVein],refillSeeking:['seeking',refillSeeking],readStory:['seeking',readStory]
  };
  function apply(state,pick,index,clears,tasks,now){
    requireState(pick&&Object.hasOwn(actions,pick.action),'找不到这项活动。');
    const [key,action]=actions[pick.action];
    const gates=unlocks(state,index,clears,tasks);
    requireState(gates[key]||(pick.action==='deliverBounty'&&gates.garden),locations[key].locked);
    sanitize(state,now,{openBistro:pick.action==='bistroTick'});
    if(!['bistroTick','deliverBounty','reclaimPlot'].includes(pick.action))settleBistro(state,now);
    return action(state.leisure[key],pick,now,state);
  }
  return {locations,baits,spots,fish,herbs,recipes,landmarks,trail,relics,seekingEnergy,seekingLimit,initial,unlocks,apply,hasSpot,hasBait,readyRecipe,
    sanitize,fishBonus,fishCount,fishImage,fishGrades,qteCursor,canCast,effectText,spotComplete,plotOpen,reclamation,
    canPay,canReclaim,reclaimShortage,growthDuration,qteProfile,fishSize,trapStock,seedRecipes,canBreed,addSeeds,bistroLevels,furnaces,staff,visitors,layoutFor,canBrew,sellable,tipText,
    settleBistro,bistroNeedsTick,takeBistroOrbs,activeStaff,readyTables,commonFish};
})();
