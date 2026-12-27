const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');

const directory=path.join(__dirname,'../../src/windows/ui/home/logos');
const ids=Array.from({length:51},(_,i)=>i+23);
const tones=['dark','light'];
const read=(id,tone)=>fs.readFileSync(path.join(directory,id+'-'+tone+'.svg'),'utf8').replaceAll('\r\n','\n');

test('The picker ships only logo 23 and 50 new lettering options for both themes',()=>{
 const files=fs.readdirSync(directory).filter(file=>file.endsWith('.svg')).sort();
 assert.deepEqual(files,ids.flatMap(id=>tones.map(tone=>id+'-'+tone+'.svg')));
});

for(const tone of tones)test(tone+' lettering preserves the ruled paper, margin and waveform of logo 23',()=>{
 const original=read(23,tone).split('<image')[0];
 const designs=new Set();
 for(const id of ids.slice(1)){
  const svg=read(id,tone);
  assert.equal(svg.split('<image')[0],original,'Unexpected changes to artwork in '+id);
  const image=svg.match(/<image x="([\d.]+)" y="([\d.]+)" width="([\d.]+)" height="([\d.]+)"[^>]*href="data:image\/webp;base64,([^"]+)"/);
  assert.ok(image,'Missing lettering in '+id);
  const [x,y,width,height]=image.slice(1,5).map(Number);
  assert.ok(x>945&&x+width<=3404.38&&y>=286+7.5&&y+height<=754-7.5,'Lettering outside the blue lines in '+id);
  const asset=Buffer.from(image[5],'base64');
  assert.equal(asset.toString('ascii',8,16),'WEBPVP8X');
  assert.ok(asset[20]&0x10,'Missing transparency in '+id);
  designs.add(image[5]);
 }
 assert.equal(designs.size,50);
});
