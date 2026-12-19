"""Small, strict boundary shared by discovery, build and the write-only release stage."""
import math
import re
from pathlib import Path
from statistics import mean

HERE = Path(__file__).resolve().parent
BASELINE = set((HERE / 'baseline.txt').read_text().splitlines())
CONTROL = 'b4e6caadbbc6305e31686378821b6ba02a6d9b92f3e8aa29995594f7676f018b'
LICENSES = {'CC0-1.0', 'CC-BY-4.0', 'MIT', 'Apache-2.0'}
GITHUB = ('renarchi/Re-SISR', 'Kim2091/Kim2091-Models', 'Derpiesaurus/models', 'Phhofm/models')
HF_AUTHORS = {'kim2091', 'renarchi', 'derpiesaurus', 'phhofm'}
PART = r'[a-zA-Z0-9][a-zA-Z0-9._-]{0,99}'
GH_URL = re.compile(rf'https://github.com/({PART}/{PART})/releases/download/({PART})/({PART}\.onnx)')
HF_URL = re.compile(rf'https://huggingface.co/({PART}/{PART})/resolve/([0-9a-f]{{40}})/((?:{PART}/)*{PART}\.onnx)')
TAG = re.compile(r'v(\d+\.\d+\.\d+)\.(\d+)-alpha\.(\d+)')


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def validate(model):
    require(set(model) == {'id', 'author', 'architecture', 'license', 'size', 'sha', 'url', 'scale'}, 'schema')
    scale = model['scale']
    require(type(scale) is int and scale in (1, 2, 4), 'scale')
    require(re.fullmatch(rf'{scale}x-[A-Za-z0-9][A-Za-z0-9_-]{{0,39}}', model['id']), 'id')
    require(re.fullmatch(PART, model['author']) and re.fullmatch(PART, model['architecture']), 'metadata')
    require(model['license'] in LICENSES, 'license')
    require(type(model['size']) is int and 0 < model['size'] <= 128 * 1024**2, 'size')
    require(re.fullmatch('[a-f0-9]{64}', model['sha']), 'digest')
    gh, hf = GH_URL.fullmatch(model['url']), HF_URL.fullmatch(model['url'])
    require((gh and gh[1] in GITHUB) or (hf and hf[1].split('/')[0].lower() in HF_AUTHORS), 'source')
    require('fp16' not in model['url'].lower(), 'precision')


def passes(metrics):
    for key in ('gains', 'ms', 'bicubic_ms'):
        xs = metrics[key]
        require(len(xs) == 3 and all(type(x) in (float, int) and math.isfinite(x) for x in xs), 'metrics')
        if key != 'gains':
            require(0 < xs[0] <= xs[1] <= xs[2], 'timings')
    return (mean(metrics['gains']) >= .2 and min(metrics['gains']) >= -.5
            and max(metrics['gains']) <= 100 and metrics['ms'][1] <= 500)


def next_tag(tag):
    match = TAG.fullmatch(tag)
    require(match is not None, 'expected a numeric Jellyfin alpha tag')
    return f'v{match[1]}.{int(match[2])+1}-alpha.{int(match[3])+1}'
