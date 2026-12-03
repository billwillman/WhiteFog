const realmFloors=[
  {name:'雷云外窟',rooms:4,mult:1},
  {name:'紫电中窟',rooms:5,mult:1.7},
  {name:'镇渊底窟',rooms:5,mult:2.6}
];
const realmGearSlots=['weapon','armor','ring','helm','boots','pendant'];
const realmRooms={
  peachTree:['千年灵桃树','绯霞暗香','恢复三成半气血，或采收灵种','#f396b3'],
  jadeSpring:['寒髓滴露池','青玉阵光','恢复四分之一气血，净化一项负面效果','#7ce8df'],
  treasure:['古修遗匣 · 雷脉晶簇','金芒微露','收取材料与灵种，有机会获得整件奇珍','#f3cb84'],
  cursedChest:['噬血古铜匣','金芒微露','以蚀脉瘴为代价换取高阶奇珍','#f3cb84'],
  combat:['妖兽石室','紫电低鸣','迎战镇守石室的妖兽','#c09afa'],
  hazard:['阴雷瘴窟','幽绿暗涌','触发阴雷，拾取伴生矿石','#9adfb0'],
  relic:['古修奇物秘坛','古意苍茫','从三件古修奇物中择一','#a0bfff'],
  earlyExtract:['残破归宗阵','青玉阵光','可将行囊全数带回宗门','#7ce8df'],
  boss:['守层首领','紫电低鸣','击败首领以开启归宗阵','#d6a9ff']
};

const MAX_BAG_SLOTS=8;
const realmRelics={
  thunderBox:['雷殛剑匣','紫电奇物','每施放 2 次武学召落雷，造成 45% 攻击雷伤，每层追加同等伤害。'],
  woodJade:['青木长生佩','生机奇物','进入新石室恢复 8% 最大气血，灵桃与寒髓治疗量 +40%。'],
  greedOrder:['贪狼夺宝令','凶煞奇物','每满 20 点雷威，武学伤害 +12%。开启古匣另得云髓与玄铁各一份。'],
  turtleArmor:['玄龟镇岳甲','镇守奇物','开战获得 35% 最大气血护盾。本趟首次致命伤免死并恢复 25% 气血。'],
  skyEye:['破妄天眼轮','洞彻奇物','看穿随后三处岔路，免疫阴雷瘴窟伤害和减益，并多获星纹石 ×2。'],
  windBoots:['归元疾风靴','神行奇物','武学冷却 −20%。强遁或战败时保留 65% 浮财。']
};
function realmThreat(threat){
  if(threat>=70)return {name:'天劫沸腾',materials:1.5,rare:2.2,enemy:1.38,color:'#ff6b6b'};
  if(threat>=35)return {name:'雷动',materials:1.25,rare:1.45,enemy:1.18,color:'#c084fc'};
  return {name:'幽寂',materials:1,rare:1,enemy:1,color:'#7ec8e3'};
}

function realmLootRows(bag){
  return [
    ...Object.entries(bag.stacks).map(([key,n])=>({key,type:key.startsWith('seed_')?'灵种':'材料',quality:key==='seed_zhi'?5:undefined,name:trainingRules.rewardName(trainingRules.realmRewardKey(key))+' ×'+n})),
    ...bag.items.map((item,index)=>({index,type:{gear:'装备',book:'秘籍',orb:'经验珠'}[item.kind],quality:item.quality??skillRules.books.get(item.id)?.quality,name:
      item.kind==='gear'?trainingRules.gearQuality[item.quality]+trainingRules.gearSlots[item.slot].name+' · '+trainingRules.gearSlots[item.slot].label:
      item.kind==='book'?'武学书 · '+skillRules.books.get(item.id)?.name:
      ['', '一品','二品','三品','四品','五品'][item.quality]+'武学经验珠'}))
  ];
}
function realmLootText(bag){return realmLootRows(bag).map(row=>row.name).join('、')||'无';}

