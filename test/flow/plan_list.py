"""What the flow runs: the checks of this repository and the orders that are planned and simulated."""

# name, script, arguments. {out} is a folder of the run, {game} and {fixture} are the game files.
G = ['-GameRoot', '{game}']
F = G + ['-Fixture', '{fixture}']
# Real planets, built by the game's own code: these scripts use the simulator and the data it reads, so they wait until it is compiled.
M = G + ['-Fixture', '{data}', '-Build', '{build}', '-Scene', '{scene}']
ON_ENGINE = {'MineGameChecks'}

# short ones, for the quick run
QUICK = [
    ('Ui', 'UiChecks', []),
    ('ShopWorkbench', 'ShopWorkbenchChecks', []),
    ('ProductionWorkspace', 'ProductionWorkspaceChecks', []),
    ('Catalog', 'CatalogChecks', []),
    ('verify-core', 'verify', G + ['-Only', 'none']),
    ('verify-mall', 'verify', G + ['-Only', 'MallTests.Run']),
    ('verify-bus', 'verify', G + ['-Only', 'BusTests.Run']),
    ('verify-courier', 'verify', G + ['-Only', 'ChainTests.CourierTests']),
    ('SiteSearch', 'SiteSearchChecks', G),
    ('Review', 'ReviewChecks', G),
    ('DiagnosticClosedLoop', 'DiagnosticClosedLoopChecks', G),
    ('LineMeter', 'LineMeterChecks', G),
    ('SiteSteps', 'SiteStepsChecks', G),
    ('MineGame-11', 'MineGameChecks', M + ['-Seeds', '11', '-Fields', '10']),
    ('MineGame-lines', 'MineGameChecks', M + ['-Part', 'Lines', '-Seeds', '11', '-Fields', '7']),
    ('MineGame-batch', 'MineGameChecks', M + ['-Part', 'Batch', '-Seeds', '11']),
    ('ResourceSurvey', 'ResourceSurveyChecks', G),
    ('ShopRouteLevel', 'ShopRouteLevelChecks', G),
    ('ShopRow', 'ShopRowChecks', F),
    ('UpdateFile', 'UpdateFileChecks', []),
    ('BlueprintUpgrade', 'BlueprintUpgradeChecks', F),
    ('PowerPlant', 'PowerPlantChecks', F),
    ('DualTarget-belts', 'DualTargetChecks', F + ['-Part', 'belts']),
    ('DualTarget-sorters', 'DualTargetChecks', F + ['-Part', 'sorters']),
    ('SpecialSupply', 'SpecialSupplyChecks', F),
    ('Geometry', 'GeometryChecks', F),
    ('SheetFlow', 'SheetFlowChecks', F),
    ('CoatedRows', 'CoatedRowsChecks', F),
    ('StarterSet', 'StarterSetChecks', F + ['-Levels', '0,1,2']),
    ('OddTech', 'StarterSetChecks', F + ['-Odd', '-Cases', '0,3,4']),
    ('OddTech-yellow-30', 'StarterSetChecks', F + ['-Odd', '-Cases', '1']),
    ('OddTech-yellow-60', 'StarterSetChecks', F + ['-Odd', '-Cases', '2']),
    ('Optimization-search', 'OptimizationChecks', F + ['-Only', 'ChainTests.SearchOptionChecks']),
    ('Optimization-facility', 'OptimizationChecks', F + ['-Only', 'ChainTests.FacilityChecks']),
]

# These read source files as text or test the finished plugin, and what they read is not listed anywhere. verify.ps1 starts two programs of
# the old .NET first, which the recorder cannot look into. So all of these run every time.
ALWAYS = {'verify-core', 'Ui', 'ShopWorkbench', 'ProductionWorkspace', 'Catalog', 'UpdateFile'}

# Shops of up to 23 buildings, planned about forty times. After a change to the shops or to the way sheets are laid out, run the full test.
SHOP_PARTS = ['choice-5-metal', 'choice-5-parts', 'choice-23-iron', 'choice-23-strange', 'raw-small', 'raw-23-belt', 'raw-23-tower', 'many-feeds']

# The dear shops take a minute each, so a process gets only a few.
SHOP_SPLIT = 23
# Steps that plan with helper threads, as in the game, and how many cores they count for. All others plan in turn.
THREADS = {'Parallel': 4, 'ShopRow-same': 4, 'speed': 1, 'MineGame-lines': 4, **{f'MineGame-lines-{i}': 6 for i in (11, 12, 13, 14)}, 'MineGame-rings-11': 4, 'MineGame-rings-12': 4}

