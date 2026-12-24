const fs=require('fs'), path=require('path'), {execFileSync}=require('child_process');
const dir='../app/engine', seen=new Set(), missing=new Set(), files=[];
const plugins='app audioconvert audioparsers audioresample autodetect coreelements d3d11 directsound level libav playback typefindfunctions videoconvertscale videoparsersbad wasapi wasapi2 volume'.split(' ');
function visit(f,dest=''){
 const name=path.basename(f), id=name.toLowerCase();
 if(seen.has(id)||id.startsWith('api-ms-')||id.startsWith('ext-ms-'))return;
 seen.add(id)
 if(!fs.existsSync(f)){
  if(!fs.existsSync(path.join(process.env.SystemRoot,'System32',name)))missing.add(id);
  return;
 }
 files.push([f,dest+name]);
 const t=execFileSync('ucrt64/bin/objdump.exe',['-p',f],{encoding:'utf8',maxBuffer:64000000});
 for(const [,dll] of t.matchAll(/DLL Name:\s*(\S+)/gi))visit('ucrt64/bin/'+dll)
}
visit('out/uxplay.exe');
for(const p of plugins)visit('ucrt64/lib/gstreamer-1.0/libgst'+p+'.dll','plugins/');
console.log(files.length,'files',Math.round(files.reduce((n,[f])=>n+fs.statSync(f).size,0)/1e6),'MB. Missing:',Array.from(missing).join(' '))
if(missing.size) process.exit(1);
fs.mkdirSync(dir+'/plugins',{recursive:true})
for(const [file,rel] of files)fs.copyFileSync(file,dir+'/'+rel)
