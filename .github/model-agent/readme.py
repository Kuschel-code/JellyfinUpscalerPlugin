"""Only the marked section on main follows the newest verified release."""
import base64
import json
import subprocess

from policy import TAG, require

ROOT = 'https://github.com/Kuschel-code/JellyfinUpscalerPlugin'
START = '<!-- latest-plugin:start -->'
END = '<!-- latest-plugin:end -->'


def update(text, tag):
    require(TAG.fullmatch(tag), 'unexpected tag')
    require(text.count(START) == text.count(END) == 1, 'README markers')
    block = f'''{START}
**Latest version · [{tag}]({ROOT}/releases/tag/{tag})** · Alpha {tag.split('.')[-1]} for Jellyfin 12

[Download ZIP]({ROOT}/releases/download/{tag}/JellyfinUpscalerPlugin-{tag}.zip) · [SHA-256]({ROOT}/releases/download/{tag}/SHA256SUMS.txt) · [Installation and rollback]({ROOT}/blob/{tag}/CHANGELOG-alpha.md#install-on-a-test-server) · [Model list]({ROOT}/blob/{tag}/README.md#ai-models)

Install the alpha manually on a test server. Back up the current plugin and settings first. The plugin catalog continues to install [the stable release]({ROOT}/releases/latest).
{END}'''
    return text.split(START)[0]+block+text.split(END)[1]


def sync(tag):
    api = ['gh', 'api', 'repos/Kuschel-code/JellyfinUpscalerPlugin/contents/README.md']
    row = json.loads(subprocess.check_output([*api[:-1], api[-1]+'?ref=main']))
    old = base64.b64decode(row['content']).decode()
    fresh = update(old, tag)
    if fresh == old:
        return
    body = dict(branch='main', sha=row['sha'], message=f'docs: show {tag} as the latest plugin version',
                content=base64.b64encode(fresh.encode()).decode())
    subprocess.run([*api, '--method', 'PUT', '--input', '-', '--silent'], input=json.dumps(body).encode(), check=True)
