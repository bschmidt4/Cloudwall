# Third-party assets and code

Everything we did not make ourselves is listed here before it is committed. Steam needs us to hold
the rights to all of it.

| Name | Used for | Source | License |
|---|---|---|---|
| LiteNetLib | Networking | https://github.com/RevenantX/LiteNetLib | MIT |
| Concentus (Opus) | Packing voices | https://github.com/lostromb/concentus | BSD, 3 clauses. The text in `game/licenses/` must come with the game |
| Microsoft.Data.Sqlite, SQLite | Saving | https://github.com/dotnet/efcore | MIT, public domain |
| Audiowide | Title and heads of windows | https://github.com/google/fonts/tree/main/ofl/audiowide | SIL OFL 1.1. The text in `game/licenses/` must come with the game |
| Exo 2 | All other text | https://github.com/google/fonts/tree/main/ofl/exo2 | SIL OFL 1.1. The text in `game/licenses/` must come with the game |
| Models and pictures in `game/assets/models/` and `game/assets/textures/` | People, animals, plants, tools, buildings, ground, sky, icons | Generated with Meshy (https://www.meshy.ai) from our own descriptions, then reduced by our own baker. What was asked for is in `art/`, the files as they came in `art/raw/`, which is not in git | By Meshy's terms, paid plans own what they generate. **To check before release:** the terms of the plan used, and Steam's rule that a game must say on its store page that it contains generated art |
| `game/assets/models/kit.res` | Doors, windows, wells, stalls, furniture and all else on islands that has one size | Our own, modelled with Blender (https://www.blender.org) by `art/kit/kit.py` | Ours. What is made with Blender belongs to whoever made it |

Animations of people and animals came with the models from Meshy. The icons of tools, clothes and building pieces are photographs of our models.
