const leisureRules=(()=>{
  const locations={
    fishing:{name:'旧渡垂钓',place:'旧渡钟亭',locked:'第一章药舟靠岸后开放。'},
    garden:{name:'药园与炼丹',place:'青云宗外院',locked:'带许舟回宗后开放。'},
    seeking:{name:'古道寻踪',place:'古道驿亭',locked:'推进到第五章「再下云关」后开放。'}
  };
  const baits={rice:{name:'碎米'},reed:{name:'芦苇虫',requires:'shallow'}};
  const spots={
    shallow:{name:'钟亭浅滩',hint:'水浅鱼多，碎米即可引鱼。',fish:['silver','tail']},
    bend:{name:'石阶回水湾',hint:'缓水聚鱼，芦苇虫能引出更深处的鱼。',fish:['carp','reedfish']},
    pool:{name:'桥下钟影潭',hint:'深水鱼喜荫，沿回水湾下竿。',fish:['bellfish','blackcarp'],requires:'bend'}
  };
  const fish={
    silver:{name:'银线鲦',bait:'rice'},tail:{name:'青尾鲫',bait:'rice'},
    carp:{name:'回纹鲤',bait:'rice'},reedfish:{name:'芦影鳊',bait:'reed'},
    bellfish:{name:'钟影鲈',bait:'reed'},blackcarp:{name:'墨背鲤',bait:'reed'}
  };
  const herbs={mist:{name:'青雾草',seconds:16,yield:2},dew:{name:'霞露叶',seconds:38,yield:2}};
  const recipes={
    clear:{name:'清心散',herb:'mist',cost:1,attack:1},
    guard:{name:'养元散',herb:'dew',cost:1,hp:10},
    elixir:{name:'养元丹',herb:'dew',cost:2,hp:20,requires:{recipe:'guard',count:2}}
  };
  const landmarks={
    road:{name:'古道旧碑',clue:'先到古道驿亭后，辨认航图上画着的半截石碑。',note:'碑背刻的不是路程，是旧渡见到第一盏灯的位置。'},
    ferry:{name:'旧渡钟亭',clue:'照着碑背的灯记回旧渡，问许舟旧灯曾挂在哪一侧。',note:'许舟指向上游。水涨时，舟人靠第二盏灯判断哪里能靠岸。'},
    pass:{name:'云关灯桩',clue:'沿水路到云关，查看第二座灯桩朝向河面的刻记。',note:'三处刻记合在一起，是一份用水位写成的引航图。'}
  };
  const trail=Object.keys(landmarks);
  const preparedMinutes=5;
  const initial=()=>({fishing:{caught:{},cast:null},garden:{plots:[null,null],herbs:{},pills:{},mastery:{},prepared:null},
    seeking:{notes:[],storyRead:false}});
  function unlocks(state,index,clears,tasks){
    const fifth=tasks.findIndex(task=>task.section==='5-1');
    const ferry=tasks.findIndex(task=>task.stageId==='1-3');
    return {fishing:Object.hasOwn(clears,'1-3')||(ferry>=0&&index>ferry),garden:state.claimed.includes('outerCourt'),
      seeking:fifth>=0&&index>=fifth};
  }
  function requireState(check,message){if(!check)throw Error(message);}
  const spotComplete=(state,key)=>spots[key].fish.every(id=>state.caught[id]>0);
  const hasSpot=(state,key)=>Object.hasOwn(spots,key)&&(!spots[key].requires||spotComplete(state,spots[key].requires));
  const hasBait=(state,key)=>Object.hasOwn(baits,key)&&(!baits[key].requires||spotComplete(state,baits[key].requires));
  const readyRecipe=(state,key)=>Object.hasOwn(recipes,key)&&(!recipes[key].requires||
    (state.mastery[recipes[key].requires.recipe]??0)>=recipes[key].requires.count);
  const activePreparation=(data,now)=>data?.garden.prepared?.expiresAt>now?data.garden.prepared:null;
  const effectText=recipe=>recipe.attack?'攻击 +'+recipe.attack:'气血上限 +'+recipe.hp;
  function startCast(state,{spot,bait},now){
    requireState(hasSpot(state,spot)&&hasBait(state,bait),'这处钓点或鱼饵还未开放。');
    requireState(!state.cast||now>=state.cast.endsAt,'这竿已经下水。观察浮漂。');
    requireState(spots[spot].fish.some(id=>fish[id].bait===bait),'这处水里的鱼不吃该鱼饵，换一种再下竿。');
    const biteAt=now+1300+Math.floor(Math.random()*900);
    state.cast={spot,bait,biteAt,endsAt:biteAt+1750};
    return '鱼饵已入水，等浮漂下沉再收竿。';
  }
  function reel(state,now){
    const cast=state.cast;
    requireState(cast,'先选钓点下竿。');
    state.cast=null;
    if(now<cast.biteAt)return '收竿早了，鱼还没咬钩。';
    if(now>=cast.endsAt)return '鱼脱钩了，再来一竿。';
    const candidates=spots[cast.spot].fish.filter(id=>fish[id].bait===cast.bait);
    const id=candidates.find(candidate=>!state.caught[candidate])??candidates[Math.floor(Math.random()*candidates.length)];
    const isNew=!state.caught[id],before=spotComplete(state,cast.spot);
    state.caught[id]=(state.caught[id]??0)+1;
    const complete=!before&&spotComplete(state,cast.spot);
    const unlock=cast.spot==='shallow'?'，解锁芦苇虫':cast.spot==='bend'?'，解锁桥下钟影潭':'';
    return '钓到 '+fish[id].name+(isNew?'，已录入旧渡鱼谱':'')+
      (complete?'。'+spots[cast.spot].name+'的鱼谱已集齐'+unlock+'。':'。');
  }
  function plant(state,{bed,herb},now){
    requireState(Number.isInteger(bed)&&bed>=0&&bed<state.plots.length&&!state.plots[bed],'这块田正在生长，收获后再种。');
    requireState(Object.hasOwn(herbs,herb),'请选择灵草。');
    state.plots[bed]={herb,readyAt:now+herbs[herb].seconds*1000};
    return '已种下'+herbs[herb].name+'。';
  }
  function harvest(state,{bed},now){
    const crop=Number.isInteger(bed)?state.plots[bed]:null;
    requireState(crop&&now>=crop.readyAt,'这块田还未成熟。');
    const herb=herbs[crop.herb];
    state.herbs[crop.herb]=(state.herbs[crop.herb]??0)+herb.yield;
    state.plots[bed]=null;
    return '收获 '+herb.yield+' 份'+herb.name+'，可到丹房炼制。';
  }
  function brew(state,{recipe}){
    requireState(readyRecipe(state,recipe),'这张丹方尚未解锁。');
    const pill=recipes[recipe];
    requireState((state.herbs[pill.herb]??0)>=pill.cost,'所需灵草不足。');
    state.herbs[pill.herb]-=pill.cost;
    state.pills[recipe]=(state.pills[recipe]??0)+1;
    state.mastery[recipe]=(state.mastery[recipe]??0)+1;
    return '炼成 '+pill.name+'。'+(recipe==='guard'&&state.mastery.guard===2?'已解锁养元丹丹方。':'');
  }
  function prepare(state,{recipe},now){
    requireState(Object.hasOwn(recipes,recipe)&&state.pills[recipe]>0,'手上没有这枚丹药。');
    requireState(state.prepared?.expiresAt<=now||!state.prepared,'当前丹药效果仍在生效。');
    state.pills[recipe]--;
    state.prepared={recipe,expiresAt:now+preparedMinutes*60000};
    return recipes[recipe].name+'已生效，'+effectText(recipes[recipe])+'，持续 '+preparedMinutes+' 分钟。';
  }
  function investigate(state,{place}){
    requireState(Object.hasOwn(landmarks,place),'找不到这处地标。');
    if(state.notes.includes(place))return landmarks[place].note;
    if(place!==trail[state.notes.length])return '这里暂时没有对应的线索。再看一眼航图上的提示。';
    state.notes.push(place);
    return landmarks[place].note+(state.notes.length===trail.length?' 已集齐《青云见闻录》中的「两灯引渡」，开放「渡灯旧事」。':' 已录入青云见闻录。');
  }
  function readStory(state){
    requireState(state.notes.length===trail.length,'请先找齐三条引渡线索。');
    state.storyRead=true;
    return '已读完「渡灯旧事」，这段见闻已归档。';
  }
  const actions={
    cast:['fishing',startCast],reel:['fishing',(state,_pick,now)=>reel(state,now)],
    plant:['garden',plant],harvest:['garden',harvest],brew:['garden',brew],prepare:['garden',prepare],
    investigate:['seeking',investigate],readStory:['seeking',readStory]
  };
  function apply(state,pick,index,clears,tasks,now){
    requireState(pick&&Object.hasOwn(actions,pick.action),'找不到这项活动。');
    const [key,action]=actions[pick.action];
    requireState(unlocks(state,index,clears,tasks)[key],locations[key].locked);
    return action((state.leisure??=initial())[key],pick,now);
  }
  return {locations,baits,spots,fish,herbs,recipes,landmarks,trail,preparedMinutes,initial,unlocks,apply,hasSpot,hasBait,readyRecipe,
    activePreparation,effectText,spotComplete};
})();
