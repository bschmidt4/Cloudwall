my @o;
sub a { push @o, "  { $_[0] }" }
a '"id": "man", "kind": "person", "from": "man-rig", "size": 256, "tall": 1.8';
a '"id": "woman", "kind": "person", "from": "woman-rig", "size": 256, "tall": 1.74';
for (['bandit',1.8],['archer',1.78],['chief',1.9],['trader',1.78],['guard',1.82]) { a qq("id": "$_->[0]", "kind": "person", "from": "$_->[0]-rig", "size": 256, "tall": $_->[1]) }
a '"id": "moves", "kind": "moves", "from": "man-rig-walking,man-rig-running,man-moves,man-moves-2",
    "for": ["man-rig", "woman-rig", "bandit-rig", "archer-rig", "chief-rig", "trader-rig", "guard-rig"], "palms": [-80, 0, 0, 0, 0, 0, 0],
    "names": ["Walking=walk", "Running=run", "Idle=idle", "Regular_Jump=jump", "Fall1=fall", "Swim_Forward=swim", "Swim_Idle=tread", "climbing_up_wall=climb", "Right_Hand_Sword_Slash=slash", "Charged_Axe_Chop=chop", "Archery_Aim_with_Lateral_Scan=aim", "Block1=block", "Roll_Dodge=roll", "Chair_Sit_Idle_M=sit", "Bar_Hang_Idle=hang", "Shot_and_Fall_Backward=die", "Sleep_Normally=sleep"],
    "loops": ["walk", "run", "idle", "fall", "swim", "tread", "climb", "sit", "hang", "sleep"]';
