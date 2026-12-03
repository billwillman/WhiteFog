function sheetMaterial(key){
  const image=document.createElement('img');
  image.className='mat-icon';image.alt='';
  const seed=key.startsWith('seed_')&&leisureRules.herbs[key.slice(5)];
  image.src=seed?'ui-art/'+seed.icon+'.png':'ui-art/mat-'+({orbs:'orb',tickets:'ticket',iron:'iron',starstone:'starstone'}[key]??key)+'.png';
  return image;
}
function sheetChip(key,label,value){
  const chip=document.createElement('span');
  chip.className='material-chip';
  chip.append(sheetMaterial(key),document.createTextNode(label+' '+value));
  return chip;
}

function spawnUiFloat(anchor,text,effect='gold',origin){
  if(!anchor)return;
  const burst=document.createElement('div');
  burst.className='ui-reward-burst';burst.dataset.effect=effect;
  burst.setAttribute('role','status');
  const sparks=document.createElement('span');sparks.className='ui-reward-sparks';sparks.setAttribute('aria-hidden','true');
  for(let i=0;i<10;i++){
    const spark=document.createElement('i');spark.style.setProperty('--angle',i*36+'deg');sparks.append(spark);
  }
  const label=document.createElement('b');label.textContent=text;
  burst.append(sparks,label);
  if(origin){
    const scene=anchor.getBoundingClientRect(),stream=document.createElement('span');
    stream.className='ui-qi-stream';stream.setAttribute('aria-hidden','true');
    stream.style.setProperty('--qi-x',origin.x-scene.x+(origin.width-scene.width)/2+'px');
    stream.style.setProperty('--qi-y',origin.y-scene.y+(origin.height-scene.height)/2+'px');
    burst.prepend(stream);
  }
  anchor.querySelector(':scope > .ui-reward-burst')?.remove();
  anchor.append(burst);
  setTimeout(()=>burst.remove(),1700);
}