function splitRealmLoot(bag,safe,retention=.4){
  if(safe)return {kept:bag,lost:{stacks:{},items:[]}};
  const kept={stacks:{},items:[]},lost={stacks:{},items:[]};
  const count=Math.round(bag.items.length*retention);
  // Evenly sample the acquisition order so keeping items does not favour either end.
  const indices=new Set(Array.from({length:count},(_,i)=>Math.floor((i+.5)*bag.items.length/count)));
  bag.items.forEach((item,i)=>(indices.has(i)?kept:lost).items.push(item));
  const stacks=Object.entries(bag.stacks);
  const primary=['marrow','iron','starstone','sand'].find(key=>bag.stacks[key])??stacks[0]?.[0];
  const minimum=primary&&!kept.items.length&&stacks.every(([,n])=>Math.floor(n*retention)===0);
  for(const [key,n] of stacks){
    const retain=minimum&&key===primary?1:Math.floor(n*retention);
    if(retain)kept.stacks[key]=retain;
    if(n>retain)lost.stacks[key]=n-retain;
  }
  return {kept,lost};
}

function makeSecretRealm({hero,ally,send,fog,combat,clearCombat,healFloat,finish,project,books,orbQualities}){
  const bag={stacks:{},items:[]}, relics={},sight={remaining:0},debuffs=new Set();
  const status={floor:0,step:1,phase:'ready',threat:0,chestOpened:null,room:null,center:[0,0],view:[0,0],forks:[],previous:null};
  const element=(tag,cls,label)=>{
    const node=document.createElement(tag);
    node.className=cls;if(label)node.textContent=label;return node;
  };
  const ui=element('section','realm-ui'),hud=element('header','realm-hud'),position=element('strong','realm-position');
  const hp=element('span','realm-hp'),effects=element('div','realm-effects'),drawer=element('aside','realm-drawer');
  const choices=element('div','realm-choices'),notice=element('output','realm-toast');
  const dialog=element('dialog','realm-confirm'),list=element('ul','realm-loot');
  const button=(label,action,cls='')=>{
    const node=element('button',cls,label);node.type='button';node.onclick=action;return node;
  };
  const toggleBag=()=>{if(status.phase!=='done')drawer.hidden=!drawer.hidden;};
  const contents=button('乾坤袋 · 0/8 槽',toggleBag,'realm-bag'),summary=element('div','realm-location');
  contents.setAttribute('aria-keyshortcuts','K');
  const threatMeter=element('div','realm-threat'),threatLabel=element('span','realm-threat-label');
  const threatFill=element('progress','realm-threat-fill');
  threatFill.max=100;threatFill.setAttribute('aria-label','雷威惊扰度');
  threatMeter.append(threatLabel,threatFill);
  summary.append(position,hp);hud.append(summary,contents,threatMeter,effects);
  const tag=button('',()=>tagAction?.(),'realm-prop-tag'),jackpot=element('output','realm-jackpot');
  const swap=element('dialog','realm-confirm realm-swap');
  const retreatText=element('p');
  let tagAction,openingUntil=null,jackpotTimer;
  tag.hidden=jackpot.hidden=true;
  drawer.append(element('h2','','乾坤袋'),button('收起',toggleBag,'realm-close'),list,
    element('p','','踏归宗阵可带回全部浮财。'));
  dialog.append(element('h2','','强遁出窟'),retreatText,
    button('继续探索',()=>dialog.close()),button('确认强退',()=>settle(false),'realm-primary'));
  ui.append(hud,choices,drawer,notice,tag,jackpot,dialog,swap);document.body.append(ui);
  drawer.hidden=ui.hidden=true;
  document.addEventListener('keydown',event=>{
    if(!event.repeat&&event.key.toLowerCase()==='k')toggleBag();
  });
  const retreat=()=>{if(status.phase==='done'||dialog.open||swap.open||openingUntil!==null)return;retreatText.textContent='强遁将遗失 '+(relics.windBoots?35:60)+'% 浮财，确定强退？';dialog.showModal();};
  let move,toastUntil=0,clock=0;
  const floor=()=>realmFloors[status.floor];
  const pick=list=>list[Math.floor(Math.random()*list.length)];
  function changeThreat(delta){status.threat=Math.max(0,Math.min(100,status.threat+delta));}
  function slotContent(node,row){
    if(!row){node.textContent='空槽';node.dataset.empty='';return node;}
    if(row.quality)node.dataset.quality=row.quality;
    node.append(element('small','',row.type),element('span','',row.name));
    return node;
  }
  function refreshBag(){
    const rows=realmLootRows(bag);
    contents.textContent='乾坤袋 · '+rows.length+'/'+MAX_BAG_SLOTS+' 槽';
    list.replaceChildren(...Array.from({length:MAX_BAG_SLOTS},(_,i)=>slotContent(element('li',''),rows[i])));
  }
  function flyToBag(row){
    const rect=ui.getBoundingClientRect(),target=contents.getBoundingClientRect();
    const [x,y]=project([status.center[0],1.2,status.center[1]+2.5]);
    const startX=rect.width*(Math.abs(x)<=1?(1+x)/2:.5);
    const startY=rect.height*(Math.abs(y)<=1?(1-y)/2:.44);
    const dx=target.left+target.width/2-rect.left-startX,dy=target.top+target.height/2-rect.top-startY;
    for(let i=0;i<5;i++){
      const chip=element('span','realm-loot-chip',i===2?row.type:'✦');
      chip.style.left=startX+'px';chip.style.top=startY+'px';
      ui.append(chip);
      const arc=(i-2)*17;
      const motion=chip.animate([
        {transform:'translate(-50%,-50%) scale(.5)',opacity:0},
        {transform:'translate('+(.34*dx+arc)+'px,'+(.32*dy-44)+'px) scale(1.2)',opacity:1,offset:.43},
        {transform:'translate('+dx+'px,'+dy+'px) scale(.22)',opacity:0}
      ],{duration:510+i*23,easing:'ease-in-out'});
      motion.onfinish=()=>{chip.remove();if(i===4)contents.animate([{boxShadow:'0 0 20px 4px #ffd272'},{boxShadow:'none'}],420);};
    }
  }
  function showJackpot(row){
    jackpot.textContent='✦ 传世奇珍出世 ✦ · '+row.name;
    jackpot.hidden=false;clearTimeout(jackpotTimer);
    jackpot.getAnimations().forEach(animation=>animation.cancel());
    jackpot.animate([{opacity:0,scale:.94},{opacity:1,scale:1,offset:.12},{opacity:1,offset:.75},{opacity:0}],2800);
    jackpotTimer=setTimeout(()=>{jackpot.hidden=true;},2780);
  }
  function updateBag(stacks,items=[],label='收入行囊',done=next){
    const pendingLoot=[
      ...Object.entries(stacks).filter(([,n])=>n>0).map(([key,n])=>({key,n})),
      ...items.map(item=>({item}))
    ];
    let flew=false;
    const acquired={stacks:{},items:[]};
    function accept({key,n,item}){
      if(key){bag.stacks[key]=(bag.stacks[key]??0)+n;acquired.stacks[key]=n;}
      else{bag.items.push(item);acquired.items.push(item);}
      refreshBag();
      const row=realmLootRows({stacks:key?{[key]:n}:{},items:item?[item]:[]})[0];
      if(!flew){flyToBag(row);flew=true;}
      if(row.quality>=4)showJackpot(row);
    }
    function process(){
      while(pendingLoot.length){
        const incoming=pendingLoot.shift(),rows=realmLootRows(bag);
        if(rows.length<MAX_BAG_SLOTS||Object.hasOwn(bag.stacks,incoming.key)){accept(incoming);continue;}
        const grant={stacks:incoming.key?{[incoming.key]:incoming.n}:{},items:incoming.item?[incoming.item]:[]};
        const pickSlot=row=>{
          if(row){
            if(row.key)delete bag.stacks[row.key];else bag.items.splice(row.index,1);
            accept(incoming);
          }
          swap.close();process();
        };
        swap.replaceChildren(element('h2','','乾坤袋已满 · 择物置换'),
          element('p','','将 '+realmLootText(grant)+' 换入哪一格？'),
          element('div','realm-loot realm-swap-grid'),button('放弃此物',()=>pickSlot(null)));
        swap.querySelector('.realm-swap-grid').append(...rows.map(row=>slotContent(button('',()=>pickSlot(row)),row)));
        swap.showModal();return;
      }
      if(realmLootRows(acquired).length)toast(label+' · '+realmLootText(acquired));
      done();
    }
    process();
  }
  swap.addEventListener('cancel',event=>event.preventDefault());
  function toast(text){notice.textContent=text;notice.hidden=false;toastUntil=clock+3.4;}
  function setPhase(phase){
    status.phase=phase;ui.dataset.phase=phase;choices.replaceChildren();tag.hidden=true;tagAction=null;
    send({kind:'realmPhase',combat:phase==='combat'});
  }
  function settle(safe,grand=false){
    if(status.phase==='done')return;
    setPhase('done');ui.hidden=true;
    if(dialog.open)dialog.close();
    if(swap.open)swap.close();
    const receipt={kind:'realmEnd',safe,grand,...splitRealmLoot(bag,safe,relics.windBoots?.65:.4)};
    send(receipt);finish(receipt);
  }
  function heal(fraction){
    for(const actor of [hero,ally].filter(Boolean)){
      const previous=actor.stats.chp;
      actor.stats.chp=Math.min(actor.maxHp,Math.max(0,previous)+actor.maxHp*fraction);
      actor.deathAt=null;
      if(actor.stats.chp>previous)healFloat(actor,actor.stats.chp-previous);
    }
  }
  function rareLoot(chance){
    if(Math.random()>=chance*realmThreat(status.threat).rare)return [];
    const quality=pick(status.floor===0?[2,2,3,3,4]:status.floor===1?[3,3,3,3,4,4,5]:[3,4,4,5]);
    const id=pick(books.filter(id=>skillRules.books.get(id).quality===quality));
    const orb={kind:'orb',quality:Math.max(...orbQualities.filter(grade=>grade<=quality))};
    return [pick([{kind:'gear',slot:pick(realmGearSlots),quality},
      id?{kind:'book',id}:orb,orb])];
  }
  const scaled=reward=>Object.fromEntries(Object.entries(reward).map(([key,n])=>[key,Math.max(1,Math.round(n*floor().mult*realmThreat(status.threat).materials))]));
  function treasure(cursed){
    changeThreat(cursed?24:12);
    const seeds=['seed_dew','seed_crimson','seed_lotus'];
    const key=status.floor===2&&Math.random()<.35*realmThreat(status.threat).rare?'seed_zhi':seeds[status.floor];
    status.chestOpened=clock;
    for(const node of choices.querySelectorAll('button'))node.disabled=true;
    tag.disabled=true;
    const bonus=relics.greedOrder?1:0;
    const drops=scaled({marrow:cursed?5:3,iron:3,starstone:cursed?4:1,sand:2,[key]:cursed?3:2});
    drops.marrow+=bonus;drops.iron+=bonus;
    updateBag(drops,rareLoot(cursed?.85:.38),'收入行囊',()=>{
      openingUntil=status.chestOpened+.65;
    });
  }
  function crossroad(){
    setPhase('fork');
    const boss=status.step===floor().rooms;
    const count=boss?1:Math.random()<.58?3:2;
    const pool=['peachTree','jadeSpring','treasure','cursedChest','combat','combat','hazard','relic','relic'];
    const early=status.floor===1&&status.step===3;
    if(early&&Math.random()<.55)pool.splice(Math.floor(Math.random()*count),1,'earlyExtract');
    const clear=sight.remaining>0;
    if(clear)sight.remaining--;
    status.forks=Array.from({length:count},(_,i)=>{
      const [x,z]=status.center,dx=count===1?0:count===2?[-3.6,3.6][i]:[-3.8,0,3.8][i];
      const index=early&&pool.indexOf('earlyExtract')>=0&&i===0?pool.indexOf('earlyExtract'):Math.floor(Math.random()*pool.length);
      const kind=boss?'boss':pool.splice(index,1)[0];
      const [title,omen,effect,tint]=realmRooms[kind];
      const display=!clear&&['treasure','cursedChest','hazard'].includes(kind)&&Math.random()<.25?
        (kind==='hazard'?'treasure':'hazard'):kind;
      const marker={kind,x:x+dx,z:z+6.8,tint:realmRooms[display][3]};
      const direction=count===1?'前方':dx<0?'左岔':dx>0?'右岔':'中岔';
      const name=boss?(status.floor===2?'雷云霸主':'守层首领'):title;
      const node=button(direction+' · '+(clear?'【天眼看穿】'+name:realmRooms[display][1]),()=>travel(marker),'realm-fork');
      if(clear){
        const grade=['treasure','cursedChest','combat','boss'].includes(kind)
          ?' · '+['最高四品','最高五品','最高五品'][status.floor]:'';
        node.append(element('small','',effect+grade));
      }
      node.style.setProperty('--omen',marker.tint);
      marker.node=node;choices.append(node);
      fog.set(marker,clear?2:1,clear?3.3:4.2);
      return marker;
    });
  }
  function openChamber([x,z],immediate=false){
    status.chamber={x,z:z-3.5,x2:x,z2:z+1.8};
    fog.set(status.chamber,2,2.95,immediate);
  }
  function travel(marker,descend=false){
    const from=[...status.center];
    const previous=status.forks;
    status.previous={center:from,forks:previous,room:descend?'guardian':status.room,chestOpened:status.chestOpened};
    status.travelProgress=0;
    status.forks=[];
    for(const fork of previous)fog.set(fork,fork===marker?2:0,fork===marker?2.8:undefined);
    fog.set(status.chamber,0);
    const to=[marker.x,marker.z+6];
    openChamber(to);
    setPhase('moving');
    const heading=[to[0]-hero.position[0],0,to[1]-4-hero.position[2]];
    const distance=Math.hypot(...heading);
    hero.forward=heading.map(value=>value/distance);
    if(ally)ally.forward=hero.forward;
    move={from,to,start:[...hero.position],age:0,kind:marker.kind,descend,gate:descend?null:marker};
  }
  function menu(title,description,options){
    choices.append(element('h2','',title),element('p','',description),
      ...options.map(([label,action,primary])=>button(label,()=>{if(status.phase!=='done')action();},primary?'realm-primary':'')));
    const primary=choices.querySelector('.realm-primary')??choices.querySelector('button');
    tag.disabled=false;tag.hidden=false;tag.textContent='✦ '+primary.textContent.split(' · ')[0];
    tagAction=()=>options.length===1?primary.click():primary.focus();
  }
  function next(){status.step++;crossroad();}
  function chooseRelic(title,done){
    const available=Object.keys(realmRelics).filter(key=>key==='thunderBox'||!relics[key]);
    const offers=[];
    while(offers.length<3&&available.length)offers.push(available.splice(Math.floor(Math.random()*available.length),1)[0]);
    if(!offers.length){done();return;}
    setPhase('event');
    choices.append(element('h2','',title));
    for(const key of offers){
      const [name,type,description]=realmRelics[key];
      const card=button('',()=>{
        relics[key]=(relics[key]??0)+1;
        if(key==='skyEye')sight.remaining+=3;
        toast(name+' · 已获得');done();
      },'realm-relic-card');
      card.append(element('small','',type),element('strong','',name),element('span','',description));
      choices.append(card);
    }
    tag.textContent='✦ 参悟奇物';tag.hidden=false;tag.disabled=false;
    tagAction=()=>choices.querySelector('button').focus();
  }
  function arrive(kind){
    status.room=kind;status.chestOpened=null;
    if(relics.woodJade)heal(.08);
    if(kind==='combat'||kind==='boss'){
      setPhase('combat');combat(kind,status.floor,status.center,relics,debuffs);return;
    }
    setPhase('event');
    const healing=relics.woodJade?1.4:1;
    const [title,,description]=realmRooms[kind];
    if(kind==='peachTree'){
      menu(title,description,[
        ['摘食仙桃 · 恢复 '+Math.round(35*healing)+'% 气血',()=>{heal(.35*healing);next();}],
        ['采收仙桃灵核',()=>updateBag(scaled({[['seed_crimson','seed_lotus','seed_zhi'][status.floor]]:status.floor===2?pick([1,2]):2}))]
      ]);
    }else if(kind==='jadeSpring'){
      menu(title,description,[
        ['俯饮寒髓 · 恢复 '+Math.round(25*healing)+'% 气血',()=>{
          heal(.25*healing);
          const negative=debuffs.values().next().value;
          if(negative){debuffs.delete(negative);toast('寒髓滴露 · 瘴气已净');next();}
          else updateBag(scaled({[pick(['sand','marrow'])]:2}));
        }],
        ['寒泉镇雷 · 雷威 −25',()=>{changeThreat(-25);next();}]
      ]);
    }else if(kind==='treasure'){
      menu(title,description,[['开启古匣',()=>treasure(false),true]]);
    }else if(kind==='cursedChest'){
      menu(title,'蚀脉瘴 · 防御 −20%，每场开战失去当前气血 10%。',[
        ['以血破禁',()=>{debuffs.add('curse');treasure(true);}],['谨慎绕行',next]
      ]);
    }else if(kind==='earlyExtract'){
      menu(title,description,[['踏归宗阵 · 携宝撤离（100% 带出）',()=>settle(true),true],['继续深入',next]]);
    }else if(kind==='relic'){
      chooseRelic('古修奇物 · 三选一',next);
    }else if(kind==='hazard'){
      menu(title,description,[['穿过瘴窟',()=>{
        const rewards=scaled({[pick(['iron','starstone'])]:3});
        if(relics.skyEye){
          rewards.starstone=(rewards.starstone??0)+2;
          updateBag(rewards,[],'破妄天眼 · 阴雷已消');return;
        }
        const paralysis=Math.random()<.5;
        if(paralysis)debuffs.add('paralysis');
        else hero.stats.chp=Math.max(1,hero.stats.chp-.12*hero.maxHp);
        updateBag(rewards,[],paralysis?'雷震麻痹 · 冷却 +20%':'阴雷灼伤 · 最大气血 −12%');
      }]]);
    }
  }
  function guardian(){
    setPhase('guardian');
    menu('归宗阵已开启','可携宝归宗，或沿镇渊石阶继续深入。',[
      ['踏归宗阵 · 携宝撤离（100% 带出）',()=>settle(true),true],
      ['深入下一层（掉落提升至 '+realmFloors[status.floor+1].mult+'×）',()=>travel({
        x:status.center[0]+2,z:status.center[1]+8,kind:null
      },true)]
    ]);
  }
  function win(){
    if(status.phase!=='combat')return;
    clearCombat();
    changeThreat(15);
    const boss=status.room==='boss';
    setPhase('reward');
    if(boss&&status.floor===2){
      updateBag(scaled({marrow:25,iron:5,starstone:15,sand:2,seed_zhi:3}),
        [...rareLoot(.65),{kind:'gear',slot:pick(realmGearSlots),quality:5}],'镇渊秘藏',()=>{
          openingUntil=clock+1.15;
        });
      return;
    }
    updateBag(scaled(boss?{marrow:5,iron:5,starstone:3,sand:2}:{marrow:2,iron:3,starstone:1}),
      rareLoot(boss?.65:.15),'收入行囊',boss?()=>{
        status.room='relic';chooseRelic('镇层奇物 · 三选一',guardian);
      }:next);
  }
  function begin(){
    if(status.phase!=='ready')return;
    openChamber(status.center,true);
    fog.follow(hero.position[0],hero.position[2],ally?.stats.chp>0);
    refreshBag();
    ui.hidden=false;crossroad();
  }
  function advance(dt,time){
    clock=time;notice.hidden=time>=toastUntil;
    if(openingUntil!==null&&time>=openingUntil){
      openingUntil=null;
      if(status.phase==='reward')settle(true,true);else next();
    }
    if(hero.stats.chp<=0){settle(false);return;}
    if(!move){
      fog.follow(hero.position[0],hero.position[2],ally?.stats.chp>0);
      return;
    }
    move.age+=dt;
    const t=Math.min(1,move.age/1.8),weight=t*t*(3-2*t);
    status.travelProgress=t;
    const [x,z]=move.to;
    const position=[move.start[0]+(x-move.start[0])*weight,0,move.start[2]+(z-4-move.start[2])*weight];
    hero.realmStride=Math.hypot(position[0]-move.start[0],position[2]-move.start[2]);
    hero.position=position;
    if(ally){ally.realmStride=hero.realmStride;ally.position=[position[0]-1.35,0,position[2]-.6];}
    status.view=move.from.map((p,i)=>p+(move.to[i]-p)*weight);
    fog.follow(position[0],position[2],ally?.stats.chp>0);
    if(t>.78&&move.gate){fog.set(move.gate,0);move.gate=null;}
    if(t<1)return;
    status.center=move.to;
    hero.realmStride=null;hero.forward=[0,0,1];
    if(ally){ally.realmStride=null;ally.forward=[0,0,1];}
    const {kind,descend}=move;move=null;
    if(descend){
      changeThreat(15);if(relics.woodJade)heal(.08);
      status.floor++;status.step=1;status.room=null;status.chestOpened=null;
      toast(floor().name+' · 掉落 '+floor().mult+'×');
      crossroad();
    }
    else arrive(kind);
  }
  function layout(){
    if(ui.hidden)return;
    position.textContent='第 '+(status.floor+1)+'/3 层 · 节点 '+status.step+'/'+floor().rooms;
    position.title=floor().name;
    hp.textContent='气血 '+Math.ceil(hero.stats.chp)+'/'+hero.maxHp;
    const tier=realmThreat(status.threat);
    threatLabel.textContent='雷威 · '+tier.name+' ('+status.threat+'/100 · 奇珍 '+tier.rare.toFixed(tier.rare===1?1:tier.rare===2.2?1:2)+'×)';
    threatFill.value=status.threat;threatFill.style.setProperty('--threat',tier.color);
    const pills=Object.entries(relics).map(([key,n])=>realmRelics[key][0]+(n>1?' ×'+n:''));
    if(sight.remaining)pills.push('看穿余 '+sight.remaining+' 次');
    if(debuffs.has('curse'))pills.push('蚀脉瘴');
    if(debuffs.has('paralysis'))pills.push('雷震麻痹');
    const signature=pills.join('|');
    if(effects.dataset.pills!==signature){
      effects.dataset.pills=signature;
      effects.replaceChildren(...pills.map(label=>element('span','',label)));
    }
    if(!tag.hidden){
      const [x,y]=project([status.center[0],1.85,status.center[1]+2.5]);
      tag.style.left=Math.max(18,Math.min(82,50+50*x))+'%';
      tag.style.top=Math.max(21,Math.min(58,50-50*y))+'%';
    }
    for(const fork of status.forks){
      const [x,y]=project([fork.x,2.6,fork.z]);
      fork.node.style.left=Math.max(17,Math.min(83,50+50*x))+'%';
      fork.node.style.top=Math.max(13,Math.min(64,50-50*y))+'%';
    }
  }
  return {status,relics,debuffs,begin,advance,layout,win,settle,retreat,toggleBag,get paused(){return dialog.open||swap.open;}};
}
