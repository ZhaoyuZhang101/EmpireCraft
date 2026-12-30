# 署名与素材来源 / Credits

## 战声音效 / Battle sounds

`GameResources/sounds/battle/` 下冷兵器的刀剑相击、喊杀、冷兵器环境声，火器的排枪齐射、炮声、火器环境声，用下面这些 CC0 录音加工而成：切段、变调、叠层、按远近压暗、统一响度。加工脚本是 `Tools/SoundForge/battle_forge.py`。其余战声（箭雨、马蹄、近代枪炮、海战）由本模组用代码合成，没有用外部素材。

The cold-steel sword clashes, war cries and ambience, and the black-powder volleys, cannon and ambience in `GameResources/sounds/battle/` are derived from the CC0 recordings below. They were cut, pitch-shifted, layered, distance-filtered and loudness-matched by `Tools/SoundForge/battle_forge.py`. All other battle sounds (arrows, hooves, modern gunfire and shelling, naval) are synthesized by this mod in code and use no external material.

| 素材 / Asset | 作者 / Author | 来源 / Source | 授权 / License | 用在 / Used for |
|---|---|---|---|---|
| 20 Sword Sound Effects (Attacks and Clashes)：`sword_clash.1~10.ogg` | StarNinjas | https://opengameart.org/content/20-sword-sound-effects-attacks-and-clashes | CC0 | `cold_clash_*`、`cold_amb` |
| 20 Sword Sound Effects (Attacks and Clashes)：`sword.1~10.ogg` | StarNinjas | https://opengameart.org/content/20-sword-sound-effects-attacks-and-clashes | CC0 | `cold_clash_7~10`、`cold_amb` |
| Crowd Shouting/Speaking Ambience：`crowd_shouting_0.ogg` | StarNinjas | https://opengameart.org/content/crowd-shoutingspeaking-ambience | CC0 | `cold_warcry_*`、`cold_amb`、`fire_amb` |
| Gunshots：`Black Powder.wav` | kurt | https://opengameart.org/content/gunshots | CC0 | `fire_volley_*`、`fire_amb` |
| Cannon Fire：`cannon_fire_0.ogg` | Thimras | https://opengameart.org/content/cannon-fire | CC0 | `fire_cannon_*` |

StarNinjas 希望署名时附上作者在 OpenGameArt 的主页：https://opengameart.org/users/starninjas ，在此致谢。CC0 不要求署名，这里仍然列出全部作者与出处，以示感谢。

StarNinjas asks for credit with a link to their OpenGameArt profile: https://opengameart.org/users/starninjas. Thank you, StarNinjas. CC0 does not require attribution, but all authors and sources are listed here with thanks.

## 文明乐 / Civilization music

`Music/civ/` 下的曲子取自下面这些 CC0 作品（其中华夏一首另附作者条款，见表），由 `Tools/SoundForge/civ_music_forge.py` 统一了响度、做成循环、重新编码成 OGG Vorbis。除了裁掉首尾静音、首尾交叉淡化以便循环，曲子没有别的改动。

The tracks in `Music/civ/` come from the CC0 works below (the Huaxia track has an extra condition from its author, see the table). `Tools/SoundForge/civ_music_forge.py` loudness-matched them, made them loop and re-encoded them as OGG Vorbis. Apart from trimming leading and trailing silence and crossfading the ends so they loop, the music is unchanged.

| 文件 / File | 曲名 / Title | 作者 / Author | 来源 / Source | 授权 / License |
|---|---|---|---|---|
| `huaxia_1.ogg` | Lotus Pond (Loop)，出自 Chinese Game Music | BiteMe Games | https://bitemegames.itch.io/chinese-game-music | CC0；作者附加：不得转售这份素材 / author's note: "You cannot resell this edit." |
| `japan_1.ogg` | Hot Springs Town | Kistol | https://opengameart.org/content/hot-springs-town | CC0 |
| `japan_2.ogg` | Oriental Somber | Tozan | https://opengameart.org/content/oriental-somber | CC0 |
| `western_1.ogg` | Medieval: The Bard's Tale | RandomMind | https://opengameart.org/content/medieval-the-bards-tale | CC0 |
| `western_2.ogg` | Chant | christislord | https://opengameart.org/content/chant | CC0 |
| `norse_1.ogg` | Viking March | nightm4re | https://opengameart.org/content/viking-march | CC0 |
| `arab_1.ogg` | Desert theme | yd | https://opengameart.org/content/desert-theme | CC0 |
| `arab_2.ogg` | Frozen Desert [1:12] | Dizzy Crow | https://opengameart.org/content/frozen-desert-112 | CC0 |
| `steppe_1.ogg` | Fantasy - Grasslands（Remastered） | Doge | https://opengameart.org/content/fantasy-grasslands | CC0 |
| `india_1.ogg` | Relics of Past | Centurion_of_war | https://opengameart.org/content/relics-of-past | CC0 |
| `america_1.ogg` | Kokopelli's Labyrinth Theme（Main Loop） | Cleyton Kauffman | https://opengameart.org/content/kokopellis-labyrinth-theme | CC0 |
| `america_2.ogg` | Krakatoa | Kistol | https://opengameart.org/content/krakatoa | CC0 |

作者页面上的署名说明照录如下 / Attribution notes from the authors' pages:

- Kokopelli's Labyrinth Theme："Music by Cleyton Kauffman - https://soundcloud.com/cleytonkauffman"
- Krakatoa："Music by Kistol, but credit is not required."
- Hot Springs Town："No credits necessary, though you may credit me as Kistol if you would like."
- Oriental Somber："(CC0) Attribution Optional"
- Desert theme：作者 yd 表示不要求署名，愿意的话可附其 OGA 主页 / the author says credit is not required but a link to their OGA profile is appreciated: https://opengameart.org/users/yd

## 历史边界 / Historical boundaries

`WorldMaps/administrative_boundaries.json`：公元 117 年罗马行省边界，Matthew Polk / DARMC（哈佛大学），依据 Richard J. A. Talbert 主编的 *Barrington Atlas of the Greek and Roman World*（2000）。CC BY-NC-SA 4.0，不得商用。坐标做过简化，部分行省按剧本合并。

Roman provincial boundaries, ca. 117 CE, by Matthew Polk / DARMC, Harvard University, after the *Barrington Atlas of the Greek and Roman World* (2000), ed. Richard J. A. Talbert. CC BY-NC-SA 4.0, non-commercial use only. Coordinates were simplified and some provinces merged to fit the scenario.

https://darmc.harvard.edu/data-availability
