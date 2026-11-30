// Source columns are named in each exported table. An advance and a level together identify a growth row.
function createSkillRules(tables) {
  function rows(name) {
    const {columns,rows}=tables[name];
    return rows.map(values=>Object.fromEntries(columns.map((key,i)=>[key,values[i]])));
  }
  const byId=list=>new Map(list.map(row=>[row.id,row]));
  const books=byId(rows('kungfu_info')), combat=byId(rows('skill_info'));
  const growth=new Map(), levels=rows('skill_lvlup_info');
  for(const row of levels){
    const key=[row.id,row.advance,row.level].join('/');
    if(growth.has(key))throw Error('重复的功法等级 '+key);
    growth.set(key,row);
  }
  const combinations=rows('kungfu_link_info'), recipes=rows('kungfu_compose_info');
  const specialRates=rows('kungfu_compose_special_rate_info'),dropPools=rows('kungfu_compose_special_drop_info');
  function resolve(bookId,advance,level){
    const book=books.get(bookId);
    return book&&growth.get([book.levelup_id,advance,level].join('/'));
  }
  function equippedLinks(ids,world){
    const counts=new Map(),tiers=new Map();
    for(const id of new Set(ids)){
      for(const link of new Set(books.get(id)?.link_id||[]))counts.set(link,(counts.get(link)||0)+1);
    }
    for(const row of combinations){
      if(row.worldid!==world||row.appear_num>(counts.get(row.id)||0))continue;
      if(!tiers.has(row.id)||tiers.get(row.id).rank<row.rank)tiers.set(row.id,row);
    }
    return [...tiers.values()];
  }
  const schools=()=>window.qingyunBookStart?.progression.schools??[];
  const schoolOf=id=>schools().find(school=>school.books.includes(id));
  const schoolName=id=>schoolOf(id)?.name??'通用';
  function schoolProgress(ids){
    const equipped=new Set(ids);
    return schools().map(school=>{
      const count=school.books.filter(id=>equipped.has(id)).length;
      const tier=school.tiers.findLast(row=>row.count<=count);
      const next=school.tiers.find(row=>row.count>count);
      return {school,count,tier,next};
    });
  }
  function schoolEffect(tier){
    if(tier.damagePercent)return '本系书卷伤害 +'+tier.damagePercent+'%';
    if(tier.directReduction)return '主角每次受到直接伤害时抵消最多 '+tier.directReduction+' 点，至少承受 1 点';
    if(tier.extraDiveBlocks)return '镇行符每场多封住 '+tier.extraDiveBlocks+' 次俯冲';
    return '';
  }
  function fixedRecipes(ids){
    const key=ids.join('/');
    return recipes.filter(r=>r.type===5&&[r.value,r.value2,r.value3].filter(Boolean).join('/')===key);
  }
  const iconFor=row=>window.qingyunSkillIcons?.[row?.icon]?.file;
  return {books,combat,levels,combinations,recipes,specialRates,dropPools,resolve,equippedLinks,fixedRecipes,schools,schoolOf,schoolName,schoolProgress,schoolEffect,
    bookIcon:id=>iconFor(books.get(id)),combatIcon:id=>iconFor(combat.get(id))};
}
const skillRules=createSkillRules(window.qingyunSkillTables);
