const fs=require('fs'), {PNG}=require('pngjs');
const dat=JSON.parse(fs.readFileSync('Tests/particle-prefabs-result.json','utf8')), frames=[];
const dir=process.argv[2];
for (const [name,record] of Object.entries(dat.results)) for(const [state,s] of Object.entries(record)){
 const files=[0,1].map(i=>fs.readFileSync(dir+'/'+name.replaceAll(' ','').replace('Particles','Particle')+'_'+state+'_'+i+'.rgb'));
 if(!files[0].equals(files[1])) throw Error('Frame differs');
 const pixels=new Float32Array(files[0].buffer,files[0].byteOffset,files[0].length/4);
 for(let side=0;side<2;side++){
   let p=new PNG({width:512,height:512});
   for(let y=0;y<512;y++)for(let x=0;x<512;x++){
    const dst=4*(512*y+x),src=3*(512*(511-y)+x+512*512*side);
    for(let k=0;k<3;k++) p.data[dst+k]=Math.round(255*Math.min(1,Math.pow(Math.max(0,pixels[src+k]),1/2.2)));
    p.data[dst+3]=255;
   }
   const raw=PNG.sync.write(p);

   frames.push({name,state,side,ref:s.reference,trial:s.candidate,pic:'data:image/png;base64,'+raw.toString('base64')});
 }
}
const html=fs.readFileSync('Tests/particle-preview-template.html','utf8');
fs.writeFileSync('Teleology-0.8.0-compare.html',html.replace('FRAME_DATA',()=>JSON.stringify(frames)).replace('FIRST_FRAME',()=>frames[8].pic));
