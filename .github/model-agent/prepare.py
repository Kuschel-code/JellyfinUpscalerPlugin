"""Reproduce the candidate from a published alpha plus validated, data-only inputs."""
import json
import re
import subprocess
import sys
from pathlib import Path

from policy import BASELINE, CONTROL, TAG, next_tag, passes, require, validate


def output(*args):
    return subprocess.check_output(args, text=True).strip()


class StableAdvanced(ValueError):
    """The stable release is newer than every alpha, so there is no base to publish from."""


def base_tag():
    repo = 'repos/Kuschel-code/JellyfinUpscalerPlugin'
    releases = json.loads(output('gh', 'api', repo+'/releases?per_page=100'))
    tags = [r['tag_name'] for r in releases if r['prerelease'] and not r['draft'] and TAG.fullmatch(r['tag_name'])]
    def version(tag):
        return tuple(map(int, tag.removeprefix('v').split('-')[0].split('.')))
    base = max(tags, key=version)
    stable = output('gh', 'api', repo+'/releases/latest', '--jq', '.tag_name')
    main = output('gh', 'api', repo+'/contents/meta.json?ref=main', '-H', 'Accept: application/vnd.github.raw+json')
    if version(base) <= max(version(stable), version(json.loads(main)['version'])):
        raise StableAdvanced(stable)
    return base


def scan_base():
    """Tag to scan against, and whether publishing is paused. A new stable release is normal:
    the weekly run then still compares models, but against stable and without a release."""
    try:
        return base_tag(), False
    except StableAdvanced as stable:
        return str(stable), True


def replace(path, changes):
    path = Path(path)
    text = path.read_bytes().decode()
    for before, after in changes:
        require(before in text, f'missing anchor in {path}')
        text = text.replace(before, after)
    path.write_bytes(text.encode())


def stamp_site(text, old, new):
    # The archive includes earlier release notes and links to versioned service images.
    pattern = r'(<span class="brand-version">|<strong>Jellyfin AI Upscaler Plugin</strong>[^<]*?)v' + re.escape(old) + r'(?![.0-9-])'
    return re.sub(pattern, lambda match: match[1] + 'v' + new, text)


def apply(base, choice, rehearsal=False):
    m, metrics = choice['model'], choice['metrics']
    validate(m)
    if rehearsal:
        require(m['sha'] == CONTROL, 'unexpected rehearsal model')
    else:
        require(m['sha'] not in BASELINE and passes(metrics), 'not a new qualified model')
    tag = next_tag(base)
    old, new = (v[1:].split('-')[0] for v in (base, tag))
    old_n, new_n = (v.split('-alpha.')[1] for v in (base, tag))
    meta = json.loads(Path('meta.json').read_text())
    require(meta['version'] == old and base in meta['changelog'], 'base mismatch')
    source = Path('Services/ImportCatalogService.cs')
    require(m['sha'] not in source.read_text(), 'already featured')
    mid = m['id']+'-'+m['sha'][:10]
    title = f"{m['id']} · {m['author']} · {m['sha'][:10]}"
    entry = f'''            new()
            {{
                Id = "{mid}", Name = "{title}",
                Scale = JsonSerializer.SerializeToElement({m['scale']}), Architecture = "{m['architecture']}", License = "{m['license']}",
                SizeBytes = {m['size']}, Sha256 = "{m['sha']}",
                DownloadUrl = "{m['url']}"
            }},
'''
    mark = 'internal static readonly ImportableModel[] Featured =\n        {\n'
    replace(source, [(mark, mark+entry)])
    for page in Path('site').glob('*.html'):
        text = page.read_bytes().decode()
        updated = stamp_site(text, old, new)
        if updated != text:
            page.write_bytes(updated.encode())
    for path in ['PluginConfiguration.cs', 'JellyfinUpscalerPlugin.csproj',
                 'Configuration/player-integration.js', 'Configuration/sidebar-upscaler.js',
                 'Configuration/quick-menu.js', 'Configuration/configurationpage.html',
                 'README.md', 'docs/ENDPOINT-AUDIT.md']:
        path = Path(path)
        if old in path.read_text():
            replace(path, [(old, new), *([('-alpha.'+old_n, '-alpha.'+new_n)] if base in path.read_text() else [])])
    label = 'Tested ONNX imports'
    for path in ['Configuration/configurationpage.html', 'README.md']:
        if 'Tested in Alpha 2 (ONNX)' in Path(path).read_text():
            replace(path, [('Tested in Alpha 2 (ONNX)', label)])
    info = f"[{m['id']}](https://openmodeldb.info/models/{m['id']}) by {m['author']} ({m['scale']}×, {m['license']})"
    heading = '## Alpha '+new_n+' · manual installation only'
    replace('README.md', [('## Alpha '+old_n+' · manual installation only', heading),
                          ('## AI Models\n', '## AI Models\n\n- '+info+' · [weights]('+m['url']+') · SHA-256 '+m['sha']+'\n')])
    meta.update(version=new, overview=f'Alpha {new_n} — Jellyfin 12 test build. Manual installation only.',
                changelog=f"{tag} adds optional {mid} by {m['author']} ({m['license']}).")
    Path('meta.json').write_text(json.dumps(meta, indent=4, ensure_ascii=False)+'\n')
    previous = Path('CHANGELOG-alpha.md').read_text()
    install = previous[previous.index('## Install on a test server'):].replace(old, new)
    install = install.replace('Tested on Jellyfin 12 with short SDR and PQ clips, two audio tracks and a text subtitle. Intel VA-API filtering was checked separately.', 'Alpha 2 was tested with short SDR and PQ clips. This automated model release needs playback testing on your server.')
    Path('CHANGELOG-alpha.md').write_text(f"""# Jellyfin AI Upscaler {tag}

This automated prerelease adds {info}. [Download source]({m['url']}). SHA-256 of the optional model file is {m['sha']}. No weights, Docker images or default changes are included.

Open **Models → {label}** and import the entry ending in {m['sha'][:10]}. The service must accept uploads. The previous build is [{base}](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/releases/tag/{base}).

## CPU screening

The PSNR differences against bicubic resizing were {metrics['gains']} dB on three small test images. Timing at 128×96 was {metrics['ms']} ms for the model and {metrics['bicubic_ms']} ms for bicubic (minimum, median, maximum of five warm runs). This measures image inference on one CPU thread. Test your own footage before using this alpha.

{install}""")
    require(tag in Path('README.md').read_text() and tag in Path('Configuration/configurationpage.html').read_text(), 'version drift')
    subprocess.run(['git', 'diff', '--check'], check=True)
    subprocess.run(['git', 'diff', '--exit-code', '--', 'manifest.json', 'repository-jellyfin.json',
                    'repository-simple.json', '.github'], check=True)
    subprocess.run(['git', 'add', '-u'], check=True)
    print(output('git', 'write-tree'))


if __name__ == '__main__':
    if sys.argv[1] == 'base':
        tag, paused = scan_base()
        print(f'tag={tag}\npaused={"yes" if paused else "no"}')
    else:
        apply(sys.argv[1], json.loads(Path(sys.argv[2]).read_text()), sys.argv[3] == 'rehearse')
