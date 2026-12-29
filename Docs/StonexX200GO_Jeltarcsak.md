# Stonex X200GO – jeltárcsák kinyerése és EOV-illesztés

[A mérési fájlok előkészítése](Reference/README.md)

## Bemenet
- `D:/CloudScopeData/Reference/Jeltarcsak/jeltarcsak_eov.csv`: 35 pont, EOV (EPSG:23700) Y, X és balti magasság.
- A tárcsák kb. 25–30 cm-es négyzet alakú lapok az úton, átlósan elhelyezett fekete–fehér negyedekkel (2×2-es sakktábla). A középpontjuk a nyeregpont.
- Az intenzitáson a fekete negyedek 0–2 értékűek, ilyen az aszfalton máshol szinte nincs.

## Eszközök (`scripts/`)
| Szkript | Feladat |
|---|---|
| `stonex_eov.py` | WGS84 ↔ EOV átszámítás. HD72/GRS67, Gauss-gömb és ferdetengelyű henger. Az EPSG:23700 3 paraméteres datumeltolását használja (kb. 1 m pontos). |
| `match_stonex_targets.py` | Megkeresi, mikor és milyen messze haladt el a nyers 1 Hz-es GGA-pálya az egyes pontok mellett. |
| `crop_stonex_targets.py` | A gyári LAS-ból 6 m-es környezetet vág ki minden pont körül. A helyi→EOV átvitelt a gyári pálya ±90 s-os, GNSS-re illesztett merev 2D-s transzformációja adja. |
| `detect_stonex_targets.py` | Elforgatásfüggetlen sakktábla-detektor 1 cm-es talajraszteren. Pontszám: a két átellenes negyedpár közül a sötétebbik pár világosabb tagja és a világosabbik pár sötétebb tagja közötti kontraszt. |
| `find_stonex_targets.py` | A teljes felhőben keres. 1. menet: a jármű körüli 12 m-en belüli, majdnem fekete talajpontok tárcsaméretű foltjai. 2. menet: detektor minden folt körül. |
| `match_stonex_target_detections.py` | A találatok párosítása az EOV-pontokhoz, merev illesztés és maradék eltérések. |

## SN57 (SLAM_PRJ_002) eredménye, 2026-12-01
- A GNSS-pálya mind a 35 pont mellett 0,1–3,8 m-re halad el. A 20–28-as pontokat az SN56/002–004 felvételek is érintik.
- **A gyári felhőben 6 listán szereplő tárcsa egyértelműen azonosítható:** 49, 3, 19, 27, 31 és 45. Ezeken a középpont 1–2 cm-en belül van.
- **Két erős tárcsatalálatnak nincs párja a listában:**
  - EOV ≈ (460350, 260518), az 5-ös és a 8-as pont között;
  - EOV ≈ (460490, 259682), a 49-es és az 1-es pont között, 3 közeli találat.
- **A többi 29 pontnál nincs tárcsa** a szomszédos tárcsák alapján, kb. 1 m-re pontosan előre jelzett helyen. Valószínűleg ezeket nem jelölték tárcsával, vagy nem voltak kint a felvétel idején.
- **A gyári pálya eltérése a tárcsák között:**

| Szakasz | Vízszintes távolság hibája | Magasságkülönbség hibája |
|---|---:|---:|
| 49 → 3 | +0,96 m / 731 m | +12,5 m |
| 3 → 19 | +0,62 m / 1296 m | +7,8 m |
| 19 → 27 | +0,93 m / 442 m | +10,2 m |
| 27 → 31 | +0,35 m / 277 m | +1,8 m |
| 31 → 45 | +1,81 m / 605 m | −3,7 m |

  Az öt szakaszon a vízszintes távolságeltérés 0,05–0,3%. A magasságkülönbségek értelmezését a helyi térkép tengelyeinek dőlése is befolyásolja. A centiméteres nagyságrend a tárcsaközép kijelölésére vonatkozik. A szakasz két végén mért különbségből a jármű pillanatnyi bólintási hibája önmagában nem határozható meg.

