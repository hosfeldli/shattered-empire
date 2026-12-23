# Shattered Empires - the unit sandbag for code-built scenery (artaudit 2026-12-23, user: "improve sandbag designs").
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_sandbag.py -- <Models dir>
# Writes Prop_Sandbag.bytes: one filled sandbag (se_meshkit Asset.sandbag: slumped base, pillow ends, a tied neck) in a
# unit box - length 1 along x, height 1, depth 1, bottom at 0, centred - for CityRenderer's Part.Sandbag, which scales it
# per instance (base perimeter courses, level dressing, upgrade walls). Burlap and mud come from the shader's fabric path.
import sys, os, importlib
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import se_meshkit; importlib.reload(se_meshkit)
from se_meshkit import Asset, PAL, FABRIC
import math
OUT = sys.argv[sys.argv.index('--') + 1] if '--' in sys.argv else os.path.join(os.getcwd(), 'out')
PAL.update({'sandbag': ((.86, .84, .78), FABRIC), 'sandbag_mud': ((.66, .60, .50), FABRIC)})   # the instance colour tints it
a = Asset('Prop_Sandbag')
a.sandbag((0, 0, 0), math.pi / 2, L=.92, W=.92, H=1., key='sandbag', mud=.3, seed=3)
v, t = a.export(os.path.join(OUT, a.name + '.bytes'), ao_radius=.3, ao_rays=12)
print('[sandbag] Prop_Sandbag %d verts %d tris' % (v, t))
