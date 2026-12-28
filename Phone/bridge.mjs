import http from 'node:http';
import https from 'node:https';
import {readFileSync,writeFileSync} from 'node:fs';
import {randomBytes} from 'node:crypto';
import {certificates,mobileProfile,send,listen,adapters} from './tls.mjs';

const entries=adapters().sort((a,b)=>Number(/WLAN|Wi-Fi|无线|Ethernet|以太网/i.test(b.name))-Number(/WLAN|Wi-Fi|无线|Ethernet|以太网/i.test(a.name)));
if(!entries.length) throw Error('没有可用的局域网地址');
let resumedToken;
if(process.argv.includes('--resume-pairing')){try{resumedToken=JSON.parse(readFileSync(new URL('./connection.json',import.meta.url))).token;}catch{}}
const token=/^[0-9a-f]{32}$/.test(resumedToken||'')?resumedToken:randomBytes(16).toString('hex');
const catalog=JSON.parse(readFileSync(new URL('../Unity/PulseLink/Assets/PulseLink/Resources/DanceCatalog.json',import.meta.url)));
const songIds=new Set(catalog.tracks.map(s=>s.id));
const commandValid=c=>['start','pause','resume','exit','restart','difficulty:0','difficulty:1','difficulty:2'].includes(c)||(typeof c==='string'&&c.startsWith('song:')&&songIds.has(c.slice(5)))||(typeof c==='string'&&(/^(?:avatar:[0-9a-fA-F]{6}|effort:[0-3]|weight:(?:[2-9][0-9]|1[0-9]{2}|2[0-4][0-9]|250))$/).test(c));
const urls=entries.map(x=>({network:x.name,url:`http://${x.address}:8792/?token=${token}`}));
const {root,server}=certificates(entries.map(x=>x.address).join(','));
let state={phase:'Browse',song:'请在电脑选择歌曲',run:0},queue=[],seen=0,phoneId='',lastSeq=0,ready=false;
let phoneDiagnostics={},inputDiagnostics={received:0,forwarded:0,rejected:0,lastReason:'',lastAgeMs:0};
const json=(req,res,status,value)=>send(req,res,status,'application/json',JSON.stringify(value));
async function body(req){let s='';for await(const b of req){s+=b;if(s.length>8192)throw Error('过大');}return JSON.parse(s);}
function validOrigin(req){return !req.headers.origin||req.headers.origin===`${req.socket.encrypted?'https':'http'}://${req.headers.host}`;}
async function mobile(req,res){
  const u=new URL(req.url,'https://local');
  if(!validOrigin(req))return json(req,res,403,{error:'origin'});
  if(u.pathname==='/pixel.ttf'||u.pathname==='/pixel-en.ttf')return send(req,res,200,'font/ttf',readFileSync(new URL('../Unity/PulseLink/Assets/PulseLink/Resources/Fonts/'+(u.pathname==='/pixel.ttf'?'FusionPixel12SC.ttf':'PixelifySans-Bold.ttf'),import.meta.url)));
  if(u.pathname==='/motion.mjs'||u.pathname==='/app.mjs')return send(req,res,200,'text/javascript',readFileSync(new URL('../Unity/PulseLink/Assets/PulseLink/Resources/Fonts/'+(u.pathname==='/pixel.ttf'?'FusionPixel12SC.ttf':'PixelifySans-Bold.ttf'),import.meta.url)));
  if(u.pathname==='/'||u.pathname==='/controller')return send(req,res,200,'text/html; charset=utf-8',readFileSync(new URL('./index.html',import.meta.url)));
  if(req.headers['x-pair-token']!==token)return json(req,res,403,{error:'配对已失效，请重新扫码'});
  if(u.pathname==='/catalog'&&req.method==='GET')return json(req,res,200,catalog);
  if(u.pathname==='/status'&&req.method==='GET')return json(req,res,200,{...state,serverTime:Date.now(),connected:Date.now()-seen<2200,phoneReady:ready,phoneDiagnostics,inputDiagnostics});
  if(u.pathname!=='/input'||req.method!=='POST')return json(req,res,404,{});
  try{
    const b=await body(req),now=Date.now();
    if(typeof b.client!=='string'||b.client.length>100)return json(req,res,400,{});
    if(phoneId&&phoneId!==b.client&&now-seen<3000)return json(req,res,409,{error:'已有手机连接'});
    if(phoneId!==b.client){phoneId=b.client;lastSeq=0;queue=[];phoneDiagnostics={};}
    seen=now;ready=b.ready===true;
    if(b.kind==='heartbeat'&&b.diagnostics&&typeof b.diagnostics==='object'){
      const d=b.diagnostics;phoneDiagnostics={};
      for(const key of ['version','validFrames','motionHz','detected','sent','cal'])if(Number.isFinite(d[key])&&d[key]>=0&&d[key]<=1e9)phoneDiagnostics[key]=d[key];
      for(const key of ['frameMode','reason'])if(typeof d[key]==='string'&&/^[a-z_]{1,40}$/.test(d[key]))phoneDiagnostics[key]=d[key];
    }
    let accepted=false,reason='duplicate',ageMs=Number.isFinite(b.at)?now-b.at:0;
    if(Number.isInteger(b.seq)&&b.seq>lastSeq){
      lastSeq=b.seq;
      if(b.kind==='gesture'){
        reason=!ready?'not_ready':b.run!==state.run?'run_mismatch':!Number.isFinite(b.at)||ageMs>450?'stale':ageMs< -100?'future':
          !Number.isFinite(b.x)||!Number.isFinite(b.y)||Math.hypot(b.x,b.y)<=.5||Math.hypot(b.x,b.y)>=1.5?'invalid_direction':
          !Number.isFinite(b.strength)||b.strength<.6||b.strength>10?'invalid_strength':'forwarded';
        if(reason==='forwarded'){accepted=true;queue.push({kind:'gesture',x:b.x,y:b.y,strength:b.strength,at:Math.min(now,b.at),run:b.run});}
      }else if(b.kind==='command'&&commandValid(b.command)){
        accepted=true;reason='command';queue.push({kind:'command',command:b.command,at:now,run:state.run});
      }
      if(queue.length>24)queue=queue.slice(-24);
    }
    if(b.kind==='gesture'){inputDiagnostics.received++;inputDiagnostics[accepted?'forwarded':'rejected']++;inputDiagnostics.lastReason=reason;inputDiagnostics.lastAgeMs=ageMs;}
    return json(req,res,200,{ok:true,accepted,reason,ageMs,run:state.run,serverTime:now});
  }catch{return json(req,res,400,{error:'invalid input'});}
}
// Unity channel is loopback-only, has a per-launch secret and rejects browser origins.
const local=http.createServer(async(req,res)=>{
  if(req.headers.origin||req.headers['x-pair-token']!==token)return json(req,res,403,{});
  if(req.url!=='/poll'||req.method!=='POST')return json(req,res,404,{});
  try{const b=await body(req);if(b.run!==state.run)queue=[];state=b;
    const events=queue.filter(e=>Date.now()-e.at<600);queue=[];
    json(req,res,200,{connected:Date.now()-seen<2200,ready,serverTime:Date.now(),events});
  }catch{json(req,res,400,{});}
});
const probe=http.createServer((req,res)=>{
  // Development preview is available only through loopback; phones still use HTTPS.
  if(req.socket.remoteAddress==='127.0.0.1'||req.socket.remoteAddress==='::ffff:127.0.0.1'){
    const path=new URL(req.url,'http://local').pathname;
    if(['/controller','/app.mjs','/motion.mjs','/pixel.ttf','/pixel-en.ttf','/catalog','/status','/input'].includes(path))return mobile(req,res);
  }
  const u=new URL(req.url,'http://local');
  if(u.pathname==='/install.mobileconfig')return send(req,res,200,'application/x-apple-aspen-config',mobileProfile(root));
  if(u.searchParams.get('token')!==token)return send(req,res,403,'text/plain; charset=utf-8','请扫描电脑上的最新二维码。');
  const host=req.socket.localAddress.replace('::ffff:','');
  const link=`https://${host}:8445/#${token}`;
  if(u.searchParams.get('mode')==='android'){return send(req,res,200,'text/html; charset=utf-8',`<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>PulseLink · Android</title><style>body{background:#080e1d;color:#e8f7ff;font:18px/1.8 system-ui;max-width:540px;margin:30px auto;padding:20px}a{color:#72f3de}button{background:#65f1dd;border:0;padding:18px;border-radius:12px;font-size:20px}</style><h1>Android 原版控制器</h1><p>兼容 UDP v1。输入电脑游戏显示的IP和六位配对码，选择1号手机。</p><p>电脑IP：${state.nativeIp||host}<br>配对码：${state.nativePin||'请在电脑选择Android原版App查看'}</p><p>公开版未附 APK，需自备兼容控制器。</p><p>连接后竖握手机，屏幕朝自己，静止约1.2秒完成校准，再从电脑开始跟跳。此App不支持扫码填入配对信息。</p><p><a href="/?token=${token}">使用 iPhone / Safari 版</a></p>`);}
  send(req,res,200,'text/html; charset=utf-8',`<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>绒光舞室 · 连接</title><style>body{background:#080e1d;color:#e8f7ff;font:18px/1.8 system-ui;margin:30px auto;padding:20px;max-width:540px}a{color:#72f3de}button{padding:16px;background:#65f1dd;color:#052330;border:0;border-radius:18px;font-size:20px}</style><h1>PulseLink · 手机舞伴</h1><p><a href="/?token=${token}&mode=android">Android 控制器连接 →</a></p><p>局域网已连通。若之前已信任本项目证书，直接进入。</p><a href="${link}"><button>进入手机控制器 →</button></a><details><summary>首次连接 / Safari 提示证书不受信任</summary><ol><li><a href="/install.mobileconfig">下载本机证书描述文件</a></li><li>设置 → 通用 → VPN 与设备管理 → 安装 iPhone 挥动轨迹局域网证书</li><li>设置 → 通用 → 关于本机 → 证书信任设置 → 开启 iPhone Motion Trail Local CA 完全信任</li><li>返回这里进入控制器，再点允许动作权限。</li></ol><p>证书只为本地手机页面建立 HTTPS。测试结束可在 VPN 与设备管理中移除。</p></details>`);
});
await listen(local,8793,'127.0.0.1');
await listen(https.createServer({key:server.key,cert:server.cert,minVersion:'TLSv1.2'},mobile),8445,'0.0.0.0');
await listen(probe,8792,'0.0.0.0');
writeFileSync(new URL('./connection.json',import.meta.url),JSON.stringify({token,urls,pid:process.pid,local:'http://127.0.0.1:8793/poll'},null,2));
console.log('手机桥接已启动：HTTP 8792 / HTTPS 8445 / Unity loopback 8793');
