"""Rebuild site/bench.json and real 2x model outputs from the checked-in chart.
Run with the path to an AI service models directory. Needs opencv-contrib-python,
numpy and onnxruntime. The chart is a crop of assets/upscaler-header.svg rendered
at 640x360. FFmpeg area downsampling and JPEG q=5 produced input.jpg.
"""
import argparse
import datetime
import hashlib
import json
import platform
import statistics
import time
from pathlib import Path

import cv2
import numpy as np
import onnxruntime as ort

SITE = Path(__file__).resolve().parents[1] / 'site'
LAB = SITE / 'assets/lab'
MODELS = [
    ('fsrcnn-x2.pb', 'FSRCNN', 'https://github.com/Saafke/FSRCNN_Tensorflow', 'Apache-2.0'),
    ('nomosuni-compact-x2.onnx', 'NomosUni Compact · Helaman', 'https://openmodeldb.info/models/2x-NomosUni-compact-otf-medium', 'CC BY 4.0'),
    ('omdb-2x-starsample-v2-lite-fp32.onnx', 'StarSample V2 Lite FP32 · Derpiesaurus', 'https://github.com/Derpiesaurus/models/releases/tag/v2.0_Lite', 'CC0'),
]


def runner(path, frame):
    if path.suffix == '.pb':
        net = cv2.dnn_superres.DnnSuperResImpl_create()
        net.readModel(str(path))
        net.setModel('fsrcnn', 2)
        return lambda: net.upsample(frame)
    opts = ort.SessionOptions()
    opts.intra_op_num_threads = 1
    session = ort.InferenceSession(str(path), opts, providers=['CPUExecutionProvider'])
    key = session.get_inputs()[0].name

    def infer():
        tensor = frame[:, :, ::-1].transpose(2, 0, 1)[None].astype(np.float32) / 255
        rgb = session.run(None, {key: tensor})[0][0].transpose(1, 2, 0)
        return np.clip(np.rint(rgb[:, :, ::-1] * 255), 0, 255).astype(np.uint8)
    return infer


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('models', type=Path)
    parser.add_argument('--cpu', default=platform.processor() or platform.machine())
    args = parser.parse_args()
    cv2.setNumThreads(1)
    frame = cv2.imread(str(LAB / 'input.jpg'))
    ref = cv2.imread(str(LAB / 'reference.png'))
    rows = []
    runs = []
    for filename, name, url, license_name in MODELS:
        path = args.models / filename
        run = runner(path, frame)
        run()
        runs.append(run)
        rows.append(dict(id=path.stem, name=name, source=url, license=license_name, scale=2,
                         sha256=hashlib.sha256(path.read_bytes()).hexdigest(), vramMB=None,
                         image=f'assets/lab/{path.stem}.png', timesMs=[]))
    for _ in range(5):
        for row, run in zip(rows, runs):
            start = time.perf_counter()
            out = run()
            row['timesMs'].append(round((time.perf_counter() - start) * 1000, 2))
            if out.shape != ref.shape or not cv2.imwrite(str(SITE / row['image']), out):
                raise ValueError(row['id'])
    for row in rows:
        out = cv2.imread(str(SITE / row['image']))
        score, _ = cv2.quality.QualitySSIM_compute(ref, out)
        row.update(ms=statistics.median(row['timesMs']), psnr=round(cv2.PSNR(ref, out), 2),
                   ssim=round(float(np.mean(score[:3])), 4))
        print(row['name'], row['ms'], row['psnr'], row['ssim'])
    data = dict(date=datetime.date.today().isoformat(), device=args.cpu + ' · CPU only', samples=5,
                models=rows, original='assets/lab/original.png', reference='assets/lab/reference.png',
                method='One synthetic illustration, 320×180 JPEG to 640×360. Median of five interleaved single-thread runs after one warm-up per model on a shared host. Includes pixel conversion, excludes file I/O and loading. PSNR and mean channel SSIM compare the full output to the original artwork. Results may differ on film or anime. GPU memory was not measured.',
                opencv=cv2.__version__, onnxruntime=ort.__version__)
    (SITE / 'bench.json').write_text(json.dumps(data, indent=2, ensure_ascii=False) + '\n')


if __name__ == '__main__':
    main()
