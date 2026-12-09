function makeBattleScene(gl,mode,floor=1,escortLevel=1,onTextureReady,hasWagon=true,roadTint=[1,1,1],region=null){
  const road=mode==='escortRoad',cavern=mode==='secretCavern',roaming=mode==='roamWorld',tau=2*Math.PI;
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
      if(kind==9.){
        float radius=length(uv*2.-1.);
        float rim=smoothstep(.70,.86,radius)*(1.-smoothstep(.91,1.,radius));
        gl_FragColor=vec4(tint,rim*.67);return;
      }
      if(kind==8.){
        float cloud=sin(uv.x*23.+shift.y)+.5*sin(uv.x*47.-shift.y*.63);
        float edge=sin(uv.x*3.14159)*sin(uv.y*3.14159);
        gl_FragColor=vec4(tint,clamp(edge*(.65+.21*cloud)*glow,0.,.85));return;
      }
      vec3 haze=mix(vec3(.88,.84,.74),vec3(.56,.69,.68),smoothstep(-1.,14.,world.y));
      if(kind==4.){gl_FragColor=vec4(haze,1.);return;}
      vec4 c=texture2D(tex,(kind==1.||kind==6.||kind==7.)?uv:repeatUv==1.?p:fract(p));
      if(kind==7.){gl_FragColor=vec4(c.rgb*(1.+glow),c.a*.82);return;}
      if((kind==1.||kind==6.)&&c.a<.35)discard;
      vec3 norm=normalize(n);
      float sun=max(0.,dot(norm,normalize(vec3(-.42,.84,-.34))));
      float rim=max(0.,dot(norm,normalize(vec3(.58,.42,.68))));
      float ao=mix(.84,1.,smoothstep(-.05,1.15,world.y));
      vec3 lightCol=(vec3(.44,.48,.50)+vec3(.62,.57,.47)*sun+vec3(.13,.16,.17)*rim)*ao;
      vec3 lit=tint*mix(vec3(1.),c.rgb,textureStrength)*(lightCol+vec3(glow));
      float fog=mist*smoothstep(13.,42.,world.z);
      if(kind==6.)fog*=.36;
      gl_FragColor=vec4(mix(lit,haze,fog)*cavernTint,1.);
    }`,['point','normal','color','coords']);
  const loc=Object.fromEntries(['clipFromWorld','origin','turn','yaw','meshScale','shift','kind','glow','mist','textureStrength','repeatUv','tex','cavernTint']
    .map(name=>[name,gl.getUniformLocation(program,name)]));
  const anisotropy=gl.getExtension('EXT_texture_filter_anisotropic');
  const powerOfTwo=size=>(size&(size-1))===0;
  function texture(name,strength=1,towerTexture=false,linear=false,source=null,noMipmaps=false){
    const tex=gl.createTexture(),asset={tex,ready:false,repeat:false,strength};
    gl.bindTexture(gl.TEXTURE_2D,tex);
    gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,1,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array([255,255,255,255]));
    for(const key of [gl.TEXTURE_MIN_FILTER,gl.TEXTURE_MAG_FILTER])gl.texParameteri(gl.TEXTURE_2D,key,gl.LINEAR);
    for(const key of [gl.TEXTURE_WRAP_S,gl.TEXTURE_WRAP_T])gl.texParameteri(gl.TEXTURE_2D,key,gl.CLAMP_TO_EDGE);
    if(name){
      const image=new Image();
      image.onload=()=>{
        gl.bindTexture(gl.TEXTURE_2D,tex);
        const flip=towerTexture?gl.getParameter(gl.UNPACK_FLIP_Y_WEBGL):false;
        const premultiply=towerTexture?gl.getParameter(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL):false;
        if(towerTexture){
          gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL,false);
          gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL,false);
        }
        const conversion=linear?gl.getParameter(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL):null;
        if(linear)gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL,gl.NONE);
        gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,image);
        if(linear)gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL,conversion);
        if(towerTexture){
          gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL,flip);
          gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL,premultiply);
        }
        if(!linear&&!noMipmaps&&powerOfTwo(image.width)&&powerOfTwo(image.height)){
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
      const towerKey=towerTexture&&name.startsWith('tower/')?name.slice(6):name;
      const embedded=window.escortRoadArt?.images?.[name]||window.cavernRuinsArt?.images?.[name]||
        window.towerArenasArt?.images?.[towerKey];
      if(source||embedded||location.protocol!=='file:')image.src=source||embedded||'battle-art/scenes/'+name;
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
  const roamRing=roaming?ellipse(1,1,[1,.77,.36],9):null;
  const residentRing=roaming?ellipse(1,1,[.47,.96,.72],9):null;
  const footstep=roaming?ellipse(.58,1,[1,.75,.28],3):null;
  const cartX=1.70,cartZ=-1.48,cartScale=.74;
  const horseZ=cartZ+2.38*cartScale;
  const cartShadow=road&&hasWagon?ellipse(1.5,2.3,[.13,.09,.06],2):null;
  const horseShadow=road&&hasWagon?ellipse(.74,1.36,[.11,.08,.055],2):null;
  const decode=value=>Uint8Array.from(atob(value),char=>char.charCodeAt(0));
  const render=road?buildRoad():cavern?buildCavern():roaming?buildRoamScene(region.id):buildTower();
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
    function chamber([x,z]){
      draw(dais,[x,-.006,z],0,0,.20,.44);
      for(const side of [-1,1])for(let i=0;i<3;i++){
        const edge=x+side*(6.15+random(i+32)*.85),depth=z-2.2+i*3.4;
        draw(cliff,[edge,-.53,depth],0,0,.05,.16+random(i)*.045,side*i*.79);
        draw(rock,[edge-side*.75,-.27,depth+.9],0,0,.02,.11+random(i+19)*.07,i);
        draw(crystal,[edge-side*1.15,-.04,depth+1.1],0,0,.38+random(i)*.34,.63+random(i)*.32);
      }
    }
    return (time,_,realm)=>{
      const [x,z]=realm.view;
      draw(ground,[x,0,z]);draw(terrain,[x,-.47,z],0,0,.10);
      if(realm.phase==='moving'){
        chamber([realm.chamber.x,realm.chamber.z+3.5]);
        if(realm.previous&&realm.travelProgress<=.78){
          chamber(realm.previous.center);
          gates(realm.previous.forks,realm.previous.center,time);
          props(realm.previous.room,realm.previous.center,time,realm.previous.chestOpened);
        }
      }else chamber(realm.center);
      gates(realm.forks,realm.center,time);
      if(realm.phase!=='moving')props(realm.phase==='guardian'?'guardian':realm.room,realm.center,time,realm.chestOpened);
    };
  }
  function buildRoad(){
    const art=window.escortRoadArt, {stride,blocks}=art,cycle=stride*blocks.length;
    const upload=uploadRoadMesh;
    const terrain=texture('shulin_terrain.jpg');
    const land={shulin_flat:upload('shulin_flat',terrain),shulin_hill:upload('shulin_hill',terrain)};
    const meadow=new Mesh();
    meadow.ground(-95,-24,95,72,-.08,[.54,.64,.46],14);
    const meadowSurface=meadow.upload(terrain);
    const lane=new Mesh();
    lane.ground(-3.25,0,3.25,stride,0,[.98,.93,.84],2.625);
    const surface=lane.upload(texture('road_001.jpg'));

    // Raised carved stone curbs + mossy earth shoulders along both sides of the road
    const edging=new Mesh();
    const curbCol=[.62,.60,.54],curbDark=[.45,.44,.39],shoulderCol=[.46,.48,.34];
    for(const side of [-1,1]){
      const cx=side*3.38;
      // Soft mossy dirt shoulder tapering outside the curb
      edging.quad([side*3.22,-.01,0],[side*3.22,-.01,stride],[side*4.85,-.065,stride],[side*4.85,-.065,0],shoulderCol);
      // Segmented carved stone curb blocks
      const segs=12,segLen=stride/segs;
      for(let s=0;s<segs;s++){
        const z0=s*segLen,zc=z0+segLen*.5;
        const shade=s%2?curbCol:curbDark;
        edging.box([cx,.075,zc],[.34,.16,segLen-.07],shade);
      }
    }
    const roadEdging=edging.upload(plain);

    // Carved wooden lantern post + warm glowing amber paper lantern + ground light pool
    const postMesh=new Mesh();
    postMesh.box([0,.16,0],[.34,.32,.34],[.54,.53,.48]); // stone plinth
    postMesh.tube([0,.30,0],[0,2.55,0],.085,.068,colors.timber,7); // main post
    postMesh.box([0,2.58,0],[.26,.12,.26],[.30,.20,.14]); // post cap
    postMesh.tube([0,2.32,0],[.58,2.40,0],.052,.042,colors.timber,6); // overhang arm
    postMesh.tube([0,1.96,0],[.34,2.35,0],.036,.032,colors.timber,5); // diagonal brace
    postMesh.tube([.52,2.38,0],[.52,2.14,0],.018,.018,colors.bronze,5); // lantern hanger
    postMesh.box([.52,2.10,0],[.28,.07,.28],[.28,.17,.12]); // lantern roof
    postMesh.box([.52,1.66,0],[.22,.06,.22],[.28,.17,.12]); // lantern base
    const lanternPost=postMesh.upload(plain);

    const lampMesh=new Mesh();
    lampMesh.oval([.52,1.88,0],[.15,.22,.15],[1.0,.78,.36],8,5);
    const lanternLamp=lampMesh.upload(plain);
    const lanternGlow=ellipse(1.25,1.25,[1.0,.78,.36],3);

    // Roadside wooden guardrail & stone milepost + foliage tuft
    const fenceMesh=new Mesh();
    fenceMesh.tube([0,0,-1.6],[0,.78,-1.6],.065,.055,colors.timber,6);
    fenceMesh.tube([0,0,1.6],[0,.78,1.6],.065,.055,colors.timber,6);
    fenceMesh.tube([0,.62,-1.75],[0,.62,1.75],.045,.045,colors.rosewood,6);
    fenceMesh.tube([0,.34,-1.75],[0,.34,1.75],.038,.038,colors.timber,6);
    const guardrail=fenceMesh.upload(plain);

    const bushMesh=new Mesh();
    const leafA=[.30,.46,.24],leafB=[.40,.54,.28],blossom=[.92,.72,.38];
    bushMesh.oval([0,.22,0],[.48,.28,.44],leafA,7,4);
    bushMesh.oval([.28,.18,.18],[.32,.22,.30],leafB,6,4);
    bushMesh.oval([-.24,.16,-.14],[.30,.20,.28],leafB,6,4);
    bushMesh.oval([.10,.42,.08],[.10,.08,.10],blossom,5,3);
    bushMesh.oval([-.18,.34,.14],[.09,.07,.09],[.90,.46,.34],5,3);
    const roadBush=bushMesh.upload(plain);
    const propShadow=ellipse(1.05,1.05,[.10,.08,.06],2);

    // Floating sunlit dust motes / falling petals
    const moteMesh=new Mesh();
    moteMesh.oval([0,0,0],[.055,.035,.055],[1.0,.90,.62],5,3);
    const sunMote=moteMesh.upload(plain);

    // Articulated 3D Escort Warhorse (枣红骏马) + twin shafts & harness
    const coat=[.54,.26,.14],coatLight=[.66,.36,.20],coatDark=[.38,.17,.09],
      maneCol=[.16,.10,.08],hoofCol=[.14,.11,.10],saddleRed=[.72,.17,.14],
      saddleGold=[.94,.72,.28],leather=[.28,.17,.10],whiteBlaze=[.92,.88,.80];
    const horseBodyMesh=new Mesh();
    // Torso: chest, barrel, hindquarters
    horseBodyMesh.oval([0,1.04,.44],[.34,.34,.36],coat,10,6);
    horseBodyMesh.oval([0,1.02,.02],[.31,.32,.52],coatLight,10,6);
    horseBodyMesh.oval([0,1.05,-.44],[.33,.33,.36],coat,10,6);
    // Neck & head facing +Z
    horseBodyMesh.tube([0,1.16,.52],[0,1.62,.86],.23,.14,coat,9);
    horseBodyMesh.oval([0,1.64,.96],[.13,.15,.22],coat,8,5);
    horseBodyMesh.tube([0,1.61,1.04],[0,1.49,1.30],.12,.085,coatLight,8); // snout
    horseBodyMesh.oval([0,1.48,1.31],[.08,.075,.07],coatDark,7,4); // muzzle
    horseBodyMesh.box([0,1.61,1.15],[.045,.045,.20],whiteBlaze); // forehead blaze
    // Ears
    horseBodyMesh.tube([-.08,1.74,.92],[-.11,1.91,.96],.036,.010,coatDark,5);
    horseBodyMesh.tube([.08,1.74,.92],[.11,1.91,.96],.036,.010,coatDark,5);
    // Flowing dark mane along neck crest
    for(let k=0;k<5;k++){
      const f=k/4;
      horseBodyMesh.oval([0,1.30+f*.42,.46+f*.42],[.055,.11,.11],maneCol,6,4);
    }
    // Crimson & gold Xianxia saddle blanket + gilded collar + bridle
    horseBodyMesh.box([0,1.26,.02],[.68,.18,.62],saddleRed);
    horseBodyMesh.box([0,1.20,.02],[.70,.055,.66],saddleGold);
    horseBodyMesh.box([0,1.36,.02],[.46,.07,.44],leather);
    // Harness chest collar (挽具胸带) + brass rings
    horseBodyMesh.tube([-.32,1.04,.58],[0,.92,.78],.055,.055,leather,6);
    horseBodyMesh.tube([.32,1.04,.58],[0,.92,.78],.055,.055,leather,6);
    horseBodyMesh.oval([0,.92,.79],[.07,.07,.05],saddleGold,6,4);
    horseBodyMesh.tube([-.12,1.56,1.14],[.12,1.56,1.14],.024,.024,saddleGold,5); // bridle
    // Twin wooden shafts (双辕木) reaching back to the wagon + reins
    for(const side of [-1,1]){
      horseBodyMesh.tube([side*.38,.96,.56],[side*.56,.78,-1.55],.042,.050,colors.timber,6);
      horseBodyMesh.tube([side*.38,.96,.56],[side*.34,1.24,.12],.026,.026,leather,5); // collar strap
      horseBodyMesh.tube([side*.11,1.54,1.14],[side*.30,1.26,-.95],.014,.014,leather,4); // rein
    }
    horseBodyMesh.tube([-.52,.78,-1.28],[.52,.78,-1.28],.040,.040,colors.rosewood,6); // hitch crossbar
    const horseBody=horseBodyMesh.upload(plain);

    // Articulated horse leg (pivoted at hip/shoulder [0,0,0] extending down to y=-0.92)
    function buildHorseLeg(isBack){
      const leg=new Mesh();
      const topR=isBack?.125:.105,kneeZ=isBack?-.05:.03;
      leg.tube([0,0,0],[0,-.44,kneeZ],topR,.068,coat,7);
      leg.tube([0,-.44,kneeZ],[0,-.82,0],.062,.048,coatDark,7);
      leg.tube([0,-.74,0],[0,-.84,0],.052,.052,whiteBlaze,6); // white fetlock sock
      leg.tube([0,-.83,0],[0,-.92,.02],.055,.062,hoofCol,6); // hoof
      return leg.upload(plain);
    }
    const legFront=buildHorseLeg(false),legBack=buildHorseLeg(true);

    // Articulated swishing horse tail (pivoted at rump [0,0,0])
    const tailMesh=new Mesh();
    tailMesh.tube([0,0,0],[0,-.28,-.22],.065,.09,maneCol,6);
    tailMesh.tube([0,-.28,-.22],[0,-.66,-.34],.085,.035,maneCol,6);
    const horseTail=tailMesh.upload(plain);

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
        draw(mountain,[-22,3,34],0,0,.22,6);
        draw(mountain,[10,3.4,35],0,0,.15,5.8);
        draw(mountain,[-6,4.2,40],0,0,.12,6.4);
      }
      draw(meadowSurface);
      const lampPools=[];
      for(const block of blocks){
        const z=((block.offset-scroll+stride+14)%cycle+cycle)%cycle-stride-14;
        if(z>45)continue;
        draw(land[block.mesh],[-40.5,-15.03,z]);
        draw(surface,[0,0,z]);
        draw(roadEdging,[0,0,z]);
        for(const side of [-1,1]){
          // Roadside lanterns (2 per block per side)
          for(let l=0;l<2;l++){
            const lz=z+4.2+l*15.75+(side>0?7.8:0);
            if(lz<-10||lz>42)continue;
            const lx=side*3.86,yaw=side>0?Math.PI:0;
            draw(lanternPost,[lx,0,lz],0,0,0,1,yaw);
            const flicker=.88+.16*Math.sin(time*3.2+lz*.7);
            draw(lanternLamp,[lx,0,lz],0,0,flicker,1,yaw);
            lampPools.push([lx-side*.52,lz,flicker]);
          }
          // Wooden guardrails & bushes along shoulders
          for(let f=0;f<3;f++){
            const fz=z+1.8+f*10.5+(side>0?4.5:0);
            if(fz<-10||fz>42)continue;
            draw(guardrail,[side*3.72,0,fz],0,0,0,1);
            draw(roadBush,[side*(4.25+(f%2)*.45),-.02,fz+2.1],0,0,0,.85+(f%2)*.22,f*1.1);
          }
          for(let i=0;i<7;i++){
            const depth=z+1.4+i*4.35+(side>0?1.55:0);
            const treeEdge=hasWagon?(side>0?8.7:5.7):(side>0?6.0:5.7);
            const boulderEdge=hasWagon?(side>0?8.2:5.9):(side>0?6.0:5.9);
            const x=side*(treeEdge+((i+block.offset/stride)%3)*1.35);
            if(i%2===0)draw(boulder,[side*(boulderEdge+i*.66),.1,depth+1.3],0,0,0,.22);
            if(trunk.asset.ready)draw(trunk,[x,-.05,depth],0,0,0,.37+i%3*.045);
            if(leaves.asset.ready)draw(leaves,[x,2.15,depth],0,0,.12,.83+i%3*.13);
          }
        }
      }
      // Warm lantern pools & sunlit floating motes
      translucent(()=>{
        for(const [px,pz,fl] of lampPools)draw(lanternGlow,[px,.018,pz],0,0,fl*.35,1.05);
        for(let m=0;m<10;m++){
          const mz=((m*4.7-scroll*.55+time*1.4)%34+34)%34-4;
          const mx=Math.sin(time*.9+m*2.1)*3.6;
          const my=.9+((m*1.3+Math.sin(time*1.3+m)*.45)%2.4);
          draw(sunMote,[mx,my,mz],time*1.2+m,0,.65,.85,time+m);
        }
      });
      if(!hasWagon)return;
      const phase=scroll/(wheelRadii[0]*cartScale),bounce=.028*Math.sin(phase*2)**2;
      gl.enable(gl.CULL_FACE);
      draw(wagon,[cartX,bounce,cartZ],0,0,.32,cartScale);
      for(const [i,[x,,z]] of art.wheelCenters.entries()){
        const radius=wheelRadii[i]*cartScale;
        draw(wheels[i],[cartX+x*cartScale,radius,cartZ+z*cartScale],scroll/radius,0,.32,cartScale);
      }
      gl.disable(gl.CULL_FACE);
      // Articulated Escort Horse pulling the wagon in front!
      const trot=scroll*2.35,horseBob=.048*Math.abs(Math.sin(trot)),headPitch=.045*Math.sin(trot*2);
      const strideA=.38*Math.sin(trot),strideB=-strideA;
      draw(horseBody,[cartX,horseBob,horseZ],headPitch,0,.06,1);
      draw(legFront,[cartX-.22,.92+horseBob,horseZ+.44],strideA,0,.06,1);
      draw(legFront,[cartX+.22,.92+horseBob,horseZ+.44],strideB,0,.06,1);
      draw(legBack,[cartX-.22,.94+horseBob,horseZ-.44],strideB,0,.06,1);
      draw(legBack,[cartX+.22,.94+horseBob,horseZ-.44],strideA,0,.06,1);
      draw(horseTail,[cartX,1.12+horseBob,horseZ-.74],.12+.14*Math.sin(trot*1.5),0,.06,1,.18*Math.sin(time*4.2));
    };
  }
  function buildRoamScene(regionId){
    const art=window.roamScenesArt?.[regionId];
    if(!art)throw Error('缺少游历场景 '+regionId);
    const skyColors={
      frostPalace:[[.26,.36,.54],[.10,.16,.30]],
      mapleCourt:[[.77,.82,.88],[.50,.63,.79]]
    };
    return buildLightmapped(art,skyColors[regionId]??art.skyColors,regionId);
  }
  function buildTower(){
    const arenaId=[5002,5001,5004][Math.floor((Math.max(1,Math.min(300,floor))-1)/50)%3];
    const skyColors={
      5002:[[.79,.86,.94],[.40,.58,.77]],5001:[[.77,.88,.88],[.39,.60,.69]],5004:[[.70,.79,.83],[.37,.48,.62]]
    };
    return buildLightmapped(window.towerArenasArt[arenaId],skyColors[arenaId]);
  }
  function buildLightmapped(art,skyColors,regionId){
    const roamingScene=Boolean(regionId);
    const lightmappedProgram=makeProgram(gl,`
      attribute vec3 point,normal;
      attribute vec2 coords,lightCoords;
      uniform mat4 clipFromWorld;
      uniform vec3 offset;
      uniform float kind,time,phase;
      varying vec3 world,n;
      varying vec2 uv,lmUv;
      void main(){
        world=point+offset;n=normal;uv=coords;lmUv=lightCoords;
        if(kind==3.){uv=point.xy;gl_Position=vec4(point.xy,.9999,1.);return;}
        if(kind==4.){
          world.x+=sin(time*.23+phase)*2.4;
          world.z+=cos(time*.16+phase)*1.2;
        }
        if(kind==5.){
          world.x+=sin(time*5.+phase+coords.y*3.)*(1.-coords.y)*.14;
          world.y=offset.y+point.y*(1.+.13*sin(time*8.+phase));
        }
        gl_Position=clipFromWorld*vec4(world,1.);
      }`,`
      uniform sampler2D albedo,lightmap;
      uniform float kind,radiance,cutoff,repeatUV,time,phase,textured;
      uniform bool lightmapOn,roamingScene;
      uniform vec3 tint,skyLow,skyHigh,focusPos,eyeWorld,ambientFloor;
      varying vec3 world,n;
      varying vec2 uv,lmUv;
      vec3 linearToDisplay(vec3 c){return pow(max(c,vec3(0.)),vec3(1./2.2));}
      void main(){
        if(kind==3.){
          vec3 sky=mix(skyLow,skyHigh,smoothstep(-.4,1.,uv.y));
          gl_FragColor=vec4(sky,1.);return;
        }
        if(kind==4.){
          vec2 p=world.xz*vec2(.033,.041)+vec2(time*.012,-time*.006);
          float noise=texture2D(albedo,fract(p*.19)).r*.64
            +texture2D(albedo,fract(p*.43+vec2(.28,.39))).r*.26
            +texture2D(albedo,fract(p*.88)).r*.10;
          float edge=smoothstep(0.,6.,world.z)*(1.-smoothstep(70.,96.,world.z));
          vec2 margin=min(uv,1.-uv);
          float fade=smoothstep(0.,.34,margin.x)*smoothstep(0.,.32,margin.y);
          float opacity=(.055+.30*smoothstep(.22,.68,noise))*edge*fade;
          gl_FragColor=vec4(mix(skyLow,vec3(.97,.99,1.),smoothstep(.15,.70,noise)),opacity);return;
        }
        if(kind==5.){
          float height=1.-uv.y;
          float flicker=.78+.22*sin(time*9.+height*12.+phase);
          float x=(uv.x-.5)*2.+sin(height*7.-time*4.+phase)*height*.28;
          float plume=exp(-x*x/(.055+.38*(1.-height)*(1.-height)));
          float envelope=smoothstep(0.,.14,height)*(1.-smoothstep(.43,1.,height));
          vec4 detail=texture2D(albedo,vec2(uv.x,fract(uv.y-time*.29)));
          float mask=mix(1.,mix(.48,1.,max(detail.a*.5,max(detail.r,max(detail.g,detail.b)))),textured);
          vec3 color=mix(tint,vec3(1.,.98,.83),plume*(1.-height)*.8);
          gl_FragColor=vec4(color,plume*envelope*flicker*mask*.86);return;
        }
        vec4 texel=texture2D(albedo,repeatUV==1.?fract(uv):uv);
        if((kind==1.||kind==2.)&&texel.a<cutoff)discard;
        vec3 mist=mix(skyLow,skyHigh,roamingScene?.22:.24);
        float dist=length(world.xz-focusPos.xz);
        float haze=roamingScene?smoothstep(20.,46.,dist)*.80:smoothstep(11.,70.,world.z)*.76;
        if(kind==2.||kind==7.){
          vec2 margin=min(uv,1.-uv);
          float edge=smoothstep(0.,.16,margin.x)*smoothstep(0.,.17,margin.y);
          float alpha=kind==7.?texel.a*edge:1.;
          gl_FragColor=vec4(mix(texel.rgb*tint,mist,.23+haze*.55),alpha);return;
        }
        if(kind==6.){
          if(roamingScene){
            float a=texture2D(albedo,fract(world.xz*.12+vec2(time*.02,time*.014))).r;
            float b=texture2D(albedo,fract(world.xz*.21-vec2(time*.015,time*.022))).r;
            float wave=(a+b)*.5;
            vec3 normal=normalize(vec3((a-.5)*.19,1.,(b-.5)*.19));
            vec3 viewDir=normalize(eyeWorld-world);
            float fresnel=pow(1.-clamp(dot(normal,viewDir),0.,1.),3.);
            vec3 water=mix(tint*.90,mix(skyLow,skyHigh,.45),.35+.25*wave);
            water=mix(water,skyHigh,.20*fresnel);
            water+=vec3(1.,.91,.73)*.17*pow(max(0.,dot(reflect(-normalize(vec3(-.42,.78,-.46)),normal),viewDir)),38.);
            gl_FragColor=vec4(mix(water,mist,haze),mix(.82,.94,haze));return;
          }
          float ripple=sin(world.x*4.+world.z*3.+time*.8)*sin(world.z*5.-time*.6);
          gl_FragColor=vec4(mix(tint+ripple*.013,mist,.27+haze),1.);return;
        }
        vec3 norm=normalize(n);
        float sun=max(0.,dot(norm,normalize(vec3(-.42,.78,-.46))));
        vec3 hemi=mix(vec3(.45,.48,.52),vec3(.84,.87,.92),norm.y*.5+.5);
        vec3 indirect=lightmapOn
          ?max(ambientFloor,texture2D(lightmap,lmUv).rgb*radiance)
          :hemi+sun*vec3(.42,.37,.29);
        vec3 lit=linearToDisplay(pow(texel.rgb*tint,vec3(2.2))*indirect);
        gl_FragColor=vec4(mix(lit,mist,haze),1.);
      }`,['point','normal','coords','lightCoords']);
    const uniforms=Object.fromEntries(['clipFromWorld','offset','kind','time','phase','albedo','lightmap',
      'radiance','cutoff','repeatUV','textured','lightmapOn','tint','skyLow','skyHigh','focusPos','eyeWorld','ambientFloor','roamingScene']
      .map(name=>[name,gl.getUniformLocation(lightmappedProgram,name)]));
    const images=new Map();
    function image(name,linear=false,isCloudNoise=false){
      if(!name)return plain;
      const key=JSON.stringify([name,linear,isCloudNoise]);
      if(!images.has(key)){
        const source=roamingScene?art.images[name]:null;
        if(roamingScene&&!source)throw Error('缺少游历贴图 '+name);
        images.set(key,texture(roamingScene?name:'tower/'+name,1,true,linear,source,isCloudNoise));
      }
      return images.get(key);
    }
    const atlas=image(art.lightmap,true),effectImage=image(art.fxImage);
    const kinds={solid:0,cutout:1,backdrop:2,cloud:4,water:6,billboard:7};
    const batches=art.batches.map(batch=>{
      const indices=decode(batch.indices);
      return {...batch,vertices:buffer(gl,gl.ARRAY_BUFFER,decode(batch.vertices)),
        indices:buffer(gl,gl.ELEMENT_ARRAY_BUFFER,indices),count:indices.length/2,
        kind:kinds[batch.kind],asset:image(batch.image,false,Boolean(batch.cloud3D))};
    });
    function upload(vertices,indices,kind,asset){
      return {vertices:buffer(gl,gl.ARRAY_BUFFER,new Float32Array(vertices)),
        indices:buffer(gl,gl.ELEMENT_ARRAY_BUFFER,new Uint16Array(indices)),count:indices.length,kind,asset};
    }
    const vertex=(x,y,z,u,v)=>[x,y,z,0,1,0,u,v,0,0];
    const sky=upload([...vertex(-1,-1,0,0,0),...vertex(3,-1,0,0,0),...vertex(-1,3,0,0,0)],[0,1,2],3,plain);
    const effectStyles={
      brazier:[.84,1.95,[1,.45,.10]],lotus:[.53,1.48,[.65,.95,.82]],stele:[.72,2.4,[.43,.72,1]]
    };
    const effects=(art.effects??[]).map(({type,position},i)=>{
      const [width,height,tint]=effectStyles[type],vertices=[],indices=[];
      for(let plane=0;plane<3;plane++){
        const angle=(plane+.25)*Math.PI/3,x=Math.cos(angle)*width,z=Math.sin(angle)*width;
        vertices.push(...vertex(-x,0,-z,0,1),...vertex(x,0,z,1,1),
          ...vertex(x,height,z,1,0),...vertex(-x,height,-z,0,0));
        const base=plane*4;
        indices.push(base,base+1,base+2,base,base+2,base+3);
      }
      return {...upload(vertices,indices,5,effectImage),position,tint,phase:i*2.1};
    }).sort((a,b)=>b.position[2]-a.position[2]);
    function drawBatch(mesh){
      gl.bindBuffer(gl.ARRAY_BUFFER,mesh.vertices);
      attribute(gl,0,3,40,0);attribute(gl,1,3,40,12);attribute(gl,2,2,40,24);attribute(gl,3,2,40,32);
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,mesh.indices);
      gl.uniform1f(uniforms.kind,mesh.kind);gl.uniform1f(uniforms.phase,mesh.phase??mesh.layer??0);
      gl.uniform1f(uniforms.cutoff,mesh.asset.ready?(mesh.cutoff??0):0);
      gl.uniform1f(uniforms.repeatUV,Number(Boolean(mesh.repeat&&!mesh.asset.repeat)));
      gl.uniform1f(uniforms.textured,Number(mesh.asset.ready));
      gl.uniform1i(uniforms.lightmapOn,Number(Boolean(mesh.baked&&atlas.ready)));
      gl.uniform3fv(uniforms.offset,mesh.position??[0,0,0]);
      gl.uniform3fv(uniforms.tint,mesh.tint??[1,1,1]);
      bindTexture(gl,0,mesh.asset.tex);
      gl.drawElements(gl.TRIANGLES,mesh.count,gl.UNSIGNED_SHORT,0);
    }
    const volumeClouds=batches.filter(batch=>batch.cloud3D);
    const cloudMaterials=window.qingyunRoamMaterials;
    const cloudProg=volumeClouds.length&&cloudMaterials?.createCloudProgram(gl);
    const clouds=batches.filter(batch=>batch.kind===4&&!batch.cloud3D).reverse();
    const water=roamingScene?batches.filter(batch=>batch.kind===6):[];
    const backdrop=batches.filter(batch=>batch.kind===7);
    const solids=batches.filter(batch=>batch.kind!==4&&batch.kind!==7&&(!roamingScene||batch.kind!==6));
    return (time,scroll,realm,matrix)=>{
      gl.useProgram(lightmappedProgram);
      gl.uniformMatrix4fv(uniforms.clipFromWorld,false,matrix);
      gl.uniform1f(uniforms.time,time);gl.uniform1f(uniforms.radiance,art.radianceScale);
      gl.uniform3fv(uniforms.skyLow,skyColors[0]);gl.uniform3fv(uniforms.skyHigh,skyColors[1]);
      const [focusX,focusZ]=realm?.view??[0,0];
      const eyeWorld=realm?.eyeWorld??[0,0,0];
      gl.uniform3f(uniforms.focusPos,focusX,0,focusZ);
      gl.uniform3fv(uniforms.eyeWorld,eyeWorld);
      gl.uniform3fv(uniforms.ambientFloor,regionId==='pineRoad'?[.36,.39,.42]:[.25,.27,.30]);
      gl.uniform1i(uniforms.roamingScene,Number(roamingScene));
      gl.uniform1i(uniforms.albedo,0);gl.uniform1i(uniforms.lightmap,1);
      bindTexture(gl,1,atlas.tex);
      gl.disable(gl.DEPTH_TEST);gl.depthMask(false);
      drawBatch(sky);
      gl.enable(gl.BLEND);gl.blendFunc(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA);
      for(const layer of backdrop)if(layer.asset.ready)drawBatch(layer);
      gl.disable(gl.BLEND);
      gl.depthMask(true);gl.enable(gl.DEPTH_TEST);
      for(const batch of solids)drawBatch(batch);
      if(cloudProg){
        for(const mesh of volumeClouds)if(mesh.asset.ready){
          cloudMaterials.drawCloudBatch(gl,cloudProg,art,mesh,mesh.vertices,mesh.indices,mesh.count,mesh.asset.tex,matrix,eyeWorld,time*30);
        }
        gl.disable(gl.CULL_FACE);gl.frontFace(gl.CCW);gl.useProgram(lightmappedProgram);
      }
      translucent(()=>{
        for(const batch of water)drawBatch(batch);
        for(const cloud of clouds)drawBatch(cloud);
        gl.blendFunc(gl.SRC_ALPHA,gl.ONE);
        for(const effect of effects)drawBatch(effect);
      });
      gl.useProgram(program);
    };
  }

  function translucent(render){
    gl.depthMask(false);gl.enable(gl.BLEND);gl.blendFunc(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA);
    render();
    gl.disable(gl.BLEND);gl.depthMask(true);
  }
  return (matrix,time,scroll,actors,realm)=>{
    gl.enable(gl.DEPTH_TEST);gl.disable(gl.CULL_FACE);gl.depthFunc(gl.LESS);gl.useProgram(program);
    gl.uniformMatrix4fv(loc.clipFromWorld,false,matrix);gl.uniform1f(loc.mist,road||roaming?1:0);gl.uniform1i(loc.tex,0);
    gl.uniform3fv(loc.cavernTint,cavern?[[.74,.80,.90],[.80,.71,.92],[.66,.82,.90]][realm.floor]:road?roadTint:[1,1,1]);
    render(time,scroll,realm,matrix);
    translucent(()=>{
      for(const actor of actors){
        const y=actor.groundY??(roaming?actor.position[1]:0);
        const lift=Math.max(0,actor.position[1]-y);
        draw(shadow,[actor.position[0],y,actor.position[2]],0,0,0,Math.max(.48,1-lift*.15));
      }
      if(cartShadow)draw(cartShadow,[cartX,0,cartZ+.42]);
      if(horseShadow)draw(horseShadow,[cartX,0,horseZ+.06]);
      if(roaming)for(const marker of realm.markers){
        const [x,y,z]=marker.position;
        const mesh=marker.footstep?footstep:marker.celadon?residentRing:roamRing;
        draw(mesh,[x,y+.04-.015*marker.size,z],0,0,marker.footstep?.75:0,marker.size);
      }
    });
  };
}
