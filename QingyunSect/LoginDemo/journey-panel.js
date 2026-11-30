function makeJourneyPanel(access,sections){
  const panel=document.getElementById('journey-panel'),content=panel.querySelector('.journey-content');
  const title=panel.querySelector('h2'),status=panel.querySelector('output'),close=panel.querySelector('.journey-close');
  let kind,state,timer,request=0,busy=false;
  function card(title,description,label,run){
    const row=document.createElement('section'),name=document.createElement('h3'),detail=document.createElement('p');
    name.textContent=title;detail.textContent=description;row.append(name,detail);
    if(label){
      const button=document.createElement('button');button.type='button';button.textContent=label;button.disabled=!run;
      if(run)button.onclick=run;
      row.append(button);
    }
    content.append(row);
    return row;
  }
  function navigate(run){
    if(busy)return;
    panel.close();run();
  }
  function updateClaim(){
    const button=content.querySelector('[data-claim-idle]'),offer=state?.martial?.idle;
    if(!button||!offer)return;
    const {idleLimit,idleSeconds}=skillInventory.config,now=Date.now();
    const added=now<offer.nextAt?0:1+Math.floor((now-offer.nextAt)/(idleSeconds*1000));
    const count=Math.min(idleLimit,offer.ticks+added);
    button.disabled=busy||!count;
    button.textContent=count?'领取挂机所得（'+count+' 份）':'挂机收益累积中';
  }
  async function claim(){
    if(busy)return;
    busy=true;updateClaim();
    try{
      state=await access('claimBooks');
      const reward=state.martial.receipt;
      status.textContent=reward?.cultivation?
        '已领取 '+reward.cultivation+' 修为、'+reward.books+' 本武学书、'+reward.orbs+' 颗经验珠。':'目前没有可领取的收益。';
    }catch(error){status.textContent=error.message;}
    finally{busy=false;updateClaim();}
  }
  async function claimDuty(id){
    if(busy)return;
    busy=true;
    status.textContent='正在交差…';
    render();
    try{
      state=await access('claimActivity',id);
      status.textContent='已交差 · '+trainingRules.rewardText(state.activityReceipt);
    }catch(error){
      status.textContent=error.message;
      state=await access().catch(()=>state);
    }finally{
      busy=false;
      render();
    }
  }
  function render(){
    content.replaceChildren();
    if(kind==='chapters'){
      const offer=state.martial?.idle;
      if(offer){
        const {tier}=offer,{idleLimit,idleSeconds,idleTiers}=skillInventory.config;
        const next=idleTiers[idleTiers.indexOf(tier)+1];
        const detail=tier.stage+' 档。每 '+idleSeconds+' 秒获得 '+tier.cultivation+' 修为、'+tier.books+
          ' 本武学书和 '+tier.orbs+' 颗经验珠，最多存 '+idleLimit+' 份。'+(next?'通关 '+next.stage+' 提升收益。':'');
        const row=card('挂机收益',detail,'领取挂机所得',claim);
        row.querySelector('button').dataset.claimIdle='';
        updateClaim();
      }else card('挂机收益','首次通关 1-3「雾里有灯」后开始累计。');
    }
    for(const entry of sections[kind](state)){
      const run=entry.action?()=>claimDuty(entry.action):entry.run&&(()=>navigate(entry.run));
      card(entry.title,entry.detail,entry.label,busy?null:run);
    }
  }
  close.onclick=()=>{if(!busy)panel.close();};
  panel.addEventListener('cancel',event=>{if(busy)event.preventDefault();});
  panel.addEventListener('close',()=>clearInterval(timer));
  return {async open(section){
    if(panel.open)return;
    const token=++request;
    kind=section;state=null;
    title.textContent=section==='chapters'?'章节历练':'活动';
    status.textContent='正在读取…';content.replaceChildren();panel.showModal();
    try{
      const saved=await access();
      if(token!==request||!panel.open)return;
      state=saved;status.textContent='';render();
      clearInterval(timer);timer=setInterval(updateClaim,1000);
    }catch(error){if(token===request&&panel.open)status.textContent=error.message;}
  }};
}