LONG = [
    ('MineGame-work', 'MineGameChecks', M + ['-Part', 'Work', '-Seeds', '12']),
    ('MineGame-rules', 'MineGameChecks', M + ['-Part', 'Rules', '-Seeds', '11']),
    ('MineGame-batch-2', 'MineGameChecks', M + ['-Part', 'Batch', '-Seeds', '12,13']),
    ('MineGame-near', 'MineGameChecks', M + ['-Part', 'Near', '-Seeds', '11']),
    ('MineGame-haul', 'MineGameChecks', M + ['-Part', 'Haul', '-Seeds', '11']),
    ('MineGame-haul-mid', 'MineGameChecks', M + ['-Part', 'Haul', '-Seeds', '12', '-Speed', '1.4']),
    ('MineGame-haul-late', 'MineGameChecks', M + ['-Part', 'Haul', '-Seeds', '11', '-Speed', '2.6']),
    *[(f'MineGame-lines-{i}', 'MineGameChecks', M + ['-Part', 'Lines', '-Seeds', str(i), '-Fields', '20' if i == 11 else '24']) for i in (11, 12, 13, 14)],
    ('MineGame-13', 'MineGameChecks', M + ['-Seeds', '13', '-Fields', '10']),
    *[(f'MineGame-rings-{i}', 'MineGameChecks', M + ['-Part', 'Rings', '-Seeds', str(i), '-Fields', '9']) for i in (11, 12)],
    *[(f'MineGame-deploy-{i}', 'MineGameChecks', M + ['-Part', 'Deploy', '-Seeds', str(i), '-Fields', '1']) for i in (11, 13)],
    ('MineGame-wire-1', 'MineGameChecks', M + ['-Part', 'Wire', '-Seeds', '11,12']),
    ('MineGame-wire-2', 'MineGameChecks', M + ['-Part', 'Wire', '-Seeds', '13,14']),
    *[('DualTarget-' + p, 'DualTargetChecks', F + ['-Part', p]) for p in SHOP_PARTS],
    ('verify-upgrade', 'verify', G + ['-Only', 'ChainTests.UpgradeTests']),
    ('verify-chain', 'verify', G + ['-Only', 'ChainTests.Run']),
    ('verify-network', 'verify', G + ['-Only', 'ChainTests.NetworkTests']),
    ('SorterCapacity-regular-InGame', 'SorterCapacityChecks', F + ['-RegularTechnology', '-Inventory', 'InGame', '-OutputDirectory', '{out}/sorter-r-in']),
    ('SorterCapacity-InGame', 'SorterCapacityChecks', F + ['-Inventory', 'InGame', '-OutputDirectory', '{out}/sorter-in']),
    ('SorterCapacity-regular-Offline', 'SorterCapacityChecks', F + ['-RegularTechnology', '-Inventory', 'Offline', '-OutputDirectory', '{out}/sorter-r-off']),
    ('SorterCapacity-Offline', 'SorterCapacityChecks', F + ['-Inventory', 'Offline', '-OutputDirectory', '{out}/sorter-off']),
    ('EarlySupply', 'EarlySupplyChecks', F + ['-Only', 'ChainTests.EarlySupplyChecks']),
    ('EarlySupply-sheets', 'EarlySupplyChecks', F + ['-Only', 'ChainTests.EarlySheetChecks']),
    ('EarlySupply-levels', 'EarlySupplyChecks', F + ['-Only', 'ChainTests.HandLevelChecks']),
    ('ModuleSupply', 'ModuleSupplyChecks', F),
    ('StarterShop', 'StarterShopChecks', F + ['-Blueprints', '{out}/starter']),
    ('Optimization-plans', 'OptimizationChecks', F + ['-Only', 'ChainTests.OptimizationChecks']),
    ('Optimization-pool', 'OptimizationChecks', F + ['-Only', 'ChainTests.CacheRuleChecks']),
    ('Optimization-cold', 'OptimizationChecks', F + ['-Only', 'ChainTests.CacheColdChecks']),
    ('Optimization-scale', 'OptimizationChecks', F + ['-Only', 'ChainTests.ScaleChecks']),
    ('Parallel', 'ParallelChecks', F),
    ('PlanShelf', 'PlanShelfChecks', F),
    ('Inlet', 'InletChecks', F),
    ('Inlet-tower', 'InletChecks', F + ['-Sheets', '0']),
    ('Inlet-mixed', 'InletChecks', F + ['-Sheets', '1']),
    ('Inlet-tower-z1', 'InletChecks', F + ['-Sheets', '2']),
    ('Inlet-mixed-z1', 'InletChecks', F + ['-Sheets', '3']),
    ('ProcessMerge-partial', 'ProcessMergeChecks', F + ['-Directory', '{out}/pm-partial', '-Inventory', 'Partial']),
    ('ProcessMerge-depth-4', 'ProcessMergeChecks', F + ['-Directory', '{out}/pm-4', '-Depths', '4', '-Limits', '-1']),
    ('ProcessMerge-depth-5', 'ProcessMergeChecks', F + ['-Directory', '{out}/pm-5', '-Depths', '5', '-Limits', '-1']),
    ('ProcessMerge-depth-6', 'ProcessMergeChecks', F + ['-Directory', '{out}/pm-6', '-Depths', '6', '-Limits', '-1']),
    ('ProcessMerge-Normal', 'ProcessMergeChecks', F + ['-Directory', '{out}/pm-n', '-Technology', 'Normal']),
    ('ProcessMerge-Fog', 'ProcessMergeChecks', F + ['-Directory', '{out}/pm-f', '-Technology', 'Fog']),
    ('ProcessMerge-pinned', 'ProcessMergeChecks', F + ['-Directory', '{out}/pm-p', '-Technology', 'Pinned']),
    ('ProcessMerge-low', 'ProcessMergeChecks', F + ['-Directory', '{out}/pm-l', '-Technology', 'Fog', '-Inventory', 'Offline', '-Depths', '3', '-Limits', '-1']),
    # 92 shops, some of them in each process; -Samples 4 draws 294 and takes hours
    *[(f'ShopCombination-{i}', 'ShopCombinationChecks', F + ['-Mixed', '-SixHourProbe', '-Samples', '1', '-Part', str(i), '-Parts', str(SHOP_SPLIT), '-Report', f'{{out}}/shops-{i}.tsv']) for i in range(SHOP_SPLIT)],
    ('Latitude-0', 'LatitudeChecks', F + ['-Zone', '0']),
    ('Latitude-1', 'LatitudeChecks', F + ['-Zone', '1']),
    ('Latitude-2', 'LatitudeChecks', F + ['-Zone', '2']),
    ('Latitude-3', 'LatitudeChecks', F + ['-Zone', '3']),
    ('SharedFeed', 'SharedFeedChecks', F + ['-OutputDirectory', '{out}/sharedfeed']),
    ('Topology', 'TopologyChecks', F + ['-Output', '{out}/topology']),
    ('Steel', 'SteelChecks', F),
    ('ShopPort', 'ShopPortChecks', F),
    ('ShopRow-sheet', 'ShopRowChecks', F + ['-Part', 'Sheet']),
    ('ShopRow-close', 'ShopRowChecks', F + ['-Part', 'Close']),
    ('ShopRow-same', 'ShopRowChecks', F + ['-Part', 'Same']),
    ('Matrix', 'MatrixChecks', F),
    ('ShopEquipment', 'ShopEquipmentChecks', F + ['-Blueprints', '{out}/shop']),
    ('StarterMatrix', 'StarterMatrixChecks', F),
    ('StarterSet-late', 'StarterSetChecks', F + ['-Levels', '3,4']),
]

