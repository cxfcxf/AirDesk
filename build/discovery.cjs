// Listen before launching to distinguish spontaneous announcements from query replies.
// Only inspect DNS records for this process's test receiver, sent by this PC.
const path = require('node:path');
const os = require('node:os');
const net = require('node:net');
const dgram = require('node:dgram');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const { setTimeout: delay } = require('node:timers/promises');
const assert = require('node:assert/strict');

const cwd = path.resolve(__dirname, process.argv.includes('--staged') ? 'staged/engine' : '../app/engine');
const ip = Object.entries(os.networkInterfaces())
  .filter(([name]) => /Wi-Fi/i.test(name))
  .flatMap(([,addresses]) => addresses)
  .find(a => a.family === 'IPv4' && !a.address.startsWith('169.254.'))?.address;
if (!ip) throw new Error('Wi-Fi network required for this test');
const name = 'AirDesk Test ' + process.pid;
const instance = Buffer.from(String.fromCharCode(name.length) + name + '\x08_airplay\x04_tcp\x05local\x00');
const address = Buffer.from(ip.split('.').map(Number));
const group = '224.0.0.251';

function record(packet, from) {
  if (from.address !== ip || from.port !== 5353 || !(packet[2] & 128)) return;
  // UxPlay emits literal (uncompressed) owner names followed by type and class.
  const srv = packet.indexOf(Buffer.concat([instance, Buffer.from([0,33,128,1])]));
  if (srv < 0 || srv + instance.length + 16 > packet.length) return;
  const ttl = packet.readUInt32BE(srv + instance.length + 4);
  const port = packet.readUInt16BE(srv + instance.length + 14);
  const complete = packet.includes('pw=false') && packet.includes(address);
  return { ttl, port, complete, time: Date.now() };
}

async function probe() {
  const messages = [];
  const listener = dgram.createSocket({type: 'udp4', reuseAddr: true});
  const query = dgram.createSocket('udp4');
  listener.on('message', (d,r) => {
    const rr = record(d,r);
    if (rr) messages.push(rr);
  });
  let child, socket;
  try {
    listener.bind(5353);
    await once(listener, 'listening');
    listener.addMembership(group, ip);
    listener.setMulticastLoopback(true);
    query.bind(0,ip);
    await once(query, 'listening');
    query.setMulticastInterface(ip);
    query.setMulticastLoopback(true);

    const env = {...process.env, AIRDESK_IPV4:ip, AIRDESK_TOKEN:'TEST',
      GST_PLUGIN_SYSTEM_PATH_1_0:path.join(cwd,'plugins'), GST_PLUGIN_PATH_1_0:'',
      GST_REGISTRY_1_0:path.join(__dirname,'test.bin'), GST_REGISTRY_FORK:'no',
      PATH:cwd+';'+process.env.SystemRoot+'\\System32'};
    child = spawn(path.join(cwd,'uxplay.exe'),
      ['-n',name,'-nh','-vs','d3d11videosink fullscreen-toggle-mode=none max-lateness=180000000 qos=false'],
      {cwd, env, windowsHide:true});
    child.stdout.resume();
    const lines = require('node:readline').createInterface({input:child.stderr});
    const port = await new Promise((resolve,reject) => {
      child.once('error',reject);
      child.once('exit',code=>reject(new Error('Receiver exited early: '+code)));
      lines.on('line',line=>{
        const match = line.match(/^TEST READY (\d+)/);
        if (match) resolve(Number(match[1]));
      });
    });
    await delay(8200);
    const startup = messages.filter(rr=>rr.ttl && rr.complete && rr.port===port);
    const times = startup.map(rr=>rr.time-startup[0].time);
    console.log('Startup announcements at ms:',times);
    const beforeQuery = messages.length;
    const reply = new Promise(resolve=>query.on('message',(d,r)=>{
      const rr=record(d,r);
      if (rr && rr.ttl && rr.port===port && rr.complete) resolve();
    }));
    query.send(Buffer.from('000000000001000000000000085f616972706c6179045f746370056c6f63616c00000c8001','hex'),5353,group);
    await reply;
    await delay(200);
    assert.ok(messages.slice(beforeQuery).some(rr=>rr.ttl && rr.complete && rr.port===port),
              'No multicast response to the search on the Wi-Fi interface');
    socket = net.connect(port,'127.0.0.1');
    await once(socket,'connect');
    socket.write('GET /info RTSP/1.0\r\nCSeq: 1\r\nUser-Agent: AirPlay/550.10\r\n\r\n');
    const [data] = await once(socket,'data');
    assert.match(data.toString(),/^RTSP\/1.0 200/);
    socket.destroy();
    const exit=once(child,'exit');
    child.stdin.end('stop\n');
    const [code] = await exit;
    assert.equal(code,0);
    await delay(250);
    console.log('Query and /info passed. Goodbye:',messages.some(rr=>rr.port===port && !rr.ttl));
    assert.ok(messages.some(rr=>rr.port===port && !rr.ttl),'No goodbye for this port');
    assert.equal(messages.filter(rr=>rr.port===port).at(-1).ttl,0,'Announcement after goodbye');
    assert.ok(times.some(t=>t>=900 && t<1800),'Missing second announcement');
    assert.ok(times.some(t=>t>=2800 && t<4200),'Missing third announcement');
    assert.ok(times.some(t=>t>=6800 && t<8600),'Missing fourth announcement');
  } finally {
    if (socket) socket.destroy();
    if (child && child.exitCode===null) child.kill();
    listener.close();
    query.close();
  }
}
async function testRestart() {
  // Keep the instance name constant. Each launch must advertise its own live port.
  for (let cycle=1; cycle<=2; cycle++) {
    console.log('Discovery cycle',cycle);
    await probe();
  }
}
const deadline=setTimeout(()=>{ console.error('Discovery test timed out'); process.exit(1); },45000);
testRestart().catch(e=>{console.error(e.message); process.exitCode=1;}).finally(()=>clearTimeout(deadline));
