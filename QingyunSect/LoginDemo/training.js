const trainingRules=(()=>{
  const companions={adept:'守关阵修',blade:'巡山剑修',ward:'护阵弟子',healer:'青衣药修',rune:'赤符弟子',
    seer:'观星仙子',bell:'摇铃师妹',rabbit:'灵兔师妹',lantern:'执灯师妹'};

  function roamRegion(id,name,subtitle,atlasPos,art,reward,resident,chest,collect,guard,signature,affinity,customSpots,requiredSpots){
    const [partnerId,partnerName,title,rig]=resident;
    const spots=customSpots??(()=>{
      const [chestTitle,prop,chestReward,chestPrompt,chestDone]=chest;
      const [collectTitle,collectProp,collectReward,collectPrompt,collectDone]=collect;
      const [guardTitle,enemyModel,enemyName,hp,atk,guardReward,guardPrompt,guardDone]=guard;
      return [
        {id:'chest',kind:'chest',prop,tag:'探',title:chestTitle,pos:[-1.1,7],stepReward:chestReward,
          prompt:chestPrompt??'开启'+chestTitle,
          doneText:chestDone??'已开启'+chestTitle+'。'},
        {id:collectProp==='roamCrystal'?'well':'herb',kind:'collect',prop:collectProp,tag:'采',title:collectTitle,pos:[1.1,15],
          stepReward:collectReward,prompt:collectPrompt??'采集'+collectTitle,
          doneText:collectDone??collectTitle+'已完成。'},
        {id:'guard',kind:'skirmish',tag:'战',title:guardTitle,enemyModel,enemyName,hp,atk,pos:[0,22],stepReward:guardReward,
          prompt:guardPrompt??'击败'+enemyName,
          doneText:guardDone??'已击退'+enemyName+'。'}
      ];
    })();
    const req=requiredSpots??(affinity?.mode==='trial'?[]:spots.map(spot=>spot.id));
    return {id,name,subtitle,atlasPos,scenePack:'roam-'+id,sceneMode:'roamWorld',art,reward,spots,affinity,
      partners:[partnerId],npcs:[{id:partnerId,name:partnerName,title,rig,pos:[0,28],requiredSpots:req}],
      milestones:[{pct:20,reward:{cultivation:25,iron:3}},{pct:40,reward:{cultivation:35,pages:1}},
        {pct:60,reward:{cultivation:45,iron:4}},{pct:80,reward:{starstone:2,pages:1}},
        {pct:100,reward:{cultivation:60,...signature}}]};
  }
  const roamRegions={
    lotusPond:roamRegion('lotusPond','青玉莲汀','碧水木桥 · 桃坞药汀',[23,86],'scene-art/herb-farm-iso.jpg',
      {tickets:1,pages:2,cultivation:55},['rabbit','林小满','灵兔师妹','roamJuniorSister'],
      null,null,null,{seed_dew:1},
      {kind:'rabbitChase',mode:'world',badge:'寻兔捉迷藏',name:'寻兔捉迷藏',summary:'3D 桃坞不打怪，追回 3 只受惊乱跑的灵兔（轻功冲刺可截住）'},
      [
        {id:'rabbit1',kind:'rabbit',tag:'寻',title:'桥畔白兔',enemyModel:'金莲玉兔',enemyName:'桥畔白兔',pos:[-1.1,7],
          stepReward:{cultivation:16,seed_dew:1},prompt:'轻功截住桥畔乱窜的小白兔',doneText:'抱回桥畔白兔，它蹭了蹭你的掌心。'},
        {id:'rabbit2',kind:'rabbit',tag:'寻',title:'桃林灵兔',enemyModel:'金莲玉兔',enemyName:'桃林灵兔',pos:[1.1,15],
          stepReward:{cultivation:18,pages:1},prompt:'追上桃树下蹦跳的灵兔',doneText:'安抚住桃林灵兔，顺手喂了束青草。'},
        {id:'rabbit3',kind:'rabbit',tag:'寻',title:'溪石绒兔',enemyModel:'金莲玉兔',enemyName:'溪石绒兔',pos:[0,22],
          stepReward:{cultivation:22,iron:3},prompt:'拦住溪石旁最调皮的绒兔',doneText:'三只灵兔悉数归笼，快去找林小满结缘！'}
      ]),
    pineRoad:roamRegion('pineRoad','栖霞幽谷','林涧栈桥 · 翠谷营寨',[76,86],'scene-art/ancient-road.jpg',
      {tickets:1,sand:2,cultivation:60},['bell','唐小棠','摇铃师妹','roamJuniorSister'],
      ['林涧行囊匣','roamChestBronze',{iron:3,cultivation:15}],['幽谷灵草','roamHerb',{cultivation:20}],
      ['林涧毒蛇','蛇','林涧毒蛇',74,9,{sand:1,cultivation:22}],{sand:2},
      {kind:'bellMelody',mode:'trial',badge:'听铃辨音',name:'听铃辨音',summary:'聆听小棠摇响的五音古铃，按同顺序复现 2 轮旋律即可免费结识'}),
    swordTerrace:roamRegion('swordTerrace','云台剑坪','云纹石坪 · 试剑演武',[22,59],'scene-art/roam-swordyard.jpg',
      {tickets:1,iron:4,cultivation:55},['blade','顾长风','巡山剑修','localSwordsman'],
      null,null,null,{iron:4},
      {kind:'swordDuel',mode:'world',badge:'三招试剑',name:'三招试剑',summary:'不必开箱采草，直接在剑坪与顾长风 1v1 切磋取胜即抱拳结识'},
      [
        {id:'duel',kind:'duel',tag:'剑',title:'三招试剑 · 顾长风',enemyModel:'独臂木侠',enemyName:'顾长风 · 试剑分身',hp:78,atk:9,pos:[0,12],
          stepReward:{pages:1,cultivation:26},prompt:'与顾长风展开三招剑道切磋',doneText:'顾长风收剑抱拳：「好剑法！道友请上前来一叙！」'},
        {id:'chest',kind:'chest',prop:'roamChestSilver',tag:'探',title:'试剑白银匣',pos:[-1.2,17],
          stepReward:{iron:4,cultivation:15},prompt:'开启试剑台畔的白银剑匣',doneText:'已开启试剑白银匣。'},
        {id:'well',kind:'collect',prop:'roamCrystal',tag:'采',title:'古井拭剑',pos:[1.1,22],
          stepReward:{cultivation:20},prompt:'汲取古井寒泉拭净试剑石痕',doneText:'寒泉拭剑完毕，剑意清明。'}
      ],['duel']),
    goldenSand:roamRegion('goldenSand','流沙古驿','大漠边驿 · 沙海旌旗',[76,58],'scene-art/diorama-mine.jpg',
      {tickets:1,iron:5,cultivation:60},['ward','陆怀山','护阵弟子','roamElderYunya'],
      null,null,null,{iron:4},
      {kind:'arrayOrder',mode:'world',badge:'沙海补阵',name:'沙海补阵',summary:'按「青龙 → 白虎 → 朱雀」方位顺序依次点亮 3 处阵眼稳住大漠边驿'},
      [
        {id:'pillar1',kind:'pillar',order:1,prop:'roamCrystal',tag:'阵',title:'① 青龙阵眼',pos:[-1.1,7],
          stepReward:{iron:3,cultivation:16},prompt:'归位东方青龙阵眼（1/3）',doneText:'东方青龙阵眼亮起青光！下一处：② 白虎阵眼。'},
        {id:'pillar2',kind:'pillar',order:2,prop:'roamCrystal',tag:'阵',title:'② 白虎阵眼',pos:[1.1,15],
          stepReward:{iron:4,cultivation:20},prompt:'归位西方白虎阵眼（2/3）',doneText:'西方白虎阵眼轰然共振！下一处：③ 朱雀阵眼。'},
        {id:'pillar3',kind:'pillar',order:3,prop:'roamCrystal',tag:'阵',title:'③ 朱雀阵眼',pos:[0,22],
          stepReward:{iron:5,cultivation:24},prompt:'归位南方朱雀阵眼（3/3）',doneText:'三象阵眼齐明，流沙古驿大阵重归稳固！'}
      ]),
    frostPalace:roamRegion('frostPalace','琼华雪涧','苍松覆雪 · 暖灯山舍',[23,35],'scene-art/meditation-cave.jpg',
      {tickets:1,seed_dew:1,cultivation:65},['healer','苏白芷','青衣药修','roamSeniorSister'],
      ['雪舍银匣','roamChestSilver',{iron:4,cultivation:18}],['寒泉汲露','roamCrystal',{cultivation:22},'于雪舍古井汲取凝霜灵泉'],
      ['雪涧霜狼','郊狼','雪涧霜狼',84,10,{pages:1,cultivation:25}],{seed_dew:1},
      {kind:'alchemyBrew',mode:'trial',badge:'寒泉煎方',name:'寒泉煎方',summary:'按白芷给出的雪山病症，选对君臣佐使 2 味灵草煎出 2 剂灵汤即结缘'}),
    mapleCourt:roamRegion('mapleCourt','秋枫仙苑','白玉雕栏 · 落英石灯',[76,35],'scene-art/outer-court.jpg',
      {tickets:1,pages:2,cultivation:70},['lantern','许秋禾','执灯师妹','roamJuniorSister'],
      null,null,null,{pages:2},
      {kind:'lanternRiddle',mode:'world',badge:'枫亭灯谜',name:'枫亭灯谜',summary:'在 3D 枫苑依次点亮 3 盏石灯并猜中仙门灯谜，三灯皆明即结缘'},
      [
        {id:'lantern1',kind:'riddle',riddleIndex:0,prop:'roamCrystal',tag:'灯',title:'东亭红灯',pos:[-1.1,7],
          stepReward:{iron:3,cultivation:20},prompt:'点亮东亭红灯，揭开第一道灯谜',doneText:'东亭红灯应声亮起，枫影摇曳！'},
        {id:'lantern2',kind:'riddle',riddleIndex:1,prop:'roamCrystal',tag:'灯',title:'白玉石灯',pos:[1.1,15],
          stepReward:{pages:1,cultivation:22},prompt:'点亮白玉石灯，揭开第二道灯谜',doneText:'白玉石灯暖光流转，再亮一灯便功成！'},
        {id:'lantern3',kind:'riddle',riddleIndex:2,prop:'roamCrystal',tag:'灯',title:'枫桥长明灯',pos:[0,22],
          stepReward:{pages:1,cultivation:26},prompt:'点亮枫桥长明灯，揭开终章灯谜',doneText:'三盏枫灯齐明，秋枫仙苑灯火通明！'}
      ]),
    crimsonGate:roamRegion('crimsonGate','丹霞云阙','流云莲台 · 仙阙金灯',[24,13],'scene-art/diorama-qi.jpg',
      {tickets:1,sand:3,cultivation:75},['rune','裴照野','赤符弟子','roamElderYunya'],
      ['云阙金纹匣','roamChestSilver',{sand:1,cultivation:22}],['云台仙草','roamHerb',{cultivation:24}],
      ['护阙玉兔','高阶金莲玉兔','护阙玉兔',90,11,{sand:1,cultivation:28}],{sand:2},
      {kind:'runeTrace',mode:'trial',badge:'一笔画符',name:'一笔画符',summary:'在九宫画符台按金线卦象一笔连成 2 道赤符轨迹即可免费结识'}),
    starStele:roamRegion('starStele','璇玑星墟','盘根古径 · 太极星坛',[76,13],'scene-art/roam-wilds.jpg',
      {tickets:1,starstone:3,cultivation:80},['seer','叶星澜','观星仙子','roamSeniorSister'],
      ['星墟秘藏匣','roamChestSilver',{starstone:1,cultivation:22}],['星辉灵株','roamHerb',{cultivation:25}],
      ['星墟幽蝠','蝙蝠','星墟幽蝠',94,11,{starstone:1,cultivation:30}],{starstone:3},
      {kind:'starDial',mode:'trial',badge:'璇玑拨星',name:'璇玑拨星',summary:'拨动北斗三环星盘，让外中内三颗主星对齐正北紫微星轨即结缘'})
  };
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
  const activityMaterials={cultivation:'修为',pages:'伙伴心得',tickets:'拜访帖',sand:'灵砂',marrow:'云髓',iron:'玄铁精矿',starstone:'星纹石'};
  const seedKey=key=>key.startsWith('seed_')?key.slice(5):null;
  const rewardName=key=>activityMaterials[key]??leisureRules.herbs[seedKey(key)]?.seed??key;
  const realmRewardKey=key=>key==='seed_lotus'?'seed_moon':key==='seed_zhi'?'seed_lotus':key;
  const realmReward=stacks=>Object.fromEntries(Object.entries(stacks).map(([key,n])=>[realmRewardKey(key),n]));
  function grantReward(s,reward){
    for(const [key,amount] of Object.entries(reward)){
      const seed=seedKey(key);
      if(seed)leisureRules.addSeeds(s,seed,amount);
      else s[key]=(s[key]??0)+amount;
    }
  }
  const activities=window.qingyunActivities??{};
  const lampQuota=2;
  const lampPosts=[
    {id:'ferry',short:'浅渡首灯',name:'浅渡首灯 · 添油驱鸢',encounter:'lampPost1',hp:80,summary:'守护引航油灯（耐久 80），驱逐俯冲雾鸢与窃油灵犬；耐久 ≥70% 获甲等暴击。',reward:{cultivation:16,pages:2,seed_dew:2},bonus:{pages:1,seed_dew:1}},
    {id:'bend',short:'急湾二灯',name:'急湾二灯 · 截击匪兽',encounter:'lampPost2',hp:90,summary:'守护急湾油灯（耐久 90），迎击窃油山犬与覆甲山彘；耐久 ≥70% 额外得灵砂与赤阳种。',reward:{cultivation:22,iron:5,sand:1},coins:35,bonus:{sand:1,seed_crimson:1},bonusCoins:20},
    {id:'mist',short:'雾口孤灯',name:'雾口孤灯 · 夜斩兽王',encounter:'lampPost3',hp:100,summary:'守护雾口孤灯（耐久 100），破盾斩杀「劫灯赤鬃王」；耐久 ≥70% 额外得星纹石与云髓。',reward:{cultivation:32,marrow:3,starstone:1,seed_moon:1},bonus:{starstone:1,marrow:1}}
  ];
  const gateStances=[
    {id:'shield',short:'破障阵 · 玄甲傀',name:'破障阵 · 镇关玄甲傀',encounter:'gateTrialShield',summary:'限时 35 秒冲榜！首领周期性凝起云盾，击碎云盾触发 5 秒「甲裂破绽（受击伤害 +50%）」！剑修归锋、照隙镜大显神威。'},
    {id:'slam',short:'撼岳阵 · 镇狱兽',name:'撼岳阵 · 云关镇狱兽',encounter:'gateTrialSlam',summary:'限时 35 秒冲榜！首领每 6.2 秒蓄力震地，震地后露出 4.5 秒「气门大开（受击伤害 +50%）」！体修震岳、定风珠稳守反击。'}
  ];
  const gateDamageTiers=[
    {tier:1,dmg:120,title:'初试云关',reward:{cultivation:20,iron:3,seed_dew:1}},
    {tier:2,dmg:260,title:'破阵新锐',reward:{cultivation:30,marrow:2,sand:1}},
    {tier:3,dmg:450,title:'斩关剑客',reward:{cultivation:45,starstone:2,seed_crimson:2}},
    {tier:4,dmg:700,title:'荡魔先锋',reward:{cultivation:65,tickets:1,marrow:3,starstone:2}},
    {tier:5,dmg:1050,title:'镇关校尉',reward:{cultivation:90,sand:2,seed_moon:2},gearQuality:3,gearSlot:'armor'},
    {tier:6,dmg:1500,title:'破军统领',reward:{cultivation:130,tickets:1,starstone:4,seed_lotus:1}},
    {tier:7,dmg:2200,title:'云关宗师',reward:{cultivation:180,marrow:6,starstone:6,seed_lotus:2}},
    {tier:8,dmg:3200,title:'威震八荒',reward:{cultivation:260,tickets:2,sand:4,seed_lotus:3},gearQuality:4,gearSlot:'weapon'}
  ];
  const meritChests=[
    {threshold:30,name:'三十功绩匣',reward:{cultivation:25,iron:4,seed_dew:2},coins:30},
    {threshold:60,name:'六十功绩匣',reward:{cultivation:45,marrow:2,starstone:2,seed_crimson:1},coins:50},
    {threshold:100,name:'圆满功绩匣',reward:{cultivation:80,tickets:1,starstone:3,seed_lotus:1},coins:80}
  ];
  const meritSources={lamp1:35,lamp2:35,escort:35,gate:30};
  const towerChapters=[
    {id:1,short:'一重',name:'一重 · 青云试剑塔',start:1,end:50,apexBoss:'青云镇阁剑尊'},
    {id:2,short:'二重',name:'二重 · 栖霞伏妖塔',start:51,end:100,apexBoss:'栖霞伏妖兽皇'},
    {id:3,short:'三重',name:'三重 · 雷云破阵塔',start:101,end:150,apexBoss:'惊雷荡魔剑魁'},
    {id:4,short:'四重',name:'四重 · 紫府玄傀塔',start:151,end:200,apexBoss:'紫府玄甲宗师'},
    {id:5,short:'五重',name:'五重 · 九劫问心塔',start:201,end:250,apexBoss:'九劫斩妄真君'},
    {id:6,short:'六重',name:'六重 · 凌霄通天塔',start:251,end:300,apexBoss:'凌霄问鼎祖傀'}
  ];
  const towerMax=towerChapters.at(-1).end;
  const towerChapterId=floor=>Math.ceil(floor/50);
  const towerBossKind=floor=>floor%50===0?'apex':floor%10===0?'major':floor%5===0?'elite':'';
  const towerMajor=['玄铁剑魁','裂岳雷彘王','镇狱铜兽王','断水狂剑傀'];
  const towerElite=['赤鬃镇塔兽','守塔重剑傀','寒玉护法兽'];
  const towerRoster={
    dog:{enemyModel:'野狗',enemySkills:[200121,200120]},
    rabbit:{enemyModel:'金莲玉兔',enemySkills:[206260]},
    boar:{enemyModel:'野猪王',enemySkills:[201011,201010]},
    boarBoss:{enemyModel:'野猪王首领',enemySkills:[202041,202040]},
    swordsman:{enemyModel:'独臂木侠',enemySkills:[102412]},
    boarNew:{enemyModel:'野猪',enemySkills:[203100]},
    boarHeal:{enemyModel:'雷灵猪',enemySkills:[203201]},
    frog:{enemyModel:'青蛙',enemySkills:[203140]},
    toad:{enemyModel:'蛤蟆',enemySkills:[203150]},
    snake:{enemyModel:'蛇',enemySkills:[203010]},
    bat:{enemyModel:'蝙蝠',enemySkills:[204050]},
    monkey:{enemyModel:'猴子',enemySkills:[204060]},
    coyote:{enemyModel:'郊狼',enemySkills:[200130]},
    coyoteElite:{enemyModel:'郊狼精英',enemySkills:[200131]},
    turtle:{enemyModel:'海龟',enemySkills:[203020]},
    spiritTurtle:{enemyModel:'灵龟',enemySkills:[208110]},
    scorpion:{enemyModel:'蝎子小怪',enemySkills:[205050]},
    highRabbit:{enemyModel:'高阶金莲玉兔',enemySkills:[208080]},
    xianDubi:{enemyModel:'仙·独臂木侠',enemySkills:[206164,206163,206162,206161,206160]},
    stake:{enemyModel:'木桩',enemySkills:[]},
    stakeElite:{enemyModel:'木桩精英',enemySkills:[]},
    puppetFist:{enemyModel:'木人-空手',enemySkills:[100110]},
    puppetStaff:{enemyModel:'木人-棍',enemySkills:[100120]},
    puppetBlade:{enemyModel:'木人-刀',enemySkills:[100130]},
    puppetSword:{enemyModel:'木人-剑',enemySkills:[100140]},
    puppetDart:{enemyModel:'木人-暗器',enemySkills:[100150]},
    puppetBow:{enemyModel:'木人-弓',enemySkills:[100160]},
    advPuppetFist:{enemyModel:'进阶木人-空手',enemySkills:[100210]},
    advPuppetStaff:{enemyModel:'进阶木人-棍',enemySkills:[100220]},
    advPuppetBlade:{enemyModel:'进阶木人-刀',enemySkills:[100230]},
    advPuppetSword:{enemyModel:'进阶木人-剑',enemySkills:[100240]},
    advPuppetDart:{enemyModel:'进阶木人-暗器',enemySkills:[100250]},
    advPuppetBow:{enemyModel:'进阶木人-弓',enemySkills:[100260]},
    elitePuppetFist:{enemyModel:'精英木人-空手',enemySkills:[101110,101111]},
    elitePuppetStaff:{enemyModel:'精英木人-棍',enemySkills:[101120,101121]},
    elitePuppetBlade:{enemyModel:'精英木人-刀',enemySkills:[101130,101131]},
    elitePuppetSword:{enemyModel:'精英木人-剑',enemySkills:[101140,101141]},
    elitePuppetDart:{enemyModel:'精英木人-暗器',enemySkills:[101150,101151]},
    elitePuppetBow:{enemyModel:'精英木人-弓',enemySkills:[101160,101161]},
    mechPuppetFist:{enemyModel:'精密木人-空手',enemySkills:[101210,101211]},
    mechPuppetStaff:{enemyModel:'精密木人-棍',enemySkills:[101220,101221]},
    mechPuppetBlade:{enemyModel:'精密木人-刀',enemySkills:[101230,101231]},
    mechPuppetSword:{enemyModel:'精密木人-剑',enemySkills:[101240,101241]},
    mechPuppetDart:{enemyModel:'精密木人-暗器',enemySkills:[101250,101251]},
    mechPuppetBow:{enemyModel:'精密木人-弓',enemySkills:[101260,101261]},
    puppetBossA:{enemyModel:'木人头领·甲',enemySkills:[101320,101321]},
    puppetBossB:{enemyModel:'木人头领·乙',enemySkills:[101330,101331]}
  };
  const towerFormations=[
    {detail:'击退沼泽妖蛙与毒蛇的合围。',waves:[['frog','toad'],['snake','toad','frog']]},
    {detail:'闯过六艺机关木人的拳棍刀剑合击阵。',waves:[['puppetFist','puppetStaff'],['puppetBlade','puppetSword','puppetBow']]},
    {detail:'警惕郊狼精英战嚎加攻，优先击破狼群。',waves:[['coyote','coyote'],['coyoteElite','coyote','coyote']]},
    {detail:'进阶机关木人远程暗器与弓箭齐发，注意压制后排。',waves:[['advPuppetFist','advPuppetSword'],['advPuppetDart','advPuppetBow','advPuppetBlade']]},
    {detail:'雷灵猪会为残血同伴回血，先集火断疗。',waves:[['boarNew','boarNew'],['boarHeal','boarNew','boar']]},
    {detail:'精英六艺木人结成玄傀战阵，攻势连绵。',waves:[['elitePuppetBlade','elitePuppetStaff'],['elitePuppetSword','elitePuppetDart','elitePuppetBow']]},
    {detail:'迎战幽谷飞蝠、毒蝎与掷石灵猴。',waves:[['bat','monkey'],['bat','scorpion','monkey']]},
    {detail:'击破玄龟与高阶玉兔的水陆灵阵。',waves:[['turtle','frog'],['spiritTurtle','highRabbit','turtle']]},
    {detail:'精密战车木人重装列阵，先破远程弓镖。',waves:[['mechPuppetFist','mechPuppetStaff'],['mechPuppetSword','mechPuppetBlade','mechPuppetBow']]},
    {detail:'抵御荒漠毒蝎与郊狼精英的猛攻。',waves:[['scorpion','snake'],['scorpion','coyoteElite','snake']]},
    {detail:'击退高阶玉兔与雷灵猪的持久战阵。',waves:[['highRabbit','rabbit'],['highRabbit','boarHeal','spiritTurtle']]},
    {detail:'闯过守阁木侠与精密木人的双层剑阵。',waves:[['swordsman','mechPuppetDart'],['highRabbit','mechPuppetSword','scorpion']]}
  ];
  const generatedTowerFloors=[];
  let majorIndex=0,eliteIndex=0,formationIndex=0;
  for(let f=21;f<=towerMax;f++){
    const chapter=towerChapters[towerChapterId(f)-1],k=f-20,id='tower'+f;
    const formation=towerFormations[formationIndex%towerFormations.length];
    const bossKind=towerBossKind(f)||'normal';
    let bossName,bossModel,detail,reward;
    if(bossKind==='apex'){
      bossName=chapter.apexBoss;bossModel='xianDubi';
      detail='闯过护阁妖阵，击破云盾并留神扇形预警剑诀，击败镇阁总首领「'+bossName+'」。';
      reward={cultivation:420+k*14,tickets:2+Math.floor(f/100),sand:4+Math.floor(f/50),
        marrow:14+Math.floor(k/2),iron:28+k,starstone:12+Math.floor(k/4),seed_moon:4,seed_lotus:2+Math.floor(f/50)};
    }else if(bossKind==='major'){
      const majorBossModels=['puppetBossA','xianDubi','puppetBossB','swordsman'];
      bossName=towerMajor[majorIndex%towerMajor.length];bossModel=majorBossModels[majorIndex++%majorBossModels.length];
      detail='击破云盾并抵御震地，击败十层镇关首领「'+bossName+'」。';
      reward={cultivation:240+k*10,tickets:1+Math.floor(f/100),sand:2+Math.floor(f/60),
        marrow:8+Math.floor(k/3),iron:18+Math.floor(k/2),starstone:6+Math.floor(k/6),seed_moon:3,
        ...(f>=30?{seed_lotus:1+Math.floor((f-30)/60)}:{})};
    }else if(bossKind==='elite'){
      const eliteBossModels=['puppetBossA','boarBoss','puppetBossB','swordsman'];
      bossName=towerElite[eliteIndex%towerElite.length];bossModel=eliteBossModels[eliteIndex++%eliteBossModels.length];
      detail='击破云盾，抵御震地，击败本层镇守首领「'+bossName+'」。';
      reward={cultivation:180+k*8,marrow:6+Math.floor(k/4),iron:15+Math.floor(k/2),
        starstone:4+Math.floor(k/8),seed_crimson:2,seed_moon:2+Math.floor(k/50)};
    }else{
      formationIndex++;
      detail=formation.detail;
      reward={cultivation:140+k*6,iron:12+Math.floor(k/3),marrow:4+Math.floor(k/6),seed_crimson:1+Math.floor(k/70)};
    }
    activities[id]={previous:'tower'+(f-1),encounter:id,requirement:'领取第 '+(f-1)+' 层首通奖励后开放。',
      title:'历练塔 · 第 '+f+' 层',bossKind,detail,reward};
    generatedTowerFloors.push({f,id,k,chapter,formation,bossKind,bossName,bossModel});
  }
  function ensureTowerEncounters(parties){
    for(const {f,id,k,chapter,formation,bossKind,bossName,bossModel} of generatedTowerFloors){
      if(Object.hasOwn(parties,id))continue;
      const hpMul=1+k*.065+k*k*.00045,atkMul=1+k*.042+k*k*.0002;
      const member=(model,health,attack)=>({...towerRoster[model],enemySkills:[...towerRoster[model].enemySkills],
        health:Math.round(health*hpMul),attack:Math.round(attack*atkMul)});
      const waves=formation.waves.map(wave=>({members:wave.map(model=>member(model,52,13))}));
      const party={heading:chapter.name,title:'第 '+f+' 层'+(bossName?' · '+bossName:''),world:1,
        player:[{book:21020,advance:1,level:0}],scene:'towerHall',waves};
      if(bossName){
        const apex=bossKind==='apex',major=bossKind==='major';
        waves.push({...member(bossModel,apex?235:major?195:165,apex?25:major?23:20),enemyName:bossName,
          slam:{first:4.3,windup:1.1,interval:apex?6.8:7.5}});
        party.escort={label:'镇塔阵眼',hp:100,invincible:true,shield:Math.round((apex?130:major?108:92)*(1+k*.04)),shieldWave:3};
      }
      parties[id]=party;
    }
  }
  function ensureDutyEncounters(parties){
    const player=[{book:21020,advance:1,level:0}];
    const member=(model,health,attack,enemyName)=>({...towerRoster[model],health,attack,enemyName});
    const wave=(models,health,attack,name)=>({members:models.map(model=>member(model,health,attack,name))});
    const lampWaves=[
      [{enemyModel:'',enemySkills:[],flock:{name:'雾鸢',health:30,attack:10,diveInterval:4.8,
        formation:[{x:-1.2,z:.1,firstDive:2.2},{x:1.2,z:.55,firstDive:4.6}]}},
      wave(['frog','toad'],34,9,'窃油灵蛙'),wave(['snake','bat','frog'],38,10,'袭灯妖群')],
      [wave(['puppetSword','coyote','boarNew'],42,11,'窃油山兽'),wave(['advPuppetDart','coyoteElite','boarNew'],54,13,'狼嚎机关阵'),
      {...member('puppetBossA',86,15,'劫油木人头领'),slam:{first:3.2,windup:1.1,interval:5.5}}],
      [wave(['elitePuppetBow','scorpion','highRabbit'],48,12),wave(['mechPuppetBlade','boarHeal','spiritTurtle'],62,14),
      {...member('puppetBossB',135,18,'劫灯玄甲头领'),slam:{first:3.5,windup:1.1,interval:5.8}}]
    ];
    for(const [index,post] of lampPosts.entries()){
      parties[post.encounter]??={heading:'巡灯补给 · 三渡燃灯悬赏',title:post.name,world:1,player,scene:'escortRoad',
        waves:lampWaves[index],escort:{label:'引航油灯',beacon:true,hp:post.hp,diveDamage:7,strikeDamage:11,
          ...(post.id==='mist'?{shield:48,shieldWave:3}:{})}};
    }
    for(const stance of gateStances){
      const shielded=stance.id==='shield';
      const boss=shielded?member('xianDubi',9999,14,'镇关仙木傀'):member('boarBoss',9999,15,'云关镇狱兽');
      if(!shielded)boss.slam={first:3.2,windup:1.1,interval:6.2};
      parties[stance.encounter]??={heading:'云关挑战 · 镇关武道竞演',title:stance.name,world:1,player,scene:'towerHall',
        ...boss,damageTrial:{seconds:35,mode:stance.id,vulnSeconds:shielded?5:4.5,vulnBonus:.5,
          ...(shielded?{shieldAmount:42,shieldPeriod:10}:{})},
        escort:{label:'云关竞演',hp:100,invincible:true,timeLimit:35,...(shielded?{shield:42,shieldWave:1}:{})}};
    }
  }
  if(window.qingyunBattleParties){
    ensureTowerEncounters(window.qingyunBattleParties);
    ensureDutyEncounters(window.qingyunBattleParties);
  }
  const towerMilestones=[
    {floor:5,reward:{cultivation:60,marrow:3,starstone:2}},
    {floor:10,reward:{cultivation:120,tickets:1,sand:1,starstone:3}},
    {floor:20,reward:{cultivation:240,tickets:1,sand:2,starstone:5,seed_moon:2},gearQuality:3,gearSlot:'weapon'},
    {floor:35,reward:{cultivation:380,tickets:1,sand:2,starstone:7,seed_lotus:1},gearQuality:3,gearSlot:'robe'},
    {floor:50,reward:{cultivation:600,tickets:2,sand:3,starstone:10,seed_lotus:2},gearQuality:4,gearSlot:'weapon'},
    {floor:75,reward:{cultivation:850,tickets:2,sand:4,starstone:14,seed_lotus:2},gearQuality:4,gearSlot:'ring'},
    {floor:100,reward:{cultivation:1200,tickets:3,sand:5,starstone:20,seed_lotus:3},gearQuality:4,gearSlot:'helm'},
    {floor:150,reward:{cultivation:1800,tickets:3,sand:6,starstone:28,seed_lotus:4},gearQuality:5,gearSlot:'weapon'},
    {floor:200,reward:{cultivation:2500,tickets:4,sand:8,starstone:36,seed_lotus:5},gearQuality:5,gearSlot:'robe'},
    {floor:250,reward:{cultivation:3400,tickets:4,sand:10,starstone:46,seed_lotus:6},gearQuality:5,gearSlot:'pendant'},
    {floor:300,reward:{cultivation:5000,tickets:6,sand:12,starstone:60,seed_lotus:8},gearQuality:5,gearSlot:'boots'}
  ];
  function towerClearedFloor(s){
    for(let floor=towerMax;floor>0;floor--){
      const record=s.activities?.['tower'+floor];
      if(record?.paidDay!=null||record?.earnedDay!=null)return floor;
    }
    return 0;
  }
  function nextTowerMilestone(s){
    const cleared=towerClearedFloor(s),milestone=towerMilestones.find(m=>!s.towerChests?.includes(m.floor));
    return milestone?{...milestone,cleared,ready:cleared>=milestone.floor}:{allClaimed:true,cleared};
  }
  const tributeStep=5*60000,tributeCap=288;
  function previewTowerTribute(s,now=Date.now()){
    const floor=towerClearedFloor(s);
    if(!floor)return null;
    const elapsed=Math.max(0,now-(s.towerTributeAt||now));
    const ticks=Math.min(tributeCap,Math.floor(elapsed/tributeStep));
    const cultivation=2+Math.floor(floor*.65),iron=1+Math.floor(floor/12);
    const marrow=floor>=5?1+Math.floor(floor/25):0;
    const hourly={cultivation:cultivation*12,iron:iron*12,...(marrow?{marrow:marrow*6}:{})};
    const reward=ticks?{cultivation:ticks*cultivation,iron:ticks*iron,
      ...(marrow?{marrow:Math.max(1,Math.floor(ticks*marrow*.5))}:{}),
      ...(floor>=30&&ticks>=12?{starstone:Math.floor(ticks/12)*(1+Math.floor(floor/80))}:{})}:null;
    return {floor,ticks,maxTicks:tributeCap,hourly,reward,nextSeconds:Math.ceil((tributeStep-elapsed%tributeStep)/1000)};
  }
  const realmInfo=s=>realms[s.realm-1];
  const breakthrough=s=>{
    const next=realms[s.realm];
    if(!next)return null;
    const open=next.milestone?s.claimed.includes(next.milestone):s.activities?.[next.activity]?.paidDay!=null;
    return {...next,open};
  };
  const swordCost=s=>s.swordRank===0?1:s.swordRank===1&&s.claimed.includes('innerEntered')?2:0;
  const ownsPartner=(s,id)=>Object.hasOwn(companions,id)&&(id==='adept'
    ?s.claimed.includes('ferry')&&s.gateRoute!=='hidden'
    :Boolean(s.partners?.[id])||s.recruit===id);
  const partnerRank=(s,id)=>id==='adept'?0:Math.min(2,count(s.partners?.[id]?.rank??(id===s.recruit?s.allyRank:0)));
  const partnerRegion=id=>Object.values(roamRegions).find(region=>region.partners.includes(id))??null;
  function roamProgress(s,regionId){
    const region=Object.hasOwn(roamRegions,regionId)?roamRegions[regionId]:null;
    const record=region?s.roam?.[regionId]:null;
    const savedTasks=record?.tasks??record?.done;
    const tasks=region?.spots.filter(spot=>record?.rewarded||
      (Array.isArray(savedTasks)&&savedTasks.includes(spot.id))).map(spot=>spot.id)??[];
    const total=region?.spots.length??0;

    const percent=total?Math.round(tasks.length/total*100):0;
    const completed=total>0&&tasks.length===total;
    const resident=region?.partners[0];
    const npc=region?.npcs[0];
    const recruited=resident&&(record?.recruited===resident||ownsPartner(s,resident))?resident:null;
    const milestonesClaimed=region?.milestones.filter(({pct})=>Array.isArray(record?.milestones)&&record.milestones.includes(pct)).map(({pct})=>pct)??[];
    const affinityReady=region?.affinity?.mode==='trial'?true:Boolean(npc?.requiredSpots.every(id=>tasks.includes(id)));
    const affinityDone=Boolean(record?.affinityDone||recruited||(region?.affinity?.mode==='world'&&affinityReady));
    return {region,done:tasks,total,percent,completed,affinityReady,affinityDone,
      rewarded:Boolean(record?.rewarded),recruited,milestonesClaimed,
      owned:region?.partners.filter(id=>ownsPartner(s,id))??[],
      visitable:resident?[resident]:[]};
  }
  const canVisitPartner=(s,id)=>roamProgress(s,partnerRegion(id)?.id).visitable.includes(id);
  const roamBagStep=5*60*1000;
  function previewRoamBag(s,now=Date.now()){
    const at=Number.isFinite(s.roamBagAt)&&s.roamBagAt<=now?s.roamBagAt:now-3*roamBagStep;
    const ticks=Math.min(72,Math.floor((now-at)/roamBagStep));
    const scale=1+Object.keys(roamRegions).reduce((sum,id)=>sum+Number(roamProgress(s,id).completed),0);
    const reward={cultivation:5*ticks*scale,iron:ticks*scale};
    if(ticks>=6)reward.starstone=Math.floor(ticks/6);
    return {at,ticks,scale,reward,nextIn:roamBagStep-(now-at)%roamBagStep};
  }
  function partnerLessonCost(s,id){
    if(!ownsPartner(s,id)||id==='adept')return 0;
    const rank=partnerRank(s,id);
    return rank===0?1:rank===1&&s.claimed.includes('innerEntered')?2:0;
  }
  const lessonTarget=s=>s.ally&&s.ally!=='adept'?s.ally:s.recruit;
  const bondTiers=[
    {at:0,name:'点头之交',unlock:'可每日雅叙闲谈'},
    {at:30,name:'同门道友',unlock:'开启每日赠礼'},
    {at:80,name:'相知同修',unlock:'同行出战时天赋效果 +10%，可论道升至三星'},
    {at:150,name:'莫逆之交',unlock:'赠专属信物：拜访帖 ×1、星纹石 ×3、修为 +100'},
    {at:250,name:'生死之交',unlock:'双人合击（待开放）'},
    {at:400,name:'至交',unlock:'每日赠修为 +40'}
  ];
  const bondLikes={blade:'iron',ward:'iron',healer:'marrow',rabbit:'pages',rune:'sand',seer:'starstone',bell:'pages',lantern:'sand',adept:'marrow'};
  const bondGifts={iron:3,sand:1,marrow:1,starstone:1,pages:1};
  const lessonCost=s=>partnerLessonCost(s,lessonTarget(s));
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
  const lampLevel=s=>1+Math.min(9,Math.floor(count(s.lampDuty?.totalClears)/2));
  function lampRemaining(s,now=Date.now()){
    const day=activityDay(now);
    const used=s.lampDuty?.day===day?Math.min(lampQuota,count(s.lampDuty.used)):0;
    return lampQuota-(used||Number(s.activities?.lampSupply?.paidDay>=day));
  }
  function lampReward(s,post){
    const scale=1+.15*(lampLevel(s)-1);
    return {...post.reward,...Object.fromEntries(['cultivation','iron','marrow']
      .filter(key=>Object.hasOwn(post.reward,key)).map(key=>[key,Math.round(post.reward[key]*scale)]))};
  }
  function sanitizeDuties(s,now){
    const day=activityDay(now),lamp=s.lampDuty,gate=s.gateTrial,merit=s.dailyMerit;
    s.lampDuty={day,used:lampQuota-lampRemaining(s,now),post:lampPosts.some(post=>post.id===lamp?.post)?lamp.post:'ferry',
      totalClears:count(lamp?.totalClears)};
    if(s.activities?.lampSupply)delete s.activities.lampSupply.earnedDay;
    if(s.activities?.gatePatrol)delete s.activities.gatePatrol.earnedDay;
    const sameGateDay=gate?.day===day;
    s.gateTrial={day,stance:gateStances.some(stance=>stance.id===gate?.stance)?gate.stance:s.gateRoute==='hidden'?'shield':'slam',
      bestDamage:sameGateDay?count(gate.bestDamage):0,
      claimedTiers:sameGateDay&&Array.isArray(gate.claimedTiers)?
        gateDamageTiers.filter(t=>gate.claimedTiers.includes(t.tier)).map(t=>t.tier):[],
      allTimeBest:Math.max(count(gate?.allTimeBest),count(gate?.bestDamage))};
    s.dailyMerit={day,points:merit?.day===day?count(merit.points):0,
      sources:merit?.day===day&&Array.isArray(merit.sources)?Object.keys(meritSources).filter(key=>merit.sources.includes(key)):[],
      claimed:merit?.day===day&&Array.isArray(merit.claimed)?
        meritChests.filter(chest=>merit.claimed.includes(chest.threshold)).map(chest=>chest.threshold):[]};
  }
  function addDailyMerit(s,source,now){
    if(s.dailyMerit?.day!==activityDay(now))sanitizeDuties(s,now);
    if(s.dailyMerit.sources.includes(source))return;
    s.dailyMerit.sources.push(source);
    s.dailyMerit.points+=meritSources[source];
  }
  const meritReady=(s,now=Date.now())=>s.dailyMerit?.day===activityDay(now)&&
    meritChests.some(chest=>s.dailyMerit.points>=chest.threshold&&!s.dailyMerit.claimed.includes(chest.threshold));
  const dutyRewardText=(reward,coins)=>rewardText(reward)+(coins?'、丹坊灵钱 +'+coins:'');
  function grantDutyReward(s,reward,coins,now){
    leisureRules.sanitize(s,now);
    grantReward(s,reward);
    if(coins)s.leisure.garden.bistro.coins+=coins;
  }
  function settleLampSupply(s,pick,now){
    requireState(activityStatus(s,'lampSupply',now)==='available','巡灯补给未开放或今日次数已满');
    const post=lampPosts.find(post=>post.id===pick?.post);
    requireState(post,'无效的灯桩');
    const excellent=pick.ratio>=.7,reward=lampReward(s,post);
    const coins=(post.coins??0)+(excellent?(post.bonusCoins??0):0);
    if(excellent)for(const [key,value] of Object.entries(post.bonus))reward[key]=(reward[key]??0)+value;
    grantDutyReward(s,reward,coins,now);
    s.lampDuty.used++;
    s.lampDuty.totalClears++;
    addDailyMerit(s,'lamp'+s.lampDuty.used,now);
    return (excellent?'★ 灯火通明·甲等':'护灯完结')+' · '+dutyRewardText(reward,coins)+' · 守灯职阶 Lv.'+lampLevel(s);
  }
  function settleGateTrial(s,pick,now){
    requireState(activityStatus(s,'gatePatrol',now)==='available','云关挑战尚未开放');
    const damage=count(pick?.damage),gate=s.gateTrial;
    gate.bestDamage=Math.max(gate.bestDamage,damage);
    gate.allTimeBest=Math.max(gate.allTimeBest,gate.bestDamage);
    if(gate.bestDamage>=gateDamageTiers[0].dmg)addDailyMerit(s,'gate',now);
    const earned=gateDamageTiers.filter(t=>gate.bestDamage>=t.dmg&&!gate.claimedTiers.includes(t.tier));
    const receipts=earned.map(t=>{
      grantReward(s,t.reward);
      gate.claimedTiers.push(t.tier);
      const gear=t.gearQuality?bagItem(s,t.gearSlot,t.gearQuality):null;
      return t.title+'（'+rewardText(t.reward)+(gear?'、'+gearQuality[gear.quality]+gearSlots[gear.slot].name:'')+'）';
    });
    const result='本场伤害 '+damage+'（今日最高 '+gate.bestDamage;
    if(receipts.length)return result+'） · 新解锁 '+receipts.length+' 档奖励：'+receipts.join('；');
    const next=gateDamageTiers.find(t=>t.dmg>gate.bestDamage);
    return result+(next?'，距下一档差 '+(next.dmg-gate.bestDamage)+' 伤害':'，八档奖励已全部领取')+'）';
  }
  function activityStatus(s,id,now=Date.now()){
    if(!Object.hasOwn(activities,id))return 'locked';
    const entry=activities[id],record=s.activities?.[id];
    if(id==='thunderGlen')return (entry.realm&&s.realm<entry.realm)?'locked':realmRemaining(s,now)?'available':'claimed';
    if(id==='lampSupply'){
      if(!s.claimed.includes('lampsDone')&&!s.activityStages?.includes('2-2b'))return 'locked';
      return lampRemaining(s,now)>0?'available':'claimed';
    }
    if(id==='gatePatrol')return s.activityStages?.includes('5-2')||s.gateRoute?'available':'locked';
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
    if(['thunderGlen','lampSupply','gatePatrol'].includes(id)||activityStatus(s,id,now)!=='available')return false;
    const records=s.activities??={};
    (records[id]??={}).earnedDay=activityDay(now);
    if(id==='tower1'&&!s.towerTributeAt)s.towerTributeAt=now-tributeStep;
    return true;
  }
  function claimActivity(s,id,now=Date.now()){
    const record=s.activities?.[id];
    requireState(!['thunderGlen','lampSupply','gatePatrol'].includes(id)&&Object.hasOwn(activities,id)&&record?.earnedDay!=null,'没有可交差的活动奖励');
    const reward=id==='marrowEscort'?escortReward(escortLevel(s)):activities[id].reward;
    grantReward(s,reward);
    bondFromBattle(s);
    if(id==='marrowEscort'){
      s.escortLevel=escortLevel(s)+1;
      addDailyMerit(s,'escort',now);
    }
    if(id==='tower1'&&!s.towerTributeAt)s.towerTributeAt=now-tributeStep;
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
  function initial(now=Date.now()){
    const s={claimed:[],cultivation:0,pages:0,tickets:0,sand:0,marrow:0,iron:0,starstone:0,gearBag:[],gearEquipped:{},gearGrowth:{},dualTreasure:false,realm:1,breath:0,
      recruit:'',ally:'',allyRank:0,partners:{},roam:{},roamBagAt:now-3*roamBagStep,bead:false,beadRank:0,swordRank:0,art:'',meditatingSince:0,
      triedPaths:[],borrowedPath:'',mainPath:'',deliveryCleared:false,mirrorEquipped:false,mirrorRank:0,rune:false,gateRoute:'',activities:{},escortLevel:1,
      realmRuns:{day:0,used:0},activeRealmRuns:[],towerTributeAt:0,towerChests:[]};
    sanitizeDuties(s,now);
    return s;
  }
  const count=value=>Number.isSafeInteger(value)&&value>=0?value:0;
  const rank=s=>s.claimed.includes('deaconPromoted')?2:s.claimed.includes('innerEntered')?1:0;
  const title=s=>['外门弟子','内门弟子','内门执事'][rank(s)];
  function legacyPatrolShares(record,now){
    const updatedAt=count(record.updatedAt)&&record.updatedAt<=now?record.updatedAt:now;
    return Math.min(12,count(record.banked)+Math.floor((now-updatedAt)/45000));
  }
  const legacyBond=[30,55,80];
  function bondRecord(s,id){
    s.partnerBond??={};
    const day=activityDay(Date.now());
    const raw=s.partnerBond[id];
    const record=raw&&typeof raw==='object'?raw:{bond:ownsPartner(s,id)?legacyBond[partnerRank(s,id)]:0};
    record.bond=Math.min(bondTiers.at(-1).at,count(record.bond));
    if(record.day!==day){record.day=day;record.chat=0;record.gifts=0;record.battle=0;record.replay=0;record.tribute=0;}
    s.partnerBond[id]=record;
    return record;
  }
  function addBond(s,id,amount){
    if(!id||!Object.hasOwn(companions,id)||!ownsPartner(s,id))return 0;
    const record=bondRecord(s,id),before=record.bond;
    record.bond=Math.min(bondTiers.at(-1).at,before+amount);
    return record.bond-before;
  }
  const bondTierIndex=bond=>bondTiers.findLastIndex(tier=>bond>=tier.at);
  function bondInfo(s,id){
    const record=bondRecord(s,id),index=bondTierIndex(record.bond),tier=bondTiers[index],next=bondTiers[index+1];
    return {bond:record.bond,tier:index+1,name:tier.name,unlock:tier.unlock,next,
      progress:next?record.bond/next.at:1,like:bondLikes[id],
      chatLeft:1-record.chat,giftsLeft:3-record.gifts,battleLeft:Math.max(0,20-record.battle),
      keepsakeReady:index>=3&&!record.keepsake,tributeReady:index>=5&&!record.tribute};
  }
  function bondFromBattle(s){
    const id=s.ally;
    if(!id||!ownsPartner(s,id))return 0;
    const record=bondRecord(s,id),gain=Math.min(2,20-record.battle);
    if(gain<=0)return 0;
    record.battle+=gain;
    return addBond(s,id,gain);
  }
  const allyBondBonus=s=>s.ally&&ownsPartner(s,s.ally)&&bondTierIndex(bondRecord(s,s.ally).bond)>=2?.1:0;
  function sanitizePartners(s){
    const partners={};
    for(const id of Object.keys(s.partners??{})){
      if(partnerRegion(id)&&s.partners[id]&&typeof s.partners[id]==='object')partners[id]={rank:partnerRank(s,id)};
    }
    if(partnerRegion(s.recruit)&&!partners[s.recruit])partners[s.recruit]={rank:Math.min(2,count(s.allyRank))};
    s.partners=partners;
    if(!partners[s.recruit])s.recruit=Object.keys(partners)[0]??'';
    if(s.ally&&!ownsPartner(s,s.ally))s.ally='';
    s.allyRank=partners[s.ally]?.rank??partners[s.recruit]?.rank??0;
    const bonds={};
    for(const id of Object.keys(companions))if(ownsPartner(s,id)){s.partnerBond??={};bonds[id]=bondRecord(s,id);}
    s.partnerBond=bonds;
  }
  function sanitize(s,now){
    sanitizePartners(s);
    const roam={};
    for(const id of Object.keys(roamRegions)){
      const progress=roamProgress(s,id);
      if(progress.done.length||progress.recruited)roam[id]={tasks:progress.done,rewarded:progress.rewarded,
        milestones:progress.milestonesClaimed,recruited:progress.recruited};
    }
    s.roam=roam;
    s.roamBagAt=previewRoamBag(s,now).at;
    sanitizeDuties(s,now);
    s.towerChests=Array.isArray(s.towerChests)?[...new Set(s.towerChests.filter(n=>Number.isSafeInteger(n)&&n>0))]:[];
    if(towerClearedFloor(s)>0&&(!Number.isSafeInteger(s.towerTributeAt)||s.towerTributeAt<=0||s.towerTributeAt>now))
      s.towerTributeAt=now-tributeStep;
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
    const companionSetup=partners&&(Boolean(state.recruit)||Object.keys(state.partners??{}).length>0);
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
  function change(s,action,pick,now=Date.now()){
    switch(action){
      case 'selectLampPost':
        sanitizeDuties(s,now);
        requireState(activityStatus(s,'lampSupply',now)!=='locked'&&lampPosts.some(post=>post.id===pick),'无效的灯桩');
        s.lampDuty.post=pick;
        return;
      case 'selectGateStance':
        sanitizeDuties(s,now);
        requireState(activityStatus(s,'gatePatrol',now)==='available'&&gateStances.some(stance=>stance.id===pick),'无效的云关阵式');
        s.gateTrial.stance=pick;
        return;
      case 'settleLampSupply':
        sanitizeDuties(s,now);
        bondFromBattle(s);
        return settleLampSupply(s,pick,now);
      case 'settleGateTrial':
        sanitize(s,now);
        bondFromBattle(s);
        return settleGateTrial(s,pick,now);
      case 'claimMeritChest':{
        sanitizeDuties(s,now);
        const merit=s.dailyMerit;
        const chests=meritChests.filter(chest=>(pick?.threshold==null||chest.threshold===pick.threshold)&&
          merit.points>=chest.threshold&&!merit.claimed.includes(chest.threshold));
        requireState(chests.length,'没有可开启的功绩匣');
        return chests.map(chest=>{
          grantDutyReward(s,chest.reward,chest.coins,now);
          merit.claimed.push(chest.threshold);
          return chest.name+' · '+dutyRewardText(chest.reward,chest.coins);
        }).join('；');
      }
    }
    if(workshopActions.has(action))return workshop(s,action,pick,now);
    const has=k=>s.claimed.includes(k);
    switch(action){
      case 'claimTowerTribute':{
        const info=previewTowerTribute(s,now);
        requireState(info?.ticks>0,'镇塔供奉尚在凝聚，每 5 分钟结算一次');
        grantReward(s,info.reward);
        s.towerTributeAt=info.ticks===info.maxTicks?now:now-(now-s.towerTributeAt)%tributeStep;
        return '已领镇塔供奉 · '+rewardText(info.reward);
      }
      case 'claimTowerChest':{
        const m=nextTowerMilestone(s);
        requireState(m.ready,'尚未达成该层登塔秘匣条件');
        grantReward(s,m.reward);
        let gearText='';
        if(m.gearQuality){
          const slot=m.gearSlot==='robe'?'armor':m.gearSlot;
          const created=bagItem(s,slot,m.gearQuality);
          gearText='、'+gearQuality[m.gearQuality]+gearSlots[created.slot].name;
        }
        (s.towerChests??=[]).push(m.floor);
        return '开启第 '+m.floor+' 层镇塔秘匣 · '+rewardText(m.reward)+gearText;
      }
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
      case 'completeRoamTask':{
        const p=roamProgress(s,pick?.region),region=p.region;
        const spot=region?.spots.find(candidate=>candidate.id===pick?.spot);
        requireState(spot,'无效的游历任务');
        if(p.done.includes(spot.id))return s.workshopReceipt;
        s.roam??={};
        const tasks=[...p.done,spot.id];
        const record=s.roam[region.id]={tasks,rewarded:p.rewarded,milestones:p.milestonesClaimed,recruited:p.recruited};
        grantReward(s,spot.stepReward);
        s.workshopReceipt=spot.doneText+' · '+rewardText(spot.stepReward);
        if(tasks.length===region.spots.length&&!record.rewarded){
          record.rewarded=true;
          grantReward(s,region.reward);
          s.workshopReceipt=region.name+'游历圆满 · '+rewardText(region.reward);
        }
        return s.workshopReceipt;
      }
      case 'claimRoamMilestone':{
        const p=roamProgress(s,pick?.region);
        const chest=p.region?.milestones.find(chest=>chest.pct===pick?.pct);
        requireState(chest&&p.percent>=chest.pct,'尚未达到秘匣所需探秘进度');
        requireState(!p.milestonesClaimed.includes(chest.pct),'秘匣已经领取');
        s.roam[p.region.id].milestones=[...p.milestonesClaimed,chest.pct];
        grantReward(s,chest.reward);
        return s.workshopReceipt='访仙录 '+chest.pct+'% 秘匣 · '+rewardText(chest.reward);
      }
      case 'claimRoamBag':{
        const bag=previewRoamBag(s,now);
        requireState(bag.ticks>0,'云游拾遗仍在积攒');
        s.roamBagAt=bag.ticks===72?now:bag.at+bag.ticks*roamBagStep;
        grantReward(s,bag.reward);
        return s.workshopReceipt='云游拾遗 · '+rewardText(bag.reward);
      }
      case 'completeAffinity':{
        sanitizePartners(s);
        const region=partnerRegion(pick);
        requireState(region,'该同门没有驻留游历区域');
        const progress=roamProgress(s,region.id),npc=region.npcs[0];
        if(region.affinity?.mode==='world'){
          requireState(progress.affinityReady,'请先完成【'+region.affinity.name+'】结缘考验');
        }
        s.roam??={};
        const record=s.roam[region.id]={tasks:progress.done,rewarded:progress.rewarded,
          milestones:progress.milestonesClaimed,recruited:progress.recruited,affinityDone:true};
        if(!ownsPartner(s,pick)){
          s.partners[pick]={rank:0};(s.partnerBond??={})[pick]={bond:0};
          record.recruited=pick;
          s.recruit||=pick;
          s.ally=pick;s.allyRank=0;
          const gift={pages:1,cultivation:30};
          grantReward(s,gift);
          s.workshopReceipt='【'+region.affinity.name+'】结缘功成 · 免费结识'+npc.name+'并赠 '+rewardText(gift)+'！';
        }else{
          const record=bondRecord(s,pick);
          const gain=record.replay?0:addBond(s,pick,10);
          record.replay=1;
          s.workshopReceipt='重温【'+region.affinity.name+'】 · 与'+npc.name+'意气相投！'+(gain?' 情谊 +'+gain:'（今日情谊已得）');
        }
        return s.workshopReceipt;
      }
      case 'chatPartner':{
        requireState(ownsPartner(s,pick),'请先结识该同门');
        const record=bondRecord(s,pick);
        requireState(!record.chat,'今日已与这位同门雅叙过了');
        record.chat=1;
        const gain=addBond(s,pick,5);
        return s.workshopReceipt='雅叙闲谈 · 情谊 +'+gain;
      }
      case 'giftPartner':{
        requireState(ownsPartner(s,pick?.id),'请先结识该同门');
        const info=bondInfo(s,pick.id),record=bondRecord(s,pick.id);
        requireState(info.tier>=2,'情谊达「同门道友」后可赠礼');
        requireState(record.gifts<3,'今日赠礼已满 3 次');
        requireState(Object.hasOwn(bondGifts,pick.item),'无效的礼物');
        pay(s,pick.item,bondGifts[pick.item]);
        record.gifts++;
        const liked=bondLikes[pick.id]===pick.item;
        const gain=addBond(s,pick.id,liked?10:4);
        return s.workshopReceipt=(liked?'正合心意！':'收下了礼物。')+'情谊 +'+gain;
      }
      case 'claimBondKeepsake':{
        const info=bondInfo(s,pick);
        requireState(info.keepsakeReady,'情谊达「莫逆之交」后可领专属信物');
        const reward={tickets:1,starstone:3,cultivation:100};
        grantReward(s,reward);bondRecord(s,pick).keepsake=1;
        return s.workshopReceipt='专属信物 · '+rewardText(reward);
      }
      case 'claimBondTribute':{
        const info=bondInfo(s,pick);
        requireState(info.tributeReady,'情谊达「至交」后每日可领修为');
        grantReward(s,{cultivation:40});bondRecord(s,pick).tribute=1;
        return s.workshopReceipt='至交相赠 · 修为 +40';
      }
      case 'visitPartner':{
        sanitizePartners(s);
        const region=partnerRegion(pick);
        requireState(region,'该同门没有驻留游历区域');
        const progress=roamProgress(s,region.id);
        s.roam??={};
        s.roam[region.id]??={tasks:progress.done,rewarded:progress.rewarded,
          milestones:progress.milestonesClaimed,recruited:progress.recruited,affinityDone:progress.affinityDone};
        requireState(region.npcs.length===1&&region.npcs[0].id===pick&&
          (!s.roam[region.id].recruited||s.roam[region.id].recruited===pick),'每境仅可结识一位驻留同门');
        requireState(s.tickets>=1,'拜访帖不足（可通过游历新区域、历练塔秘匣、云关竞演或日常圆满功绩匣获取）');
        if(!ownsPartner(s,pick)){
          pay(s,'tickets',1);
          s.partners[pick]={rank:0};(s.partnerBond??={})[pick]={bond:0};
          s.roam[region.id].recruited=pick;
          s.recruit||=pick;
          s.ally=pick;s.allyRank=0;
          addBond(s,pick,20);
          s.workshopReceipt='持帖直结成功 · 与'+region.npcs[0].name+'结契同行！';
        }else{
          const rank=partnerRank(s,pick);
          requireState(rank<2,'该同门星级已臻三星圆满');
          requireState(rank===0||s.claimed.includes('innerEntered'),'晋升内门弟子后可继续拜访升至 3 星');
          requireState(rank===0||bondInfo(s,pick).tier>=3,'情谊达「相知同修」后可论道升至 3 星');
          pay(s,'tickets',1);
          s.partners[pick].rank=rank+1;
          s.allyRank=s.partners[s.ally]?.rank??s.partners[s.recruit]?.rank??0;
          const gain=addBond(s,pick,20);
          s.workshopReceipt='持帖叙话论道 · 晋升 '+(rank+2)+' 星！情谊 +'+gain;
        }
        return s.workshopReceipt;
      }
      case 'recruit':{
        sanitizePartners(s);
        const candidates=['blade','ward'].filter(id=>!ownsPartner(s,id));
        requireState(unlocks(s).partners&&(!s.recruit||pick!=null)&&candidates.length,'领取拜访帖后可首次招募同门');
        requireState(pick==null||candidates.includes(pick),'该同门不可在外院招募');
        pay(s,'tickets',1);
        const id=pick??candidates[crypto.getRandomValues(new Uint8Array(1))[0]%candidates.length];
        s.partners[id]={rank:0};(s.partnerBond??={})[id]={bond:0};
        const region=partnerRegion(id),progress=roamProgress(s,region.id);
        s.roam??={};
        s.roam[region.id]={tasks:progress.done,rewarded:progress.rewarded,milestones:progress.milestonesClaimed,recruited:id};
        s.recruit||=id;
        s.ally=id;s.allyRank=0;break;
      }
      case 'ally':
        requireState(pick===''||ownsPartner(s,pick),'请先结识该同门，再设置同行伙伴');
        s.ally=pick;s.allyRank=partnerRank(s,pick);break;
      case 'teach':{
        sanitizePartners(s);
        const target=pick??lessonTarget(s),cost=partnerLessonCost(s,target);
        requireState(unlocks(s).companionTraining&&cost>0,'伙伴当前无法继续指点');
        requireState(partnerRank(s,target)===0||bondInfo(s,target).tier>=3,'情谊达「相知同修」后可指点升至 3 星');
        pay(s,'pages',cost);
        s.partners[target].rank=partnerRank(s,target)+1;
        s.allyRank=s.partners[s.ally]?.rank??s.partners[s.recruit]?.rank??0;
        break;
      }
      case 'bead':
        requireState(has('stoneRoad'),'船工尚未交付定风珠');
        s.bead=pick===true;if(s.bead)s.mirrorEquipped=false;break;
      case 'mirror':
        requireState(has('mirrorReceived'),'尚未领取照隙镜');
        s.mirrorEquipped=pick===true;if(s.mirrorEquipped)s.bead=false;break;
      case 'chooseGate':
        requireState(unlocks(s).gate&&!s.gateRoute&&Object.hasOwn(gateRoutes,pick),'阵契只能交付一次');
        s.gateRoute=pick;
        if(s.gateTrial&&!s.activityStages?.includes('5-2'))s.gateTrial.stance=pick==='hidden'?'shield':'slam';
        if(pick==='hidden'&&s.ally==='adept')s.ally='';
        break;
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
      ally:unlocks(s).companionSetup?s.ally:'',allyRank:partnerRank(s,s.ally),allyBond:allyBondBonus(s)};
  }
  function addHerbBeastEncounter(parties){
    const {world,player,waves}=parties.idleCart;
    const beast=waves.flatMap(w=>w.members??[w]).find(m=>m.enemyModel==='金莲玉兔');
    parties.herbBoss={heading:'秘谷灵株',title:'拔剑夺株 · 护药灵兽',world,player,scene:'escortRoad',
      waves:[{...beast,enemyName:'护药灵兽 · 金莲玉兔',health:52,attack:10}]};
  }
  return {storeKey,initial,award,change,snapshot,unlocks,canStartPathTrial,companions,roamRegions,ownsPartner,partnerRank,partnerRegion,roamProgress,canVisitPartner,previewRoamBag,rewardText,partnerLessonCost,arts,paths,gateRoutes,learnedGateArt,erosion,runeCut,runeCost,mirrorStrength,meditation,realmInfo,breakthrough,swordCost,lessonCost,
    bondTiers,bondLikes,bondGifts,bondInfo,
    count,rank,title,sanitize,legacyPatrolShares,meditationText,meditationRate,
    gearSlots,gearQuality,spiritAffixes,gearBonus,bagItem,forgeCost,enhanceCost,refineCost,canPay,costText,spareGear,
    addHerbBeastEncounter,ensureTowerEncounters,towerChapters,towerChapterId,towerBossKind,towerMilestones,towerClearedFloor,previewTowerTribute,nextTowerMilestone,
    idleReceiptText:r=>rewardText({cultivation:r.cultivation,iron:r.iron,...(r.starstone?{starstone:r.starstone}:{}),...(r.seed_mist?{seed_mist:r.seed_mist}:{}),...(r.seed_dew?{seed_dew:r.seed_dew}:{})})+
      ' · 武学书 +'+r.books+' · 经验珠 +'+r.orbs,
    lampPosts,lampQuota,lampLevel,lampRemaining,lampReward,gateStances,gateDamageTiers,meritChests,meritReady,dutyRewardText,ensureDutyEncounters,
    activities,escortReward,activityStatus,finishActivity,claimActivity,rewardItems,rewardText,grantReward,
    rewardName,realmRewardKey,realmReward,realmRemaining,enterSecretRealm,settleRealmRun};
})();
