import test from 'node:test';
import assert from 'node:assert/strict';
import vm from 'node:vm';
import { pathToFileURL } from 'node:url';
import { join } from 'node:path';

const url = process.env.TRAY_TEST_ROOT
  ? pathToFileURL(join(process.env.TRAY_TEST_ROOT, 'sidecars/tray/main.mjs'))
  : new URL('../sidecars/tray/main.mjs', import.meta.url);
const { buildHelperEnv, isHubPage, observePage, attach } = await import(url);
const page = { type:'page', title:'Antigravity', url:'https://localhost:4000/c/abc',
  webSocketDebuggerUrl:'ws://127.0.0.1:9222/devtools/page/AAA', id:'AAA' };

test('limits discovery to local app pages on the active CDP port', () => {
  assert.ok(isHubPage(page,9222));
  assert.equal(isHubPage(page,9221),false);
  for (const change of [{type:'iframe'}, {url:'https://example.org/c/abc'}, {id:'BBB'},
    {url:'https://localhost/other',title:'other'}, {webSocketDebuggerUrl:'ws://example.org:9222/devtools/page/AAA'}])
    assert.equal(isHubPage({...page,...change},9222), false);
});

test('removes host-specific environment before starting the helper', () => {
  assert.deepEqual(buildHelperEnv({Path:'ok',AgY_TEST:'x',ANTIGRAVITY_EXAMPLE:'x',
    ELECTRON_RUN_AS_NODE:'1',NODE_OPTIONS:'x',NODE_USE_ENV_PROXY:'0'}), {Path:'ok'});
});

function renderer() {
  const calls = [];
  let now = 1, listener;
  const ctx = vm.createContext({
    location:new URL(page.url), Date:{now:()=>now},setTimeout:()=>1,clearTimeout:()=>{},
    document:{title:'Antigravity',hasFocus:()=>true,addEventListener:(name,fn)=>listener=fn,removeEventListener:()=>listener=null},
    electronNative:{customWindowControls:true}, __agyTrayHideV2:seq=>calls.push(seq)
  });
  ctx.top=ctx;
  const read=()=>vm.runInContext('('+observePage.toString()+')()',ctx);
  function click(isTrusted=true) {
    let blocked=false;
    listener({isTrusted,target:{closest:()=>true}, preventDefault(){blocked=true;},stopImmediatePropagation(){}});
    return blocked;
  }
  read();
  return {ctx,read,click,calls,advance:()=>{now+=6000;}};
}

test('two independent closes, per-page coalescing and stale/disconnected guards', () => {
  const a=renderer(), b=renderer();
  assert.equal(a.click(),false);
  for (const p of [a,b]) {
    p.ctx.__agyWindowsTrayV2.arm(true);
    assert.equal(p.click(false),false);
    assert.equal(p.click(),true);
    assert.equal(p.click(),true);
    assert.deepEqual(p.calls,['1']);
  }
  a.ctx.__agyWindowsTrayV2.ack(1,true);
  assert.equal(a.click(),true);
  assert.deepEqual(a.calls,['1','2']);
  a.advance();
  assert.equal(a.click(),false);
  delete b.ctx.__agyTrayHideV2;
  assert.equal(b.click(),false);
});

test('without a directory reports only aggregate flags, respects waiting/error, degrades to title counts', () => {
  const {ctx,read}=renderer();
  assert.equal(read().state,'unknown');
  ctx.document.title='(2) Antigravity';
  assert.equal(read().unread,2);
  ctx.document.title='Antigravity';
  const ad=ctx.__agyNativeAdapter = {active:true, unreadCount:()=>0,
    runningConversations:()=>[{id:'abc',title:'private content',status:'waiting'}]};
  const value = read();
  assert.equal(value.state,'waiting');
  assert.equal(value.busy,true);
  assert.equal(JSON.stringify(value).includes('private content'),false);
  ad.runningConversations=()=>[{id:'abc',status:'running'}];
  assert.equal(read().state,'running');
  ad.runningConversations=()=>[];
  assert.equal(read().state,'idle');
  ad.executionState=()=>({live:{lastCase:'errorMessage'}});
  assert.equal(read().state,'error');
  ctx.location = new URL('https://example.org');
  assert.equal(read(),null);
});

