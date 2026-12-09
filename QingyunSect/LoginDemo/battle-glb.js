async function loadBattleGlb(source,gl,groundClip=null){
  const file=new DataView(source);
  if(file.getUint32(0,true)!==0x46546c67||file.getUint32(4,true)!==2||file.getUint32(8,true)!==source.byteLength)
    throw Error('角色模型需要有效的 GLB 2.0 文件');
  let model,bin;
  for(let offset=12;offset<file.byteLength;){
    const length=file.getUint32(offset,true),type=file.getUint32(offset+4,true);
    if(offset+8+length>file.byteLength)throw Error('角色 GLB 数据不完整');
    if(type===0x4e4f534a)model=JSON.parse(new TextDecoder().decode(new Uint8Array(source,offset+8,length)));
    if(type===0x004e4942)bin=offset+8;
    offset+=8+length;
  }
  if(!model||bin===undefined)throw Error('角色 GLB 缺少场景或二进制数据');
  const sizes={SCALAR:1,VEC2:2,VEC3:3,VEC4:4,MAT4:16};
  const types={5121:Uint8Array,5123:Uint16Array,5125:Uint32Array,5126:Float32Array};
  function accessor(index){
    const a=model.accessors[index],v=model.bufferViews[a.bufferView],View=types[a.componentType];
    const width=sizes[a.type],offset=bin+(v.byteOffset??0)+(a.byteOffset??0);
    if(!View||!width||v.byteStride||a.sparse||offset+a.count*width*View.BYTES_PER_ELEMENT>source.byteLength)
      throw Error('角色 GLB 使用了当前未支持的访问器');
    return new View(source,offset,a.count*width);
  }

  const nodes=model.nodes.map(node=>({
    translation:new Float32Array(node.translation??[0,0,0]),
    rotation:new Float32Array(node.rotation??[0,0,0,1]),
    scale:new Float32Array(node.scale??[1,1,1]),local:new Float32Array(16),world:new Float32Array(16),definition:node
  }));
  const roots=model.scenes[model.scene??0].nodes;
  const order=[];
  function walk(index,parent){
    order.push([index,parent]);
    for(const child of model.nodes[index].children??[])walk(child,index);
  }
  for(const root of roots)walk(root,-1);
  const indexOf=name=>model.nodes.findIndex(node=>node.name===name);
  const mountIndex=indexOf('御剑坐骑');
  const mountNodes=new Set();
  for(const [index,parent] of order){
    if(index===mountIndex||mountNodes.has(parent)||model.nodes[index].name==='chr_com_flt_lys_lod1')mountNodes.add(index);
  }
  function repairLegTranslations(node,times,values){
    if(!/^Bip01 [LR] (Calf|Foot|Toe0)$/.test(node.name))return values;
    const bind=node.translation??[0,0,0],valid=[];
    for(let i=0;i<times.length;i++){
      const j=i*3;
      if(Math.hypot(values[j]-bind[0],values[j+1]-bind[1],values[j+2]-bind[2])<=1)valid.push(i);
    }
    if(valid.length===times.length)return values;
    // A few baked leg translations contain corrupt keys. Keep neighboring motion.
    const corrected=values.slice();
    let next=0;
    for(let i=0;i<times.length;i++){
      if(i===valid[next]){next++;continue;}
      const left=valid[next-1]??valid[next],right=valid[next]??left;
      const span=times[right]-times[left],weight=span>0?(times[i]-times[left])/span:0;
      for(let axis=0;axis<3;axis++){
        const a=values[left*3+axis]??bind[axis],b=values[right*3+axis]??a;
        corrected[i*3+axis]=a+(b-a)*weight;
      }
    }
    return corrected;
  }

  const clips=new Map(),animations=model.animations??[];
  for(const animation of animations){
    const tracks=animation.channels.map(channel=>{
      const sampler=animation.samplers[channel.sampler],{node,path}=channel.target;
      if(!['translation','rotation','scale'].includes(path)||!['LINEAR','STEP'].includes(sampler.interpolation??'LINEAR'))
        throw Error('角色 GLB 动作通道不受支持 '+animation.name);
      const times=accessor(sampler.input),values=accessor(sampler.output);
      return {node,path,times,values:mountIndex>=0&&path==='translation'?repairLegTranslations(model.nodes[node],times,values):values,
        step:sampler.interpolation==='STEP'};
    });
    const duration=animation.extras?.duration??Math.max(...tracks.map(track=>track.times.at(-1)));
    const clip={name:animation.name,duration,tracks};
    if(animation.extras?.assetId)clips.set(animation.extras.assetId,clip);
    if(!clips.has(clip.name))clips.set(clip.name,clip);
  }
  if(groundClip)clips.set(groundClip.name,groundClip);
  const groundIdle=groundClip?.name??model.extras?.groundIdle;
  const idle=model.extras?.idle??animations[0]?.name;
  if(!clips.has(idle))throw Error('角色 GLB 缺少待机动作');

  const idleClip=clips.get(idle);
  const pelvis=indexOf('Bip01 Pelvis'),donor=clips.get('chr_male_001@anqi_furong_23050');
  const bodyIndex=indexOf('男角色001');
  const feet=['Bip01 L Foot','Bip01 R Foot'].map(indexOf);
  const contacts=[...feet,...['Bip01 L Toe0','Bip01 R Toe0'].map(indexOf)].filter(index=>index>=0);
  const mounted=mountIndex>=0&&bodyIndex>=0&&feet.every(index=>index>=0);
  if(donor&&pelvis>=0)for(const clip of new Set(clips.values())){
    if(clip===idleClip||clip.tracks.some(track=>track.node===pelvis&&track.path==='rotation'))continue;
    const keys=new Set(clip.tracks.map(track=>track.node+':'+track.path));
    for(const track of donor.tracks){
      if(!model.nodes[track.node].name?.startsWith('Bip01')||keys.has(track.node+':'+track.path))continue;
      clip.tracks.push({...track,times:track.times.map(time=>time*clip.duration/donor.duration)});
    }
  }

  const palette=(model.skins??[]).map(skin=>({
    joints:skin.joints,
    bind:accessor(skin.inverseBindMatrices),
    matrices:skin.joints.map(()=>new Float32Array(16))
  }));
  const textures=new Map();
  async function materialTexture(index){
    if(!textures.has(index)){
      const image=model.images[model.textures[index].source],view=model.bufferViews[image.bufferView];
      const url=URL.createObjectURL(new Blob([new Uint8Array(source,bin+(view.byteOffset??0),view.byteLength)],{type:image.mimeType}));
      textures.set(index,texture(gl,url,true,false).finally(()=>URL.revokeObjectURL(url)));
    }
    return textures.get(index);
  }

  const parts=(await Promise.all(model.nodes.flatMap((node,nodeIndex)=>{
    if(node.mesh==null)return [];
    return model.meshes[node.mesh].primitives.map(async primitive=>{
      const {attributes}=primitive,material=model.materials[primitive.material];
      const positions=accessor(attributes.POSITION),uvSource=accessor(attributes.TEXCOORD_0),indices=accessor(primitive.indices).slice();
      if(indices instanceof Uint32Array&&!gl.getExtension('OES_element_index_uint'))
        throw Error('设备无法显示 32 位索引的角色网格');
      const uv=new Int16Array(uvSource.length);
      for(let i=0;i<uv.length;i+=2){uv[i]=Math.round(uvSource[i]*4096);uv[i+1]=Math.round((1-uvSource[i+1])*4096);}
      // The game renderer uses Unity's handedness. Restore its winding after reflecting X.
      for(let i=0;i<indices.length;i+=3)[indices[i+1],indices[i+2]]=[indices[i+2],indices[i+1]];
      return {p:{...node.extras,cutoff:material.alphaCutoff??.01},nodeIndex,isMount:mountNodes.has(nodeIndex),positions,posed:new Float32Array(positions.length),
        skin:node.skin!=null?palette[node.skin]:null,joints:attributes.JOINTS_0!=null?accessor(attributes.JOINTS_0):null,
        weights:attributes.WEIGHTS_0!=null?accessor(attributes.WEIGHTS_0):null,
        uv:buffer(gl,gl.ARRAY_BUFFER,uv),index:buffer(gl,gl.ELEMENT_ARRAY_BUFFER,indices),count:indices.length,
        indexType:indices instanceof Uint32Array?gl.UNSIGNED_INT:indices instanceof Uint8Array?gl.UNSIGNED_BYTE:gl.UNSIGNED_SHORT,
        vertex:gl.createBuffer(),tex:await materialTexture(material.pbrMetallicRoughness.baseColorTexture.index)};
    });
  }))).filter(Boolean);

  function compose(node){
    const m=node.local,[x,y,z,w]=node.rotation,[sx,sy,sz]=node.scale;
    const xx=x*x,yy=y*y,zz=z*z,xy=x*y,xz=x*z,yz=y*z,wx=w*x,wy=w*y,wz=w*z;
    m[0]=(1-2*(yy+zz))*sx;m[1]=2*(xy+wz)*sx;m[2]=2*(xz-wy)*sx;m[3]=0;
    m[4]=2*(xy-wz)*sy;m[5]=(1-2*(xx+zz))*sy;m[6]=2*(yz+wx)*sy;m[7]=0;
    m[8]=2*(xz+wy)*sz;m[9]=2*(yz-wx)*sz;m[10]=(1-2*(xx+yy))*sz;m[11]=0;
    m[12]=node.translation[0];m[13]=node.translation[1];m[14]=node.translation[2];m[15]=1;
  }

  function multiply(out,a,b,offset=0){
    for(let col=0;col<16;col+=4){
      const x=b[offset+col],y=b[offset+col+1],z=b[offset+col+2],w=b[offset+col+3];
      for(let row=0;row<4;row++)out[col+row]=a[row]*x+a[4+row]*y+a[8+row]*z+a[12+row]*w;
    }
  }

  function applyTrack(track,age){
    const {node,path,times,values,step}=track,dst=nodes[node][path],width=dst.length;
    let left=0,right=times.length-1;
    if(age>=times[right])left=right;
    else if(age>times[0]){
      while(right-left>1){
        const middle=(left+right)>>1;
        if(times[middle]<=age)left=middle;else right=middle;
      }
    }else right=0;
    const a=left*width,b=right*width;
    const weight=step||left===right?0:(age-times[left])/(times[right]-times[left]);
    let t0=1-weight,t1=weight;
    if(path==='rotation'&&weight>0){
      let dot=values[a]*values[b]+values[a+1]*values[b+1]+values[a+2]*values[b+2]+values[a+3]*values[b+3];
      const sign=dot<0?-1:1;
      dot=Math.min(1,Math.abs(dot));
      if(dot<.9995){
        const theta=Math.acos(dot),denominator=Math.sin(theta);
        t0=Math.sin((1-weight)*theta)/denominator;t1=Math.sin(weight*theta)/denominator;
      }
      t1*=sign;
    }
    let length=0;
    for(let i=0;i<width;i++){dst[i]=t0*values[a+i]+t1*values[b+i];length+=dst[i]*dst[i];}
    if(path==='rotation'){
      length=Math.sqrt(length)||1;
      for(let i=0;i<width;i++)dst[i]/=length;
    }
  }

  const channels=['translation','rotation','scale'];
  const defaults=[[0,0,0],[0,0,0,1],[1,1,1]];
  const previous=nodes.map(()=>defaults.map(value=>new Float32Array(value.length)));
  let lastSample,poseVersion=0,baseline;
  function mixTrack(dst,from,w,rotation){
    let a=1-w,b=w;
    if(rotation){
      const dot=from.reduce((sum,value,i)=>sum+value*dst[i],0);
      const cosine=Math.min(1,Math.abs(dot));
      if(cosine<.9995){
        const angle=Math.acos(cosine),sin=Math.sin(angle);
        a=Math.sin(a*angle)/sin;b=Math.sin(b*angle)/sin;
      }
      if(dot<0)b=-b;
    }
    for(let i=0;i<dst.length;i++)dst[i]=a*from[i]+b*dst[i];
    if(rotation){
      const length=Math.hypot(...dst)||1;
      for(let i=0;i<dst.length;i++)dst[i]/=length;
    }
  }
  function applySample({clip,age,from,weight=1,time=age,grounded=false}){
    if(from&&weight<1){
      applySample({...from,grounded});
      nodes.forEach((node,n)=>channels.forEach((path,i)=>previous[n][i].set(node[path])));
    }
    for(const node of nodes)channels.forEach((path,i)=>node[path].set(node.definition[path]??defaults[i]));
    const base=(grounded&&clips.get(groundIdle))||idleClip;
    if(clip!==base)for(const track of base.tracks)applyTrack(track,time%base.duration||0);
    for(const track of clip.tracks)applyTrack(track,age);
    if(from&&weight<1)nodes.forEach((node,n)=>channels.forEach((path,i)=>
      mixTrack(node[path],previous[n][i],weight,path==='rotation')));
  }
  function updateWorld(){
    for(const [index,parent] of order){
      const node=nodes[index];
      if(node.definition.matrix)node.local.set(node.definition.matrix);else compose(node);
      if(parent===-1)node.world.set(node.local);else multiply(node.world,nodes[parent].world,node.local);
    }
  }
  const footCenter=axis=>(nodes[feet[0]].world[axis]+nodes[feet[1]].world[axis])/2;
  const pelvisParent=order.find(([index])=>index===pelvis)?.[1];
  const strideBones=[
    ['Bip01 L Thigh',.44,0],['Bip01 R Thigh',.44,Math.PI],
    ['Bip01 L Calf',.53,.9],['Bip01 R Calf',.53,Math.PI+.9],
    ['Bip01 L UpperArm',-.23,0],['Bip01 R UpperArm',-.23,Math.PI]
  ].map(([name,amplitude,offset])=>{
    const index=indexOf(name);
    return [index<0?indexOf(name.replace('Bip01','Bip001')):index,amplitude,offset];
  }).filter(([index])=>index>=0);
  const runClip=clips.get(model.extras?.run)??[...clips.values()].find(clip=>/@(?:run|walk)/i.test(clip.name));
  const stanceWindows={
    'chr_male_001@run':[[.88,1.22],[.43,.77]],
    'mon_yegou001@run':[[.78,1.02],[.58,.85]],
    'jy_yezhuwang001@run':[[.75,1.07],[.87,1.10]]
  }[runClip?.name];
  const legJoint=(side,name)=>indexOf('Bip01 '+side+' '+name)>=0?
    indexOf('Bip01 '+side+' '+name):indexOf('Bip001 '+side+' '+name);
  const escortLegs=['L','R'].map((side,i)=>{
    const thigh=legJoint(side,'Thigh'),calf=legJoint(side,'Calf'),foot=legJoint(side,'Foot');
    const toe=legJoint(side,'Toe0'),nub=indexOf('Bip01 '+side+' Toe0Nub');
    return {thigh,calf,foot,marker:nub>=0?nub:toe>=0?toe:foot,window:stanceWindows?.[i]??[i/2,i/2+.46],sole:[]};
  }).filter(leg=>leg.thigh>=0&&leg.calf>=0&&leg.foot>=0);
  let strideLength,escortStride,escortHop=false;
  const wrap=value=>value-Math.floor(value);
  const point=index=>Array.from(nodes[index].world.subarray(12,15));
  const minus=(a,b)=>a.map((value,i)=>value-b[i]);
  const dot=(a,b)=>a.reduce((sum,value,i)=>sum+value*b[i],0);
  const cross=(a,b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
  const unit=a=>{const length=Math.hypot(...a)||1;return a.map(value=>value/length);};

  function aimBone(matrix,origin,from,to){
    const a=unit(from),b=unit(to);
    let axis=cross(a,b);
    const sine=Math.hypot(...axis);
    let cosine=dot(a,b);
    if(sine<1e-6&&cosine<0){axis=cross(a,Math.abs(a[0])<.8?[1,0,0]:[0,1,0]);cosine=-1;}
    axis=unit(axis);
    for(let col=0;col<12;col+=4){
      const v=Array.from(matrix.subarray(col,col+3)),turn=cross(axis,v),along=dot(axis,v);
      for(let i=0;i<3;i++)matrix[col+i]=v[i]*cosine+turn[i]*sine+axis[i]*along*(1-cosine);
    }
    matrix.set(origin,12);
  }
  function placeFoot(leg,target,overrides){
    const hip=point(leg.thigh),knee=point(leg.calf),ankle=point(leg.foot);
    const upper=minus(knee,hip),lower=minus(ankle,knee),reach=minus(target,hip);
    const a=Math.hypot(...upper),b=Math.hypot(...lower),distance=Math.hypot(...reach),axis=unit(reach);
    const d=Math.max(Math.abs(a-b)+.0001,Math.min(a+b-.0001,distance));
    const along=(a*a-b*b+d*d)/(2*d),height=Math.sqrt(Math.max(0,a*a-along*along));
    const projection=dot(upper,axis);
    const normal=unit(upper.map((value,i)=>value-projection*axis[i]));
    const bend=hip.map((value,i)=>value+axis[i]*along+normal[i]*height);
    const thigh=nodes[leg.thigh].world,calf=nodes[leg.calf].world,foot=nodes[leg.foot].world;
    aimBone(thigh,hip,upper,minus(bend,hip));
    aimBone(calf,bend,lower,minus(target,bend));
    foot.set(target,12);
    overrides.add(leg.thigh).add(leg.calf).add(leg.foot);
  }
  function soleHeight(leg){
    let y=Infinity;
    for(const [part,indices] of leg.sole){
      const stream=vertices(part);
      for(const i of indices)y=Math.min(y,stream[i+1]);
    }
    return Number.isFinite(y)?y:nodes[leg.marker].world[13];
  }
  function poseEscort(cycle,ground,stride,settle){
    if(!escortLegs.length)return;
    const soles=escortLegs.map(soleHeight);
    if(cycle===null){
      if(ground)for(const node of nodes)node.world[13]-=Math.min(...soles);
    }else{
      const overrides=new Set();
      const phase=wrap(cycle+1e-9);
      const hopPhase=Math.max(0,Math.min(1,(phase-.1)/.8));
      const hop=escortHop?.28*Math.sin(Math.PI*hopPhase)**2:0;
      // Lower the hips slightly so the knees can reach the sole contact plane.
      const floor=Math.min(...soles);
      const offset=-floor+(1-settle)*(hop-(mounted?.13:.055));
      for(const node of nodes)node.world[13]+=offset;
      for(const [i,leg] of escortLegs.entries()){
        const [start,end]=escortHop?[.9,1.1]:leg.window,duty=end-start,step=wrap(phase-start);
        const swing=Math.max(0,(step-duty)/(1-duty));
        const span=stride*duty;
        const travel=step<=duty?span/2-stride*step:
          -span/2+span*swing*swing*(3-2*swing)-stride*(1-duty)*swing*(1-swing)*(1-2*swing);
        const marker=point(leg.marker),ankle=point(leg.foot);
        const z=leg.centerZ+travel;
        const y=escortHop?hop:Math.sin(Math.PI*swing)**2*(mounted?.31:runClip?.23:.18);
        const lift=y-soles[i]-offset;
        placeFoot(leg,[ankle[0]+(leg.centerX-marker[0])*(1-settle),ankle[1]+lift*(1-settle),
          ankle[2]+(z-marker[2])*(1-settle)],overrides);
      }
      for(const [index,parent] of order){
        if(parent>=0&&!overrides.has(index))multiply(nodes[index].world,nodes[parent].world,nodes[index].local);
      }
    }
    // The sole query skinned the uncorrected pose.
    poseVersion++;
  }

  function pose(clip,age,{from,weight,time=age,grounded=false,stridePhase=null,escortCycle=null,escortGround=false,escortStrideOverride,escortSettle=0}={}){
    if(lastSample?.clip===clip&&lastSample.age===age&&lastSample.from===from&&lastSample.weight===weight&&lastSample.time===time&&lastSample.grounded===grounded&&lastSample.stridePhase===stridePhase&&lastSample.escortCycle===escortCycle&&lastSample.escortGround===escortGround&&lastSample.escortStrideOverride===escortStrideOverride&&lastSample.escortSettle===escortSettle)return;
    lastSample={clip,age,from,weight,time,grounded,stridePhase,escortCycle,escortGround,escortStrideOverride,escortSettle};poseVersion++;
    applySample(lastSample);
    if(grounded&&stridePhase!==null){
      for(const [index,amplitude,offset] of strideBones){
        const rotation=nodes[index].rotation,[x,y,z,w]=rotation;
        const cycle=Math.sin(stridePhase+offset);
        const swing=model.nodes[index].name.endsWith('Calf')?Math.max(0,cycle):cycle;
        const angle=swing*amplitude/2,c=Math.cos(angle),s=Math.sin(angle);
        rotation.set([x*c+y*s,y*c-x*s,z*c+w*s,w*c-z*s]);
      }
    }
    updateWorld();
    if(escortCycle!==null||escortGround){poseEscort(escortCycle,escortGround,escortStrideOverride??escortStride,escortSettle);return;}
    if(!mounted)return;
    const mount=nodes[mountIndex],y=Math.min(...contacts.map(index=>nodes[index].world[13]));
    baseline??={y,x:footCenter(12),z:footCenter(14)};
    if(grounded){
      nodes[bodyIndex].translation[1]-=baseline.y;
      if(stridePhase!==null){
        nodes[bodyIndex].translation[1]+=Math.max(0,baseline.y-y);
        if(pelvisParent>=0){
          const m=nodes[pelvisParent].world,bounce=.035*Math.sin(stridePhase)**2;
          for(let i=0;i<3;i++)nodes[pelvis].translation[i]+=bounce*m[i*4+1];
        }
      }
      updateWorld();
      return;
    }
    const lift=Math.max(0,-.04-y);
    nodes[bodyIndex].translation[1]+=lift;
    const x=footCenter(12)-baseline.x,z=footCenter(14)-baseline.z;
    mount.translation[0]+=x;mount.translation[2]+=z;
    mount.translation[1]+=y+lift-baseline.y-.028+.02*Math.sin(time*2.6);
    const roll=Math.max(-.06,Math.min(.06,-x*.10))+.012*Math.sin(time*2.2);
    const pitch=Math.max(-.04,Math.min(.04,z*.08));
    const sr=Math.sin(roll/2),cr=Math.cos(roll/2),sp=Math.sin(pitch/2),cp=Math.cos(pitch/2);
    mount.rotation.set([sp*cr,-sp*sr,cp*sr,cp*cr]);
    updateWorld();
  }

  function vertices(part){
    if(part.poseVersion===poseVersion)return part.posed;
    part.poseVersion=poseVersion;
    const {skin,joints,weights,positions,posed,nodeIndex}=part;
    if(skin&&skin.poseVersion!==poseVersion){
      skin.poseVersion=poseVersion;
      const sj=skin.joints,sm=skin.matrices,sb=skin.bind;
      for(let idx=0;idx<sj.length;idx++)multiply(sm[idx],nodes[sj[idx]].world,sb,idx*16);
    }
    const len=positions.length;
    if(skin){
      const sm=skin.matrices;
      for(let i=0,j=0;i<len;i+=3,j+=4){
        const x=positions[i],y=positions[i+1],z=positions[i+2];
        const w0=weights[j],m0=sm[joints[j]];
        let px=w0*(m0[0]*x+m0[4]*y+m0[8]*z+m0[12]);
        let py=w0*(m0[1]*x+m0[5]*y+m0[9]*z+m0[13]);
        let pz=w0*(m0[2]*x+m0[6]*y+m0[10]*z+m0[14]);
        const w1=weights[j+1];
        if(w1){
          const m1=sm[joints[j+1]];
          px+=w1*(m1[0]*x+m1[4]*y+m1[8]*z+m1[12]);
          py+=w1*(m1[1]*x+m1[5]*y+m1[9]*z+m1[13]);
          pz+=w1*(m1[2]*x+m1[6]*y+m1[10]*z+m1[14]);
          const w2=weights[j+2];
          if(w2){
            const m2=sm[joints[j+2]];
            px+=w2*(m2[0]*x+m2[4]*y+m2[8]*z+m2[12]);
            py+=w2*(m2[1]*x+m2[5]*y+m2[9]*z+m2[13]);
            pz+=w2*(m2[2]*x+m2[6]*y+m2[10]*z+m2[14]);
            const w3=weights[j+3];
            if(w3){
              const m3=sm[joints[j+3]];
              px+=w3*(m3[0]*x+m3[4]*y+m3[8]*z+m3[12]);
              py+=w3*(m3[1]*x+m3[5]*y+m3[9]*z+m3[13]);
              pz+=w3*(m3[2]*x+m3[6]*y+m3[10]*z+m3[14]);
            }
          }
        }
        posed[i]=-px;posed[i+1]=py;posed[i+2]=pz;
      }
    }else{
      const r=nodes[nodeIndex].world;
      const r0=r[0],r1=r[1],r2=r[2],r4=r[4],r5=r[5],r6=r[6],r8=r[8],r9=r[9],r10=r[10],r12=r[12],r13=r[13],r14=r[14];
      for(let i=0;i<len;i+=3){
        const x=positions[i],y=positions[i+1],z=positions[i+2];
        posed[i]=-(r0*x+r4*y+r8*z+r12);
        posed[i+1]=r1*x+r5*y+r9*z+r13;
        posed[i+2]=r2*x+r6*y+r10*z+r14;
      }
    }
    return posed;
  }

  const anchorIndices=model.extras?.anchors??{};
  function anchor(name,clip,age,options){
    if(!Object.hasOwn(anchorIndices,name))return null;
    pose(clip,age,options);
    const m=nodes[anchorIndices[name]].world;
    const norm=(x,y,z)=>{const l=Math.hypot(x,y,z)||1;return [x/l,y/l,z/l];};
    return {x:-m[12],y:m[13],z:m[14],
      right:norm(m[0],-m[1],-m[2]),up:norm(-m[4],m[5],m[6]),forward:norm(-m[8],m[9],m[10])};
  }
  pose(clips.get(idle),0);
  let height=0;
  for(const part of parts){
    if(part.p.attachment)continue;
    const stream=vertices(part);
    for(let i=1;i<stream.length;i+=3)height=Math.max(height,stream[i]);
  }
  for(const leg of escortLegs){
    const descendants=new Set([leg.foot]);
    for(const [index,parent] of order)if(descendants.has(parent))descendants.add(index);
    for(const part of parts){
      if(!part.skin||part.isMount||part.p.attachment)continue;
      const indices=[];
      for(let j=0;j<part.joints.length;j+=4){
        let influence=0;
        for(let k=0;k<4;k++)if(descendants.has(part.skin.joints[part.joints[j+k]]))influence+=part.weights[j+k];
        if(influence>.95)indices.push(j/4*3);
      }
      if(indices.length)leg.sole.push([part,indices]);
    }
    [leg.centerX,,leg.centerZ]=point(leg.marker);
  }
  if(runClip&&stanceWindows&&escortLegs.length){
    strideLength=escortLegs.reduce((sum,leg)=>{
      const [start,end]=leg.window;
      applySample({clip:runClip,age:wrap(start)*runClip.duration,grounded:true});updateWorld();
      const front=point(leg.marker)[2];
      applySample({clip:runClip,age:wrap(end)*runClip.duration,grounded:true});updateWorld();
      const back=point(leg.marker)[2];
      return sum+Math.max(0,front-back)/(end-start);
    },0)/escortLegs.length;
    lastSample=null;
  }
  // Retarget the nearly in-place swordsman and the boar's long sprint to escort gaits.
  escortStride=mounted?2.55:runClip?.name==='jy_yezhuwang001@run'?strideLength*.65:strideLength||1.12;
  escortHop=idle==='mon_jinlianyt_001@idle';
  function addGroundRun(baseClip){
    const existing=clips.get(model.extras?.groundRun)||runClip;
    if(existing)return existing.name;
    const base=clips.get(baseClip)||idleClip;
    applySample({clip:base,age:0,time:0,grounded:true});
    const duration=.64,times=Float32Array.from({length:17},(_,i)=>duration*i/16);
    const tracks=base.tracks.filter(track=>!strideBones.some(([node])=>node===track.node&&track.path==='rotation'))
      .map(track=>({...track,times:new Float32Array([0]),values:nodes[track.node][track.path].slice()}));
    for(const [node,amplitude,offset] of strideBones){
      const [x,y,z,w]=nodes[node].rotation;
      const calf=nodes[node].definition.name.endsWith('Calf');
      const values=new Float32Array(times.length*4);
      times.forEach((_,i)=>{
        const cycle=Math.sin(i/16*2*Math.PI+offset);
        const angle=(calf?Math.max(0,cycle):cycle)*amplitude*1.35/2;
        const c=Math.cos(angle),s=Math.sin(angle);
        values.set([x*c+y*s,y*c-x*s,z*c+w*s,w*c-z*s],i*4);
      });
      tracks.push({node,path:'rotation',times,values});
    }
    const name='roam-ground-run';
    clips.set(name,{name,duration,tracks});
    lastSample=null;
    return name;
  }
  return {parts,clips,idle,height,strideLength,escortStride,escortHop,addGroundRun,groundIdle,run:model.extras?.run,
    death:animations.find(clip=>clip.name.endsWith('@die'))?.name,gltf:{pose,vertices,anchor}};
}
