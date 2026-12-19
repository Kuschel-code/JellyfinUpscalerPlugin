"""Find new OpenModelDB weights with independent upstream metadata. No secret required."""
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile
import urllib.request
from functools import lru_cache
from pathlib import Path
from statistics import mean

from policy import BASELINE, CONTROL, GITHUB, GH_URL, HF_URL, PART, passes, require, validate


def read(url, limit=8*1024**2):
    req = urllib.request.Request(url, headers={'User-Agent': 'JellyfinUpscaler-ModelAgent'})
    with urllib.request.urlopen(req, timeout=40) as response:
        require(response.url.startswith('https://'), 'insecure redirect')
        data = response.read(limit+1)
        require(len(data) <= limit, 'download exceeds limit')
        return data


@lru_cache(maxsize=32)
def api(url):
    return json.loads(read(url))


def discover(report):
    releases = {}
    for repo in GITHUB:
        rows = api(f'https://api.github.com/repos/{repo}/releases?per_page=30')
        count = 0
        for row in rows:
            if row['prerelease'] or row['draft']:
                continue
            for asset in row['assets']:
                if asset['name'].lower().endswith('.onnx'):
                    count += 1
                    releases[asset['browser_download_url']] = asset
        report.append(f'- GitHub {repo} — {count} ONNX assets in recent releases')
    found = set()
    for query in ('upscal', 'super-resolution'):
        rows = api('https://huggingface.co/api/models?filter=onnx&sort=lastModified&direction=-1&limit=50&search='+query)
        found.update(x['id'] for x in rows if re.fullmatch(f'{PART}/{PART}', x['id']))
    report.append(f'- Hugging Face — {len(found)} public ONNX search results')
    Path('discovery.json').write_text(json.dumps({'github': sorted(releases), 'huggingface': sorted(found)}, indent=2))
    return releases


def verify_source(m, releases):
    gh = GH_URL.fullmatch(m['url'])
    if gh:
        asset = releases.get(m['url'])
        if not asset:
            row = api(f'https://api.github.com/repos/{gh[1]}/releases/tags/{gh[2]}')
            require(not row['prerelease'] and not row['draft'], 'unpublished weights')
            asset = next((a for a in row['assets'] if a['browser_download_url'] == m['url']), None)
        require(asset and asset['digest'] == 'sha256:'+m['sha'] and asset['size'] == m['size'], 'GitHub pin')
    else:
        hf = HF_URL.fullmatch(m['url'])
        row = api(f'https://huggingface.co/api/models/{hf[1]}/revision/{hf[2]}?blobs=true')
        require(row['sha'] == hf[2] and 'license:'+m['license'].lower() in row['tags'], 'HF license or revision')
        file = next((s for s in row['siblings'] if s['rfilename'] == hf[3]), {})
        require(file.get('lfs', {}).get('sha256') == m['sha'] and file['size'] == m['size'], 'HF pin')


def make_model(path, info, resource):
    url = resource['urls'][0]
    if url.startswith('https://huggingface.co/'):
        url = url.replace('/blob/', '/resolve/', 1)
        match = re.fullmatch(rf'https://huggingface.co/({PART}/{PART})/resolve/main/(.+)', url)
        if match:
            sha = api('https://huggingface.co/api/models/'+match[1])['sha']
            url = url.replace('/resolve/main/', f'/resolve/{sha}/', 1)
    model = dict(id=path.stem, author=info['author'], architecture=info['architecture'],
                 license=info['license'], scale=info['scale'], sha=resource['sha256'],
                 size=resource['size'], url=url)
    validate(model)
    return model


