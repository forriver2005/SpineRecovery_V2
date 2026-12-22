"""Regression test for in-place Android runtime upgrades."""
import importlib.util
from io import BytesIO
from pathlib import Path
import tarfile
from tempfile import TemporaryDirectory
import unittest

from package_runtime import add_bytes


class RuntimeUpgradeTest(unittest.TestCase):
    def test_equal_length_model_change_invalidates_bytecode(self):
        def unpack(root, model):
            buf = BytesIO()
            with tarfile.open(fileobj=buf, mode="w") as tar:
                add_bytes(tar, "backend.py", f'MODEL = "{model}"'.encode())
            buf.seek(0)
            with tarfile.open(fileobj=buf, mode="r") as tar:
                tar.extract("backend.py", root, filter="data")
                return tar.getmember("backend.py").mtime

        with TemporaryDirectory() as root:
            spec = importlib.util.spec_from_file_location("backend", Path(root) / "backend.py")

            def read_model():
                module = importlib.util.module_from_spec(spec)
                spec.loader.exec_module(module)
                return module.MODEL

            old = unpack(root, "previous_1m")
            self.assertEqual(read_model(), "previous_1m")
            new = unpack(root, "expert36_1m")
            self.assertNotEqual(new, 0)
            self.assertNotEqual(new, old)
            self.assertEqual(read_model(), "expert36_1m")
            self.assertEqual(unpack(root, "expert36_1m"), new)


if __name__ == "__main__":
    unittest.main()
