import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {runInNewContext} from 'node:vm';

const html = readFileSync(new URL('play.html',import.meta.url),'utf8');
const rules = html.split('<script>')[1].split('// End of testable rules')[0];
const {chartFor,grade} = runInNewContext(rules+';({chartFor,grade})', {}, {timeout:500});
const assets = 'Unity/PulseLink/Assets/PulseLink/Resources/';
const read = file => JSON.parse(readFileSync(new URL(assets+file,import.meta.url),'utf8'));
const songs = read('DanceCatalog.json').tracks;
for(const [song,track] of songs.entries()){
  for(let difficulty=0;difficulty<3;difficulty++){
    test(track.id+' / '+difficulty+' matches Unity',()=>{
      const web=chartFor(song,difficulty);
      const unity=read('DanceCharts/'+track.id+'-'+difficulty+'.json');
      assert.equal(unity.notes.length,web.notes.length);
      assert.ok(Math.abs(web.duration-track.duration)<.00001);
      for(const [i,n] of unity.notes.entries()){
        const target=web.notes[i];
        for(const key of ['x','y','time']) assert.ok(Math.abs(target[key]-n[key])<.00001);
        assert.equal(grade(target,n.time,n.x,n.y),0);
        assert.equal(grade(target,n.time+.2,n.x,n.y),1);
        assert.equal(grade(target,n.time+.29,n.x,n.y),2);
        assert.equal(grade(target,n.time+.31,n.x,n.y),-1);
        assert.equal(grade(target,n.time,-n.y,n.x),-1);
        assert.equal(grade(target,n.time,-n.x,-n.y),-1);
        assert.equal(grade(target,n.time,0,0),-1);
      }
    });
  }
}
test('strict angle boundary',()=>{
  const n={x:1,y:0,time:3};
  for(const degrees of [0,25,40,45,89,89.9,90,91,180]){
    const a=degrees*Math.PI/180;
    const x=degrees===90?0:Math.cos(a);
    assert.equal(grade(n,3,x,Math.sin(a)),degrees<=25?0:degrees<=40?1:degrees<90?2:-1);
  }
});
