// Run: node tools/verify-doctor-score-contract.cjs <MetaSpineDoctor checkout> <Unity score-delivery output> [expected mode count]
// Uses the doctor's actual backend validator and frontend parsers. Does not upload data.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { stripTypeScriptTypes } = require('node:module');
const doctor = path.resolve(process.argv[2]);
const evidence = path.resolve(process.argv[3]);
const { validateResult } = require(path.join(doctor, 'local-server/backend/lib/prescription-v2-results.js'));
const ts = file => stripTypeScriptTypes(fs.readFileSync(path.join(doctor, file), 'utf8'), { mode: 'strip' });
async function main() {
  const prescription = 'data:text/javascript;base64,' + Buffer.from(ts('src/renderer/src/utils/prescriptionResult.ts')).toString('base64');
  const parserCode = ts('src/renderer/src/utils/resultPayload.ts').replace(/from ['"]\.\/prescriptionResult['"]/, `from ${JSON.stringify(prescription)}`);
  const { parseResultJson } = await import('data:text/javascript;base64,' + Buffer.from(parserCode).toString('base64'));
  const fixture = JSON.parse(fs.readFileSync(path.join(doctor, 'src/renderer/src/api/fixtures/bilateral-skipped.json'), 'utf8'));
  const results = [];
  for (const name of fs.readdirSync(evidence).filter(n => n.endsWith('-mode.json'))) {
    const mode = JSON.parse(fs.readFileSync(path.join(evidence, name), 'utf8'));
    const result = structuredClone(fixture);
    const item = result.itemResults[0];
    item.modeResults[1] = mode;
    item.status = mode.status === 'COMPLETED' ? 'COMPLETED' : 'INTERRUPTED';
    result.completed = item.status === 'COMPLETED';
    result.status = result.completed ? 'COMPLETED' : 'INTERRUPTED';
    result.durationSeconds = item.modeResults.reduce((n, m) => n + m.durationSeconds, 0);
    validateResult(result);
    const parsed = parseResultJson(JSON.stringify(result), {
      sessionId: result.sessionId, userId: result.userId, completed: result.completed ? 1 : 0,
      prescriptionItems: [{ id: item.itemId, position: 0, actionName: '隔离评分合同测试' }]
    });
    assert.ok(parsed, `${name}: doctor rejected Unity score`);
    assert.deepEqual(parsed.itemResults[0].modeResults[1], mode, `${name}: doctor changed Unity result`);
    if (/missing|preview/.test(name)) assert.equal(mode.score, null);
    if (/stationary/.test(name)) assert.equal(mode.score, 40);
    const legacyFile = path.join(evidence, name.replace('-mode.json', '-legacy.json'));
    if (fs.existsSync(legacyFile)) {
      // Mapping in NativeAndroid/mobileData/.../UnifiedPrescriptionV2.kt::result:
      // identify by (prescriptionItemId, trainingMode), never by list position or average.
      const wire = JSON.parse(fs.readFileSync(legacyFile, 'utf8'));
      const row = wire.actionResults.find(r => r.prescriptionItemId === item.itemId && r.trainingMode === 'game');
      if(mode.source === 'not_started') {
        assert.equal(row, undefined, 'Preview must not become an interrupted measured mode');
      } else {
      assert.ok(row, `${name}: missing prescription identity for native V2 bridge`);
      const nativeMode = {
        mode: 'game',
        status: row.prescriptionModeCompleted && row.completedRepetitions > 0 ? 'COMPLETED' : 'INTERRUPTED',
        completedReps: row.completedRepetitions,
        durationSeconds: row.durationSeconds,
        score: row.scoreAvailable ? row.overallScore : null,
        source: 'ar_measured'
      };
      assert.deepEqual(nativeMode, mode, `${name}: native bridge fields diverge from final snapshot`);
      if(wire.gameResults.length) assert.equal(wire.gameResults[0].score, nativeMode.score);
      else assert.equal(nativeMode.score, null);
      }
    }
    results.push({ name, score: mode.score, status: mode.status, backend: 'accepted', doctorDisplay: parsed.itemResults[0].modeResults[1].score });
  }
  const expected = process.argv[4] === undefined ? 19 : Number(process.argv[4]);
  assert.ok(Number.isInteger(expected) && expected >= 1, 'Expected mode count must be a positive integer');
  assert.equal(results.length, expected, 'Expected all games and missing/preview/zero cases');
  const template = structuredClone(fixture);
  template.itemResults[0].modeResults[1].score = 101;
  assert.throws(() => validateResult(template));
  template.itemResults[0].modeResults[1].score = 90;
  template.itemResults[0].modeResults[1].scoreMappingVersion = 'unexpected';
  assert.throws(() => validateResult(template), 'V2 must not add unsupported fields');
  fs.writeFileSync(path.join(evidence, 'doctor-contract.json'), JSON.stringify({ fixtureOnly: true, networkSent: false, results }, null, 2));
  console.log(`PASS ${results.length} Unity exports -> actual doctor backend validation -> actual doctor display parser; native V1-to-V2 field mapping, nullable and range checks passed.`);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
