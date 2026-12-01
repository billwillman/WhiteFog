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
  const clips=new Map(),animations=model.animations??[];
  for(const animation of animations){
    const tracks=animation.channels.map(channel=>{
      const sampler=animation.samplers[channel.sampler],{node,path}=channel.target;
      if(!['translation','rotation','scale'].includes(path)||!['LINEAR','STEP'].includes(sampler.interpolation??'LINEAR'))
        throw Error('角色 GLB 动作通道不受支持 '+animation.name);
      return {node,path,times:accessor(sampler.input),values:accessor(sampler.output),step:sampler.interpolation==='STEP'};
    });
    const duration=animation.extras?.duration??Math.max(...tracks.map(track=>track.times.at(-1)));
    const clip={name:animation.name,duration,tracks};
    if(animation.extras?.assetId)clips.set(animation.extras.assetId,clip);
    if(!clips.has(clip.name))clips.set(clip.name,clip);
  }
  const idle=model.extras?.idle??animations[0]?.name;
  if(!clips.has(idle))throw Error('角色 GLB 缺少待机动作');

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
      return {p:{...node.extras,cutoff:material.alphaCutoff??.01},nodeIndex,positions,posed:new Float32Array(positions.length),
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

  let lastClip,lastAge,poseVersion=0;
  function pose(clip,age){
    if(lastClip===clip&&lastAge===age)return;
    lastClip=clip;lastAge=age;poseVersion++;
    for(const node of nodes){
      node.translation.set(node.definition.translation??[0,0,0]);
      node.rotation.set(node.definition.rotation??[0,0,0,1]);
      node.scale.set(node.definition.scale??[1,1,1]);
    }
    for(const track of clip.tracks)applyTrack(track,age);
    for(const [index,parent] of order){
      const node=nodes[index];
      if(node.definition.matrix)node.local.set(node.definition.matrix);else compose(node);
      if(parent===-1)node.world.set(node.local);else multiply(node.world,nodes[parent].world,node.local);
    }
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
  function anchor(name,clip,age){
    if(!Object.hasOwn(anchorIndices,name))return null;
    pose(clip,age);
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
