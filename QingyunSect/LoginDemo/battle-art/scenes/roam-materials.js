/* Original1.3.0 star03/cloud3D GLES3 program9 port. Full evidence in cloud-original-9.glsl.
   Required only for batches containing cloud3D; retain legacy rendering for other batches.
   Draw these layers in exported order, with depth write enabled (original material ZWrite1).
   No procedural geometry or replacement cloud noise is introduced. */
(function(global){"use strict";
const vertex="\nattribute vec3 point; attribute vec3 normal;\nuniform mat4 clipFromWorld; uniform mat4 sourceFromExport;\nuniform vec3 cloudCamera; uniform vec3 rimDirection;\nuniform float backSss; uniform float baseSss; uniform float layerCutoff;\nvarying vec3 sourcePoint; varying vec3 sourceNormal; varying float sss;\nvoid main(){\n  gl_Position=clipFromWorld*vec4(point,1.);\n  sourcePoint=(sourceFromExport*vec4(point,1.)).xyz;\n  sourceNormal=normalize(mat3(sourceFromExport)*normal);\n  vec3 v=normalize(cloudCamera-sourcePoint);\n  vec3 r=normalize(normalize(rimDirection)+sourceNormal*backSss);\n  sss=clamp(pow(clamp(dot(v,-r),0.,1.),2.*(1.+layerCutoff))*baseSss,0.,1.);\n}\n",fragment="\nuniform sampler2D noiseAtlas;\nuniform vec3 noiseDimensions;\nuniform float noiseScale; uniform vec3 cloudTime; uniform vec3 speed;\nuniform vec3 waves; uniform vec4 cloudPow; uniform float layerCutoff;\nuniform vec4 gradientColor; uniform vec4 rimColor;\nuniform vec3 lightColor; uniform vec3 darkColor; uniform vec3 mainLightDirection;\nuniform float brightness; uniform float occlusion; uniform float instanceCount;\nuniform float ditherStrength; uniform float cloudShadowOffset; uniform float luminanceScale;\nvarying vec3 sourcePoint; varying vec3 sourceNormal; varying float sss;\nvec3 sampleSlice(vec2 xy,float z){\n float cols=ceil(sqrt(noiseDimensions.z));float rows=ceil(noiseDimensions.z/cols);\n vec2 tile=vec2(mod(z,cols),floor(z/cols));vec2 tileSize=noiseDimensions.xy+vec2(2.);\n return texture2D(noiseAtlas,(tile*tileSize+vec2(1.)+fract(xy)*noiseDimensions.xy)/(tileSize*vec2(cols,rows))).rgb;\n}\nvec3 volumeNoise(vec3 uv){\n float n=noiseDimensions.z;float z=fract(uv.z)*n-.5;float lo=floor(z);\n return mix(sampleSlice(uv.xy,mod(lo+n,n)),sampleSlice(uv.xy,mod(lo+1.+n,n)),fract(z));\n}\nvoid main(){\n vec2 d=gl_FragCoord.xy+vec2(layerCutoff*333.299988);\n float random=fract(52.9829178*fract(dot(d,vec2(.0671105608,.00583714992))))-.5;\n vec3 uv=sourcePoint/noiseScale+cloudTime*speed+vec3(random*.025*ditherStrength);\n uv.z+=cloudShadowOffset;\n float density=dot(volumeNoise(uv)-vec3(cloudPow.z),waves)-layerCutoff+random*.04;\n float a=pow(smoothstep(cloudPow.x,cloudPow.y,density),cloudPow.w);\n if(a<.005)discard;\n float lambert=max(dot(normalize(sourceNormal),mainLightDirection),0.)*.5+.5;\n vec3 color=mix(darkColor,lightColor,lambert)*brightness;\n color*=mix(occlusion,1.,layerCutoff/instanceCount);\n color=color*gradientColor.rgb+sss*a*rimColor.rgb*rimColor.a*layerCutoff;\n gl_FragColor=vec4(color*luminanceScale,a*gradientColor.a);\n}\n";
function compile(gl,type,source){const s=gl.createShader(type);gl.shaderSource(s,'precision highp float;\n'+source);gl.compileShader(s);if(!gl.getShaderParameter(s,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(s));return s;}
function createCloudProgram(gl){const p=gl.createProgram();gl.attachShader(p,compile(gl,gl.VERTEX_SHADER,vertex));gl.attachShader(p,compile(gl,gl.FRAGMENT_SHADER,fragment));gl.linkProgram(p);if(!gl.getProgramParameter(p,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(p));return p;}
function columnMajor(m){const a=new Float32Array(16);for(let r=0;r<4;r++)for(let c=0;c<4;c++)a[c*4+r]=m[r][c];return a;}
function bindCloudUniforms(gl,p,art,batch,clipFromWorld,eye,frame){
 const c=batch.cloud3D,g=art.cloudGlobals||{},m=art.sourceFromExport;
 if(!c||!m)throw Error('cloud3D batch and sourceFromExport required');
 gl.useProgram(p); const scalar=(k,v)=>gl.uniform1f(gl.getUniformLocation(p,k),v);
 const vec=(k,v)=>gl['uniform'+v.length+'fv'](gl.getUniformLocation(p,k),v);
 gl.uniformMatrix4fv(gl.getUniformLocation(p,'clipFromWorld'),false,clipFromWorld);
 gl.uniformMatrix4fv(gl.getUniformLocation(p,'sourceFromExport'),false,columnMajor(m));
 vec('cloudCamera',m.slice(0,3).map(r=>r[0]*eye[0]+r[1]*eye[1]+r[2]*eye[2]+r[3]));
 frame=frame||0;vec('cloudTime',[frame/1800,frame/90,frame/45]);
 vec('noiseDimensions',c.noiseDimensions||[32,32,16]);
 const fields={noiseScale:'noiseScale',speed:'speed',waves:'waves',cloudPow:'pow',layerCutoff:'cutoff',gradientColor:'gradient',rimColor:'rimColor',rimDirection:'rimDirection',backSss:'backSss',baseSss:'baseSss',lightColor:'lightColor',darkColor:'darkColor',brightness:'brightness',occlusion:'occlusion',instanceCount:'count',ditherStrength:'dither'};
 Object.keys(fields).forEach(k=>{const v=c[fields[k]];Array.isArray(v)?vec(k,v):scalar(k,v);});
 vec('mainLightDirection',g.mainLightDirection||[0,1,0]);scalar('cloudShadowOffset',g.cloudShadowOffset||0);scalar('luminanceScale',g.luminanceScale===undefined?1:g.luminanceScale);
 gl.uniform1i(gl.getUniformLocation(p,'noiseAtlas'),0);
}
function drawCloudBatch(gl,p,art,batch,vertexBuffer,indexBuffer,indexCount,noiseTexture,clipFromWorld,eye,frame){
 bindCloudUniforms(gl,p,art,batch,clipFromWorld,eye,frame);
 gl.bindBuffer(gl.ARRAY_BUFFER,vertexBuffer);gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,indexBuffer);
 [['point',0],['normal',12]].forEach(v=>{const a=gl.getAttribLocation(p,v[0]);gl.enableVertexAttribArray(a);gl.vertexAttribPointer(a,3,gl.FLOAT,false,40,v[1]);});
 gl.activeTexture(gl.TEXTURE0);gl.bindTexture(gl.TEXTURE_2D,noiseTexture);
 // Upload atlas PNG with UNPACK_FLIP_Y_WEBGL=false, LINEAR filtering, CLAMP_TO_EDGE, no mipmaps.
 gl.enable(gl.DEPTH_TEST);gl.depthMask(true);gl.enable(gl.CULL_FACE);gl.cullFace(gl.BACK);gl.frontFace(gl.CCW);gl.enable(gl.BLEND);gl.blendFunc(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA);
 gl.drawElements(gl.TRIANGLES,indexCount,gl.UNSIGNED_SHORT,0);
 // Caller restores its normal pass state and attribute bindings afterward.
}
global.qingyunRoamMaterials={cloudVertex:vertex,cloudFragment:fragment,createCloudProgram,bindCloudUniforms,drawCloudBatch};
})(typeof window!=='undefined'?window:globalThis);