# measures times: runs beside the others first, and once more by itself when that failed
ALONE = [('Optimization-cache', 'OptimizationChecks', F + ['-Only', 'ChainTests.CacheChecks'])]

# FC_BAG: plan as the plugin does in a game, here with an empty bag. Without it the search goes other ways and draws a sheet that no player gets.
EARLY = {'FC_BAG': '0', 'SIM_CARRY': '25', 'SIM_SPEED': '8', 'SIM_STACK': '1'}
LATE = {'FC_BAG': '0', 'FC_LATE': '1'}
# Most ground that belts and machines may close in, in percent of a sheet: the largest piece, and all pieces of 7 by 7 cells and more.
RINGED = (7, 15)
# the lowest and the highest grid row of a zone, 0.36 degrees each; around the equator they are -80 to 80
ROWS = {1: {'FC_ZONE': '1', 'SIM_ROW': '81', 'SIM_ROWTOP': '130'}, 2: {'FC_ZONE': '2', 'SIM_ROW': '131', 'SIM_ROWTOP': '180'}}
ZONES = {0: '0–29°', 1: '29–47°', 2: '47–65°'}


def order(name, item, rate, late, zone=0, drone=None, minutes=60, whole=False, note='', more=None, both=False, copies=1, paste=1):
    env = dict(LATE if late else EARLY)
    env.update(ROWS.get(zone, {}))
    if drone:
        env['SIM_CARRY'] = str(drone)
    env.update(more or {})
    if copies > 1:
        env['SIM_COPIES'] = str(copies)
    return {'id': name, 'item': item, 'rate': rate, 'late': late, 'zone': zone, 'minutes': minutes, 'whole': whole, 'note': note, 'env': env, 'both': both, 'copies': copies, 'paste': paste}


