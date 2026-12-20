# 西语机翻说明

照 `Locales/en.json` 翻成西班牙语。工具用法见 `locale_sync.py` 开头。

## 必须遵守（`verify-chunk` 会查）

1. 键名一个字都不改，不增不漏。
2. 值里的 `{0}`、`{1:0.0}`、`{0:+0%;-0%}`、`$actor$`、`<color=#xxxxxx>…</color>`、`\n` 原样保留，个数一致。占位符可以换位置。
3. 开头、结尾的空格保留：这类是代码直接拼在别的字前后的片段。
4. 逗号紧挨着、后面没空格的名单（`A,B,C`）是代码按逗号拆的：项数不变，逗号后仍不加空格。
5. 原文里的汉字原样保留；原文没有汉字，译文也不能出现汉字。
6. 只写译文，不加解释、注释、括号说明。

## 写法

- 不对玩家说话：英文里的 you / your 改成无人称（`se puede…`、不定式）。按钮、短标签用不定式或名词，如 `Declarar guerra`、`Reformas`。
- 专名照英文，不译不改拼法：拼音的人名、地名、国名、朝代名（Han、Zhou、Shanyang、Chang'an）、文化名、日文罗马字。只译通用词：`Duke of Shanyang` → `Duque de Shanyang`。
- 键名含 `suffix` / `prefix` 的，或值本身是一个词、会被代码接在名字前后的，保持片段形式，不要补成句子。
- 短标签尽量短：英文不到 15 个字符的，译文尽量不超过英文的 1.5 倍，必要时用常见缩写。
- `{0}` 这类占位符的性别、单复数不明时用不受性数影响的写法，如 `Gobernante: {0}`，别写死 el / la。
- 语气是历史正剧，书面、简洁；用西班牙和拉美都通用的写法。
- 大小写照西语习惯：标题和按钮只首字母大写（`Gran secretaría` 可以，专有机构名首字母都大写也可以，同一批里保持一致）。
- JSON 里的英文双引号要写成 `\"`，或改用 `«»`。

## 术语表

| English | Español |
|---|---|
| realm / kingdom | reino |
| state | estado |
| empire / emperor / empress | imperio / emperador / emperatriz |
| ruler | gobernante |
| court | corte |
| faction | facción |
| title / de jure | título / de iure |
| legitimacy | legitimidad |
| Mandate (of Heaven) | Mandato (del Cielo) |
| renown / prestige | renombre / prestigio |
| claim | reclamación |
| demands | demandas |
| favour / grievance / grudge | favor / agravio / rencor |
| treasury / tax | tesoro / impuesto |
| clan / great clans / local magnates | clan / grandes clanes / magnates locales |
| house / dynasty | casa / dinastía |
| culture / religion / faith | cultura / religión / fe |
| control (decrees reaching a place) | control |
| vassal / tributary / tribute | vasallo / tributario / tributo |
| suzerain / overlord | soberano |
| army / troops / corps / front / battle | ejército / tropas / cuerpo de ejército / frente / batalla |
| general | general |
| military governor | gobernador militar |
| Area Commander | comandante de área |
| peerage | título nobiliario |
| office / official(s) | cargo / funcionario(s) |
| minister / chancellor / cabinet | ministro / canciller / gabinete |
| Grand Secretariat | Gran Secretaría |
| Six Ministries / Three Departments / Nine Ministers / Three Excellencies | Seis Ministerios / Tres Departamentos / Nueve Ministros / Tres Excelencias |
| memorial (petition to the throne) | memorial |
| Vermilion (imperial endorsement) | rúbrica bermellón |
| decision / institution / reform | decisión / institución / reforma |
| ideology / party | ideología / partido |
| Diet / parliament / senate / constitution | Dieta / parlamento / senado / constitución |
| Son of Heaven | Hijo del Cielo |
| Empress Dowager | emperatriz viuda |
| Consort Kin | parientes consortes |
| eunuchs | eunucos |
| royal kin / imperial clan | parientes reales / clan imperial |
| heir / crown prince | heredero / príncipe heredero |
| prince / king / duke / marquis / count | príncipe / rey / duque / marqués / conde |
| era name / posthumous name / temple name | nombre de era / nombre póstumo / nombre de templo |
| wilderness | tierras salvajes |
| settlement / city / town / village | asentamiento / ciudad / villa / aldea |
| province / capital / chief capital | provincia / capital / capital principal |
| county / prefecture / commandery | condado / prefectura / comandancia |
| Holy See / Pontiff | Santa Sede / Pontífice |
| Caliph / Sultan / Khan | califa / sultán / kan |
| Holy War / Great Schism | guerra santa / Gran Cisma |
| Warring States / Spring and Autumn | Reinos Combatientes / Primaveras y Otoños |
| Eight Banners / Great Wall / Central Plain | Ocho Estandartes / Gran Muralla / Llanura Central |
| Edict of Grace / enfeoff | Edicto de Gracia / enfeudar |
| Jimi (loose rein) | jimi |
| unification / Common Lord | unificación / señor común |
| Chaos / Order (eras of the dynastic cycle) | Caos / Orden |
| Pure Map | Mapa puro |
| Mod Settings | Ajustes del mod |
| Empire Box / EmpireCraft (mod name) | sin traducir |
| click (to …) | clic (para …) |
| plot | complot |
| alliance / war / peace | alianza / guerra / paz |
| subspecies | subespecie |
| Grand Secretary / Senior Grand Secretary | gran secretario / gran secretario principal |
| General Staff | Estado Mayor |
| (map) layer | capa |
| term (of a legislature) | legislatura (período) / mandato (de una persona) |
| `{0}y` / `{0}m` / `{0}d` 缩写的年、月、日 | `{0} a.` / `{0} m.` / `{0} d.`；地方够就写 años / meses / días |
