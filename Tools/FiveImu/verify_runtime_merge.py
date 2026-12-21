"""Check live sources against the checkout and model/ARM64 dependencies against an earlier APK asset."""
import hashlib
import sys
import tarfile

from package_v7_runtime import CHECKPOINT, EXPERT_CHECKPOINT, EXPERT_SOURCE, mobile_sources


def digest(data):
    return hashlib.sha256(data).digest()


def files(archive):
    result = {}
    with tarfile.open(archive, "r|gz") as source:
        for member in source:
            if not member.isfile():
                continue
            name = member.name.removeprefix("./")
            assert name not in result, f"Duplicate archive entry: {name}"
            content = source.extractfile(member)
            if name.endswith(".py") and "/runtime/python/production/" not in name:
                # Git may check out the model adapter and generated bindings with CRLF.
                result[name] = digest(content.read().replace(b"\r\n", b"\n"))
            else:
                result[name] = hashlib.file_digest(content, "sha256").digest()
    return result


def verify(original, merged):
    root, = [name.split("/")[0] for name in merged if name.endswith("/" + CHECKPOINT)]
    expected = {name: digest(data.replace(b"\r\n", b"\n") if "/" not in name else data)
                for name, data in mobile_sources(root)}
    expected[root + "/" + EXPERT_CHECKPOINT] = digest(EXPERT_SOURCE.read_bytes())
    for name, sha in expected.items():
        assert merged.get(name) == sha, f"Missing or stale mobile source: {name}"
    for suffix in ("model-runtime-args.txt", root + "/" + CHECKPOINT,
                   root + "/runtime/python/mobileposer/smpl/basicmodel_m.pkl", "python/bin/python3.11"):
        assert suffix in merged, suffix
    for name in original.keys() | merged.keys():
        if name in expected or name in (root + "/START.txt", root + "/手机端接入说明.txt"):
            continue
        if "/runtime/python/production/" in name:
            assert name not in merged, f"Obsolete runtime file: {name}"
            continue
        assert original.get(name) == merged.get(name), f"Unexpected dependency change: {name}"
    print(f"PASS: {len(expected)} live sources match. ARM64 dependencies, flags and weights preserved.")


if __name__ == "__main__":
    verify(files(sys.argv[1]), files(sys.argv[2]))
