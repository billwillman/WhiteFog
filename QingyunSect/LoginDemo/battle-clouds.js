const BATTLE_PITCH=38*Math.PI/180;
async function makeCavernFog(gl,art){
  const resolution=128,size=80,texel=size/resolution,grid=128,duration=1.35;
  const cutouts=new Map(),bands=new Float32Array(resolution**2*4),pixels=new Uint8Array(resolution**2*4);
  const edge=Float32Array.from({length:resolution},(_,i)=>Math.min(1,(i+.5)*20/resolution)*Math.min(1,(resolution-i-.5)*20/resolution));
  const noise=await texture(gl,art.noise,false,false);
  gl.bindTexture(gl.TEXTURE_2D,noise);
  for(const axis of [gl.TEXTURE_WRAP_S,gl.TEXTURE_WRAP_T])gl.texParameteri(gl.TEXTURE_2D,axis,gl.REPEAT);
  gl.generateMipmap(gl.TEXTURE_2D);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
  const vertexTextures=gl.getParameter(gl.MAX_VERTEX_TEXTURE_IMAGE_UNITS)>=1;
  const cap=await texture(gl,art.cap,true,false);
  const mask=gl.createTexture();
  gl.bindTexture(gl.TEXTURE_2D,mask);
  gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,resolution,resolution,0,gl.RGBA,gl.UNSIGNED_BYTE,pixels);
  for(const axis of [gl.TEXTURE_WRAP_S,gl.TEXTURE_WRAP_T])gl.texParameteri(gl.TEXTURE_2D,axis,gl.CLAMP_TO_EDGE);
  for(const filter of [gl.TEXTURE_MIN_FILTER,gl.TEXTURE_MAG_FILTER])gl.texParameteri(gl.TEXTURE_2D,filter,gl.LINEAR);
  const shaderConstants=vertexTextures?art.fog.common.replace('#define FOG_MOBILE',''):art.fog.common;
  const layerMix=`
    float layers(float outside, float edgeBand, float halfBand, float fullBand, vec3 b){
      return mix(mix(mix(outside,edgeBand,b.x),halfBand,b.y),fullBand,b.z);
    }`;
  const common=`uniform sampler2D clouds, maskTex;
    uniform float time;
    uniform vec2 center;
    varying vec3 world;
    `+shaderConstants+layerMix+`
    vec4 maskSample(vec2 p){
      return texture2D(maskTex,(p-center)/80.0+0.5);
    }`;
  const vertexCommon=vertexTextures?common:`
    uniform vec2 center;
    varying vec3 world;
    attribute vec4 maskValue;
    #define _OffsetOutside 0.5
    #define _OffsetEdge 1.0
    #define _OffsetHalf 3.0
    `+layerMix;
  const program=makeProgram(gl,vertexCommon+`
    attribute vec2 point;
    uniform mat4 clipFromWorld;
    void main(){
      vec2 xz=center+point;
      vec4 m=${vertexTextures?'maskSample(xz)':'maskValue'};
      float cloud=${vertexTextures?'CloudValue(xz*3.1,true)':'0.5'};
      float offset=layers(_OffsetOutside,_OffsetEdge,_OffsetHalf,6.0,vec3(m.a,m.g,m.r));
      float y=4.32+mix(-1.68,1.68,cloud)-offset;
      world=vec3(xz.x,y,xz.y);
      gl_Position=clipFromWorld*vec4(world,1.0);
    }`,common+`
    uniform sampler2D matcap;
    uniform vec3 eye;
    void main(){
      vec4 m=maskSample(world.xz);
      vec3 bands=vec3(m.a,m.b,m.r);
      if(bands.z>0.998)discard;
      float cloud=CloudValue(world.xz*3.1,false);
      vec3 toWorld=world-eye;
      vec3 cameraRay=normalize(toWorld);
      vec3 view=-cameraRay;
      vec2 nUv=world.xz*(3.1*0.01*_BaseScale*_BaseCloudsScale)+_BaseCloudsSpeed.xy*(time*_BaseSpeed);
      vec2 eps=vec2(2.0/1024.0,0.0);
      vec2 grad=vec2(
        texture2D(clouds,nUv+eps).r-texture2D(clouds,nUv-eps).r,
        texture2D(clouds,nUv+eps.yx).r-texture2D(clouds,nUv-eps.yx).r
      )*3.0;
      vec3 surfNormal=normalize(vec3(-grad.x,1.0,-grad.y));
      `+art.fog.light.replace('normalize(vec3(0.,1.,0.))','surfNormal')+`
      float sheen=texture2D(matcap,surfNormal.xz*0.45+0.5).r;
      rgb+=vec3(0.06,0.075,0.095)*cloud*sheen;
      vec3 rBands=vec3(m.a,m.g,m.r);
      float reveal=layers(0.0,_AlphaOuter-cloud*_CloudsOpacityOuter,
                          _AlphaHalf-cloud*_CloudsOpacityHalf,1.0,rBands);
      float fadeDistance=layers(0.0,2.4,2.6,5.2,rBands);
      float gap=world.y<=0.0?0.0:world.y/max(0.22,-cameraRay.y);
      float fade=fadeDistance<=0.001?1.0:saturate(gap/fadeDistance);
      fade=smoothstep(0.0,1.0,pow(fade,2.0));
      float alpha=saturate(pow(abs((1.0-reveal)*fade),_AlphaPower)*_AlphaMultiply);
      if(alpha<=0.003)discard;
      vec3 srgb=mix(12.92*rgb,1.055*pow(max(rgb,vec3(0.0)),vec3(1.0/2.4))-0.055,
                    step(vec3(0.0031308),rgb));
      gl_FragColor=vec4(srgb,alpha);
    }`,vertexTextures?['point']:['point','maskValue']);
  const loc=Object.fromEntries(['clouds','maskTex','matcap','time','center','eye','clipFromWorld'].map(name=>[name,gl.getUniformLocation(program,name)]));
  const vertices=[],indices=[];
  for(let z=0;z<=grid;z++)for(let x=0;x<=grid;x++){
    vertices.push((x/grid-.5)*size,(z/grid-.5)*size);
    if(x<grid&&z<grid){const a=z*(grid+1)+x;indices.push(a,a+1,a+grid+1,a+1,a+grid+2,a+grid+1);}
  }
  const vb=buffer(gl,gl.ARRAY_BUFFER,new Float32Array(vertices)),ib=buffer(gl,gl.ELEMENT_ARRAY_BUFFER,new Uint16Array(indices));
  const vertexMask=vertexTextures?null:new Float32Array((grid+1)**2*4);
  const vertexMaskBuffer=vertexTextures?null:buffer(gl,gl.ARRAY_BUFFER,vertexMask,gl.DYNAMIC_DRAW);
  const clamp=n=>Math.max(0,Math.min(1,n));
  const curve=t=>t*t*(3-2*t);
  let clock=0,heroPos=null,hasCompanion=false;
  function set(marker,target,maxRadius,immediate=false){
    const previous=cutouts.get(marker),visibility=target===2?3:target*2;
    maxRadius??=previous?.maxRadius;
    cutouts.set(marker,{target,maxRadius,start:clock,fromRadius:previous?.radius??0,
      fromVisibility:previous?.visibility??0,radius:immediate?target*.5*maxRadius:previous?.radius??0,
      visibility:immediate?visibility:previous?.visibility??0,immediate});
  }
  function stamp(x,z,radius,visibility,cx,cz,endX=x,endZ=z){
    if(visibility<=0)return;
    const fullInner=.58*radius,fullBlend=2.15;
    const wispyInner=.72*radius,wispyBlend=visibility<=2?2.5:2.5+.6*(visibility-2);
    const litInner=1.8*radius,litBlend=18.0;
    const outer=5*radius,rimBlend=14.0;
    const tx=(x-cx)/texel+(resolution-1)*.5,tz=(z-cz)/texel+(resolution-1)*.5;
    const dx=(endX-x)/texel,dz=(endZ-z)/texel,lengthSquared=dx*dx+dz*dz;
    const extent=Math.max(outer+rimBlend,litInner+litBlend)/texel;
    const full=clamp(visibility-2),half=clamp(visibility-1),rim=clamp(visibility);
    const x0=Math.max(0,Math.ceil(tx+Math.min(0,dx)-extent));
    const x1=Math.min(resolution-1,Math.floor(tx+Math.max(0,dx)+extent));
    const z0=Math.max(0,Math.ceil(tz+Math.min(0,dz)-extent));
    const z1=Math.min(resolution-1,Math.floor(tz+Math.max(0,dz)+extent));
    for(let j=z0;j<=z1;j++){
      for(let i=x0;i<=x1;i++){
        const px=i-tx,pz=j-tz;
        const along=lengthSquared?clamp((px*dx+pz*dz)/lengthSquared):0;
        const distance=Math.hypot(px-along*dx,pz-along*dz)*texel,p=(j*resolution+i)*4;
        bands[p]=Math.max(bands[p],full*curve(clamp((fullInner+fullBlend-distance)/fullBlend)));
        bands[p+1]=Math.max(bands[p+1],half*curve(clamp((wispyInner+wispyBlend-distance)/wispyBlend)));
        bands[p+2]=Math.max(bands[p+2],rim*curve(clamp((litInner+litBlend-distance)/litBlend)));
        bands[p+3]=Math.max(bands[p+3],rim*curve(clamp((outer+rimBlend-distance)/rimBlend)));
      }
    }
  }
  function draw(matrix,time,[cx,cz],eye){
    const ox=Math.floor(cx/texel)*texel;
    const oz=Math.floor((cz+6)/texel)*texel;
    clock=time;bands.fill(0);
    for(const [marker,cut] of cutouts){
      const p=cut.immediate?1:clamp((time-cut.start)/duration);
      // Unity's two-way transition samples the same curve in reverse on closure.
      const weight=cut.target===0?1-curve(1-p):curve(p);
      cut.radius=cut.fromRadius+(cut.target*.5*cut.maxRadius-cut.fromRadius)*weight;
      cut.visibility=cut.fromVisibility+((cut.target===2?3:cut.target*2)-cut.fromVisibility)*weight;
      stamp(marker.x,marker.z,cut.radius,cut.visibility,ox,oz,marker.x2,marker.z2);
      if(cut.target===0&&p===1)cutouts.delete(marker);
    }
    if(heroPos){
      stamp(heroPos[0],heroPos[1],2.5,3,ox,oz);
      if(hasCompanion)stamp(heroPos[0]-.45,heroPos[1]-.2,2.65,3,ox,oz);
    }
    for(let i=0;i<resolution**2;i++){
      const p=i*4,border=edge[i%resolution]*edge[Math.floor(i/resolution)];
      pixels[p]=Math.round(bands[p]*border*255);
      pixels[p+1]=Math.round(bands[p+1]*border*255);
      pixels[p+2]=Math.round(Math.max(.56,bands[p+2])*border*255);
      pixels[p+3]=Math.round(bands[p+3]*border*255);
    }
    gl.useProgram(program);bindTexture(gl,0,noise);bindTexture(gl,1,cap);bindTexture(gl,2,mask);
    gl.texSubImage2D(gl.TEXTURE_2D,0,0,0,resolution,resolution,gl.RGBA,gl.UNSIGNED_BYTE,pixels);
    gl.uniform1i(loc.clouds,0);gl.uniform1i(loc.matcap,1);gl.uniform1i(loc.maskTex,2);
    gl.uniform1f(loc.time,time);gl.uniform2f(loc.center,ox,oz);gl.uniform3fv(loc.eye,eye);
    gl.uniformMatrix4fv(loc.clipFromWorld,false,matrix);
    gl.disable(gl.DEPTH_TEST);gl.depthMask(false);gl.enable(gl.BLEND);
    gl.blendFuncSeparate(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA,gl.ONE,gl.ONE_MINUS_SRC_ALPHA);
    gl.bindBuffer(gl.ARRAY_BUFFER,vb);attribute(gl,0,2);
    for(let i=1;i<=3;i++)gl.disableVertexAttribArray(i);
    if(vertexMask){
      // Grid vertices sit between mask texel centers. Match GL_LINEAR with clamped borders.
      for(let z=0;z<=grid;z++)for(let x=0;x<=grid;x++){
        const left=Math.max(0,x-1),right=Math.min(resolution-1,x);
        const top=Math.max(0,z-1)*resolution,bottom=Math.min(resolution-1,z)*resolution;
        const p=(z*(grid+1)+x)*4;
        for(let channel=0;channel<4;channel++){
          vertexMask[p+channel]=(pixels[(top+left)*4+channel]+pixels[(top+right)*4+channel]+
            pixels[(bottom+left)*4+channel]+pixels[(bottom+right)*4+channel])/(4*255);
        }
      }
      gl.bindBuffer(gl.ARRAY_BUFFER,vertexMaskBuffer);
      gl.bufferSubData(gl.ARRAY_BUFFER,0,vertexMask);
      attribute(gl,1,4);
    }
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,ib);gl.drawElements(gl.TRIANGLES,indices.length,gl.UNSIGNED_SHORT,0);
    if(vertexMask)gl.disableVertexAttribArray(1);
    gl.disable(gl.BLEND);gl.enable(gl.DEPTH_TEST);gl.depthMask(true);
  }
  return {set,draw,follow:(x,z,companion=false)=>{heroPos=[x,z];hasCompanion=companion;}};
}
// The build reads FogOfWar.shader and its mobile material directly.
async function makeBattleClouds(gl,art,mood='celadon'){
  const amber=mood==='amber',thunder=mood==='thunder';
  const tint=amber?'vec3(1.08,1.01,.88)':thunder?'vec3(.76,.80,1.16)':'vec3(1.)';
  const haloColor=amber?'vec3(.36,.23,.09)':thunder?'mix(vec3(.14,.42,.66),vec3(.43,.20,.70),flash.w)':'mix(vec3(.12,.29,.38),vec3(.28,.16,.37),flash.w)';
  const period=thunder?2.15:3.6;
  const noise=await texture(gl,art.noise,false,false);
  gl.bindTexture(gl.TEXTURE_2D,noise);
  for(const axis of [gl.TEXTURE_WRAP_S,gl.TEXTURE_WRAP_T])gl.texParameteri(gl.TEXTURE_2D,axis,gl.REPEAT);
  gl.generateMipmap(gl.TEXTURE_2D);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
  const cap=await texture(gl,art.cap,true,false);
  const common='uniform sampler2D clouds;uniform float time,aspect; varying vec3 world; \n'+art.fog.common+`
    // MobileFogMask.Stamp: one half-visible region, radius four as in FogPreview.
    vec3 fogBands(vec2 pos){
      float d=distance(pos,vec2(0.,20.));
      float mask=(1.-smoothstep(3.,23.,d))+(1.-smoothstep(60.,120.,d));
      mask=floor(mask*85.+.5)/85.;
      return smoothstep(vec3(0.),vec3(1.),vec3(mask)-vec3(0.,1.,2.));
    }
  `;
  const vertex=common+`
    attribute vec2 point;
    uniform vec2 tilt;
    void main(){
      vec3 eye=vec3(0.,14.,0.),forward=vec3(0.,-tilt.x,tilt.y),up=vec3(0.,tilt.y,tilt.x);
      vec3 ray=forward+.39*(point.y*up+vec3(point.x*aspect,0.,0.));
      world=eye+ray*(-eye.y/ray.y);
      vec3 bands=fogBands(world.xz);
      float offset=mix(mix(_OffsetOutside,_OffsetEdge,bands.x),_OffsetHalf,bands.y);
      world.y=mix(-_DisplacementHeight,_DisplacementHeight,VERTEX_DENSITY)-offset;
      vec3 rel=world-eye;float d=dot(rel,forward);
      gl_Position=vec4(rel.x/(.39*aspect),dot(rel,up)/.39,0.,d);
    }`;
  const fragment=common+`
    uniform sampler2D matcap;uniform vec4 flash;uniform vec2 tilt;
    void main(){
      float cloud=CloudValue(world.xz,false);
      vec3 cameraRay=normalize(world-vec3(0.,14.,0.)),view=-cameraRay;
      vec3 bands=fogBands(world.xz);
      `+art.fog.light+`
      float reveal=mix(mix(0.,_AlphaOuter-cloud*_CloudsOpacityOuter,bands.x),
                       _AlphaHalf-cloud*_CloudsOpacityHalf,bands.y);
      float alpha=clamp(pow(abs(1.-reveal),_AlphaPower)*_AlphaMultiply,0.,1.);
      rgb=mix(darkLit*(1.+_EmissionStrength),rgb,alpha);
      rgb*=${tint};
      vec2 delta=(world.xz-flash.xy)*vec2(.16,.19);
      float halo=max(0.,(exp2(-1.65*dot(delta,delta))-.045)/.955);
      if(halo*flash.z>0.){
        vec2 uv=world.xz*.01*_BaseScale*_BaseCloudsScale+_BaseCloudsSpeed.xy*time*_BaseSpeed;
        vec2 dx=vec2(2./1024.,0.);
        vec2 slope=vec2(texture2D(clouds,uv+dx).r-texture2D(clouds,uv-dx).r,
                        texture2D(clouds,uv+dx.yx).r-texture2D(clouds,uv-dx.yx).r)*4.;
        vec3 normal=normalize(vec3(-slope.x,1.,-slope.y));
        float cap=texture2D(matcap,vec2(normal.x,dot(normal,vec3(0.,tilt.y,tilt.x)))*.475+.5).r;
        rgb+=${haloColor}*flash.z*halo*(.35+.83*cap);
      }
      vec3 srgb=mix(12.92*rgb,1.055*pow(max(rgb,vec3(0.)),vec3(1./2.4))-.055,step(vec3(.0031308),rgb));
      gl_FragColor=vec4(srgb,1.);
    }`;
  const vertexDensity=gl.getParameter(gl.MAX_VERTEX_TEXTURE_IMAGE_UNITS)>0?'CloudValue(world.xz,true)':'0.5';
  const program=makeProgram(gl,vertex.replace('VERTEX_DENSITY',vertexDensity),fragment,['point']);
  const loc=name=>gl.getUniformLocation(program,name), t=loc('time'), ar=loc('aspect'), f=loc('flash');
  gl.useProgram(program);gl.uniform1i(loc('clouds'),0);gl.uniform1i(loc('matcap'),1);
  gl.uniform2f(loc('tilt'),Math.sin(BATTLE_PITCH),Math.cos(BATTLE_PITCH));
  const points=[],indices=[],cols=32,rows=48;
  for(let y=0;y<=rows;y++)for(let x=0;x<=cols;x++){
    points.push((2*x/cols-1)*1.23,(2*y/rows-1)*1.35);
    if(x<cols&&y<rows){const i=y*(cols+1)+x;indices.push(i,i+1,i+cols+1,i+1,i+cols+2,i+cols+1);}
  }
  const vb=buffer(gl,gl.ARRAY_BUFFER,new Float32Array(points)),ib=buffer(gl,gl.ELEMENT_ARRAY_BUFFER,new Uint16Array(indices));
  let cycle=-1,side=1,px=0,py=0,hue=0;
  return function draw(time,aspect){
    const interval=Math.floor(time/period);
    if(cycle!==interval){cycle=interval;side=-side;
      px=side*aspect*(3.8+Math.random()*2.2);py=14+Math.random()*9;hue=Math.random();}
    const phase=time%period-.52,pulse=smooth(0,.34,phase)*(1-smooth(.36,1.55,phase));
    gl.disable(gl.DEPTH_TEST);gl.disable(gl.BLEND);gl.useProgram(program);
    gl.uniform1f(t,time);gl.uniform1f(ar,aspect);gl.uniform4f(f,px,py,pulse,hue);
    bindTexture(gl,0,noise);bindTexture(gl,1,cap);
    gl.bindBuffer(gl.ARRAY_BUFFER,vb);attribute(gl,0,2);
    for(let i=1;i<=3;i++)gl.disableVertexAttribArray(i);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,ib);gl.drawElements(gl.TRIANGLES,indices.length,gl.UNSIGNED_SHORT,0);
  };
}

