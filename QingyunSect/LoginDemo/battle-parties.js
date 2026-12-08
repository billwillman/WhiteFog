const battleParties=window.qingyunBattleParties;
function resolvePlayableSkill(bookId,skillId,rules,available){
  const list=available||window.localBattleSkillIds||[];
  const own=rules.combat.get(skillId);
  if(own&&list.includes(skillId))return {id:skillId,cooldown:own.cooldown/1000,fallback:false,qualityScale:1};
  const book=rules.books.get(bookId), name=book?.name||'';
  const pools=/[棍枪戟刀斧]/.test(name)?[25020,24020,23020,21020]
    :/[剑]/.test(name)?[25120,25110,25090,25100,24110,21020]
    :[25100,25110,25020,24120,24010,21020];
  const fallbackId=pools.find(id=>list.includes(id))??list.find(id=>id>=21000&&id<30000&&rules.combat.has(id))??list[0];
  const fb=rules.combat.get(fallbackId);
  if(!fb)throw Error('战斗技能 '+skillId+' 尚未导出本地技能包');
  const fbQuality=rules.books.get(fallbackId)?.quality??5;
  const qualityScale=1+Math.max(0,(book?.quality??fbQuality)-fbQuality)*.18;
  return {id:fallbackId,sourceSkill:skillId,cooldown:(own?.cooldown??fb.cooldown)/1000,fallback:true,qualityScale};
}
function resolveBattleParty(name,rules,available,loadout,arts=[],escortLevel=1) {
  const party=battleParties[name];
  if(!Object.hasOwn(battleParties,name))throw Error('未配置这场战斗 '+name);
  function move(id){
    const skill=rules.combat.get(id);
    if(!skill||!available.includes(id))throw Error('战斗技能 '+id+' 尚未导出本地技能包');
    return {id,cooldown:skill.cooldown/1000};
  }
  const fixedSkills=party.practice===true||party.fixedSkills===true;
  const slots=fixedSkills?party.player:(loadout??party.player);
  if(slots.length>6||new Set(slots.map(s=>s.book)).size!==slots.length)
    throw Error('上排最多放六门不同的我方武学');
  const bookIds=slots.map(slot=>slot.book);
  const progress=fixedSkills?[]:rules.schoolProgress([...bookIds,...arts]);
  const active=progress.filter(entry=>entry.tier);
  const effects=Object.fromEntries(active.map(({school,tier})=>[school.id,tier]));
  const directReduction=active.reduce((sum,{tier})=>sum+(tier.directReduction??0),0);
  const extraDiveBlocks=active.reduce((sum,{tier})=>sum+(tier.extraDiveBlocks??0),0);
  const player=slots.map(slot=>{
    const growth=rules.resolve(slot.book,slot.advance,slot.level);
    if(!growth)throw Error('功法缺少指定阶级配置 '+slot.book);
    const rank=fixedSkills?0:slot.rank??0;
    const damagePercent=effects[rules.schoolOf(slot.book)?.id]?.damagePercent??0;
    const resolved=resolvePlayableSkill(slot.book,growth.skill,rules,available);
    const power=(1+rank*window.qingyunBookStart.progression.powerPerRank)*(1+damagePercent/100)*resolved.qualityScale;
    return {...resolved,...slot,power};
  });
  const resolveEnemy=row=>({
    model:row.enemyModel,name:row.enemyName||row.enemyModel,enemy:row.enemySkills.map(move),flock:row.flock,health:row.health,attack:row.attack,slam:row.slam
  });
  let rows=party.waves??[party],escort=party.escort;
  if(party.escortFormations){
    const formations=party.escortFormations;
    const tier=escortLevel<4?escortLevel-1:3+(escortLevel-4)%(formations.length-3);
    const scale=row=>({...row,health:Math.round(row.health*(1+.26*(escortLevel-1))),
      attack:Math.round(row.attack*(1+.16*(escortLevel-1)))});
    rows=formations[tier].map(keys=>({members:keys.map(key=>scale(party.escortRoster[key]))}));
    if(escortLevel>=3)escort={...escort,shield:18+escortLevel*8,shieldWave:rows.length};
  }
  const waves=rows.map(row=>row.members?{members:row.members.map(resolveEnemy)}:resolveEnemy(row));
  const enemy=[...new Map(waves.flatMap(wave=>(wave.members??[wave]).flatMap(member=>member.enemy))
    .map(skill=>[skill.id,skill])).values()];
  return {heading:party.heading,title:party.title,clouds:party.clouds,scene:party.scene,escortLevel,practice:party.practice===true,fixedSkills,escort,damageTrial:party.damageTrial,player,enemy,waves,
    endless:party.endless===true,dropQuality:party.dropQuality,
    links:rules.equippedLinks(bookIds,party.world),schoolProgress:progress,directReduction,extraDiveBlocks};
}
