// Each speaker has a root, a breathing chest and a head joint. Expression
// attachments share mesh UVs, so changing a line never resets the idle pose.
function makePortraitPlayer(frame, url, extraUrl='story-portraits-extra.png') {
  const surface=frame.querySelector('canvas');
  const still=matchMedia('(prefers-reduced-motion: reduce)');
  // Column and row of each authored facial expression in the shared atlas.
  const faces={
    hero:{thoughtful:[0,0],warm:[0,1],intent:[2,0],calling:[2,1]},
    senior:{kind:[1,0],earnest:[1,1]},
    adept:{searching:[3,0],relieved:[3,1]},
    xuzhou:{calm:[0,0],earnest:[0,0]},master:{calm:[1,0],earnest:[1,0]},
    enshi:{calm:[0,1],earnest:[0,1]},jiangyu:{calm:[1,1],earnest:[1,1]}
  };
  let actor=null,expression,cellUV,render=null,request=0,last=-Infinity,renderer=null,revision=0,contextLost=false;
  function draw(stamp){
    request=0;
    if(!actor||document.hidden||!render)return;
    if(stamp-last>=49){
      render(still.matches?0:stamp*.001,...cellUV);
      surface.hidden=false;frame.style.backgroundImage='none';last=stamp;
    }
    if(!still.matches)request=requestAnimationFrame(draw);
  }
  function refresh(){
    cancelAnimationFrame(request);last=-Infinity;
    if(actor&&render&&!document.hidden)request=requestAnimationFrame(draw);
  }
  function build(){
    const gl=surface.getContext('webgl',{alpha:true,premultipliedAlpha:true,antialias:false,depth:false,stencil:false});
    if(!gl)throw Error('WebGL unavailable');
    const prog=makeProgram(gl,`
      attribute vec2 uv; uniform vec2 angles; varying vec2 coord;
      vec2 rotateAt(vec2 p,vec2 pivot,float a){
        vec2 v=p-pivot;float s=sin(a),c=cos(a);
        return pivot+vec2(c*v.x-s*v.y,s*v.x+c*v.y);
      }
      void main(){
        vec2 p=uv*vec2(.75,1.);
        float chest=1.-smoothstep(.48,.96,uv.y);
        float head=1.-smoothstep(.25,.46,uv.y);
        vec2 posed=mix(p,rotateAt(p,vec2(.38,.33),angles.y),head);
        posed=mix(posed,rotateAt(posed,vec2(.38,.88),angles.x),chest);
        posed.y-=.14*angles.x*chest;
        gl_Position=vec4((posed/vec2(.75,1.)-.5)*vec2(1.94,-1.94),0.,1.);coord=uv;
      }`,`varying vec2 coord;uniform sampler2D sheet;uniform vec2 cell,grid;
      void main(){gl_FragColor=texture2D(sheet,(coord+cell)/grid);}`,['uv']);
    const uv=[],indices=[];
    for(let y=0;y<=12;y++)for(let x=0;x<=8;x++){
      const i=y*9+x;uv.push(x/8,y/12);
      if(x<8&&y<12)indices.push(i,i+1,i+9,i+1,i+10,i+9);
    }
    const vb=buffer(gl,gl.ARRAY_BUFFER,new Float32Array(uv));
    const ib=buffer(gl,gl.ELEMENT_ARRAY_BUFFER,new Uint16Array(indices));
    gl.useProgram(prog);gl.uniform1i(gl.getUniformLocation(prog,'sheet'),0);
    const pose=gl.getUniformLocation(prog,'angles'),cell=gl.getUniformLocation(prog,'cell');
    const grid=gl.getUniformLocation(prog,'grid'),textures=new Map();
    return async (source,cols)=>{
      if(!textures.has(source))textures.set(source,texture(gl,source,false,true));
      const tex=await textures.get(source);
      return (t,side,face)=>{
        gl.useProgram(prog);gl.uniform2f(grid,cols,2);
        gl.viewport(0,0,surface.width,surface.height);gl.clearColor(0,0,0,0);gl.clear(gl.COLOR_BUFFER_BIT);
        gl.bindBuffer(gl.ARRAY_BUFFER,vb);attribute(gl,0,2);gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,ib);
        bindTexture(gl,0,tex);
        gl.uniform2f(pose,.012*Math.sin(t*1.8),.018*Math.sin(t*1.45+.6));
        gl.uniform2f(cell,side,face);gl.drawElements(gl.TRIANGLES,indices.length,gl.UNSIGNED_SHORT,0);
      };
    };
  }
  function show(who,face){
    const token=++revision,options=faces[who];
    actor=options?who:null;expression=face;frame.hidden=!actor;
    render=null;surface.hidden=true;refresh();
    if(!actor)return;
    cellUV=options[face]??Object.values(options)[0];
    const cols=['hero','senior','adept'].includes(who)?4:2;
    const source=cols===4?url:extraUrl;
    frame.classList.toggle('right',who!=='hero');
    frame.style.backgroundImage='url("'+source+'")';
    frame.style.backgroundSize=(cols*100)+'% 200%';
    frame.style.backgroundPosition=(cellUV[0]*100/(cols-1))+'% '+(cellUV[1]*100)+'%';
    if(contextLost)return;
    try{
      renderer??=build();
      renderer(source,cols).then(paint=>{
        if(token!==revision)return;
        render=paint;refresh();
      }).catch(()=>{ /* Keep the CSS atlas visible. */ });
    }catch(_){ /* Keep the CSS atlas visible. */ }
  }
  surface.addEventListener('webglcontextlost',event=>{
    event.preventDefault();contextLost=true;show(actor,expression);
  });
  surface.addEventListener('webglcontextrestored',()=>{contextLost=false;renderer=null;show(actor,expression);});
  document.addEventListener('visibilitychange',refresh);
  return {show};
}