## Kimenetek (`artifacts/FactoryReplay/`)
- `target_passes.csv`: GNSS-áthaladások.
- `targets57/`:
  - `target_*.npz`: kivágások;
  - `candidates.csv`: teljes útvonalas találatok;
  - `target_residuals.csv`: párosítások és maradékok;
  - `confirmed.png`: képsor a hat azonosított tárcsáról.

## SN57/002 · Ellenőrzés kihagyott terepi pontokon

A 49, 3, 19, 27, 31 és 45 azonosítójú tárcsán összehasonlítottuk a gyári térképet a CloudScope-pályákból képzett térképekkel. A gyári LAS-ban azonosított tárcsa megadta a keresés helyét és az észlelési időablakot. Minden saját pályán újra kiszámítottuk a nyers lézerpontok koordinátáit az egyes pontok mérési időpontjában, és az intenzitásmintából újra meghatároztuk a tárcsaközepet. A gyári pálya csak a keresőablak kijelölésében vett részt. A terepi koordináták a pontozásba kerültek.

A detektor a tárcsa 1,6 m széles környezetében helyi útsíkot illeszt, és a síktól legfeljebb 4 cm-re fekvő pontokon keresi a mintát. Ez a 45-ös tárcsán is lehetővé tette az azonosítást. A gyári kivágásokon ellenőrizve a hat újramért közép mindegyike 5 mm-en belül egyezett a korábbi kijelöléssel. Ez ugyanazon pontfelhő két feldolgozásának egyezése.

Minden térképen öt tárcsa adja az EOV-ba illesztett eltolást és háromtengelyű forgatást. A hatodik tárcsa kimarad az illesztésből, majd mind a hat kihagyást kiértékeljük. A lépték rögzített. A táblázat a hat előrejelzés RMS-hibáját adja méterben. A két szélső tárcsa kihagyásakor az illesztés a többi pont által lefedett útszakaszon túlra vetít.

| SN57/002 térkép | Vízszintes RMS (m) | Magassági RMS (m) | Térbeli RMS (m) |
|---|---:|---:|---:|
| Gyári REAL_SLAM | 5,644 | 8,110 | 9,881 |
| VehicleTurn, november 25. | 3,635 | 2,427 | 4,371 |
| VehicleTurnDense | 6,013 | 0,928 | 6,084 |
| VehicleTurnDense és GNSS-menetirány | 2,408 | 0,904 | 2,573 |
| Mindhárom tengelyen felezett korrekció | 3,594 | 6,330 | 7,279 |
| Mindhárom tengelyen felezett korrekció és GNSS | 4,485 | 6,365 | 7,786 |
| Csak a függőleges tengely körül felezett korrekció | 3,022 | 0,899 | 3,153 |

A GNSS-menetiránnyal korrigált sűrű pálya adta a legkisebb térbeli hibát ezen a hat ponton. A hibák 0,62 és 3,94 m között vannak. E pálya végpontja 34,97 m-re tér el a gyáriétól a közös kezdőpózhoz igazítva. A gyári pályához jóval közelebbi, november 25-i megoldás (5,07 m végponteltérés) a tárcsákon nagyobb hibát ad. A két mérőszám eltérő referenciát és illesztést használ. A hat tárcsa alapján az útszakasz geometriájáról lehet következtetni, a köztük fekvő teljes felület pontossága további ellenőrzést igényel.

### A forgáskorrekció irány szerinti felezése

A giroszkóplépés után fennmaradó forgásvektornak csak az indulási megállásban mért függőlegesre eső vetületét feleztük. A függőlegest minden lépésben az eredeti sűrű pálya giroszkóppal előre jelzett testkoordinátáiba forgattuk. A módosított orientációval az eredeti testbeli elmozdulásokat vetítettük újra. Ez a kísérlet mentett szkennelési lépéseket használ. Az SN57 tárcsaeredményei adták a kísérlet ötletét, ezért az ezen a felvételen mért javulás fejlesztési eredmény.