// Two cloud edges cropped from the supplied ink painting, drawn behind the actors.
async function makePaintedCloudEdges(gl,art){
  const plate=await texture(gl,art.edgeClouds,true,false);
  const program=makeProgram(gl,`
    attribute vec3 corner; uniform float time,aspect,gust;varying vec2 uv;varying float opacity;
    void main(){
      float farSide=corner.z;
      vec2 center=mix(vec2(-.86,-.33),vec2(.91,.38),farSide);
      float width=mix(.57,.47,farSide)+.48*gust*farSide;
      center+=vec2(-.28,-.68)*gust*farSide;
      center+=vec2(.027*sin(time*.24+2.*farSide),.014*sin(time*.19+farSide))*(1.-.5*farSide);
      gl_Position=vec4(center+corner.xy*vec2(width,width*aspect*.69),0.,1.);
      vec2 local=corner.xy*.5+.5;
      uv=vec2(.5*(farSide+mix(.002,.998,local.x)),local.y);
      opacity=mix(.58,.44,farSide);
    }`,`uniform sampler2D plate;varying vec2 uv;varying float opacity;
       void main(){vec4 c=texture2D(plate,uv);gl_FragColor=vec4(c.rgb,c.a*opacity);}`,['corner']);
  const verts=[];
  for(const side of [0,1])for(const [x,y] of [[-1,-1],[1,-1],[-1,1],[-1,1],[1,-1],[1,1]])verts.push(x,y,side);
  const vb=buffer(gl,gl.ARRAY_BUFFER,new Float32Array(verts)),t=gl.getUniformLocation(program,'time'),a=gl.getUniformLocation(program,'aspect');
  const gustLocation=gl.getUniformLocation(program,'gust');
  return function draw(time,aspect,gust){
    gl.useProgram(program);gl.uniform1f(gustLocation,gust);gl.bindBuffer(gl.ARRAY_BUFFER,vb);attribute(gl,0,3);bindTexture(gl,0,plate);
    gl.uniform1f(t,time);gl.uniform1f(a,aspect);gl.enable(gl.BLEND);
    gl.blendFuncSeparate(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA,gl.ONE,gl.ONE_MINUS_SRC_ALPHA);
    gl.drawArrays(gl.TRIANGLES,0,12);gl.disable(gl.BLEND);
  };
}

