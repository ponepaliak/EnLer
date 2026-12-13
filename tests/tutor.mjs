// Run only via verify.mjs, on its temporary database with Qwen disabled.
import assert from "node:assert/strict";
import {setTimeout as wait} from "node:timers/promises";
const url=process.argv[2];
async function call(path,method="GET",body,status=200){
  const res=await fetch(url+"/api/"+path,{method,headers:{"Content-Type":"application/json"},body:JSON.stringify(body)});
  assert.equal(res.status,status,path);
  if(res.ok && status!==204)return res.json();
}
const initial=await call("ai/settings");
assert.equal(initial.allowed,false);
assert.equal(initial.model,"qwen/qwen4-35b-a3b");
const prefs={enabled:true,temperature:0.45,timeout:55};
await call("ai/settings","PUT",{...prefs,temperature:3},400);
await call("ai/settings","PUT",{...prefs,timeout:4},400);
await call("ai/settings","PUT",prefs);
await call("ai/test","POST",{},503);
await call("ai/lookup","POST",{term:"test"},503);
const series={level:2,groups:[1],limit:2,difficulty:"B2"};
await call("exercises/prepare","POST",{...series,difficulty:"X1"},400);
await call("exercises/prepare","POST",series);
for(let i=0;i<100;i++){
 const state=await call("exercises/preparation/2");
 if(!state.running)break;
 await wait(50);
}
const items=(await call("exercises")).filter(x=>x.level===2&&!x.result);
assert.equal(items.length,2);
assert.ok(items.every(x=>!x.generated));
const path="exercises/"+items[0].id;
await call(path,"POST",{answer:items[0].options[0]});
await call(path+"/assess","POST",{},503);
await call(path+"/dispute","POST",{},400);
await call("exercises/pending/2","DELETE",undefined,204);
console.log("Verified local-only settings, validation, offline assessment and background fallback.");
