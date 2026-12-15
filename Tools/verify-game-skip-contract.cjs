// Uses Unity's captured skip payloads and the doctor's real validator/display parser.
// No patient data is uploaded. Usage: node Tools/verify-game-skip-contract.cjs <doctor source> <evidence>
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {stripTypeScriptTypes}=require('node:module');
const doctor=path.resolve(process.argv[2]),evidence=path.resolve(process.argv[3]);
const {validateResult}=require(path.join(doctor,'local-server/backend/lib/prescription-v2-results.js'));
(async()=>{
 const code=stripTypeScriptTypes(fs.readFileSync(path.join(doctor,'src/renderer/src/utils/prescriptionResult.ts'),'utf8'),{mode:'strip'});
 const {resultStatusLabel}=await import('data:text/javascript;base64,'+Buffer.from(code).toString('base64'));
 const fixture=JSON.parse(fs.readFileSync(path.join(doctor,'src/renderer/src/api/fixtures/bilateral-skipped.json'),'utf8'));
 for(const start of [0,1,3]){
  const wire=JSON.parse(fs.readFileSync(path.join(evidence,`skip-${start}-legacy.json`),'utf8'));
  const rows=wire.actionResults.filter(r=>r.prescriptionItemId===101);
  const result=structuredClone(fixture),item=result.itemResults[0];
  item.modeResults=['coach','game'].map(mode=>{
   const part=rows.filter(r=>r.trainingMode===mode);
   assert.ok(part.length&&part.every(r=>r.prescriptionModeSkipped));
   const scored=part.filter(r=>r.scoreAvailable);
   if(mode==='game')assert.equal(scored.length,0,'Skip retained a game score');
   return {mode,status:'SKIPPED',completedReps:part.reduce((n,r)=>n+r.completedRepetitions,0),durationSeconds:part.reduce((n,r)=>n+r.durationSeconds,0),score:scored.length?scored.reduce((n,r)=>n+r.overallScore,0)/scored.length:null,source:'ar_measured'};
  });
  item.status='SKIPPED';result.completed=false;result.status='INTERRUPTED';
  result.durationSeconds=item.modeResults.reduce((n,m)=>n+m.durationSeconds,0);
  validateResult(result);
  assert.equal(item.modeResults[1].score,null);
  if(start===1)assert.ok(item.modeResults[1].durationSeconds>=20,'Skip reduced observed duration');
  assert.match(resultStatusLabel('SKIPPED'),/跳过/);
  fs.writeFileSync(path.join(evidence,`skip-${start}-doctor.json`),JSON.stringify(result,null,2));
 }
 console.log('PASS 3 actual Unity skip payloads -> native field mapping -> doctor validation and skipped label; score=null, observed duration retained. No network upload.');
})().catch(e=>{console.error(e);process.exitCode=1;});
