async function loadBattleGlb(source,gl){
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
  function applySample({clip,age,from,weight=1,time=age}){
    if(from&&weight<1){
      applySample(from);
      nodes.forEach((node,n)=>channels.forEach((path,i)=>previous[n][i].set(node[path])));
    }
    for(const node of nodes)channels.forEach((path,i)=>node[path].set(node.definition[path]??defaults[i]));
    if(clip!==idleClip)for(const track of idleClip.tracks)applyTrack(track,time%idleClip.duration||0);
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
  function pose(clip,age,{from,weight,time=age,grounded=false,stridePhase=null}={}){
    if(lastSample?.clip===clip&&lastSample.age===age&&lastSample.from===from&&lastSample.weight===weight&&lastSample.time===time&&lastSample.grounded===grounded&&lastSample.stridePhase===stridePhase)return;
    lastSample={clip,age,from,weight,time,grounded,stridePhase};poseVersion++;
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
      for(const [index,joint] of skin.joints.entries())multiply(skin.matrices[index],nodes[joint].world,skin.bind,index*16);
    }
    const rigid=nodes[nodeIndex].world;
    for(let i=0,j=0;i<positions.length;i+=3,j+=4){
      const x=positions[i],y=positions[i+1],z=positions[i+2];
      let px=0,py=0,pz=0;
      if(skin){
        for(let k=0;k<4;k++){
          const weight=weights[j+k];
          if(!weight)continue;
          const m=skin.matrices[joints[j+k]];
          px+=weight*(m[0]*x+m[4]*y+m[8]*z+m[12]);
          py+=weight*(m[1]*x+m[5]*y+m[9]*z+m[13]);
          pz+=weight*(m[2]*x+m[6]*y+m[10]*z+m[14]);
        }
      }else{
        px=rigid[0]*x+rigid[4]*y+rigid[8]*z+rigid[12];
        py=rigid[1]*x+rigid[5]*y+rigid[9]*z+rigid[13];
        pz=rigid[2]*x+rigid[6]*y+rigid[10]*z+rigid[14];
      }
      posed[i]=-px;posed[i+1]=py;posed[i+2]=pz;
    }
    return posed;
  }

  const anchorIndices=model.extras?.anchors??{};
  function anchor(name,clip,age,options){
    if(!Object.hasOwn(anchorIndices,name))return null;
    pose(clip,age,options);
    const m=nodes[anchorIndices[name]].world;
    return {x:-m[12],y:m[13],z:m[14]};
  }
  pose(clips.get(idle),0);
  let height=0;
  for(const part of parts){
    if(part.p.attachment)continue;
    const stream=vertices(part);
    for(let i=1;i<stream.length;i+=3)height=Math.max(height,stream[i]);
  }
  return {parts,clips,idle,height,death:animations.find(clip=>clip.name.endsWith('@die'))?.name,gltf:{pose,vertices,anchor}};
}