test('directory sessions are bounded, ranked, locally routed and never include raw metadata', () => {
  const {ctx,read,advance} = renderer();
  const byId = {}, calls = [];
  for (let i=0;i<20;i++) {
    const id = 'privateId' + i;
    byId[id] = {id,title:'Session ' + i,projectId:'privateProject',updatedAtMs:i,accountId:'privateAccount'};
  }
  byId.abc = {id:'abc', title:'\tCurrent\n' + 'x'.repeat(90),updatedAtMs:900};
  byId.privateId19.archived = true;
  byId.privateId18.title = 'privateId18';
  const adapter = ctx.__agyNativeAdapter = {
    active:true, conversationDirectory:()=>({byId}),
    runningConversations:()=>[{id:'privateId1',status:'waiting',sideQuestions:['privateBody']},
      {id:'abc',status:'running'}],
    unreadConversations:()=>[{id:'privateId2',status:'unread'}],
    executionState:id=>id==='privateId17'?{live:{genError:'privateError'}}:null,
    router:()=>({navigate:route=>calls.push(route)})
  };
  const snapshot=read();
  assert.equal(snapshot.sessions.length,12);
  assert.equal(snapshot.canNavigate,true);
  assert.equal(snapshot.unread,1);
  assert.equal(snapshot.sessions[0].current,true);
  assert.equal(snapshot.sessions[0].title.length,72);
  assert.equal(snapshot.sessions[1].title,'');
  assert.equal(snapshot.sessions[2].state,'error');
  assert.equal(snapshot.sessions.at(-1).state,'waiting');
  assert.equal(snapshot.sessions.at(-2).state,'unread');
  assert.doesNotMatch(JSON.stringify(snapshot),/private|Session 19/);
  const op=snapshot.sessions.at(-1).op;
  const open=op=>ctx.__agyWindowsTrayV2.openSession(op);
  advance();
  byId.privateId1.updatedAtMs=999;
  const next=read();
  assert.equal(next.sessions[0].op,op);
  assert.equal(next.sessions[0].seconds,6);
  open(op);
  assert.deepEqual(JSON.parse(JSON.stringify(calls)),[{to:'/c/$cascadeId',params:{cascadeId:'privateId1'},
    search:{project:'privateProject'}}]);
  open('bad');
  byId.privateId1.archived=true;
  open(op);
  byId.privateId1.archived=false;
  advance(); advance();
  open(op);
  assert.equal(calls.length,1);
  assert.notEqual(read().sessions[0].op,op);
  delete adapter.router;
  assert.equal(read().canNavigate,false);
  assert.equal(ctx.__agyWindowsTrayV2.openSession,null);
  delete adapter.conversationDirectory;
  assert.equal(read().sessions,undefined);
});

test('finished is an observed transition, expires after five minutes and does not survive a gap', () => {
  const {ctx,read,advance}=renderer();
  let running = [];
  ctx.__agyNativeAdapter={active:true, conversationDirectory:()=>({byId:{abc:{id:'abc',title:'Test'}}}),
    runningConversations:()=>running,router:()=>{throw new Error('offline');}};
  const state=()=>read().sessions[0].state;
  assert.equal(state(),'idle');
  running=[{id:'abc',status:'running'}];
  assert.equal(state(),'running');
  running=[];
  assert.equal(state(),'finished');
  for (let i=1;i<50;i++) { advance(); assert.equal(state(),'finished'); }
  advance();
  assert.equal(state(),'idle');
  running=[{id:'abc',status:'running'}];
  assert.equal(state(),'running');
  advance(); advance();
  running=[];
  assert.equal(state(),'idle');
});

test('unsupported activity never implies completion and stale routes cannot open sessions', () => {
  const {ctx,read}=renderer();
  let calls=0;
  const adapter=ctx.__agyNativeAdapter={
    active:true,
    runningConversations:()=>[{id:'abc',status:'running'}],
    conversationDirectory:()=>({byId:{abc:{id:'abc',title:'Test'}}}),
    router:()=>({navigate:()=>{calls++;}})
  };
  const row=read().sessions[0];
  ctx.location=new URL('https://localhost:4000/c/other');
  ctx.__agyWindowsTrayV2.openSession(row.op);
  assert.equal(calls,0);
  delete adapter.runningConversations;
  assert.equal(read().sessions[0].state,'recent');
  ctx.__agyNativeAdapter={...adapter};
  assert.notEqual(read().sessions[0].op,row.op);
  ctx.__agyWindowsTrayV2.openSession(row.op);
  assert.equal(calls,0);
  ctx.__agyNativeAdapter.active=false;
  assert.equal(read().sessions,undefined);
});

test('reads only six bounded theme colors and ignores unsupported theme data', () => {
  const {ctx,read} = renderer();
  const colors = { '--background':'#1A1B26', '--foreground':'#A9B1D6', '--primary':'#7AA2F7',
    '--success':'#7aae66', '--warning':'#f3c949', '--error':'#de5555' };
  ctx.getComputedStyle=()=>({getPropertyValue:key=>colors[key]});
  assert.equal(read().theme,'1A1B26A9B1D67AA2F77aae66f3c949de5555');
  colors['--error']='url(untrusted)';
  assert.equal(read().theme,undefined);
  colors['--error']=null;
  assert.equal(read().theme,undefined);
});

