#!/usr/bin/env node
// The release signature of the personal apps (docs/PERSONAL-APPS.md §4.7): the CI of a private repository signs what it publishes, the
// launcher installs only what a key compiled into it (ReleaseSignature.Keys) signed – the store only hands the signature on.
//
//   node tools/release-signing.js new
//       makes a key pair (ECDSA P-256): prints the private key (PKCS#8 PEM) for the GitHub secret THIX_RELEASE_SIGNING_KEY of the private
//       repositories and the C# line for ReleaseSignature.Keys. Nothing is written to disk or into the repository.
//   node tools/release-signing.js public
//       the C# line for ReleaseSignature.Keys of the key in THIX_RELEASE_SIGNING_KEY.
//   node tools/release-signing.js sign --app thixlab --channel release --version 0.3.7-20261130 --platform win-x64 \
//                                      --file ThixLabSetup.exe --sha256 <64 hex, lower case>
//       signs the statement with the key in THIX_RELEASE_SIGNING_KEY and prints "signature=…" and "signatureKey=…" (the kid) for
//       packages[platform] of the manifest of the channel. The CI of the private repositories takes a copy of this script.
//
// The statement: the UTF-8 bytes of "thix-release-v1", app, channel, version, platform, file name and SHA-256, joined with "\n" (none at
// the end); the signature ES256 in IEEE P1363 form (r‖s, 64 bytes), base64url without padding. The key id is the RFC 7638 thumbprint.
// No packages needed (Node's crypto). Exit code: 0 done, 64 wrong arguments, 65 wrong values, 66 no key.
'use strict';

const crypto = require('crypto');

const PLATFORMS = ['win-x64', 'osx-arm64', 'osx-x64'];
const CHANNELS = ['release', 'nightly'];

const base64url = bytes => Buffer.from(bytes).toString('base64').replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');

/** The RFC 7638 thumbprint of a P-256 key: SHA-256 of {"crv":"P-256","kty":"EC","x":…,"y":…}, base64url. */
function thumbprint(jwk) {
  return base64url(crypto.createHash('sha256').update(`{"crv":"P-256","kty":"EC","x":"${jwk.x}","y":"${jwk.y}"}`, 'utf8').digest());
}

/** The line for ReleaseSignature.Keys. */
function csharpLine(publicKey) {
  const jwk = publicKey.export({ format: 'jwk' });
  return `["${thumbprint(jwk)}"] = ("${jwk.x}", "${jwk.y}"),`;
}

/** The statement a signature covers (§4.7). */
function statement(app, channel, version, platform, file, sha256) {
  return Buffer.from(['thix-release-v1', app, channel, version, platform, file, sha256].join('\n'), 'utf8');
}

function privateKeyFromEnvironment() {
  const pem = process.env.THIX_RELEASE_SIGNING_KEY;
  if (!pem || !pem.includes('PRIVATE KEY')) {
    console.error('THIX_RELEASE_SIGNING_KEY is not set (the PKCS#8 PEM of the release key).');
    process.exit(66);
  }

  const key = crypto.createPrivateKey(pem.replace(/\\n/g, '\n'));
  if (key.asymmetricKeyType !== 'ec' || key.asymmetricKeyDetails?.namedCurve !== 'prime256v1') {
    console.error('THIX_RELEASE_SIGNING_KEY is no ECDSA P-256 key.');
    process.exit(66);
  }

  return key;
}

function option(args, name) {
  const index = args.indexOf(`--${name}`);
  return index >= 0 && index + 1 < args.length ? args[index + 1] : undefined;
}

function fail(message) {
  console.error(message);
  process.exit(65);
}

const [command, ...args] = process.argv.slice(2);
switch (command) {
  case 'new': {
    const { privateKey, publicKey } = crypto.generateKeyPairSync('ec', { namedCurve: 'prime256v1' });
    console.log('# The private key: the GitHub secret THIX_RELEASE_SIGNING_KEY of every private repository of a personal app.');
    console.log('# Keep it nowhere else (not on thixapps.de, not in MatCloud, not in this repository).');
    console.log(privateKey.export({ format: 'pem', type: 'pkcs8' }).trim());
    console.log();
    console.log('# The public key: this line goes into ReleaseSignature.Keys (src/ThixLauncher.Core/Infrastructure/ReleaseSignature.cs).');
    console.log(csharpLine(publicKey));
    break;
  }

  case 'public': {
    console.log(csharpLine(crypto.createPublicKey(privateKeyFromEnvironment())));
    break;
  }

  case 'sign': {
    const values = Object.fromEntries(['app', 'channel', 'version', 'platform', 'file', 'sha256'].map(name => [name, option(args, name)]));
    const missing = Object.entries(values).filter(([, value]) => !value).map(([name]) => `--${name}`);
    if (missing.length > 0) {
      console.error(`missing: ${missing.join(' ')}`);
      process.exit(64);
    }

    if (!/^[a-z0-9]{2,32}$/.test(values.app)) fail('--app: the id of the app (a-z, 0-9, 2 to 32 characters)');
    if (!CHANNELS.includes(values.channel)) fail(`--channel: one of ${CHANNELS.join(', ')}`);
    if (!PLATFORMS.includes(values.platform)) fail(`--platform: one of ${PLATFORMS.join(', ')}`);
    if (!/^[0-9a-f]{64}$/.test(values.sha256)) fail('--sha256: 64 hex characters, lower case');
    if (!/^[A-Za-z0-9._-]{1,199}$/.test(values.file) || values.file.includes('..') || !/\.(exe|zip|dmg)$/i.test(values.file)) {
      fail('--file: a file name without folders (.exe, .zip or .dmg)');
    }

    const key = privateKeyFromEnvironment();
    const signature = crypto.sign('sha256', statement(values.app, values.channel, values.version, values.platform, values.file, values.sha256),
      { key, dsaEncoding: 'ieee-p1363' });
    console.log(`signature=${base64url(signature)}`);
    console.log(`signatureKey=${thumbprint(crypto.createPublicKey(key).export({ format: 'jwk' }))}`);
    break;
  }

  default:
    console.error('usage: node tools/release-signing.js new | public | sign --app … --channel … --version … --platform … --file … --sha256 …');
    process.exit(64);
}