a '"id": "wolf", "kind": "beast", "from": "wolf-rig", "size": 128, "long": 1.75';
for (['rabbit',0.62,64],['boar',1.55,128],['bear',2.35,128],['cat',2.1,128],['horse',2.2,128],['mule',2.0,128]) { a qq("id": "$_->[0]", "kind": "beast", "from": "$_->[0]-rig", "size": $_->[2], "long": $_->[1]) }
for (qw(wolf boar bear cat rabbit horse mule)) { a qq("id": "$_-clips", "kind": "moves", "from": "$_-rig-walking,$_-rig-running", "for": ["$_-rig"], "names": ["Walking=walk", "Running=run"], "loops": ["walk", "run"], "rests": true) }
for (['lizard','long',2.6,128],['scorpion','long',1.9,128],['crawler','wide',1.5,128],['toad','wide',1.4,128],['fowl','tall',0.72,64],['fish','long',0.5,64],['flyer','tall',1.55,128,'"slim": 0.4, "erase": [0, 0.66, 0.36, 1, 1, 1]']) { a qq("id": "$_->[0]", "kind": "prop", "size": $_->[3], "$_->[1]": $_->[2], "turn": [0, 180, 0]).($_->[4] ? ", $_->[4]" : '') }
# tools
sub t { my($id,$len,$grip,$turn,$size)=@_; $size//=64; a qq("id": "$id", "kind": "prop", "size": $size, "long": $len, "turn": [$turn], "grip": $grip) }
my $u='-90, 0, 90'; my $d='90, 0, 90';
t 'axe-stone',.78,.14,$u; t 'axe-iron',.8,.14,$u; t 'pick-iron',.88,.14,$u; t 'shovel',1.2,.3,'90, 0, 0'; t 'hammer',.7,.14,$u; t 'club',.8,.12,$u;
t 'spear-stone',2.1,.42,$u; t 'spear-iron',2.25,.42,$u; t 'sword-stone',.95,.1,$d; t 'sword-iron',1.02,.1,$d; t 'sword-sky',1.1,.1,$u;
a '"id": "bow", "kind": "prop", "size": 64, "long": 1.45, "turn": [-90, 0, 90], "pivot": [0.5, 0.5, 0.5]';
a '"id": "matchlock", "kind": "prop", "size": 128, "long": 1.4, "turn": [0, -90, 0], "pivot": [0.5, 0.45, 0.7]';

a '"id": "glider", "kind": "prop", "size": 128, "wide": 3.2, "turn": [0, 180, 0]';
for (['shield-wood',.72],['shield-shell',.7],['shield-iron',.8]) { a qq("id": "$_->[0]", "kind": "prop", "size": 128, "tall": $_->[1], "turn": [0, 180, 0], "pivot": [0.5, 0.5, 0.5]) }
for (['hat-straw',.46],['cap-iron',.25],['cap-hide',.25],['cap-scale',.25],['cap-sky',.25],['mask-reed',.24]) { a qq("id": "$_->[0]", "kind": "prop", "size": 64, "wide": $_->[1], "turn": [0, 180, 0]) }
# things
sub p { my($id,$k,$v,$size,$x)=@_; a qq("id": "$id", "kind": "prop", "size": $size, "$k": $v, "turn": [0, 180, 0]).($x?", $x":'') }
p 'mushroom','tall',.3,64; p 'lotus','wide',.9,64; p 'boulder','wide',2,128,'"pivot": [0.5, 0.5, 0.5]'; p 'boulder-2','wide',2,128,'"pivot": [0.5, 0.5, 0.5]';
p 'workbench','wide',1.8,128; p 'campfire','wide',1.1,128,'"cut": [0, 0.45]'; p 'chest-ruin','wide',1,128; a '"id": "chest-ruin-base", "kind": "prop", "from": "chest-ruin", "size": 128, "wide": 1, "turn": [0, 180, 0], "cut": [0, 0.66]'; a '"id": "chest-ruin-lid", "kind": "prop", "from": "chest-ruin", "size": 128, "wide": 1, "turn": [0, 180, 0], "cut": [0.66, 1]'; p 'chest-wood','wide',1,128;  
a '"id": "boat", "kind": "prop", "size": 128, "long": 4, "turn": [0, 90, 0]'; a '"id": "oar", "kind": "prop", "size": 64, "long": 2.1, "turn": [90, 0, 0], "pivot": [0.5, 0.5, 0.5]'; p 'tent','wide',2.6,128; p 'stakes','wide',2,128; p 'banner','tall',2.6,128; p 'helm-wheel','wide',1.1,128; p 'engine','tall',1.8,128; p 'mooring-post','tall',2,128; p 'bed','long',2,128; a '"id": "saddle", "kind": "prop", "size": 64, "long": 0.7, "stretch": [0.72, 1, 1]'; p 'rune-stone','tall',2.4,128;
# pictures
a qq("id": "ground-$_", "kind": "ground", "size": 256) for qw(meadow forest highland mountain snow canyon swamp jungle volcanic soil road lava);
a qq("id": "$_", "kind": "ground", "size": 256) for qw(water rock-grey rock-canyon rock-basalt rock-island sky-billow ship-hull);
a qq("id": "$_", "kind": "ground", "size": 128) for qw(ruin bark-oak bark-palm planks beam blocks shingles slate canvas iron log-end wear-hide wear-fur wear-bear wear-iron wear-scale wear-sky wear-toad wear-spotted wear-ember);
a '"id": "sky-clouds", "kind": "ground", "size": 512';
a qq("id": "card-$_", "kind": "card", "size": 128) for qw(oak-leaves pine palm willow twigs grass flowers fern heather dry sedge jungle berries root herb grain reed fruit roots);
a qq("id": "$_", "kind": "card", "size": 128) for qw(moon flame smoke); a qq("id": "$_", "kind": "card", "size": 128, "fill": true) for qw(wing tail);
my @i=("coin, branch, stone, plank, berries, mushroom, root, herb, grain, acorn, pine_cone, raw_meat, trout, carp, moonfin, hide","thick_hide, fang, bear_fur, shell, venom, stone_scale, spotted_hide, toad_skin, ember_hide, reed, lotus, fruit, black_glass, sky_iron, iron_ore, iron","cloud_silk, essence_health, essence_stamina, essence_running, essence_gliding, essence_carrying, saltpeter, sulfur, charcoal, fire_powder, powder_charge, feather, water_flask, meal, stone_shot, cannonball","fur_cloak, bear_cloak, toad_cloak, spotted_cloak, ember_vest, hide_vest, boar_vest, scale_vest, iron_vest, sky_vest, arrow, venom_arrow, glass_arrow, fishing_rod, log, workbench");
for (0..3) { my $n=join ', ', map {"\"$_\""} split /, /,$i[$_]; a sprintf '"id": "icons-%d", "kind": "icons", "size": 64, "names": [%s]', $_+1, $n }
# pictures that a shader picks from by number: see land.gdshaderinc and GrassField.cs
a '"id": "grounds", "kind": "stack", "size": 256, "names": ['.join(', ', map {"\"$_\""} (map {"ground-$_"} qw(meadow forest highland mountain canyon swamp jungle volcanic snow road soil lava)), qw(rock-grey rock-canyon rock-basalt rock-island)).']';
a '"id": "tufts", "kind": "stack", "size": 128, "fill": true, "names": ['.join(', ', map {"\"card-$_\""} qw(grass flowers fern heather dry sedge jungle)).']';
print "[\n".join(",\n",@o)."\n]\n";