# id, item, per minute, late research, latitude zone, goods per drone
QUICK_ORDERS = [
    order('blue-120', 6001, 120, False),
    order('red-60', 6002, 60, False),
    order('yellow-120', 6003, 120, False),
    order('purple-120', 6004, 120, False),
    order('green-60', 6005, 60, False),
]
# A player who has everything but the buildings of the Dark Fog: other machines, and with them another sheet.
GAME = {'FC_BAG': '99999', 'FC_LOCK': '2318+2319+2902'}
CLOSED = {'FC_DOCK': '1', 'FC_CLOSED': '1', 'SIM_GUEST': '1'}
RIVAL = {**CLOSED, 'FC_LOCK': '2318+2319+2902'}
# what a new plan starts with: the supply is up to the planner, and intermediates stay out of the towers
START = {'FC_DOCK': '0', 'FC_CLOSED': '1'}
# `both`: also built from the last part to the first. The tower that stands first is served first, so one way may hide what the other shows.
LONG_ORDERS = [
    order('white-60', 6006, 60, True, minutes=180, whole=True, both=True),  # every step just meets its rate, so a pause shows for hours
    order('white-60-fixed', 6006, 60, True, minutes=180, whole=True, note='固定堆叠', more={'FC_STACK': 'fixed'}),
    order('white-60-game', 6006, 60, True, minutes=110, whole=True, both=True, note='没有黑雾建筑', more=GAME),
    order('white-120', 6006, 120, True, minutes=180, whole=True),
    order('white-1000', 6006, 1000, True),
    order('green-1000', 6005, 1000, True),
    order('purple-1000', 6004, 1000, True),
    order('yellow-1000', 6003, 1000, True),
    order('chip-60', 1305, 60, True),
    order('rocket-60', 1503, 60, True),
    order('purple-500-mid', 6004, 500, True, drone=50, note='中期运输机', more={'SIM_SPEED': '22.4'}),
    order('purple-1000-z1', 6004, 1000, True, 1, 100),
    order('green-1000-z1', 6005, 1000, True, 1, 100),
    order('purple-1000-z2', 6004, 1000, True, 2, 100),
    # proliferator: on every step, and only where it pays
    order('yellow-1000-spray', 6003, 1000, True, note='全部喷涂', more={'FC_SPRAY': '1'}),
    order('yellow-1000-spray-z1', 6003, 1000, True, 1, 100, note='按需喷涂', more={'FC_SPRAY': '1', 'FC_SPRAY_PICK': '1'}),
    # the coaters stand close to the towers of the next module, on sheets as tall as the zone
    order('white-300-spray', 6006, 300, True, note='全部喷涂', more={'FC_SPRAY': '1'}),
    order('white-1000-spray', 6006, 1000, True, note='全部喷涂', more={'FC_SPRAY': '1'}),
    order('plane-filter-240-spray', 1304, 240, True, note='全部喷涂', more={'FC_SPRAY': '1'}),
    order('warper-600-spray-z2', 1210, 600, True, 2, 100, minutes=120, note='按需喷涂', more={'FC_SPRAY': '1', 'FC_SPRAY_PICK': '1'}),
    # entries picked by hand: water on belts, the rest by tower
    order('purple-1000-belt', 6004, 1000, True, note='水走传送带', more={'FC_IN': '1000:1'}),
    order('purple-1000-belt-z1', 6004, 1000, True, 1, 100, note='水走传送带', more={'FC_IN': '1000:1'}),
    # climbs for an hour and swings between 930 and 1000 until the second one, so it is judged after two
    order('white-1000-belt', 6006, 1000, True, minutes=120, whole=True, note='水走传送带', more={'FC_IN': '1000:1'}),
    # interstellar towers for what comes from outside, planetary ones between the modules
    order('warper-180-star', 1210, 180, True, note='星际物流塔', more={'FC_DOCK': '2'}),
    order('warper-180-game', 1210, 180, True, minutes=80, whole=True, both=True, note='星际物流塔，没有黑雾建筑', more={**GAME, 'FC_DOCK': '2'}),
    order('warper-180-lens', 1210, 180, True, minutes=80, whole=True, both=True, note='引力透镜配方，没有黑雾建筑', more={**GAME, 'FC_DOCK': '2', 'FC_RECIPE': '1210:79'}),
    # goods made on the sheet stay out of the towers: whole lines side by side, each with its own ore. Towers beside them
    # ask for these goods and must get none
    order('purple-1000-closed', 6004, 1000, True, minutes=30, whole=True, note='半成品不进塔，旁边有塔抢料', more={'FC_DOCK': '1', 'FC_CLOSED': '1', 'SIM_GUEST': '1'}),
    order('purple-500-closed-star', 6004, 500, True, minutes=30, whole=True, copies=2, note='星际塔，半成品不进塔，同图两份', more={'FC_DOCK': '2', 'FC_CLOSED': '1', 'SIM_GUEST': '1'}),
    order('purple-60-closed-star', 6004, 60, True, minutes=40, whole=True, note='两座星际塔共用翘曲器，半成品不进塔，水走传送带', more={'FC_DOCK': '2', 'FC_CLOSED': '1', 'FC_IN': '1000:1', 'SIM_GUEST': '1'}),
    order('yellow-1000-closed-belt', 6003, 1000, True, note='全部传送带', more={'FC_BELT': '1', 'FC_CLOSED': '1'}),
    # too long for one block of rows: cut into sections that hand on by belt
    order('green-60-closed', 6005, 60, True, minutes=40, whole=True, both=True, note='长线分段，半成品不进塔，旁边有塔抢料', more=CLOSED),
    order('white-60-closed', 6006, 60, True, minutes=80, whole=True, both=True, note='长线分段，半成品不进塔，旁边有塔抢料', more=CLOSED),
    order('white-60-closed-game', 6006, 60, True, minutes=60, whole=True, note='长线分段，半成品不进塔，没有黑雾建筑', more=RIVAL),
    order('white-30-closed', 6006, 30, True, minutes=80, whole=True, note='长线分段，半成品不进塔', more=CLOSED),
    order('green-60-closed-z1', 6005, 60, True, 1, 100, minutes=60, whole=True, note='长线分段，半成品不进塔', more=CLOSED),
    order('white-60-closed-z1', 6006, 60, True, 1, 100, minutes=80, whole=True, note='长线分段，半成品不进塔', more=CLOSED),
    order('green-60-closed-z2', 6005, 60, True, 2, 100, minutes=60, whole=True, paste=2, note='同一张图贴 2 份，半成品不进塔', more=CLOSED),
    order('green-60-closed-early', 6005, 60, False, minutes=60, whole=True, note='长线分段，半成品不进塔，紫糖科技', more={**CLOSED, 'FC_TECH': '4'}),
    order('rocket-60-closed', 1503, 60, True, minutes=40, whole=True, note='长线分段，半成品不进塔，旁边有塔抢料', more=CLOSED),
    order('miner-6-closed', 2316, 6, True, minutes=40, whole=True, note='长线分段，半成品不进塔，旁边有塔抢料', more=CLOSED),
    # what the panel starts with. A short line stays on belts, a long one brings in its ore by tower
    order('yellow-120-start', 6003, 120, True, minutes=40, whole=True, note='默认设置', more=START),
    order('purple-120-start', 6004, 120, True, minutes=40, whole=True, note='默认设置', more=START),
    order('purple-60-start-mid', 6004, 60, False, note='默认设置，黄糖科技', more={**START, 'FC_TECH': '3'}),
    order('green-120-start', 6005, 120, True, minutes=60, whole=True, note='默认设置', more={**START, 'SIM_GUEST': '1'}),
    order('white-120-start', 6006, 120, True, minutes=80, whole=True, note='默认设置', more={**START, 'SIM_GUEST': '1'}),
    order('green-1000-closed', 6005, 1000, True, minutes=60, whole=True, note='一张放下，半成品不进塔', more=CLOSED),
    # more than one sheet holds: the same sheet several times over, simulated once
    order('white-1000-closed', 6006, 1000, True, minutes=80, whole=True, paste=2, note='同一张图贴 2 份，半成品不进塔', more=CLOSED),
    order('rocket-180-closed', 1503, 180, True, minutes=50, whole=True, paste=2, note='同一张图贴 2 份，半成品不进塔', more=CLOSED),
    order('purple-1000-closed-z1', 6004, 1000, True, 1, 100, minutes=40, whole=True, paste=2, note='同一张图贴 2 份，半成品不进塔', more=CLOSED),
    order('purple-500-start-belt', 6004, 500, True, minutes=40, whole=True, note='默认设置，水走传送带', more={**START, 'FC_IN': '1000:1', 'SIM_GUEST': '1'}),
    # a blueprint limit of 3600 parts asks for smaller sheets
    order('green-60-closed-limit', 6005, 60, True, minutes=60, whole=True, paste=2, note='蓝图最多 3000 件，同一张图贴 2 份', more={**CLOSED, 'FC_LIMIT': '3000'}),
    # the recommended first goals, with no more technology than their matrix takes
    order('start-blue', 6001, 60, False, note='开局科技', more={'FC_TECH': '0'}),
    order('start-red', 6002, 60, False, note='蓝糖科技', more={'FC_TECH': '1'}),
    order('start-yellow', 6003, 60, False, note='红糖科技', more={'FC_TECH': '2'}),
    order('start-purple', 6004, 60, False, note='黄糖科技', more={'FC_TECH': '3'}),
    order('start-green', 6005, 60, False, note='紫糖科技', more={'FC_TECH': '4'}),
]