function createDialogue(host, template, portraitAtlas, extraAtlas){
  host.replaceChildren(template.content.cloneNode(true));
  const name=host.querySelector('.speaker'),text=host.querySelector('.words');
  const button=host.querySelector('.advance');
  const portrait=makePortraitPlayer(host.querySelector('.portrait-frame'),portraitAtlas,extraAtlas);
  const card=host.querySelector('.dialogue-token-card');
  let next=null;
  button.addEventListener('click',()=>{const action=next;next=null;if(action)action();});
  return {
    show(line,action){
      card.hidden=true;card.replaceChildren();button.hidden=false;
      name.textContent=line.speaker;text.textContent=line.text;
      button.textContent=line.action||'继续';next=action;host.hidden=false;
      portrait.show(line.actor,line.expression);button.focus({preventScroll:true});
    },
    token({icon,title,effect,label,apply,proceed}){
      const image=new Image(56,56);image.alt='';image.src=icon;
      const copy=document.createElement('div'),heading=document.createElement('h2'),detail=document.createElement('p');
      heading.textContent=title;detail.textContent=effect;copy.append(heading,detail);
      const controls=document.createElement('div'),status=document.createElement('p');
      controls.className='token-actions';status.className='token-status';status.setAttribute('role','status');
      function action(text,run){
        const button=document.createElement('button');button.type='button';button.textContent=text;button.onclick=run;
        controls.append(button);return button;
      }
      const primary=action(label,async()=>{
        primary.disabled=skip.disabled=true;
        try{await apply();if(!card.hidden)proceed();}
        catch(error){status.textContent=error.message;primary.disabled=skip.disabled=false;}
      });
      const skip=action('保持原状继续',proceed);
      card.replaceChildren(image,copy,controls,status);card.hidden=false;button.hidden=true;
      primary.focus({preventScroll:true});
    },
    hide(){next=null;card.hidden=true;host.hidden=true;portrait.show(null);},
  };
}
