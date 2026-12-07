// Choose the exported runtime by skill ID when preparing an encounter.
const sourceMoves = {
  entry: {name:'基础剑法', id:21020, seconds:1.5},
  shaoyang: {name:'少阳指',id:22020,seconds:1.5},
  baihong: {name:'白虹剑',id:22030,seconds:1.5},
  pierce: {name:'破空剑法', id:25090, seconds:2.1},
  rain: {name:'流星剑雨', id:25120, seconds:2.3},
  boss: {name:'玄铁剑法-下', id:102412, seconds:2.633}
};
const sourceEncounters = {
  skills: {slots:['entry','pierce','rain',null,null,'boss'], casts:[[.6,'entry'],[3.7,'pierce'],[7.1,'rain'],[10.8,'boss']], period:14.5}
};
function makeBattleEntry(art,onPracticeTrial,onProgressionJump) {
  const byId = id => document.getElementById(id);
  const scene=byId('battle-entry'),canvas=byId('battle-role'),bar=byId('battle-bar');
  const label=byId('battle-skill'),result=byId('battle-result');
  const realmReceipt=document.createElement('div');
  realmReceipt.className='realm-receipt';realmReceipt.hidden=true;
  result.insertBefore(realmReceipt,byId('battle-return'));
  const controls=byId('battle-controls'),auto=byId('battle-auto');
  let raf=0,mode,plan,age=0,last=null,castIndex=0,active=null,victory=false;
  let previewAutomatic=true, readyAt=0, party=null, nextAutoPoll=0, pendingCastUntil=0;
  const skillCastGap=.22;
  const cooldowns=new Map(),feedback=byId('battle-feedback'),escortStatus=byId('escort-status');
  const challenge=byId('battle-next'),speedButton=byId('battle-speed');
  let battleSpeed=1,autoNextTimer=0;
  const autoNextLabel=document.createElement('label'),autoNext=document.createElement('input');
  const autoNextText=document.createElement('span');
  autoNextLabel.className='battle-auto-next';autoNextLabel.hidden=true;
  autoNext.type='checkbox';autoNextText.textContent='连战自动下一层';
  autoNextLabel.append(autoNext,autoNextText);
  result.insertBefore(autoNextLabel,byId('battle-return'));
  function clearAutoNext(){
    clearInterval(autoNextTimer);autoNextTimer=0;
    autoNextLabel.hidden=true;autoNext.onchange=null;
  }
  for(const button of [byId('battle-return'),byId('battle-map'),challenge])
    button.addEventListener('click',clearAutoNext,true);
  function offerAutoNext(nextLabel,key,seconds,version){
    autoNext.checked=localStorage.getItem(key)!=='0';
    autoNextLabel.hidden=false;
    const restart=()=>{
      clearInterval(autoNextTimer);autoNextTimer=0;
      setChallengeLabel(nextLabel);
      if(!autoNext.checked)return;
      let left=seconds;
      setChallengeLabel(nextLabel+' ('+left+'s)');
      autoNextTimer=setInterval(()=>{
        if(result.hidden||scene.hidden||version!==requestVersion){clearAutoNext();return;}
        setChallengeLabel(nextLabel+' ('+--left+'s)');
        if(!left)challenge.click();
      },1000);
    };
    autoNext.onchange=()=>{
      localStorage.setItem(key,autoNext.checked?'1':'0');
      restart();
    };
    restart();
  }
  let realmCombat=false,realmToken,saveRealm;
  function bindRealm(token,save){realmToken=token;saveRealm=save;}
  function retreatRealm(){
    if(mode!=='thunderGlen'||victory)return false;
    input('realmRetreat');return true;
  }
  function setSpeed(rate){
    battleSpeed=rate;speedButton.textContent=rate+'×';
    speedButton.setAttribute('aria-pressed',String(rate===2));
  }
  speedButton.onclick=()=>{setSpeed(battleSpeed===1?2:1);input('speed');};
  let feedbackUntil=0,onResult,lastEndPayload,requestVersion=0;
  const damageBySkill=new Map(),report=scene.querySelector('.duel-report');
  function keyForMove(id){
    const found=Object.keys(sourceMoves).find(k=>sourceMoves[k].id===id);
    if(found)return found;
    const key=String(id);
    sourceMoves[key]={id,name:skillRules.combat.get(id)?.name||key,seconds:1.5};
    return key;
  }
  const trainingReport=byId('training-report'),trainingEvents=new Map();
  const loseAdvice=result.querySelector('.lose-advice'),loseJumps=result.querySelector('.lose-jumps');
  let remainingShield=0,currentWave=0,canTrain=false;
  function showDiagnosis(total){
    const escortLost=trainingEvents.has('cargoLost'),escortTimedOut=trainingEvents.has('escortTimeout');
    const timedOut=escortTimedOut||trainingEvents.has('gateClosed');
    const shielded=remainingShield>0;
    const support=escortLost||(party.waves[currentWave]?.flock&&!trainingEvents.has('intercept'));
    loseAdvice.textContent=escortLost?'护送目标已失守，先补足同行护持与拦截。':
      shielded?'敌方云盾尚有余量，照隙镜与破盾武学可加快破盾。':
      timedOut?(escortTimedOut?'护送时间已到，可合书升重来提高输出。':'未能在合阵前取胜，可合书升重来提高输出。'):
      !total?'本场尚未打出武学伤害，先装配可出战功法。':
      support?'雾鸢俯冲频繁，指点同行可分担战场压力。':
      '主角气血耗尽，可破境温养提升气血与攻击。';
    const martial=['compose','前往功法 · 合书升重'],cultivate=['training','前往修行 · 破境温养'],
      companions=['partners','前往宗门 · 指点同行'];
    const growth=canTrain?cultivate:companions;
    const jumps=support?[companions,martial]:shielded||!total||timedOut||!canTrain?[martial,growth]:[growth,martial];
    loseJumps.replaceChildren(...jumps.map(([destination,label])=>{
      const button=document.createElement('button');
      button.type='button';button.textContent=label;button.onclick=()=>onProgressionJump(destination);
      return button;
    }));
  }
  function setChallengeLabel(text='挑战下一关'){
    challenge.lastChild.nodeValue=text;
  }
  async function finishRealm({safe,kept,lost,grand,retention}){
    if(victory)return;
    victory=true;feedback.hidden=speedButton.hidden=controls.hidden=true;board.close();
    scene.classList.add('settled');
    result.dataset.outcome=safe?'win':'lose';
    result.querySelector('h2').textContent=safe?'满载归宗':'雷雾强遁';
    const returnButton=byId('battle-return'),version=requestVersion;
    realmReceipt.textContent='正在登记行囊…';realmReceipt.hidden=result.hidden=false;
    returnButton.disabled=true;
    const summary=document.createElement('p');
    summary.className='realm-receipt-summary';
    const pct=Math.round((retention??0.4)*100);
    summary.textContent=safe?(grand?'镇渊秘藏 · 全数带出':'行囊全数带出'):'遗失 '+(100-pct)+'% · 保底抢回 '+pct+'%';
    function section(title,bag){
      const block=document.createElement('section'),heading=document.createElement('h3'),list=document.createElement('ul');
      heading.textContent=title;
      const rows=realmLootRows(bag);
      for(const {name,quality,icon,countText} of rows.length?rows:[{name:'无'}]){
        const li=document.createElement('li'),caption=document.createElement('span');
        if(icon){
          const image=document.createElement('img');image.src=icon;image.alt='';li.append(image);
        }
        caption.textContent=name+(countText?' '+countText:'');li.append(caption);
        if(quality)li.dataset.quality=quality;
        list.append(li);
      }
      block.append(heading,list);return block;
    }
    try{
      await saveRealm({...kept,token:realmToken});
      if(version!==requestVersion)return;
      realmReceipt.replaceChildren(summary,section(safe?'带出行囊':'抢回行囊（'+pct+'%）',kept));
      if(!safe)realmReceipt.append(section('遗落雷窟',lost));
    }catch(error){
      if(version!==requestVersion)return;
      returnButton.disabled=false;
      const msg=document.createElement('p');
      msg.className='realm-receipt-error';
      msg.textContent='行囊登记失败 · '+error.message;
      const retry=document.createElement('button');
      retry.type='button';retry.className='realm-retry';retry.textContent='重试登记';
      retry.onclick=()=>{
        if(retry.disabled)return;
        retry.disabled=true;
        victory=false;
        return finishRealm({safe,kept,lost,grand,retention});
      };
      realmReceipt.replaceChildren(msg,retry);
      retry.focus({preventScroll:true});return;
    }
    returnButton.disabled=false;
    returnButton.focus({preventScroll:true});
  }
  async function finishBattle(won){
    if(!party||victory)return;
    victory=true;feedback.hidden=true;speedButton.hidden=true;board.close();controls.hidden=true;result.hidden=false;
    result.querySelector('h2').textContent=won?'胜利':'失败';
    result.dataset.outcome=won?'win':'lose';
    if(!challenge.hidden){
      if(won)result.insertBefore(challenge,byId('battle-return'));
      else challenge.hidden=true;
    }
    scene.classList.add('settled');
    const details=byId('duel-damage'),rows=details.querySelector('ol');
    const hits=[...damageBySkill].sort((a,b)=>b[1]-a[1]);
    const total=hits.reduce((sum,[,value])=>sum+value,0);
    const totalDamage=Math.round(Math.max(total,lastEndPayload?.trialDamage??0));
    details.open=false;details.classList.toggle('empty',!hits.length);rows.replaceChildren();
    for(const [id,value] of hits){
      const row=document.createElement('li'),name=document.createElement('span'),track=document.createElement('span'),fill=document.createElement('i'),amount=document.createElement('span');
      name.textContent=sourceMoves[keyForMove(id)].name;track.className='damage-track';fill.style.width=(100*value/total)+'%';track.append(fill);
      amount.textContent=Math.round(value)+' · '+Math.round(100*value/total)+'%';row.append(name,track,amount);rows.append(row);
    }
    details.querySelector('.damage-total').textContent=String(totalDamage);
    details.querySelector('.damage-share').textContent=total?'100%':'0%';
    details.querySelector('summary i').style.width=total?'100%':'0';
    details.querySelector('summary').setAttribute('aria-label',(party.damageTrial?'竞演伤害 ':'武学伤害 ')+totalDamage+(hits.length?'，查看各功法伤害':''));
    details.querySelector('summary').setAttribute('aria-disabled',String(!hits.length));
    details.querySelector('summary').tabIndex=hits.length?0:-1;
    const returnButton=byId('battle-return'),mapButton=byId('battle-map'),version=requestVersion;
    if(mode==='pathTrial')returnButton.textContent=won?'出发送药':'返回剑坪试修';
    let reward;
    try{
      reward=onResult?.(won,{totalDamage,escortHp:lastEndPayload?.escortHp,escortMaxHp:lastEndPayload?.escortMaxHp});
      if(reward?.then){
        returnButton.disabled=mapButton.disabled=challenge.disabled=true;
        trainingReport.textContent='正在登记结算…';
        trainingReport.hidden=report.hidden=false;
        reward=await reward;
      }
    }catch(error){reward='结算未保存 · '+error.message;}
    if(version!==requestVersion)return;
    returnButton.disabled=mapButton.disabled=challenge.disabled=false;
    if(reward&&typeof reward==='object'){
      const {nextLabel,onNext,autoNextSeconds,autoNextKey}=reward;
      reward=reward.reward;
      if(won&&onNext){
        setChallengeLabel(nextLabel);
        challenge.onclick=onNext;
        result.insertBefore(challenge,returnButton);
        challenge.hidden=false;
        if(autoNextKey&&autoNextSeconds>0)offerAutoNext(nextLabel,autoNextKey,autoNextSeconds,version);
      }
    }
    trainingReport.textContent=[reward,...trainingEvents.values()].filter(Boolean).join('\n');
    trainingReport.hidden=!trainingReport.textContent;
    if(!won&&!party.damageTrial)showDiagnosis(total);
    report.hidden=false;
    returnButton.focus({preventScroll:true});
  }
  byId('duel-damage').querySelector('summary').addEventListener('click',event=>{
    if(!damageBySkill.size)event.preventDefault();
  });
  challenge.querySelector('img').src=art.ui.worldcombat_btn_combat;
  auto.style.backgroundImage='url('+art.ui.worldcombat_btn_switch+')';
  bar.style.setProperty('--bar-image','url('+art.ui.worldcombat_bg_skill_group+')');
  bar.style.setProperty('--slot-image','url('+art.ui.worldcombat_skill_state_bg01+')');
  const slots=Array.from({length:6},()=>{
    const li=document.createElement('li'),icon=new Image(),frame=new Image(),timer=document.createElement('span');
    const button=document.createElement('button'),name=document.createElement('small');
    button.type='button';button.onclick=()=>castPreviewSlot(button.dataset.key);
    timer.className='skill-cooldown';
    icon.alt=frame.alt='';li.append(icon,frame,timer,name,button);bar.append(li);return {li,icon,frame,timer,name,button};
  });
  const editable=()=>!!party&&!party.fixedSkills&&!!mode&&mode!=='skills'&&!victory;
  let battleBag,learnedArts=[];
  const board=makeBattleBoard(bar,state=>{
    battleBag=state;
    const loadout=skillInventory.loadout(state);
    const arts=activeArts();
    party=resolveBattleParty(mode,skillRules,window.localBattleSkillIds,loadout,arts,party.escortLevel);
    frame.contentWindow.postMessage({type:'qingyun-local-input',action:'board',loadout,arts},'*');
    showSlots();
  });
  const activeArts=()=>battleBag?.slots.filter(id=>learnedArts.includes(id))||[];
  let frame, ready, preparedKey, entryCancel, stageComplete, defeated=false;
  const input=(action,key)=>frame?.contentWindow?.postMessage({type:'qingyun-local-input',action,skill:key?sourceMoves[key].id:undefined,rate:battleSpeed},'*');
  async function prepare(which,key,training){
    clearAutoNext();
    const version=++requestVersion;
    canTrain=training?.canTrain===true;
    const arts=training?.learnedArts||[];
    const state=which!=='skills'?await skillInventory.readForBattle(arts,training?.previousArt):null;
    const loadout=state?skillInventory.loadout(state):null;
    if(version!==requestVersion)throw Error('已退出战斗');
    let configuration=null;
    const equippedArts=state?.slots.filter(id=>arts.includes(id))??[];
    try{if(which!=='skills')configuration=resolveBattleParty(which,skillRules,window.localBattleSkillIds||[],loadout,equippedArts,training?.escortLevel);}
    catch(error){return Promise.reject(error);}
    let ids=configuration?[...configuration.player,...configuration.enemy].map(move=>move.id):
      (key?[key]:[...new Set(sourceEncounters.skills.casts.map(c=>c[1]))]).map(k=>sourceMoves[k].id);
    if(configuration&&!configuration.fixedSkills){
      const candidates=[...Object.keys(state.books).map(Number),...skillInventory.unlockedBooks];
      ids=[...new Set([...ids,...candidates.map(book=>{
        const item=state.books[book];return skillRules.resolve(book,item?.advance??1,item?.level??0)?.skill;
      }).filter(id=>window.localBattleSkillIds.includes(id))])];
    }
    const missing=ids.find(id=>!window.localBattleSkillIds?.includes(id));
    if(missing)return Promise.reject(Error('缺少 Unity 导出的本地技能包 '+missing));
    const signature=JSON.stringify([which,ids,state,training]);
    if(preparedKey===signature&&ready)return ready;
    entryCancel?.();
    preparedKey=signature;party=configuration;battleBag=state;learnedArts=arts;
    const fightTraining={...training,arts:configuration?.fixedSkills?[]:equippedArts};
    frame=document.createElement('iframe');frame.title=configuration?.scene==='escortRoad'?'山道战斗':configuration?.scene==='towerHall'?'塔内战斗':'云端战斗';frame.className='battle-world';
    const trial=frame;
    ready=new Promise((resolve,reject)=>{
      let secondsToCast;
      // The status lives above the iframe and can wrap as its text or width changes.
      const statusLayout=new ResizeObserver(()=>{
        const bottom=escortStatus.hidden?0:escortStatus.getBoundingClientRect().bottom-trial.getBoundingClientRect().top;
        trial.contentWindow?.postMessage({type:'qingyun-local-input',action:'statusLayout',bottom},'*');
      });
      statusLayout.observe(escortStatus);statusLayout.observe(trial);
      const timeout=setTimeout(()=>fail(Error('战场载入超时，请重试。')),30000);
      function dispose(){
        statusLayout.disconnect();
        clearTimeout(timeout);window.removeEventListener('message',receive);trial.remove();
        ready=null;preparedKey=null;entryCancel=null;
      }
      function fail(error){dispose();stageComplete?.(error);reject(error);}
      function receive({source,data}){
        if(source!==trial.contentWindow||data?.type!=='qingyun-local-skill')return;
        if(data.data.kind==='ready'){
          for(const move of data.data.moves??[]){
            const key=keyForMove(move.id);
            Object.assign(sourceMoves[key],move);
            sourceMoves[key].seconds=Number.isFinite(move.castSeconds)&&move.castSeconds>0
              ?move.castSeconds:Math.max(1.35,move.previewSeconds||sourceMoves[key].seconds||1.5);
          }
          clearTimeout(timeout);resolve();
        }
        if(data.data.kind==='staged')stageComplete?.();
        if(mode&&party&&data.data.kind==='waveStart')currentWave=data.data.wave-1;
        if(mode&&party&&data.data.kind==='waveStart'&&(party.endless||(!party.escort&&data.data.total>1))){
          const {round,wave,total}=data.data;
          escortStatus.textContent=(party.endless?'挂机 · 第 '+round+' 轮 · ':'')+'第 '+wave+'/'+total+' 波';
          escortStatus.hidden=false;
        }
        if(mode&&party?.endless&&data.data.kind==='enemyDefeated')board.defeated(party.dropQuality);
        if(mode&&data.data.kind==='escort'){
          const {label,hp,maxHp,shield,shieldOpened,remaining,path,summary}=data.data;
          remainingShield=shield;
          const route=trainingRules.paths[path]?.name;
          const ward=shield>0?'云盾 '+Number(shield.toFixed(1)):shieldOpened?'云盾已破':'';
          const deadline=remaining==null?'':summary?remaining+'秒':'距合阵 '+remaining+' 秒';
          escortStatus.textContent=(summary?[summary,deadline]:[label+' '+hp+'/'+maxHp,route,ward,deadline]).filter(Boolean).join(' · ');
          escortStatus.hidden=false;
        }
        if(mode&&data.data.kind==='battleEnd'){
          lastEndPayload=data.data;
          finishBattle(data.data.winner==='player');
        }
        if(mode==='thunderGlen'&&data.data.kind==='realmPhase'){
          realmCombat=Boolean(data.data.combat);
          pendingCastUntil=0;
          scene.dataset.realmCombat=String(realmCombat);
          for(const id of ['battle-bar','battle-bag-toggle','battle-speed'])byId(id).inert=!realmCombat;
          if(!realmCombat)board.close();
          if(realmCombat){
            if(editable())board.open(battleBag,learnedArts,false);
            active=null;cooldowns.clear();nextAutoPoll=age+.25;
          }
        }
        if(mode==='thunderGlen'&&data.data.kind==='realmEnd'&&!victory){
          finishRealm(data.data);
        }
        if(party&&mode&&data.data.kind==='training'){
          const event=data.data;
          trainingEvents.set(event.key,event.text);
          if(!victory){feedback.textContent=event.text;feedback.hidden=false;feedbackUntil=age+1.5;}
          if(party.practice&&event.key==='practiceResume')secondsToCast=event.amount;
          if(party.practice&&event.key==='practiceHit'&&Number.isFinite(secondsToCast))
            onPracticeTrial?.(training,{secondsToCast,damage:event.amount});
        }
        if(party&&mode&&data.data.kind==='cooldown'&&data.data.actor==='player'){
          cooldowns.set(keyForMove(data.data.skillId),age+data.data.remaining);
        }
        if(party&&mode&&data.data.kind==='cast'&&data.data.actor==='player'){
          pendingCastUntil=0;
          const move=party.player.find(m=>m.id===data.data.skillId);
          if(move){
            const key=keyForMove(move.id);
            const duration=Number.isFinite(data.data.duration)&&data.data.duration>0
              ?data.data.duration:(sourceMoves[key].seconds||1.5);
            cooldowns.set(key,age+move.cooldown);
            active={key,time:age,duration};
            nextAutoPoll=Math.max(nextAutoPoll,age+duration+skillCastGap);
          }
        }
        if(party&&mode&&data.data.kind==='denied'&&data.data.actor==='player'){
          pendingCastUntil=0;
          nextAutoPoll=Math.max(nextAutoPoll,age+.12);
        }
        if(['hit','statusTick'].includes(data.data.kind)){
          const hit=data.data;
          if(party&&!victory&&hit.actor==='player'&&hit.loss>0&&(hit.kind==='hit'||hit.attribute==='chp')&&hit.skillId){
            damageBySkill.set(hit.skillId,(damageBySkill.get(hit.skillId)||0)+hit.loss);
          }
          if(!party&&hit.targetHp<=0)defeated=true;
        }
        if(data.data.kind==='error')fail(Error(data.data.text));
      }
      entryCancel=()=>fail(Error('已退出战斗'));
      window.addEventListener('message',receive);
      trial.onerror=()=>fail(Error('无法读取本地战斗页面'));
    });
    trial.src='local-battle.html?standby=1&encounter='+encodeURIComponent(which)+'&skill='+ids[0]+'&skills='+ids.join(',')+(loadout?'&loadout='+encodeURIComponent(JSON.stringify(loadout)):'')+
      (training?'&training='+encodeURIComponent(JSON.stringify(fightTraining)):'');
    canvas.hidden=true;canvas.after(trial);return ready;
  }
  function cast(key,time){
    if(mode!=='skills'&&!party?.player.some(m=>m.id===sourceMoves[key]?.id))return;
    if(party){
      if(!victory&&age>=(cooldowns.get(key)||0)&&age>=pendingCastUntil){
        pendingCastUntil=age+.3;
        input('cast',key);
      }
      return;
    }
    // Reset the workbench fixture between automatic trials and when swapping the enemy model.
    const newOpponent=active&&sourceMoves[active.key].enemyModel!==sourceMoves[key].enemyModel;
    const restart=mode==='skills'&&(previewAutomatic||newOpponent);
    if(restart)defeated=false;
    input(restart?'replay':'cast',key);active={time,key};
    readyAt=time+sourceMoves[key].previewSeconds;
  }
  function updateControls(){
    controls.hidden=mode!=='skills';
    auto.setAttribute('aria-pressed',String(previewAutomatic));auto.textContent=previewAutomatic?'自动':'手动';
    byId('battle-reset').hidden=mode!=='skills'||previewAutomatic;
    bar.setAttribute('aria-label',party||previewAutomatic?'出战功法，自动施放':'出战功法，手动施放');
  }
  function castPreviewSlot(key){
    if(mode!=='skills'||!key||age<readyAt||(defeated&&sourceMoves[active?.key]?.enemyModel===sourceMoves[key].enemyModel))return;
    previewAutomatic=false;cast(key,age);updateControls();
  }
  auto.addEventListener('click',()=>{
    if(mode!=='skills')return;
    previewAutomatic=!previewAutomatic;
    if(previewAutomatic){age=0;castIndex=0;active=null;readyAt=0;}
    updateControls();
  });
  byId('battle-reset').addEventListener('click',()=>{
    if(mode!=='skills')return;
    defeated=false;readyAt=0;active=null;input('begin');updateControls();
  });
  function tick(now){
    if(last!==null&&!document.hidden)age+=Math.min(.1,(now-last)/1000)*battleSpeed;
    last=document.hidden?null:now;
    const activeDuration=active?(party?(active.duration??sourceMoves[active.key].seconds):sourceMoves[active.key].previewSeconds):0;
    if(party&&!victory&&(mode!=='thunderGlen'||realmCombat)&&age>=nextAutoPoll&&age>=pendingCastUntil&&
      (!active||age>=active.time+activeDuration+skillCastGap)){
      const key=plan.slots.find(k=>k&&age>=(cooldowns.get(k)||0));
      if(key)cast(key,age);
      nextAutoPoll=age+.15;
    }
    if(previewAutomatic&&plan.period&&age>=plan.period){age%=plan.period;castIndex=0;active=null;readyAt=0;}
    while(previewAutomatic&&castIndex<plan.casts.length&&plan.casts[castIndex][0]<=age){
      const [time,key]=plan.casts[castIndex];
      castIndex++;
      cast(key,time);
    }
    if(age>=feedbackUntil)feedback.hidden=true;
    const casting=active&&age<active.time+activeDuration?active.key:null;
    const text=casting?sourceMoves[casting].name:'';
    if(label.textContent!==text)label.textContent=text;label.hidden=!!party||!text;
    plan.slots.forEach((key,i)=>{
      if(!key)return;
      const {li,timer,button}=slots[i],wait=Math.max(0,Math.ceil((party?(cooldowns.get(key)||0):readyAt)-age));
      button.disabled=!editable()&&(wait>0||victory||(defeated&&sourceMoves[active?.key]?.enemyModel===sourceMoves[key].enemyModel));
      li.classList.toggle('casting',casting===key);li.classList.toggle('cooling',!!wait&&casting!==key);timer.textContent=wait?String(wait):'';
    });
    raf=requestAnimationFrame(tick);
  }
  function stop(){
    clearAutoNext();
    delete scene.dataset.realmCombat;
    for(const id of ['battle-bar','battle-bag-toggle','battle-speed'])byId(id).inert=false;
    realmCombat=false;realmToken=null;saveRealm=null;
    challenge.hidden=true;challenge.onclick=null;
    board.close();
    cancelAnimationFrame(raf);scene.hidden=true;controls.hidden=true;last=null;
    requestVersion++;entryCancel?.();frame=null;onResult=null;party=null;
    mode=null;canvas.hidden=false;
  }
  function showSlots(){
    if(party){
      const keys=[];party.player.forEach((m,i)=>{keys[m.slot??i]=keyForMove(m.id);});plan.slots=keys;
    }
    slots.forEach(({li,icon,frame,timer,button,name},i)=>{
      const artId=editable()&&learnedArts.includes(battleBag.slots[i])?battleBag.slots[i]:null;
      const skill=sourceMoves[plan.slots[i]];frame.hidden=!skill;
      const move=party?.player.find((entry,index)=>(entry.slot??index)===i);
      const book=move&&skillRules.books.get(move.book);
      const url=skillRules.bookIcon(move?.book)||skillRules.combatIcon(skill?.id);
      icon.hidden=!url;
      if(url)icon.src=url;else icon.removeAttribute('src');
      if(skill){
        const quality=(book??skillRules.books.get(skill.id))?.quality||5;
        li.dataset.quality=quality;
        frame.src=art.ui['quality_skill_new_'+String(quality).padStart(2,'0')]||art.ui.quality_skill_new_02;
      }else delete li.dataset.quality;
      const enemy=mode==='skills'&&skill?.opponent;
      name.textContent=skill?(enemy?'敌方 · ':'')+skill.name:'';
      const grade=showMartialBookGrade(li,book,move?.rank);
      const school=showMartialSchool(li,move?.book||artId);
      const label=[skill?.name||trainingRules.arts[artId]||'空功法位',grade,school].filter(Boolean).join(' · ');
      li.title=label;
      button.textContent=artId?trainingRules.arts[artId]:skill&&icon.hidden?skill.name.slice(0,2):'';
      button.hidden=!editable()&&(mode!=='skills'||!skill);button.disabled=button.hidden;button.dataset.key=plan.slots[i]||'';
      button.setAttribute('aria-label',editable()?'上排第 '+(i+1)+' 格 · '+label:skill?(enemy?'敌方试放':'施放')+label:'空功法位');
      li.setAttribute('aria-label',label);li.className='';timer.textContent='';
    });
  }
  function show(which,skillKey,{onResult:settle,farm,returnLabel}={}){
    clearAutoNext();
    realmCombat=false;
    if(which==='thunderGlen')scene.dataset.realmCombat='false';
    else delete scene.dataset.realmCombat;
    for(const id of ['battle-bar','battle-bag-toggle','battle-speed'])byId(id).inert=which==='thunderGlen';
    onResult=settle;
    scene.insertBefore(challenge,result);
    setChallengeLabel();
    challenge.hidden=!farm?.challengeNext;
    challenge.disabled=false;
    challenge.onclick=farm?.challengeNext??null;
    cancelAnimationFrame(raf);last=null;mode=which;
    const single=mode==='skills' && sourceMoves[skillKey];
    if(party){
      const slots=[];party.player.forEach((m,i)=>{slots[m.slot??i]=keyForMove(m.id);});
      plan={slots,casts:[]};
    }else plan=single?{slots:[skillKey],casts:[[.6,skillKey]],period:single.previewSeconds+2}:sourceEncounters.skills;
    age=0;castIndex=0;active=null;victory=false;cooldowns.clear();nextAutoPoll=.25;pendingCastUntil=0;feedbackUntil=0;feedback.hidden=true;defeated=false;previewAutomatic=true;readyAt=0;
    setSpeed(1);speedButton.hidden=!party;
    trainingEvents.clear();trainingReport.hidden=true;escortStatus.hidden=true;
    realmReceipt.hidden=true;
    damageBySkill.clear();lastEndPayload=null;remainingShield=0;currentWave=0;loseJumps.replaceChildren();report.hidden=true;scene.classList.remove('settled');delete result.dataset.outcome;
    byId('battle-return').textContent=returnLabel??(mode==='pathTrial'?'返回试修':party?.practice?'返回修行':party&&!farm?'点击继续':'回到舆图');
    byId('battle-return').disabled=byId('battle-map').disabled=false;
    byId('battle-map').textContent=returnLabel?'‹ '+returnLabel.replace(/^返回/,''):party?.practice?'‹ 修行':'‹ 舆图';
    if(which==='thunderGlen')byId('battle-map').setAttribute('aria-label','强退秘境');
    else byId('battle-map').removeAttribute('aria-label');
    scene.dataset.encounter=mode;scene.classList.toggle('formal-battle',!!party);byId('skill-records').hidden=mode!=='skills';updateControls();
    result.hidden=label.hidden=true;scene.hidden=false;
    scene.querySelector('.court-chapter small').textContent=party?.heading??'功法试放';
    scene.querySelector('.court-chapter strong').textContent=party?.title??(single?single.name:'剑修与独臂木侠');
    showSlots();if(editable()&&(which!=='thunderGlen'||realmCombat))board.open(battleBag,learnedArts,party.endless||mode==='ferry'||mode==='rearCart');else board.close();
  }
  function stage(){
    return new Promise((resolve,reject)=>{
      const timeout=setTimeout(()=>finish(Error('战场首帧未能绘制，请重试。')),5000);
      function finish(error){
        clearTimeout(timeout);stageComplete=null;
        if(error)reject(error);else resolve();
      }
      stageComplete=finish;
      input('stage');
    });
  }
  function start(){
    if(!frame?.isConnected)throw Error('云端战场已断开，请重试。');
    input('speed');input('begin');raf=requestAnimationFrame(tick);
  }
  window.addEventListener('keydown',event=>{
    if(mode==='thunderGlen'&&!victory&&!event.repeat&&event.key.toLowerCase()==='k')input('realmBag');
  });
  return {prepare,show,stage,start,stop,keyForMove,bindRealm,retreatRealm,clearAutoNext};
}
