"""Compare the merged archive to the original 5IMU LFS object, including all model bytes."""
import hashlib
from pathlib import Path
import sys
import tarfile
from hospital_sync import instrument_run


def files(archive):
    result = {}
    with tarfile.open(archive, 'r|gz') as source:
        for member in source:
            if not member.isfile():
                continue
            name = member.name.removeprefix('./')
            content = source.extractfile(member)
            digest = hashlib.sha256()
            data = None
            if name.endswith('/runtime/python/production/run.py'):
                data = content.read()
                digest.update(data)
            else:
                while chunk := content.read(1024 * 1024):
                    digest.update(chunk)
            result[name] = (digest.hexdigest(), data)
    return result


original, merged = map(files, sys.argv[1:3])
assert merged.keys() - original.keys() == {'hospital_sync.py'}
assert not original.keys() - merged.keys()
changed = {name for name in original if original[name][0] != merged[name][0]}
run = next(name for name in changed if name.endswith('/runtime/python/production/run.py'))
assert changed == {run, 'model_pose_runtime.py'}, changed
assert merged[run][1].decode() == instrument_run(original[run][1].decode())
tools = Path(__file__).resolve().parent
for name, source in [('hospital_sync.py', 'hospital_sync.py'), ('model_pose_runtime.py', 'v7_model_runtime.py')]:
    assert merged[name][0] == hashlib.sha256((tools / source).read_bytes()).hexdigest()
print(f'PASS: {len(original) - 2} original files unchanged; calibration algorithm untouched; integration files match source')
