// Run after node start.mjs --build-only. Each run gets an isolated SQLite file.
import { spawn, execFileSync } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';

const root = fileURLToPath(new URL('../', import.meta.url));
const dir = await mkdtemp(join(tmpdir(), 'enler-test-'));
const db = join(dir, 'test.db');
let server;

async function start() {
  server = spawn('dotnet', [
    process.env.ENLER_TEST_DLL ?? 'bin/Release/net10.0/EnLer.Api.dll',
    '--urls', 'http://127.0.0.1:0',
    '--webroot', resolve(root, 'src/EnLer.Web/dist/enler/browser'),
  ], {
    cwd: join(root, 'src/EnLer.Api'),
    env: { ...process.env, ConnectionStrings__DefaultConnection: 'Data Source=' + db,
      Qwen__Enabled: 'false', Logging__LogLevel__Default: 'Warning',
      'Logging__LogLevel__Microsoft.Hosting.Lifetime': 'Information' },
    stdio: ['ignore', 'pipe', 'inherit']
  });
  return new Promise((accept, reject) => {
    const timer = setTimeout(() => reject(Error('Startup timeout')), 30000);
    server.once('error', reject);
    server.once('exit', code => {
      clearTimeout(timer);
      reject(Error('API stopped: ' + code));
    });
    let output = '';
    server.stdout.on('data', chunk => {
      if (process.env.ENLER_TEST_LOG) process.stdout.write(chunk);
      output = (output + chunk).slice(-4096);
      const match = output.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/);
      if (match) {
        clearTimeout(timer);
        accept(match[1]);
      }
    });
  });
}

async function stop() {
  if (server?.pid && server.exitCode === null && !server.signalCode) {
    const exit = once(server, 'exit');
    server.kill();
    await exit;
  }
}

try {
  const url = await start();
  const index = await (await fetch(url)).text();
  assert.match(index, /<script[^>]+src="main[^"]*\.js"/);
  execFileSync(process.execPath, [join(root, 'tests/api.mjs'), url], { stdio: 'inherit' });
  execFileSync(process.execPath, [join(root, 'tests/tutor.mjs'), url], { stdio: 'inherit' });
  const offline = await fetch(url + '/api/exercises', {method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({level:3,limit:1,generateFor:1})});
  assert.deepEqual(await offline.json(),{count:1,fallback:true});
  const sample=(await (await fetch(url+'/api/exercises')).json()).find(r=>!r.result);
  assert.equal(sample.generated,false);
  assert.ok((await fetch(url+'/api/exercises/'+sample.id,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({answer:'take responsibility'})})).ok);
  const backups = url + '/api/backups';
  const list = async () => (await fetch(backups)).json();
  assert.ok((await list()).some(b=>b.name.startsWith('daily-')));
  const manual = await fetch(backups,{method:'POST',headers:{'X-Enler':'backup'}});
  assert.ok(manual.ok);
  const {name} = await manual.json();
  const bytes = await (await fetch(backups+'/'+name)).arrayBuffer();
  assert.ok(bytes.byteLength>1024);
  const restore = (body,query='') => fetch(backups+'/restore'+query,{method:'POST',headers:{'X-Enler':'restore'},body});
  const response = await fetch(url + '/api/groups', {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ name: 'Перевірка збереження' })
  });
  assert.ok(response.ok);
  const exists = async () => (await (await fetch(url+'/api/groups')).json()).some(g=>g.name==='Перевірка збереження');
  assert.equal((await restore('invalid')).status,400);
  assert.ok(await exists());
  const recovered = await restore(bytes);
  assert.equal(recovered.status,200);
  assert.equal(await exists(),false);
  const {safety} = await recovered.json();
  assert.match(safety,/^before-restore-/);
  assert.ok((await restore(undefined,'?name='+safety)).ok);
  assert.ok(await exists());
  console.log('Verified daily, manual, invalid, uploaded and safety backups.');
  await stop();
  // Simulate a conflicting model assessment in the disposable database.
  const { DatabaseSync } = await import('node:sqlite');
  const fixture = new DatabaseSync(db);
  try {
    fixture.prepare("UPDATE Exercises SET Assessment=?, AnsweredAt=datetime('now','-30 days') WHERE Id=?")
      .run(JSON.stringify({grammar:false,context:true,natural:true,target:true,category:'grammar',explanation:'test',correction:''}),sample.id);
  } finally {
    fixture.close();
  }
  const restarted = await start();
  const priority = async () => (await (await fetch(restarted+'/api/skills')).json())
    .find(r=>r.wordId===sample.wordId && r.skill==='gap').priority;
  assert.equal(await priority(),100);
  const dispute = () => fetch(restarted+'/api/exercises/'+sample.id+'/dispute',{method:'POST'});
  assert.ok((await dispute()).ok);
  assert.equal(await priority(),50);
  assert.ok((await dispute()).ok);
  assert.equal(await priority(),100);
  const settings=await (await fetch(restarted+'/api/ai/settings')).json();
  assert.equal(settings.settings.timeout,55);
  const groups = await (await fetch(restarted + '/api/groups')).json();
  assert.ok(groups.some(g => g.name === 'Перевірка збереження'));
  console.log('Angular entry point and SQLite persistence verified.');
  if (process.argv[2]) {
    execFileSync(process.execPath, [process.argv[2], restarted], { stdio: 'inherit' });
  }
} finally {
  await stop();
  await rm(dir, { recursive: true, maxRetries: 3 });
}




