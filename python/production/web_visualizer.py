"""Dependency-free browser viewer for the local pose WebSocket."""
from __future__ import annotations

import threading
import gzip
import json
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse


_SMPL_MODEL_GZIP = None
_SMPL_MODEL_LOCK = threading.Lock()


def _get_smpl_model_gzip():
    """Build the browser skinning asset once from the local licensed model."""
    global _SMPL_MODEL_GZIP
    with _SMPL_MODEL_LOCK:
        if _SMPL_MODEL_GZIP is not None:
            return _SMPL_MODEL_GZIP

        import numpy as np
        from mobileposer.articulate.model import ParametricModel
        from production.paths import paths

        if not paths.smpl_file.exists():
            return None
        model = ParametricModel(str(paths.smpl_file))
        joints, vertices = model.get_zero_pose_joint_and_vertex()
        joints = joints.cpu().numpy().astype(np.float32)
        vertices = vertices.cpu().numpy().astype(np.float32)
        faces = np.asarray(model.face, dtype=np.int32)

        # The realtime quaternions have already been reflected into Unity's
        # left-handed basis. Reflect the rest mesh too and repair winding.
        joints[:, 0] *= -1
        vertices[:, 0] *= -1
        faces = faces[:, [0, 2, 1]]

        normals = np.zeros_like(vertices)
        triangle_normals = np.cross(
            vertices[faces[:, 1]] - vertices[faces[:, 0]],
            vertices[faces[:, 2]] - vertices[faces[:, 0]],
        )
        for corner in range(3):
            np.add.at(normals, faces[:, corner], triangle_normals)
        normals /= np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-8)

        weights = model._skinning_weights.cpu().numpy().astype(np.float32)
        bone_ids = np.argpartition(weights, -4, axis=1)[:, -4:]
        skin_weights = np.take_along_axis(weights, bone_ids, axis=1)
        skin_weights /= np.maximum(skin_weights.sum(axis=1, keepdims=True), 1e-8)
        parents = [-1 if parent is None else int(parent) for parent in model.parent]
        payload = {
            "vertices": vertices.reshape(-1).round(6).tolist(),
            "normals": normals.reshape(-1).round(6).tolist(),
            "faces": faces.reshape(-1).tolist(),
            "boneIds": bone_ids.astype(np.uint8).reshape(-1).tolist(),
            "weights": skin_weights.reshape(-1).round(6).tolist(),
            "joints": joints.reshape(-1).round(6).tolist(),
            "parents": parents,
        }
        raw = json.dumps(payload, separators=(",", ":")).encode("utf-8")
        _SMPL_MODEL_GZIP = gzip.compress(raw, compresslevel=6)
        return _SMPL_MODEL_GZIP

