import {readFileSync,writeFileSync} from 'node:fs';
import https from 'node:https';
import assert from 'node:assert/strict';
import {MotionSession,captureTimestamp} from './motion.mjs';
const c=JSON.parse(readFileSync(new URL('./connection.json',import.meta.url))),ip=new URL(c.urls[0].url).hostname,ca=readFileSync(new URL('./tls/root.pem',import.meta.url));
const client='raw-sensor-'+Date.now(),sensor=new MotionSession();let seq=0,run=0,mono=1000;
sensor.setOrientation([0,0,0],900);
function request(path,body){return new Promise((resolve,reject)=>{
 const req=https.request({host:ip,port:8445,path,ca,method:body?'POST':'GET',headers:{'X-Pair-Token':c.token,'Content-Type':'application/json'}},res=>{
 let text='';res.on('data',b=>text+=b);res.on('end',()=>res.statusCode===200?resolve(JSON.parse(text)):reject(Error(text)));});req.on('error',reject);req.end(body?JSON.stringify(body):undefined);
});}
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const input=data=>request('/input',{client,seq:++seq,ready:sensor.ready,run,...data});
async function state(){const s=await request('/status');run=s.run;return s;}
async function waitFor(check,timeout=12000){const start=Date.now();while(Date.now()-start<timeout){const s=await state();await input({kind:'heartbeat'});if(check(s))return s;await sleep(40);}throw Error('Sensor E2E timeout: '+JSON.stringify(await state()));}
function stroke(x,y){
 for(let i=0;i<20;i++){mono+=16;sensor.feed([0,0,0],mono);}
 let event;for(let i=0;i<3;i++){mono+=16;event=sensor.feed([2*x,2*y,0],mono)||event;}
 assert.ok(event,'Raw sensor onset was not detected');return event;
}
assert.equal(stroke(1,0).step,1);assert.equal(stroke(0,1).step,2);assert.ok(sensor.ready);
async function swipe(x,y){const event=stroke(x,y);assert.equal(event.kind,'gesture');const at=captureTimestamp(Date.now(),mono,event.at,0);const ack=await input({...event,at});assert.equal(ack.accepted,true,ack.reason);return event;}
const startupAt=Date.now();const initial=await waitFor(s=>s.controller==='iphone_safari'&&s.songId&&s.updated>=startupAt&&!s.loading,30000);const rejectedBefore=initial.inputDiagnostics.rejected;
const results=[];
for(const [i,id] of ['pulse','orbit','prism'].entries()){
 await input({kind:'command',command:'song:'+id});await sleep(600);await waitFor(s=>s.songId===id&&!s.loading);
 await input({kind:'command',command:'difficulty:'+i});await sleep(500);await waitFor(s=>s.difficulty===i&&!s.loading);
 const notes=JSON.parse(readFileSync(new URL(`../Unity/PulseLink/Assets/PulseLink/Resources/DanceCharts/${id}-${i}.json`,import.meta.url))).notes;
 await input({kind:'command',command:'start'});let s=await waitFor(s=>s.phase==='Tutorial'||s.phase==='Countdown');
 if(s.phase==='Tutorial'){
   await sleep(260);await swipe(1,0);s=await waitFor(s=>s.practice===1);assert.match(s.inputMessage,/练习方向通过/);
   await sleep(280);await swipe(0,1);
 }
 await waitFor(s=>s.phase==='Playing');const note=notes.find(n=>n.time>.6);await waitFor(s=>s.time>=note.time+.03,30000);
 const before=(await state()).inputCount;await swipe(note.x,note.y);s=await waitFor(s=>s.score>0);
 assert.ok(s.inputCount>before);assert.match(s.inputMessage,/命中得分/);
 results.push({id,difficulty:i,score:s.score,inputCount:s.inputCount,inputAgeMs:s.inputAgeMs,feedback:s.inputMessage});
 await input({kind:'command',command:'pause'});await waitFor(s=>s.phase==='Paused');
 await input({kind:'command',command:'resume'});await waitFor(s=>s.phase==='Playing');
 await input({kind:'command',command:'exit'});await waitFor(s=>s.phase==='Browse');
}
const end=await state();assert.equal(end.inputDiagnostics.rejected,rejectedBefore);
writeFileSync(new URL('../Evidence/raw-sensor-e2e.json',import.meta.url),JSON.stringify({status:'passed',path:'raw acceleration -> shared MotionSession -> clock mapping -> verified HTTPS -> bridge -> Unity practice and scoring',results,staleOrientationReplayed:true,shortOnset32ms:true,physicalIPhone:false},null,2));
console.log('Raw sensor -> HTTPS -> Unity practice and scoring passed');
