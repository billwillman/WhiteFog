const firstChapter=(()=>{
  const $=id=>document.getElementById(id);
  const art=assets.story,storeKey=trainingRules.storeKey;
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
  const chapterNames=['第三声渡钟','云路上的灯','山外有人','问一招','再下云关','我想接着学','内门第一夜'];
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
      if(progress>tasks.indexOf(ferryTask)&&!Object.hasOwn(firstClears,ferryTask.stageId))
        firstClears[ferryTask.stageId]=ferryTask.firstClear;
      if(Number.isInteger(saved.line)&&saved.line>=0&&saved.line<medicine.length)line=saved.line;
      if(Number.isInteger(saved.ferryLine)&&saved.ferryLine>=0&&saved.ferryLine<ferryLines.length)ferryLine=saved.ferryLine;
    }
  }catch(_){}
  function save(){if(!isolated)try{localStorage.setItem(storeKey,JSON.stringify({progress,line,ferryLine,sceneLine,firstClears}));}catch(_){}}
  const dialogue=createDialogue($('dialogue'),$('dialogue-template'),art.portraits);
  const battle=makeBattleEntry(assets.battle,(snapshot,trial)=>training.recordTrial({
    label:snapshot.baseline?'初始对照':'当前修行',attack:snapshot.attack,...trial
  }));
  const previewTraining=trainingRules.initial();
  async function trainingAccess(action,pick){
    if(!isolated)return skillInventory.cultivate(action,pick);
    const now=Date.now();
    trainingRules.award(previewTraining,tasks,progress,firstClears,now);
    const leisureReceipt=action==='leisure'?leisureRules.apply(previewTraining,pick,progress,firstClears,tasks,now):undefined;
    if(action&&action!=='leisure')trainingRules.change(previewTraining,action,pick,now);
    return {...previewTraining,leisureReceipt,martial:{orbs:trainingRules.unlocks(previewTraining).practice&&!previewTraining.breath?1:0}};
  }
  const mapMenu=$('map-menu');
  const leisurePins=[...document.querySelectorAll('[data-leisure-pin]')];
  const openLeisure=state=>leisureRules.unlocks(state,progress,firstClears,tasks);
  const mapItems={修行:'practice',功法:'books',装备:'gear',背包:'books',伙伴:'partners'};
  function updateMap(s){
    document.querySelector('.identity b').textContent=trainingRules.realmInfo(s).name;
    const identity=s.claimed.includes('innerEntered')?'内门弟子':
      s.claimed.includes('innerRecommendationChecked')?'外门弟子 · 举荐已交验':
      s.claimed.includes('innerRecommendation')?'外门弟子 · 已获内门举荐':'外门弟子';
    document.querySelector('.identity span').textContent=identity;
    const unlocked=trainingRules.unlocks(s);
    for(const button of mapMenu.querySelectorAll('[data-note]')){
      const feature=mapItems[button.dataset.note];
      button.hidden=!!feature&&!unlocked[feature];
    }
    const gates=openLeisure(s);
    for(const pin of leisurePins)pin.hidden=!gates[pin.dataset.leisurePin];
    mapMenu.hidden=!mapMenu.querySelector('button:not([hidden])');
    const task=tasks[progress],route=trainingRules.gateRoutes[s.gateRoute];
    if(route&&task.routeEncounters)$('task').textContent='5-2 · '+route.battle;
    else if(route&&task.gateStep==='review'){
      $('task').textContent=task.text+' · '+route.passage;
      $('route-seal').textContent=route.name;
    }
  }
  const training=makeTrainingPanel(trainingAccess,baseline=>openBattle('yard',null,baseline),updateMap,startPathTrial,key=>{
    const step=tasks[progress].pathStep;
    if((key==='borrowPath'&&step==='trial')||(key==='choosePath'&&step==='confirm')||
      (key==='chooseGate'&&tasks[progress].gateStep==='choose'))advanceTask();
    map();
  });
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
    const prepared=leisureRules.activePreparation(state?.leisure,Date.now());
    if(prepared&&!baseline){
      const pill=leisureRules.recipes[prepared.recipe];
      snapshot.attack+=pill.attack??0;
      snapshot.hp+=pill.hp??0;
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
      const pages=task.firstClear?.universalPages;
      const rewards=[[cultivation,'修为'],[pages,'伙伴心得'],[tickets,'招募帖'],[sand,'灵砂'],[marrow,'云髓']]
        .filter(([amount])=>amount>0).map(([amount,name])=>name+' +'+amount);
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
  function chapterCards(state){
    const tier=state.martial?.idle?.tier;
    const encounter=tier?.encounter??tier?.routeEncounters?.[firstClears[tier.stage]?.route];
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
        [reward.tickets,'招募帖'],[reward.sand,'灵砂'],[reward.marrow,'云髓']]
        .filter(([amount])=>amount>0).map(([amount,name])=>[name,amount]);
      nodes.set(key,{key,chapter,place:task.place,id:id??'主线',
        title:task.title??(battle?battleParties[battle]?.title:undefined)??task.text.replace(/^\d+-\d+[a-z]?\s*·\s*/, ''),
        detail:current?$('task').textContent:'',
        state:current?'current':battle||index<progress?'cleared':'locked',rewards,
        rewardLabel:task.stageId?'首通产出':'任务奖励',
        label:current?'继续主线':'重打本关',
        run:current?()=>visit(task.place):battle?()=>replayStage(task,'chapters'):null});
    }
    for(const node of nodes.values()){
      if(!chapters.has(node.chapter))chapters.set(node.chapter,[]);
      chapters.get(node.chapter).push(node);
    }
    return {chapters,names:chapterNames,chapter:currentChapter,
      idleBattle:encounter?()=>openBattle(encounter,()=>battle.show(encounter,null,{returnLabel:'返回章节'}),false,false,undefined,{panel:'chapters'}):null};
  }
  function activityBattle(encounter,onResult){
    openBattle(encounter,()=>battle.show(encounter,null,{onResult,returnLabel:'返回活动'}),false,false,undefined,{panel:'activities'});
  }
  function activityCards(state){
    const practice=trainingRules.unlocks(state).practice;
    const towerFloors=Object.keys(trainingRules.activities).filter(id=>/^tower\d+$/.test(id));
    const duties=Object.entries(trainingRules.activities).map(([id,entry])=>{
      const status=trainingRules.activityStatus(state,id),floor=towerFloors.indexOf(id);
      const group=floor!==-1?'tower':entry.stage?'duties':'realm';
      return {key:id,group,state:status,title:entry.title,
        floor:floor!==-1?entry.title.split(' · ').at(-1):null,floorNumber:floor+1,
        detail:status==='locked'?entry.requirement:entry.detail,
        reward:trainingRules.rewardItems(entry.reward),
        label:status==='pending'?(group==='tower'?'领取本层奖励':'交差领赏'):
          group==='duties'?'接差并前往':group==='tower'?'挑战本层':'开始挑战',
        action:status==='pending'?id:null,run:status==='available'?()=>startDuty(id,entry):null};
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
  function startDuty(id,entry){
    const stage=entry.stage&&battleStages.find(candidate=>candidate.stageId===entry.stage);
    const encounter=entry.encounter??replayEncounter(stage);
    if(!encounter){activities.open({resume:true});return;}
    const settle=async won=>{
      if(!won)return '本次未完成差事，可返回活动重试。';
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
    const places={home:['36%','68%'],pass:['74%','22%'],ferry:['79%','54%'],road:['21%','34%']};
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
    const scene=$('court'),picture=$('court-art'),src=ferry?art.ferry:art.court;
    if(picture.getAttribute('src')!==src)picture.src=src;
    const chapter=Number(task?.section.split('-')[0]??1);
    picture.alt=ferry?'旧渡岸边有人往火盆里添湿柴，雾中药舟正等着引路':'青云宗的石阶与廊庑';
    scene.setAttribute('aria-label',ferry?'旧渡':chapter===7?'青云宗师堂':'青云宗外院');
    scene.querySelector('.court-chapter small').textContent='第'+'一二三四五六七'[chapter-1]+'章　'+chapterNames[chapter-1];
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
    if(task.place==='home'||task.place==='ferry')backdrop(task.place,task);
    const line=lines[sceneLine];
    dialogue.show(line,()=>{
      if(sceneLine+1<lines.length){sceneLine++;save();playStoryTask(task,lines);return;}
      if(tasks[progress]!==task){map();return;}
      advanceTask();
      if(task.afterStory){map();journey.open(task.afterStory);return;}
      const next=tasks[progress];
      const fight=next.encounter&&next.place===task.place?()=>openBattle(next.encounter,()=>showChapterBattle(next)):null;
      if(task.trainingStop==='paths'&&next.pathStep){map();visit(next.place);}
      else if(task.trainingStop){map();training.open(task.trainingStop,fight,task.trainingPrompt??{});}
      else if(fight)fight();else map();
    });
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
  function returnFromBattle(event){
    if(enteringBattle)return;
    const encounter=$('battle-entry').dataset.encounter,previousPanel=returnPanel;
    map();
    if(previousPanel==='loadout'){loadout.open();return;}
    if(previousPanel==='activities'){activities.open({resume:true});return;}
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
  const backpack=makeBackpack();
  const loadout=makeLoadoutPanel(trainingAccess,skill=>
    openBattle('skills',undefined,false,false,undefined,{panel:'loadout',skill}));
  const journey=makeJourneyPanel(trainingAccess,chapterCards,art);
  const activityButton=mapMenu.querySelector('[data-note="活动"]');
  const activities=makeActivityPanel(trainingAccess,activityCards,active=>{
    $('map-scroll').hidden=active;
    if(active)activityButton.setAttribute('aria-current','page');
    else activityButton.removeAttribute('aria-current');
    motion?.setVisible(!active&&!$('region').hidden);
  },()=>activityButton.focus({preventScroll:true}),art,openLeisure);
  for(const pin of leisurePins)pin.onclick=()=>activities.open({leisureKey:pin.dataset.leisurePin});
  mapMenu.querySelectorAll('[data-note]').forEach(el=>el.addEventListener('click',()=>{
    if(el.hidden)return;
    switch(el.dataset.note){
      case '章节': journey.open();break;
      case '活动': activities.open();break;
      case '功法': loadout.open();break;
      case '装备': training.open('gear');break;
      case '背包': backpack.open();break;
      case '伙伴': training.open('partners');break;
      default: training.open('practice');
    }
  }));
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
