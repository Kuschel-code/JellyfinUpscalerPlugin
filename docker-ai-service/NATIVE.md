# Run the AI service without Docker

The same service, started as an ordinary program. Nothing is installed system-wide and no administrator rights are needed. Good for Windows with any DirectX 12 graphics card, for Apple Silicon (Docker on a Mac cannot use the GPU) and for trying things out. On Linux it calculates on the CPU; for a GPU there, use [Docker](README.md).

You need 64-bit Python 3.11 or newer (3.12 is the tested version) and this repository as a folder that stays where it is: [download the ZIP](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/archive/refs/heads/main.zip) or clone it. Run the commands in its `docker-ai-service` folder.

| System | Install | Start |
| --- | --- | --- |
| Windows, graphics card (DirectML) | `.\install-native-windows.ps1 -Backend directml` | `python -I native_launcher.py` |
| Windows, CPU | `.\install-native-windows.ps1` | `python -I native_launcher.py` |
| macOS | `bash install-native-macos.sh` | `python3 -I native_launcher.py` |
| Linux, CPU | `bash install-native-linux.sh` | `python3 -I native_launcher.py` |

- On Apple Silicon the installer picks CoreML if Python itself is the arm64 version.
- DirectML needs a current graphics driver and the Microsoft Visual C++ x64 runtime.
- If Windows refuses to run scripts, `python -I native_launcher.py install --backend directml` does the same.
- For a particular Python, set `PYTHON=/path/to/python3.12` before the shell command or add `-Python 'C:\path\python.exe'` in PowerShell, and start the launcher with that Python.

## Connect Jellyfin

1. Start the service and leave the window open. It listens on `127.0.0.1:5000`, so only programs on this computer can reach it. If the port is taken (AirPlay on a Mac uses it), add `--port 5050`.
2. The installer prints where it saved the token (`config/api-token`). Copy that line into **Settings**, **AI Service API Token** of the plugin.
3. Enter `http://127.0.0.1:5000` as **AI Service URL**, save, and press **Test Connection**.
4. Open **Dashboard**, **Setup check**. It shows whether the graphics card really calculates.

A Jellyfin in a container or on another computer cannot reach this address. Use the Docker image next to it in that case.

## Data and updates

| System | Folder |
| --- | --- |
| Windows | `%LOCALAPPDATA%\JellyfinUpscaler` |
| macOS | `~/Library/Application Support/JellyfinUpscaler` |
| Linux | `~/.local/share/JellyfinUpscaler` (or below `$XDG_DATA_HOME`) |

Only your account can read it. `JELLYFIN_UPSCALER_DATA_DIR` moves it; set it for installation and start alike.

To update, stop the service, replace the repository folder and run the installer again. Token and models stay. `python -I native_launcher.py --check` tests the installation without starting it.
