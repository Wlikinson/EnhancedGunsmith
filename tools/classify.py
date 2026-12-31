"""Build a *candidate* tpl list for review against SPT 5.0. Never writes to the game or user config.

The plugin uses only the reviewed ids in attachments.json. Run from the project root:
  python tools/classify.py --check
  cmd /c "python tools/classify.py > obj/candidates.json"
Use cmd for byte-preserving redirection even from Windows PowerShell 5.1. Review the
candidate before adopting it. Only Items change, never Changes or Attachments overrides.
"""
from pathlib import Path
import argparse
import json
import re
import sys


CONFIG = Path(__file__).resolve().parents[1] / 'attachments.json'

# Reviewed against both Name and Description in en/ch. Shift and Cobra explicitly double
# as hand stops. The B-25U cants the RK-1 (斜向握持); don't lump it in with the plain RK-1.
VERTICAL = re.compile(r'_(?:vertical_(?:fore)?grip|vertical_fore_grip|dd_vfg|magpul_rvg|'
                      r'zenit_rk_[01245]|tango_down|hk_sturmgriff|wilcox_stubby|bcm_mod_3|'
                      r'vtac_uvg|steyr_a1_foregrip|bt_mp9_std|ckib_ash12_std|tochmash_sr3m_std)(?:_|$)')
ANGLED = re.compile(r'_stark_se_5_|_irbis_gun_(?:30|45)al$|_zenit_b25u_rk_1$')
STOP = re.compile(r'_afg_|_hand_stop|_fortis_shift|_cobra_tactical|_zenit_rk_6$')

# These handguards include the grip itself, not just a slot/rail for one. Micron's
# description doesn't specify its grip angle, so reserve it for individual overrides.
INTEGRATED_GRIPS = {
    'handguard_ak_cugir_arms_factory_wasr_10_63_std': 'Vertical',
    'handguard_mp5k_hk_kurtz_grip_std': 'Vertical',
    'handguard_uzi_iwi_k_grip': 'Vertical',
    'handguard_uzi_iwi_vertical_grip_railed': 'Vertical',
    'handguard_uzi_pro_a3_tactical_angled_foregrip_guard_m_lok': 'Angled',
    'handguard_mdr_dt_micron_mlok': 'Manual',
    'handguard_mdr_dt_micron_mlok_blk': 'Manual',
}

# Stock also contains tubes, adapters, cheek rests and pads. Some complete stocks have
# little or no vanilla recoil bonus; some chassis have a large one AND take a real stock.
LIGHT_STOCKS = {
    'stock_aa12_mps_aa12_stock_std', 'stock_aa12_mps_aa12_stock_std_fde',
    'stock_aa12_mps_aa12_stock_std_labs', 'stock_m60_usord_m60e4_std',
    'stock_m60_usord_m60e6_std', 'stock_m60_usord_m60e6_std_fde',
    'stock_mosin_izhmash_mosin_carabine_sawn_off_wood',
    'stock_mosin_izhmash_mosin_sniper_sawn_off_wood',
    'stock_p90_fn_p90_std', 'stock_p90_fn_ps90_std', 'stock_p90_strike_industries_smc_90',
    'stock_trg_sako_trg_m10_chassis_std',
}
STOCK_BASES = {
    'stock_m14_troy_sass_chassis', 'stock_m14_sage_ebr_m14alcs', 'stock_sks_fab_defence_uas_sks',
    'stock_sks_tapco_intrafuse_sks_railed', 'stock_vpo215_molot_vpo_215_tactical_chassis'
}


# Whole words exclude brand names such as JailBrake. Check descriptions only for
# dual-role flash hiders: blast shields and adapters often refer to another brake.
BRAKE = re.compile(r'\b(?:brake|compensator)\b', re.I)
FLASH = re.compile(r'\bflash (?:hider|suppressor)\b', re.I)


def family(tag, cat, name, props, description='', ch_description=''):
    if 'DO_NOT_USE' in name:
        return None
    recoil = props.get('Recoil', 0)
    if cat == 'PistolGrip':
        # Exclude bare adapters and trigger groups; rear grip bonuses never scale with recoil.
        if '_adapter' in tag or '_trigger_group' in tag:
            return None
        ergo = props.get('Ergonomics', 0)
        if ergo >= 6:
            return 'RearGripPremium'
        if ergo >= 5:
            return 'RearGripErgo'
        return 'RearGripStandard' if ergo >= 3 else 'RearGripBasic'
    if cat == 'Foregrip':
        if tag == 'foregrip_all_hera_arms_cqr_grip':
            return 'CQR'
        if STOP.search(tag):
            return 'HandStop'
        if ANGLED.search(tag):
            return 'Angled'
        return 'Vertical' if VERTICAL.search(tag) else 'Manual'
    if cat == 'Handguard':
        return INTEGRATED_GRIPS.get(tag)
    if cat in ('AuxiliaryMod', 'MuzzleCombo') and '_hand_stop' in tag:
        return 'HandStop'
    if cat == 'Stock' and tag not in STOCK_BASES:
        if recoil <= -24:
            return 'StockStable'
        if recoil <= -10 or tag in LIGHT_STOCKS:
            return 'StockQuick' if props.get('Ergonomics', 0) >= 12 else 'StockBalanced'
    if cat == 'Silencer' or (cat == 'Barrel' and props.get('IsSilencer')):
        return 'SuppressorStrong' if recoil <= -8 else 'Suppressor'
    if cat == 'Barrel' and ('compensated barrel' in name.lower() or 'built-in muzzle brake' in description.lower()):
        return 'BrakeStrong' if recoil <= -10 else 'Brake'
    if cat in ('FlashHider', 'MuzzleCombo', 'Mount') and recoil < 0:
        dual_role = FLASH.search(name) and (BRAKE.search(description) or '制退器' in ch_description)
        if BRAKE.search(name) or dual_role:
            return 'BrakeStrong' if recoil <= -10 else 'Brake'
    return None


