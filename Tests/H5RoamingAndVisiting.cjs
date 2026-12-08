const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');

const loginDemo=path.join(__dirname,'../QingyunSect/LoginDemo');
const context=vm.createContext({crypto:globalThis.crypto,window:{},atob,btoa,TextDecoder});
for(const file of ['leisure-rules.js','training.js']){
  vm.runInContext(fs.readFileSync(path.join(loginDemo,file),'utf8'),context,{filename:file});
}
vm.runInContext('globalThis.rules=trainingRules',context);
const rules=context.rules;
const asset=file=>fs.readFileSync(path.join(loginDemo,'battle-art',file));
vm.runInContext(asset('actors/roam-swordsman-idle.js').toString(),context);
const groundIdle=context.window.roamSwordsmanIdle;
const swordsman=asset('actors/localSwordsman.glb');
const model=JSON.parse(swordsman.subarray(20,20+swordsman.readUInt32LE(12)));
assert.equal(groundIdle.name,'chr_male_001@jian_idle_xinfa');
const groundBones=new Set();
for(const track of groundIdle.tracks){
  const node=model.nodes[track.node];
  assert.ok(node?.name);
  assert.equal(track.values.length,track.times.length*(track.path==='rotation'?4:3));
  assert.ok(track.times.at(-1)<=groundIdle.duration);
  groundBones.add(node.name);
}
for(const name of ['Bip01 Pelvis','Bip01 L Foot','Bip01 R Foot'])assert.ok(groundBones.has(name));

const now=Date.now();
const json=value=>JSON.parse(JSON.stringify(value));
const fresh=()=>rules.initial(now);
const regionState=(state,region)=>json(rules.roamProgress(state,region.id));
const complete=(state,region,spot)=>rules.change(state,'completeRoamTask',{region:region.id,spot},now);
const claim=(state,region,pct)=>rules.change(state,'claimRoamMilestone',{region:region.id,pct},now);

const legacy={claimed:['ferry','lamps','outerCourt'],tickets:3,pages:5,recruit:'ward',ally:'ward',allyRank:1,realm:2,
  roam:{lotusPond:{tasks:['dew','feed','boar','feed','obsolete'],rewarded:true}}};
rules.sanitize(legacy,now);
assert.equal(legacy.recruit,'ward');
assert.equal(legacy.ally,'ward');
assert.equal(legacy.allyRank,1);
assert.equal(legacy.partners.ward.rank,1);
assert.equal(legacy.partnerBond.ward.bond,55,'Legacy 2-star partner starts at 55 friendship');
assert.equal(rules.ownsPartner(legacy,'adept'),true);
const lotus=rules.roamRegions.lotusPond;
assert.deepEqual(regionState(legacy,lotus).done,['rabbit1','rabbit2','rabbit3']);
assert.equal(regionState(legacy,lotus).percent,100);
assert.equal(regionState(legacy,lotus).rewarded,true);
assert.equal(legacy.roam.goldenSand.recruited,'ward');
for(const spot of lotus.spots)complete(legacy,lotus,spot.id);
assert.equal(legacy.tickets,3,'A paid legacy first clear must not award another ticket');
const partialLegacy=fresh();
partialLegacy.roam={swordTerrace:{tasks:['well','tassel','well'],rewarded:false}};
rules.sanitize(partialLegacy,now);
assert.deepEqual(regionState(partialLegacy,rules.roamRegions.swordTerrace).done,['well']);

const untouched=fresh();
rules.sanitize(untouched,now);
assert.equal(untouched.roamBagAt,now-15*60*1000);
assert.deepEqual(json(rules.previewRoamBag(untouched,now).reward),{cultivation:15,iron:3});

const state=fresh();
state.claimed.push('ferry','outerCourt','invite');
const fixtures={lotusPond:'rabbit',pineRoad:'bell',swordTerrace:'blade',goldenSand:'ward',frostPalace:'healer',
  mapleCourt:'lantern',crimsonGate:'rune',starStele:'seer'};
