// Entry point of the website at the dev.mopboss513 site root: the ASP.NET Core Module starts `node mopboss-start.js`.
// Loads the server's runtime settings (C:\MopBoss-Dev\config\web.runtime.env, named by web.config),
// then starts the Next.js standalone server on the loopback port IIS assigned (ASPNETCORE_PORT).
// Fails closed: without the settings file or the IIS port the site does not start.
'use strict';
const fs = require('fs');

const file = process.env.MOPBOSS_WEB_ENV_FILE;
if (!file) throw new Error('MOPBOSS_WEB_ENV_FILE is not set (see web.config).');
for (const raw of fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '').split(/\r?\n/)) {
  const line = raw.trim();
  if (!line || line.startsWith('#')) continue;
  const i = line.indexOf('=');
  if (i < 1) throw new Error(`${file}: a line has no KEY=VALUE.`);
  const key = line.slice(0, i).trim();
  if (key === 'PORT' || key === 'HOSTNAME') continue; // IIS decides where the server listens.
  process.env[key] = line.slice(i + 1).trim();
}

const port = process.env.ASPNETCORE_PORT;
if (!port) throw new Error('ASPNETCORE_PORT is not set: this site is started by IIS.');
process.env.PORT = port;
process.env.HOSTNAME = '127.0.0.1';
process.env.NODE_ENV = 'production';

require('./server.js');