_HTML = r'''<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>MotionRecover production viewer</title>
<style>*{box-sizing:border-box}body{margin:0;background:#101318;color:#e9edf2;font:14px system-ui,sans-serif;overflow:hidden}header{height:52px;padding:12px 18px;border-bottom:1px solid #2b313b;display:flex;gap:24px;align-items:center}h1{font-size:16px;margin:0}.ok{color:#8bd5a4}.bad{color:#f28b82}main{height:calc(100vh - 52px);display:grid;grid-template-columns:minmax(0,1fr) 280px}.views{position:relative;min-width:0;min-height:0}.views canvas{position:absolute;inset:0;width:100%;height:100%;display:block;background:#171b22}.views #view3d,.views #meshView{display:none;cursor:grab}.views .dragging{cursor:grabbing!important}aside{border-left:1px solid #2b313b;padding:16px;line-height:1.8;overflow:auto}dt{color:#8d98a8;font-size:12px}dd{margin:0 0 8px}button{background:#252c37;color:#e9edf2;border:1px solid #3a4553;border-radius:4px;padding:6px 9px;cursor:pointer;margin:2px}button.active{background:#315d82;border-color:#70b7ff}.hint{color:#8d98a8;font-size:12px;line-height:1.4}input,select{width:100%;background:#171b22;color:#e9edf2;border:1px solid #3a4553;padding:6px;border-radius:3px}pre{white-space:pre-wrap;font-size:11px;line-height:1.35;color:#b8c3d1}@media(max-width:700px){main{grid-template-columns:1fr}aside{position:absolute;right:0;top:52px;width:220px;background:#101318ee}}.tileLabels{position:absolute;inset:0;display:grid;grid-template-columns:1fr 1fr;grid-template-rows:1fr 1fr;pointer-events:none}.tileLabels span{padding:12px 14px;color:#fff;font-weight:700;text-shadow:0 1px 3px #000;background:linear-gradient(#111a,transparent 45px)}</style>
<header><h1>IMUFormer 实时姿态</h1><span id="status" class="bad">连接中...</span><span id="recordState"></span></header><main><div class="views"><canvas id="view"></canvas><canvas id="view3d"></canvas><canvas id="meshView"></canvas><div class="tileLabels"></div></div><aside><div id="modelStatus" class="hint">2.7M</div><div>动作 / 起始姿势：<span id="actionStateView">-</span></div><button id="front">正面</button><button id="side">侧面</button><button id="threeD">3D 关节</button><button id="surface">SMPL 表面</button><hr><div class="hint">原始 IMU 回放使用当前模型重新推理，显示原始与后处理结果。</div><button id="stopRecording" disabled>停止并保存录制</button><label for="recordingSelect">原始 IMU 录制</label><select id="recordingSelect"><option value="">正在加载...</option></select><button id="refreshRecordings">刷新录制列表</button><div id="replayStatus" class="hint">未回放</div><button id="startReplay">开始回放</button><button id="stopReplay">停止回放</button></aside></main>
<script>
/* Raw input recording is controlled by the Python runtime. */
const exerciseCatalog=__EXERCISE_CATALOG__;
document.querySelector('aside').insertAdjacentHTML('afterbegin', '<section><label for="exerciseSelect">动作校准</label><select id="exerciseSelect"></select><label for="startPoseSelect">预测起始姿态</label><select id="startPoseSelect"></select><button id="exerciseStart">开始 / 重新校准</button><button id="exerciseCancel">取消校准</button><div class="hint">默认显示当前模型的原始与后处理结果；开启双模型对比时显示四格。</div><div id="exerciseInstruction" style="line-height:1.5;white-space:pre-wrap"></div><pre id="exerciseResult" aria-live="polite"></pre><hr></section>');
const exerciseSelect=document.getElementById('exerciseSelect'),startPoseSelect=document.getElementById('startPoseSelect'),exerciseInstruction=document.getElementById('exerciseInstruction'),exerciseResult=document.getElementById('exerciseResult');
for(const [id,config] of Object.entries(exerciseCatalog)){let option=document.createElement('option');option.value=id;option.textContent=config.label;exerciseSelect.appendChild(option)}
function fillStartPoses(){let config=exerciseCatalog[exerciseSelect.value];startPoseSelect.innerHTML='';for(const [id,pose] of Object.entries(config.start_poses)){let option=document.createElement('option');option.value=id;option.textContent=pose.instruction;startPoseSelect.appendChild(option)}startPoseSelect.value=config.default_start_pose}
function previewExercise(){let config=exerciseCatalog[exerciseSelect.value],steps=[...config.steps],selected=config.start_poses[startPoseSelect.value];if(!steps.length||steps[steps.length-1].pose!==selected.pose)steps.push(selected);exerciseInstruction.textContent=steps.map((s,i)=>(i+1)+'. '+s.instruction).join('\n')}
function exerciseCommand(command){if(!poseSocket||poseSocket.readyState!==WebSocket.OPEN){exerciseResult.textContent='尚未连接 Python 实时输入';return false}poseSocket.send(JSON.stringify(command));return true}
let exerciseActive=false;
exerciseSelect.onchange=()=>{if(exerciseActive)exerciseCommand({command:'exerciseCalibrationCancel'});fillStartPoses();previewExercise()};
startPoseSelect.onchange=()=>{if(exerciseActive)exerciseCommand({command:'exerciseCalibrationCancel'});previewExercise()};
document.getElementById('exerciseStart').onclick=()=>{exerciseInstruction.textContent='准备';exerciseResult.textContent='';let start=()=>exerciseCommand({command:'exerciseCalibrationStart',action:exerciseSelect.value,startPose:startPoseSelect.value});if(replayRequested&&sendControl({command:'stopReplay'})){replayRequested=false;exerciseResult.textContent='正在退出回放...';setTimeout(start,500)}else start()};
document.getElementById('exerciseCancel').onclick=()=>{exerciseInstruction.textContent='已取消';exerciseCommand({command:'exerciseCalibrationCancel'})};
function syncExercise(m){let state=m.exerciseCalibration;if(!state)return;exerciseActive=Boolean(state.active);document.getElementById('exerciseCancel').disabled=!exerciseActive;document.getElementById('exerciseStart').disabled=m.inputSource==='replay'||exerciseActive;if(exerciseActive){exerciseInstruction.textContent=(state.preparing?'准备':'保持')+' · '+state.remaining+' 秒'+(state.instruction?'\n'+state.instruction:'')}else if(state.outcome==='complete'){exerciseInstruction.textContent='校准已完成'}else if(state.outcome==='failed'){exerciseInstruction.textContent='校准未通过'}else if(state.outcome==='cancelled'){exerciseInstruction.textContent='已取消'}const outcomes={preparing:'正在准备校准。',complete:'校准完成。',failed:'校准未通过，模型继续输出，动作后处理已停用；可重新校准。',cancelled:'已取消，已恢复原校准。'};exerciseResult.textContent=[outcomes[state.outcome]||'',...(state.results||[]),m.controlMessage||''].filter(Boolean).join('\n')}
fillStartPoses();previewExercise();
// WHY: Each of the 24 SMPL joints needs its own offset; a missing entry aborts both live drawings.
const c=document.getElementById('view'),x=c.getContext('2d'),c3=document.getElementById('view3d'),x3=c3.getContext('2d'),cm=document.getElementById('meshView'),gl=cm.getContext('webgl',{antialias:true}),statusEl=document.getElementById('status'),modelStatus=document.getElementById('modelStatus');let mode='front',frame=null,yaw=-.45,pitch=.12,zoom=1,drag=null,mesh=null,poseSocket=null,groundReady=false;
const par=[-1,0,0,0,1,2,3,4,5,6,7,8,9,9,9,12,13,14,16,17,18,19,20,21];
// WHY: These reflected SMPL rest offsets match the model used to fit palm height.
const off=[[0,0,0],[-.059,-.082,-.018],[.060,-.091,-.014],[-.004,.124,-.038],[-.043,-.386,.008],[.043,-.384,-.005],[-.004,.138,.027],[.015,-.427,-.037],[-.019,-.420,-.035],[.002,.056,.003],[-.041,-.060,.122],[.035,-.062,.130],[.013,.212,-.033],[-.072,.114,-.019],[.083,.112,-.024],[-.010,.089,.050],[-.123,.045,-.019],[.113,.047,-.008],[-.255,-.016,-.023],[.260,-.014,-.031],[-.266,.013,-.007],[.269,.007,-.006],[-.087,-.011,-.016],[.089,-.009,-.010]];
function qm(a,b){return[a[3]*b[0]+a[0]*b[3]+a[1]*b[2]-a[2]*b[1],a[3]*b[1]-a[0]*b[2]+a[1]*b[3]+a[2]*b[0],a[3]*b[2]+a[0]*b[1]-a[1]*b[0]+a[2]*b[3],a[3]*b[3]-a[0]*b[0]-a[1]*b[1]-a[2]*b[2]]}function qr(q,v){let r=qm(qm(q,[...v,0]),[-q[0],-q[1],-q[2],q[3]]);return r.slice(0,3)}
const BODY_SPAN=2.0;// metres shown across the view; fixed world origin and fixed ground plane
let panelColumns=2;
const layoutToggle=document.createElement('button');
layoutToggle.id='layoutToggle';
layoutToggle.textContent='Layout: 2 columns';
layoutToggle.title='Toggle comparison panel columns';
layoutToggle.onclick=()=>{panelColumns=panelColumns===2?4:2;layoutToggle.textContent='Layout: '+panelColumns+' columns';document.querySelector('.views').classList.toggle('fourColumnLayout',panelColumns===4);if(frame)draw(frame)};
const layoutStyle=document.createElement('style');layoutStyle.textContent='.views.fourColumnLayout .tileLabels{grid-template-columns:repeat(4,1fr)!important;grid-template-rows:1fr!important}';document.head.appendChild(layoutStyle);
document.querySelector('aside').insertBefore(layoutToggle,document.querySelector('aside > hr'));
function sizeCanvas(canvas,ctx){let w=canvas.clientWidth,h=canvas.clientHeight,d=devicePixelRatio||1;if(canvas.width!==w*d||canvas.height!==h*d){canvas.width=w*d;canvas.height=h*d}ctx.setTransform(d,0,0,d,0,0);ctx.clearRect(0,0,w,h);return[w,h]}
function poseFromMessage(m){let q=Array.from({length:24},(_,i)=>m.joints.slice(4*i,4*i+4)),g=[],p=[],root=m.rootTranslation||[0,0,0];for(let i=0;i<24;i++){let a=par[i];g[i]=a<0?q[i]:qm(g[a],q[i]);p[i]=a<0?root.slice():p[a].map((v,j)=>v+qr(g[a],off[i])[j])}return p}
function viewPoint(v){let cy=Math.cos(yaw),sy=Math.sin(yaw),cp=Math.cos(pitch),sp=Math.sin(pitch),a=[cy*v[0]+sy*v[2],v[1],-sy*v[0]+cy*v[2]];return[a[0],cp*a[1]-sp*a[2],sp*a[1]+cp*a[2]]}
// WHY: The ground is a world reference, so its geometry never reads a pose frame.
const groundCanvas=document.createElement('canvas');groundCanvas.id='groundOverlay';groundCanvas.style.cssText='display:none;background:transparent;pointer-events:none';document.querySelector('.views').insertBefore(groundCanvas,document.querySelector('.tileLabels'));const groundContext=groundCanvas.getContext('2d');
/** Draw the immutable world-y=0 plane in one orbit or surface tile. */
function drawGroundGrid(ctx,rect,project){let[rx,ry,rw,rh]=rect;ctx.save();ctx.beginPath();ctx.rect(rx,ry,rw,rh);ctx.clip();ctx.strokeStyle='#6d9284aa';ctx.lineWidth=1;for(let n=-5;n<=5;n++){let v=n*.25;for(let ends of [[[v,0,-1.25],[v,0,1.25]],[[-1.25,0,v],[1.25,0,v]]]){let a=project(ends[0]),b=project(ends[1]);ctx.beginPath();ctx.moveTo(a[0],a[1]);ctx.lineTo(b[0],b[1]);ctx.stroke()}}ctx.fillStyle='#9fc7b2';ctx.font='11px system-ui';ctx.fillText(groundReady?'地面 y=0':'参考 y=0（未校准）',rx+10,ry+rh-10);ctx.restore()}
function shader(type,source){let s=gl.createShader(type);gl.shaderSource(s,source);gl.compileShader(s);if(!gl.getShaderParameter(s,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(s));return s}
function buffer(data,size,attribute,integer=false){let b=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,b);gl.bufferData(gl.ARRAY_BUFFER,data,gl.STATIC_DRAW);let loc=gl.getAttribLocation(mesh.program,attribute);gl.enableVertexAttribArray(loc);gl.vertexAttribPointer(loc,size,integer?gl.UNSIGNED_BYTE:gl.FLOAT,false,0,0);return b}
async function loadMesh(){if(mesh)return;let button=document.getElementById('surface');button.disabled=true;button.textContent='Loading SMPL...';try{let data=await(await fetch('/api/smpl-model')).json();if(!gl)throw Error('WebGL is unavailable');let cases=Array.from({length:23},(_,i)=>`if(i<${i+.5})return uBones[${i}];`).join(''),vertex=`attribute vec3 aPosition;attribute vec3 aNormal;attribute vec4 aBone;attribute vec4 aWeight;uniform mat4 uBones[24];uniform mat4 uView;varying float vLight;mat4 bone(float i){${cases}return uBones[23];}void main(){mat4 skin=aWeight.x*bone(aBone.x)+aWeight.y*bone(aBone.y)+aWeight.z*bone(aBone.z)+aWeight.w*bone(aBone.w);vec4 world=skin*vec4(aPosition,1.0);vec3 n=normalize(mat3(skin)*aNormal);vLight=.35+.65*max(dot(n,normalize(vec3(-.3,.8,.5))),0.0);gl_Position=uView*world;}`,vs=shader(gl.VERTEX_SHADER,vertex),fs=shader(gl.FRAGMENT_SHADER,'precision mediump float;varying float vLight;void main(){gl_FragColor=vec4(vec3(.36,.66,.86)*vLight,1.0);}'),program=gl.createProgram();gl.attachShader(program,vs);gl.attachShader(program,fs);gl.linkProgram(program);if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(program));mesh={program,joints:data.joints,parents:data.parents,count:data.faces.length};gl.useProgram(program);buffer(new Float32Array(data.vertices),3,'aPosition');buffer(new Float32Array(data.normals),3,'aNormal');buffer(new Uint8Array(data.boneIds),4,'aBone',true);buffer(new Float32Array(data.weights),4,'aWeight');mesh.index=gl.createBuffer();gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,mesh.index);gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,new Uint16Array(data.faces),gl.STATIC_DRAW);gl.enable(gl.DEPTH_TEST);gl.enable(gl.CULL_FACE);button.textContent='SMPL surface'}catch(e){button.textContent='SMPL unavailable';button.title=String(e);throw e}finally{button.disabled=false}}
function quatMatrix(q,t){let[x,y,z,w]=q,x2=x+x,y2=y+y,z2=z+z,xx=x*x2,xy=x*y2,xz=x*z2,yy=y*y2,yz=y*z2,zz=z*z2,wx=w*x2,wy=w*y2,wz=w*z2;return[1-(yy+zz),xy+wz,xz-wy,0,xy-wz,1-(xx+zz),yz+wx,0,xz+wy,yz-wx,1-(xx+yy),0,t[0],t[1],t[2],1]}
// WHY: One synchronized packet carries every active model, so comparison panels depict the same input tick.
/** Label the active model panels and set one or two grid rows. */
const VIEW_MODELS=['v7_imuformer6m_joint7_20261127','v7_imuformer2p7m_joint7_20261128'];const MODEL_SHORT={'v7_imuformer6m_joint7_20261127':'6M','v7_imuformer2p7m_joint7_20261128':'2.7M'};function markTiles(tiles){let labels=document.querySelector('.tileLabels'),key=tiles.modelIds.join(',');if(labels.dataset.models===key)return;let ids=tiles.modelIds,names=ids.length===1?[MODEL_SHORT[ids[0]]+' \u539f\u59cb',MODEL_SHORT[ids[0]]+' \u540e\u5904\u7406']:[...ids.map(id=>MODEL_SHORT[id]+' \u539f\u59cb'),...ids.map(id=>MODEL_SHORT[id]+' \u540e\u5904\u7406')];labels.style.gridTemplateRows=tiles.length===2?'1fr':'1fr 1fr';labels.replaceChildren(...names.map(name=>{let span=document.createElement('span');span.textContent=name;return span}));labels.dataset.models=key}
/** Build two panels for one model or four panels for explicit comparison. */
function viewTiles(m){
// 1. Normalize the phone's single-model packet into the shared panel format.
// WHY: web=False publishes top-level poses and deliberately omits comparison.models.
let models=m.comparison&&m.comparison.models; // Optional desktop comparison poses.
if(!models&&m.model&&m.joints&&m.rawJoints)models={[m.model]:m};
if(!models)return null;
// 2. Preserve raw/processed ordering and processed world translation.
let active=VIEW_MODELS.filter(id=>models[id]); // Models actually present in this frame.
if(!active.length)return null;
let ids=active.length===1?active:VIEW_MODELS; // Stable panel order for desktop comparison.
let tiles=[...ids.map(id=>models[id]?{joints:models[id].rawJoints,rootTranslation:[0,0,0]}:null),...ids.map(id=>models[id]?{joints:models[id].joints,rootTranslation:models[id].rootTranslation||[0,0,0]}:null)]; // Drawable panel poses.
tiles.modelIds=active;return tiles}
/** Return two full-height or four half-height panel rectangles in CSS pixels. */
function tileRects(w,h,count=4){let columns=Math.min(panelColumns,count),rows=Math.ceil(count/columns),cellW=w/columns,cellH=h/rows;return Array.from({length:count},(_,i)=>[i%columns*cellW,Math.floor(i/columns)*cellH,cellW,cellH])}
/** Draw the same 24-joint skeleton in every raw and processed front/side cell. */
function draw2d(tiles){let[w,h]=sizeCanvas(c,x),rects=tileRects(w,h,tiles.length);x.fillStyle='#171b22';x.fillRect(0,0,w,h);tiles.forEach((tile,index)=>{if(!tile)return;let[rx,ry,rw,rh]=rects[index],pts=poseFromMessage(tile),scale=Math.min(rw,rh)*.82/BODY_SPAN,ground=ry+rh*.83,xy=v=>[rx+rw/2+(mode==='front'?v[0]:v[2])*scale,ground-v[1]*scale];x.save();x.beginPath();x.rect(rx,ry,rw,rh);x.clip();x.strokeStyle='#6d9284';x.lineWidth=2;x.beginPath();x.moveTo(rx,ground);x.lineTo(rx+rw,ground);x.stroke();x.fillStyle='#9fc7b2';x.font='11px system-ui';x.fillText(groundReady?'地面 y=0':'参考 y=0（未校准）',rx+10,ground-8);x.strokeStyle=index<tiles.length/2?'#70b7ff':'#ff8a65';x.lineWidth=4;x.lineCap='round';for(let j=1;j<24;j++){let a=xy(pts[par[j]]),b=xy(pts[j]);x.beginPath();x.moveTo(...a);x.lineTo(...b);x.stroke()}x.fillStyle=index<tiles.length/2?'#b6dfff':'#ffd1c2';pts.forEach((v,j)=>{let a=xy(v);x.beginPath();x.arc(...a,j?3.5:5,0,Math.PI*2);x.fill()});x.restore()});x.strokeStyle='#ffffff55';x.beginPath();x.moveTo(w/2,0);x.lineTo(w/2,h);if(tiles.length===4){x.moveTo(0,h/2);x.lineTo(w,h/2)}x.stroke()}
/** Draw the processed or raw world skeleton with the shared orbit camera. */
function draw3d(tiles){let[w,h]=sizeCanvas(c3,x3),rects=tileRects(w,h,tiles.length);x3.fillStyle='#171b22';x3.fillRect(0,0,w,h);tiles.forEach((tile,index)=>{if(!tile)return;let[rx,ry,rw,rh]=rects[index],pts=poseFromMessage(tile).map(viewPoint),scale=Math.min(rw*.84,rh*.9)/BODY_SPAN*zoom,project=v=>[rx+rw/2+v[0]*scale,ry+rh*.78-v[1]*scale,v[2]],pp=pts.map(project);x3.save();x3.beginPath();x3.rect(rx,ry,rw,rh);x3.clip();drawGroundGrid(x3,[rx,ry,rw,rh],v=>project(viewPoint(v)));x3.lineCap='round';for(let j=1;j<24;j++){let a=pp[par[j]],b=pp[j];x3.strokeStyle=index<tiles.length/2?'#70b7ff':'#ff8a65';x3.lineWidth=5;x3.beginPath();x3.moveTo(a[0],a[1]);x3.lineTo(b[0],b[1]);x3.stroke()}x3.fillStyle='#d8e6f3';for(let point of pp){x3.beginPath();x3.arc(point[0],point[1],3.5,0,Math.PI*2);x3.fill()}x3.restore()});x3.strokeStyle='#ffffff55';x3.beginPath();x3.moveTo(w/2,0);x3.lineTo(w/2,h);if(tiles.length===4){x3.moveTo(0,h/2);x3.lineTo(w,h/2)}x3.stroke()}
/** Skin one SMPL surface inside one of the four WebGL viewports. */
function drawMeshTile(tile,rect,height,d){let[rx,ry,rw,rh]=rect,px=Math.round(rx*d),py=Math.round((height-ry-rh)*d),pw=Math.round(rw*d),ph=Math.round(rh*d);gl.viewport(px,py,pw,ph);gl.scissor(px,py,pw,ph);gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);let q=Array.from({length:24},(_,i)=>tile.joints.slice(4*i,4*i+4)),g=[],p=[],root=tile.rootTranslation,bones=new Float32Array(24*16);for(let i=0;i<24;i++){let a=mesh.parents[i],j=mesh.joints.slice(i*3,i*3+3);if(a<0){g[i]=q[i];p[i]=root.slice()}else{g[i]=qm(g[a],q[i]);let ja=mesh.joints.slice(a*3,a*3+3),bone=j.map((v,k)=>v-ja[k]),r=qr(g[a],bone);p[i]=p[a].map((v,k)=>v+r[k])}let rj=qr(g[i],j),t=p[i].map((v,k)=>v-rj[k]);bones.set(quatMatrix(g[i],t),i*16)}let cy=Math.cos(yaw),sy=Math.sin(yaw),cp=Math.cos(pitch),sp=Math.sin(pitch),s=1.05*zoom,sx=s*rh/Math.max(rw,1),view=new Float32Array([cy*sx,sp*sy*s,-.2*cp*sy,0,0,cp*s,.2*sp,0,sy*sx,-sp*cy*s,.2*cp*cy,0,0,.10,0,1]);gl.uniformMatrix4fv(gl.getUniformLocation(mesh.program,'uBones[0]'),false,bones);gl.uniformMatrix4fv(gl.getUniformLocation(mesh.program,'uView'),false,view);gl.drawElements(gl.TRIANGLES,mesh.count,gl.UNSIGNED_SHORT,0)}
/** Project the fixed world floor through the same camera as the WebGL mesh. */
function drawSurfaceGround(tiles){let[w,h]=sizeCanvas(groundCanvas,groundContext);tileRects(w,h,tiles.length).forEach((rect,i)=>{if(!tiles[i])return;let[rx,ry,rw,rh]=rect,s=1.05*zoom,sx=s*rh/Math.max(rw,1),cy=Math.cos(yaw),sy=Math.sin(yaw),sp=Math.sin(pitch),project=v=>[rx+rw*(1+sx*(cy*v[0]+sy*v[2]))/2,ry+rh*(1-(s*sp*(sy*v[0]-cy*v[2])+.10))/2];drawGroundGrid(groundContext,rect,project)})}
/** Render both raw and processed SMPL surfaces using separate depth clears. */
function drawMesh(tiles){if(!mesh||!tiles)return;let d=devicePixelRatio||1,w=cm.clientWidth,h=cm.clientHeight;if(cm.width!==Math.round(w*d)||cm.height!==Math.round(h*d)){cm.width=Math.round(w*d);cm.height=Math.round(h*d)}gl.clearColor(.09,.11,.14,1);gl.enable(gl.SCISSOR_TEST);gl.useProgram(mesh.program);gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,mesh.index);gl.disable(gl.SCISSOR_TEST);gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);gl.enable(gl.SCISSOR_TEST);tileRects(w,h,tiles.length).forEach((rect,i)=>tiles[i]&&drawMeshTile(tiles[i],rect,h,d));gl.disable(gl.SCISSOR_TEST);drawSurfaceGround(tiles)}
/** Repaint all cells from the latest live or replay inference packet. */
function draw(m){frame=m;syncExercise(m);const d=m.deadbugLegs||{};groundReady=Number.isFinite(d.holdFloor&&d.holdFloor.floorReferenceYM)||Number.isFinite(d.birddog&&d.birddog.floorReferenceYM);document.getElementById('replayStatus').textContent=m.inputSource==='replay'?'正在回放 '+(m.replayFile||'原始输入'):(m.controlMessage||'实时输入');let tiles=viewTiles(m);if(!tiles){modelStatus.textContent='等待模型推理';return}markTiles(tiles);let shown=tiles.modelIds.map(id=>MODEL_SHORT[id]);modelStatus.textContent=shown.join(' + ')+' · '+(m.inputSource==='replay'?'回放':'实时');if(mode==='3d')draw3d(tiles);else if(mode==='surface')drawMesh(tiles);else draw2d(tiles);let action=m.actionState||{};document.getElementById('actionStateView').textContent=(action.action||m.actionId||'-')+' / '+(action.startPose||'-')}
async function setView(next){if(next==='surface')await loadMesh();mode=next;c.style.display=['front','side'].includes(next)?'block':'none';c3.style.display=next==='3d'?'block':'none';cm.style.display=next==='surface'?'block':'none';groundCanvas.style.display=next==='surface'?'block':'none';for(let id of['front','side','threeD','surface'])document.getElementById(id).classList.toggle('active',(id==='threeD'?'3d':id)===next);if(frame)draw(frame)}
function bindOrbit(canvas){canvas.onpointerdown=e=>{drag=[e.clientX,e.clientY,yaw,pitch];canvas.setPointerCapture(e.pointerId);canvas.classList.add('dragging')};canvas.onpointermove=e=>{if(!drag)return;yaw=drag[2]+(e.clientX-drag[0])*.01;pitch=Math.max(-1.2,Math.min(1.2,drag[3]+(e.clientY-drag[1])*.01));if(frame)draw(frame)};canvas.onpointerup=canvas.onpointercancel=()=>{drag=null;canvas.classList.remove('dragging')};canvas.onwheel=e=>{e.preventDefault();zoom=Math.max(.55,Math.min(2.4,zoom*Math.exp(-e.deltaY*.001)));if(frame)draw(frame)}}
// WHY: Recording status comes from the Python raw-input writer, not a browser pose buffer.
let replayRequested=false,wasRecording=false;
const recordState=document.getElementById('recordState');
/** Send a control command to the Python runtime and report connection failure. */
function sendControl(payload){if(!poseSocket||poseSocket.readyState!==WebSocket.OPEN){modelStatus.textContent='尚未连接 Python 姿态流';return false}poseSocket.send(JSON.stringify(payload));return true}
/** Refresh the picker from persisted raw IMU files, retaining the current selection. */
async function loadRecordings(){let select=document.getElementById('recordingSelect'),previous=select.value;try{let response=await fetch('/api/recordings',{cache:'no-store'});if(!response.ok)throw Error(response.status);let items=await response.json();select.innerHTML='';if(!items.length){let option=document.createElement('option');option.value='';option.textContent='暂无原始 IMU 录制';select.appendChild(option);return}for(let item of items){let option=document.createElement('option');option.value=item.name;option.textContent=item.name+' · '+new Date(item.modified*1000).toLocaleString();select.appendChild(option)}if(items.some(item=>item.name===previous))select.value=previous}catch(error){select.innerHTML='<option value="">录制列表加载失败</option>';modelStatus.textContent=String(error)}}
/** Stop raw replay before a new live calibration begins. */
function stopInputReplay(){if(replayRequested&&sendControl({command:'stopReplay'}))replayRequested=false}
/** Keep the viewer connected and derive recording state from runtime frames. */
function connect(){let ws=new WebSocket('ws://'+location.hostname+':__WS_PORT__');poseSocket=ws;ws.onopen=()=>{statusEl.textContent='已连接';statusEl.className='ok'};ws.onclose=()=>{if(poseSocket===ws)poseSocket=null;statusEl.textContent='未连接';statusEl.className='bad';recordState.textContent='';document.getElementById('stopRecording').disabled=true;setTimeout(connect,1000)};ws.onerror=()=>ws.close();ws.onmessage=e=>{let m=JSON.parse(e.data);draw(m);let recording=Boolean(m.recordingFile);recordState.textContent=recording?'● 正在录制 '+m.recordingFile:'';recordState.className=recording?'ok':'';document.getElementById('stopRecording').disabled=!recording;if(wasRecording&&!recording)loadRecordings();wasRecording=recording}}
// The dropdown applies to live inference; replay also sends its selected model with the start command.
document.getElementById('front').onclick=()=>setView('front');document.getElementById('side').onclick=()=>setView('side');document.getElementById('threeD').onclick=()=>setView('3d');document.getElementById('surface').onclick=()=>setView('surface').catch(e=>console.error(e));
document.getElementById('stopRecording').onclick=()=>{if(sendControl({command:'stopRecording'})){recordState.textContent='正在保存录制...';setTimeout(loadRecordings,700)}};
document.getElementById('refreshRecordings').onclick=loadRecordings;
document.getElementById('startReplay').onclick=()=>{let path=document.getElementById('recordingSelect').value;if(!path){document.getElementById('replayStatus').textContent='请先选择原始 IMU 录制';return}if(sendControl({command:'startReplay',path})){replayRequested=true;document.getElementById('replayStatus').textContent='正在准备回放 '+path}};
document.getElementById('stopReplay').onclick=()=>{if(sendControl({command:'stopReplay'})){replayRequested=false;document.getElementById('replayStatus').textContent='正在返回实时输入...'}};
bindOrbit(c3);bindOrbit(cm);onresize=()=>frame&&draw(frame);setView('front');loadRecordings();connect();
</script>'''