# Model families take precedence over raw stats. Never use the item ID, price or
# paint suffix as a source of variation. Recoil is negative for a vanilla bonus.
def grip_profile(group, tag, props):
    if group == 'Vertical':
        if tag.startswith(('handguard_', 'foregrip_aug_', 'foregrip_sr3m_', 'foregrip_mp9_')):
            return 'VerticalIntegrated'
        if '_stubby_' in tag or tag.endswith(('_rk_0', '_rk_5')):
            return 'VerticalStubby'
        if '_bcm_mod_3' in tag or '_dd_' in tag:
            return 'VerticalErgo'
        if props['Recoil'] <= -2.5:
            return 'VerticalControl'
        if props['Ergonomics'] >= 4:
            return 'VerticalQuick'
    elif group == 'HandStop':
        if '_afg_' in tag:
            return 'HandStopAFGCompact' if '_m-lok_' in tag else 'HandStopAFG'
        if '_fortis_shift' in tag:
            return 'HandStopShift'
        if '_cobra_tactical' in tag:
            return 'HandStopCobra'
        if '_zenit_rk_6' in tag:
            return 'HandStopRK6'
        if '_kac_panel_' in tag:
            return 'HandStopPanel'
    elif group == 'Angled':
        if '_b25u_' in tag:
            return 'AngledOffset'
        if '_stark_se_5_' in tag or '_45al' in tag:
            return 'AngledSteep'
        if '_30al' in tag or tag.startswith('handguard_'):
            return 'AngledLow'
    return group


def stock_profile(group, tag, props):
    # Full chassis often have large paper ergo bonuses despite their mass. Do
    # not give them the same ADS multiplier as compact, high-ergo stocks.
    weight = props['Weight']
    recoil = props['Recoil']
    if '_sawn_off_' in tag or '_brace' in tag or '_sba3' in tag or tag.endswith('_wire'):
        return 'StockMinimal'
    if any(token in tag for token in ('_prs', '_precision', '_m110_sass', '_aics_')):
        return 'StockPrecision'
    if weight >= 1:
        return 'StockChassis' if recoil <= -24 else 'StockFull'
    if group == 'StockStable':
        return 'StockStableLight' if weight <= .35 else 'StockStable'
    if group == 'StockQuick':
        if recoil <= -21:
            return 'StockQuickControl'
        return 'StockQuickLight' if weight <= .30 else 'StockQuick'
    if recoil <= -22.5 or '_gl_shock' in tag:
        return 'StockFirm'
    if weight <= .28:
        return 'StockLight'
    return 'StockBalanced'


def classify(tag, cat, name, props, description='', ch_description=''):
    group = family(tag, cat, name, props, description, ch_description)
    if not group:
        return None
    if group.startswith('Stock'):
        return stock_profile(group, tag, props)
    recoil = props.get('Recoil', 0)
    if group.startswith('Brake'):
        if recoil <= -15:
            return 'BrakeHeavy'
        if recoil <= -12:
            return 'BrakeCompetition'
        if recoil > -6:
            return 'BrakeLight'
        if recoil > -8:
            return 'BrakeService'
        return group
    if group.startswith('Suppressor'):
        if recoil <= -12:
            return 'SuppressorHeavy'
        if recoil > -2:
            return 'SuppressorLight'
        if recoil > -4:
            return 'SuppressorCompact'
        if -8 < recoil <= -6:
            return 'SuppressorControl'
        return group
    return grip_profile(group, tag, props)


def load(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def generate(database):
    items = load(database / 'templates/items.json')
    en = load(database / 'locales/global/en.json')
    ch = load(database / 'locales/global/ch.json')
    config = CONFIG.read_text(encoding='utf-8-sig')
    expected = json.loads(config)
    profiles = expected['Profiles']
    groups = {key: {} for key in profiles}
    for tpl, item in items.items():
        if item['_type'] != 'Item':
            continue
        parent = items.get(item['_parent'], {}).get('_name')
        name = en.get(tpl + ' Name', '')
        key = classify(item['_name'], parent, name, item['_props'],
                       en.get(tpl + ' Description', ''), ch.get(tpl + ' Description', ''))
        if key:
            groups[key][tpl] = item['_name']
    # Keep the hand-edited Changes and all other text intact. Refuse unusual file layouts.
    for key, group in groups.items():
        if not group:
            raise ValueError(f'Empty or unknown profile: {key}')
        pairs = sorted(group.items(), key=lambda pair: pair[1])
        members = ',\n'.join(f'        "{tpl}": {json.dumps(tag)}' for tpl, tag in pairs)
        expr = rf'("{key}":\s*\{{.*?"Items":\s*)\{{[^{{}}]*\}}'
        config, n = re.subn(expr, lambda m: m[1] + '{\n' + members + '\n      }', config, count=1, flags=re.S)
        if n != 1:
            raise ValueError(f'Cannot locate Items for {key}')
        profiles[key]['Items'] = group
        print(key, len(group), file=sys.stderr)
    if json.loads(config) != expected:
        raise ValueError('Generated document differs outside profile Items')
    return config


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('database', nargs='?', type=Path, default=Path(r'D:\EFT 5.0\SPT_Runtime\SPT_Data\database'))
    parser.add_argument('--check', action='store_true', help='verify current profile membership without writing JSON')
    args = parser.parse_args()
    result = generate(args.database)
    if args.check:
        if json.loads(result) != load(CONFIG):
            parser.exit(1, 'Profile Items differ from the generated candidate.\n')
    else:
        sys.stdout.buffer.write(result.encode('utf-8'))
