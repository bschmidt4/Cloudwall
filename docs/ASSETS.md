# Third-party assets and code

Everything we did not make ourselves is listed here before it is committed. Steam needs us to hold
the rights to all of it.

| Name | Used for | Source | License |
|---|---|---|---|
| LiteNetLib | Networking | https://github.com/RevenantX/LiteNetLib | MIT |
| Concentus (Opus) | Packing voices | https://github.com/lostromb/concentus | BSD, 3 clauses. The text in `game/licenses/` must come with the game |
| Microsoft.Data.Sqlite, SQLite | Saving | https://github.com/dotnet/efcore | MIT, public domain |
| Marcellus | Names, heads of windows, and the title | https://github.com/google/fonts/tree/main/ofl/marcellus | SIL OFL 1.1. The text in `game/licenses/` must come with the game |
| Murecho | All other text | https://github.com/google/fonts/tree/main/ofl/murecho | SIL OFL 1.1. The text in `game/licenses/` must come with the game |
| Models and pictures in `game/assets/models/` and `game/assets/textures/` | People, animals, plants, tools, buildings, ground, sky, icons | Generated with Meshy (https://www.meshy.ai) from our own descriptions, then reduced by our own baker. What was asked for is in `art/`, the files as they came in `art/raw/`, which is not in git | By Meshy's terms, paid plans own what they generate. **To check before release:** the terms of the plan used, and Steam's rule that a game must say on its store page that it contains generated art |
| `game/assets/models/flute.res` | The reed flute | Our own, modelled with Blender by `art/props/flute.py` |
| `game/assets/models/kit.res` | Doors, windows, wells, stalls, furniture and all else on islands that has one size | Our own, modelled with Blender (https://www.blender.org) by `art/kit/kit.py` | Ours. What is made with Blender belongs to whoever made it |
| Sounds in `game/assets/sounds/` | Everything that is heard | Recordings and samples that others gave away, cut and mixed by `tools/Cloudwall.Sounds` as `art/sounds.json` says. Each one with where it is from is listed in `game/licenses/sounds.txt` | CC0 |
| Music in `game/assets/music/` | Menu and exploring | Our own pieces, written down in `art/music/` and played by `tools/Cloudwall.Sounds` on recorded instruments: https://github.com/sgossner/VSCO-2-CE and https://github.com/facebookincubator/Meta-open-sound (only its piano and guitar) | Our own; the recorded instruments are CC0 |
| NVorbis, NLayer, OggVorbisEncoder, Concentus.Oggfile | Reading and writing recordings in `tools/Cloudwall.Sounds`. Not part of the game | https://www.nuget.org | MIT and Microsoft Public License |

Animations of people and animals came with the models from Meshy. The icons of tools, clothes and building pieces are photographs of our models.