test('only recent cached quota minima cross the page boundary, without calling a live service', () => {
  const {ctx, read, advance} = renderer();
  let requested = false;
  const entry = { status:'fulfilled', fulfilledTimeStamp:1, data:{ groups:[
    {displayName:'private account', buckets:[
      {bucketId:'test-5h', remainingFraction:.72},
      {window:'5h', remaining:{case:'remainingFraction', value:.38}},
      {bucketId:'unknown', remainingFraction:.01},
      {bucketId:'private-weekly', remainingFraction:.49},
      {window:'weekly', remainingFraction:.03, disabled:true},
      {window:'weekly', remainingFraction:.02, resetTimeMs:1},
      {window:'weekly', remainingFraction:-1}
    ]}
  ]}};
  ctx.__agyNativeAdapter = {
    active:true, retrieveUserQuotaSummary:() => { requested=true; },
    store:()=>({getState:()=>({modelQuotaApi:{queries:{all:entry}}})})
  };
  const snapshot = read();
  assert.equal(snapshot.fiveHour,38);
  assert.equal(snapshot.weekly,49);
  assert.equal(JSON.stringify(snapshot).includes('private'),false);
  entry.data.groups[0].buckets[0].remainingFraction = 0;
  assert.equal(read().fiveHour,0);
  entry.status = 'rejected';
  assert.equal(read().quotaAt,undefined);
  entry.status = 'fulfilled';
  entry.data.readFailed = true;
  assert.equal(read().quotaAt,undefined);
  entry.data.readFailed = false;
  for (let i=0; i<50; i++) advance();
  assert.equal(read().weekly,undefined);
  entry.fulfilledTimeStamp = 500000;
  assert.equal(read().fiveHour,undefined);
  assert.equal(requested,false);
});

test('each CDP client keeps its own request identity and ignores other contexts', () => {
  const sockets=[], events=[];
  class FakeSocket {
    static OPEN=1;
    constructor(){this.listeners={};this.readyState=1;this.sent=[];sockets.push(this);}
    send(data){this.sent.push(JSON.parse(data));}
    close(){this.readyState=3;}
    addEventListener(type,cb){this.listeners[type]=cb;}
    message(method,params){this.listeners.message({data:JSON.stringify({method,params})});}
  }
  const clients = [1,2,3].map(id => attach(page,id,event=>events.push(event),()=>{},FakeSocket));
  try {
    for (const socket of sockets) {
      socket.listeners.open();
      socket.message('Runtime.executionContextCreated',{context:{id:10,origin:'https://localhost:4000',auxData:{isDefault:true}}});
      for (const executionContextId of [11,10])
        socket.message('Runtime.bindingCalled',{name:'__agyTrayHideV2',payload:'1',executionContextId});
    }
    assert.deepEqual(events,[{kind:'close',id:1,seq:1},{kind:'close',id:2,seq:1},{kind:'close',id:3,seq:1}]);
    const sample = sockets[0].sent.find(msg => msg.method === 'Runtime.evaluate');
    const quotaAt = Date.now();
    sockets[0].listeners.message({data:JSON.stringify({id:sample.id,result:{result:{value:{
      title:'Test', weekly:103, fiveHour:0, quotaAt, account:'private', theme:'not a color'
    }}}})});
    assert.deepEqual(events.at(-1),{kind:'status',id:1,title:'Test',focused:false,changed:false,
      busy:false,state:'unknown',unread:0,fiveHour:0,quotaAt});
    const second=sockets[1].sent.find(msg=>msg.method==='Runtime.evaluate');
    const row={op:23,title:'\tHello\nWorld ',current:true,state:'running',seconds:2,accountId:'private'};
    const snapshot={title:'Test',canNavigate:true,sessions:[row, row, {...row,op:50,state:'bad'},
      {...row,op:42,title:'x'.repeat(73)}, {...row,op:0}, {...row,op:33,seconds:-1}]};
    sockets[1].listeners.message({data:JSON.stringify({id:second.id,result:{result:{value:snapshot}}})});
    assert.deepEqual(events.at(-1).sessions,[{op:23,title:'Hello World',current:true,state:'running',seconds:2}]);
    assert.doesNotMatch(JSON.stringify(events),/private/);
    const length=sockets[1].sent.length;
    clients[1].select('23');
    clients[1].select(42);
    assert.equal(sockets[1].sent.length,length);
    clients[1].select(23);
    assert.match(sockets[1].sent.at(-1).params.expression,/openSession\?\.\(23\)/);
    assert.equal(sockets[1].sent.at(-1).params.contextId,10);
    sockets[1].message('Runtime.executionContextsCleared',{});
    clients[1].select(23);
    assert.equal(sockets[1].sent.length,length+1);
    const third=sockets[2].sent.find(msg=>msg.method==='Runtime.evaluate');
    const huge={title:'\0'.repeat(900),sessions:Array.from({length:200},(_,i)=>({
      op:i+1,title:'"'.repeat(72),state:'recent',seconds:0,projectId:'private'
    }))};
    sockets[2].listeners.message({data:JSON.stringify({id:third.id,result:{result:{value:huge}}})});
    assert.ok(events.at(-1).sessions.length>0 && events.at(-1).sessions.length<12);
    assert.ok(JSON.stringify(events.at(-1)).length<=4096);
    assert.doesNotMatch(JSON.stringify(events.at(-1)),/private/);
    clients[0].ack(1,true);
    assert.match(sockets[0].sent.at(-1).params.expression,/ack\(1,true\)/);
  } finally { for(const client of clients)client.finish(); }
});
