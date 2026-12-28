// Short acceleration onset pulses, not position integration. Calibration learns actual screen axes.
export const dot=(a,b)=>a.reduce((s,v,i)=>s+v*b[i],0);
export const norm=a=>Math.hypot(...a);
export const unit=a=>a.map(v=>v/norm(a));
export function world(a,alpha,beta,gamma){
  const [z,x,y]=[alpha,beta,gamma].map(v=>v*Math.PI/180);
  const v=[Math.cos(y)*a[0]+Math.sin(y)*a[2],a[1],-Math.sin(y)*a[0]+Math.cos(y)*a[2]];
  const w=[v[0],Math.cos(x)*v[1]-Math.sin(x)*v[2],Math.sin(x)*v[1]+Math.cos(x)*v[2]];
  return [Math.cos(z)*w[0]-Math.sin(z)*w[1],Math.sin(z)*w[0]+Math.cos(z)*w[1],w[2]];
}
export function axes(right,up){
  const r=unit(right),u=unit(up),c=dot(r,u);
  if(Math.abs(c)>.65)throw Error('两个方向太相似，请分别向右、向上平移，再校准一次');
  // Dual basis: both taught directions must map exactly to their screen axes.
  // Gram-Schmidt alone tilts the taught up gesture when the samples are oblique.
  return [r.map((v,i)=>(v-c*u[i])/(1-c*c)),u.map((v,i)=>(v-c*r[i])/(1-c*c))];
}
export function gyroRadians(rate){return rate&&[rate.alpha,rate.beta,rate.gamma].every(Number.isFinite)?Math.hypot(rate.alpha,rate.beta,rate.gamma)*Math.PI/180:0;}
export class Pulse{
  reset(){this.samples=[];this.quiet=0;this.armed=false;this.last=0;this.start=0;this.emitted=0;}
  constructor(){this.reset();}
  cancel(t){this.samples=[];this.start=this.quiet=0;this.armed=false;this.emitted=t;}
  push(v,t){
    if(!v.every(Number.isFinite))return null;
    if(t-this.last>200)this.reset();this.last=t;
    const n=norm(v),threshold=(this.trigger||1.0)/Math.max(.5,Math.min(1.8,this.sensitivity||1));
    if(n<Math.min(.85,threshold*.45)){if(!this.quiet)this.quiet=t;if(t-this.quiet>60&&t-(this.emitted||0)>260)this.armed=true;}else this.quiet=0;
    if(!this.start&&this.armed&&n>threshold){this.start=t;this.samples=[];this.armed=false;}
    if(!this.start)return null;
    this.samples.push(v);
    // A natural short swipe can brake within 50ms. Resolve its onset before
    // integrating the opposite braking acceleration into the same vector.
    if(t-this.start<32||this.samples.length<3)return null;
    const at=this.start;this.start=0;this.armed=false;this.quiet=0;this.emitted=t;
    const sum=this.samples.reduce((a,b)=>a.map((v,i)=>v+b[i]),[0,0,0]);
    const total=this.samples.reduce((s,v)=>s+norm(v),0);
    if(norm(sum)<1||norm(sum)/total<.8)return null;
    return {v:unit(sum),strength:Math.min(4,total/this.samples.length/threshold),peak:Math.max(...this.samples.map(norm)),at};
  }
}

export function captureTimestamp(wallNow,monoNow,onset,offset){
  if(![wallNow,monoNow,onset,offset].every(Number.isFinite))return null;
  const age=monoNow-onset;if(age<0||age>450)return null;
  return wallNow+offset-age;
}

// Shared by the real browser and sensor replay tests. A constant orientation
// does not make a fresh accelerometer sample invalid.
export class MotionSession{
  constructor(){this.pulse=new Pulse();this.orientation=null;this.lastOrientation=0;this.frames=0;this.validFrames=0;this.pulses=0;this.projected=0;this.lastSample=0;this.beginCalibration();}
  setOrientation(values,t){if(values?.length===3&&values.every(Number.isFinite)){this.orientation=values;this.lastOrientation=t;}}
  beginCalibration(){this.ready=false;this.cal=1;this.right=null;this.basis=null;this.normal=null;this.rightPeak=0;this.frameMode=null;this.lastReason='calibrate_right';this.pulse.trigger=1;this.pulse.reset();}
  resetStroke(){this.pulse.reset();}
  feed(acceleration,t,{portrait=true,hidden=false,rotationRad=0}={}){
    this.frames++;
    if(hidden){this.lastReason='hidden';return null;}
    if(!acceleration||acceleration.length!==3||!acceleration.every(Number.isFinite)){this.lastReason='invalid_acceleration';return null;}
    this.validFrames++;this.lastSample=t;
    if(!portrait){this.ready=false;this.lastReason='portrait_required';this.pulse.reset();return null;}
    if(Number.isFinite(rotationRad)&&rotationRad>3.2){this.pulse.cancel(t);this.lastReason='rotation_too_fast';return null;}
    // Choose once per calibration; never switch coordinate frames mid-gesture.
    this.frameMode??=this.orientation?'world':'device';
    const v=this.frameMode==='world'?world(acceleration,...this.orientation):acceleration;
    const p=this.pulse.push(v,t);if(!p)return null;this.pulses++;
    if(this.cal===1){this.right=p.v;this.rightPeak=p.peak;this.cal=2;this.lastReason='calibrate_up';return {kind:'calibration',step:1};}
    if(this.cal===2){
      try{
        this.basis=axes(this.right,p.v);const r=this.right,u=p.v;this.normal=unit([r[1]*u[2]-r[2]*u[1],r[2]*u[0]-r[0]*u[2],r[0]*u[1]-r[1]*u[0]]);
        this.pulse.trigger=Math.max(1,Math.min(3.9,.65*Math.min(this.rightPeak,p.peak)));
        this.ready=true;this.cal=0;this.lastReason='calibrated';return {kind:'calibration',step:2};
      }
      catch{this.beginCalibration();this.lastReason='calibration_similar';return {kind:'calibration_error'};}
    }
    if(!this.ready||!this.basis){this.lastReason='not_calibrated';return null;}
    const x=dot(p.v,this.basis[0]),y=dot(p.v,this.basis[1]),n=norm([x,y]);
    const plane=Math.sqrt(Math.max(0,1-dot(p.v,this.normal)**2));
    if(plane<.65||n<1e-6){this.lastReason='out_of_plane';return null;}
    this.projected++;this.lastReason='gesture';
    return {kind:'gesture',x:x/n,y:y/n,strength:p.strength,at:p.at};
  }
}
