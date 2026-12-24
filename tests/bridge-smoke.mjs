// Exercise the packaged Node launcher, real child pipes and both test windows.
// Fake only the debugger transport. Never look up a user's browser port.
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { writeFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import { setTimeout as sleep } from 'node:timers/promises';
const [root, home, fixture, titleA, titleB] = process.argv.slice(2);
const { start } = await import(pathToFileURL(join(root, 'sidecars/tray/main.mjs')));
const portFile = join(home, 'mock-port');
writeFileSync(portFile, '49222\n');
const sockets = [];
const targets = [titleA, titleB].map((title,index) => ({
  type:'page', id:String(index + 1), title, url:'https://localhost:4000/c/test' + index,
  webSocketDebuggerUrl:'ws://127.0.0.1:49222/devtools/page/' + (index + 1)
}));
globalThis.fetch = async url => {
  assert.equal(url, 'http://127.0.0.1:49222/json/list');
  return {ok:true,json:async()=>targets};
};
globalThis.WebSocket = class {
  static OPEN = 1;
  constructor(url) {
    this.target=targets.find(t=>t.webSocketDebuggerUrl===url);
    this.listeners={};
    this.readyState=1;
    sockets.push(this);
    queueMicrotask(()=>this.listeners.open());
  }
  addEventListener(type,fn) {this.listeners[type]=fn;}
  answer(msg) {queueMicrotask(()=>this.listeners.message({data:JSON.stringify(msg)}));}
  send(data) {
    const {method,params,id}=JSON.parse(data);
    if(method==='Runtime.enable')this.answer({method:'Runtime.executionContextCreated',
      params:{context:{id:2,origin:'https://localhost:4000',auxData:{isDefault:true}}}});
    const expr=params?.expression||'';
    if(expr.includes('function observePage'))this.answer({id,result:{result:{value:{
      title:this.target.title,focused:false,state:'running',unread:0,busy:true
    }}}});
    if(expr.endsWith('arm(true)'))this.ready=true;
    if(expr.endsWith('ack(1,true)'))this.confirmed=true;
  }
  close(){this.readyState=3;}
  click(){this.answer({method:'Runtime.bindingCalled',params:{executionContextId:2,name:'__agyTrayHideV2',payload:'1'}});}
};
async function both(flag) {
  for (let n=0;n<100;n++) {
    if(sockets.length===2 && sockets.every(s=>s[flag]))return;
    await sleep(75);
  }
  throw new Error('Two windows did not reach '+flag);
}
const instance=start(join(root,'AgyWindowsTray.exe'),['--home',home,'--antigravity-exe',fixture],portFile);
try {
  await both('ready');
  for(const socket of sockets)socket.click();
  await both('confirmed');
} finally {
  instance.stop();
  assert.equal(await instance.finished,0);
}