# Orders that have no place. The panel shows the reason and offers a way out, and never draws another kind of plan instead.
REFUSED = [
    {'id': 'white-z2', 'title': '白糖 60/分 · 47–65° · 放不下，说明原因', 'item': 6006, 'rate': 60, 'env': {**LATE, **START, 'FC_ZONE': '2'}, 'says': '南北纬 47–65° 放不下'},
    {'id': 'green-z3', 'title': '绿糖 60/分 · 65–76° · 放不下，说明原因', 'item': 6005, 'rate': 60, 'env': {**LATE, **CLOSED, 'FC_ZONE': '3'}, 'says': '南北纬 65–76° 放不下'},
]

# `quick`: also in the quick run. The others take minutes to plan.
# Shops that run in the game until one stack of every building is on its shelf. Not slower than the forecast shown to the player.
SHOPS = [
    {'id': 'shop-ore', 'quick': True, 'title': '超市 16 种建筑 · 只送矿石，两种走配送箱', 'item': 2001, 'rate': 1, 'minutes': 150, 'env': {
        **LATE, 'FC_DOCK': '0', 'FC_SHOP': '2001+2011+2012+2101+2201+2202+2203+2204+2205+2301+2302+2303+2308+2309+2313+2901',
        'FC_SHOP_FROM': '1', 'FC_IN': '1002:2+1003:2'}},
    # what a player picked on 2026-12-26: nearly everything of the late game, brought in by interstellar towers
    {'id': 'shop-tower', 'title': '超市 23 种建筑 · 星际塔供料', 'item': 2003, 'rate': 1, 'minutes': 90, 'env': {
        **LATE, 'FC_BAG': '99999', 'FC_LOCK': '2316+2317+2318+2319+2902', 'FC_DOCK': '2', 'FC_SHOP_FROM': '2',
        'FC_SHOP': '2003+2014+2102+2103+2104+2105+2106+2201+2202+2205+2211+2212+2301+2302+2305+2306+2307+2308+2309+2310+2311+2312+2313'}},
    # The stages of a game, from the first hour to every building, each with the sorters a player may insist on.
    {'id': 'shop-9', 'quick': True, 'title': '超市 9 种建筑 · 开局', 'item': 2001, 'rate': 1, 'minutes': 40, 'env': {
        'FC_BAG': '99999', 'FC_LOCK': '2316+2317+2318+2319+2902+2012+2020+2030+2106+2202+2204+2205+2306+2307+2308+2309+2313+2002+2003+2013+2102+2103+2107+2206+2208+2213+2304+2311+2314+2014+2040+2104+2105+2209+2210+2212+2310+2305+2312+2315+2211',
        'FC_DOCK': '0', 'FC_SHOP_FROM': '0', 'FC_SHOP': '2001+2011+2101+2201+2203+2301+2302+2303+2901'}},
    # Dear goods with seven rows of refineries. In one drawing the hydrogen of five rows had nowhere to go: 76 minutes instead of 13.
    {'id': 'shop-5', 'title': '超市 5 种建筑 · 物流站、采集器和高级带爪', 'item': 2003, 'rate': 1, 'minutes': 30, 'env': {
        **LATE, 'FC_BAG': '99999', 'FC_LOCK': '2316+2317+2318+2319+2902', 'FC_DOCK': '0', 'FC_SHOP_FROM': '0', 'FC_SHOP': '2003+2014+2103+2104+2105'}},
    # The simulator builds in the order that starves the shelf of a building that another one is made of: 99 minutes with a belt between the two.
    {'id': 'shop-parts', 'quick': True, 'title': '超市 13 种建筑 · 外接零件，全由物流塔送', 'item': 2001, 'rate': 1, 'minutes': 20, 'env': {
        **LATE, 'FC_DOCK': '0', 'FC_SHOP_FROM': '2', 'FC_SHOP': '2105+2104+2103+2040+2206+2208+2209+2212+2201+2202+2203+2204+2205',
        'FC_IN': '+'.join(f'{i}:3' for i in (1106, 1404, 1303, 1103, 1205, 2207, 1406, 1206, 1201, 1107, 1105, 1125, 1401, 1202, 1101, 1104, 1301, 1108, 1113))}},
    {'id': 'shop-33', 'title': '超市 33 种建筑 · 全用 I 级设备', 'item': 2001, 'rate': 1, 'minutes': 60, 'env': {
        'FC_BAG': '99999', 'FC_LOCK': '2316+2317+2318+2319+2902+2014+2040+2104+2105+2209+2210+2212+2310+2305+2312+2315+2211',
        'FC_DOCK': '0', 'FC_SHOP_FROM': '1', 'FC_GEAR': '1,1,1,1,1', 'FC_SHOP': '2001+2002+2003+2011+2012+2013+2020+2030+2101+2102+2103+2106+2107+2201+2202+2203+2204+2205+2206+2208+2213+2301+2302+2303+2304+2306+2307+2308+2309+2311+2313+2314+2901'}},
    {'id': 'shop-45', 'title': '超市 45 种建筑 · 星际塔供料，指定集装分拣器', 'item': 2001, 'rate': 1, 'minutes': 100, 'env': {
        **LATE, 'FC_BAG': '99999', 'FC_LOCK': '2316+2317+2318+2319+2902', 'FC_DOCK': '2', 'FC_SHOP_FROM': '5', 'FC_GEAR': '0,4,0,0,0',
        'FC_SHOP': '2001+2002+2003+2011+2012+2013+2014+2020+2030+2040+2101+2102+2103+2104+2105+2106+2107+2201+2202+2203+2204+2205+2206+2208+2209+2210+2211+2212+2213+2301+2302+2303+2304+2305+2306+2307+2308+2309+2310+2311+2312+2313+2314+2315+2901'}},
]

