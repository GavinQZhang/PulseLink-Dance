import { fileURLToPath } from 'node:url';
import { spawnSync } from 'node:child_process';
import { createPrivateKey, randomBytes, randomUUID, X509Certificate } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import http from 'node:http';
import https from 'node:https';
import { homedir, networkInterfaces } from 'node:os';
import { join } from 'node:path';
import { parseArgs } from 'node:util';

const HTTP_PORT = 8787;
const HTTPS_PORT = 8443;
const PROJECT_NAME = 'iPhone Motion Trail Local CA';
const certDir = fileURLToPath(new URL('./tls/', import.meta.url));
const days = 24 * 60 * 60 * 1000;
const assets = new Map([
  ['/', ['index.html', 'text/html; charset=utf-8']],
  ['/style.css', ['style.css', 'text/css; charset=utf-8']],
  ['/app.mjs', ['app.mjs', 'text/javascript; charset=utf-8']],
  ['/motion.mjs', ['motion.mjs', 'text/javascript; charset=utf-8']],
]);

function isPrivate(address) {
  const [first, second] = address.split('.').map(Number);
  return first === 10 || (first === 172 && second >= 16 && second <= 31) ||
    (first === 192 && second === 168);
}

function ipv4Number(address) {
  return address.split('.').reduce((n, part) => n * 256 + Number(part), 0);
}

function adapters() {
  return Object.entries(networkInterfaces()).flatMap(([name, addresses]) =>
    addresses.filter(entry => entry.family === 'IPv4' && !entry.internal && isPrivate(entry.address))
      .map(entry => ({ name, ...entry })));
}

function openssl(...args) {
  const result = spawnSync('openssl', args, { windowsHide: true, encoding: 'utf8' });
  if (result.error?.code === 'ENOENT') throw new Error('找不到 OpenSSL，请检查 Windows PATH。');
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`OpenSSL ${args[0]} 失败\n${result.stderr.trim()}`);
}

function pair(name) {
  return { key: join(certDir, `${name}.key`), cert: join(certDir, `${name}.pem`) };
}

function loadPair(paths) {
  if (!existsSync(paths.key) || !existsSync(paths.cert)) return null;
  try {
    const key = readFileSync(paths.key);
    const cert = readFileSync(paths.cert);
    const x509 = new X509Certificate(cert);
    if (!x509.checkPrivateKey(createPrivateKey(key)) || Date.parse(x509.validFrom) > Date.now()) return null;
    return { key, cert, x509 };
  } catch {
    return null;
  }
}

function createPair(paths, build) {
  const temporary = pair(randomUUID());
  const config = `${temporary.cert}.cnf`;
  const request = `${temporary.cert}.csr`;
  try {
    build(temporary, config, request);
    renameSync(temporary.key, paths.key);
    renameSync(temporary.cert, paths.cert);
  } finally {
    for (const file of [temporary.key, temporary.cert, config, request]) rmSync(file, { force: true });
  }
}

function certificates(address) {
  mkdirSync(certDir, { recursive: true });
  const rootPaths = pair('root');
  const leafPaths = pair('server');
  const reqConfig = '[req]\nprompt = no\ndistinguished_name = dn\n[dn]\nCN = ';
  let root = loadPair(rootPaths);
  if (!root?.x509.ca || Date.parse(root.x509.validTo) < Date.now() + 31 * days) {
    createPair(rootPaths, (files, config) => {
      writeFileSync(config, `${reqConfig}${PROJECT_NAME}\n[ca]\nbasicConstraints = critical,CA:TRUE,pathlen:0\nkeyUsage = critical,keyCertSign,cRLSign\nsubjectKeyIdentifier = hash\n`);
      openssl('req', '-new', '-x509', '-newkey', 'rsa:2048', '-nodes', '-sha256', '-days', '365',
        '-config', config, '-extensions', 'ca', '-keyout', files.key, '-out', files.cert);
    });
    root = loadPair(rootPaths);
  }

  let server = loadPair(leafPaths);
  if (!address.split(',').every(ip => server?.x509.checkIP(ip)) || !server.x509.verify(root.x509.publicKey) ||
      Date.parse(server.x509.validTo) < Date.now() + 3 * days) {
    createPair(leafPaths, (files, config, request) => {
      writeFileSync(config, `${reqConfig}${address.split(',')[0]}\n[server]\nbasicConstraints = critical,CA:FALSE\nkeyUsage = critical,digitalSignature,keyEncipherment\nextendedKeyUsage = serverAuth\nsubjectAltName = ${address.split(',').map(ip=>'IP:'+ip).join(',')}\nsubjectKeyIdentifier = hash\nauthorityKeyIdentifier = keyid,issuer\n`);
      openssl('req', '-new', '-newkey', 'rsa:2048', '-nodes', '-sha256', '-config', config,
        '-keyout', files.key, '-out', request);
      openssl('x509', '-req', '-in', request, '-CA', rootPaths.cert, '-CAkey', rootPaths.key,
        '-set_serial', `0x${randomBytes(16).toString('hex')}`, '-days', '30', '-sha256',
        '-extfile', config, '-extensions', 'server', '-out', files.cert);
    });
    server = loadPair(leafPaths);
  }
  if (!root || !server) throw new Error('无法加载生成的 TLS 证书。');
  return { root, server };
}

function mobileProfile(root) {
  return `<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>PayloadContent</key><array><dict>
<key>PayloadType</key><string>com.apple.security.root</string>
<key>PayloadVersion</key><integer>1</integer>
<key>PayloadIdentifier</key><string>local.iphonemotiontrail.root</string>
<key>PayloadUUID</key><string>${randomUUID()}</string>
<key>PayloadDisplayName</key><string>${PROJECT_NAME}</string>
<key>PayloadCertificateFileName</key><string>iPhoneMotionTrail.cer</string>
<key>PayloadContent</key><data>${root.x509.raw.toString('base64')}</data>
</dict></array>
<key>PayloadType</key><string>Configuration</string>
<key>PayloadVersion</key><integer>1</integer>
<key>PayloadIdentifier</key><string>local.iphonemotiontrail</string>
<key>PayloadUUID</key><string>${randomUUID()}</string>
<key>PayloadDisplayName</key><string>iPhone 挥动轨迹局域网证书</string>
<key>PayloadDescription</key><string>为本机 iPhone 挥动轨迹 HTTPS 页面提供项目证书。</string>
<key>PayloadRemovalDisallowed</key><false/>
</dict></plist>`;
}

function send(request, response, status, type, body, headers = {}) {
  response.writeHead(status, {
    'Content-Type': type,
    'Cache-Control': 'no-store',
    'X-Content-Type-Options': 'nosniff',
    'Referrer-Policy': 'no-referrer',
    ...headers,
  });
  response.end(request.method === 'HEAD' ? undefined : body);
}

function listen(server, port, host) {
  return new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(port, host, () => {
      server.removeListener('error', reject);
      resolve();
    });
  });
}


export {certificates,mobileProfile,send,listen,adapters};
