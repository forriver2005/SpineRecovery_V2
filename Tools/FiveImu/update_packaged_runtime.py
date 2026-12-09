"""Update integration-only runtime files in an existing LFS archive, without rebuilding the model."""
from io import BytesIO
from pathlib import Path
import sys
import tarfile
from hospital_sync import instrument_run


def update(archive):
    temporary = archive.with_suffix('.integration.tmp')
    tools = Path(__file__).resolve().parent
    replacements = {'model_pose_runtime.py': tools / 'v7_model_runtime.py', 'hospital_sync.py': tools / 'hospital_sync.py'}
    patched = 0
    with tarfile.open(archive, 'r|gz') as source, tarfile.open(temporary, 'w:gz', compresslevel=3) as target:
        for entry in source:
            name = entry.name.removeprefix('./')
            if name in replacements:
                continue
            stream = source.extractfile(entry) if entry.isfile() else None
            if name.endswith('/runtime/python/production/run.py'):
                data = instrument_run(stream.read().decode('utf-8')).encode('utf-8')
                entry.size = len(data)
                stream = BytesIO(data)
                patched += 1
            target.addfile(entry, stream)
        if patched != 1:
            raise ValueError('Expected exactly one original V7 runtime')
        for name, file in replacements.items():
            target.add(file, name)
    temporary.replace(archive)


if __name__ == '__main__':
    update(Path(sys.argv[1]))
