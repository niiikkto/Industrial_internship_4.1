'use strict';
const $=s=>document.querySelector(s), section=$('section'), tools=$('#tools'), dialog=$('dialog');
const states=['Backlog','В работе','На проверке','Готово'], priorities=['Низкий','Средний','Высокий','Критический'];
const pages={board:'Доска',moves:'Перемещения',access:'Доступ',imports:'Импорт Excel',audit:'Аудит'};
const esc=x=>String(x??'').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;');
const time=x=>x?new Date(x).toLocaleString('ru-RU'):'—';
const options=(items,v)=>items.map(([id,text])=>`<option value="${esc(id)}" ${id===v?'selected':''}>${esc(text)}</option>`).join('');
const table=(cols,rows)=>`<div class="panel"><table><thead><tr>${cols.map(x=>'<th>'+x+'</th>').join('')}</tr></thead><tbody>${rows.map(r=>'<tr>'+r.map(x=>'<td>'+x+'</td>').join('')+'</tr>').join('')}</tbody></table>${rows.length?'':'Нет записей'}</div>`;
let data,page,opened,drag,timer,request=0;
function notify(msg){
 const el=$('#toast'); (dialog.open?dialog:document.body).append(el);
 el.textContent=msg;el.hidden=false;clearTimeout(timer);timer=setTimeout(()=>el.hidden=true,4500);
}
async function api(url,body,method=body?'POST':'GET'){
 const headers={'X-Board':'1'};
 if(body && !(body instanceof FormData)){headers['Content-Type']='application/json';body=JSON.stringify(body)}
 const r=await fetch('/api/'+url,{method,headers,body});
 const text=await r.text();
 if(r.status===403){dialog.close();document.body.textContent=text;throw Error(text)}
 if(!r.ok)throw Error(text.slice(0,250)||'Ошибка '+r.status);
 return text?JSON.parse(text):null;
}
window.addEventListener('unhandledrejection',e=>notify(e.reason.message));
async function refresh(){
 const ticket=++request, result=await api('board');
 if(ticket!==request)return;
 data=result;
 if(!page){
  $('#user').textContent=(data.admin?'Администратор':'Клиент')+'  ·  '+data.ip;
  $('nav').innerHTML=Object.entries(pages).filter(([id])=>data.admin||id==='board').map(([id,name])=>`<button data-id="${id}">${name}</button>`).join('');
  $('nav').onclick=e=>{if(e.target.dataset.id)show(e.target.dataset.id)};
  show(data.admin&&Object.hasOwn(pages,location.hash.slice(1))?location.hash.slice(1):'board');
 }else if(page==='board')draw();
 else if(page==='moves')report();
 if(dialog.open && opened)messages();
}
function show(id){
 page=id; location.hash=id;
 document.querySelectorAll('nav button').forEach(b=>b.classList.toggle('active',b.dataset.id===page));
 $('h1').textContent=id==='board'?'Доска команды':pages[id];
 section.innerHTML='';
 if(id==='board'){
  tools.innerHTML='<input type="search" placeholder="Поиск задач" aria-label="Поиск"><select aria-label="Исполнитель"><option value="">Все исполнители</option>'+options(data.members.map(m=>[m.id,m.name]))+'</select>'+(data.admin?'<button class="primary">＋ Новая задача</button>':'');
  if(data.admin)$('#tools button').onclick=()=>edit();
  tools.oninput=draw;draw();return;
 }
 tools.oninput=null;
 const forms={
  access:'<input name="ip" placeholder="IPv4 телефона" required><input name="label" placeholder="Имя устройства" required maxlength="60"><label>Срок, ч<input type="number" min="1" max="720" name="hours" value="24" required></label><button class="primary">Добавить / продлить</button>',
  imports:'<input type="file" name="file" accept=".xlsx" required><button class="primary">Загрузить</button>',
  moves:'<input name="q" placeholder="ID задачи, напр. T-107"><button>Найти</button>',
  audit:'<input name="q" placeholder="IP или действие"><input type="number" name="result" placeholder="Код ответа"><button>Найти</button>'
 };
 tools.innerHTML='<form>'+forms[id]+'</form>';
 $('#tools form').onsubmit=async e=>{
  e.preventDefault();const f=new FormData(e.target);
  if(id==='access'){await api(id,{ip:f.get('ip'),label:f.get('label'),hours:+f.get('hours')});e.target.reset()}
  if(id==='imports'){await api(id,f);e.target.reset()}
  report();
 };
 report();
}
async function report(){
 const id=page, params=new URLSearchParams(new FormData($('#tools form')));
 if(!params.get('result'))params.delete('result');
 const rows=await api(id+(['moves','audit'].includes(id)?'?'+params:''));
 if(page!==id)return;
 if(id==='moves')section.innerHTML=table(['Когда','Задача','Откуда','Куда','Автор','IP'],rows.map(r=>[time(r.at),esc(r.card),esc(r.previous||'Создание'),esc(r.current||'Удалено'),esc(r.author),esc(r.ip)]));
 if(id==='audit')section.innerHTML=table(['Время','IP','Роль','Действие','Ответ'],rows.map(r=>[time(r.at),esc(r.ip),esc(r.role),esc(r.action),r.result]));
 if(id==='access'){
  section.innerHTML=table(['Устройство','IP','Статус','Последний запрос','Действует до',''],rows.map(r=>[esc(r.label),esc(r.ip),r.active?'Разрешён':'Истёк',time(r.seen),time(r.expires),`<button class="danger" data-ip="${esc(r.ip)}">Отозвать</button>`]));
  section.querySelectorAll('button').forEach(b=>b.onclick=async()=>{await api('access/'+b.dataset.ip,null,'DELETE');report()});
 }
 if(id==='imports')section.innerHTML=rows.map(r=>`<div class="panel"><h2>Импорт №${r.seq} · ${time(r.at)}</h2>Добавлено задач — ${r.cards} · Участников — ${r.members} · Телефонов — ${r.phones} · Дубликатов — ${r.duplicates}<h3>Строк с ошибками — ${r.errors.length}</h3>${r.errors.map(x=>'<p class="danger">'+esc(x)+'</p>').join('')}</div>`).join('');
}
function draw(){
 const q=$('#tools input').value.toLowerCase(),owner=$('#tools select').value;
 const cards=data.cards.filter(c=>(!owner||c.owner==owner)&&[c.id,c.title,c.module].join(' ').toLowerCase().includes(q));
 const scroll=$('.grid')?.scrollLeft||0;
 section.innerHTML='<div class="grid">'+states.map((s,i)=>{
  const list=cards.filter(c=>c.status===s);
  return `<div class="column"><h2><b class="dot s${i}"></b>${s}<span>${list.length}</span></h2>${list.map(c=>{
   const name=data.members.find(m=>m.id===c.owner).name,n=data.comments.filter(x=>x.card===c.id).length;
   return `<button class="card" data-id="${esc(c.id)}" draggable="${data.admin}">
    <div class="meta"><span class="tag">${esc(c.module)}</span>${esc(c.id)}</div><b>${esc(c.title)}</b>
    <div class="meta"><span class="p${priorities.indexOf(c.priority)}">⚑ ${esc(c.priority)}</span>${n?'✎ '+n:''} <span>${c.spent} / ${c.estimate} ч</span></div>
    <div class="foot"><span><span class="avatar a${c.owner}">${esc(name[0])}</span> ${esc(name)}</span>${new Date(c.deadline+'T12:00').toLocaleDateString('ru',{day:'numeric',month:'short'})}</div></button>`;
  }).join('')}</div>`;
 }).join('')+'</div>';
 $('.grid').scrollLeft=scroll;
 document.querySelectorAll('.card').forEach(b=>{
  const c=cards.find(x=>x.id===b.dataset.id); b.onclick=()=>edit(c);
  b.ondragstart=e=>{drag=c;e.dataTransfer.setData('text/plain',c.id)};
  b.ondragend=()=>{drag=null;document.querySelectorAll('.over').forEach(x=>x.classList.remove('over'))};
 });
 if(data.admin)document.querySelectorAll('.column').forEach((col,i)=>{
  col.ondragover=e=>{if(drag){e.preventDefault();col.classList.add('over')}};
  col.ondragleave=e=>{if(!col.contains(e.relatedTarget))col.classList.remove('over')};
  col.ondrop=async e=>{e.preventDefault();col.classList.remove('over');if(drag&&drag.status!==states[i]){await api('cards',{...drag,status:states[i]});await refresh()}};
 });
}
$('#close').onclick=()=>dialog.close();
function messages(){
 $('#messages').innerHTML=data.comments.filter(x=>x.card===opened).map(x=>`<div class="message"><small>${esc(x.author)} · ${time(x.at)}</small><br>${esc(x.body)}</div>`).join('')||'<small>Пока нет комментариев</small>';
}
function edit(c={}){
 opened=c.id;
 const input=(key,title,attrs='')=>`<label>${title}<input required name="${key}" value="${esc(c[key])}" ${attrs}></label>`;
 const select=(key,title,items)=>`<label>${title}<select name="${key}">${options(items,c[key])}</select></label>`;
 $('article').innerHTML='<h2>'+esc(c.id||'Новая задача')+'</h2>'+(data.admin?`
 <form id="edit">${input('id','ID',opened?'readonly':'placeholder="T-131"')}${input('module','Модуль')}
 <label class="wide">Название<input name="title" value="${esc(c.title)}" maxlength="200" required></label>
 ${select('owner','Исполнитель',data.members.map(m=>[m.id,m.name]))}${select('status','Статус',states.map(x=>[x,x]))}
 ${select('priority','Приоритет',priorities.map(x=>[x,x]))}${input('deadline','Дедлайн','type="date"')}
 ${input('estimate','Оценка, ч','type="number" min="1"')}${input('spent','Затрачено, ч','type="number" min="0" step="any"')}
 <button class="primary">Сохранить</button>${opened?'<button type="button" class="danger">Удалить</button>':''}</form>`:
 `<h3>${esc(c.title)}</h3>${esc(c.status)} · ${esc(c.priority)} · до ${esc(c.deadline)}<p>${esc(data.members.find(m=>m.id===c.owner).name)} · ${c.spent} / ${c.estimate} ч</p>`)+
 (opened?'<h3>Комментарии</h3><div id="messages"></div><form id="comment"><textarea maxlength="1500" placeholder="Написать комментарий" required></textarea><button>Отправить</button></form>':'');
 dialog.showModal();
 if(data.admin){
  $('#edit').onsubmit=async e=>{
   e.preventDefault();const obj=Object.fromEntries(new FormData(e.target));
   for(const k of ['spent','owner','estimate'])obj[k]=+obj[k];
   await api('cards',{...obj,version:c.version||0});dialog.close();refresh();
  };
  if(opened)$('#edit .danger').onclick=async()=>{if(confirm('Удалить '+opened+'?')){await api('cards/'+opened+'/'+c.version,null,'DELETE');dialog.close();refresh()}};
 }
 if(opened){
  messages();$('#comment').onsubmit=async e=>{e.preventDefault();await api('comments',{card:opened,body:$('textarea').value});e.target.reset();refresh()};
 }
}
// SignalR JSON protocol over WebSocket with direct connection (skipNegotiation).
function connect(){
 const ws=new WebSocket((location.protocol==='https:'?'wss://':'ws://')+location.host+'/live');
 const send=obj=>ws.send(JSON.stringify(obj)+'\x1e');
 let ping;
 ws.onopen=()=>send({protocol:'json',version:1});
 ws.onmessage=e=>{
  for(const frame of e.data.split('\x1e').filter(Boolean)){
   const msg=JSON.parse(frame);
   if(!msg.type&&!msg.error){
    $('#live').textContent='●  В сети';$('#live').className='on';
    ping=setInterval(()=>send({type:6}),12000);refresh();
   }
   if(msg.target==='Reload')refresh();
   if(msg.type===7)ws.close();
  }
 };
 ws.onclose=()=>{clearInterval(ping);if(!$('#live'))return;$('#live').textContent='Переподключение…';$('#live').className='';setTimeout(connect,3000)};
}
refresh();connect();
setInterval(()=>{if(data&&!data.admin&&$('#live'))refresh()},30000);
