function makeBattleScene(gl,mode,floor=1,escortLevel=1,onTextureReady,diorama=false){
  const road=mode==='escortRoad',cavern=mode==='secretCavern',tau=2*Math.PI;
  const program=makeProgram(gl,`
    attribute vec3 point, normal, color;
    attribute vec2 coords;
    uniform mat4 clipFromWorld;
    uniform vec3 origin;
    uniform vec2 turn, yaw;
    uniform float meshScale;
    varying vec3 tint, n, world;
    varying vec2 uv;
    vec3 spin(vec3 p){vec3 q=vec3(p.x,p.y*turn.x-p.z*turn.y,p.y*turn.y+p.z*turn.x);return vec3(q.x*yaw.x+q.z*yaw.y,q.y,q.z*yaw.x-q.x*yaw.y);}
    void main(){
      world=spin(point)*meshScale+origin;
      gl_Position=clipFromWorld*vec4(world,1.);
      tint=color;n=spin(normal);uv=coords;
    }`,`
    uniform sampler2D tex;
    uniform vec2 shift;
    uniform float kind, glow, mist, textureStrength, repeatUv;
    uniform vec3 cavernTint;
    varying vec3 tint,n,world;
    varying vec2 uv;
    void main(){
      vec2 p=uv+shift;
      if(kind==2.||kind==3.){
        float edge=1.-smoothstep(0.,1.,length(uv*2.-1.));
        gl_FragColor=vec4(tint,edge*edge*(kind==2.?.72:.40)*(1.+glow));return;
      }
      vec3 haze=mix(vec3(.85,.78,.66),vec3(.62,.69,.66),smoothstep(0.,12.,world.y));
      if(kind==4.){gl_FragColor=vec4(haze,1.);return;}
      vec4 c=texture2D(tex,(kind==1.||kind==6.||kind==7.)?uv:repeatUv==1.?p:fract(p));
      if(kind==7.){gl_FragColor=vec4(c.rgb*(1.+glow),c.a*.82);return;}
      if((kind==1.||kind==6.)&&c.a<.35)discard;
      float light=.51+.41*max(0.,dot(normalize(n),normalize(vec3(-.37,.81,-.45))))
        +.09*max(0.,dot(normalize(n),vec3(.6,.45,.65)));
      vec3 lit=tint*mix(vec3(1.),c.rgb,textureStrength)*(light+glow);
      float fog=mist*smoothstep(11.,36.,world.z);
      if(kind==6.)fog*=.32;
      gl_FragColor=vec4(mix(lit,haze,fog)*cavernTint,1.);
    }`,['point','normal','color','coords']);
  const loc=Object.fromEntries(['clipFromWorld','origin','turn','yaw','meshScale','shift','kind','glow','mist','textureStrength','repeatUv','tex','cavernTint']
    .map(name=>[name,gl.getUniformLocation(program,name)]));
  const anisotropy=gl.getExtension('EXT_texture_filter_anisotropic');
  const powerOfTwo=size=>(size&(size-1))===0;
  function texture(name,strength=1){
    const tex=gl.createTexture(),asset={tex,ready:false,repeat:false,strength};
    gl.bindTexture(gl.TEXTURE_2D,tex);
    gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,1,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array([255,255,255,255]));
    for(const key of [gl.TEXTURE_MIN_FILTER,gl.TEXTURE_MAG_FILTER])gl.texParameteri(gl.TEXTURE_2D,key,gl.LINEAR);
    for(const key of [gl.TEXTURE_WRAP_S,gl.TEXTURE_WRAP_T])gl.texParameteri(gl.TEXTURE_2D,key,gl.CLAMP_TO_EDGE);
    if(name){
      const image=new Image();
      image.onload=()=>{
        gl.bindTexture(gl.TEXTURE_2D,tex);
        gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,image);
        if(powerOfTwo(image.width)&&powerOfTwo(image.height)){
          asset.repeat=!name.endsWith('.png');
          if(asset.repeat)for(const key of [gl.TEXTURE_WRAP_S,gl.TEXTURE_WRAP_T])gl.texParameteri(gl.TEXTURE_2D,key,gl.REPEAT);
          gl.generateMipmap(gl.TEXTURE_2D);
          gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
          if(anisotropy)gl.texParameterf(gl.TEXTURE_2D,anisotropy.TEXTURE_MAX_ANISOTROPY_EXT,
            Math.min(4,gl.getParameter(anisotropy.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
        }
        asset.ready=true;
        onTextureReady?.();
      };
      image.src=(cavern&&window.cavernRuinsArt.images[name])||((road||cavern)&&window.escortRoadArt.images[name])||'battle-art/scenes/'+name;
    }
    return asset;
  }
  const plain=texture();
  const colors={
    grass:[.57,.63,.39],cobble:[.68,.58,.46],curb:[.53,.47,.40],rock:[.47,.49,.43],
    timber:[.43,.25,.15],rosewood:[.66,.38,.24],gold:[.95,.62,.25],cloth:[.77,.64,.43],
    horse:[.78,.60,.43],mane:[.22,.14,.11],cyan:[.27,.95,.95],red:[.78,.20,.14],
    stone:[.56,.53,.49],wall:[.52,.36,.29],bronze:[.53,.35,.16],lacquer:[.62,.19,.16]
  };
  const add=(a,b)=>a.map((v,i)=>v+b[i]);
  const sub=(a,b)=>a.map((v,i)=>v-b[i]);
  const scale=(a,k)=>a.map(v=>v*k);
  const cross=(a,b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
  const unit=a=>scale(a,1/(Math.hypot(...a)||1));
  class Mesh {
    data=[];
    face(a,b,c,tint,uv=[[0,0],[1,0],[1,1]]){
      const n=unit(cross(sub(b,a),sub(c,a)));
      for(const [i,p] of [a,b,c].entries())this.data.push(...p,...n,...tint,...uv[i]);
    }
    quad(a,b,c,d,tint,uv=[[0,0],[1,0],[1,1],[0,1]]){
      this.face(a,b,c,tint,[uv[0],uv[1],uv[2]]);this.face(a,c,d,tint,[uv[0],uv[2],uv[3]]);
    }
    ground(x0,z0,x1,z1,y,tint,tile=1){
      this.quad([x0,y,z0],[x0,y,z1],[x1,y,z1],[x1,y,z0],tint,
        [[x0/tile,z0/tile],[x0/tile,z1/tile],[x1/tile,z1/tile],[x1/tile,z0/tile]]);
    }
    box([x,y,z],[w,h,d],tint){
      const a=x-w/2,b=x+w/2,c=y-h/2,e=y+h/2,f=z-d/2,g=z+d/2;
      const v=[[a,c,f],[b,c,f],[b,e,f],[a,e,f],[a,c,g],[b,c,g],[b,e,g],[a,e,g]];
      for(const [i,j,k,l] of [[0,3,2,1],[4,5,6,7],[0,4,7,3],[1,2,6,5],[3,7,6,2],[0,1,5,4]])
        this.quad(v[i],v[j],v[k],v[l],tint);
    }
    tube(from,to,r0,r1,tint,sides=8){
      const axis=unit(sub(to,from)),u=unit(cross(axis,Math.abs(axis[1])>.9?[1,0,0]:[0,1,0])),v=cross(axis,u);
      for(let i=0;i<sides;i++){
        const radial=index=>add(scale(u,Math.cos(index*tau/sides)),scale(v,Math.sin(index*tau/sides)));
        const a=radial(i),b=radial(i+1),p=add(from,scale(a,r0)),q=add(from,scale(b,r0)),
          r=add(to,scale(b,r1)),s=add(to,scale(a,r1));
        this.quad(p,q,r,s,tint);
        if(r0)this.face(from,q,p,tint);
        if(r1)this.face(to,s,r,tint);
      }
    }
    oval([x,y,z],[rx,ry,rz],tint,sides=9,bands=5){
      const p=(i,j)=>{
        const a=i*tau/sides,b=Math.PI*j/bands;
        return [x+rx*Math.cos(a)*Math.sin(b),y+ry*Math.cos(b),z+rz*Math.sin(a)*Math.sin(b)];
      };
      for(let i=0;i<sides;i++)for(let j=0;j<bands;j++)this.quad(p(i,j),p(i+1,j),p(i+1,j+1),p(i,j+1),tint);
    }
    ring(center,r,width,tint,sides=32){
      const p=(i,radius)=>add(center,[Math.sin(i*tau/sides)*radius,0,Math.cos(i*tau/sides)*radius]);
      for(let i=0;i<sides;i++)this.quad(p(i,r-width),p(i,r),p(i+1,r),p(i+1,r-width),tint);
    }
    upload(asset=plain,kind=0){
      return {count:this.data.length/11,buffer:buffer(gl,gl.ARRAY_BUFFER,new Float32Array(this.data)),asset,kind};
    }
  }
  function draw(mesh,origin=[0,0,0],angle=0,shift=0,glow=0,meshScale=1,yaw=0){
    gl.bindBuffer(gl.ARRAY_BUFFER,mesh.buffer);
    if(mesh.index){
      attribute(gl,0,3,32,0);attribute(gl,1,3,32,12);attribute(gl,3,2,32,24);
      gl.disableVertexAttribArray(2);gl.vertexAttrib3f(2,1,1,1);
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,mesh.index);
    }else{
      attribute(gl,0,3,44,0);attribute(gl,1,3,44,12);attribute(gl,2,3,44,24);attribute(gl,3,2,44,36);
    }
    gl.uniform3fv(loc.origin,origin);gl.uniform2f(loc.turn,Math.cos(angle),Math.sin(angle));
    gl.uniform1f(loc.meshScale,meshScale);gl.uniform2f(loc.yaw,Math.cos(yaw),Math.sin(yaw));
    gl.uniform2f(loc.shift,0,shift);gl.uniform1f(loc.kind,mesh.kind);gl.uniform1f(loc.glow,glow);
    gl.uniform1f(loc.textureStrength,mesh.asset.strength);gl.uniform1f(loc.repeatUv,Number(mesh.asset.repeat));
    bindTexture(gl,0,mesh.asset.tex);
    if(mesh.index)gl.drawElements(gl.TRIANGLES,mesh.count,gl.UNSIGNED_SHORT,0);
    else gl.drawArrays(gl.TRIANGLES,0,mesh.count);
  }
  function ellipse(x,z,tint,kind){
    const m=new Mesh();
    m.quad([-x,.015,-z],[-x,.015,z],[x,.015,z],[x,.015,-z],tint);
    return m.upload(plain,kind);
  }
  const shadow=ellipse(.73,.54,[.11,.075,.061],2);
  const cartX=1.70,cartZ=-1.48,cartScale=.74;
  const cartShadow=road&&!diorama?ellipse(1.5,2.3,[.13,.09,.06],2):null;
  const decode=value=>Uint8Array.from(atob(value),char=>char.charCodeAt(0));
  const render=road?buildRoad():cavern?buildCavern():buildTower();
  function uploadRoadMesh(name,asset,kind=0,art=window.escortRoadArt){
    const mesh=art.meshes[name],indices=decode(mesh.indices),vertices=decode(mesh.vertices);
    return {buffer:buffer(gl,gl.ARRAY_BUFFER,vertices),index:buffer(gl,gl.ELEMENT_ARRAY_BUFFER,indices),
      count:indices.length/2,asset,kind};
  }
  function buildCavern(){
    const slate=[.39,.44,.53],basalt=[.31,.36,.47],cyan=[.33,.94,1];
    const rock=uploadRoadMesh('stone_003',texture('stone_003.jpg',.85));
    const tree=uploadRoadMesh('tree_001',texture('tree_001.png',.92),1);
    const art=window.cavernRuinsArt;
    const assets=Object.fromEntries(Object.keys(art.meshes).map(name=>{
      const array=name==='magic_array';
      return [name,uploadRoadMesh(name,texture(name+(array?'.png':'.jpg')),array?7:0,art)];
    }));
    const {cave_ground:terrain,cave_cliff:cliff,stone_dais:dais,stone_pagoda:pagoda,treasure_chest:chest,magic_array:array}=assets;
    // The extracted chest is one indexed mesh. Its lid geometry sits above the seam.
    const chestVertices=new Float32Array(decode(art.meshes.treasure_chest.vertices).buffer);
    const chestIndices=new Uint16Array(decode(art.meshes.treasure_chest.indices).buffer);
    const lidFaces=[],baseFaces=[];
    for(let i=0;i<chestIndices.length;i+=3){
      const face=chestIndices.subarray(i,i+3);
      const section=face.every(index=>chestVertices[index*8+1]>=1.415)?lidFaces:baseFaces;
      section.push(...face);
    }
    const chestSection=faces=>({...chest,count:faces.length,index:buffer(gl,gl.ELEMENT_ARRAY_BUFFER,new Uint16Array(faces))});
    const chestLid=chestSection(lidFaces),chestBase=chestSection(baseFaces);
    const floor=new Mesh(),crystals=new Mesh(),canopy=new Mesh(),spring=new Mesh(),stairs=new Mesh();
    const random=i=>Math.sin(i*183.17+12.2)*.5+.5;
    floor.ground(-42,-42,42,42,-.96,[.69,.72,.79],9);
    for(let i=0;i<7;i++){
      const x=(random(i+1)-.5)*1.4,z=(random(i+11)-.5)*.8,h=.34+random(i+52)*.9;
      const tip=[x+.28,h,z-.09],body=[x,h*.7,z];
      crystals.tube([x,0,z],body,.17,.13,[.35,.47,.88],5);
      crystals.tube(body,tip,.13,0,[.45,.71,1.0],5);
    }
    for(let i=0;i<36;i++){
      const a=i*2.4,r=.33+random(i+31)*2.18;
      const center=[Math.cos(a)*r,2.5+(2-r)*.40+random(i)*.86,Math.sin(a)*r];
      canopy.oval(center,[.46,.23,.45],scale([.69,.21,.37],.7+random(i+73)*.42),7,4);
      for(let j=0;j<7;j++){
        const seed=i*7+j;
        const at=add(center,[(random(seed+6)-.5)*.92,random(seed+19)*.34,(random(seed+3)-.5)*.92]);
        const radius=.10+random(seed+8)*.12;
        canopy.oval(at,[radius,.075,radius],scale([.97,.44,.58],.69+random(seed+2)*.45),5,3);
      }
    }
    spring.tube([0,.01,0],[0,.2,0],1.85,1.96,basalt,32);
    spring.tube([0,.2,0],[0,.23,0],1.65,1.65,[.12,.64,.68],32);
    spring.ring([0,.24,0],1.87,.16,slate);
    spring.ring([0,.245,0],1.69,.045,cyan);
    for(let i=0;i<8;i++)stairs.box([0,.86-i*.15,i*.37],[1.76,.28,.41],scale(slate,1.16-i*.075));
    const ground=floor.upload(texture('stone_003.jpg',.65));
    const crystal=crystals.upload(),blossoms=canopy.upload(),basin=spring.upload(),steps=stairs.upload(texture('stone_003.jpg'));
    const palette={gold:[1,.67,.21],curse:[.95,.13,.35],jade:[.19,.87,.78],violet:[.56,.26,1],petals:[1,.36,.62]};
    const aura=new Map();
    function glow(tint){
      const key=tint.join(',');
      if(!aura.has(key)){
        const plume=new Mesh();
        plume.quad([-.85,0,0],[.85,0,0],[.52,3.6,0],[-.52,3.6,0],tint);
        aura.set(key,{pool:ellipse(1.8,1.55,tint,3),plume:plume.upload(plain,3)});
      }
      return aura.get(key);
    }
    function gates(forks,[x,z],time){
      for(const fork of forks){
        const yaw=Math.atan2(fork.x-x,fork.z-z);
        const side=fork.x<x?-1:1;
        for(let i=0;i<4;i++){
          const t=.44+i*.14;
          draw(rock,[x+(fork.x-x)*t+(random(i)-.5)*.6,-.34,z+(fork.z-z)*t],0,0,.03,.060+random(i)*.022,yaw+i);
        }
        draw(pagoda,[fork.x-side*1.12,-.12,fork.z-.35],0,0,.20,.42,yaw);
        draw(cliff,[fork.x+side*1.55,-.25,fork.z+.8],0,0,0,.20,yaw+.7);
        draw(crystal,[fork.x+side*.85,-.04,fork.z-.18],0,0,.44,.57);
        const tint=fork.tint.match(/[a-f\d]{2}/gi).map(hex=>parseInt(hex,16)/255);
        const light=glow(tint),pulse=.95+.12*Math.sin(time*2.2+fork.x);
        translucent(()=>{
          draw(light.pool,[fork.x,.08,fork.z],0,0,.18,pulse);
          draw(light.plume,[fork.x,-.2+.16*Math.sin(time*1.8),fork.z+.12],0,0,.08,pulse);
        });
      }
    }
    function props(room,[x,z],time,opened){
      const at=[x,0,z+2.5],pulse=.28+.16*Math.sin(time*2.2);
      const rune=(origin,size,rate=.42)=>draw(array,origin,0,0,pulse,size,time*rate);
      if(room==='peachTree'){
        draw(tree,at,0,0,.10,.36);draw(blossoms,at,0,0,.18);
        translucent(()=>draw(glow(palette.petals).pool,at,0,0,.24,1.45));
      }else if(room==='jadeSpring'){
        draw(basin,at,0,0,pulse);
        translucent(()=>rune([x,.26,z+2.5],.085+.011*Math.sin(time*2)));
      }else if(room==='treasure'||room==='cursedChest'){
        const tint=room==='cursedChest'?palette.curse:palette.gold, light=glow(tint);
        const age=opened==null?1:Math.max(0,time-opened),burst=Math.max(0,1-age/.85);
        if(opened==null)draw(chest,at,0,0,.15,.48,.12);
        else{
          const angle=-1.05*Math.min(1,age/.25),yaw=.12,size=.48;
          const py=1.415,pz=-1.24;
          const shiftY=py*(1-Math.cos(angle))+pz*Math.sin(angle);
          const shiftZ=pz*(1-Math.cos(angle))-py*Math.sin(angle);
          draw(chestBase,at,0,0,.15+burst,size,yaw);
          draw(chestLid,[x+shiftZ*size*Math.sin(yaw),shiftY*size,at[2]+shiftZ*size*Math.cos(yaw)],
            angle,0,.15+burst,size,yaw);
        }
        for(const side of [-1,1])draw(crystal,[x+side*1.34,0,z+2.82],0,0,pulse+burst,.59);
        translucent(()=>{
          draw(light.pool,at,0,0,.35+burst);
          if(burst){
            draw(light.plume,[x,.65,z+2.45],0,0,2.4*burst,1+age);
            rune([x,.08,z+2.5],.065+age*.24,1.8);
          }
        });
      }else if(room==='relic'){
        draw(pagoda,at,0,0,.14,.62);
        translucent(()=>rune([x,.045,z+2.5],.12));
      }else if(room==='earlyExtract'||room==='guardian'){
        const platform=room==='guardian'?[x-2,.055,z+2.5]:[x,.055,z+2.5];
        translucent(()=>{
          draw(glow(palette.jade).pool,platform,0,0,pulse,1.25);
          rune(platform,.12);
        });
        if(room==='guardian'){
          draw(steps,[x+2,0,z+1]);
          translucent(()=>{
            draw(glow(palette.violet).pool,[x+2,.075,z+3.9],0,0,pulse);
            rune([x+2,.095,z+3.9],.085,-.85);
          });
        }
      }else if(room==='hazard'){
        draw(crystal,at,0,0,.65);
        translucent(()=>draw(glow([.26,.82,.47]).plume,at));
      }
    }
    const veins=new Mesh();
    for(let i=0;i<19;i++){
      const x=(random(i+221)-.5)*13,z=(random(i+411)-.5)*13;
      for(let j=0;j<3;j++){
        const a=[x+j*.35,.019,z+Math.sin(i+j)*.33],b=[x+(j+1)*.35,.019,z+Math.sin(i+j+1)*.33];
        veins.quad(a,add(a,[0,0,.033]),add(b,[0,0,.033]),b,i%3?cyan:palette.violet);
      }
    }
    const cracks=veins.upload();
    function chamber([x,z],time,threat){
      draw(dais,[x,-.006,z],0,0,.20,.44);
      draw(cracks,[x,0,z],0,0,.09+threat*.009+.13*Math.sin(time*(2+threat*.037)));
      for(const side of [-1,1])for(let i=0;i<4;i++){
        const edge=x+side*(5.1+random(i+32)*1.13),depth=z-6+i*4.2;
        draw(cliff,[edge,-.53,depth],0,0,.05,.23+random(i)*.07,side*i*.79);
        draw(rock,[edge-side*.58,-.27,depth+1.27],0,0,.02,.11+random(i+19)*.07,i);
        draw(crystal,[edge-side*.94,-.04,depth+1.55],0,0,.38+random(i)*.34,.63+random(i)*.32);
      }
    }
    return (time,_,realm)=>{
      const [x,z]=realm.view;
      draw(ground,[x,0,z]);draw(terrain,[x,-.47,z],0,0,.10);
      chamber(realm.center,time,realm.threat??0);
      if(realm.phase==='moving')chamber([realm.chamber.x,realm.chamber.z],time,realm.threat);
      else if(realm.previous)chamber(realm.previous.center,time,realm.threat);
      if(realm.phase==='moving'&&realm.previous&&realm.travelProgress<=.72){
        gates(realm.previous.forks,realm.previous.center,time);
        props(realm.previous.room,realm.previous.center,time,realm.previous.chestOpened);
      }
      gates(realm.forks,realm.center,time);
      if(realm.phase!=='moving')props(realm.phase==='guardian'?'guardian':realm.room,realm.center,time,realm.chestOpened);
    };
  }
  function buildRoad(){
    const art=window.escortRoadArt, {stride,blocks}=art,cycle=stride*blocks.length;
    const upload=uploadRoadMesh;
    const terrain=texture('shulin_terrain.jpg');
    const land={shulin_flat:upload('shulin_flat',terrain),shulin_hill:upload('shulin_hill',terrain)};
    const lane=new Mesh();
    lane.ground(-3.25,0,3.25,stride,0,[.90,.91,.86],2.625);
    const surface=lane.upload(texture('road_001.jpg'));
    const boulder=upload('stone_003',texture('stone_003.jpg'));
    const trunk=upload('tree_001',texture('tree_001.png'),1);
    const mountain=upload('beijing_001',texture('beijing_001.png'),6);
    const canopy=new Mesh(),white=[1,1,1],uv=[[0,1],[1,1],[1,0],[0,0]];
    canopy.quad([-2.6,0,0],[2.6,0,0],[2.6,5.5,0],[-2.6,5.5,0],white,uv);
    canopy.quad([0,0,-2.6],[0,0,2.6],[0,5.5,2.6],[0,5.5,-2.6],white,uv);
    const leaves=canopy.upload(texture('road-tree.png'),1);
    const skin=texture(escortLevel>=5?'biaoche_003.jpg':escortLevel>=3?'biaoche_002.jpg':'biaoche_001.jpg');
    const wagon=upload('wagon',skin),wheels=['wheelLeft','wheelRight'].map(name=>upload(name,skin));
    const wheelRadii=['wheelLeft','wheelRight'].map(name=>{
      const data=decode(art.meshes[name].vertices),vertices=new Float32Array(data.buffer);
      let radius=0;
      for(let i=0;i<vertices.length;i+=8)radius=Math.max(radius,Math.hypot(vertices[i+1],vertices[i+2]));
      return radius;
    });
    const backdrop=new Mesh();
    backdrop.quad([-95,-28,46],[-95,60,46],[95,60,46],[95,-28,46],white);
    const sky=backdrop.upload(plain,4);

    return (time,scroll)=>{
      draw(sky);
      if(mountain.asset.ready){
        draw(mountain,[-22,3,34],0,0,.25,6);
        draw(mountain,[10,3.4,35],0,0,.16,5.8);
      }
      for(const block of blocks){
        const z=((block.offset-scroll+stride+14)%cycle+cycle)%cycle-stride-14;
        if(z>45)continue;
        draw(land[block.mesh],[-40.5,-15.03,z]);
        draw(surface,[0,0,z]);
        for(const side of [-1,1])for(let i=0;i<7;i++){
          const depth=z+1.4+i*4.35+(side>0?1.55:0);
          const x=side*((side>0?8.7:5.7)+((i+block.offset/stride)%3)*1.35);
          if(i%2===0)draw(boulder,[side*((side>0?8.2:5.9)+i*.66),.1,depth+1.3],0,0,0,.22);
          if(trunk.asset.ready)draw(trunk,[x,-.05,depth],0,0,0,.37+i%3*.045);
          if(leaves.asset.ready)draw(leaves,[x,2.15,depth],0,0,.12,.83+i%3*.13);
        }
      }
      if(diorama)return;
      const phase=scroll/(wheelRadii[0]*cartScale),bounce=.028*Math.sin(phase*2)**2;
      gl.enable(gl.CULL_FACE);
      draw(wagon,[cartX,bounce,cartZ],0,0,.43,cartScale);
      for(const [i,[x,,z]] of art.wheelCenters.entries()){
        const radius=wheelRadii[i]*cartScale;
        draw(wheels[i],[cartX+x*cartScale,radius,cartZ+z*cartScale],scroll/radius,0,.43,cartScale);
      }
      gl.disable(gl.CULL_FACE);
    };
  }
  function buildTower(){
    const tile=texture('tower-floor.jpg'),plaster=texture('tower-wall.jpg'),floorMesh=new Mesh(),walls=new Mesh(),
      details=new Mesh(),rim=new Mesh(),light=new Mesh(),flame=new Mesh();
    const corners=[[-4.8,-8],[4.8,-8],[6.8,-5.5],[6.8,7.2],[4.8,10.5],[-4.8,10.5],[-6.8,7.2],[-6.8,-5.5]];
    for(let i=0;i<corners.length;i++){
      const a=corners[i],b=corners[(i+1)%corners.length];
      const p=[a[0],0,a[1]],q=[b[0],0,b[1]];
      floorMesh.face([0,0,2],q,p,colors.stone,[[0,1],[b[0]/2,b[1]/2],[a[0]/2,a[1]/2]]);
      if(i===0||i===1||i===7)continue;
      const height=[0,9.5,0],width=Math.hypot(...sub(p,q));
      walls.quad(p,q,add(q,height),add(p,height),colors.wall,[[0,0],[width/3,0],[width/3,3],[0,3]]);
      for(const y of [.38,3.15,6.48,9.22])details.tube(add(p,[0,y,0]),add(q,[0,y,0]),.16,.16,colors.timber,4);
      details.box([p[0],4.65,p[2]],[.33,9.3,.35],colors.timber);
      const along=unit(sub(q,p)),inward=[along[2]*-.12,0,along[0]*.12];
      const panel=(x,y)=>add(add(p,inward),add(scale(along,x),[0,y,0]));
      for(let offset=1.03;offset+1.4<width;offset+=2.45){
        light.quad(panel(offset,3.36),panel(offset+1.5,3.36),panel(offset+1.5,6.28),panel(offset,6.28),[.83,.56,.29]);
        for(let j=0;j<=4;j++)details.tube(panel(offset+j*.375,3.31),panel(offset+j*.375,6.34),.041,.041,colors.timber,4);
        for(let y=3.32;y<=6.4;y+=.49)details.tube(panel(offset,y),panel(offset+1.5,y),.047,.047,colors.timber,4);
      }
    }
    details.ring([0,.006,1.15],4.66,.12,colors.bronze,64);
    details.ring([0,.008,1.15],4.39,.047,colors.gold,64);
    details.ring([0,.008,1.15],1.32,.06,colors.bronze,40);
    rim.ring([0,.01,1.15],4.57,.024,colors.gold,64);
    const yin=[.20,.19,.17],yang=[.74,.65,.47],center=[0,.009,1.15];
    for(let i=0;i<32;i++){
      const a=i*tau/32,b=(i+1)*tau/32;
      details.face(center,add(center,[1.12*Math.cos(a),0,1.12*Math.sin(a)]),
        add(center,[1.12*Math.cos(b),0,1.12*Math.sin(b)]),i<16?yin:yang);
    }
    const disk=(x,z,r,y,tint)=>details.tube([x,y-.002,z],[x,y,z],r,r,tint,28);
    disk(.56,1.15,.56,.011,yin);disk(-.56,1.15,.56,.011,yang);
    disk(.56,1.15,.145,.013,yang);disk(-.56,1.15,.145,.013,yin);
    for(let i=0;i<8;i++){
      const a=i*tau/8,u=[Math.sin(a),0,Math.cos(a)],v=[u[2],0,-u[0]];
      for(let j=0;j<3;j++){
        const p=add([0,.009,1.15],scale(u,3.17+j*.22));
        const corner=(x,z)=>add(p,add(scale(v,x),scale(u,z)));
        const line=(x0,x1)=>details.quad(corner(x0,-.055),corner(x0,.055),corner(x1,.055),corner(x1,-.055),colors.bronze);
        if(i&(1<<j))line(-.38,.38);
        else{line(-.38,-.065);line(.065,.38);}
      }
    }
    for(const [x,z] of [[-4.6,-2.2],[4.6,-2.2],[-4.8,3.2],[4.8,3.2],[-3.8,8.6],[3.8,8.6]]){
      const pillar=(a,b,r,s,c)=>details.tube([x,a,z],[x,b,z],r,s,c,12);
      pillar(0,.23,.66,.61,colors.stone);pillar(.23,.48,.61,.43,colors.curb);
      pillar(.48,8.42,.37,.31,colors.lacquer);
      for(const y of [.54,.72,7.84,8.23])pillar(y,y+.11,.39,.39,colors.gold);
      details.box([x,8.51,z],[1.28,.35,.67],colors.timber);
      details.box([x,8.78,z],[1.85,.22,.57],colors.lacquer);
    }
    const braziers=[[-3.4,.4],[3.4,.4],[-3.4,5.8],[3.4,5.8]];
    for(const [x,z] of braziers){
      details.tube([x,0,z],[x,.17,z],.36,.30,colors.bronze);
      details.tube([x,.17,z],[x,.80,z],.17,.24,colors.bronze);
      details.tube([x,.74,z],[x,1.07,z],.24,.53,colors.bronze,12);
      details.tube([x,1.05,z],[x,1.13,z],.55,.53,colors.gold,12);
      details.tube([x,1.131,z],[x,1.135,z],.41,.41,[.19,.12,.084],12);
      for(const h of [-1,1])details.oval([x+h*.48,.96,z],[.14,.145,.16],colors.bronze,7,4);
    }
    const aura=[[1,.50,.17],[.27,1,.84],[.65,.31,1],[1,.76,.25]][Math.min(3,Math.floor((floor-1)/5))];
    flame.tube([0,0,.04],[.13,.78,.12],.28,0,aura,9);
    flame.tube([-.14,0,-.11],[-.24,.49,-.16],.14,0,[1,.65,.23],8);
    flame.tube([.11,0,-.13],[.24,.57,-.19],.14,0,[1,.75,.35],8);
    flame.tube([0,0,-.23],[-.045,.63,-.17],.135,0,[1,.93,.68],8);
    const coals=flame.upload(),pool=ellipse(1.32,1.32,scale(aura,.92),3);
    const stoneFloor=floorMesh.upload(tile),wallMesh=walls.upload(plaster),ornament=details.upload(),seams=rim.upload(),windows=light.upload();
    return time=>{
      draw(stoneFloor);draw(wallMesh);draw(windows,[0,0,0],0,0,.54);draw(ornament);
      draw(seams,[0,0,0],0,0,.48+.32*Math.sin(time*2.4));
      for(const [i,[x,z]] of braziers.entries())draw(coals,[x,1.17+.045*Math.sin(time*13+i),z],.13*Math.sin(time*8+i),0,.6+.32*Math.sin(time*11+i));
      translucent(()=>{for(const [x,z] of braziers)draw(pool,[x,.002,z]);});
    };
  }
  function translucent(render){
    gl.depthMask(false);gl.enable(gl.BLEND);gl.blendFunc(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA);
    render();
    gl.disable(gl.BLEND);gl.depthMask(true);
  }
  return (matrix,time,scroll,actors,realm)=>{
    gl.enable(gl.DEPTH_TEST);gl.disable(gl.CULL_FACE);gl.depthFunc(gl.LESS);gl.useProgram(program);
    gl.uniformMatrix4fv(loc.clipFromWorld,false,matrix);gl.uniform1f(loc.mist,road?1:0);gl.uniform1i(loc.tex,0);
    gl.uniform3fv(loc.cavernTint,cavern?[[.91,.97,1.12],[.99,.85,1.21],[.77,1.04,1.15]][realm.floor]:[1,1,1]);
    render(time,scroll,realm);
    translucent(()=>{
      for(const actor of actors)draw(shadow,[actor.position[0],0,actor.position[2]]);
      if(cartShadow)draw(cartShadow,[cartX,0,cartZ+.42]);
    });
  };
}
