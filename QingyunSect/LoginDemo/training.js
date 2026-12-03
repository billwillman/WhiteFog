const trainingRules=(()=>{
  const companions={adept:'守关阵修',blade:'巡山剑修',ward:'护阵弟子'};
  const paths={
    sword:{name:'剑修',art:'归锋',detail:'两次有效攻击叠满剑印，归锋削去云盾并提高这次伤害。'},
    body:{name:'体修',art:'震岳',detail:'迎住震地保护药碗并蓄劲，下一次攻击震开云盾。'}
  };
  const gateRoutes={
    public:{name:'公渡',note:'把阵契交给栖霞观。护住阵舟，守过雾鸢和石傀两拨；胜后走公渡。',passage:'公渡 · 登记放行',battle:'守住公渡护阵舟'},
    hidden:{name:'隐渡',note:'把阵契交给引路人。在守阵人合阵前夺取阵眼；胜后凭过路符走隐渡，守关阵修将护送伤员回山。',passage:'隐渡 · 凭符放行',battle:'赴隐渡夺取阵眼'}
  };
  const mirrorCut=12,erosion={cost:5,cut:8},runeCut=6,runeCost=2;
  const realms=[
    {name:'炼气一层',attack:0,hp:0},
    {name:'炼气二层',attack:1,hp:10,cost:30,milestone:'lampsDone',requirement:'巡灯交差'},
    {name:'炼气圆满',attack:2,hp:20,cost:50,milestone:'innerEntered',requirement:'正式入门'},
    {name:'筑基初期',attack:4,hp:40,cost:50,activity:'tower3',requirement:'领取历练塔第三层首通奖励'}
  ];
  const activityMaterials={cultivation:'修为',pages:'伙伴心得',sand:'灵砂',marrow:'云髓',iron:'玄铁精矿',starstone:'星纹石'};
  const seedKey=key=>key.startsWith('seed_')?key.slice(5):null;
  const rewardName=key=>activityMaterials[key]??leisureRules.herbs[seedKey(key)]?.seed??key;
  const realmRewardKey=key=>key==='seed_lotus'?'seed_moon':key==='seed_zhi'?'seed_lotus':key;
  const realmReward=stacks=>Object.fromEntries(Object.entries(stacks).map(([key,n])=>[realmRewardKey(key),n]));
  function grantReward(s,reward){
    for(const [key,amount] of Object.entries(reward)){
      const seed=seedKey(key);
      if(seed)leisureRules.addSeeds(s,seed,amount);
      else s[key]+=amount;
    }
  }
  const activities=window.qingyunActivities??{};
  const realmInfo=s=>realms[s.realm-1];
  const breakthrough=s=>{
    const next=realms[s.realm];
    if(!next)return null;
    const open=next.milestone?s.claimed.includes(next.milestone):s.activities?.[next.activity]?.paidDay!=null;
    return {...next,open};
  };
  const swordCost=s=>s.swordRank===0?1:s.swordRank===1&&s.claimed.includes('innerEntered')?2:0;
  const lessonCost=s=>s.allyRank===0?1:s.allyRank===1&&s.claimed.includes('innerEntered')?2:0;
  const mirrorStrength=s=>mirrorCut+(s.mirrorRank?4:0);
  const rewardItems=reward=>Object.entries(reward).map(([key,amount])=>({key,name:rewardName(key),amount}));
  const rewardText=reward=>rewardItems(reward).map(({name,amount})=>name+' +'+amount).join('、');
  const activityDay=now=>Math.floor((now+8*3600000)/86400000);
  const realmQuota=3;
  const realmRemaining=(s,now=Date.now())=>realmQuota-
    (s.realmRuns?.day===activityDay(now)?Math.min(realmQuota,count(s.realmRuns.used)):0);
  function enterSecretRealm(s,now){
    requireState(activityStatus(s,'thunderGlen',now)==='available','今日秘境探索次数已满');
    s.realmRuns={day:activityDay(now),used:realmQuota-realmRemaining(s,now)+1};
    const token=crypto.randomUUID();
    s.activeRealmRuns.push(token);
    return token;
  }
  function settleRealmRun(s,{token,stacks,items}){
    requireState(typeof token==='string'&&s.activeRealmRuns.includes(token),'秘境已结算或玉简已失效');
    const reward=realmReward(stacks);
    for(const [key,value] of Object.entries(reward)){
      requireState(count(value)===value&&(['marrow','iron','starstone','sand'].includes(key)||
        (seedKey(key)&&Object.hasOwn(leisureRules.herbs,seedKey(key)))),'秘境行囊材料无效');
    }
    for(const item of items.filter(item=>item.kind==='gear')){
      requireState(Object.hasOwn(gearSlots,item.slot)&&[2,3,4,5].includes(item.quality),'秘境装备无效');
      bagItem(s,item.slot,item.quality);
    }
    grantReward(s,reward);
    s.activeRealmRuns=s.activeRealmRuns.filter(id=>id!==token);
  }
  const escortLevel=s=>Number.isSafeInteger(s.escortLevel)&&s.escortLevel>0?s.escortLevel:
    s.activities?.marrowEscort?.paidDay!=null?2:1;
  function escortReward(level){
    return {cultivation:12+(level-1)*6,marrow:2+Math.floor((level-1)/2),iron:3+level,seed_dew:2,
      ...(level>=3?{seed_crimson:1}:{}),...(level>=5?{starstone:1}:{})};
  }
  function activityStatus(s,id,now=Date.now()){
    if(!Object.hasOwn(activities,id))return 'locked';
    const entry=activities[id],record=s.activities?.[id];
    if(id==='thunderGlen')return (entry.realm&&s.realm<entry.realm)?'locked':realmRemaining(s,now)?'available':'claimed';
    if(record?.earnedDay!=null)return 'pending';
    if(id==='marrowEscort'){
      const cleared=s.activityStages??[];
      return s.claimed.includes('outerCourt')||cleared.includes('4-2')||
        s.claimed.includes(entry.milestone)?'available':'locked';
    }
    if(record?.paidDay!=null&&(!entry.daily||record.paidDay>=activityDay(now)))return 'claimed';
    if((entry.stage&&!s.activityStages?.includes(entry.stage))||(entry.milestone&&!s.claimed.includes(entry.milestone))||(entry.realm&&s.realm<entry.realm)||
      (entry.previous&&s.activities?.[entry.previous]?.paidDay==null))return 'locked';
    return 'available';
  }
  function finishActivity(s,id,now){
    if(id==='thunderGlen'||activityStatus(s,id,now)!=='available')return false;
    const records=s.activities??={};
    (records[id]??={}).earnedDay=activityDay(now);
    return true;
  }
  function claimActivity(s,id){
    const record=s.activities?.[id];
    requireState(id!=='thunderGlen'&&Object.hasOwn(activities,id)&&record?.earnedDay!=null,'没有可交差的活动奖励');
    const reward=id==='marrowEscort'?escortReward(escortLevel(s)):activities[id].reward;
    grantReward(s,reward);
    if(id==='marrowEscort')s.escortLevel=escortLevel(s)+1;
    record.paidDay=record.earnedDay;
    delete record.earnedDay;
    return reward;
  }
  const gateArts={
    public:{id:'substitute',name:'代受符',detail:'每战一次，同行伙伴将被震地击倒时，由主角替他承受这次伤害。'},
    hidden:{id:'erosion',name:'蚀甲印',detail:'每战首次云盾开启时，主角气血超过 '+erosion.cost+' 点且云盾尚有余量，消耗 '+erosion.cost+' 点气血再削去最多 '+erosion.cut+' 点云盾。'}
  };
  const arts={guard:'护脉',seal:'镇行符',sword:paths.sword.art,body:paths.body.art,
    ...Object.fromEntries(Object.values(gateArts).map(art=>[art.id,art.name]))};
  const learnedGateArt=s=>s.claimed.includes('gateLesson')?gateArts[s.gateRoute]:null;
  const storeKey='qingyun.third-bell.v1',minute=60000;
  function initial(){
    return {claimed:[],cultivation:0,pages:0,tickets:0,sand:0,marrow:0,iron:0,starstone:0,gearBag:[],gearEquipped:{},gearGrowth:{},dualTreasure:false,realm:1,breath:0,
      recruit:'',ally:'',allyRank:0,bead:false,beadRank:0,swordRank:0,art:'',meditatingSince:0,
      triedPaths:[],borrowedPath:'',mainPath:'',deliveryCleared:false,mirrorEquipped:false,mirrorRank:0,rune:false,gateRoute:'',activities:{},escortLevel:1,
      realmRuns:{day:0,used:0},activeRealmRuns:[]};
  }
  const count=value=>Number.isSafeInteger(value)&&value>=0?value:0;
  const rank=s=>s.claimed.includes('deaconPromoted')?2:s.claimed.includes('innerEntered')?1:0;
  const title=s=>['外门弟子','内门弟子','内门执事'][rank(s)];
  function legacyPatrolShares(record,now){
    const updatedAt=count(record.updatedAt)&&record.updatedAt<=now?record.updatedAt:now;
    return Math.min(12,count(record.banked)+Math.floor((now-updatedAt)/45000));
  }
  function sanitize(s,now){
    s.realmRuns={day:activityDay(now),used:realmQuota-realmRemaining(s,now)};
    s.activeRealmRuns=Array.isArray(s.activeRealmRuns)?
      [...new Set(s.activeRealmRuns.filter(id=>typeof id==='string'&&/^[\da-f-]{36}$/i.test(id)))]:[];
    if(s.activities)delete s.activities.thunderGlen;
    s.escortLevel=escortLevel(s);
    sanitizeWorkshop(s);
    const stats=s.elixirStats;
    s.elixirStats={cultivation:count(stats?.cultivation),hp:count(stats?.hp),
      attack:count(stats?.attack),crimsonUses:Math.min(8,count(stats?.crimsonUses)),guardUses:Math.min(10,count(stats?.guardUses)),
      carpUses:Math.min(8,count(stats?.carpUses)),perchUses:Math.min(6,count(stats?.perchUses))};
    leisureRules.sanitize(s,now);
  }
  function award(state,tasks,progress,clears,now){
    state.triedPaths=Object.keys(paths).filter(key=>clears['4-1']?.[key]===true);
    // A single passed trial fixes the delivery route, including in older saves.
    if(!state.borrowedPath&&(state.mainPath||state.triedPaths.length===1))
      state.borrowedPath=state.mainPath||state.triedPaths[0];
    state.deliveryCleared=Object.hasOwn(clears,'4-2');
    state.activityStages=Object.keys(clears);
    tasks.forEach((task,i)=>{
      const reward=task.trainingReward;
      if(!reward||state.claimed.includes(reward.key))return;
      if(reward.gateClear&&(!Object.hasOwn(gateRoutes,state.gateRoute)||clears['5-2']?.route!==state.gateRoute))return;
      // The earliest ferry saves only recorded the task after victory.
      const receipt=task.encounter?(clears[task.stageId]??(reward.key==='ferry'&&i<progress?task.firstClear:null)):null;
      if(task.encounter?!receipt:i>=progress)return;
      state.claimed.push(reward.key);
      for(const key of ['cultivation','tickets','sand','marrow'])state[key]+=reward[key]??0;
      state.pages+=task.encounter?(receipt.universalPages??reward.pages??0):(reward.pages??0);
      if(reward.key==='outerCourt')state.meditatingSince=now;
    });
  }
  function canStartPathTrial(s){
    return s.claimed.includes('pathReady')&&!s.mainPath&&!s.borrowedPath&&!s.deliveryCleared&&!s.triedPaths.length;
  }
  function unlocks(state){
    const has=key=>state.claimed.includes(key);
    const partners=has('invite');
    const companionSetup=partners&&!!state.recruit;
    return {books:has('ferry'),practice:has('ferry')&&has('firstPractice'),partners,
      companionSetup,companionTraining:companionSetup&&has('firstLamp'),
      gear:has('stoneRoad'),paths:has('pathReady'),gate:has('gateChoice')};
  }
  const meditationRate=s=>Math.round((s.leisure?.seeking?.storyRead?40000:minute)/(1+gearBonus(s).idleQi*.03));
  const meditationLimit=s=>s.leisure?.seeking?.storyRead?90:60;
  const meditationText=s=>'每 '+Math.round(meditationRate(s)/100)/10+' 秒积 1 修为，最多暂存 '+meditationLimit(s)+' 点。';
  const meditation=(s,now)=>s.meditatingSince?Math.max(0,Math.min(meditationLimit(s),Math.floor((now-s.meditatingSince)/meditationRate(s)))):0;
  function preserveMeditation(s,now,oldRate){
    const rate=meditationRate(s);
    if(rate===oldRate||!s.meditatingSince)return;
    const shares=Math.min(meditationLimit(s),Math.max(0,now-s.meditatingSince)/oldRate);
    s.meditatingSince=now-Math.ceil(shares*rate);
  }
  function requireState(value,message){if(!value)throw Error(message);}
  function pay(s,key,n){requireState(s[key]>=n,'材料不足');s[key]-=n;}
  const gearSlots={
    weapon:{label:'兵器',name:'本命飞剑',art:'equipment-art/sword.webp',forge:true},
    armor:{label:'玄甲',name:'云纹玄甲',art:'ui-art/gear-armor.png',forge:true},
    rune:{label:'铭纹',name:'破势铭纹',art:'equipment-art/rune.webp'},
    treasure:{label:'法宝',name:'定风珠',art:'equipment-art/bead.webp'},
    pendant:{label:'玉佩',name:'聚灵玉佩',art:'ui-art/gear-pendant.png',forge:true},
    boots:{label:'战靴',name:'踏云战靴',art:'ui-art/gear-boots.png',forge:true},
    ring:{label:'指环',name:'雷纹指环',art:'equipment-art/rune.webp',realmDrop:true},
    helm:{label:'头冠',name:'镇雷玄冠',art:'ui-art/gear-armor.png',realmDrop:true}
  };
  const gearQuality=['','凡品','灵品','宝品','仙品','神品'];
  const spiritAffixes={
    sword:{name:'剑意',stat:'attack',label:'攻击',min:2,max:5},
    guard:{name:'玄罡',stat:'hp',label:'气血',min:12,max:30},
    break:{name:'破妄',stat:'shield',label:'破盾',min:4,max:10},
    diamond:{name:'金刚',stat:'directReduction',label:'减伤',min:1,max:3}
  };
  const forgeCost=high=>high?{iron:3,sand:1}:{iron:2,cultivation:10};
  const refineCost=high=>high?{starstone:1,marrow:1}:{sand:1,iron:2};
  const enhanceCost=level=>level>=12?null:{iron:1+Math.floor(level/3),...(level>=3?{sand:1+Math.floor((level-3)/4)}:{}),...(level>=8?{marrow:1}: {})};
  const canPay=(s,cost)=>!!cost&&Object.entries(cost).every(([key,n])=>s[key]>=n);
  const costText=cost=>Object.entries(cost).map(([key,n])=>activityMaterials[key]+' ×'+n).join(' · ');
  function spend(s,cost){
    requireState(canPay(s,cost),'所需材料不足');
    for(const [key,n] of Object.entries(cost))s[key]-=n;
  }
  function sanitizeWorkshop(s){
    // Keep each gift pending until its milestone, even if the player already earned ore.
    for(const [key,milestone,amount] of [['iron','outerCourt',4],['starstone','stoneRoad',1]]){
      s[key]=count(s[key]);
      const gift=milestone+'WorkshopGift';
      if(s.claimed.includes(milestone)&&!s.claimed.includes(gift)){
        s[key]+=amount;s.claimed.push(gift);
      }
    }
    s.gearBag??=[];s.gearEquipped??={};s.gearGrowth??={};
    s.dualTreasure=s.dualTreasure===true;
  }
  function gearBonus(s){
    const total={attack:0,hp:0,shield:0,directReduction:0,recovery:0,swordQi:0,idleQi:0};
    for(const slot of Object.keys(gearSlots)){
      const growth=s.gearGrowth?.[slot],level=count(growth?.level),quality=s.gearEquipped?.[slot]?.quality??0;
      const power=level+quality*2;
      switch(slot){
        case 'weapon':total.attack+=power;total.swordQi+=Math.floor(power/3);break;
        case 'armor':total.hp+=power*5;total.directReduction+=Math.floor(power/3);break;
        case 'rune':total.shield+=power*2;break;
        case 'treasure':total.shield+=power;break;
        case 'pendant':total.attack+=power;total.idleQi+=Math.floor(power/3);break;
        case 'boots':total.hp+=power*4;total.recovery+=power;break;
        case 'ring':total.attack+=power;break;
        case 'helm':total.hp+=power*3;break;
      }
      for(const affix of growth?.affixes??[])total[spiritAffixes[affix.kind].stat]+=affix.value;
    }
    return total;
  }
  function bagItem(s,slot,quality){
    const id=s.gearSerial=count(s.gearSerial)+1;
    const item={id,slot,quality};
    s.gearBag.push(item);return item;
  }
  function spareGear(s,quality){
    return (s.gearBag??[]).filter(item=>item.quality===quality);
  }
  function rollAffix(high,available){
    const kind=available[Math.floor(Math.random()*available.length)],affix=spiritAffixes[kind];
    const precision=high ? .48+Math.random()*.52:Math.random();
    const value=affix.min+Math.floor(precision*(affix.max-affix.min+1));
    const quality=2+Math.min(3,Math.floor(precision*4));
    return {kind,value,quality,locked:false};
  }
  function workshop(s,action,pick,now){
    requireState(unlocks(s).gear,'石阶交差后开放百炼工坊');
    const {slot,high,id,quality,index,amount,ingredients}=pick??{};
    if(action==='fuseTreasure'){
      requireState(!s.dualTreasure&&s.claimed.includes('mirrorReceived'),'需同时持有定风珠和照隙镜');
      spend(s,{starstone:2});s.dualTreasure=true;
      return '双宝融炼 · 混元镇海镜出世！';
    }
    if(action==='synthesizeGear'){
      requireState(Number.isInteger(quality)&&quality>=1&&quality<5&&(amount===2||amount===3),'请选择可合成的品阶和数量');
      const stock=spareGear(s,quality);
      requireState(stock.length>=amount,'同品阶备用装备不足');
      const ids=stock.slice(0,amount).map(item=>item.id);
      requireState(!ingredients||ids.every((id,index)=>id===ingredients[index]),'备用装备已变动，请重新选择');
      const consumed=new Set(ids);
      s.gearBag=s.gearBag.filter(item=>!consumed.has(item.id));
      const item=bagItem(s,stock[0].slot,quality+1);
      return gearQuality[item.quality]+'出世 · '+gearSlots[item.slot].name;
    }
    requireState(Object.hasOwn(gearSlots,slot),'请选择装备槽位');
    if(action==='forgeGear'){
      requireState(gearSlots[slot].forge,'此槽位使用宗门传承装备');
      spend(s,forgeCost(high));
      const roll=Math.random()*100;
      const grade=(high?[25,62,85,97]:[60,86,96,99]).filter(cut=>roll>=cut).length+1;
      bagItem(s,slot,grade);
      return gearQuality[grade]+'出世 · '+gearSlots[slot].name;
    }
    const oldRate=slot==='pendant'?meditationRate(s):null;
    if(action==='equipGear'){
      const item=s.gearBag.find(candidate=>candidate.id===id&&candidate.slot===slot);
      const worn=s.gearEquipped[slot];
      requireState(item&&item.quality>(worn?.quality??0),'只有更强的备用装备可替换');
      s.gearBag=s.gearBag.filter(candidate=>candidate!==item);
      if(worn)s.gearBag.push(worn);
      s.gearEquipped[slot]=item;
      if(oldRate)preserveMeditation(s,now,oldRate);
      return '已装备 · '+gearQuality[item.quality]+gearSlots[slot].name;
    }
    const growth=s.gearGrowth[slot]??{level:0,affixes:[]};
    if(action==='enhanceGear'){
      const cost=enhanceCost(growth.level);
      requireState(cost,'此槽位已强化至 +12');
      spend(s,cost);growth.level++;
      s.gearGrowth[slot]=growth;
      if(oldRate)preserveMeditation(s,now,oldRate);
      return gearSlots[slot].name+' · 强化 +'+growth.level;
    }
    if(action==='lockAffix'){
      const affix=growth.affixes[index];
      requireState(affix&&(affix.locked||growth.affixes.filter(item=>item.locked).length<2),'最多锁定两条器魂');
      affix.locked=!affix.locked;
      return '';
    }
    if(action==='refineGear'){
      spend(s,refineCost(high));
      const preserved=growth.affixes.filter(affix=>affix.locked);
      const available=Object.keys(spiritAffixes).filter(kind=>!preserved.some(affix=>affix.kind===kind));
      const max=Math.min(3,growth.affixes.length+1);
      const affixes=growth.affixes.map(affix=>affix.locked?affix:null);
      while(affixes.length<max)affixes.push(null);
      growth.affixes=affixes.map(affix=>{
        if(affix)return affix;
        const rolled=rollAffix(high,available);
        available.splice(available.indexOf(rolled.kind),1);
        return rolled;
      });
      s.gearGrowth[slot]=growth;
      return gearSlots[slot].name+' · 器魂淬炼完成';
    }
  }
  const workshopActions=new Set(['fuseTreasure','synthesizeGear','forgeGear','equipGear','enhanceGear','lockAffix','refineGear']);
  function change(s,action,pick,now){
    if(workshopActions.has(action))return workshop(s,action,pick,now);
    const has=k=>s.claimed.includes(k);
    switch(action){
      case 'resetRealmRuns':
        s.realmRuns={day:activityDay(now),used:0};
        s.activeRealmRuns=[];
        return '已重置今日秘境探索次数（3/3）';
      case 'breath':
        requireState(unlocks(s).practice&&!s.breath,'行气诀第一重已参悟或尚未开放');
        s.breath=1;break;
      case 'meditate':{
        const n=meditation(s,now);requireState(n>0,'静修每满一分钟积累一点修为');
        s.cultivation+=n;s.meditatingSince=now-(now-s.meditatingSince)%meditationRate(s);break;
      }
      case 'breakthrough':{
        const next=breakthrough(s);
        requireState(next?.open,next?'先完成'+next.requirement:'已达到当前境界上限');
        pay(s,'cultivation',next.cost);s.realm++;break;
      }
      case 'recruit':
        requireState(unlocks(s).partners&&!s.recruit,'领取招募帖后可首次招募同门');pay(s,'tickets',1);
        s.recruit=crypto.getRandomValues(new Uint8Array(1))[0]%2?'blade':'ward';
        s.ally=s.recruit;break;
      case 'ally':
        requireState(unlocks(s).companionSetup&&(pick===''||(pick==='adept'&&has('ferry')&&s.gateRoute!=='hidden')||pick===s.recruit),'请先完成首次招募，再设置同行伙伴');
        s.ally=pick;break;
      case 'teach':
        requireState(unlocks(s).companionTraining&&lessonCost(s),'伙伴当前无法继续指点');
        pay(s,'pages',lessonCost(s));s.allyRank++;break;
      case 'bead':
        requireState(has('stoneRoad'),'船工尚未交付定风珠');
        s.bead=pick===true;if(s.bead)s.mirrorEquipped=false;break;
      case 'mirror':
        requireState(has('mirrorReceived'),'尚未领取照隙镜');
        s.mirrorEquipped=pick===true;if(s.mirrorEquipped)s.bead=false;break;
      case 'chooseGate':
        requireState(unlocks(s).gate&&!s.gateRoute&&Object.hasOwn(gateRoutes,pick),'阵契只能交付一次');
        s.gateRoute=pick;if(pick==='hidden'&&s.ally==='adept')s.ally='';break;
      case 'polish':
        requireState(has('stoneRoad')&&!s.beadRank,'定风珠当前无法温养');pay(s,'sand',1);s.beadRank=1;break;
      case 'polishMirror':
        requireState(has('mirrorReceived')&&!s.mirrorRank,'照隙镜当前无法温养');pay(s,'sand',1);s.mirrorRank=1;break;
      case 'temper':
        requireState(has('delivery')&&swordCost(s),'飞剑当前无法温养');pay(s,'marrow',swordCost(s));s.swordRank++;break;
      case 'etchRune':
        requireState(s.realm===4&&s.swordRank>0&&!s.rune,'筑基且温养本命飞剑后可刻铭纹');
        pay(s,'marrow',runeCost);s.rune=true;break;
      case 'borrowPath':
        requireState(has('pathReady')&&!s.mainPath&&!s.borrowedPath&&!s.deliveryCleared&&s.triedPaths?.includes(pick),'只能从尚未选定的已通过法门中选择出山法门');
        s.borrowedPath=pick;break;
      case 'choosePath':
        requireState(has('pathMentor')&&s.deliveryCleared&&!s.mainPath&&s.triedPaths?.includes(pick)&&(!s.borrowedPath||s.borrowedPath===pick),'交药后，请拜入所用法门的师门');
        s.mainPath=pick;s.pages++;break;
      default:throw Error('未知的修行动作');
    }
  }
  function snapshot(s){
    const gateArt=learnedGateArt(s);
    const realm=realmInfo(s);
    const fish=s.leisure?leisureRules.fishBonus(s.leisure.fishing):{hp:0,attack:0};
    const gear=gearBonus(s),bead=s.dualTreasure||s.bead;
    const mirror=(s.dualTreasure||s.mirrorEquipped)&&s.claimed.includes('mirrorReceived');
    const temper=Math.min(15,count(s.temperCount));
    return {escortLevel:escortLevel(s),attack:10+realm.attack+2*s.swordRank+count(s.elixirStats?.attack)+fish.attack+gear.attack+temper,
      hp:100+realm.hp+count(s.elixirStats?.hp)+fish.hp+gear.hp+4*temper,
      directReduction:gear.directReduction,impactRecovery:gear.recovery*.025,swordQi:gear.swordQi,cultivation:s.cultivation,breath:s.breath,previousArt:s.art,
      learnedArts:[...(s.claimed.includes('stoneRoad')?['guard']:[]),...(s.claimed.includes('rearRoad')?['seal']:[]),
        ...(Object.hasOwn(paths,s.mainPath)?[s.mainPath]:[]),...(gateArt?[gateArt.id]:[])],
      mainPath:s.mainPath,
      bead:bead?1+s.beadRank:0,mirror:mirror?mirrorStrength(s)+gear.shield:0,
      rune:(s.rune?runeCut:0)+(mirror?0:gear.shield),
      ally:unlocks(s).companionSetup?s.ally:'',allyRank:s.ally===s.recruit?s.allyRank:0};
  }
  function addHerbBeastEncounter(parties){
    const {world,player,waves}=parties.idleCart;
    const beast=waves.find(wave=>wave.enemyModel==='金莲玉兔');
    parties.herbBoss={heading:'秘谷灵株',title:'拔剑夺株 · 护药灵兽',world,player,scene:'escortRoad',
      waves:[{...beast,enemyName:'护药灵兽 · 金莲玉兔',health:52}]};
  }
  return {storeKey,initial,award,change,snapshot,unlocks,canStartPathTrial,companions,arts,paths,gateRoutes,learnedGateArt,erosion,runeCut,runeCost,mirrorStrength,meditation,realmInfo,breakthrough,swordCost,lessonCost,
    count,rank,title,sanitize,legacyPatrolShares,meditationText,meditationRate,
    gearSlots,gearQuality,spiritAffixes,gearBonus,bagItem,forgeCost,enhanceCost,refineCost,canPay,costText,spareGear,
    addHerbBeastEncounter,
    idleReceiptText:r=>rewardText({cultivation:r.cultivation,iron:r.iron,...(r.starstone?{starstone:r.starstone}:{}),...(r.seed_mist?{seed_mist:r.seed_mist}:{}),...(r.seed_dew?{seed_dew:r.seed_dew}:{})})+
      ' · 武学书 +'+r.books+' · 经验珠 +'+r.orbs,
    activities,escortReward,activityStatus,finishActivity,claimActivity,rewardItems,rewardText,grantReward,
    rewardName,realmRewardKey,realmReward,realmRemaining,enterSecretRealm,settleRealmRun};
})();
