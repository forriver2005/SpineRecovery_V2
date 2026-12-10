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
const route = /INITIAL_ROUTE",\s*"([^"]+)"/.exec(native)[1];
const height = Number(new URL(route, 'https://slimevr.gui').searchParams.get('profileHeightCm'));
for (let mount = 0; mount < 3; mount++)
    assert.deepEqual(preview(height), [], 'Opening or remounting the new preview must not reset calibration');
console.log('PASS: reproduced old preview reset; new route previews and remounts without settings/reset RPCs.');
