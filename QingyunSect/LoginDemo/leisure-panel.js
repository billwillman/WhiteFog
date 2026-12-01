function makeLeisureView(onAction,art){
  const rules=leisureRules;
  let selected,gardenTab='beds',spot='shallow',bait='rice',bed=0,herb='mist',recipe='clear',timer,redraw;
  const seconds=ms=>Math.max(0,Math.ceil(ms/1000))+' 秒';
  function element(tag,classes,text){
    const el=document.createElement(tag);
    if(classes)el.className=classes;
    if(text!==undefined)el.textContent=text;
    return el;
  }
  function select(key){selected=key;}
  function close(){clearInterval(timer);}
  function render(state,gates,busy){
    close();
    selected??=Object.keys(rules.locations).find(key=>gates[key])??'fishing';
    const data=state.leisure??rules.initial(),updates=[];
    let controlIndex=0;
    const layout=element('div','leisure-layout');layout.dataset.leisure=selected;
    const choice=(label,active,choose)=>{
      const el=element('button','leisure-choice',label);el.type='button';el.disabled=busy;
      el.setAttribute('aria-pressed',String(active));
      el.dataset.leisureControl=String(controlIndex++);
      el.onclick=()=>{
        const host=layout.parentElement;
        choose();redraw();
        host?.querySelector('[data-leisure-control="'+el.dataset.leisureControl+'"]')?.focus({preventScroll:true});
      };
      return el;
    };
    const action=(label,command,options={},disabled=false)=>{
      const el=element('button','leisure-action',label);el.type='button';el.disabled=busy||disabled;
      el.dataset.leisureAction=command;el.onclick=()=>onAction({action:command,...options});
      return el;
    };
    const picker=(label,set)=>{
      const el=element('div','leisure-picker');el.setAttribute('role','group');el.setAttribute('aria-label',label);
      el.append(...set);return el;
    };
    const options=picker('选择闲修活动',Object.entries(rules.locations).map(([id,location])=>{
      const el=choice(location.name,selected===id,()=>select(id));el.dataset.leisureChoice=id;
      if(!gates[id])el.classList.add('leisure-locked');
      return el;
    }));
    options.classList.add('leisure-nav');
    layout.append(options);
    const scene=element('div','leisure-scene');
    const image=element('img','leisure-art');image.alt='';image.draggable=false;
    image.src=selected==='fishing'?art.ferry:selected==='garden'?art.court:art.region;
    const location=rules.locations[selected];
    scene.append(image,element('strong','leisure-placard',location.place));
    const detail=element('section','leisure-detail');
    layout.append(scene,detail);
    if(!gates[selected]){
      detail.append(element('h3','',location.name),element('p','',location.locked));
      return layout;
    }
    if(selected==='fishing'){
      const fishing=data.fishing,cast=fishing.cast;
      const float=element('span','fishing-float');float.setAttribute('aria-hidden','true');scene.append(float);
      const prompt=element('p','fishing-prompt','浮漂平稳');prompt.setAttribute('role','status');scene.append(prompt);
      detail.append(element('h3','','下竿地点'));
      const spotOptions=Object.entries(rules.spots).map(([id,item])=>{
        const available=rules.hasSpot(fishing,id);
        const el=choice(item.name,spot===id,()=>{spot=id;});el.dataset.spot=id;
        el.disabled=busy||!available;
        if(!available)el.setAttribute('aria-label',item.name+' · 未开放');
        return el;
      });
      const spotPicker=picker('下竿地点',spotOptions);spotPicker.classList.add('fishing-spots');
      detail.append(spotPicker,element('p','',rules.spots[spot].hint));
      const baitOptions=Object.entries(rules.baits).map(([id,item])=>{
        const available=rules.hasBait(fishing,id);
        const el=choice(item.name,bait===id,()=>{bait=id;});el.dataset.bait=id;
        el.disabled=busy||!available;
        if(!available)el.textContent+=' · 未开放';
        return el;
      });
      detail.append(picker('鱼饵',baitOptions));
      const pickHint=Object.keys(fishing.caught).length?'选好钓点和鱼饵再下竿':'许舟说，浅滩先用碎米试一竿。';
      const active=cast&&Date.now()<cast.endsAt;
      const castButton=action('下竿','cast',{spot,bait});
      const reelButton=action('收竿','reel');
      const control=element('div','leisure-actions');control.append(castButton,reelButton);detail.append(control);
      const controlLoop=now=>{
        const inWater=cast&&now<cast.endsAt;
        const mode=!inWater?'idle':now>=cast.biteAt?'bite':'waiting';
        if(scene.dataset.float!==mode){
          scene.dataset.float=mode;
          prompt.textContent=mode==='bite'?'鱼咬钩了，收竿！':mode==='waiting'?'等浮漂下沉':active?'鱼脱钩了，可以再下竿':pickHint;
        }
        castButton.hidden=!!inWater;reelButton.hidden=!inWater;
        for(const option of [...spotOptions,...baitOptions]){
          const available=option.dataset.spot?rules.hasSpot(fishing,option.dataset.spot):rules.hasBait(fishing,option.dataset.bait);
          option.disabled=busy||!!inWater||!available;
        }
      };
      scene.dataset.spot=active?cast.spot:spot;
      updates.push(controlLoop);
      const collection=element('details','leisure-collection');
      collection.append(element('summary','','旧渡鱼谱 · '+Object.keys(fishing.caught).length+' / '+Object.keys(rules.fish).length));
      for(const [id,area] of Object.entries(rules.spots)){
        const line=element('p','');
        line.append(element('b','',area.name+'　'),document.createTextNode(area.fish.map(fishId=>
          fishing.caught[fishId]?rules.fish[fishId].name+' ×'+fishing.caught[fishId]:'未收录').join('、')));
        if(!rules.hasSpot(fishing,id))line.append(document.createTextNode(' · 集齐回水湾鱼谱后开放'));
        collection.append(line);
      }
      if(!rules.hasBait(fishing,'reed'))collection.append(element('p','','集齐钟亭浅滩鱼谱，解锁芦苇虫。'));
      detail.append(collection);
    }
    if(selected==='garden'){
      const garden=data.garden,make=rules.recipes[recipe];
      const view=picker('药园和丹房',['beds','brew'].map((id,i)=>{
        const el=choice(i?'丹房':'灵田',gardenTab===id,()=>{gardenTab=id;});el.dataset.gardenTab=id;return el;
      }));
      view.classList.add('garden-tabs');scene.append(view);
      scene.dataset.gardenTab=gardenTab;
      if(gardenTab==='beds'){
        const plots=picker('灵田',garden.plots.map((crop,index)=>{
          const field=choice('',bed===index,()=>{bed=index;});field.dataset.bed=String(index);
          field.classList.add('garden-bed');
          const name=element('b','',crop?rules.herbs[crop.herb].name:'第 '+(index+1)+' 畦');
          const time=element('span','',crop?'':'待播种');
          field.append(name,time);
          if(crop){
            updates.push(now=>{
              const ready=now>=crop.readyAt;
              field.dataset.growth=ready?'ready':'growing';time.textContent=ready?'可收获':seconds(crop.readyAt-now)+' 成熟';
            });
          }
          return field;
        }));
        plots.classList.add('garden-plots');scene.append(plots);
        detail.append(element('h3','','给丹炉备药'),
          element('p','',make.name+'需要 '+make.cost+' 份'+rules.herbs[make.herb].name+'。'));
        const crop=garden.plots[bed];
        const seeds=Object.entries(rules.herbs).map(([id,item])=>{
          const el=choice(item.name+' · '+item.seconds+' 秒',herb===id,()=>{herb=id;});
          el.dataset.herb=id;el.disabled=busy||!!crop;return el;
        });
        detail.append(picker('选择灵草',seeds));
        if(crop){
          const harvest=action('收获','harvest',{bed},true);
          updates.push(now=>{
            const ready=now>=crop.readyAt;
            harvest.disabled=busy||!ready;
            harvest.textContent=ready?'收获 '+rules.herbs[crop.herb].name:seconds(crop.readyAt-now)+' 后可收获';
          });
          detail.append(harvest);
        }else detail.append(action('播种 '+rules.herbs[herb].name,'plant',{bed,herb}));
      }else{
        const furnace=element('div','alchemy-furnace');furnace.setAttribute('aria-hidden','true');
        furnace.append(element('i'),element('b'));scene.append(furnace);
        const recipeChoices=Object.entries(rules.recipes).map(([id,item])=>{
          const unlocked=rules.readyRecipe(garden,id);
          const el=choice(item.name+(unlocked?'':' · 未学'),recipe===id,()=>{recipe=id;herb=item.herb;});
          el.dataset.recipe=id;return el;
        });
        detail.append(element('h3','','丹方'),picker('选择丹方',recipeChoices));
        const stock=garden.herbs[make.herb]??0,pills=garden.pills[recipe]??0;
        detail.append(element('p','',rules.effectText(make)+' · '+rules.preparedMinutes+' 分钟'),
          element('p','',rules.herbs[make.herb].name+' '+stock+' / '+make.cost+'　成品 '+pills+'　熟练 '+(garden.mastery[recipe]??0)));
        if(!rules.readyRecipe(garden,recipe)){
          const req=make.requires;
          detail.append(element('p','',rules.recipes[req.recipe].name+'炼成 '+req.count+' 次后开放。'));
        }
        const brew=action('炼制 '+make.name,'brew',{recipe},!rules.readyRecipe(garden,recipe)||stock<make.cost);
        const prepare=action('服用 '+make.name,'prepare',{recipe},!pills);
        const control=element('div','leisure-actions');
        control.append(brew,prepare);detail.append(control);
        const effect=element('p','garden-prepared');detail.append(effect);
        updates.push(now=>{
          const active=rules.activePreparation(data,now);
          prepare.disabled=busy||!pills||!!active;
          effect.hidden=!active;
          effect.textContent=active?rules.recipes[active.recipe].name+'生效中 · '+seconds(active.expiresAt-now):'';
        });
      }
    }
    if(selected==='seeking'){
      const seeking=data.seeking;
      const found=seeking.notes.length,total=rules.trail.length;
      for(const [place,info] of Object.entries(rules.landmarks)){
        const marker=action(info.name,'investigate',{place});
        marker.classList.add('seeking-marker');marker.dataset.place=place;
        if(seeking.notes.includes(place))marker.dataset.found='true';
        scene.append(marker);
      }
      const top=element('div','seeking-title');
      top.append(element('h3','','青云见闻录 · 两灯引渡'),element('b','',found+' / '+total));detail.append(top);
      if(found<total)detail.append(element('p','',rules.landmarks[rules.trail[found]].clue));
      else if(!seeking.storyRead)detail.append(element('p','','已找齐三处刻记。自己的航图终于与前世见过的渡灯对上了。'),
        action('翻阅渡灯旧事','readStory'));
      else detail.append(element('p','','两盏灯分挂两岸。涨水时，船家先认旧渡的钟，再循云关那一点亮光靠岸。这一次，主角在许舟的航图上把两处都记了下来。'));
      if(found){
        const notes=element('details','leisure-collection');
        notes.append(element('summary','','已收录见闻'));
        for(const place of seeking.notes)notes.append(element('p','',rules.landmarks[place].name+' · '+rules.landmarks[place].note));
        detail.append(notes);
      }
    }
    if(updates.length){
      const tick=()=>{const now=Date.now();for(const update of updates)update(now);};
      tick();timer=setInterval(tick,100);
    }
    return layout;
  }
  return {render,close,select,onSelect(callback){redraw=callback;}};
}
