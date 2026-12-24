const path=require('path'),net=require('net'),dgram=require('dgram'),os=require('os'),{spawn}=require('child_process');
const cwd=path.resolve(process.argv.includes('--staged')?'staged/engine':'../app/engine');
const ip=Object.entries(os.networkInterfaces()).find(([name])=>/Wi-Fi/.test(name))?.[1].find(a=>a.family==='IPv4')?.address;
if(!ip) throw new Error('Wi-Fi network required for this test');
const env={...process.env,AIRDESK_IPV4:ip,AIRDESK_TOKEN:'TEST',GST_PLUGIN_SYSTEM_PATH_1_0:cwd+'\\plugins',GST_PLUGIN_PATH_1_0:'',GST_REGISTRY_1_0:path.resolve('test.bin'),GST_REGISTRY_FORK:'no',PATH:cwd+';'+process.env.SystemRoot+'\\System32'};
const p=spawn(cwd+'\\uxplay.exe',['-n','AirDesk Test','-nh','-vs','d3d11videosink fullscreen-toggle-mode=none'],{cwd,env,windowsHide:true});
const s=dgram.createSocket('udp4');
let discovered=false,passwordFree=false,responded=false,ready=false;
p.stdout.resume();
const lines=require('readline').createInterface({input:p.stderr});
lines.on('line',l=>{
 const m=l.match(/^TEST READY (\d+)/);
 if(!m)return;
 ready=true;
 let port=Number(m[1]);
 s.on('message',(d,r)=>{
  if(r.address!==ip||!d.includes('AirDesk Test')||!d.includes('_airplay')||!d.includes(Buffer.from(ip.split('.').map(Number))))return;
  passwordFree=d.includes('pw=false') && !d.includes('pw=true');
  discovered=true;
 });
 s.bind(0,ip,()=>{
  s.setMulticastInterface(ip);
  s.setMulticastLoopback(true);
  const q=Buffer.from('000000000001000000000000085f616972706c6179045f746370056c6f63616c00000c8001','hex');
  s.send(q,5353,'224.0.0.251');
 });
 let c=net.connect(port,'127.0.0.1',()=>c.write('GET /info RTSP/1.0\r\nCSeq: 1\r\nUser-Agent: AirPlay/550.10\r\n\r\n'));
 c.on('error',e=>console.log(e.message));
 c.on('data',d=>{console.log('Local receiver:',d.toString().split('\r')[0]);responded=d.toString().startsWith('RTSP/1.0 200');c.destroy()});
 setTimeout(()=>{c.destroy();p.stdin.end('stop\n')},2300);
});
let t=setTimeout(()=>p.kill(),12000);
p.on('exit',code=>{clearTimeout(t);s.close();console.log({code,ready,discovered,responded,passwordFree});process.exitCode=ready&&code===0&&discovered&&responded&&passwordFree?0:1});