# The same product at several rates, planned only. A smaller order must not need clearly more than a larger one.
SWEEPS = [
    ('warper', '空间翘曲器 90–180/分', 1210, [90, 100, 120, 150, 180], {**LATE, 'FC_DOCK': '2'}),
    ('purple', '紫糖 120–360/分', 6004, [120, 180, 240, 360], LATE),
    ('closed', '紫糖 125–333/分，半成品不进塔', 6004, [125, 333], {**LATE, 'FC_DOCK': '1', 'FC_CLOSED': '1'}),
    ('white', '白糖 30–120/分', 6006, [30, 60, 90, 120], LATE),
]

# Most seconds until the first sheet, two orders side by side at the end of a full run and the longest first. Half as much again as version 0.4.7 took on
# a laptop that was saving power, which is twice as slow as when it is not.
SPEED = {'white-1000': 25, 'purple-1000-closed': 22, 'purple-1000-z1': 18, 'white-60': 10, 'yellow-120': 5}

# What the medium run does beside the quick one: about a quarter of the full run, chosen so that every kind of sheet, latitude, supply and
# technology comes up once and the dear shops do not. It takes the place of no full run. New steps are not in it unless they are named here.
MEDIUM = {
    'verify-upgrade', 'verify-chain', 'verify-network', 'SorterCapacity-InGame', 'EarlySupply', 'EarlySupply-sheets', 'EarlySupply-levels', 'ModuleSupply',
    'StarterShop', 'Optimization-plans', 'Optimization-pool', 'Optimization-scale', 'Parallel', 'Inlet', 'Inlet-tower', 'ProcessMerge-partial', 'ProcessMerge-low',
    'Latitude-0', 'Latitude-2', 'Latitude-3', 'SharedFeed', 'Topology', 'Steel', 'ShopPort', 'ShopRow-sheet', 'ShopRow-close', 'Matrix', 'ShopEquipment', 'StarterMatrix', 'StarterSet-late',
    *(f'ShopCombination-{i}' for i in (9, 10, 11, 14, 15, 20, 21, 22)),  # the cheap ones, 32 of the 92 shops
    # orders: open lines, sprayed, by belt, high up, with interstellar towers, closed ones, what the panel starts with and the first goals
    'white-60', 'white-1000', 'yellow-1000', 'chip-60', 'purple-500-mid', 'purple-1000-z1', 'purple-1000-z2', 'yellow-1000-spray-z1', 'plane-filter-240-spray',
    'warper-600-spray-z2', 'purple-1000-belt', 'warper-180-star', 'warper-180-game', 'purple-60-closed-star', 'yellow-1000-closed-belt', 'green-60-closed',
    'white-60-closed', 'green-60-closed-z1', 'green-60-closed-early', 'miner-6-closed', 'yellow-120-start', 'purple-120-start', 'purple-60-start-mid',
    'green-120-start', 'start-blue', 'start-red', 'start-yellow', 'start-purple', 'start-green',
    'green-z3', 'shop-5', 'closed',  # refused, a shop and a sweep
}

