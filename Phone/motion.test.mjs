import test from 'node:test';
import assert from 'node:assert/strict';
import {Pulse,world,axes,dot,MotionSession,captureTimestamp,gyroRadians} from './motion.mjs';
test('orientation preserves axes and lengths',()=>{
  assert.deepEqual(world([1,2,3],0,0,0),[1,2,3]);
  assert.ok(Math.abs(world([1,0,0],90,0,0)[1]-1)<1e-9);
  assert.ok(Math.abs(Math.hypot(...world([1,2,3],37,83,-23))-Math.sqrt(14))<1e-9);
});
test('calibration learns right and up even with inverted sensor axes',()=>{
  const b=axes([-1,0,0],[0,0,-1]);assert.equal(dot([-1,0,0],b[0]),1);assert.equal(dot([0,0,-1],b[1]),1);
  assert.throws(()=>axes([1,0,0],[1,.1,0]));
});
function gesture(v){const p=new Pulse();let result=[];for(let t=1000;t<1300;t+=16)p.push([0,0,0],t);
  for(let t=1300;t<1500;t+=16){const a=p.push(v,t);if(a)result.push(a);}return result;}
test('one acceleration onset produces one event in all four directions',()=>{
  for(const v of [[2,0,0],[-2,0,0],[0,2,0],[0,-2,0],[2,2,0],[-2,2,0],[2,-2,0],[-2,-2,0]]){const r=gesture(v);assert.equal(r.length,1);assert.ok(dot(r[0].v,v)>1.9);}
});
test('still, small noise, sample gap and alternating shake do not produce strokes',()=>{
  assert.equal(gesture([.2,.1,0]).length,0);const p=new Pulse();
  for(let t=1000;t<1250;t+=16)assert.equal(p.push([0,0,0],t),null);
  assert.equal(p.push([3,0,0],1700),null);
  for(let t=1716;t<2000;t+=16)assert.equal(p.push([3,0,0],t),null);
  const shake=new Pulse();for(let t=1000;t<1300;t+=16)shake.push([0,0,0],t);
  for(let i=0;i<18;i++)assert.equal(shake.push([i%2?3:-3,0,0],1300+i*16),null);
});
test('natural successive strokes rearm on a brief valley; braking pulse is absorbed',()=>{
  const p=new Pulse();let events=[];
  for(let t=1000;t<1350;t+=16)p.push([0,0,0],t);
  for(let t=1352;t<1433;t+=16){const e=p.push([2,0,0],t);if(e)events.push(e);}
  for(let t=1440;t<1640;t+=16){const e=p.push([-2,0,0],t);if(e)events.push(e);}
  for(let t=1640;t<1780;t+=16){const e=p.push([0,0,0],t);if(e)events.push(e);}
  for(let t=1780;t<1880;t+=16){const e=p.push([0,2,0],t);if(e)events.push(e);}
  assert.equal(events.length,2);assert.ok(events[0].v[0]>.99);assert.ok(events[1].v[1]>.99);
});

