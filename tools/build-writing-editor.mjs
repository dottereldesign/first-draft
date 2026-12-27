import {build} from 'esbuild';
import {readFile,writeFile} from 'node:fs/promises';
import {dirname,resolve} from 'node:path';
import {fileURLToPath} from 'node:url';

const root=resolve(dirname(fileURLToPath(import.meta.url)),'..');
await build({entryPoints:[resolve(root,'src/windows/ui','writing-editor-source.js')],outfile:resolve(root,'src/windows/ui','writing-editor.js'),bundle:true,format:'iife',platform:'browser',target:['chrome120'],minify:true,legalComments:'eof'});

const packages=['@codemirror/commands','@codemirror/language','@codemirror/state','@codemirror/view','@lezer/common','@lezer/highlight','@lezer/lr','@marijn/find-cluster-break','crelt','style-mod','w3c-keyname'];
const notices=['First Draft structured writing editor — third-party notices',''];
for(const name of packages){const folder=resolve(root,'node_modules',...name.split('/')),manifest=JSON.parse(await readFile(resolve(folder,'package.json'),'utf8')),license=await readFile(resolve(folder,'LICENSE'),'utf8');notices.push(`${name} ${manifest.version}`,license.trim(),'');}
await writeFile(resolve(root,'src/windows/assets','WritingEditor-THIRD-PARTY-NOTICES.txt'),notices.join('\n'),'utf8');
