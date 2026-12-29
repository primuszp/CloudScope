# X200GO gyári geometria és a FactoryYaml mód

[A mérési fájlok előkészítése](Reference/README.md)

2026. december 16. • Négy teljes felvétel, egyetlen X200GO2601217 műszer

**A forgatások sorrendje a kontrollfutásokkal ellenőrizhető. A 107,55° azimut-nullpont becslés.** A modell a négyből három felvételen csökkentette a helyi pont–sík távolságot. A teljes pályák jeltárcsás térbeli hibája mind a négyen nőtt. A `FactoryYaml` ezért külön választható kísérlet. A `Lidar` maradt az alapértelmezés.

## A fej pontjától a pályapózig

Aktív, jobbkezes forgatásokkal és oszlopvektorokkal számolunk. A jobb szélső szorzó hat először. A [YAML-olvasó](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexDeviceCalibration.cs) XYZW sorrendben olvassa és normalizálja a kvaterniókat.

| Jel | Forrás és jelentés |
|---|---|
| A | `lidar2rasterR`, a fejjel együtt forgó korrekció |
| B | `raster2bodyR`, a testhez rögzített korrekció |
| Q, T | `pcl2imuR`, `pcl2imuT` a [póz és az IMU keretei szerint](StonexPclFrame.md). T a lézer origója a póz tengelyein, méterben. |
| θ | A `.fmraster` jeladószöge a nyaláb kibocsátásakor, a körbefordulást figyelembe véve |
| α, ε, r | A fej azimutja, a nyaláb emelkedési szöge és a távolság. α tartalmazza a csomag fordulatszáma szerinti időkorrekciót. |

```text
p_head = r [ sin(α) cos(ε), cos(α) cos(ε), sin(ε) ]ᵀ
C      = B Ry(−15°)
H      = C Rx(+90°) A Rz(+107,55°)
axis   = C [1, 0, 0]ᵀ
p_pose = C Rx(θ) Rx(+90°) A Rz(+107,55°) p_head + T
       = Rot(axis, θ) H p_head + T
ω_pose = Q⁻¹ Ry(+16,5°) Rx(180°) ω_raw
```