| Felvétel | Sűrű alapfutás gyári végponteltérése (m) | Csak függőleges körül felezve (m) |
|---|---:|---:|
| SN56/002 | 6,341 | 7,227 |
| SN56/003 | 2,892 | 2,863 |
| SN56/004 | 1,140 | 1,302 |
| SN57/002 | 62,796 | 35,179 |

Az SN57 tárcsáin ez a változat nagyjából megfelezi a sűrű alapfutás vízszintes hibáját, miközben a magassági RMS 0,9 m körül marad. A gyári végponttal végzett három SN56-kontrollból kettőn romlik az eredmény. Az SN56-felvételeken a terepi pontokon mért hatás még nyitott.

A részletes eredményeket a [pontonkénti táblázat](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_target_check.csv) tartalmazza. A következő PowerShell-parancsok a tároló gyökeréből reprodukálják az SN57-kísérletet, a meglévő nyerslézerpont-exporttal és a hat gyári kivágással. Az első parancsblokkban a pályafájlt egyszer kell előállítani.

```powershell
$ref = (Get-ChildItem D:/SLAM_PRJ_002/REAL_SLAM/optimised_*.bin).FullName
$f = 'artifacts/FactoryReplay'
$g = 'artifacts/GnssCourseStudy'
$yaw = 'artifacts/RotationStudy/57_yaw_half.csv'
if (!(Test-Path $yaw)) {
    python -B scripts/diagnose_stonex_rotation_stages.py $ref "$f/dense57" --reference-minus-utc 18 --yaw-half-trajectory $yaw
}
python -B scripts/check_stonex_surveyed_targets.py $ref "$f/returns57.bin" D:/CloudScopeData/Reference/Jeltarcsak/jeltarcsak_eov.csv `
    "$f/targets57/target_residuals.csv" "$f/targets57" D:/CloudScopeData/Reference/Jeltarcsak/sn57_target_check.csv `
    --ids 49 3 19 27 31 45 --reference-minus-utc 18 `
    --replay dense "$f/dense57/trajectory.csv" --replay half "$g/57_002_half_base.csv" `
    --replay half_gnss "$g/57_002_half_gnss.csv" --replay old D:/CloudScopeCache/X200GO_VehicleTurn_20261125/57_002/trajectory.csv `
    --replay dense_gnss "$g/57_002_dense_gnss.csv" --replay yaw_half $yaw
