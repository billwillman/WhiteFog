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
  const activityMaterials={cultivation:'修为',pages:'伙伴心得',sand:'灵砂',marrow:'云髓'};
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
  const rewardItems=reward=>Object.entries(reward).map(([key,amount])=>({key,name:activityMaterials[key],amount}));
  const rewardText=reward=>rewardItems(reward).map(({name,amount})=>name+' +'+amount).join('、');
  const activityDay=now=>Math.floor((now+8*3600000)/86400000);
  function activityStatus(s,id,now=Date.now()){
    if(!Object.hasOwn(activities,id))return 'locked';
    const entry=activities[id],record=s.activities?.[id];
    if(record?.earnedDay!=null)return 'pending';
    if(record?.paidDay!=null&&(!entry.daily||record.paidDay>=activityDay(now)))return 'claimed';
    if((entry.stage&&!s.activityStages?.includes(entry.stage))||(entry.milestone&&!s.claimed.includes(entry.milestone))||(entry.realm&&s.realm<entry.realm)||
      (entry.previous&&s.activities?.[entry.previous]?.paidDay==null))return 'locked';
    return 'available';
  }
  function finishActivity(s,id,now){
    if(activityStatus(s,id,now)!=='available')return false;
    const records=s.activities??={};
    (records[id]??={}).earnedDay=activityDay(now);
    return true;
  }
  function claimActivity(s,id){
    const record=s.activities?.[id];
    requireState(Object.hasOwn(activities,id)&&record?.earnedDay!=null,'没有可交差的活动奖励');
    const reward=activities[id].reward;
    for(const [key,amount] of Object.entries(reward))s[key]+=amount;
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
    return {claimed:[],cultivation:0,pages:0,tickets:0,sand:0,marrow:0,realm:1,breath:0,
      recruit:'',ally:'',allyRank:0,bead:false,beadRank:0,swordRank:0,art:'',meditatingSince:0,
      triedPaths:[],borrowedPath:'',mainPath:'',deliveryCleared:false,mirrorEquipped:false,mirrorRank:0,rune:false,gateRoute:'',activities:{}};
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
      state.pages+=task.encounter?(receipt.universalPages??0):(reward.pages??0);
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
  const meditation=(s,now)=>s.meditatingSince?Math.max(0,Math.min(60,Math.floor((now-s.meditatingSince)/minute))):0;
  function requireState(value,message){if(!value)throw Error(message);}
  function pay(s,key,n){requireState(s[key]>=n,'材料不足');s[key]-=n;}
  function change(s,action,pick,now){
    const has=k=>s.claimed.includes(k);
    switch(action){
      case 'breath':
        requireState(unlocks(s).practice&&!s.breath,'行气诀第一重已参悟或尚未开放');
        s.breath=1;break;
      case 'meditate':{
        const n=meditation(s,now);requireState(n>0,'静修每满一分钟积累一点修为');
        s.cultivation+=n;s.meditatingSince=now-(now-s.meditatingSince)%minute;break;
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
    return {attack:10+realm.attack+2*s.swordRank,hp:100+realm.hp,breath:s.breath,previousArt:s.art,
      learnedArts:[...(s.claimed.includes('stoneRoad')?['guard']:[]),...(s.claimed.includes('rearRoad')?['seal']:[]),
        ...(Object.hasOwn(paths,s.mainPath)?[s.mainPath]:[]),...(gateArt?[gateArt.id]:[])],
      mainPath:s.mainPath,
      bead:s.bead?1+s.beadRank:0,mirror:s.mirrorEquipped&&s.claimed.includes('mirrorReceived')?mirrorStrength(s):0,rune:s.rune?runeCut:0,
      ally:unlocks(s).companionSetup?s.ally:'',allyRank:s.ally===s.recruit?s.allyRank:0};
  }
  return {storeKey,initial,award,change,snapshot,unlocks,canStartPathTrial,companions,arts,paths,gateRoutes,learnedGateArt,erosion,runeCut,runeCost,mirrorStrength,meditation,realmInfo,breakthrough,swordCost,lessonCost,
    activities,activityStatus,finishActivity,claimActivity,rewardItems,rewardText};
})();
