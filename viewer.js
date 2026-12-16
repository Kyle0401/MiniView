'use strict';
const $=s=>document.querySelector(s);
const picker=$('#picker'),confirmStop=$('#confirm'),stage=$('#stage'),strip=$('#strip'),notice=$('#notice');
const token=location.hash.slice(1)||sessionStorage.getItem('mini-key')||'';
if(location.hash){sessionStorage.setItem('mini-key',token);history.replaceState(null,'','/')}
let catalog=[],tabs=[],active='',grid=false,paused=false,done=false,connected=false,scanning=false;
let scanTimer,toastTimer,previous='',revision=0,misses=0,loading=true;
const panels=new Map();
const byId=id=>catalog.find(item=>item.id===id);
const label=item=>String(item.number).padStart(2,'0')+' · '+item.title;
const isOpen=item=>tabs.some(t=>t.id===item.id);
function el(tag,cls,text){
  const n=document.createElement(tag);if(cls)n.className=cls;if(text!=null)n.textContent=text;return n;
}
function icon(id){
  const ns='http://www.w3.org/2000/svg',s=document.createElementNS(ns,'svg'),u=document.createElementNS(ns,'use');
  u.setAttribute('href','#'+id);s.append(u);s.setAttribute('aria-hidden','true');return s;
}
function button(title,fn,cls=''){
  const b=el('button',cls);b.title=title;b.setAttribute('aria-label',title);b.onclick=fn;return b;
}
function tool(sel,symbol,desc,text) {
  const b=$(sel);b.title=desc;b.setAttribute('aria-label',desc);
  b.querySelector('use').setAttribute('href','#'+symbol);b.querySelector('span').textContent=text;
}
function tip(text){
  notice.textContent=text;notice.hidden=false;clearTimeout(toastTimer);
  toastTimer=setTimeout(()=>notice.hidden=true,3000);
}
async function post(path,id='',point=''){
  const headers={'X-Session':token};
  if(path==='windows'){
    const visible=[...panels.values()].filter(p=>p.ready&&p.canvas.clientWidth&&p.canvas.clientHeight&&performance.now()-p.stamp<2000);
    headers['X-Displayed']=String(document.hidden||picker.open||confirmStop.open?0:visible.length);
  }
  if(id)headers['X-Window']=id;
  if(point)headers['X-Point']=point;
  const r=await fetch('/'+path,{method:'POST',headers,cache:'no-store',signal:AbortSignal.timeout(5000)});
  if(!r.ok){const ex=new Error(await r.text());ex.status=r.status;throw ex}
  return r;
}
function clearViews(){
  revision++;
  for(const p of panels.values()){clearTimeout(p.timer);p.observer.disconnect();p.abort.abort();p.down=null}
  panels.clear();stage.replaceChildren();
}
function intro(head,hint,action){
  $('#empty').hidden=false;
  $('#headline').textContent=head;$('#hint').textContent=hint;
  const b=$('#begin');b.hidden=!action;if(action){b.textContent=action[0];b.onclick=action[1]}
}
function finish(text){
  done=true;clearTimeout(scanTimer);clearViews();stage.hidden=true;strip.hidden=true;
  sessionStorage.removeItem('mini-key');sessionStorage.removeItem('mini-tabs');
  document.querySelectorAll('dialog[open]').forEach(d=>d.close());
  $('#state').textContent='已停止';$('#state').dataset.tone='';$('nav').hidden=true;
  intro('投屏已停止',text);
}
function updateState(){
  if(done)return;
  const s=$('#state'),count=[...panels.values()].filter(p=>p.ready).length;
  s.dataset.tone=connected&&(!tabs.length||count)&&!paused?'good':'wait';
  s.textContent=loading?'正在连接':!connected?'连接中断':paused?'已暂停':!tabs.length?'本机连接':
    count?count+' 路投屏':'等待画面';
}
function renderList(){
  $('#count').textContent=!connected?'正在连接本机服务…':catalog.length?
    '发现 '+catalog.length+' 个微信窗口，可逐个选择或全部添加。':'在电脑微信中打开小程序，窗口会自动出现在这里。';
  const list=$('#options');list.replaceChildren();
  for(const row of catalog){
    const open=isOpen(row);
    const b=button((open?'查看 ':'添加 ')+label(row),()=>choose([row]),'option');
    const detail=el('span','detail',row.title);
    detail.append(el('small','', '窗口 '+String(row.number).padStart(2,'0')+'  ·  '+(row.minimized?'已最小化':open?'已添加':'可投屏')));
    b.append(el('span','avatar',Array.from(row.title)[0]),detail,icon(open?'check':'plus'));list.append(b);
  }
  $('#all').disabled=!catalog.some(r=>!isOpen(r))||!connected;
}
function showList(){
  if(done)return;
  renderList();if(!picker.open)picker.showModal();scan();
}
function choose(rows){
  if(!rows.length)return;
  for(const item of rows)if(!isOpen(item))tabs.push(item);
  active=rows[0].id;grid=rows.length>1;paused=false;
  picker.close();render();
}
function focusTab(id){
  if(!tabs.some(t=>t.id===id))return;
  active=id;grid=false;paused=false;render();
}
function removeTab(id){
  tabs=tabs.filter(t=>t.id!==id);
  if(active===id)active=tabs[0]?.id||'';
  grid=grid&&tabs.length>1;
  if(!tabs.length)paused=false;
  render();
}
function render(){
  if(done)return;
  clearViews();
  if(!loading)sessionStorage.setItem('mini-tabs',JSON.stringify({ids:tabs.map(t=>t.id),active,grid,paused}));
  strip.replaceChildren();strip.hidden=!tabs.length;
  for(const t of tabs) {
    const selected=grid||active===t.id;
    const wrap=el('div','tab'+(selected?' selected':''));
    const b=button('查看 '+label(t),()=>focusTab(t.id));
    b.setAttribute('aria-pressed',String(selected));
    b.append(el('span','idx',String(t.number).padStart(2,'0')),el('span','name',t.title));
    const close=button('移除投屏 '+label(t),()=>removeTab(t.id),'remove');close.append(icon('x'));
    wrap.append(b,close);strip.append(wrap);
    if(!grid&&t.id===active)requestAnimationFrame(()=>wrap.scrollIntoView({block:'nearest',inline:'nearest'}));
  }
  updateState();
  $('#mode').disabled=tabs.length<2||paused;
  $('#pause').disabled=!tabs.length;
  tool('#mode',grid?'one':'grid',grid?'单窗口显示':'并排显示',grid?'单窗':'并排');
  tool('#pause',paused?'play':'pauseIcon',paused?'继续投屏':'暂停全部',paused?'继续':'暂停');
  stage.hidden=true;
  if(!connected){
    intro('本机服务连接中断','请确认启动器仍在运行。重新启动后，请使用新链接。',['重试',scan]);
  }else if(!tabs.length){
    intro('选择微信小程序',catalog.length?'已发现 '+catalog.length+' 个微信窗口。选择想在侧边栏操作的小程序。':'在电脑微信打开小程序后，即可在这里选择。',['选择窗口',showList]);
  }else if(paused){
    intro('画面和操作已暂停','微信中的小程序仍在运行，计时不会暂停。',['继续投屏',()=>{paused=false;render()}]);
  }else{
    $('#empty').hidden=true;stage.hidden=false;
    const shown=grid?tabs:tabs.filter(t=>t.id===active);
    for(const item of shown)makePanel(item);
    layout();
  }
  if(picker.open)renderList();
}
function layout(){
  if(stage.hidden||!panels.size)return;
  const count=panels.size,w=stage.clientWidth,h=stage.clientHeight;
  let best=0,cols=1;
  for(let c=1;c<=count;c++){
    const rows=Math.ceil(count/c),pw=w/c-8,ph=h/rows-(grid?38:0);
    let area=0;
    for(const p of panels.values()){
      const ratio=p.canvas.width/p.canvas.height;
      area+=Math.max(0,Math.min(pw,ph*ratio))**2/ratio;
    }
    if(area>best){cols=c;best=area}
  }
  stage.style.gridTemplateColumns='repeat('+cols+', minmax(0,1fr))';
  stage.style.gridTemplateRows='repeat('+Math.ceil(count/cols)+', minmax(0,1fr))';
}
new ResizeObserver(layout).observe(stage);
function unavailable(p,message,select=false) {
  p.ready=false;p.down=null;p.canvas.hidden=true;p.msg.hidden=false;
  if(p.msg.dataset.reason!==message){
    p.msg.dataset.reason=message;p.msg.textContent=message;
    if(select){const b=button('选择窗口',showList,'filled');b.textContent='选择窗口';p.msg.append(b)}
  }
  p.name?.classList.remove('live');updateState();
}
function makePanel(item){
  const panel=el('article','panel'),box=el('div','display'),canvas=el('canvas'),msg=el('div','msg','正在获取画面…');
  canvas.setAttribute('aria-label',label(item)+'，单击操作，滚轮或上下拖动翻页');
  canvas.width=414;canvas.height=780;canvas.hidden=true;
  const p={id:item.id,item,canvas,box,msg,rev:revision,abort:new AbortController(),ready:false,loading:false,busy:false,timer:null,down:null,stamp:0,frame:'',wheel:0};
  if(grid){
    const cap=el('div','cap'),expand=button('单独显示 '+label(item),()=>focusTab(item.id));
    expand.append(icon('expand'));p.name=el('span','idx',String(item.number).padStart(2,'0'));
    const title=el('span','name',item.title);title.title=item.title;
    cap.append(p.name,title,expand);panel.append(cap);
  }
  box.append(canvas,msg);panel.append(box);stage.append(panel);panels.set(p.id,p);
  p.fit=()=>{
    const scale=Math.min(box.clientWidth/canvas.width,box.clientHeight/canvas.height,1.5);
    canvas.style.width=Math.floor(scale*canvas.width)+'px';canvas.style.height=Math.floor(scale*canvas.height)+'px';
  };
  p.observer=new ResizeObserver(p.fit);p.observer.observe(box);
  p.ctx=canvas.getContext('2d',{alpha:false});controls(p);tick(p);
}
function current(p){return !done&&p.rev===revision&&panels.get(p.id)===p}
function later(p,delay){
  if(!current(p))return;
  clearTimeout(p.timer);p.timer=setTimeout(()=>tick(p),delay);
}
async function tick(p){
  if(!current(p)||p.loading)return;
  const row=byId(p.id);
  if(!row){unavailable(p,'原窗口已关闭。请重新选择要投屏的窗口。',true);return}
  if(row.minimized){unavailable(p,'窗口已最小化。请从任务栏还原，投屏将自动恢复。');return}
  if(document.hidden){later(p,1600);return}
  p.loading=true;
  let delay=grid?Math.min(900,210+panels.size*38):180;
  try{
    const r=await fetch('/view',{method:'POST',headers:{'X-Session':token,'X-Window':p.id},cache:'no-store',
      signal:AbortSignal.any([p.abort.signal,AbortSignal.timeout(4500)])});
    if(!r.ok){let e=new Error(await r.text());e.status=r.status;throw e}
    if(r.headers.get('X-Window')!==p.id||!r.headers.get('X-Frame'))throw Error('画面来源异常');
    const pic=await createImageBitmap(await r.blob());
    try {
      if(!current(p)||document.hidden||!byId(p.id)||byId(p.id).minimized)return;
      const c=p.canvas;
      if(c.width!==pic.width||c.height!==pic.height){
        c.width=pic.width;c.height=pic.height;p.down=null;layout();
      }
      p.ctx.drawImage(pic,0,0);p.frame=r.headers.get('X-Frame');p.stamp=performance.now();p.fit();
      if(!p.ready){p.ready=true;p.canvas.hidden=false;p.msg.hidden=true;p.name?.classList.add('live');updateState()}
    }finally{pic.close()}
  }catch(e){
    if(!current(p))return;
    if(e.status===403){finish(e.message);return}
    unavailable(p,e.status===409?e.message:'正在重新连接此窗口…');delay=1100;
  }finally{p.loading=false;later(p,delay)}
}
async function send(p,x,y,w=0){
  if(!current(p)||!p.ready||p.busy||document.hidden||picker.open||confirmStop.open||!byId(p.id)||byId(p.id).minimized)return;
  if(performance.now()-p.stamp>1400||!p.frame){later(p,0);tip('请等画面更新后再操作。');return}
  p.busy=true;
  const ticket=p.frame;
  if(!w)p.frame='';
  try {await post('input',p.id,[ticket,x,y,w].join(','))}
  catch(e){if(current(p))tip(e.status===409?e.message:'未收到操作确认，请先查看画面。')}
  finally{p.busy=false;later(p,65)}
}
function controls(p){
  const c=p.canvas;
  function point(e){const r=c.getBoundingClientRect();return [Math.floor((e.clientX-r.left)*c.width/r.width),Math.floor((e.clientY-r.top)*c.height/r.height)]}
  c.onpointerdown=e=>{
    if(!p.ready||!e.isPrimary||e.button!==0||!e.isTrusted)return;
    c.setPointerCapture(e.pointerId);p.down={id:e.pointerId,xy:point(e),time:performance.now()};
  };
  c.onpointercancel=()=>p.down=null;
  c.onpointerup=e=>{
    if(!p.down||!e.isTrusted||p.down.id!==e.pointerId)return;
    const [a,b]=p.down.xy,[x,y]=point(e),duration=performance.now()-p.down.time;p.down=null;
    if(Math.abs(b-y)>15&&Math.abs(b-y)>Math.abs(x-a))send(p,a,b,Math.sign(b-y)*Math.min(3,Math.ceil(Math.abs(b-y)/120)));
    else if(Math.hypot(x-a,y-b)<9&&duration<850)send(p,x,y);
  };
  c.addEventListener('wheel',e=>{
    if(e.ctrlKey||!e.isTrusted||!e.deltaY)return;
    e.preventDefault();if(performance.now()-p.wheel<60)return;p.wheel=performance.now();
    send(p,...point(e),Math.sign(e.deltaY)*Math.min(3,Math.ceil(Math.abs(e.deltaY)/130)));
  },{passive:false});
}
async function scan(){
  if(scanning||done)return;
  scanning=true;clearTimeout(scanTimer);
  try{
    const result=await (await post('windows')).json();if(done)return;
    const raw=JSON.stringify(result),changed=previous!==raw||!connected;
    previous=raw;catalog=result;connected=true;misses=0;
    if(loading){
      let saved;try{saved=JSON.parse(sessionStorage.getItem('mini-tabs'))}catch{}
      if(saved?.ids){
        tabs=saved.ids.map(byId).filter(Boolean);active=tabs.some(t=>t.id===saved.active)?saved.active:tabs[0]?.id||'';
        grid=!!saved.grid&&tabs.length>1;paused=!!saved.paused&&tabs.length>0;
      }else{
        tabs=catalog.filter(t=>t.preferred);
        active=tabs[0]?.id||'';grid=tabs.length>1;
      }
      loading=false;render();if(!tabs.length&&!picker.open){renderList();picker.showModal()}
    }else if(changed){
      render();
    }
  }catch(e){
    if(done)return;
    if(e.status===403){finish(e.message);return}
    if(++misses>=2){connected=false;loading=false;render()}
  }finally{
    scanning=false;
    if(!done)scanTimer=setTimeout(scan,document.hidden?12000:picker.open?1600:3500);
  }
}
$('#refresh').onclick=()=>{scan();$('#refresh svg').animate([{transform:'rotate(0)'},{transform:'rotate(360deg)'}],{duration:430})};
$('#add').onclick=showList;
$('#all').onclick=()=>choose([...catalog]);
$('#mode').onclick=()=>{grid=!grid;render()};
$('#pause').onclick=()=>{paused=!paused;render()};
$('#stop').onclick=()=>confirmStop.showModal();
document.querySelectorAll('.dismiss').forEach(b=>b.onclick=()=>b.closest('dialog').close());
$('#end').onclick=async()=>{
  $('#end').disabled=true;
  try{await post('stop');finish('本机服务已退出，微信中的小程序仍可使用。')}
  catch{confirmStop.close();$('#end').disabled=false;tip('未收到停止确认，请检查本机服务。')}
};
document.addEventListener('visibilitychange',()=>{
  if(done)return;
  for(const p of panels.values()){p.down=null;p.stamp=-5000;if(!document.hidden)later(p,0)}
  if(!document.hidden)scan();
});
if(/^[a-f0-9]{48}$/.test(token))scan();else finish('请打开启动器生成的完整投屏链接。');
