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
  <tr>
    <td><strong>Alpha for testing</strong><br><a href="{ROOT}/releases/tag/{tag}">{tag}</a></td>
    <td><a href="{ROOT}/releases/download/{tag}/JellyfinUpscalerPlugin-{tag}.zip"><strong>Download ZIP</strong></a> · <a href="{ROOT}/releases/download/{tag}/SHA256SUMS.txt">SHA‑256</a> · <a href="{ROOT}/blob/{tag}/CHANGELOG-alpha.md#install-on-a-test-server">Setup and rollback</a> · <a href="{ROOT}/blob/{tag}/README.md#ai-models">Models</a><br>Alpha {tag.split('.')[-1]} for test servers. Back up your settings before installing.</td>
  </tr>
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