const regions=Object.values(rules.roamRegions);
assert.equal(Object.keys(rules.roamRegions).length,8);
assert.equal(new Set(regions.map(r=>r.affinity.kind)).size,8,'All 8 regions must have distinct recruitment mechanics');
for(const region of regions){
  const [npc]=region.npcs,id=fixtures[region.id],get=()=>regionState(state,region);
  assert.equal(region.partners.length,1);
  assert.equal(region.npcs.length,1);
  assert.equal(region.partners[0],id);
  assert.equal(npc.id,id);
  assert.equal(region.scenePack,'roam-'+region.id);
  vm.runInContext(asset('scenes/roam/'+region.scenePack+'.js').toString(),context);
  const nav=context.window.roamScenesArt[region.id].nav;
  assert.equal(nav.spots.length,region.spots.length);
  assert.ok(nav.waypoints.length>2);
  assert.equal(nav.grid.heights.length,nav.grid.cols*nav.grid.rows);
  assert.equal(nav.grid.walkable.length,nav.grid.heights.length);
  assert.equal(region.spots.length,3);
  assert.equal(region.reward.tickets,1);
  if(region.affinity.mode==='world'){
    assert.throws(()=>rules.change(state,'completeAffinity',id,now),/结缘考验/);
  }
  assert.throws(()=>claim(state,region,20),/尚未达到/);
  const before=state.tickets;
  for(const [index,spot] of region.spots.entries()){
    complete(state,region,spot.id);
    assert.equal(get().percent,[33,67,100][index]);
    assert.equal(get().completed,index===2);
    assert.equal(get().rewarded,index===2);
    assert.equal(state.tickets,before+Number(index===2));
    if(index<2)assert.throws(()=>claim(state,region,index===0?40:80),/尚未达到/);
    for(const pct of [[20],[40,60],[80,100]][index]){
      assert.match(claim(state,region,pct),/访仙录/);
      assert.throws(()=>claim(state,region,pct),/已经领取/);
    }
  }
  const after=json(state);
  complete(state,region,region.spots[2].id);
  assert.deepEqual(json(state),after);
  assert.deepEqual(get().milestonesClaimed,[20,40,60,80,100]);
  const invalid=json(state);
  invalid.roam[region.id].recruited='adept';
  assert.throws(()=>rules.change(invalid,'visitPartner',id,now),/每境仅可结识/);
  // Test free affinity recruitment (0 tickets spent!) on even indices, and fast ticket recruitment (1 ticket) on odd indices
  if(region.affinity.mode==='trial'||region.id==='lotusPond'||region.id==='swordTerrace'){
    const tBefore=state.tickets;
    assert.match(rules.change(state,'completeAffinity',id,now),/免费结识/);
    assert.equal(state.tickets,tBefore,'Completing unique affinity must recruit for free (0 tickets)');
  }else{
    const tBefore=state.tickets;
    rules.change(state,'visitPartner',id,now);
    assert.equal(state.tickets,tBefore-1);
  }
  assert.equal(state.roam[region.id].recruited,id);
  assert.equal(state.ally,id);
}
for(const id of Object.keys(rules.companions)){
  rules.change(state,'ally',id,now);
  assert.equal(state.ally,id);
  assert.equal(rules.partnerRank(state,id),0);
}
rules.change(state,'ally','healer',now);
state.tickets=2;
rules.change(state,'visitPartner','healer',now);
assert.equal(rules.snapshot(state).allyRank,1);
assert.throws(()=>rules.change(state,'visitPartner','healer',now),/晋升内门/);
assert.equal(state.tickets,1);
state.claimed.push('innerEntered');
// Friendship gate: 3 stars require 相知同修 (80).
assert.throws(()=>rules.change(state,'visitPartner','healer',now),/相知同修/);
assert.equal(state.tickets,1);
const bond=()=>rules.bondInfo(state,'healer');
assert.equal(bond().tier,1,'Fresh recruit starts at 点头之交');
assert.match(rules.change(state,'chatPartner','healer',now),/情谊 \+5/);
assert.throws(()=>rules.change(state,'chatPartner','healer',now),/今日已/);
assert.throws(()=>rules.change(state,'giftPartner',{id:'healer',item:'marrow'},now),/同门道友/);
state.partnerBond.healer.bond=30;
state.marrow=5;state.iron=10;
assert.match(rules.change(state,'giftPartner',{id:'healer',item:'marrow'},now),/正合心意/);
assert.equal(bond().bond,40,'Liked gift gives +10');
rules.change(state,'giftPartner',{id:'healer',item:'iron'},now);
assert.equal(bond().bond,44,'Normal gift gives +4');
assert.equal(state.iron,7);
rules.change(state,'giftPartner',{id:'healer',item:'marrow'},now);
assert.throws(()=>rules.change(state,'giftPartner',{id:'healer',item:'marrow'},now),/3 次/);
assert.equal(rules.snapshot(state).allyBond,0);
state.partnerBond.healer.bond=80;
assert.equal(rules.snapshot(state).allyBond,.1,'相知同修 adds +10% talent effect');
rules.change(state,'visitPartner','healer',now);
assert.equal(rules.snapshot(state).allyRank,2);
assert.equal(state.tickets,0);
assert.equal(bond().bond,100,'Ticket visit grants +20');
state.tickets=1;
assert.throws(()=>rules.change(state,'visitPartner','healer',now),/三星圆满/);
assert.equal(state.tickets,1);
assert.throws(()=>rules.change(state,'claimBondKeepsake','healer',now),/莫逆之交/);
state.partnerBond.healer.bond=150;
const ticketsBefore=state.tickets;
assert.match(rules.change(state,'claimBondKeepsake','healer',now),/专属信物/);
assert.equal(state.tickets,ticketsBefore+1);
assert.throws(()=>rules.change(state,'claimBondKeepsake','healer',now),/莫逆之交/);
state.partnerBond.healer.bond=400;
assert.equal(bond().name,'至交');
const cult=state.cultivation;
rules.change(state,'claimBondTribute','healer',now);
assert.equal(state.cultivation,cult+40);
assert.throws(()=>rules.change(state,'claimBondTribute','healer',now),/至交/);

