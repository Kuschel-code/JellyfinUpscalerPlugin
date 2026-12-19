# Native AI service

Run the AI service as the same ordinary user every time. Keep the unpacked project or checkout in place. The launcher loads its application and web interface from this directory. The Jellyfin plugin is installed separately.

## Choose a runtime

Use 64-bit CPython with `venv` and pip. Python 3.12 is the reference version. The launcher accepts Python 3.11 and later if compatible binary wheels exist. Installation needs access to PyPI. Run the following commands from `docker-ai-service`.

| System | Installation command | Start command |
| --- | --- | --- |
| Linux CPU | `bash install-native-linux.sh` | `python3 -I native_launcher.py` |
| macOS, automatic | `bash install-native-macos.sh` | `python3 -I native_launcher.py` |
| macOS CPU | `bash install-native-macos.sh --backend cpu` | `python3 -I native_launcher.py` |
| Windows CPU, PowerShell | `.\install-native-windows.ps1` | `python -I native_launcher.py` |
| Windows x64 DirectML, PowerShell | `.\install-native-windows.ps1 -Backend directml` | `python -I native_launcher.py` |

On Apple Silicon, use native arm64 Python to select CoreML. Intel or translated x64 Python selects CPU. Use `--backend coreml` to reject a translated interpreter. Windows DirectML requires a DirectX 12 device, a working driver and the Microsoft Visual C++ x64 runtime. If local PowerShell policy prevents running scripts, the equivalent command is `python -I native_launcher.py install --backend directml`. Replace `directml` with `cpu` for CPU use.

For a specific interpreter, set `PYTHON=/absolute/path/to/python3.12` before the shell command or pass `-Python 'C:\path to\python.exe'` in PowerShell. Use that interpreter when starting the launcher. Each backend and Python minor version has its own virtual environment. The installer checks wheel compatibility, package dependencies and provider availability before selecting the runtime.

## Connect Jellyfin

1. Start the service. It listens only on `127.0.0.1:5000`. Add `--port 5050` to the start command if port 5000 is in use, including by AirPlay Receiver on macOS.
2. Open the private `config/api-token` file at the location printed by the installer. Copy the single line into **Settings → Docker AI Service → AI Service API Token** in the plugin. Keep the file and token out of public reports.
3. Enter `http://127.0.0.1:5000` as the **AI Service URL**, adjust the port if necessary and choose **Save Settings**. This assumes Jellyfin and the service share a network namespace. A separate container or remote Jellyfin server needs a protected connection to this loopback service.
4. Choose **Test Connection**. Load a compatible ONNX model and use **Dashboard → Setup wizard & GPU repair**. Check the active provider and inference result. An installed provider alone cannot confirm hardware acceleration. OpenCV models follow a separate processing path.

Use `--check` with the start command to verify local imports and provider registration without opening a listening socket. The launcher starts in the foreground. Stop it with Ctrl+C. Installation does not register a system service or download models.

## Data and upgrades

| System | Default private directory |
| --- | --- |
| Windows | `%LOCALAPPDATA%\JellyfinUpscaler` |
| macOS | `~/Library/Application Support/JellyfinUpscaler` |
| Linux | `$XDG_DATA_HOME/JellyfinUpscaler` or `~/.local/share/JellyfinUpscaler` |

Set `JELLYFIN_UPSCALER_DATA_DIR` to an absolute, user-controlled parent directory to relocate the entire installation. Set it consistently for installation and startup. The launcher always adds the `JellyfinUpscaler` subdirectory. It restricts access using the local account ACL on Windows or private directory and file modes on Unix. Use a local filesystem with permission support.

Stop the service before rerunning an installer or switching runtimes. Reruns preserve the bootstrap token, managed tokens, models and cache. Back up `config` before moving to another account. The launcher reads the bootstrap token from its private file even when the shell exports an old `API_TOKEN`. An invalid token file causes startup to fail. Restore the original from a private backup or move the invalid file aside, rerun the installer and update Jellyfin with the new token.

The installers leave previous checkout-local environments and model folders untouched. To migrate an existing setup, stop it first, copy trusted model files into the new `models` directory and configure Jellyfin with the new token. If wheel resolution fails, check your Python version, OS and architecture before retrying with the CPU backend.