# A step of a quick run that takes more seconds of processor time than this is marked yellow. Whoever adds a slow one has to split it, move it
# to the full run or put it here with a reason, by its name or by how the name begins.
QUICK_MOST = 30
QUICK_KNOWN = {
    'place-': 60, 'sim-': 60,  # reading the game's data takes about 25 of them, however small the sheet is
    'MineGame-lines': 75,  # building the checks and a real planet takes about 20 of them, the seven fields are planned for few machines and for most ore
    'MineGame-11': 45, 'MineGame-batch': 60,  # the same 20, then the game's paste check on every plan; splitting would pay the 20 twice
}

# how the page calls them
TITLES = {
    'speed': '出图耗时', 'source': '取代码', 'engine': '模拟引擎', 'plugin': '整个插件', 'planner': '出图程序', 'simulator': '模拟程序',
    'Ui': '全部页面', 'ShopWorkbench': '超市页面', 'ProductionWorkspace': '生产规划页面', 'Catalog': '产品目录', 'verify-core': '产量计算和方案编码', 'verify-mall': '超市出图', 'verify-bus': '总线出图', 'verify-courier': '配送机', 'verify-upgrade': '机器升级', 'verify-chain': '产线出图', 'verify-network': '供电与物流',
    'MineGame-work': '矿区：旁边有塔、接电、开采', 'MineGame-11': '矿区：真实星球 1', 'MineGame-13': '矿区：真实星球 2', 'MineGame-wire-1': '矿区：远处接电 1', 'MineGame-wire-2': '矿区：远处接电 2',
    'MineGame-lines': '普通采矿机：真实星球', 'MineGame-batch': '勾选几片矿一起部署 1', 'MineGame-batch-2': '勾选几片矿一起部署 2', 'MineGame-rules': '普通采矿机：范围和让开的规则', 'MineGame-near': '普通采矿机：让开已有的建筑', 'MineGame-haul': '普通采矿机：矿石送到出口', 'MineGame-haul-mid': '普通采矿机：送到出口，中期科技', 'MineGame-haul-late': '普通采矿机：送到出口，带子运不完',
    **{f'MineGame-rings-{i}': f'普通采矿机：围一圈 {i - 10}' for i in (11, 12)}, 'MineGame-deploy-11': '整颗星球一起部署 1', 'MineGame-deploy-13': '整颗星球一起部署 2',
    **{f'MineGame-lines-{i}': f'普通采矿机：真实星球 {i - 10}' for i in (11, 12, 13, 14)},
    'SiteSearch': '找空地', 'Review': '以前修过的问题', 'DiagnosticClosedLoop': '诊断', 'LineMeter': '产线计量', 'SheetFlow': '图纸流向', 'CoatedRows': '喷涂共轨', 'StarterSet': '推荐目标', 'OddTech': '跳着点科技，非默认偏好', 'StarterSet-late': '推荐目标，中后期', 'SiteSteps': '施工跟进', 'ResourceSurvey': '本星矿产',
    'ShopRouteLevel': '超市合成路线', 'UpdateFile': '更新替换', 'BlueprintUpgrade': '蓝图升降级', 'PowerPlant': '发电阵列', 'DualTarget-belts': '双产物，传送带', 'DualTarget-sorters': '双产物，分拣器',
    'DualTarget-choice-5-metal': '超市 5 种，铁铜自选来源', 'DualTarget-choice-5-parts': '超市 5 种，零件自选来源', 'DualTarget-choice-23-iron': '超市 23 种，铁自选来源',
    'DualTarget-choice-23-strange': '超市 23 种，奇异物质自选来源', 'DualTarget-raw-small': '小超市只进原料', 'DualTarget-raw-23-belt': '超市 23 种只进原料，传送带',
    'DualTarget-raw-23-tower': '超市 23 种只进原料，物流塔', 'DualTarget-many-feeds': '超市原料比塔位多一种', 'guard': '不该提交的文件', 'selftest': '测试台自己',
    'OddTech-yellow-30': '跳着点科技，黄糖 30', 'OddTech-yellow-60': '跳着点科技，黄糖 60',
   
    'SpecialSupply': '特殊原料', 'Geometry': '图纸碰撞', 'Optimization-search': '选图规则', 'Optimization-facility': '用电与塔位',
    'Optimization-plans': '选图结果', 'Optimization-scale': '大产量出图', 'Optimization-cache': '缓存与耗时', 'Optimization-pool': '缓存规则', 'Optimization-cold': '缓存与重新搜索一致', 'EarlySupply': '前期供料', 'EarlySupply-sheets': '前期大图', 'EarlySupply-levels': '手选等级', 'ModuleSupply': '物流塔供料',
    'StarterShop': '前期超市', 'Parallel': '并行出图', 'PlanShelf': '已出的图', 'Inlet': '指定入口', 'Inlet-tower': '指定物流塔的大图', 'Inlet-mixed': '混接的大图', 'Inlet-tower-z1': '指定物流塔的高纬大图', 'Inlet-mixed-z1': '混接的高纬大图', **{f'ShopCombination-{i}': f'超市组合 {i + 1}/{SHOP_SPLIT}' for i in range(SHOP_SPLIT)}, 'SharedFeed': '共用进料', 'Topology': '连线',
    'Steel': '钢材', 'ShopPort': '超市入口', 'ShopRow': '货架取货的先后', 'ShopRow-sheet': '超市的排布', 'ShopRow-close': '超市零件段排紧', 'ShopRow-same': '超市出图与线程数无关', 'Matrix': '矩阵', 'ShopEquipment': '超市设备', 'StarterMatrix': '前期矩阵',
    'SorterCapacity-Offline': '分拣器运力 1', 'SorterCapacity-InGame': '分拣器运力 2', 'SorterCapacity-regular-Offline': '分拣器运力 3', 'SorterCapacity-regular-InGame': '分拣器运力 4',
    'ProcessMerge-partial': '工序合并 1', 'ProcessMerge-depth-4': '工序合并 2', 'ProcessMerge-depth-5': '工序合并 3', 'ProcessMerge-depth-6': '工序合并 4',
    'ProcessMerge-Normal': '工序合并 5', 'ProcessMerge-Fog': '工序合并 6', 'ProcessMerge-pinned': '工序合并 7', 'ProcessMerge-low': '工序合并 8',
    'Latitude-0': '自己划的纬度', 'Latitude-1': '纬度 29–47°', 'Latitude-2': '纬度 47–65°', 'Latitude-3': '纬度 65–76°',
}
ITEMS = {6001: '蓝糖', 6002: '红糖', 6003: '黄糖', 6004: '紫糖', 6005: '绿糖', 6006: '白糖', 1210: '空间翘曲器', 1304: '位面过滤器', 1305: '量子芯片', 1503: '小型运载火箭'}