def bench(m, photo):
    data = read(m['url'], m['size'])
    require(len(data) == m['size'] and hashlib.sha256(data).hexdigest() == m['sha'], 'file integrity')
    with tempfile.TemporaryDirectory() as tmp:
        folder = Path(tmp)
        folder.chmod(0o755)
        (folder/'model.onnx').write_bytes(data)
        (folder/'photo.jpg').write_bytes(photo)
        for f in folder.iterdir():
            f.chmod(0o444)
        cmd = ['docker', 'run', '--rm', '--network=none', '--read-only', '--cap-drop=ALL',
               '--security-opt=no-new-privileges', '--pids-limit=96', '--cpus=2', '--memory=3g',
               '--tmpfs=/tmp:rw,noexec,nosuid,size=480m,mode=1777', '-v', f'{tmp}:/input:ro',
               '-v', f'{Path("docker-ai-service").resolve()}:/service:ro',
               'jelly-model-test:local', str(m['scale'])]
        name = 'jelly-model-'+os.urandom(8).hex()
        cmd[2:2] = ['--name', name]
        try:
            result = subprocess.run(cmd, check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=150)
        except subprocess.TimeoutExpired:
            subprocess.run(['docker', 'rm', '-f', name], check=False)
            raise
        return json.loads(result.stdout)


def run(omdb, rehearsal):
    report = ['## Model agent', '']
    releases = discover(report)
    existing = Path('Services/ImportCatalogService.cs').read_text()
    photo = read('https://raw.githubusercontent.com/opencv/opencv/4.x/samples/data/fruits.jpg')
    require(hashlib.sha256(photo).hexdigest() == '9c031d80a1c52da5eca790db896baffec6a7e52bf786cdb7bbfca5c7f880e6a1', 'fixture changed')
    paths = sorted((omdb/'data/models').glob('*.json'))
    require(len(paths) >= 500, 'incomplete OpenModelDB catalog')
    models, skipped = {}, {}
    total = 0
    for path in paths:
        require(not path.is_symlink() and path.stat().st_size < 1024**2, 'invalid catalog file')
        info = json.loads(path.read_text())
        for resource in info.get('resources', []):
            if resource.get('platform') != 'onnx':
                continue
            total += 1
            sha = resource.get('sha256')
            if (sha in BASELINE and sha != CONTROL) or (sha and sha in existing):
                continue
            try:
                m = make_model(path, info, resource)
                models[sha] = m
            except (TypeError, KeyError, ValueError, IndexError) as error:
                skipped[path.stem] = str(error)[:100]
    require(CONTROL in models, 'reference model missing')
    report.append(f'- OpenModelDB — {len(paths)} records, {total} ONNX resources, {len(models)-1} new eligible files')
    report.append(f'- Held for review before testing — {len(skipped)} entries')
    report.extend(['', 'PSNR difference vs bicubic in dB on three fixtures. CPU timings in ms for 128×96, min / median / max.', ''])
    accepted = []
    for sha, model in sorted(models.items(), key=lambda pair: pair[0] != CONTROL):
        try:
            # The fixed historical control predates GitHub asset digests. Its bytes are pinned here.
            if sha != CONTROL:
                verify_source(model, releases)
            metrics = bench(model, photo)
            ok = passes(metrics)
        except (ValueError, KeyError, OSError, subprocess.SubprocessError) as error:
            if sha == CONTROL:
                raise
            skipped[model['id']] = type(error).__name__
            report.append(f"- {model['id']} rejected during verification or inference ({type(error).__name__})")
            continue
        label = 'control only' if sha == CONTROL else 'qualified' if ok else 'below threshold'
        report.append(f"- {model['id']} ({sha[:10]}) — {label}. Gains {metrics['gains']}, model {metrics['ms']}, bicubic {metrics['bicubic_ms']}")
        if (rehearsal and sha == CONTROL) or (not rehearsal and sha != CONTROL and ok):
            accepted.append(dict(model=model, metrics=metrics))
    best = max(accepted, key=lambda x: mean(x['metrics']['gains']), default=None)
    report.append('')
    report.append('Rehearsal only. No release.' if rehearsal else
                  'Selected '+best['model']['id'] if best else 'No qualifying change. No release.')
    Path('held.json').write_text(json.dumps(skipped, indent=2))
    Path('decision.json').write_text(json.dumps(best, indent=2))
    Path('report.md').write_text('\n'.join(report)+'\n')
    print('\n'.join(report))


if __name__ == '__main__':
    run(Path(sys.argv[1]), sys.argv[2] == 'rehearse')
