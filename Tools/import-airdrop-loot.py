"""Learn plane airdrop loot from the emulator's /client/airdrop/loot dumps and write it into configs/airdrop.json.

Each crate template maps to one loot type. The type weights become the number of crates of each type seen. Every
type seen gets item pools keyed by item class: how many items of that class a crate held, and which templates
appeared how often. The server draws a count per class and that many different templates, the way live fills a crate.

    python Tools/import-airdrop-loot.py            report only
    python Tools/import-airdrop-loot.py --write    write configs/airdrop.json
"""

import collections
import glob
import json
import os
import re
import sys

DUMPS = r'F:\User Profile\Documents\ClientEmulator\SPTarkov.Emulator\bin\Debug\net10.0\logs\responses\client\airdrop\loot\response'
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SPT_DATA = os.path.join(ROOT, 'Libraries', 'SPTushonka.Server.Assets', 'SPT_Data')
CONFIG = os.path.join(SPT_DATA, 'configs', 'airdrop.json')
ITEMS = os.path.join(SPT_DATA, 'database', 'templates', 'items.json')

CRATES = {
    '6223349b3136504a544d1608': 'mixed',
    '6223351bb5d97a7b2c635ca7': 'weaponArmor',
    '622334c873090231d904a9fc': 'foodMedical',
    '622334fa3136504a544d160c': 'barter',
}
# TarCoins are an account balance and never airdrop loot
NEVER = {'69dd0de23dfe95d9e70b5ebb'}
# SPT's own joke drop keeps the one in 1101 chance it always had
TOILET_PAPER_SHARE = 1 / 1101


def write_json(path, value, raw):
    out = json.dumps(value, indent=2, ensure_ascii=False)
    # The file keeps a one string array on one line
    out = re.sub(r'\[\n\s*("[^"\n]*")\n\s*\]', r'[\1]', out)
    return out + raw[len(raw.rstrip('\r\n')):]


def main():
    items = json.load(open(ITEMS, encoding='utf-8-sig'))
    files = sorted(glob.glob(os.path.join(DUMPS, '*.json')))
    crates = collections.defaultdict(list)
    for path in files:
        data = json.load(open(path, encoding='utf-8-sig'))
        data = data.get('data', data) if 'container' not in data else data
        container = data['container']
        loot_type = CRATES.get(container[0]['_tpl'])
        if loot_type is None:
            print('unknown crate', container[0]['_tpl'], os.path.basename(path))
            continue
        top = [item['_tpl'] for item in container[1:] if item.get('parentId') == container[0]['_id']]
        crates[loot_type].append(top)

    raw = open(CONFIG, encoding='utf-8', newline='').read()
    config = json.loads(raw.lstrip('\ufeff'))
    if write_json(CONFIG, config, raw) != raw:
        sys.exit('airdrop.json does not round trip, fix write_json first')

    weights = config['airdropTypeWeightings']
    for loot_type in CRATES.values():
        weights[loot_type] = len(crates.get(loot_type, []))
    seen = sum(len(rows) for rows in crates.values())
    weights['toiletPaper'] = round(seen * TOILET_PAPER_SHARE / (1 - TOILET_PAPER_SHARE), 4)
    print('crates', len(files), 'weights', {key: value for key, value in weights.items() if value})

    missing = collections.Counter()
    for loot_type, rows in crates.items():
        classes = collections.defaultdict(lambda: {'counts': collections.Counter(), 'items': collections.Counter()})
        for top in rows:
            for tpl in top:
                if tpl in NEVER:
                    continue
                if tpl not in items:
                    missing[tpl] += 1
                    continue
                classes[items[tpl]['_parent']]['items'][tpl] += 1
        # A crate without the class counts as zero of it
        for parent, pool in classes.items():
            for top in rows:
                pool['counts'][sum(1 for tpl in top if tpl in items and tpl not in NEVER and items[tpl]['_parent'] == parent)] += 1
        ordered = sorted(classes.items(), key=lambda entry: -sum(entry[1]['items'].values()))
        config['loot'][loot_type]['itemPools'] = {
            parent: {
                'counts': {str(count): weight for count, weight in sorted(pool['counts'].items())},
                'items': dict(sorted(pool['items'].items(), key=lambda entry: (-entry[1], entry[0]))),
            }
            for parent, pool in ordered
        }
        distinct = sum(len(pool['items']) for pool in classes.values())
        print(f'  {loot_type}: {len(rows)} crates, {len(classes)} item classes, {distinct} distinct items')
    if missing:
        print('templates missing from items.json, left out:', dict(missing))

    out = write_json(CONFIG, config, raw)
    if '--write' in sys.argv:
        if out != raw:
            open(CONFIG, 'w', encoding='utf-8', newline='').write(out)
        print('wrote airdrop.json' if out != raw else 'airdrop.json unchanged')
    else:
        print('report only, pass --write to update airdrop.json', '(would change)' if out != raw else '(no change)')


if __name__ == '__main__':
    main()
