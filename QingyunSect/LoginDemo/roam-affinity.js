const roamAffinity=(()=>{
  const el=(tag,cls,text)=>{
    const n=document.createElement(tag);
    if(cls)n.className=cls;
    if(text!=null)n.textContent=text;
    return n;
  };
  let audioCtx=null;
  function playBellTone(freq){
    try{
      const Ctx=window.AudioContext||window.webkitAudioContext;
      if(!Ctx)return;
      audioCtx??=new Ctx();
      if(audioCtx.state==='suspended')audioCtx.resume();
      const now=audioCtx.currentTime;
      const osc=audioCtx.createOscillator(),over=audioCtx.createOscillator(),gain=audioCtx.createGain();
      osc.type='sine';osc.frequency.setValueAtTime(freq,now);
      over.type='triangle';over.frequency.setValueAtTime(freq*2.01,now);
      gain.gain.setValueAtTime(0.001,now);
      gain.gain.exponentialRampToValueAtTime(0.22,now+0.018);
      gain.gain.exponentialRampToValueAtTime(0.0008,now+0.72);
      osc.connect(gain);over.connect(gain);gain.connect(audioCtx.destination);
      osc.start(now);over.start(now);osc.stop(now+0.75);over.stop(now+0.75);
    }catch(_){}
  }

  function renderBellMelody(container,onComplete){
    const bells=[
      {name:'宫',freq:523.25},{name:'商',freq:587.33},{name:'角',freq:659.25},
      {name:'徵',freq:783.99},{name:'羽',freq:880.00}
    ];
    const rounds=[[0,2,4],[1,3,2,0]];
    let round=0,step=0,playing=false,timers=[];
    const wrap=el('div','affinity-game affinity-bell');
    const status=el('p','affinity-status','第 1/2 轮 · 聆听小棠摇响的古铃顺序');
    const row=el('div','bell-row');
    const buttons=bells.map((b,i)=>{
      const btn=el('button','bell-btn');btn.type='button';
      btn.append(el('span','bell-glyph',b.name),el('small','','古铃'));
      btn.onclick=()=>{
        if(playing)return;
        flash(i);playBellTone(b.freq);
        const seq=rounds[round];
        if(i===seq[step]){
          step++;
          if(step===seq.length){
            round++;step=0;
            if(round>=rounds.length){
              status.textContent='双铃共鸣，清音绕谷！';
              wrap.classList.add('affinity-cleared');
              setTimeout(onComplete,420);
            }else{
              status.textContent='第一轮共鸣成功！聆听第 2/2 轮（4 声）…';
              setTimeout(playSequence,650);
            }
          }else status.textContent='很好！已应 '+step+'/'+seq.length+' 声…';
        }else{
          step=0;
          status.textContent='音律稍偏，再听一遍这一轮吧';
          setTimeout(playSequence,550);
        }
      };
      row.append(btn);return btn;
    });
    function flash(i){
      buttons[i].classList.add('bell-ring');
      setTimeout(()=>buttons[i].classList.remove('bell-ring'),360);
    }
    function playSequence(){
      timers.forEach(clearTimeout);timers=[];
      playing=true;step=0;
      const seq=rounds[round];
      status.textContent='第 '+(round+1)+'/2 轮 · 聆听 '+seq.length+' 声古铃…';
      seq.forEach((idx,k)=>{
        timers.push(setTimeout(()=>{
          flash(idx);playBellTone(bells[idx].freq);
        },k*520+220));
      });
      timers.push(setTimeout(()=>{
        playing=false;
        status.textContent='请按刚才的顺序敲响 '+seq.length+' 声古铃（0/'+seq.length+'）';
      },seq.length*520+320));
    }
    const replay=el('button','partner-btn-bronze','再听一遍');replay.type='button';
    replay.onclick=()=>{if(!playing)playSequence();};
    wrap.append(status,row,replay);
    container.replaceChildren(wrap);
    setTimeout(playSequence,280);
  }

  function renderAlchemyBrew(container,onComplete){
    const herbs=[
      {id:'crimson',name:'赤阳芝',trait:'温阳散寒',icon:'ui-art/herb-crimson.png'},
      {id:'dew',name:'雪涧露',trait:'寒泉清露',icon:'ui-art/herb-sprout.png'},
      {id:'lotus',name:'碧玉莲',trait:'清心宁神',icon:'ui-art/herb-lotus.png'},
      {id:'frost',name:'玄霜草',trait:'玄霜降火',icon:'ui-art/herb-mature.png'}
    ];
    const cases=[
      {title:'方一 · 风寒袭络',desc:'雪山采药弟子受寒，脉沉手冷。需择「温阳散寒」之芝，佐以「寒泉清露」引药入经。',need:['crimson','dew']},
      {title:'方二 · 灵力燥郁',desc:'行功过急致气海灼痛。需择「清心宁神」玉莲稳脉，佐以「玄霜降火」之草平息燥火。',need:['lotus','frost']}
    ];
    let idx=0;const picked=new Set();
    const wrap=el('div','affinity-game affinity-alchemy');
    const head=el('div','alchemy-case');
    const status=el('p','affinity-status','请选择 2 味对症灵草投入寒泉药炉');
    const grid=el('div','alchemy-grid');
    const brewBtn=el('button','partner-btn-jade','开炉煎方');brewBtn.type='button';
    function sync(){
      const c=cases[idx];
      head.replaceChildren(el('strong','',c.title+'（'+(idx+1)+'/2）'),el('p','',c.desc));
      grid.replaceChildren();
      for(const h of herbs){
        const btn=el('button','alchemy-herb');btn.type='button';
        btn.setAttribute('aria-pressed',String(picked.has(h.id)));
        const img=el('img');img.src=h.icon;img.alt='';
        btn.append(img,el('strong','',h.name),el('small','',h.trait));
        btn.onclick=()=>{
          if(picked.has(h.id))picked.delete(h.id);
          else if(picked.size<2)picked.add(h.id);
          sync();
        };
        grid.append(btn);
      }
      brewBtn.disabled=picked.size!==2;
    }
    brewBtn.onclick=()=>{
      const c=cases[idx];
      const ok=c.need.every(id=>picked.has(id));
      if(ok){
        picked.clear();idx++;
        if(idx>=cases.length){
          status.textContent='两剂寒泉灵汤皆成，药香满舍！';
          wrap.classList.add('affinity-cleared');
          setTimeout(onComplete,420);
        }else{
          status.textContent='第一剂药到病除！再看下一张药方：';
          sync();
        }
      }else{
        picked.clear();
        status.textContent='药性未合君臣佐使，细看病症提示再试一次。';
        sync();
      }
    };
    wrap.append(head,grid,status,brewBtn);
    container.replaceChildren(wrap);
    sync();
  }

  function renderRuneTrace(container,onComplete){
    const glyphs=['乾','坎','艮','震','中','巽','离','坤','兑'];
    const coords=[[40,40],[120,40],[200,40],[40,120],[120,120],[200,120],[40,200],[120,200],[200,200]];
    const runes=[
      {name:'镇山赤符',seq:[0,4,8,6]},
      {name:'丹霞破邪符',seq:[1,3,4,5,7]}
    ];
    let idx=0,traced=[],dragging=false;
    const wrap=el('div','affinity-game affinity-rune');
    const status=el('p','affinity-status','');
    const board=el('div','rune-board');
    const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
    svg.setAttribute('viewBox','0 0 240 240');svg.classList.add('rune-svg');
    const guideLine=document.createElementNS(svg.namespaceURI,'polyline');
    guideLine.setAttribute('class','rune-guide');
    const activeLine=document.createElementNS(svg.namespaceURI,'polyline');
    activeLine.setAttribute('class','rune-stroke');
    svg.append(guideLine,activeLine);
    const nodes=glyphs.map((g,i)=>{
      const btn=el('button','rune-node',g);btn.type='button';btn.dataset.idx=i;
      btn.style.left=(coords[i][0]/240*100)+'%';btn.style.top=(coords[i][1]/240*100)+'%';
      btn.onpointerdown=e=>{e.preventDefault();dragging=true;hit(i);};
      btn.onpointerenter=()=>{if(dragging)hit(i);};
      board.append(btn);return btn;
    });
    board.onpointermove=e=>{
      if(!dragging)return;
      const target=document.elementFromPoint(e.clientX,e.clientY);
      if(target?.classList.contains('rune-node'))hit(Number(target.dataset.idx));
    };
    window.addEventListener('pointerup',()=>{dragging=false;});
    function pts(arr){return arr.map(i=>coords[i].join(',')).join(' ');}
    function sync(){
      const r=runes[idx];
      status.textContent='第 '+(idx+1)+'/2 道 · 【'+r.name+'】依序连点或划过亮起卦位（'+traced.length+'/'+r.seq.length+'）';
      guideLine.setAttribute('points',pts(r.seq));
      activeLine.setAttribute('points',pts(traced));
      const nextNode=r.seq[traced.length];
      nodes.forEach((n,i)=>{
        n.classList.toggle('rune-done',traced.includes(i));
        n.classList.toggle('rune-next',i===nextNode);
        n.classList.toggle('rune-in-seq',r.seq.includes(i));
      });
    }
    function hit(i){
      const r=runes[idx];
      if(i!==r.seq[traced.length])return;
      traced.push(i);
      playBellTone(520+traced.length*95);
      sync();
      if(traced.length===r.seq.length){
        dragging=false;idx++;traced=[];
        if(idx>=runes.length){
          status.textContent='两道古赤符一气呵成，金光冲霄！';
          wrap.classList.add('affinity-cleared');
          setTimeout(onComplete,420);
        }else{
          status.textContent='首符已成！继续拓印第二道古符…';
          setTimeout(sync,420);
        }
      }
    }
    const reset=el('button','partner-btn-bronze','重画此符');reset.type='button';
    reset.onclick=()=>{traced=[];sync();};
    board.prepend(svg);
    wrap.append(status,board,reset);
    container.replaceChildren(wrap);
    sync();
  }

  function renderStarDial(container,onComplete){
    const initial=[5,4,4];
    let rings=[...initial];
    const wrap=el('div','affinity-game affinity-star');
    const status=el('p','affinity-status','拨动三层星环，使三颗星珠全落于正北紫微金线上');
    const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
    svg.setAttribute('viewBox','0 0 220 220');svg.classList.add('star-svg');
    const radii=[86,60,34];
    const meridian=document.createElementNS(svg.namespaceURI,'line');
    meridian.setAttribute('x1','110');meridian.setAttribute('y1','10');meridian.setAttribute('x2','110');meridian.setAttribute('y2','110');
    meridian.setAttribute('class','star-meridian');
    svg.append(meridian);
    const beads=radii.map((r,idx)=>{
      const circle=document.createElementNS(svg.namespaceURI,'circle');
      circle.setAttribute('cx','110');circle.setAttribute('cy','110');circle.setAttribute('r',String(r));
      circle.setAttribute('class','star-ring');
      svg.append(circle);
      const bead=document.createElementNS(svg.namespaceURI,'circle');
      bead.setAttribute('r','8');bead.setAttribute('class','star-bead');
      svg.append(bead);
      return bead;
    });
    const centerStar=document.createElementNS(svg.namespaceURI,'circle');
    centerStar.setAttribute('cx','110');centerStar.setAttribute('cy','110');centerStar.setAttribute('r','10');
    centerStar.setAttribute('class','star-core');
    svg.append(centerStar);
    function sync(){
      let aligned=0;
      rings.forEach((pos,i)=>{
        const angle=(pos*60-90)*Math.PI/180,r=radii[i];
        beads[i].setAttribute('cx',(110+Math.cos(angle)*r).toFixed(1));
        beads[i].setAttribute('cy',(110+Math.sin(angle)*r).toFixed(1));
        const ok=pos===0;
        beads[i].classList.toggle('star-aligned',ok);
        if(ok)aligned++;
      });
      if(aligned===3){
        status.textContent='三星连珠，北斗归位！天河清辉洒落星坛！';
        wrap.classList.add('affinity-cleared');
        setTimeout(onComplete,460);
      }else{
        status.textContent='已归位 '+aligned+'/3 颗主星（外环联动中环，中环联动内环）';
      }
    }
    const controls=el('div','star-controls');
    const defs=[
      ['拨外环 · 天枢',()=>{rings[0]=(rings[0]+1)%6;rings[1]=(rings[1]+1)%6;}],
      ['拨中环 · 玉衡',()=>{rings[1]=(rings[1]+1)%6;rings[2]=(rings[2]+1)%6;}],
      ['拨内环 · 摇光',()=>{rings[2]=(rings[2]+1)%6;}]
    ];
    for(const [label,fn] of defs){
      const b=el('button','partner-btn-jade',label);b.type='button';
      b.onclick=()=>{fn();playBellTone(660);sync();};
      controls.append(b);
    }
    const reset=el('button','partner-btn-bronze','重置星盘');reset.type='button';
    reset.onclick=()=>{rings=[...initial];sync();};
    wrap.append(status,svg,controls,reset);
    container.replaceChildren(wrap);
    sync();
  }

  const riddles=[
    {q:'青云宗弟子初入山门，夜巡三渡所守之物为何？',opts:['引航油灯','镇海铜钟','炼丹紫鼎'],ans:0},
    {q:'秋枫仙苑中，许秋禾随身执持以照迷途的法器是？',opts:['寒霜长笛','照夜枫灯','白玉算盘'],ans:1},
    {q:'修仙界常言「君臣佐使」，所指乃哪一门修行事？',opts:['炼器铸剑','丹方配药','御风画符'],ans:1},
    {q:'流沙古驿四象护阵，居东方主生发者为哪一象？',opts:['东方青龙','西方白虎','南方朱雀'],ans:0},
    {q:'璇玑星墟观星台所对应的天上七星名为？',opts:['北斗七星','南斗六星','太白金星'],ans:0}
  ];
  function renderLanternRiddle(container,riddleIndex,title,onSolved){
    let offset=0;
    const wrap=el('div','affinity-game affinity-riddle');
    const qEl=el('p','riddle-question');
    const optsEl=el('div','riddle-options');
    const feedback=el('p','affinity-status','猜中灯谜即可点亮「'+title+'」');
    function draw(){
      const r=riddles[(riddleIndex+offset)%riddles.length];
      qEl.textContent='「'+r.q+'」';
      optsEl.replaceChildren();
      r.opts.forEach((text,i)=>{
        const b=el('button','riddle-opt',text);b.type='button';
        b.onclick=()=>{
          if(i===r.ans){
            feedback.textContent='答对了！石灯应声燃起暖光！';
            wrap.classList.add('affinity-cleared');
            setTimeout(onSolved,380);
          }else{
            offset++;
            feedback.textContent='差了一点点，换一道新谜再猜吧！';
            draw();
          }
        };
        optsEl.append(b);
      });
    }
    wrap.append(qEl,optsEl,feedback);
    container.replaceChildren(wrap);
    draw();
  }

  function renderTrial(kind,container,onComplete){
    if(kind==='bellMelody')return renderBellMelody(container,onComplete);
    if(kind==='alchemyBrew')return renderAlchemyBrew(container,onComplete);
    if(kind==='runeTrace')return renderRuneTrace(container,onComplete);
    if(kind==='starDial')return renderStarDial(container,onComplete);
  }
  return {renderTrial,renderLanternRiddle};
})();
