const firstChapter=(()=>{
  const $=id=>document.getElementById(id);
  const art=assets.story,storeKey=trainingRules.storeKey;
  window.qingyunBattleUi = art.battle?.ui || assets.battle?.ui || {};
  const preview=new URLSearchParams(location.search).get('preview');
  const ferryPreview=preview==='ferry'||preview==='passage';
  const isolated=ferryPreview||preview==='skills'||preview==='battle';
  const medicine=[
    {speaker:'外院师兄',actor:'senior',expression:'kind',text:'来得正好。替我按住这头绳，别让药包散了。'},
    {speaker:'我 · 心声',actor:'hero',expression:'thoughtful',text:'他还是爱多绕半圈。上一世头一回下山，我一路攥着的，就是这个结。'},
    {speaker:'我',actor:'hero',expression:'warm',text:'我记得路。沿河走，到云关交给船上的人。'},
    {speaker:'外院师兄',actor:'senior',expression:'earnest',text:'药别沾水。到渡口，记得听回钟。'},
    {speaker:'我',actor:'hero',expression:'warm',text:'好。等最后一船靠了岸，我再回来。',action:'收好药包'}
  ];
  const ferryLines=[
    {speaker:'旧渡',text:'有人蹲在石阶边，往火盆里添了根湿柴。火苗矮下去，青烟贴着水面飘。雾里传来一声桨响。',action:'看向火盆'},
    {speaker:'我 · 心声',actor:'hero',expression:'intent',text:'他把火盆推到水边了……是怕船上的人看不见岸。'},
    {speaker:'船上阵修',actor:'adept',expression:'searching',text:'岸上可还有人？我只瞧得见烟，栈桥在哪一边？'},
    {speaker:'我',actor:'hero',expression:'calling',text:'有，我看见火了！船头往左一点，我来给你引路。'},
    {speaker:'船上阵修',actor:'adept',expression:'relieved',text:'瞧见了，左边那点火。多谢！船身我来护，你在前头带路。',action:'护送药舟'}
  ];
  const chapterNames=['第三声渡钟','云路上的灯','山外有人','问一招','再下云关','我想接着学','内门第一夜','旧仓追账'];
  const chapterEpigraphs=[
    '题旨：前世渡口失了第三声回钟；今生重执药绳，替雾中孤舟留一盏人间岸火。',
    '题旨：修仙不在高阁清谈，而在风急雾浓处，替后来行船人护住水路一盏明灯。',
    '题旨：步出古道始见山外风雪，仙途从非孤身独行，一珠一剑皆系同门冷暖。',
    '题旨：剑取归锋，体镇山岳；演武坪前问的不是输赢，而是此生立身护道之本。',
    '题旨：公渡护阵舟，隐渡夺阵眼；水陆分途处，一念取舍皆见修士担当。',
    '题旨：外院岁满而药香未冷；不求一步登仙，只愿携旧渡灯影再向高处求道。',
    '题旨：初入师堂，风起于微末账册之间；守宗先守本心，方不负青云二字。',
    '题旨：彻查旧仓沉疴，肃清宗门暗流；昔日听钟少年，终成护持一方的内门执事。'
  ];
  const stageSynopses={
    '到外院，找师兄领药':'重回青云宗外院，你从师兄手里接过湿不得的药包，也认出了前世熟悉的绳结。',
    '沿水路去云关送药':'你带药沿河去云关，临行还记着师兄的嘱咐，要听渡口的回钟。',
    '循着细烟去旧渡':'水雾遮住了栈桥，你循着一缕细烟去旧渡，想赶在药舟摸黑靠岸前接应。',
    '在旧渡接应药舟':'岸边有人把火盆推近水面。你借这点火光替船上的阵修认出栈桥。',
    '药舟已入避风水面，查看护舟所得':'药舟穿过急流，暂入避风水面。你趁船身平稳，回看方才护舟所得。',
    '1-3':'雾遮栈桥，你以岸上的湿柴火为记，替药舟引路。船上阵修稳住船身，与你一道闯过雾中的险水。',
    '1-4':'横来的云流岔了气息，阵修教你在舟头放平剑、缓缓吐息。岸上那人仍用裹着布的手照看火盆。',
    '1-5':'药舟贴住湿石阶，你把钟绳递给受伤的守渡弟子。第三声钟终于传到岸上，他也第一次告诉你，他叫许舟。',
    '2-1':'许舟在航图上补出涨水会淹没的两级石阶。你领了拜访帖，去剑坪约一位同门，准备为两座灯桩换油。',
    '2-2':'你带同门按许舟的图找到油舟，为两座灯桩换油。灯工护住灯芯，你和同门在水面拦截雾鸢。',
    '2-2a':'第一盏灯才点亮，雾鸢已逼近油舟。同行弟子守船尾，你迎上去替灯工争取稳住灯芯的工夫。',
    '2-2b':'转弯后的第二座灯桩风势更急，雾鸢接连扑下。你和同门守在灯前，让后船仍有光可循。',
    '2-3':'定风珠系上桅杆，药船稳下来，你把引渡灯挂到船头。许舟在图边写下下回送油的日子。',
    '3-1':'送灯油的车迟迟未至，你带备用定风珠沿古道迎车。石傀举臂拦路，修阵人趁你迎战时把车队拢紧。',
    '3-2':'前车已经过了山口，最后一辆还须穿过雾鸢巢。符修教你以镇行符封住头一轮俯冲，好护尾车跟上。',
    '3-3':'采髓人把一包云髓当作脚钱相赠。你回宗时油车已进棚，许舟把走过的古道添进了航图。',
    '4-1':'许舟把一碗水挂在木鸢上，让你走过练功石傀的盾前。你在剑坪试过剑修与体修的护送之法，再择一门出山。',
    '4-2':'这一回木鸢上载的是真药。你用在剑坪试成的一招越过守渡阵，到许舟补画的石阶处把温药交给药童。',
    '4-3':'送药回来，许舟邀你到师堂说一说还想练哪一手。你选定主修，约好次日再请师长看一遍。',
    '5-1':'你再到云关领照隙镜，听栖霞观和伏阴宗各说一条渡路。阵契只能交一方，交出前需要选定此行走法。',
    '5-2':'循阵契赴选定渡口，走公渡须护住两拨攻势下的护阵舟，走隐渡须赶在守阵人合阵前夺下阵眼。事毕回渡口交差。',
    '6-1':'你赴渡口旧约，随公渡阵修学代受符，或随隐渡引路人学蚀甲印。离开前，你记下了下一班接灯的事。',
    '6-2':'你回宗销差，在差簿添上接灯时辰，许舟认领首班。师长见巡灯有了接手的人，为你写下内门举荐。',
    '7-1':'师堂核过举荐，准你在内门名册署名。许舟的来信恰在此时抵达，提醒你下山前先安顿缺灯的渡船。',
    '7-2':'领油凭据写着足额，渡口却凑不出一盏灯的油。你循印记查到古道旧仓，开门只见空架，便抄下最近一笔验收。',
    '8-1':'北麓雨后留下新车辙，可能是旧仓灯油运走时留下的。你清开坡口惊扰车队的野兽，让许舟赶上车夫问路。',
    '8-2':'许舟从暗渠墙根找到装着两份账的木匣。你护着账匣穿过盘旋的雾鸢与下游的守阵木侠，到对岸再拆封。',
    '8-3':'两份账的末页指向云渊最后一船灯油。你赶去截船取证，送账入师堂，随后以内门执事身份核签这条水路。'
  };
  const tasks=window.qingyunChapterTasks;
  const battleStages=tasks.filter(task=>task.stageId&&(task.encounter||task.routeEncounters));
  const ferryTask=battleStages.find(task=>task.stageId==='1-3');
  let firstClears={},sceneLine=0;
  let progress=ferryPreview?3:0,line=0,ferryLine=preview==='passage'?ferryLines.length-1:0;
  try{
    const saved=!isolated&&JSON.parse(localStorage.getItem(storeKey));
    if(saved&&Number.isInteger(saved.progress)&&saved.progress>=0&&saved.progress<tasks.length){
      progress=saved.progress;
      if(saved.firstClears&&typeof saved.firstClears==='object'&&!Array.isArray(saved.firstClears))firstClears=saved.firstClears;
      const task=tasks[progress],lines=task.lines??task.routeLines?.[firstClears['5-2']?.route];
      if(Number.isInteger(saved.sceneLine)&&lines?.[saved.sceneLine])sceneLine=saved.sceneLine;
      // Early chapter saves only recorded the task reached after the ferry.
      if(progress>tasks.indexOf(ferryTask)&&!Object.hasOwn(firstClears,ferryTask.stageId)){
        firstClears[ferryTask.stageId]=ferryTask.firstClear;
        try{localStorage.setItem(storeKey,JSON.stringify({...saved,firstClears}));}catch(_){}
      }
      if(Number.isInteger(saved.line)&&saved.line>=0&&saved.line<medicine.length)line=saved.line;
      if(Number.isInteger(saved.ferryLine)&&saved.ferryLine>=0&&saved.ferryLine<ferryLines.length)ferryLine=saved.ferryLine;
    }
  }catch(_){}
  function save(){if(!isolated)try{localStorage.setItem(storeKey,JSON.stringify({progress,line,ferryLine,sceneLine,firstClears}));}catch(_){}}
  const dialogue=createDialogue($('dialogue'),$('dialogue-template'),art.portraits,art.portraitsExtra);
  trainingRules.addHerbBeastEncounter(battleParties);
  trainingRules.ensureTowerEncounters(battleParties);
  trainingRules.ensureDutyEncounters(battleParties);
  const battle=makeBattleEntry(assets.battle,(snapshot,trial)=>training.recordTrial({
    label:snapshot.baseline?'初始对照':'当前修行',attack:snapshot.attack,...trial
  }),destination=>returnFromBattle(null,destination));
  const previewTraining=trainingRules.initial();
  async function trainingAccess(action,pick){
    if(!isolated)return skillInventory.cultivate(action,pick);
    const now=Date.now();
    trainingRules.award(previewTraining,tasks,progress,firstClears,now);
    trainingRules.sanitize(previewTraining,now);
    const leisure=action==='leisure'?leisureRules.apply(previewTraining,pick,progress,firstClears,tasks,now):undefined;
    const leisureReceipt=leisure?.text??leisure;
    let workshopReceipt,activityReceipt;
    if(action==='finishActivity')activityReceipt=trainingRules.finishActivity(previewTraining,pick,now);
    else if(action==='claimActivity')activityReceipt=trainingRules.claimActivity(previewTraining,pick,now);
    else if(action&&action!=='leisure')workshopReceipt=trainingRules.change(previewTraining,action,pick,now);
    return {...previewTraining,workshopReceipt,activityReceipt,leisureReceipt,excavation:pick?.action==='digVein'?leisure:undefined,
      martial:{orbs:trainingRules.unlocks(previewTraining).practice&&!previewTraining.breath?1:0}};
  }
  const mapMenu=$('map-menu');
  const openLeisure=state=>leisureRules.unlocks(state,progress,firstClears,tasks);
  const casket=$('idle-casket'),toast=$('map-toast');
  const locks={闯关:'先去青云宗外院找师兄领药',修行:'完成 1-4「舟头定息」后开启修行',
    功法:'通关 1-3「雾里有灯」后开启功法',同行:'先去青云宗外院找师兄领药',历练:'先去青云宗外院找师兄领药'};
  let mapState,toastTimer;
  function notify(text){
    clearTimeout(toastTimer);toast.textContent=text;toast.hidden=false;
    toastTimer=setTimeout(()=>{toast.hidden=true;},2600);
  }
  function updateCasket(){
    const idle=skillInventory.previewIdle(mapState);
    casket.hidden=!idle;
    if(!idle)return;
    const {idleLimit,idleSeconds}=skillInventory.config,{ticks,events}=idle;
    const badge=casket.querySelector('.casket-badge');
    const encounter=events.length>0,full=ticks>=idleLimit;
    const seal=encounter?'奇遇':full?'满':ticks?'+'+ticks:'';
    if(badge.textContent!==seal){badge.textContent=seal;badge.hidden=!seal;}
    const plate=casket.querySelector('.casket-plate');
    const name=encounter?'奇遇待启':full?'灵满待启':ticks?'洞天 '+ticks+'/'+idleLimit:'神游巡山';
    if(plate.textContent!==name)plate.textContent=name;
    casket.style.setProperty('--casket-fill',100*Math.min(1,ticks?ticks/idleLimit:1-(idle.nextAt-Date.now())/(idleSeconds*1000)));
  }
  setInterval(()=>{if(!$('region').hidden)updateCasket();},100);
  function updateMap(s){
    document.querySelector('.identity b').textContent=trainingRules.realmInfo(s).name;
    const identity=trainingRules.rank(s)?trainingRules.title(s):
      s.claimed.includes('innerRecommendationChecked')?'外门弟子 · 举荐已交验':
      s.claimed.includes('innerRecommendation')?'外门弟子 · 已获内门举荐':'外门弟子';
    document.querySelector('.identity span').textContent=identity;
    const unlocked=trainingRules.unlocks(s);
    mapState=s;updateCasket();
    const available={闯关:progress>=1,修行:unlocked.practice||unlocked.gear||unlocked.paths,
      功法:unlocked.books,同行:progress>=1,历练:progress>=1};
    for(const button of mapMenu.querySelectorAll('[data-note]')){
      const locked=!available[button.dataset.note];
      button.classList.toggle('is-locked',locked);
      button.setAttribute('aria-disabled',String(locked));
    }
    mapMenu.querySelector('[data-note="同行"] span').textContent=s.claimed.includes('innerEntered')?'宗门':'同行';
    const meritReady=trainingRules.meritReady(s);
    mapMenu.querySelector('[data-note="历练"]').classList.toggle('has-reward',meritReady||Boolean(trainingRules.nextTowerMilestone(s).ready)||activityCards(s).some(entry=>
      (entry.group==='duties'||entry.group==='tower')&&entry.state==='pending'));
    const task=tasks[progress],route=trainingRules.gateRoutes[s.gateRoute];
    if(route&&task.routeEncounters)$('task').textContent='5-2 · '+route.battle;
    else if(route&&task.gateStep==='review'){
      $('task').textContent=task.text+' · '+route.passage;
      $('route-seal').textContent=route.name;
    }
  }
  const roam=makeRoamPanel(trainingAccess,updateMap,async()=>isolated?null:skillInventory.loadout(await skillInventory.read()));
  const partners=makePartnersPanel(trainingAccess,updateMap,roam.open);
  const training=makeTrainingPanel(trainingAccess,baseline=>openBattle('yard',null,baseline),updateMap,startPathTrial,key=>{
    const step=tasks[progress].pathStep;
    if((key==='borrowPath'&&step==='trial')||(key==='choosePath'&&step==='confirm')||
      (key==='chooseGate'&&tasks[progress].gateStep==='choose'))advanceTask();
    map();
  },partners.openPrompt);
  function startPathTrial(path){
    openBattle('pathTrial',()=>battle.show('pathTrial',null,{onResult(won){
      if(!won)return;
      (firstClears['4-1']??={})[path]=true;
      if(tasks[progress].pathStep==='trial')advanceTask();else save();
      return trainingRules.paths[path].name+'试修通过 · 携'+trainingRules.paths[path].art+'出山';
    }}),false,false,path);
  }
  async function prepareBattle(encounter,key,baseline,request,trialPath){
    const state=encounter==='skills'?null:await trainingAccess();
    if(request&&request!==pendingBattle)throw Error('已取消进场');
    const snapshot=state?trainingRules.snapshot(state):null;
    if(snapshot){
      const gates=trainingRules.unlocks(state);
      snapshot.canTrain=gates.practice||gates.gear||gates.paths;
    }
    if(encounter==='yard'){
      if(!trainingRules.unlocks(state).practice)throw Error('完成「舟头定息」后可到剑坪试招');
      snapshot.baseline=baseline||(!state.breath&&!state.swordRank);
      if(baseline){snapshot.breath=0;snapshot.attack-=2*state.swordRank;}
    }
    if(encounter==='pathTrial'||encounter==='medicineRun'){
      if(encounter==='pathTrial'&&!trainingRules.canStartPathTrial(state))throw Error('当前无法开始法门试修');
      const path=trialPath??state.borrowedPath;
      if(!Object.hasOwn(trainingRules.paths,path))throw Error('请先在剑坪通过试修并选择法门');
      snapshot.lessonPath=path;
    }
    return battle.prepare(encounter,key,snapshot);
  }
  function showChapterBattle(task,encounter=task.encounter,receipt=task.firstClear??{}){
    battle.show(encounter,null,{onResult(won){
      if(!won)return;
      const first=!Object.hasOwn(firstClears,task.stageId);
      if(first)firstClears[task.stageId]=receipt;
      if(tasks[progress]===task)advanceTask();else save();
      if(first&&!isolated)skillInventory.cultivate().catch(console.error);
      if(!first||!task.trainingReward)return;
      const {cultivation,tickets,sand,marrow}=task.trainingReward;
      const pages=task.firstClear?.universalPages??task.trainingReward.pages;
      const rewards=[[cultivation,'修为'],[pages,'伙伴心得'],[tickets,'拜访帖'],[sand,'灵砂'],[marrow,'云髓']]
        .filter(([amount])=>amount>0).map(([amount,name])=>name+' +'+amount);
      if(task.trainingReward.key==='deaconPromoted')rewards.push('晋升内门执事');
      if(rewards.length)return '首通所得 · '+rewards.join('　');
    }});
  }
  function replayEncounter(stage){
    if(!stage||!Object.hasOwn(firstClears,stage.stageId))return null;
    return stage.encounter??stage.routeEncounters?.[firstClears[stage.stageId]?.route]??null;
  }
  function replayStage(stage,panel){
    const encounter=replayEncounter(stage);
    if(encounter)openBattle(encounter,()=>showFarmBattle(stage,panel),false,false,undefined,{panel});
  }
  function showFarmBattle(stage,panel){
    const next=battleStages[battleStages.indexOf(stage)+1];
    const challengeNext=panel!=='activities'&&replayEncounter(next)?()=>replayStage(next,panel):null;
    const returnLabel=panel==='chapters'?'返回章节':panel==='activities'?'返回活动':undefined;
    battle.show(replayEncounter(stage),null,{farm:{challengeNext},returnLabel});
  }
  function chapterCards(){
    const chapters=new Map();
    const nodes=new Map();
    let chapter=1,currentChapter=1;
    for(const [index,task] of tasks.entries()){
      const id=task.stageId??task.section;
      if(id)chapter=Number(id.split('-')[0]);
      if(index===progress)currentChapter=chapter;
      const current=index===progress&&progress+1<tasks.length;
      if(!id&&!current)continue;
      const key=id??'current';
      const previous=nodes.get(key);
      const battle=replayEncounter(task);
      if(previous?.state==='current'||(previous&&!current&&!task.stageId))continue;
      const reward=task.trainingReward??{};
      const rewards=[[reward.cultivation,'修为'],[reward.pages??task.firstClear?.universalPages,'伙伴心得'],
        [reward.tickets,'拜访帖'],[reward.sand,'灵砂'],[reward.marrow,'云髓']]
        .filter(([amount])=>amount>0).map(([amount,name])=>[name,amount]);
      nodes.set(key,{key,chapter,place:task.place,id:id??'主线',
        title:task.title??(battle?battleParties[battle]?.title:undefined)??task.text.replace(/^\d+-\d+[a-z]?\s*·\s*/, ''),
        synopsis:stageSynopses[id??task.text],
        objective:current&&id?$('task').textContent:'',
        state:current?'current':battle||index<progress?'cleared':'locked',rewards,
        rewardLabel:task.stageId?'首通产出':'任务奖励',
        label:current?'继续主线':'重打本关',
        run:current?()=>visit(task.place):battle?()=>replayStage(task,'chapters'):null});
    }
    for(const node of nodes.values()){
      if(!chapters.has(node.chapter))chapters.set(node.chapter,[]);
      chapters.get(node.chapter).push(node);
    }
    return {chapters,names:chapterNames,epigraphs:chapterEpigraphs,chapter:currentChapter};
  }
  function activityBattle(encounter,onResult){
    openBattle(encounter,()=>battle.show(encounter,null,{onResult,returnLabel:'返回活动'}),false,false,undefined,{panel:'activities'});
  }
  function activityCards(state){
    const practice=trainingRules.unlocks(state).practice;
    const entries=Object.entries(trainingRules.activities);
    const isTower=([id])=>/^tower\d+$/.test(id);
    const towerFloors=entries.filter(isTower).sort(([a],[b])=>Number(a.slice(5))-Number(b.slice(5)));
    const duties=[...entries.filter(entry=>!isTower(entry)),...towerFloors].map(([id,entry])=>{
      const status=trainingRules.activityStatus(state,id),floorNumber=isTower([id])?Number(id.slice(5)):0;
      const remaining=id==='thunderGlen'?trainingRules.realmRemaining(state):null;
      const group=entry.group??(floorNumber?'tower':entry.stage?'duties':'realm');
      return {key:id,group,state:status,title:id==='marrowEscort'?entry.title+' · 第 '+state.escortLevel+' 阶':entry.title,
        floor:floorNumber?entry.title.split(' · ').at(-1):null,floorNumber,chapterId:trainingRules.towerChapterId(floorNumber),
        bossKind:floorNumber?trainingRules.towerBossKind(floorNumber):'',
        detail:status==='locked'&&remaining===null&&group!=='tower'?entry.requirement:entry.detail,
        stamp:remaining!==null?'今日剩余探索：'+remaining+' / 3 次':null,
        requirement:remaining!==null&&status==='locked'?entry.requirement:null,
        reward:trainingRules.rewardItems(id==='marrowEscort'?trainingRules.escortReward(state.escortLevel):
          remaining!==null?trainingRules.realmReward(entry.reward):entry.reward),
        label:status==='locked'?(entry.requirement||'暂未开放').replace(/。$/,''):remaining!==null?(remaining?'进入雷窟（余 '+remaining+'/3 次）':'今日探索已满'):status==='pending'?(group==='tower'?'领取本层奖励':'交差领赏'):
          group==='duties'?'接差并前往':group==='tower'?'挑战本层':'开始挑战',
        action:status==='pending'?id:null,run:status==='available'?()=>startDuty(id,entry,state):null};
    });
    return [
      {key:'mountainHunt',group:'travel',state:'available',title:'山野历练',
        detail:'四场连战，最后迎战野猪王首领。',label:'进入历练',run:()=>activityBattle('mountainHunt')},
      {key:'yard',group:'travel',state:practice?'available':'locked',title:'剑坪试招',
        detail:practice?'与木人对练，查看出招和扣血。':'完成 1-4「舟头定息」后开放。',
        label:'试打木人',run:practice?()=>activityBattle('yard'):null},
      {key:'duel',group:'travel',state:'available',title:'古道切磋',
        detail:'用当前上阵的武学挑战独臂木侠。',label:'前往古道',run:()=>activityBattle('duel')},
      ...duties
    ];
  }
  function startDuty(id,entry,state){
    if(id==='lampSupply'){
      const post=trainingRules.lampPosts.find(post=>post.id===state.lampDuty.post);
      activityBattle(post.encounter,async(won,outcome)=>{
        if(!won)return '本次护灯未完成，可返回差事重试。';
        const ratio=outcome?.escortMaxHp>0?outcome.escortHp/outcome.escortMaxHp:0;
        const saved=await trainingAccess('settleLampSupply',{post:post.id,ratio});
        updateMap(saved);
        return saved.workshopReceipt;
      });
      return;
    }
    if(id==='gatePatrol'){
      const stance=trainingRules.gateStances.find(stance=>stance.id===state.gateTrial.stance);
      activityBattle(stance.encounter,async(won,outcome)=>{
        const saved=await trainingAccess('settleGateTrial',{damage:outcome?.totalDamage??0});
        updateMap(saved);
        return saved.workshopReceipt;
      });
      return;
    }
    if(id==='thunderGlen'){
      openBattle(id,()=>battle.show(id,null,{returnLabel:'返回活动'}),false,false,undefined,{panel:'activities'});
      return;
    }
    const stage=entry.stage&&battleStages.find(candidate=>candidate.stageId===entry.stage);
    const encounter=entry.encounter??replayEncounter(stage);
    if(!encounter){activities.open({resume:true});return;}
    const settle=async won=>{
      if(!won)return '本次未完成差事，可返回活动重试。';
      if(/^tower\d+$/.test(id)){
        let state=await trainingAccess('finishActivity',id);
        if(trainingRules.activityStatus(state,id)==='pending'){
          state=await trainingAccess('claimActivity',id);
          updateMap(state);
        }
        const reward=state.activityReceipt?'首通奖励已入囊 · '+trainingRules.rewardText(state.activityReceipt):'本层首通奖励已登记。';
        const nextId='tower'+(Number(id.slice(5))+1),nextEntry=trainingRules.activities[nextId];
        if(nextEntry&&trainingRules.activityStatus(state,nextId)==='available'){
          return {reward,nextLabel:'挑战下一层',onNext:()=>startDuty(nextId,nextEntry),
            autoNextSeconds:3,autoNextKey:'qingyun.tower.autoNext'};
        }
        return reward;
      }
      const state=await trainingAccess('finishActivity',id);
      return state.activityReceipt?'差事已完成，返回活动交差领赏。':'此差事的奖励已登记。';
    };
    activityBattle(encounter,settle);
  }
  window.addEventListener('storage',event=>{
    if(event.key===storeKey&&event.newValue===null)location.reload();
  });
  function advanceTask(){
    sceneLine=0;
    if(progress+1<tasks.length)progress++;
    save();
  }
  async function clearProgress(){
    await skillInventory.reset();
    localStorage.removeItem(storeKey);
    // Leave isolated previews as well so a reset always opens the normal login.
    const login=new URL(location.href);
    login.search='';login.hash='';location.replace(login.href);
  }
  let enteringBattle=false,returnFogFrame=0;
  let motion,mapReady=false,shown=false,finished=false,revealStart=null,prepared=false;
  const entrance=makeBattleTransition($('battle-transition'));
  const veil=$('veil'),paintVeil=makeMistPainter(veil);
  function fog(age,opening){
    veil.hidden=false;
    paintVeil(age,opening);
  }
  function map(){
    if(enteringBattle)return;
    pendingBattle=returnPanel=null;activities.close();battle.stop();dialogue.hide();$('court').hidden=true;$('region').hidden=false;
    $('task').textContent=tasks[progress].text;
    trainingAccess().then(updateMap,()=>{});
    $('home-seal').hidden=!progress;
    const places={home:['37.5%','67%'],pass:['74%','22%'],ferry:['79%','54%'],road:['21%','34%']};
    const position=places[tasks[progress].place];
    $('route-seal').textContent='任';
    $('route-seal').hidden=!progress||!position;
    if(position)Object.assign($('route-seal').style,{left:position[0],top:position[1]});
    motion.setVisible(true);
  }
  function caption(speaker,text,action='回到舆图',done=map){
    dialogue.show({speaker,text,action},done);
  }
  function courtLine(){
    dialogue.show(medicine[line],()=>{
      if(line<medicine.length-1){line++;save();courtLine();return;}
      progress=1;line=0;save();map();$('task').focus({preventScroll:true});
    });
  }
  function backdrop(place,task){
    const ferry=place==='ferry';
    const title=ferry?(progress===4?'雾里有灯':'两响之后'):'外院的药包';
    const road=place==='road',pass=place==='pass';
    const scene=$('court'),picture=$('court-art'),src=ferry?art.ferry:road||pass?'scene-art/ancient-road.jpg':'scene-art/outer-court.jpg';
    if(picture.getAttribute('src')!==src)picture.src=src;
    const chapter=Number(task?.section?.split('-')[0]??1);
    picture.alt=ferry?'旧渡岸边有人往火盆里添湿柴，雾中药舟正等着引路':pass?'云关':road?'古道':'青云宗的石阶与廊庑';
    scene.setAttribute('aria-label',ferry?'旧渡':pass?'云关':road?'古道':chapter===7?'青云宗师堂':'青云宗外院');
    scene.querySelector('.court-chapter small').textContent='第'+'一二三四五六七八'[chapter-1]+'章　'+chapterNames[chapter-1];
    scene.querySelector('.court-chapter strong').textContent=task?.title??title;
    $('region').hidden=true;scene.hidden=false;motion.setVisible(false);
  }
  function atFerry(offerReplay=false){
    backdrop('ferry');
    if(Object.hasOwn(firstClears,ferryTask.stageId)){
      const claim=tasks[progress].afterStage===ferryTask.stageId&&progress+1<tasks.length;
      const replay=offerReplay&&!claim;
      caption('旧渡 · 首通所得','阵修把药舟稳稳护进了避风水面。这一趟所得的修为和伙伴心得，已记在历练簿上。',
        replay?'重战旧渡':'回到舆图',replay?()=>beginPassage(true):()=>{if(claim)advanceTask();map();});return;
    }
    dialogue.show(ferryLines[ferryLine],()=>{
      if(ferryLine+1===ferryLines.length){beginPassage();return;}
      ferryLine++;save();atFerry();
    });
  }
  function beginPassage(replay=false){
    openBattle(ferryTask.encounter,()=>{
      const stageIndex=tasks.indexOf(ferryTask);
      if(progress===stageIndex-1){progress=stageIndex;save();}
      if(replay)showFarmBattle(ferryTask);else showChapterBattle(ferryTask);
    },false,true);
  }
  function playStoryTask(task,lines=task.lines){
    if(task.place!=='pass'||task.section?.startsWith('8-'))backdrop(task.place,task);
    const line=lines[sceneLine];
    dialogue.show(line,()=>{
      if(sceneLine+1<lines.length){sceneLine++;save();playStoryTask(task,lines);return;}
      if(tasks[progress]!==task){map();return;}
      advanceTask();
      if(task.afterStory){map();journey.open(task.afterStory);return;}
      const next=tasks[progress];
      const fight=next.encounter&&next.place===task.place?()=>openBattle(next.encounter,()=>showChapterBattle(next)):null;
      if(task.trainingStop==='paths'&&next.pathStep){map();visit(next.place);}
      else if(task.trainingStop)showStoryToken(task,next,fight);
      else if(fight)fight();else map();
    });
  }
  const storyTokens={
    breath:{icon:'ui-art/mat-orb.png',title:'行气诀',label:'参悟行气诀并继续',
      effect:'消耗 1 颗一品经验珠，参悟行气诀第一重。',can:s=>trainingRules.unlocks(s).practice&&!s.breath&&s.martial.orbs>0},
    bead:{icon:'equipment-art/bead.webp',title:'定风珠',label:'佩戴定风珠迎战',
      effect:'抵御震地重击，与照隙镜共用法宝位。',can:s=>s.claimed.includes('stoneRoad')&&!s.bead,pick:true},
    sword:{icon:'equipment-art/sword.webp',title:'本命飞剑',label:'云髓温养飞剑',
      effect:'消耗云髓，永久提升 2 点基础攻击。',can:s=>s.claimed.includes('delivery')&&trainingRules.swordCost(s)>0&&s.marrow>=trainingRules.swordCost(s),action:'temper'},
    mirror:{icon:'equipment-art/mirror.webp',title:'照隙镜',label:'佩戴照隙镜',
      effect:'每战首次遇到云盾时先削盾，与定风珠共用法宝位。',can:s=>s.claimed.includes('mirrorReceived')&&!s.mirrorEquipped}
  };
  async function showStoryToken(task,next,fight){
    const items=task.trainingPrompt?.items,key=items?.[0],token=items?.length===1?storyTokens[key]:null;
    const proceed=fight??map;
    const fallback=()=>{map();training.open(task.trainingStop,fight,task.trainingPrompt??{});};
    if(!token){fallback();return;}
    try{
      const state=await trainingAccess();
      if(tasks[progress]!==next||$('dialogue').hidden||enteringBattle)return;
      if(!token.can(state)){proceed();return;}
      dialogue.token({...token,apply:()=>trainingAccess(token.action??key,token.pick??true),proceed});
    }catch(error){
      if(tasks[progress]===next&&!$('dialogue').hidden)fallback();
    }
  }
  async function visitGate(task){
    try{
      const state=await trainingAccess();
      if(tasks[progress]!==task||pendingBattle||enteringBattle)return;
      const route=trainingRules.gateRoutes[state.gateRoute];
      if(task.gateStep==='choose'){
        if(route){advanceTask();map();}
        else training.open('gate',null,task.trainingPrompt);
        return;
      }
      if(!route)throw Error('请先交付阵契');
      if(task.routeEncounters){
        const encounter=task.routeEncounters[state.gateRoute];
        openBattle(encounter,()=>showChapterBattle(task,encounter,{route:state.gateRoute}));
      }else{
        if(firstClears['5-2']?.route!==state.gateRoute)throw Error('请先完成所选渡口的差事');
        if(task.routeLines)playStoryTask(task,task.routeLines[state.gateRoute]);
        else caption('再下云关',route.passage,task.continueText,()=>{
          if(task.continueText&&tasks[progress]===task)advanceTask();
          map();
        });
      }
    }catch(error){caption('云关',error.message);}
  }
  function visit(place,fromMap=false){
    if(!finished||pendingBattle||enteringBattle)return;
    activities.close();
    const task=tasks[progress];
    if((task.gateStep||task.routeEncounters||task.routeLines)&&task.place===place){visitGate(task);return;}
    if(task.recommendationReview&&task.place===place){
      trainingAccess().then(state=>{
        if(tasks[progress]!==task||pendingBattle||enteringBattle)return;
        const art=trainingRules.learnedGateArt(state);
        if(art&&state.claimed.includes('innerRecommendation'))
          caption('师堂 · 内门举荐','已习得'+art.name+'，云关差事已经销账。内门举荐已收好。',task.continueText,()=>{
            if(task.continueText&&tasks[progress]===task)advanceTask();
            map();
          });
      }).catch(error=>caption('师堂',error.message));
      return;
    }
    if(task.pathStep&&task.place===place){
      if(task.pathStep==='confirm'||task.pathStep==='trial'){
        trainingAccess().then(state=>{
          if(tasks[progress]!==task||pendingBattle||enteringBattle)return;
          const completed=task.pathStep==='trial'?state.borrowedPath:state.mainPath;
          if(completed){
            advanceTask();map();
            if(task.pathStep==='trial')visit(tasks[progress].place);
          }else if(!$('training-panel').open)training.open('paths',null,task.trainingPrompt??{});
        }).catch(error=>caption(task.trainingPrompt.title,error.message));
      }else if(task.pathStep==='review'&&tasks[progress+1]){
        training.open('paths',()=>{if(tasks[progress]===task){advanceTask();map();}},task.trainingPrompt);
      }else training.open('paths',null,task.trainingPrompt??{});
      return;
    }
    if(task.lines&&task.place===place){playStoryTask(task);return;}
    if(task.encounter&&task.place===place){openBattle(task.encounter,()=>showChapterBattle(task));return;}
    if(place==='home'){
      backdrop('home');
      if(progress===0)courtLine();
      else dialogue.show({speaker:'外院师兄',actor:'senior',expression:'kind',text:'绳结紧着呢。过河时记得把药包收在怀里。',action:'回到舆图'},map);
    }else if(place==='pass'&&progress===1){
      dialogue.show({speaker:'云关',text:'当——当——。关楼敲过两声收渡钟。下游那座旧渡，本该回一声。',action:'再听一听'},()=>{
        dialogue.show({speaker:'我 · 心声',actor:'hero',expression:'thoughtful',text:'上一世，第三声没响。……钟亭旁边，好像有烟。',action:'循烟寻渡'},()=>{
          progress=2;save();map();
        });
      });
    }else if(place==='road'){
      caption('古道 · 云端历练','独臂木侠正在云上候战。','挑战独臂木侠',()=>openBattle('duel'));
    }else if(place==='ferry'&&progress>=2){
      if(progress===2){progress=3;ferryLine=0;save();}
      atFerry(fromMap);
    }else{
      const notes={pass:['云关','关楼管着这段水路，船来船往都听这里的收渡钟。'],
        ferry:['旧渡','乌篷船系在木桩上，钟亭正对着上游的关楼。'],
        road:['古道','石桥那头的松阴里有间驿亭，远行的同道常在这里歇脚。']};
      caption(...notes[place]);
    }
  }
  document.querySelectorAll('[data-place]').forEach(el=>el.addEventListener('click',()=>visit(el.dataset.place,true)));
  $('task').addEventListener('click',()=>visit(tasks[progress].place));
  $('to-map').addEventListener('click',map);
  function returnFromBattle(event,destination){
    battle.clearAutoNext();
    if(enteringBattle)return;
    const encounter=$('battle-entry').dataset.encounter,previousPanel=returnPanel;
    if(encounter==='thunderGlen'&&battle.retreatRealm())return;
    map();
    if(destination==='compose'){loadout.open('compose');return;}
    if(destination==='partners'){partners.open();return;}
    if(destination==='training'){training.open();return;}
    if(previousPanel==='loadout'){loadout.open();return;}
    if(previousPanel==='activities'){activities.open({resume:true});return;}
    if(previousPanel==='idle'){idlePanel.open();return;}
    if(previousPanel==='chapters'){journey.open();return;}
    if(encounter==='yard'){training.open('practice');return;}
    if(encounter==='pathTrial'){
      const task=tasks[progress];
      if(event?.currentTarget===$('battle-return'))visit(task.place);
      return;
    }
    $('task').focus({preventScroll:true});
    const start=performance.now(),reduced=matchMedia('(prefers-reduced-motion: reduce)').matches;
    if(reduced)return;
    cancelAnimationFrame(returnFogFrame);
    function uncover(now){
      const age=(now-start)/1000;
      if(age>=1.55){veil.hidden=true;return;}
      fog(4,age);returnFogFrame=requestAnimationFrame(uncover);
    }
    uncover(start);
  }
  $('battle-map').addEventListener('click',returnFromBattle);
  $('battle-return').addEventListener('click',returnFromBattle);
  let pendingBattle=null,returnPanel=null;
  async function openBattle(encounter='skills',onReady,baseline=false,ferry=false,trialPath,{panel=null,skill=null}={}){
    if(enteringBattle)return;
    const id=skill??(preview==='skills'?new URLSearchParams(location.search).get('skill'):null);
    const key=id&&window.localBattleSkillIds?.includes(Number(id))&&battle.keyForMove(Number(id));
    if(id && !key){caption('功法试放','当前战场版本尚未收录这门功法。','回到舆图',map);return;}
    const request={};
    const story=$('story'),court=$('court'),region=$('region');
    const title=battleParties[encounter]?.heading??'功法试放';
    enteringBattle=true;pendingBattle=request;story.inert=true;
    $('gm-open').inert=true;
    cancelAnimationFrame(returnFogFrame);veil.hidden=true;
    const painting=$('court-art'),speaker=$('dialogue');
    const ferryIntro=ferry?age=>{
      painting.style.transform='scale('+(1+.13*smooth(0,1.65,age))+')';
      speaker.style.opacity=1-smooth(0,.75,age);
    }:null;
    function restore(){
      pendingBattle=null;enteringBattle=false;story.inert=false;$('gm-open').inert=false;
      if(ferry){painting.style.transform='';speaker.style.opacity='';}
      entrance.close();
    }
    try{
      let ready=false;
      async function prepare(){
        battle.stop();
        await prepareBattle(encounter,key,baseline,request,trialPath);
        ready=true;
      }
      const covered=entrance.cover(ferryIntro);
      const preparation=$('battle-entry').hidden?prepare():covered.then(prepare);
      await Promise.all([preparation,covered.then(()=>{
        if(!ready)entrance.wait('正在载入云端战场…',()=>{restore();map();$('task').focus({preventScroll:true});});
      })]);
      if(pendingBattle!==request)return;
      dialogue.hide();region.hidden=true;court.hidden=true;motion.setVisible(false);
      if(onReady)onReady();else battle.show(encounter,key,{returnLabel:panel==='loadout'?'返回功法':undefined});
      await battle.stage();
      await entrance.reveal();
      if(encounter==='thunderGlen'){
        const state=await trainingAccess('enterSecretRealm');
        battle.bindRealm(state.martial.receipt,async receipt=>{
          updateMap(await trainingAccess('settleRealmRun',receipt));
        });
      }
      battle.start();
      returnPanel=panel;
      restore();
      $('battle-map').focus({preventScroll:true});
    }catch(error){
      if(pendingBattle!==request)return;
      battle.stop();restore();
      if(court.hidden&&region.hidden){
        if(ferry)backdrop('ferry');else map();
      }
      caption(title,error.message||'云端战场载入失败。','重试',()=>openBattle(encounter,onReady,baseline,ferry,trialPath,{panel,skill}));
    }
  }
  const loadout=makeLoadoutPanel(trainingAccess,skill=>
    openBattle('skills',undefined,false,false,undefined,{panel:'loadout',skill}));
  const idlePanel=makeIdleDiorama(trainingAccess,updateMap,(tier,challenge)=>{
    if(challenge){
      openBattle('herbBoss',()=>battle.show('herbBoss',null,{returnLabel:'返回匣中洞天',onResult:async won=>{
        if(!won)return '护药灵兽仍守着秘谷灵株，可回洞天再战。';
        const saved=await trainingAccess('finishHerbBeast',challenge.id);
        updateMap(saved);
        const receipt='夺得灵株 · '+trainingRules.rewardText(saved.martial.receipt);
        setTimeout(()=>{map();idlePanel.open(receipt);},0);
        return receipt;
      }}),false,false,undefined,{panel:'idle'});
      return;
    }
    const encounter=tier.encounter??tier.routeEncounters?.[firstClears[tier.stage]?.route];
    if(encounter)openBattle(encounter,()=>battle.show(encounter,null,{returnLabel:'返回匣中洞天'}),false,false,undefined,{panel:'idle'});
    else idlePanel.open();
  });
  const journey=makeJourneyPanel(trainingAccess,chapterCards,art,idlePanel.open);
  const backpack=makeBackpack(loadout);
  const activities=makeActivityPanel(trainingAccess,activityCards,updateMap,art,openLeisure,idlePanel.open,roam.open);
  $('gm-realm-reset').addEventListener('click',async()=>{
    const state = await trainingAccess('resetRealmRuns');
    updateMap(state);
    if ($('activities-panel').open) activities.open({resume: true});
    const status=$('gm-status');
    status.textContent='今日秘境探索次数已恢复至 3/3 次。';
    status.hidden=false;
  });
  casket.onclick=()=>idlePanel.open();
  for(const sheet of [$('idle-panel'),$('activities-panel')])sheet.addEventListener('toggle',()=>{
    motion?.setVisible(!$('region').hidden&&!$('idle-panel').open&&!$('activities-panel').open);
  });
  const destinations={闯关:()=>journey.open(),修行:()=>training.open(),功法:()=>loadout.open(),
    同行:()=>partners.open(),历练:()=>activities.open()};
  for(const button of mapMenu.querySelectorAll('[data-note]')){
    const key=button.dataset.note;
    button.classList.add('is-locked');button.setAttribute('aria-disabled','true');
    button.onclick=()=>button.getAttribute('aria-disabled')==='true'?notify(locks[key]):destinations[key]();
  }
  function prepare(onReady){
    if(prepared)return;prepared=true;
    if(!motion)motion=makeMapMotion(art);
    $('region-art').src=art.region;$('avatar').src=art.face;$('court-art').src=art.court;
    const img=$('region-art');
    function failed(){prepared=false;flightStart=null;veil.hidden=true;enter.disabled=false;enter.style.pointerEvents='';notice.hidden=false;notice.textContent='舆图载入失败，请重新点击登录。';}
    function ready(){mapReady=true;if(onReady)onReady();}
    if(img.decode)img.decode().then(ready,failed);
    else if(img.complete&&img.naturalWidth)ready();
    else{img.onload=ready;img.onerror=failed;}
  }
  function previewMap(){
    prepare(()=>{
      shown=finished=true;
      canvas.hidden=title.hidden=enter.hidden=again.hidden=notice.hidden=true;
      $('story').hidden=false;map();
      if(ferryPreview)visit('ferry');
      if(preview==='map'){
        const view=new URLSearchParams(location.search);
        if(view.get('panel')==='bag')backpack.open();
        else if(view.get('training')==='practice')training.open('practice');
      }
      if(preview==='skills')openBattle();
      if(preview==='battle')openBattle('duel');
    });
  }
  function transition(age){
    if(age<1.32)return false;
    if(age>=2.55&&mapReady&&!shown){
      shown=true;revealStart=age;
      $('story').hidden=false;$('story').inert=true;map();
      canvas.hidden=title.hidden=enter.hidden=again.hidden=true;
    }
    const elapsed=shown?age-revealStart:null;
    fog(age,elapsed);
    if(elapsed===null||elapsed<1.55)return false;
    finished=true;veil.hidden=true;$('story').inert=false;
    if(progress===0&&line===0){
      dialogue.show({speaker:'我 · 心声',actor:'hero',expression:'thoughtful',text:'青云宗……我又回来了。这个时辰，师兄该在外院包药了。',action:'去青云宗外院'},()=>visit('home'));
    }else $('task').focus({preventScroll:true});
    return true;
  }
  return {prepare,transition,previewMap,clearProgress,get shown(){return shown;},get finished(){return finished;}};
})();