def _render_html(websocket_port: int, model_options):
    """Render the fixed dual-model viewer while retaining the server call signature."""
    from production.exercise_calibration import EXERCISES
    del model_options
    return (_HTML.replace("__WS_PORT__", str(websocket_port))
            .replace("__EXERCISE_CATALOG__", json.dumps(EXERCISES, ensure_ascii=True))
            .replace("vLight=.35+.65*max(dot(n,normalize(vec3(-.3,.8,.5))),0.0)",
                     "vLight=.55+.45*abs(dot(n,normalize(vec3(-.3,.8,.5))))")
            .replace("vec3(.36,.66,.86)*vLight,1.0", "vec3(.42,.70,.88)*vLight,1.0")
            .replace("gl.enable(gl.DEPTH_TEST);gl.enable(gl.CULL_FACE);",
                     "gl.enable(gl.DEPTH_TEST);gl.disable(gl.CULL_FACE);"))

class _Handler(BaseHTTPRequestHandler):
    def do_GET(self):  # noqa: N802
        if urlparse(self.path).path == "/api/recordings":
            from production.input_recording import RECORDINGS_DIR, list_replayable_recordings

            RECORDINGS_DIR.mkdir(parents=True, exist_ok=True)
            recordings = []
            # WHY: This directory also contains realtime comparison JSONL output, which cannot be
            # consumed by the raw input replay loader even though it has the same file extension.
            for path in list_replayable_recordings(RECORDINGS_DIR):
                try:
                    stat = path.stat()
                    recordings.append({
                        "name": path.name,
                        "modified": int(stat.st_mtime),
                        "size": stat.st_size,
                    })
                except OSError:
                    continue
            body = json.dumps(recordings).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Cache-Control", "no-store")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)
            return
        if urlparse(self.path).path == "/api/smpl-model":
            body = _get_smpl_model_gzip()
            if body is None:
                self.send_error(404, "SMPL model is not installed")
                return
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Encoding", "gzip")
            self.send_header("Cache-Control", "public, max-age=3600")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)
            return
        body = _render_html(self.server.ws_port, self.server.model_options).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):  # noqa: N802
        self.send_error(404)

    def log_message(self, *_args):
        pass

def start_web_visualizer(host: str, port: int, websocket_port: int, model_options=()):
    server = ThreadingHTTPServer((host, port), _Handler)
    server.ws_port = websocket_port
    server.model_options = tuple(model_options)
    threading.Thread(target=server.serve_forever, name="mobilepose-web", daemon=True).start()
    return server
