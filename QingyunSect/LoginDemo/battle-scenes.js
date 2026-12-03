function makeBattleScene(gl,mode,floor=1,escortLevel=1,onTextureReady){
  const road=mode==='escortRoad',tau=2*Math.PI;
  const program=makeProgram(gl,`
    attribute vec3 point, normal, color;
    attribute vec2 coords;
    uniform mat4 clipFromWorld;
    uniform vec3 origin;
    uniform vec2 turn;
    uniform float meshScale;
    varying vec3 tint, n, world;
    varying vec2 uv;
    vec3 spin(vec3 p){return vec3(p.x,p.y*turn.x-p.z*turn.y,p.y*turn.y+p.z*turn.x);}
    void main(){
      world=spin(point)*meshScale+origin;
      gl_Position=clipFromWorld*vec4(world,1.);
      tint=color;n=spin(normal);uv=coords;
    }`,`
    uniform sampler2D tex;
    uniform vec2 shift;
    uniform float kind, glow, mist, textureStrength, repeatUv;
    varying vec3 tint,n,world;
    varying vec2 uv;
    void main(){
      vec2 p=uv+shift;
      if(kind==2.||kind==3.){
        float edge=1.-smoothstep(0.,1.,length(uv*2.-1.));
        gl_FragColor=vec4(tint,edge*edge*(kind==2.?.72:.40));return;
      }
      vec3 haze=mix(vec3(.85,.78,.66),vec3(.62,.69,.66),smoothstep(0.,12.,world.y));
      if(kind==4.){gl_FragColor=vec4(haze,1.);return;}
      vec4 c=texture2D(tex,kind==1.?uv:repeatUv==1.?p:fract(p));
      if(kind==1.&&c.a<.35)discard;
      float light=.51+.41*max(0.,dot(normalize(n),normalize(vec3(-.37,.81,-.45))))
        +.09*max(0.,dot(normalize(n),vec3(.6,.45,.65)));
      vec3 lit=tint*mix(vec3(1.),c.rgb,textureStrength)*(light+glow);
      float fog=mist*smoothstep(11.,36.,world.z);
      if(kind==5.)fog*=.67;
      gl_FragColor=vec4(mix(lit,haze,fog),1.);
    }`,['point','normal','color','coords']);
  const loc=Object.fromEntries(['clipFromWorld','origin','turn','meshScale','shift','kind','glow','mist','textureStrength','repeatUv','tex']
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
      image.src='battle-art/scenes/'+name;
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
  function draw(mesh,origin=[0,0,0],angle=0,shift=0,glow=0,meshScale=1){
    gl.bindBuffer(gl.ARRAY_BUFFER,mesh.buffer);
    attribute(gl,0,3,44,0);attribute(gl,1,3,44,12);attribute(gl,2,3,44,24);attribute(gl,3,2,44,36);
    gl.uniform3fv(loc.origin,origin);gl.uniform2f(loc.turn,Math.cos(angle),Math.sin(angle));
    gl.uniform1f(loc.meshScale,meshScale);
    gl.uniform2f(loc.shift,0,shift);gl.uniform1f(loc.kind,mesh.kind);gl.uniform1f(loc.glow,glow);
    gl.uniform1f(loc.textureStrength,mesh.asset.strength);gl.uniform1f(loc.repeatUv,Number(mesh.asset.repeat));
    bindTexture(gl,0,mesh.asset.tex);gl.drawArrays(gl.TRIANGLES,0,mesh.count);
  }
  function ellipse(x,z,tint,kind){
    const m=new Mesh();
    m.quad([-x,.015,-z],[-x,.015,z],[x,.015,z],[x,.015,-z],tint);
    return m.upload(plain,kind);
  }
  const shadow=ellipse(.73,.54,[.11,.075,.061],2);
  const cartX=.58,cartZ=-.62,cartScale=.88;
  const cartShadow=road?ellipse(1.02,1.36,[.13,.09,.06],2):null;
  const render=road?buildRoad():buildTower();
  function buildRoad(){
    const grass=texture('road-grass.jpg'), cobble=texture('road-cobble.jpg'),wood=texture('carriage-wood.jpg',.58);
    const tree=texture('road-tree.png'),land=new Mesh(),lane=new Mesh(),curbs=new Mesh();
    land.ground(-22,-16,22,36,-.02,colors.grass,3.5);
    for(const side of [-1,1])for(let i=0;i<5;i++)
      land.oval([side*(9+i*2.1),-.20,-9+i*8],[4.7,.75+i*.21,7],colors.grass,8,3);
    const xs=[-2.7,-1.35,0,1.35,2.7];
    for(let i=0;i<xs.length-1;i++){
      const x=xs[i],b=xs[i+1],y=-Math.abs(x)*.005,h=-Math.abs(b)*.005;
      const bends=[[-16,0],[17,0],[24,-1.05],[30,-.75],[36,.65]];
      for(let j=1;j<bends.length;j++){
        const [z0,dx0]=bends[j-1],[z1,dx1]=bends[j];
        lane.quad([x+dx0,y,z0],[x+dx1,y,z1],[b+dx1,h,z1],[b+dx0,h,z0],colors.cobble,
          [[x/1.8,z0/2],[x/1.8,z1/2],[b/1.8,z1/2],[b/1.8,z0/2]]);
      }
    }
    for(const side of [-1,1])curbs.box([side*2.65,.025,.5],[.16,.11,33],colors.curb);
    const terrain=land.upload(grass), surface=lane.upload(cobble), edges=curbs.upload();
    const backdrop=new Mesh();
    backdrop.quad([-31,-1,36],[-31,22,36],[31,22,36],[31,-1,36],[.8,.76,.65]);
    const horizon=backdrop.upload(plain,4);
    const mountains=new Mesh();
    for(const [x,z,width,depth,height,tint] of [
      [-7.4,34.5,7.1,1.1,5.7,[.52,.59,.56]],[8.3,34.5,7.4,1.1,5.1,[.52,.59,.56]],
      [.3,35.6,8.3,.7,2.25,[.56,.62,.58]],
      [-17,34,7,1.5,13,[.52,.59,.56]],[17,34,7,1.5,14,[.52,.59,.56]],
      [-11,31.5,6.5,2.4,10.5,[.46,.54,.52]],[11.6,30.8,7.1,1.8,12,[.46,.54,.52]]
    ]){
      const crest=[x-width*.13,height,z],spur=[x+width*.26,height*.62,z-depth*.52];
      const left=[x-width,-.8,z],right=[x+width,-.8,z+.2],toe=[x+width*.12,-.8,z-depth];
      mountains.face(left,crest,toe,tint);
      mountains.face(crest,spur,toe,tint);
      mountains.face(spur,right,toe,tint);
      mountains.face(crest,right,spur,tint);
      const back=[x,-.8,z+depth*.35];
      mountains.face(left,back,crest,tint);
      mountains.face(crest,back,right,tint);
    }
    const peaks=mountains.upload(plain,5);
    const rock=new Mesh();
    rock.oval([0,.33,0],[.68,.53,.49],colors.rock,7,4);
    rock.oval([.64,.20,.15],[.32,.30,.30],colors.curb,6,3);
    const boulder=rock.upload();
    const fence=new Mesh(),lantern=new Mesh();
    for(const z of [-1.05,1.05])fence.box([0,.44,z],[.15,.88,.17],colors.timber);
    for(const y of [.34,.66])fence.box([0,y,0],[.105,.105,2.18],colors.rosewood);
    lantern.box([0,.08,0],[.47,.16,.45],colors.stone);
    lantern.tube([0,.13,0],[0,.94,0],.14,.10,colors.curb);
    lantern.box([0,1.01,0],[.29,.24,.29],colors.gold);
    lantern.tube([0,1.11,0],[0,1.35,0],.30,.06,colors.stone,4);
    const rail=fence.upload(),mileLight=lantern.upload();
    const cards=new Mesh(),pine=new Mesh(),maple=new Mesh();
    cards.quad([-1.52,0,0],[1.52,0,0],[1.52,4.1,0],[-1.52,4.1,0],[.62,.68,.58]);
    cards.quad([0,0,1.52],[0,0,-1.52],[0,4.1,-1.52],[0,4.1,1.52],[.62,.68,.58]);
    for(const m of [pine,maple])m.tube([0,0,0],[0,3.35,0],.17,.05,colors.timber,6);
    for(let i=0;i<4;i++){
      const y=.95+.64*i,r=1.36-.28*i,tint=[.28+.027*i,.39+.033*i,.27+.018*i];
      pine.tube([0,y-.25,0],[0,y,0],r*.58,r,tint,9);
      pine.tube([0,y,0],[.10*i,y+1.4,-.08*i],r,0,tint,9);
    }
    for(const [x,y,z] of [[-.74,2.42,0],[.63,2.64,.28],[0,3.4,-.13],[-.36,2.92,-.62],[.21,2.56,.67]]){
      maple.tube([0,1.55,0],[x,y,z],.095,.04,colors.timber,6);
      maple.oval([x,y,z],[.96,.70,.83],[.48+y*.065,.13+y*.045,.15],9,5);
    }
    const treeCard=cards.upload(tree,1),treePine=pine.upload(),treeMaple=maple.upload();
    const cart=new Mesh(),trim=new Mesh(),animal=new Mesh(),wheel=new Mesh(),leg=new Mesh(),crystals=new Mesh();
    cart.box([0,.64,-.26],[1.60,.24,1.82],colors.rosewood);
    for(const x of [-.76,.76]){
      cart.box([x,.94,-.26],[.11,.43,1.82],colors.rosewood);
      for(const z of [-1.14,-.55,.08,.61])trim.box([x,1.02,z],[.16,.56,.075],colors.timber);
    }
    for(const z of [-1.14,.62])cart.box([0,.91,z],[1.52,.35,.11],colors.rosewood);
    for(const z of [-.87,.42])trim.tube([-1.01,.466,z],[1.01,.466,z],.055,.055,colors.timber);
    const horseX=.38,horseZ=.34;
    for(const x of [-.47,.47])cart.tube([x,.65,.47],[horseX+x*.72,.93,horseZ+1.80],.055,.041,colors.timber,6);
    for(const [x,y,z,w] of [[-.31,1.04,-.79,.58],[.39,1.03,-.68,.49],[-.20,1.40,-.75,.47]]){
      cart.box([x,y,z],[w,.40,.53],colors.rosewood);
      for(const offset of [-.17,.17])trim.box([x+offset,y,z],[.036,.42,.55],colors.gold);
    }
    for(const [x,z] of [[-.40,-.04],[.42,.48]]){
      trim.oval([x,1.04,z],[.37,.27,.34],colors.cloth);
      trim.tube([x,1.23,z],[x,1.37,z],.085,.05,colors.timber,6);
    }
    const upgraded=escortLevel>=3;
    for(const x of [-.81,.81])trim.box([x,1.13,-.26],[.055,.057,1.85],upgraded?colors.gold:colors.timber);
    for(const [x,z,h] of [[.26,.05,.60],[.02,.35,.46],[.43,.19,.38],[-.13,.17,.31]]){
      const tint=x>.3?colors.gold:colors.cyan;
      crystals.tube([x,.94,z],[x+.03,1.07+h*.53,z],.065,.12,tint,5);
      crystals.tube([x+.03,1.07+h*.53,z],[x+.09,1.13+h,z],.12,0,tint,5);
    }
    trim.tube([-.62,.81,-1.03],[-.62,2.42,-1.03],.035,.025,colors.timber);
    trim.oval([-.62,2.43,-1.03],[.07,.09,.07],colors.gold,8,4);
    animal.oval([0,.99,1.40],[.37,.34,.69],colors.horse,12,6);
    animal.oval([0,1.14,1.87],[.29,.37,.30],colors.horse);
    animal.tube([0,1.05,1.74],[0,1.70,2.02],.29,.17,colors.horse,10);
    animal.oval([0,1.63,2.07],[.18,.21,.29],colors.horse,10,6);
    animal.oval([0,1.52,2.31],[.14,.115,.17],colors.mane,9,5);
    animal.tube([0,1.15,.83],[.14,.67,.56],.105,.032,colors.mane);
    animal.tube([0,1.29,1.65],[0,1.79,1.87],.13,.08,colors.mane);
    for(const x of [-.11,.11]){
      animal.tube([x,1.72,1.98],[x*1.35,1.96,1.96],.065,0,colors.horse,6);
      animal.oval([x*1.44,1.68,2.20],[.034,.035,.04],colors.mane,6,3);
    }
    animal.tube([0,1.49,2.29],[0,1.57,2.11],.147,.173,colors.timber,10);
    animal.tube([0,1.12,1.53],[0,1.12,1.63],.354,.32,colors.timber,12);
    leg.tube([0,0,0],[0,-.42,-.06],.115,.069,colors.horse);
    leg.tube([0,-.42,-.06],[0,-.79,.03],.069,.052,colors.horse);
    leg.box([0,-.81,.056],[.13,.095,.17],colors.mane);
    wheel.tube([-.12,0,0],[.12,0,0],.107,.107,colors.gold);
    const rim=(i,r)=>[0,Math.cos(i*tau/20)*r,Math.sin(i*tau/20)*r];
    for(let i=0;i<20;i++)wheel.tube(rim(i,.418),rim(i+1,.418),.048,.048,colors.timber,5);
    for(let i=0;i<8;i++){
      const a=i*tau/8;
      wheel.tube([0,0,0],[0,.411*Math.cos(a),.411*Math.sin(a)],.033,.025,colors.rosewood,5);
    }
    const wagon=cart.upload(wood),wagonTrim=trim.upload(),horse=animal.upload(),spokes=wheel.upload(wood),
      hoof=leg.upload(),cargo=crystals.upload();
    const flagMesh=new Mesh();
    flagMesh.face([0,0,0],[0,-.34,0],[.69,-.16,-.16],colors.red);
    flagMesh.face([.04,-.04,-.003],[.04,-.29,-.003],[.59,-.16,-.146],colors.gold);
    const flag=flagMesh.upload();
    return (time,scroll)=>{
      draw(horizon,[0,0,0],0,0,.15);
      draw(peaks);
      draw(terrain,[0,0,0],0,scroll/3.5);draw(surface,[0,0,0],0,scroll/2);draw(edges);
      for(const side of [-1,1])for(let i=0;i<11;i++){
        const z=((i*4.35+(side>0?1.6:0)-scroll)%48+48)%48-14;
        if(i%2===0)draw(boulder,[side*(3.85+i%3*.62),0,z+2.2]);
        if(z<17)draw(i%3===0?mileLight:rail,[3.13*side,0,z]);
        draw(i%3===1?treeMaple:treePine,[side*(4.9+i%4*.43),0,z+.4]);
        if(tree.ready)draw(treeCard,[side*(7.4+i%4*.6),0,z+1.4]);
      }
      const phase=scroll/.46,bounce=.036*Math.sin(phase*2)**2;
      const cartPoint=(x,y,z)=>[cartX+x*cartScale,bounce+y*cartScale,cartZ+z*cartScale];
      for(const mesh of [wagon,wagonTrim])draw(mesh,cartPoint(0,0,0),0,0,0,cartScale);
      draw(horse,cartPoint(horseX,0,horseZ),0,0,0,cartScale);
      draw(cargo,cartPoint(0,0,0),0,0,(upgraded?.66:.36)+.14*Math.sin(time*4),cartScale);
      draw(flag,cartPoint(-.62,2.38,-1.03),.16*Math.sin(time*8),0,0,cartScale);
      for(const side of [-1,1]){
        for(const axle of [-.87,.42])draw(spokes,cartPoint(side*.92,.466,axle),phase,0,0,cartScale);
        for(const fore of [-1,1])draw(hoof,cartPoint(horseX+side*.235,.86,horseZ+(fore>0?1.84:.96)),
          .45*Math.sin(phase*2+(side===fore?0:Math.PI)),0,0,cartScale);
      }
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
  return (matrix,time,scroll,actors)=>{
    gl.enable(gl.DEPTH_TEST);gl.disable(gl.CULL_FACE);gl.depthFunc(gl.LESS);gl.useProgram(program);
    gl.uniformMatrix4fv(loc.clipFromWorld,false,matrix);gl.uniform1f(loc.mist,road?1:0);gl.uniform1i(loc.tex,0);
    render(time,scroll);
    translucent(()=>{
      for(const actor of actors)draw(shadow,[actor.position[0],0,actor.position[2]]);
      if(cartShadow)draw(cartShadow,[cartX,0,cartZ+.42]);
    });
  };
}
