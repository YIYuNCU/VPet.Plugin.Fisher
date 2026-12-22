"""Executable design examples only, not a runtime content loader."""
import json
from itertools import product
from pathlib import Path
from jsonschema import Draft202012Validator

ROOT = Path(__file__).resolve().parent


def load(name):
    return json.loads((ROOT / name).read_text(encoding='utf-8-sig'))


def edges(left, right, factor):
    return (50-(10+left)*factor, 50-10*factor,
            50+10*factor, 50+(10+right)*factor)


def rate(fish, bait, fish_id, bait_id):
    return bait['fishRates'].get(fish_id, fish['baitRates'].get(bait_id, bait['defaultRate']))


def main():
    schema = load('pack.schema.json')
    Draft202012Validator.check_schema(schema)
    validator = Draft202012Validator(schema)
    pack = load('example/pack.json')
    validator.validate(pack)
    scenes = load('scenes.json')
    assert set(scenes) == {'lake','creek','coast'}
    for scene in scenes.values():
        assert 1 <= scene['yellowLeft'] <= 26 and .5 <= scene['pullFactor'] <= 1.3
    ids = [v['id'] for key in ('fish','rods','baits','animations') for v in pack[key]]
    assert len(ids) == len(set(ids))
    fish, rod, bait = (pack[k][0] for k in ('fish','rods','baits'))
    assert fish['grams'][0] <= fish['grams'][1]
    assert pack['animations'][0]['petId'] == 'vup'
    assert edges(15,15,1) == (25,40,60,75)
    assert edges(10,15,1) == (30,40,60,75)
    assert edges(10,20,1) == (30,40,60,80)
    assert edges(scenes['creek']['yellowLeft'],rod['yellowRight'],fish['bandFactor']) == (34,42,58,74)
    for l,r,k in product(range(1,27),range(1,31),(.5,.8,1,1.1)):
        a,b,c,d = edges(l,r,k)
        assert 10 <= a < b < 50 < c < d < 100 and b+c == 100
        assert edges(l,1,k)[:2] == (a,b) and edges(1,r,k)[2:] == (c,d)
    fid = pack['id']+':'+fish['id']
    bid = pack['id']+':'+bait['id']
    assert fish['baseWaitSeconds']/rate(fish,bait,fid,bid) == 8
    assert fish['pullSpeed']*scenes['creek']['pullFactor'] == 12
    assert rate(fish,{'fishRates':{},'defaultRate':1},fid,'core:bread') == 0
    assert rate(fish,{'fishRates':{fid:0},'defaultRate':1},fid,'core:worm') == 0
    assert all(rate({'baitRates':{}},bait,f'core:{i:02}',bid)==0 for i in range(10))
    assert not validator.is_valid({**pack,'rods':[{**rod,'yellowLeft':12}]})
    assert not validator.is_valid({**pack,'fish':[{**fish,'bandFactor':0}]})
    assert not validator.is_valid({**pack,'baits':[{**bait,'defaultRate':.01}]})
    schema12 = load('pack.schema.v1_2.json')
    Draft202012Validator.check_schema(schema12)
    v12 = {
        'apiVersion': '1.2', 'id': 'example.orders', 'version': '1.0.0',
        'name': {'zh-Hans': '委托样例'},
        'orders': [{
            'id': 'first_delivery', 'requirement': {'zh-Hans': '提交 1 条鲫鱼'},
            'kind': 'species', 'speciesId': 'core:01', 'siteId': 'lake', 'count': 1,
            'rewardCoins': 33, 'rewardXp': 17, 'rewardBaitId': 'core:worm',
            'rewardBaitUses': 7, 'weight': 1.5,
        }],
    }
    Draft202012Validator(schema12).validate(v12)
    assert not Draft202012Validator(load('pack.schema.v1_1.json')).is_valid(v12)
    print('PASS schema, sample, 3120 band combinations, pull, bite rates, zero-bite and API 1.2 orders')


if __name__ == '__main__':
    main()