async function makeEnemyImpostor(gl,enemy){
  if(!enemy)return null;
  const image=await texture(gl,enemy.image,true,false);
  const program=makeProgram(gl,`
    attribute vec2 point; uniform float aspect,ratio;uniform vec2 anchor;uniform vec4 tile;
    varying vec2 uv;
    void main(){
      vec2 p=point*2.-1.;
      gl_Position=vec4(anchor+vec2(.50*p.x,.50*aspect*ratio*p.y),0.,1.);
      uv=tile.xy+tile.zw*point;
    }`,`uniform sampler2D sprite; varying vec2 uv;
    void main(){gl_FragColor=texture2D(sprite,uv);}`,['point']);
  const ar=gl.getUniformLocation(program,'aspect');
  gl.useProgram(program);
  const atlas=enemy.atlas,frame=impostorFrame(atlas,0);
  gl.uniform4f(gl.getUniformLocation(program,'tile'),(frame.x+.5)/atlas.width,1-(frame.y+frame.h-.5)/atlas.height,(frame.w-1)/atlas.width,(frame.h-1)/atlas.height);
  gl.uniform1f(gl.getUniformLocation(program,'ratio'),frame.h/frame.w);
  const vb=buffer(gl,gl.ARRAY_BUFFER,new Float32Array([0,0,1,0,0,1,1,1]));
  const anchor=gl.getUniformLocation(program,'anchor');
  return function draw(aspect,time,at){
    gl.useProgram(program);gl.uniform2fv(anchor,at);gl.bindBuffer(gl.ARRAY_BUFFER,vb);attribute(gl,0,2);bindTexture(gl,0,image);
    gl.uniform1f(ar,aspect);gl.enable(gl.BLEND);gl.blendFunc(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA);
    gl.drawArrays(gl.TRIANGLE_STRIP,0,4);gl.disable(gl.BLEND);
  };
}