function rawStroke(session,v,start){
  const events=[];
  for(let t=start;t<start+288;t+=16)session.feed([0,0,0],t);
  for(let i=0;i<3;i++){const event=session.feed(v,start+288+i*16);if(event)events.push(event);}
  for(let t=start+336;t<start+480;t+=16){const event=session.feed(v.map(x=>-x),t);if(event)events.push(event);}
  return events;
}
test('short 32ms onset resolves before braking, without duplicate return stroke',()=>{
  const p=new Pulse(),events=[];for(let t=1000;t<1300;t+=16)p.push([0,0,0],t);
  for(let i=0;i<3;i++){const e=p.push([2,0,0],1300+i*16);if(e)events.push(e);}
  for(let t=1348;t<1500;t+=16){const e=p.push([-2,0,0],t);if(e)events.push(e);}
  assert.equal(events.length,1);assert.ok(events[0].v[0]>.99);
});
test('raw sensor calibration and gameplay work with unchanged/stale orientation',()=>{
  const s=new MotionSession();s.setOrientation([0,0,0],900);
  assert.equal(rawStroke(s,[2,0,0],1000)[0].step,1);
  assert.equal(rawStroke(s,[0,2,0],1800)[0].step,2);assert.equal(s.ready,true);
  const result=rawStroke(s,[-2,2,0],2600);assert.equal(result.length,1);assert.equal(result[0].kind,'gesture');
  assert.ok(Math.abs(result[0].x+Math.SQRT1_2)<1e-9);assert.ok(Math.abs(result[0].y-Math.SQRT1_2)<1e-9);
  assert.equal(s.projected,1);assert.equal(s.frameMode,'world');assert.ok(s.lastSample-s.lastOrientation>2000);
});
test('raw sensor session can calibrate without orientation events and rejects invalid/sideways input',()=>{
  const s=new MotionSession();rawStroke(s,[2,0,0],1000);rawStroke(s,[0,2,0],1800);assert.equal(s.ready,true);assert.equal(s.frameMode,'device');
  assert.equal(s.feed([null,0,0],2500),null);assert.equal(s.lastReason,'invalid_acceleration');
  assert.equal(s.feed([2,0,0],2600,{portrait:false}),null);assert.equal(s.ready,false);
});
test('capture timestamp uses current wall/monotonic correspondence despite phone clock skew',()=>{
  const serverNow=1800000000000,phoneWall=serverNow+70000;
  assert.equal(captureTimestamp(phoneWall,5000,4968,-70000),serverNow-32);
  assert.equal(captureTimestamp(phoneWall,5000,4400,-70000),null);
  assert.equal(captureTimestamp(phoneWall,5000,5001,-70000),null);
});
test('oblique right/up calibration maps both taught directions exactly, including diagonals',()=>{
  const right=[1,0,0],up=[.55,Math.sqrt(1-.55**2),0],b=axes(right,up);
  assert.ok(Math.abs(dot(right,b[0])-1)<1e-9);assert.ok(Math.abs(dot(right,b[1]))<1e-9);
  assert.ok(Math.abs(dot(up,b[0]))<1e-9);assert.ok(Math.abs(dot(up,b[1])-1)<1e-9);
  const s=new MotionSession();rawStroke(s,right.map(v=>v*2),1000);rawStroke(s,up.map(v=>v*2),1800);
  const e=rawStroke(s,up.map(v=>v*2),2600)[0];assert.equal(e.kind,'gesture');assert.ok(Math.abs(e.x)<1e-9);assert.ok(e.y>.9999);
  const d=right.map((v,i)=>2*(v+up[i])/Math.hypot(...right.map((q,j)=>q+up[j])));
  const diagonal=rawStroke(s,d,3400)[0];assert.ok(Math.abs(diagonal.x-diagonal.y)<1e-9);
  assert.equal(rawStroke(s,[0,0,3],4200).length,0);assert.equal(s.lastReason,'out_of_plane');
});
test('calibration learns a bounded trigger and excludes smaller incidental pulses',()=>{
  const s=new MotionSession();rawStroke(s,[4,0,0],1000);rawStroke(s,[0,4,0],1800);
  assert.equal(s.pulse.trigger,2.6);assert.equal(rawStroke(s,[1.2,0,0],2600).length,0);
  assert.equal(rawStroke(s,[4,0,0],3400)[0].kind,'gesture');
});
test('gyroscope rates use browser degrees converted to radians and twisting cannot score',()=>{
  assert.ok(Math.abs(gyroRadians({alpha:180,beta:0,gamma:0})-Math.PI)<1e-9);assert.equal(gyroRadians(null),0);
  const s=new MotionSession();rawStroke(s,[2,0,0],1000);rawStroke(s,[0,2,0],1800);
  for(let t=2500;t<3000;t+=16)assert.equal(s.feed([4,0,0],t,{rotationRad:4}),null);
  assert.equal(s.lastReason,'rotation_too_fast');assert.equal(s.projected,0);
  assert.equal(rawStroke(s,[2,0,0],3300)[0].kind,'gesture');
});
