'use strict';
const $=q=>document.querySelector(q), all=q=>Array.from(document.querySelectorAll(q));
const glyphs={
  grid:'M4 3h5q1 0 1 1v5q0 1-1 1H4q-1 0-1-1V4q0-1 1-1Zm10 0h6q1 0 1 1v5q0 1-1 1h-5q-1 0-1-1Zm0 11h6q1 0 1 1v5q0 1-1 1h-5q-1 0-1-1ZM4 14h5q1 0 1 1v5q0 1-1 1H4q-1 0-1-1v-5q0-1 1-1Z',
  chat:'M4 17a9.5 9.5 0 1 1 4 3L3 21ZM8 10h8m-8 4h5',
  network:'M9 3h6v5H9zM3 16h6v5H3zM15 16h6v5h-6zM6 16v-4h12v4M12 8v4',
  desktop:'M4 4h16q1 0 1 1v11q0 1-1 1H4q-1 0-1-1V5q0-1 1-1ZM12 17v3M8 21h8',
  info:'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0ZM12 16v-5h-1M12 7.4h.01',
  arrow:'M4 12h16m-7-7 7 7-7 7', back:'M20 12H4m7-7-7 7 7 7',
  globe:'M21.5 12a9.5 9.5 0 1 1-19 0 9.5 9.5 0 0 1 19 0ZM2.5 12h19M12 2.5c5.5 5 5.5 14 0 19-5.5-5-5.5-14 0-19Z',
  clock:'M21.5 12a9.5 9.5 0 1 1-19 0 9.5 9.5 0 0 1 19 0ZM12 6.5v6l4 2',
  lock:'M6 10h12q1 0 1 1v9q0 1-1 1H6q-1 0-1-1v-9q0-1 1-1Zm2 0V7a4 4 0 0 1 8 0v3m-4 4v3',
  pin:'M19.5 10c0 5-7.5 11.5-7.5 11.5S4.5 15 4.5 10a7.5 7.5 0 1 1 15 0ZM15 10a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z',
  chevron:'M9 5l7 7-7 7',refresh:'M20 10a8 8 0 1 0-1 7M15 10h5V5',
  eye:'M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12ZM15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z',
  hide:'M3 3l18 18M9 5.5A9 9 0 0 1 12 5c6 0 10 7 10 7s-.7 1.3-2.8 3.5M6 7C3 9 2 12 2 12s4 7 10 7q2 0 4-1M10 10a3 3 0 0 0 4 4',
  home:'M3 11l9-8 9 8m-16-2v11h5v-6h4v6h5V9',
  external:'M14 4h6v6m0-6-10 10m0-9H4v15h15v-6'
};
function icon(el,id){el.innerHTML='<svg aria-hidden="true" fill="none" viewBox="0 0 24 24" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><path d="'+glyphs[id]+'"/></svg>'}
all('[data-icon]').forEach(el=>icon(el,el.dataset.icon));
const bridge=window.chrome.webview,send=(op,fields={})=>bridge.postMessage({op,...fields});
const et=opts=>new Intl.DateTimeFormat('en-US',{timeZone:'America/New_York',...opts});
const calendar=et({dateStyle:'full'}),clock=et({hour:'numeric',minute:'2-digit',hour12:true,timeZoneName:'short'}),zone=et({timeZoneName:'longOffset'});
function eastern(when){
  const d=Object.fromEntries(clock.formatToParts(when).map(p=>[p.type,p.value]));
  return {time:d.hour+':'+d.minute,period:d.dayPeriod,abbreviation:d.timeZoneName,
    date:calendar.format(when),offset:zone.formatToParts(when).find(p=>p.type==='timeZoneName').value.replace('GMT','UTC')};
}
function tick(){
  const d=eastern(new Date());
  $('#time').textContent=d.time;
  $('#date').textContent=d.date;
  $('#period').textContent=d.period;
  $('#offset').textContent=d.offset;
  $('.abbr').textContent='('+d.abbreviation+')';
  $('#smallTime').textContent=d.time+' '+d.period+' '+d.abbreviation;
}
tick();setInterval(tick,1000);
let selected='overview', profile={}, keep=false, busy=false, dirty=false, hasChat=false, broken=false;
let noticeTimer,respond=()=>{};
function toast(text){
  clearTimeout(noticeTimer);$('#toast').textContent=text;$('#toast').hidden=false;
  noticeTimer=setTimeout(()=>$('#toast').hidden=true,4100);
}
function promptUser(title,text,confirm,action){
  const d=$('#modal');
  if(d.open)d.close();
  $('#modalTitle').textContent=title;$('#modalText').textContent=text;
  $('#cancel').hidden=!action;
  $('#confirm').textContent=confirm;
  $('pre').hidden=true;
  respond=action||(()=>{});
  d.showModal();
}
function answer(yes){
  $('#modal').close();respond(yes);
}
$('#cancel').onclick=()=>answer(false);
$('#confirm').onclick=()=>answer(true);
$('#modal').oncancel=e=>{e.preventDefault();answer(false)};
function renderPage(id){
  selected=id;
  $('#workspace').hidden=false;$('#browser').hidden=true;
  all('main section').forEach(el=>el.hidden=el.id!==id);
  all('aside button').forEach(el=>el.classList.toggle('on',el.dataset.page===id));
  if(id==='desktop')send('scan');
  $('main').scrollTop=0;
}
function visit(id){
  if(selected==='proxy' && dirty && id!==selected) {
    return promptUser('Discard unsaved changes?','The saved connection will stay active.','Discard',yes=>{
      if(yes){restore();visit(id)}
    });
  }
  if(id==='chat')startChat(false);else renderPage(id);
}
function fieldState(){
  const enabled=$('#enabled').checked;
  $('#proxy .connectionLabel').textContent=dirty?'Unsaved changes':broken?'Needs review':profile.enabled?'Proxy enabled':'Direct';
  $('#proxy .connectionLabel').classList.toggle('proxy',dirty||profile.enabled);
  $('#fields').disabled=!enabled||busy;
  $('#enabled').disabled=busy;$('#reset').disabled=busy;$('#forget').disabled=busy;
  $('#forget').hidden=!keep;
  $('#password').placeholder=keep?'Saved on this PC':'Password';
  $('#plain').hidden=!enabled || /^https:\/\//i.test($('#server').value.trim()) ||
    (!$('#password').value&&!$('#user').value&&!keep);
}
function restore(){
  $('#enabled').checked=profile.enabled;
  for(const k of ['server','port','user'])$('#'+k).value=profile[k]||'';
  $('#password').value='';keep=profile.saved;
  hidePassword();dirty=false;fieldState();$('#result').hidden=true;
}
function hidePassword(){
  $('#password').type='password';
  $('#reveal').title='Show password';
  $('#reveal').setAttribute('aria-label','Show password');
  icon($('#reveal i'),'eye');
}
function profileChanged(){
  dirty=true;$('#result').hidden=true;fieldState();
}
$('#enabled').onchange=profileChanged;
$('#settings').oninput=profileChanged;
$('#reveal').onclick=()=>{
  if($('#password').type==='text')return hidePassword();
  $('#password').type='text';$('#reveal').title='Hide password';
  $('#reveal').setAttribute('aria-label','Hide password');icon($('#reveal i'),'hide');
};
$('#forget').onclick=()=>{keep=false;$('#password').value='';profileChanged()};
$('#reset').onclick=restore;
function apply(op){
  if(busy)return;
  hidePassword();
  const data={enabled:$('#enabled').checked,keep};
  for(const k of ['server','port','user','password'])data[k]=$('#'+k).value;
  if(!data.enabled){
    Object.assign(data,{server:profile.server,port:profile.port,user:profile.user,password:''});
    if(!keep)Object.assign(data,{server:'',port:'',user:''});
  }
  if(op==='test')result('Testing connection and regional settings...',true);
  else result('Saving connection...',true);
  send(op,data);
}
function result(text,ok){
  const r=$('#result');r.textContent=text;r.classList.toggle('ok',ok);r.hidden=false;
}
$('#test').onclick=()=>apply('test');
$('#settings').onsubmit=e=>{
  e.preventDefault();
  if(hasChat)promptUser('Close the current chat window?','Save any unfinished work before changing your connection. Your sign-in is kept.','Save changes',yes=>{if(yes)apply('save')});
  else apply('save');
};
function setBusy(value){
  busy=value;
  all('[data-wait],[data-open],#retry').forEach(b=>b.disabled=value);
  fieldState();
}
function chatState(open){
  hasChat=open;$('#openDot').hidden=!open;
  $('.verb').textContent=open?'Resume Claude':'Open Claude';
}
function barSize(){
  if(!$('#browser').hidden)send('size',{height:Math.round($('#toolbar').offsetHeight*devicePixelRatio)});
}
window.addEventListener('resize',barSize);
function startChat(retry){
  if(busy)return;
  if(broken){renderPage('proxy');return}
  $('#workspace').hidden=true; $('#browser').hidden=false;
  $('#progress').textContent='Checking your workspace';
  $('#reason').textContent='Verifying the language, time zone and browser location.';
  $('#retryActions').hidden=true;$('.spinner').hidden=false;
  $('#host').textContent='claude.ai';
  $('#navBack').disabled=true;
  $('#home').disabled=true;$('#reload').disabled=true;$('#leave').disabled=true;$('#route').disabled=true;
  barSize();send(retry?'retry':'open');
}
function leave(page){
  send('hide');renderPage(page);
}
$('#leave').onclick=()=>leave('overview');
$('#route').onclick=$('#editRoute').onclick=()=>leave('proxy');
$('#retry').onclick=()=>startChat(true);
$('#reload').onclick=()=>send('reload');
$('#navBack').onclick=()=>send('back');
$('#home').onclick=()=>send('home');
$('#scan').onclick=()=>{send('scan');toast('Checked Windows for Claude Desktop.')};
$('#clear').onclick=()=>promptUser('Clear local browsing data?','This closes Claude chat and removes its local cookies, cache and site data. You will need to sign in again. Your saved proxy and Claude account history are kept.','Clear data',yes=>{if(yes)send('clear')});
$('#checkUpdates').onclick=()=>{
  $('#updateResult').hidden=false;$('#updateResult').textContent='Checking GitHub for updates...';send('update');
};
$('#notices').onclick=async ()=>{
  const docs=await Promise.all(['LICENSE','NOTICE'].map(id=>fetch('WebView2-'+id+'.txt').then(r=>r.text())));
  promptUser('Third-party notices','Microsoft Edge WebView2','Done');
  $('pre').textContent=docs.join('\n\n');$('pre').hidden=false;
};
document.addEventListener('click',e=>{
  const b=e.target.closest('button');
  if(!b||b.disabled)return;
  if(b.dataset.page) visit(b.dataset.page);
  if(b.hasAttribute('data-open'))visit('chat');
  if(b.dataset.launch)send('launch',{action:b.dataset.launch});
});