```

## SN56 · A forgáskorrekció ellenőrzése három további meneten

A 002-es, 003-as és 004-es menet ugyanazt a terepi szakaszt érinti. A 003-as az ellenkező irányban járta be. Mindhárom gyári felhőben a 20, 22, 23, 24, 25, 26, 27 és 28 azonosítójú pont környezetében kerestünk. A gyári időből 18 másodpercet vontunk le. A sűrű pálya GNSS-menetirány szerinti utófeldolgozása mindhárom mérésen az állandó eltolást választotta. A pozíciók megegyeznek a sűrű alapfutáséval.

A gyorsabban bejárt szakaszok ritkábban mintavételezett mintázatához 2 cm-es intenzitásrasztert használtunk minden módszernél. A jelölteket a tárcsa képén ellenőriztük. A 003-as menet 26-os pontjánál például egy út menti él nagyobb kontrasztértéket kapott, mint a tárcsa. Az elsődleges mérésben a tárcsán belüli 0–2 intenzitású pontok minimális aránya 15%. Az 5 és 8 közé eső kontrasztot csak akkor fogadtuk el, ha a váltakozó gyári kulcskockák, illetve a saját pályán a váltakozó szkennelések két csoportja külön-külön is elérte az 5-ös kontrasztot, és a két közép 3 cm-en belül egyezett egymással és az együttes méréssel. A 004-es menet 26-os pontja ezen az ellenőrzésen kiesett.

Az alábbi számok méterben mért térbeli RMS-hibák. Minden tárcsát a többi közös tárcsával végzett, rögzített léptékű merev 3D illesztés után ellenőriztünk. Egy meneten belül mind a négy módszer pontosan ugyanazokat a pontokat használta.

| Felvétel | Közös pontok | Gyári REAL_SLAM | Sűrű alapfutás | Csak függőleges körül felezve | Mindhárom tengelyen felezve |
|---|---|---:|---:|---:|---:|
| SN56/002 | 20, 22, 23, 24, 25, 26, 28 | 0,935 | 0,767 | 1,042 | 1,221 |
| SN56/003 | 20, 22, 24, 25, 26 | 0,696 | 0,502 | 0,450 | 0,598 |
| SN56/004 | 20, 22, 23, 24, 25, 28 | 0,458 | 0,560 | 0,569 | 0,659 |

A függőleges tengely körüli felezés a 002-es menet vízszintes RMS-hibáját 0,764-ről 1,031 m-re növelte, a 003-asét 0,341-ről 0,260 m-re csökkentette. A 004-esen a térbeli különbség mindössze 9 mm. A futások közötti eltérő pontelrendezés miatt a sorok abszolút szintjének összevetése óvatosságot igényel. A 003-as öt pontja közel egy egyenesre esik, a középre hozott terepi koordináták második és első szinguláris értékének aránya 0,09. A másik két meneten ez 0,37 és 0,39. [002-es eredmények](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_002_target_check.csv) · [003-as eredmények](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_003_target_check.csv) · [004-es eredmények](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_target_check.csv)

### A 27-es tárcsa külön ellenőrzése

A 27-es tárcsa mindhárom menet elsődleges illesztéséből kimaradt. A gyári középnél a közel fekete lézerpontok aránya mindössze 2–8%, miközben a négy negyed az intenzitásképen elkülönül. Külön próbában az elsődleges pontokból számolt transzformációval jelöltük ki a keresőablakot. A közepet a mért intenzitásból határoztuk meg. Mindhárom gyári felhőn és mind a kilenc saját visszavetítésen előírtuk a legalább 5-ös kontrasztot és a fenti 3 cm-es, két külön mintacsoporton végzett ismétlési próbát. A 27-es terepi koordinátája csak a keresőablak kijelölésében és a kész mérés pontozásában szerepelt. A táblázat egyetlen kihagyott pont térbeli hibáját adja méterben.

| Menet | Gyári | Sűrű alapfutás | Csak függőleges körül felezve | Mindhárom tengelyen felezve |
|---|---:|---:|---:|---:|
| [SN56/002](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_002_holdout27.csv) | 0,707 | 0,786 | 1,065 | 1,022 |
| [SN56/003](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_003_holdout27.csv) | 1,018 | 0,921 | 0,908 | 0,809 |
| [SN56/004](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_holdout27.csv) | 0,865 | 0,294 | 0,299 | 0,316 |

[A 27-es tárcsa a három SN56 gyári lézerfelhőben. A kékesszürke cellákhoz nincs mérés.](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_27.png)

A három SN56-meneten a külön pont is visszaadja a csak függőleges körüli felezés változásának irányát az alapfutáshoz képest. A további kísérletekben a sűrű futás marad az összehasonlítás alapja. A megállási és haladási szakaszok irányszögkorrekcióját külön érdemes vizsgálni a 002-es menet vízszintes romlásának magyarázatához.

### Megismétlés

A PowerShell-példa a tároló gyökeréből futtatható. A bináris lézerpont-exportot, a kivágásokat és a csak függőleges körül felezett pályát felvételenként egyszer kell előállítani. A három elmentett `sn56_*_matches.csv` a képen felülvizsgált gyári jelölteket rögzíti.

```powershell
$s = '003'   # 002, 003, 004
$f = 'artifacts/FactoryReplay'
$d = "D:/SN_00056/SLAM_PRJ_$s"
$p = "$f/targets56_$s"
$doc = 'D:/CloudScopeData/Reference/Jeltarcsak'
$ref = (Get-ChildItem "$d/REAL_SLAM/optimised_*.bin").FullName
$raw = "$f/returns56_$s.bin"
$yaw = "artifacts/RotationStudy/56_${s}_yaw_half.csv"
if (!(Test-Path $raw)) { dotnet run -c Release --project Source/CloudScope.CommandChecks -- --stonex-export-returns $d $raw 0 }
if (!(Test-Path $yaw)) { python -B scripts/diagnose_stonex_rotation_stages.py $ref "$f/dense56_$s" --reference-minus-utc 18 --yaw-half-trajectory $yaw }
python -B scripts/crop_stonex_targets.py $d "$doc/jeltarcsak_eov.csv" "$f/target_passes.csv" "SN56_$s" $p --day 2 --time-window 28
python -B scripts/find_stonex_crop_targets.py $p "$p/review.csv" --cell .02 --min-score 5 --preview "$p/review.png"
$matches = "$doc/sn56_${s}_matches.csv"
$ids = @((Import-Csv $matches).id)
$check = "$doc/sn56_${s}_target_check.csv"
$runs = @('--replay','dense',"$f/dense56_$s/trajectory.csv",'--replay','yaw_half',$yaw,'--replay','half',"artifacts/GnssCourseStudy/56_${s}_half_base.csv")
python -B scripts/check_stonex_surveyed_targets.py $ref $raw "$doc/jeltarcsak_eov.csv" $matches $p $check --ids $ids --cell .02 --verify-weak --reference-minus-utc 18 @runs
python -B scripts/check_stonex_holdout_plate.py $ref $raw "$doc/jeltarcsak_eov.csv" $check "$p/target_27.npz" "$doc/sn56_${s}_holdout27.csv" --id 27 --reference-minus-utc 18 @runs
```

## SN56/002 · Hol ront az irányszög-korrekció felezése?

A sűrű pálya 4332 lépése közül 1116 rögzített pózhoz tartozik, ezeken az irányszög-korrekció nulla. Egyenes haladásnak vettük a legalább 0,35 m/s sebességű lépéseket, ha a giroszkópnak a mért függőlegesre eső forgása legfeljebb 0,06 rad/s. Az ide sorolt 2528 lépésen a giroszkóphoz viszonyított irányszög-maradék előjeles összege +4,125°. Ebből +0,815° esik az első exportált póztól számított 120–150. másodpercre. A másik 688 mozgó lépés összege −0,694°.

Csak a kiválasztott lépéseken feleztük a maradék függőleges komponensét, majd újra meghatároztuk a nyers lézerpontokból a hét terepi tárcsa közepét. Minden sor ugyanazt a hét pontot használja, egyenként kihagyott tárcsával. Az egyenes szakaszokon alkalmazott felezés okozta a legnagyobb vízszintes hibát. A másik mozgáscsoport hatása a teljes felezéskor ezt részben ellensúlyozta. [Pontonkénti eredmények](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_002_motion_check.csv)

| SN56/002 változat | Vízszintes RMS (m) | Magassági RMS (m) | Térbeli RMS (m) |
|---|---:|---:|---:|
| Sűrű alapfutás | 0,764 | 0,063 | 0,767 |
| Felezés csak egyenes haladáskor | 1,292 | 0,190 | 1,306 |
| Felezés csak a többi mozgó lépésen | 1,023 | 0,088 | 1,027 |
| Felezés minden mozgó lépésen | 1,031 | 0,155 | 1,042 |

Az előző PowerShell-példa változóival, `$s = '002'` mellett a két új pályát a következő parancs állítja elő egy új mappába. A `check_stonex_surveyed_targets.py` bemenete a létrejövő `straight.csv` és `other_moving.csv`.

```powershell
python -B scripts/diagnose_stonex_rotation_stages.py $ref "$f/dense56_$s" --reference-minus-utc 18 --motion-yaw-dir artifacts/GnssCourseStudy/sn56_002_motion
```

## A választható VehicleTurnDenseGnss mód

A C# rekonstrukció a sűrű VehicleTurn-pálya után, a hurokzárási kényszerek alkalmazása előtt becsüli az irányszög sodródását. A nyers RMC-üzenetek ellenőrzőösszegét és érvényességi jelzőjét ellenőrzi. Az első közös igazolt megállás gyorsulásvektora adja a függőlegest. Legalább 2 m/s haladási sebesség és legfeljebb 3°/s GNSS-irányváltozás mellett a GNSS-menetirányt a pálya kétszekundumos vízszintes húrjával hasonlítja össze. A két szomszédos GNSS-időköznek is teljesítenie kell a sebességi és fordulási feltételeket.

Minden legalább három használható mintát tartalmazó 30 s-os ablak egy irányszög-eltérést ad. Az első félidő ablakain a mozgásban töltött időre Theil–Sen-egyenest illesztünk. A második félidő medián abszolút szöghibájának csökkennie kell az állandó eltolásos modellhez képest. Új feltételként külön kipróbáljuk a tanítóablakok első, középső és utolsó harmadának elhagyását. Legalább két próbában azonos előjelet és ismét kisebb ellenőrzési hibát követelünk meg. A fordulást a pálya térképi függőlegese körül korrigáljuk, az elmozdulást a lépés középorientációjával számítjuk újra. A kész becslés a teljes felvétel utófeldolgozásához használható.

Az SN57 sűrű pályáján 27 tanítóablakból −0,93315°/1000 mozgásban töltött másodperc adódott. A 23 későbbi ablakon a három kihagyásból kettő támogatta a korrekciót. A gyári pályához mért helyzeti RMS 36,26 m-ről 22,76 m-re, a végponteltérés 62,80 m-ről 34,97 m-re csökkent. A három SN56-menet teljes mentett sűrű pályáján minden kimeneti póz egyezett az alapfutással. Az SN57 mindhárom tengelyen felezett kísérleti pályáján egyik kihagyás sem támogatta az illesztést, ezért az új eljárás azon a bemeneten nulla korrekciót alkalmazott.

A natív C# pályával újramértük a hat SN57-tárcsát a nyers lézerpontokból. A kihagyott tárcsák vízszintes RMS-hibája 2,408 m, magassági hibája 0,904 m, térbeli hibája 2,572 m lett. A sűrű alapfutás térbeli RMS-e 6,084 m. A natív eredmény reprodukálja a korábbi Python-kísérlet 2,573 m-es eredményét. A négy teljes pályán mentett LiDAR- és IMU-feldolgozásra futott a natív korrekció. Nyers adatoktól indulva az SN56/002 első 15 másodpercét és az SN57 1260–1320. másodpercét játszottuk vissza. A 60 s-os szakasz mind a 600 póza egyezett az ugyanott indított sűrű alapfutással. [Az SN57 natív eredményei tárcsánként](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_native_course_check.csv)

A megjelenítőben a teljes mérés feldolgozásához a `STONEXSLAM <nyers mérési mappa> <új kimeneti mappa> 0 0 VehicleTurnDenseGnss` parancs használható. A parancssori visszajátszás csak a pályát és a diagnosztikai fájlokat exportálja. Egy korábbi, hurokzárás nélküli sűrű futás a LiDAR-illesztés ismétlése nélkül is ellenőrizhető. A mentett futás mappájában a `trajectory.csv` és a `stationary_imu.csv` szükséges.

```powershell
dotnet run -c Release --project Source/CloudScope.CommandChecks -- --stonex-replay D:/SLAM_PRJ_002 artifacts/sn57-dense-course 0 0 VehicleTurnDenseGnss
dotnet run -c Release --project Source/CloudScope.CommandChecks -- --stonex-refine-course D:/SLAM_PRJ_002 artifacts/FactoryReplay/dense57 artifacts/sn57-course-native.csv
```

### A sodródás újrabecslése a teljes meneten

A jelenlegi `VehicleTurnDenseGnss` az elfogadási próba után az összes használható 30 s-os ablakra újrailleszti a sodródást. Ha a teljes meneten becsült meredekség előjele eltér az elfogadottól, a korrekció nulla. Az SN57-en a 27 korábbi és 23 későbbi ablak együtt −0,70089° sodródást adott 1000 mozgásban töltött másodpercenként. A 23 későbbi ablak az elfogadás ellenőrzésére szolgált, majd részt vett a végső becslésben is.

| SN57/002 | Előző becslés | Új becslés |
|---|---:|---:|
| Vízszintes tárcsahiba, RMS (m) | 2,408 | 0,781 |
| Magassági tárcsahiba, RMS (m) | 0,904 | 0,890 |
| Térbeli tárcsahiba, RMS (m) | 2,572 | 1,184 |
| Gyári pályához mért helyzeti RMS, kezdőpózra illesztve (m) | 22,76 | 25,43 |
| Gyári pályához mért végponteltérés, kezdőpózra illesztve (m) | 34,97 | 40,67 |

A tárcsaközépeket a mentett sűrű pálya korrekciója után újra megkerestük a nyers lézerpontokban. Mind a hat tárcsa megvolt. Az EOV-illesztésből felváltva kihagytunk egyet, és azon mértük az eltérést. A tárcsakoordináták a pályabecslésbe nem kerülnek be. Az SN57 korábbi tárcsaeredményeit a fejlesztés során már ismertük. A három SN56-menet pályafájljának teljes tartalma megegyezett az előző becslésével. [Az SN57 eredményei tárcsánként](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_refit_course_check.csv)

Külön kísérletben a GNSS vízszintes pozícióihoz is illesztettünk egy távolságfüggő irányszög-korrekciót a korábbi pályán. Az SN56/002 térbeli tárcsahibája 0,767-ről 0,442 m-re, az SN56/003 hibája 0,502-ről 0,450 m-re csökkent. Az SN56/004-en az eljárás elvetette a korrekciót (0,560 m). Az SN57-en a három részre bontott GNSS-ellenőrzés elfogadta a korrekciót, mégis 3,472 m-re nőtt a terepi tárcsahiba. Ez a változat külön kutatási szkriptként futtatható. [Pozícióillesztés](../scripts/stonex_gnss_position_yaw.py) · [SN56/002](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_002_position_yaw.csv) · [SN56/003](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_003_position_yaw.csv) · [SN56/004](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_position_yaw.csv) · [SN57](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_position_yaw.csv)

## Tárcsák mint kényszerek a pályában (`--stonex-control`)

A `StonexControlPoints` (C#) egy kész VehicleTurn-pályát illeszt a felmért tárcsákra.

**Bemenet:** tárcsánként egy megfigyelés. Ez a tárcsaközép testkoordinátás vektora egy adott időpontban, az EOV-koordinátájával együtt. Ezt a `scripts/stonex_control_observations.py` állítja elő a nyers lézerpontokból újramért tárcsaközepekből.

**A modell:**
- **Forgáskorrekció:** térképkeretbeli forgáskorrekció 30 s-onként csomópontokon, lassú véletlen bolyongásként. Az első csomópont rögzített. A pozíciókat az eredeti lépésekből építi újra.
- **Lépték-bolyongás (választható):** szakaszonként lassan változó léptéket is becsülhet, a hosszirányú LiDAR-gyengeség miatt.
- **Térkép→EOV kapcsolat:** hasonlósági transzformáció (3D forgatás, lépték, eltolás). A térkép dőlését a tárcsák magassága adja meg. A megállások egyes gyorsulásmérős függőlegese ennél pontatlanabb: a gyorsulásmérő hibája tized fokokkal dönti meg.
- **Megállások:** az első megállás függőlegeséhez kell igazodniuk. A testkoordinátás gyorsulásmérő-hibát a modell együtt becsüli, mert az a jármű irányával együtt fordul.

**A léptékről:** az SN57-en a lépték −500 és −900 ppm közé esik. Ebből az EOV vetületi és magassági redukciója kb. −100 ppm, a többi a SLAM hossztorzulása.

**Ellenőrzés:** minden tárcsát kihagytunk egyszer, a maradékkal korrigáltunk, majd a kihagyott tárcsát a korrigált pályával **a nyers lézerpontokból újra megkerestük** (`scripts/check_stonex_control_holdout.py`). A C#-oldali előrejelzés ettől legfeljebb néhány mm-rel tér el. Kihagyott tárcsák 3D RMS-e, méterben:

| Felvétel (tárcsatávolság) | Korrekció nélkül, merev 3D | Merev hasonlóság | Forgásbolyongás 2e-7 | Automatikus választás, beágyazott kihagyással |
|---|---:|---:|---:|---:|
| SN56/002 (50–150 m) | 0,767 | 0,789 | **0,322** | 0,322 |
| SN56/003 (50–150 m) | 0,502 | 0,471 | **0,153** | 0,173 |
| SN56/004 (50–150 m) | 0,560 | 0,739 | **0,357** | 0,389 |
| SN57 (300–1300 m) | 1,184 | **0,968** | 2,423 | 1,767 |

A „Korrekció nélkül” oszlop a `dense`, illetve az SN57-en a `refit` futás korábbi eredménye.

**Következtetés:**
- **Sűrű tárcsáknál** (≤150 m) a hajlított pálya két-háromszor kisebb hibát ad a tárcsák között.
- **Ritka tárcsáknál** (SN57: hat tárcsa 4,6 km-en) a hajlítás nem interpolálható megbízhatóan. Ott a merev hasonlóság a legjobb, enyhe lépték-bolyongással 0,935 m.
- **Az automatikus választás** (`auto`: kihagyásos keresztellenőrzés, a hajlításnak legalább 30%-kal jobbnak kell lennie) az SN56-on jól választ. Az SN57 öt maradék tárcsáján nem stabil. Ritka tárcsázásnál a merev módot (`1e-12`) érdemes kézzel megadni.
- **A minta kicsi:** a négy felvétel 5–7 tárcsán alapul, a választási küszöböt is ezek alapján állítottuk be.

```powershell
dotnet run -c Release --project Source/CloudScope.CommandChecks -- --stonex-control <trajectory.csv> <stationary_imu.csv> D:/CloudScopeData/Reference/Jeltarcsak/sn57_controls.csv <kimenet.csv> - auto
```

**A parancssor paraméterei:**
- 5. paraméter: a kihagyott tárcsa azonosítója, vagy `-`.
- 6. paraméter: `auto`, vagy `forgás[,hossz]` bolyongás (rad²/s, 1/s).

**Kimenet:** a korrigált pálya, a térkép→EOV hasonlóság (`<kimenet>.fit.csv`) és a tárcsánkénti maradékok.

**Hivatkozások:** [SN57 megfigyelések](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_controls.csv) · [SN57 merev](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_control_holdout_1e-12.csv) · [SN57 2e-7](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_control_holdout_2e-7.csv) · [SN56/002 2e-7](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_002_control_holdout_2e-7.csv) · [SN56/003 2e-7](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_003_control_holdout_2e-7.csv) · [SN56/004 2e-7](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_control_holdout_2e-7.csv)
