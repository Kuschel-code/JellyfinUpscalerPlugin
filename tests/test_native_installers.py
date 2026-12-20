"""Offline by default. NATIVE_INSTALL_TEST=1 also installs and starts the platform build."""
import importlib.util
import json
import os
from pathlib import Path
import platform
import shutil
import socket
import stat
import subprocess
import sys
import tempfile
import time
import unittest
from unittest.mock import patch
from urllib import error, request

SERVICE = Path(__file__).resolve().parents[1] / "docker-ai-service"
LAUNCHER = SERVICE / "native_launcher.py"
spec = importlib.util.spec_from_file_location("native_launcher", LAUNCHER)
native = importlib.util.module_from_spec(spec)
spec.loader.exec_module(native)


class NativeTests(unittest.TestCase):
    def test_platform_guards_and_provider_selection(self):
        for system, arch, default, gpu in [
            ("linux", "x86_64", "cpu", None),
            ("darwin", "arm64", "coreml", "coreml"),
            ("darwin", "x86_64", "cpu", None),
            ("win32", "AMD64", "cpu", "directml"),
        ]:
            with patch.object(sys, "platform", system), patch.object(platform, "machine", return_value=arch):
                self.assertEqual(native.backend_for(None), default)
                self.assertEqual(native.backend_for("cpu"), "cpu")
                for backend in ("directml", "coreml"):
                    if gpu == backend:
                        self.assertEqual(native.backend_for(backend), backend)
                    else:
                        with self.assertRaises(ValueError):
                            native.backend_for(backend)

    def test_environment_overrides_insecure_or_docker_defaults(self):
        root = Path.cwd() / "App Data"
        with patch.dict(os.environ, {"API_TOKEN": "disable", "STATIC_DIR": "/app/static", "USE_GPU": "false"}):
            for backend, provider in [("cpu", "CPU"), ("directml", "Dml"), ("coreml", "CoreML")]:
                env = native.environment(root, backend, "private")
                self.assertEqual(env["API_TOKEN"], "private")
                self.assertEqual(env["USE_GPU"], "false" if backend == "cpu" else "true")
                self.assertEqual(env["ONNX_PROVIDERS"].split(",")[0], provider + "ExecutionProvider")
                self.assertEqual(Path(env["STATIC_DIR"]), SERVICE / "static")
                for key in ("config", "cache", "models"):
                    self.assertEqual(Path(env[key.upper() + "_DIR"]), root / key)

    def test_native_version_from_release_metadata_or_explicit_build(self):
        with tempfile.TemporaryDirectory() as temp, patch.dict(os.environ, {}, clear=True):
            root = Path(temp)
            with patch.object(native, "SERVICE", root / "docker-ai-service"):
                def version():
                    return native.environment(root, "cpu", "test").get("APP_VERSION")

                for contents in ("", "[]", '{"version": "bad"}', '{"version": 42}'):
                    (root / "meta.json").write_text(contents)
                    self.assertEqual(version(), "0.0.0-dev")
                (root / "meta.json").write_text('{"version":"1.8.3.41"}')
                self.assertEqual(version(), "1.8.3.41")
                os.environ["APP_VERSION"] = "build-5"
                self.assertEqual(version(), "build-5")

    def test_bootstrap_is_private_and_never_resets_existing_credentials(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / "test app"
            token = native.prepare(root, True)
            self.assertRegex(token, r"^[a-f0-9]{64}$")
            token_file = root / "config" / "api-token"
            if os.name != "nt":
                self.assertEqual(stat.S_IMODE(root.stat().st_mode), 0o700)
                self.assertEqual(stat.S_IMODE(token_file.stat().st_mode), 0o600)
            else:
                subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", """
                    $ErrorActionPreference = "Stop"
                    $acl = [System.IO.File]::GetAccessControl($env:TEST_FILE)
                    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
                    $rules = $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
                    if (!$acl.AreAccessRulesProtected -or $rules.Count -ne 1 -or
                        $rules[0].IdentityReference.Value -ne $sid.Value) { exit 1 }
                """], env=dict(os.environ, TEST_FILE=str(token_file)), check=True)
            self.assertEqual(native.prepare(root, True), token)
            token_file.write_text("disable")
            with self.assertRaises(ValueError):
                native.prepare(root, True)
            self.assertEqual(token_file.read_text(), "disable")

    @unittest.skipIf(os.name == "nt", "Creating symlinks can require privileges on Windows")
    def test_symlink_does_not_change_permissions_or_contents(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / "app"
            (root / "config").mkdir(parents=True)
            target = Path(temp) / "unrelated"
            target.write_text("untouched")
            target.chmod(0o644)
            (root / "config" / "api-token").symlink_to(target)
            with self.assertRaises(ValueError):
                native.prepare(root, True)
            self.assertEqual(target.read_text(), "untouched")
            self.assertEqual(stat.S_IMODE(target.stat().st_mode), 0o644)

    @unittest.skipUnless(os.environ.get("NATIVE_INSTALL_TEST") == "1", "enable native dependency install")
    def test_platform_installer_and_authenticated_local_startup(self):
        with tempfile.TemporaryDirectory(prefix="native test ") as temp:
            base = Path(temp)
            root = base / "JellyfinUpscaler"
            env = dict(os.environ, JELLYFIN_UPSCALER_DATA_DIR=temp, PYTHON=sys.executable,
                       API_TOKEN="disable", DEFAULT_MODEL="", PIP_DISABLE_PIP_VERSION_CHECK="1")
            env.pop("APP_VERSION", None)
            if os.name == "nt":
                backend = "directml"
                command = [shutil.which("pwsh") or "powershell.exe", "-NoProfile", "-NonInteractive",
                           "-File", SERVICE / "install-native-windows.ps1", "-Python", sys.executable,
                           "-Backend", backend]
            else:
                platform_name = "macos" if sys.platform == "darwin" else "linux"
                backend = native.backend_for(None)
                command = ["bash", SERVICE / f"install-native-{platform_name}.sh"]

            def execute(args):
                proc = subprocess.run(args, cwd=base, env=env, text=True, capture_output=True, timeout=480)
                if proc.returncode:
                    self.fail((proc.stdout + proc.stderr)[-3000:])
                return proc.stdout + proc.stderr

            output = execute(command)
            token_file = root / "config" / "api-token"
            token = token_file.read_text().strip()
            self.assertTrue(token not in output)
            self.assertEqual((root / "backend").read_text(), backend)
            saved = root / "models" / "keep.txt"
            saved.write_text("preserved")
            self.assertTrue(token not in execute(command))
            self.assertTrue(token == token_file.read_text().strip())
            self.assertEqual(saved.read_text(), "preserved")
            self.assertIn(f"Native check passed ({backend})", execute([sys.executable, "-I", LAUNCHER, "--check"]))

            with socket.socket() as sock:
                sock.bind(("127.0.0.1", 0))
                port = sock.getsockname()[1]
            venv = root / f"venv-{backend}-{sys.version_info.major}.{sys.version_info.minor}"
            python = venv / ("Scripts/python.exe" if os.name == "nt" else "bin/python")
            proc = subprocess.Popen([python, "-I", LAUNCHER, "--port", str(port)], cwd=base, env=env,
                                    stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
            try:
                url = f"http://127.0.0.1:{port}"
                client = request.build_opener(request.ProxyHandler({}))
                deadline = time.monotonic() + 70
                while time.monotonic() < deadline:
                    if proc.poll() is not None:
                        self.fail(proc.stdout.read()[-2000:])
                    try:
                        with client.open(url + "/health", timeout=2) as response:
                            self.assertEqual(json.load(response)["status"], "healthy")
                        break
                    except (error.URLError, TimeoutError):
                        time.sleep(0.3)
                else:
                    self.fail("Local service startup timed out")
                with client.open(url + "/status", timeout=5) as response:
                    expected = json.loads((SERVICE.parent / "meta.json").read_text(encoding="utf-8"))
                    self.assertEqual(json.load(response)["version"], expected["version"])
                with self.assertRaises(error.HTTPError) as denied:
                    client.open(url + "/auth/tokens", timeout=5)
                self.assertIn(denied.exception.code, (401, 403))
                denied.exception.close()
                auth = request.Request(url + "/auth/tokens", headers={"X-Api-Token": token})
                with client.open(auth, timeout=5) as response:
                    self.assertTrue(json.load(response)["bootstrap_env"])
            finally:
                if os.name == "nt":
                    subprocess.run(["taskkill", "/PID", str(proc.pid), "/T", "/F"], capture_output=True)
                else:
                    proc.terminate()
                output, _ = proc.communicate(timeout=15)
                self.assertTrue(token not in output)


if __name__ == "__main__":
    unittest.main()
