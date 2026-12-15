// Execute the actual bundled preview component's effect; no sensor or model inputs are synthesized.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const {execFileSync} = require('node:child_process');
const repo = path.resolve(__dirname, '../..');
const archive = process.argv[2] || path.join(repo, 'Assets/Plugins/Android/slimevr-android-runtime.aar');
const bundle = execFileSync('python', ['-c',
    'import sys,zipfile; z=zipfile.ZipFile(sys.argv[1]); n=next(n for n in z.namelist() if n.startswith("assets/web-gui/assets/index-") and n.endswith(".js")); sys.stdout.buffer.write(z.read(n))',
    archive], {encoding:'utf8', maxBuffer:16*1024*1024, windowsHide:true});
const match = /function (\w+)\(\{profileHeightCm:(\w+),onRecalibrate:/.exec(bundle);
assert.ok(match, 'Locate the bundled calibration preview component');
const component = bundle.slice(match.index, bundle.indexOf('function ', match.index + 9));
const hook = /const\{sendRPCPacket:\w+\}=(\w+)\(\)/.exec(component)[1];
const react = /(\w+)\.useEffect/.exec(component)[1];
const protocol = /new (\w+)\.ChangeSettingsRequestT/.exec(component)[1];
const jsx = /(\w+)\.jsxs/.exec(component)[1];
const ratio = /\/100\*(\w+)/.exec(component)[1];
function preview(height) {
    const sent = [];
    const context = new Proxy({
        [hook]: () => ({sendRPCPacket: (kind) => sent.push(kind)}),
        [react]: {useEffect: f => f()},
        [protocol]: new Proxy({RpcMessage: {
            ChangeSettingsRequest:'settings', SkeletonResetAllRequest:'reset-skeleton'
        }}, {get: (target,key) => target[key] || class {}}),
        [jsx]: {jsx: () => null, jsxs: () => null},
        [ratio]: .936,
        height
    }, {get: (target,key) => key in target ? target[key] : function(){}});
    vm.runInNewContext(`${component}; ${match[1]}({profileHeightCm:height});`, context);
    return sent;
}
assert.deepEqual(preview(170), ['settings','reset-skeleton'], 'Reproduce the old preview resetting completed calibration');
const native = fs.readFileSync(path.join(repo, 'Assets/Plugins/Android/StandingCalibrationActivity.java'),'utf8');
const shared = fs.readFileSync(path.join(repo, 'Assets/Plugins/Android/GuidedCalibrationActivity.java'),'utf8');
const page = fs.readFileSync(path.join(repo, 'Assets/Plugins/Android/CalibrationPage.java'),'utf8');
const between = fs.readFileSync(path.join(repo, 'Assets/Scripts/RhythmMode/BetweenActionCalibrationPanel.cs'),'utf8');
assert.match(page, /body\.image\(step\.illustration,/);
assert.match(native, /drawable\.cal_standing_b/);
assert.match(native.replace(/",\s*"/g, ''), /双臂伸直，向正前方平举/);
assert.match(between, /双臂伸直向前平举/);
assert.doesNotMatch(native + between, /(?:双臂|手臂)(?:向前)?弯曲/);
const resources = path.join(repo, 'Assets/Resources/BetweenActionCalibration');
const guides = ['StandGuide', 'ReachGuide'].map(name => {
    assert.ok(between.includes('"' + name + '"'));
    return fs.readFileSync(path.join(resources, name + '.png'));
});
assert.ok(guides[0].subarray(16,24).equals(guides[1].subarray(16,24)), 'Guide dimensions match');
assert.ok(!guides[0].equals(guides[1]), 'Each step has a distinct pose');
assert.ok(fs.readFileSync(path.join(resources, 'Bend.wav')).equals(
    fs.readFileSync(path.join(repo, 'Assets/Plugins/Android/TrackerBindings.androidlib/res/raw/standing_b.wav'))));
console.log('PASS: straight-arm reference, prompt and voice consistent across both panels.');
assert.doesNotMatch(native + shared, /INITIAL_ROUTE|EmbeddedSlimeVrActivity|quick-calibration/);
assert.match(native, /void begin[^{}]+\{\s*prepareProfile\(server, height\);/);
assert.equal(native.match(/prepareProfile\(/g).length, 2, 'One declaration and one call at entry');
assert.doesNotMatch(shared, /resetOffsets|prepareProfile|resetTrackers/);
assert.doesNotMatch(shared + page, /SupinePoseView|refreshSkeleton|readSkeleton|cal_skeleton|五点方向|完整骨架/);
assert.match(shared, /preview && !valid\(server\)/);
assert.match(page, /drawable\.cal_countdown_track/);
console.log('PASS: completion keeps calibration checks and countdown without displaying a skeleton.');