const saved=json(state);
rules.sanitize(saved,now);
assert.equal(rules.snapshot(saved).ally,'healer');
assert.equal(rules.snapshot(saved).allyRank,2);
assert.equal(regionState(saved,lotus).rewarded,true);
assert.deepEqual(regionState(saved,lotus).milestonesClaimed,[20,40,60,80,100]);
const starterBag=rules.previewRoamBag(saved,now);
assert.equal(starterBag.ticks,3);
assert.equal(starterBag.scale,9);
assert.deepEqual(json(starterBag.reward),{cultivation:135,iron:27});
const cultivation=saved.cultivation,iron=saved.iron;
assert.match(rules.change(saved,'claimRoamBag',null,now),/云游拾遗/);
assert.equal(saved.cultivation,cultivation+135);
assert.equal(saved.iron,iron+27);
assert.throws(()=>rules.change(saved,'claimRoamBag',null,now),/仍在积攒/);
const cap=rules.previewRoamBag(saved,now+7*60*60*1000);
assert.equal(cap.ticks,72);
assert.equal(cap.reward.starstone,12);
const stones=saved.starstone;
rules.change(saved,'claimRoamBag',null,now+7*60*60*1000);
assert.equal(saved.starstone,stones+12);
assert.equal(rules.previewRoamBag(saved,now+7*60*60*1000).ticks,0);
const partial=now+31*60*1000;
rules.change(untouched,'claimRoamBag',null,partial);
assert.equal(rules.previewRoamBag(untouched,partial).nextIn,4*60*1000);

const tutorial=fresh();
tutorial.claimed.push('invite');
tutorial.tickets=1;
rules.change(tutorial,'recruit',undefined,now);
assert.ok(['blade','ward'].includes(tutorial.recruit));
assert.equal(tutorial.ally,tutorial.recruit);
assert.equal(tutorial.partners[tutorial.recruit].rank,0);
assert.equal(tutorial.tickets,0);
assert.equal(tutorial.roam[rules.partnerRegion(tutorial.recruit).id].recruited,tutorial.recruit);
console.log('Roaming integration passed: legacy saves, eight regions, one resident per region, rewards, all nine allies, and Chapter 2 recruitment.');
