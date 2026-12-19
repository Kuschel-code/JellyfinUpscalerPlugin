"""Refresh the README's plugin ZIP count across all public release pages."""
import json
from pathlib import Path
import re
import subprocess


def count_downloads(releases):
    counts = [asset['download_count'] for release in releases if not release['draft']
              for asset in release['assets'] if asset['name'].lower().endswith('.zip')]
    if not counts or any(type(n) is not int or n < 0 for n in counts):
        raise ValueError('Missing or invalid ZIP download counts')
    return sum(counts)


def render(text, count):
    number = f'{count:,}'
    badge = (f'<img alt="{number} GitHub ZIP downloads" '
             f'src="https://img.shields.io/badge/GitHub%20downloads-{number.replace(",", "%2C")}'
             '-8054CB?style=flat-square&amp;logo=github&amp;labelColor=212940">')
    text, matches = re.subn(r'<img alt="[\d,]+ GitHub ZIP downloads" src="[^"]+">', badge, text)
    if matches != 1:
        raise ValueError('Expected exactly one GitHub ZIP badge')
    return text


if __name__ == '__main__':
    rows = subprocess.check_output([
        'gh', 'api', '--paginate', 'repos/Kuschel-code/JellyfinUpscalerPlugin/releases?per_page=100',
        '--jq', '.[] | {draft, assets: [.assets[] | {name, download_count}]}'
    ], text=True)
    total = count_downloads(json.loads(row) for row in rows.splitlines())
    readme = Path('README.md')
    readme.write_bytes(render(readme.read_bytes().decode(), total).encode())
    print(f'{total:,} GitHub release ZIP downloads')
