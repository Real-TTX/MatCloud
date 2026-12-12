#!/usr/bin/env node
// Copies what MatCloud's task module (MatDo in the browser, app id "do") shares with ThixDo: the quick add parser (a copy of MatDo's
// QuickAddParser, Recurrence and Dates, with ThixDo's Texts), the records of the format (Models/Tasks.cs) and the rules of tasks (check-off, reopen,
// the merge per field: Business/TaskRules.cs). MatCloud writes the same items as ThixDo and MatDo for iPhone, with the same code:
//   node tools/thixdo-copy.js [<folder of the ThixDo repository>] [--dry]      (default ../ThixDo)
// It writes the files into src/Apps/MatCloud.Apps.Do/ThixDo/ with the first line
//   // ThixDo.Core – a copy from ThixDo, do not edit here
// and thixdo.version next to them (the commit of ThixDo, then the SHA-256 of each file as copied, like sha256sum); MatCloud's tests hold the copy
// to it. The copy needs two small stand-ins in the module (ThixDo.Core.Files.LibraryFiles.Options and LibraryLayout.FormatVersion: ThixDoStandIns.cs).
// The parser is MatDo's: change it in MatDo, ThixDo and the iPhone app together, then copy it here again.
// Exit code: 0 copied, 66 the folder is not ThixDo.
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const { execFileSync } = require('child_process');

const args = process.argv.slice(2);
const dry = args.includes('--dry');
const source = path.resolve(args.find(a => !a.startsWith('--')) ?? path.join(__dirname, '..', '..', 'ThixDo'));
const core = path.join(source, 'src', 'ThixDo.Core');
if (!fs.existsSync(path.join(core, 'ThixDo.Core.csproj'))) { console.error(`${source} is not the ThixDo repository (no src/ThixDo.Core).`); process.exit(66); }

const LF = String.fromCharCode(10);
const header = '// ThixDo.Core – a copy from ThixDo, do not edit here';
const destination = path.join(__dirname, '..', 'src', 'Apps', 'MatCloud.Apps.Do', 'ThixDo');
const sha = text => crypto.createHash('sha256').update(text, 'utf8').digest('hex');
let commit = 'unknown';
try { commit = execFileSync('git', ['-C', source, 'rev-parse', '--short', 'HEAD'], { encoding: 'utf8' }).trim(); } catch { /* not a checkout */ }

const files = fs.readdirSync(path.join(core, 'Parsing')).filter(f => f.endsWith('.cs')).sort().map(f => 'Parsing/' + f)
  .concat(['Models/Tasks.cs', 'Business/TaskRules.cs']);
const manifest = [`ThixDo.Core – a copy from ThixDo ${commit} (tools/thixdo-copy.js)`];
if (!dry && fs.existsSync(destination)) {
  for (const sub of ['Parsing', 'Models', 'Business']) { fs.rmSync(path.join(destination, sub), { recursive: true, force: true }); }
}
for (const file of files) {
  const text = header + LF + fs.readFileSync(path.join(core, file), 'utf8').split(String.fromCharCode(13) + LF).join(LF);
  manifest.push(`${sha(text)}  ${file}`);
  if (!dry) {
    fs.mkdirSync(path.dirname(path.join(destination, file)), { recursive: true });
    fs.writeFileSync(path.join(destination, file), text);
  }
  console.log(`${dry ? 'would copy' : 'copied'}  ThixDo/${file}`);
}
if (!dry) { fs.writeFileSync(path.join(destination, 'thixdo.version'), manifest.join(LF) + LF); }
