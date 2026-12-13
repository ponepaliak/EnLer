import { execFileSync, spawn } from 'node:child_process';
import { setTimeout as delay } from 'node:timers/promises';
import { existsSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('./src/', import.meta.url));
const web = join(root, 'EnLer.Web');
const api = join(root, 'EnLer.Api');
const webRoot = join(web, 'dist/enler/browser');
const dll = join(api, 'bin/Release/net10.0/EnLer.Api.dll');
const port = Number(process.env.ENLER_PORT || 5187);
if (!Number.isInteger(port) || port < 1024 || port > 65535) throw Error('Invalid ENLER_PORT');
const url = 'http://127.0.0.1:' + port;
const desktop = process.argv.includes('--desktop');
const buildOnly = desktop || process.argv.includes('--build-only');

function openBrowser() {
  console.log('EnLer — ' + url);
  if (process.argv.includes('--open') && process.platform === 'win32') {
    execFileSync('rundll32.exe', ['url.dll,FileProtocolHandler', url], { windowsHide: true });
  }
}

async function isReady() {
  try {
    const response = await fetch(url, { redirect: 'manual', signal: AbortSignal.timeout(3000) });
    const html = await response.text();
    if (response.ok && html.includes('<enler-app') && html.includes('<title>EnLer')) {
      return true;
    }
  } catch (error) {
    if (error.cause?.code === 'ECONNREFUSED') return false;
  }
  console.error('Порт ' + port + ' зайнятий або недоступний. Перевірте сервер або змініть ENLER_PORT.');
  process.exit(1);
}

if (!buildOnly && await isReady()) {
  openBrowser();
  process.exit(0);
}

function npm(...args) {
  const windows = process.platform === 'win32';
  execFileSync(windows ? 'cmd.exe' : 'npm', windows ? ['/d', '/c', 'npm.cmd', ...args] : args,
    { cwd: web, stdio: 'inherit' });
}

if (!process.argv.includes('--skip-build')) {
  const cache = join(web, 'node_modules/.package-lock.json');
  if (!existsSync(cache) || statSync(join(web, 'package-lock.json')).mtimeMs > statSync(cache).mtimeMs) {
    npm('ci', '--no-audit', '--no-fund');
  }
  npm('run', 'build');
  if (desktop) {
    execFileSync('dotnet', ['publish', '-c', 'Desktop', '-p:Optimize=true', '-o', join(root, '../artifacts/Desktop')],
      { cwd: join(root, 'EnLer.Desktop'), stdio: 'inherit' });
    console.log(join(root, '../artifacts/Desktop/EnLer.exe'));
    process.exit(0);
  }
  execFileSync('dotnet', ['build', '-c', 'Release'], { cwd: api, stdio: 'inherit' });
}
if (!existsSync(join(webRoot, 'index.html')) || !existsSync(dll)) throw Error('Rebuild with node start.mjs');
if (!buildOnly) {
  const server = spawn('dotnet', [dll, '--urls', url, '--webroot', webRoot],
    { cwd: api, stdio: 'inherit' });
  server.on('exit', code => { process.exitCode = code ?? 1; });
  if (process.argv.includes('--open')) {
    while (server.exitCode === null && !server.signalCode) {
      await delay(300);
      if (await isReady()) {
        openBrowser();
        break;
      }
    }
  }
}

