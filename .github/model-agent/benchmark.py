"""One disposable, offline process per model. Never mount a token or a writable checkout."""
import json
import statistics
import sys
import time
from pathlib import Path

import cv2
import numpy as np
import onnx
import onnxruntime as ort
from app import main as service

cv2.setNumThreads(1)
scale = int(sys.argv[1])
data = Path('/input/model.onnx').read_bytes()
graph = onnx.load_model_from_string(data)
if graph.functions or any(node.domain not in ('', 'ai.onnx') for node in graph.graph.node):
    raise ValueError('unsupported custom operators')
if any(t.data_location == onnx.TensorProto.EXTERNAL for t in graph.graph.initializer):
    raise ValueError('external data')
onnx.checker.check_model(graph)
service._ingest_onnx_bytes(data, 'agent-check', scale, 'temporary')
opts = ort.SessionOptions()
opts.intra_op_num_threads = 1
session = ort.InferenceSession(data, sess_options=opts, providers=['CPUExecutionProvider'])
inp, = session.get_inputs()
out, = session.get_outputs()
if inp.type != 'tensor(float)' or out.type != 'tensor(float)':
    raise ValueError('only FP32 input/output supported')


def run(img):
    y = service._onnx_infer_tile(img, session, inp.name, out.name)
    h, w, _ = img.shape
    if y.shape != (scale*h, scale*w, 3) or not np.isfinite(y).all() or y.std() < .015:
        raise ValueError('invalid output')
    return np.clip(y, 0, 1)


def measure(fn):
    start = time.perf_counter_ns()
    y = fn()
    return y, (time.perf_counter_ns() - start) / 1e6


def psnr(a, b):
    return float(-10 * np.log10(max(1.e-10, float(np.mean((a - b)**2)))))


def timings(xs):
    return [round(x, 4) for x in (min(xs), statistics.median(xs), max(xs))]


photo = cv2.imread('/input/photo.jpg')
scores = []
times, controls = [], []
for index, (width, height) in enumerate([(128, 96), (121, 93), (160, 96)]):
    size = (width * scale, height * scale)
    ref = cv2.resize(photo, size, interpolation=cv2.INTER_AREA)
    if index == 1:
        ref = np.full_like(ref, 230)
        cv2.circle(ref, (size[0]//3, size[1]//2), size[1]//3, (20, 120, 200), -1, cv2.LINE_AA)
        cv2.putText(ref, 'Alpha', (6, size[1]//2), cv2.FONT_HERSHEY_SIMPLEX, .7*scale,
                    (40, 35, 18), scale, cv2.LINE_AA)
    low = cv2.resize(ref, (width, height), interpolation=cv2.INTER_AREA)
    ok, compressed = cv2.imencode('.jpg', low, [cv2.IMWRITE_JPEG_QUALITY, 60 if index == 2 else 85])
    if not ok:
        raise ValueError('fixture encoding failed')
    x = cv2.imdecode(compressed, 1)[:, :, ::-1].astype(np.float32) / 255
    target = ref[:, :, ::-1].astype(np.float32) / 255
    def baseline():
        return np.clip(cv2.resize(x, size, interpolation=cv2.INTER_CUBIC), 0, 1)
    first, control = run(x), baseline()
    for i in range(5):
        if i % 2:
            b, tb = measure(baseline)
            y, ty = measure(lambda: run(x))
        else:
            y, ty = measure(lambda: run(x))
            b, tb = measure(baseline)
        if not np.allclose(y, first, atol=1e-4) or not np.allclose(b, control):
            raise ValueError('unstable output')
        if index == 0:
            times.append(ty)
            controls.append(tb)
    scores.append(round(psnr(first, target) - psnr(control, target), 4))
print(json.dumps(dict(gains=scores, ms=timings(times), bicubic_ms=timings(controls))))