bridge.addEventListener('message', event=>{
  const m=event.data;
  switch(m.type){
    case 'profile':
      profile=m.profile; broken=m.unreadable;
      $('#blocked').hidden=!broken;
      all('.version').forEach(el=>el.textContent=m.version);
      $('#connectionStatus').textContent=broken?'Needs review':profile.enabled?profile.server.replace(/^https?:\/\//,'')+':'+profile.port:'Direct connection';
      all('.connectionLabel').forEach(el=>{
        el.textContent=broken?'Needs review':profile.enabled?'Proxy enabled':'Direct';
        el.classList.toggle('proxy',broken||profile.enabled);
      });
      restore();break;
    case 'desktop':
      $('#desktopStatus').textContent=m.version?'Installed · '+m.version:'Get the Windows app';
      $('#desktopInfo').textContent=m.version?'Installed version '+m.version:'No matching Anthropic package detected.';
      $('#launchDesktop').hidden=!m.version;
      $('#store').hidden=!!m.version;
      break;
    case 'update':
      $('#updateResult').hidden=false;
      $('#updateResult').textContent=!m.ok?'Could not check GitHub. Check your connection or view releases.':m.tag?
        'Version '+m.tag+' is available. Open releases to download it.':'You are running the latest release.';
      break;
    case 'busy':setBusy(m.value);break;
    case 'saved':result(profile.enabled?'Proxy settings saved. Open Claude to connect.':'Saved. Claude will connect directly.',true);break;
    case 'connection':result(m.text,m.ok);break;
    case 'notice':toast(m.text);break;
    case 'chat':
      chatState(true);
      $('#host').textContent=m.host;
      $('#navBack').disabled=!m.back;
      for(const id of ['home','reload','leave','route'])$('#'+id).disabled=false;
      break;
    case 'history':$('#navBack').disabled=!m.back;break;
    case 'loading':$('#host').textContent=m.host;break;
    case 'loaded':$('#host').textContent=m.host;$('#navBack').disabled=!m.back;break;
    case 'failure':
      $('#progress').textContent=m.regional?'Claude is unavailable in this region':'Workspace unavailable';$('#reason').textContent=m.text;
      $('#regions').hidden=!m.regional;$('#editRoute').hidden=!!m.regional;
      $('.spinner').hidden=true;$('#retryActions').hidden=false;
      $('#leave').disabled=false;$('#route').disabled=false;
      $('#home').disabled=true;$('#reload').disabled=true;$('#navBack').disabled=true;
      chatState(false);break;
    case 'closed':chatState(false);break;
    case 'external':
      promptUser('Open an external link?',m.host+' will open in your default browser, outside this profile and its proxy settings.','Open in browser',yes=>send('external',{action:yes?'open':'cancel'}));
      break;
  }
});
send('ready');