A két pontképlet azonossága a `Rot(axis, θ) = C Rx(θ) C⁻¹` összefüggésből következik. A [C# megvalósítás](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexFactoryGeometry.cs) egyszer számítja ki a tengelyt és H-t. T csak a forgatások után kerül a pontokhoz. A nyers IMU tájolását külön képezzük. A −15° és +90° a vizsgált X200GO geometriai konvenciója. Az effektív fázis a fej fenti szinusz–koszinusz sorrendjére és a [kibocsátási idő modelljére](../Source/CloudScope.Core/Loading/Stonex/IO/StonexScanSource.cs) érvényes.

A mód SLAM200 eszközt, X200GO kezdetű sorozatszámot és mind a négy mezőt megköveteli. Hiányos geometria esetén hibát jelez. Nincs szüksége mért rögzítési profilra, gyári pályára, GNSS-re vagy bemért pontokra. A helyi `lidar_angles.csv` opcionális, a négy futás a névleges nyalábszögekkel készült. A pályához mentett `stonex-frame.json` a `factory-yaml` keretet jelöli. A profilhoz kötött videós színezéshez ez önmagában kevés.

## Melyik forgatás melyik oldalon hat?

Az SN56/004 elkülönített másolatán a [gyári hívással](GOpost_Eszkozok.md) az eredeti mellett hat változat készült. A `--time-offset` értéke 1 s, a `--duration` értéke 35 s. Az [ellenőrző táblázat](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/factory_yaml_controls.csv) A és B forgásvektorait radiánban közli. A `geo0` mindkét korrekciót semlegesíti, az A1/A2 és B1/B2 külön változtatja a két tagot, az AB együtt. A YAML-ba a forgásvektorból számított XYZW kvaternió kerül. Az eredeti felvételek változatlanok.

A [kontrollprogram](../scripts/check_stonex_rotor.py) a gyári LAS első tíz pózához tartozó pontokat visszaforgatja a helyi keretbe. A nyers csomagok és a LAS között egyedi nyolcas intenzitássorozatokat keres. A póz előtti utolsó 35 ms mintáit használja 0,5 ms felső időtűréssel és 7 cm távolságkülönbség alatt. A gyári feldolgozás és a saját kibocsátási modell eltérései így is jelen lehetnek.

| Változat | Helyes sorrend | A inverze | B inverze | A a jeladó után |
|---|---:|---:|---:|---:|
| Eredeti | 9,47 mm | 293,63 mm | 59,95 mm | 21,65 mm |
| geoAB | 11,80 mm | 305,87 mm | 886,71 mm | 35,24 mm |

A hét futásban 1619–1671 pontpár jutott egy változatra. A modell medián 3D maradéka 9,24–16,41 mm. A helyi pontokat a jeladó és a két rögzített bázisforgatás inverzével a fejbe visszavezetve a medián fázis 107,59–107,64° közé esett.

## Azimut-nullpont és helyi ellenőrzés

Az SN56/004 12. másodpercétől vett álló szakaszon 200 000 nyers pontot választottunk ki rögzített véletlenmaggal. A két 1,5 s-os rész között további merev illesztés nélkül mértük a második rész pontjainak legközelebbi szomszédját az elsőben. A közös külső forgatás és eltolás nem változtatja a távolságot. A 107,50°, 107,55° és 107,60° mellett kapott medián rendre 57,06, 56,87 és 57,35 mm. Ez a mintasűrűségtől is függő mérőszám a fázis kiválasztását szolgálja.

A [hét szögérték próbáján](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/factory_yaml_phase.csv) 12 ablakból 9-ben 107,55° a minimum. Az SN56/002-n 107,45°, 107,35° és 107,35° adódott. Utóbbi kettő a vizsgált tartomány szélén van. Minden felvételen azonos 107,55° maradt. A mechanikai nullpont, az időzítés és a nyalábszögek hatása ezekkel a próbákkal nem választható teljesen szét.

A [rögzített gyári pózokkal végzett ellenőrzés](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/factory_yaml_geometry.csv) azonos nyers pontokon és azonos gyári LAS-síkokon hasonlítja össze a két geometriát. Az ablakonkénti mediánok egyenlő súlyú átlaga 9,235-ről 8,578 mm-re csökkent (7,1%). A 90. percentilisek átlaga 24,93-ról 25,16 mm-re nőtt.

| Felvétel | Elfogadott pont | Mért profil | FactoryYaml |
|---|---:|---:|---:|
| SN56/002 | 19 865 | 9,85 mm | 9,95 mm |
| SN56/003 | 19 654 | 8,94 mm | 8,32 mm |
| SN56/004 | 13 911 | 8,99 mm | 7,42 mm |
| SN57/002 | 22 549 | 9,16 mm | 8,62 mm |

## Teljes pályák és jeltárcsák

Mindkét saját mód a teljes nyers felvételt önállóan dolgozta fel, GNSS-korrekció és jeltárcsák nélkül. Az értékeléshez a gyári póz és a korábban észlelt gyári középpont adja a keresés kezdőhelyét. Az [időablakok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/factory_yaml_epochs.csv) a gyári középponttól 12 cm-en belüli találatok 5., 50. és 95. időpercentilisei. A pontokat a saját pózokkal újravetítjük. Az SN56/004-en az 1 cm-es detektorrács mindkét módnál hatból csak egy találatot adott, ezért az összehasonlításhoz mindenütt egységes 2 cm-es rácsot használtunk. Mindkét módszer 24/24 észlelést adott.

Az EOV-koordináták csak az utólagos ellenőrzéskor szerepelnek. Minden pontot egyszer kihagyunk, a többi alapján 3D merev transzformációt illesztünk méretarány nélkül, majd a kihagyott pont hibáját mérjük. A gyári oszlop a [korábban kimért gyári középpontok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/strain_gnss_targets.csv) azonos eljárású kiértékelése. Minden érték RMS méterben, a nyíl a Calibrated → FactoryYaml váltást jelöli.

| Felvétel | Pont | Vízszintes | Magassági | Térbeli | Gyári térbeli |
|---|---:|---:|---:|---:|---:|
| SN56/002 | 7 | 1,313 → 1,299 | 0,945 → 1,172 | 1,618 → 1,749 | 0,935 |
| SN56/003 | 5 | 0,198 → 0,332 | 0,578 → 0,549 | 0,610 → 0,642 | 0,696 |
| SN56/004 | 6 | 0,402 → 0,616 | 0,793 → 0,724 | 0,889 → 0,951 | 0,458 |
| SN57/002 | 6 | 3,543 → 8,766 | 36,418 → 36,729 | 36,590 → 37,760 | 9,881 |

A [pontonkénti eltérések](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/factory_yaml_targets.csv) alapján az SN57/002-n a magassági sodródás dominál. Az [összesítés](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/factory_yaml_summary.csv) a gyári pályától mért eltérést is tartalmazza az első közös póznál egyeztetett keretben. A gyári pálya maga is hibás lehet. A GNSS-es kutatási módok eltérő megfigyeléseket használnak. A gyári geometriát ezekbe a kísérletekbe csak újabb, azonos feltételű összevetés után érdemes átvinni.

## Ismétlés

Release fordítás után a tároló gyökeréből, Python 3, NumPy, SciPy és laspy mellett az SN56/004 példája következik. A kimeneti könyvtárak legyenek újak. A többi felvételnél a nyers útvonal, a felvétel azonosítója és a geometriai CSV szerinti kezdőidő változik.

```powershell
$cli = "Source/CloudScope.CommandChecks/bin/Release/net11.0/CloudScope.CommandChecks.dll"
$raw = "D:/SN_00056/SLAM_PRJ_004"
$poses = (Get-ChildItem "$raw/REAL_SLAM/optimised*.bin").FullName
dotnet $cli --stonex-replay $raw reference-run 0 0 Calibrated
dotnet $cli --stonex-replay $raw yaml-run 0 0 FactoryYaml
python scripts/check_stonex_factory_yaml.py --reference D:/CloudScopeData/Reference SN56/004 $raw reference-run/trajectory.csv yaml-run/trajectory.csv $cli .
dotnet $cli --stonex-export-head $raw head.bin 12 3
dotnet $cli --stonex-export-returns $raw points.bin 3 12 FactoryYaml
python scripts/check_stonex_pcl.py phase head.bin "$raw/slam_calib.yaml"
python scripts/check_stonex_pcl.py surfaces head.bin $poses "$raw/slam_calib.yaml" --factory-returns points.bin
```

A külön gyári kontrollokhoz a `raw` mappa tartalmazza a rövidített [kontrollfelvételt](StonexPclFrame.md) és a futásnevekkel egyező YAML-másolatokat. A kimeneti mappákban egy-egy gyári LAS és bináris pálya legyen.

```powershell
python scripts/check_stonex_rotor.py raw normal geo0 geoA1 geoA2 geoB1 geoB2 geoAB
```
