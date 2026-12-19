#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "$0")"
exec "${PYTHON:-python3}" -I native_launcher.py install --backend cpu "$@"
