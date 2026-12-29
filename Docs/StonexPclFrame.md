# X200GO – a pcl2imuR és a pcl2imuT értelmezése

2026. december 16. • GOpost 2.5.1, SlamCoreV1 Release V5 20251106-1515 • X200GO2601217, SLAM200, I2000 • [Fájlleltár](StonexX200GO_Fajlleltar.md) • [Önkalibráció](StonexLidarImu.md)

**A gyári kimenet a pontfelhő tengelyein, az IMU-hoz tartozó pályaorigóhoz képest pozitív előjellel adja hozzá a `pcl2imuT` vektort. A nyers IMU-adatok tengelyváltásában a `pcl2imuR` inverze szerepel.** A négy eredeti felvételhez ugyanaz a műszer és bájtra azonos YAML tartozik. A megállapítások a vizsgált összeállításra érvényesek.

## Koordinátarendszerek és sorrend

Oszlopvektorokkal, aktív forgatásokkal számolunk. A szorzat jobb szélső tényezője hat először. A YAML kvaterniójának sorrendje X, Y, Z, W, az eltolás egysége méter.

| Jel | Jelentés |
|---|---|
| P | A fej és a rotor hatásától már megtisztított pontfelhő tengelyei, a lézer modellbeli origójával. A nyers, forgó fej pontjaihoz előbb kell a fej és a jeladó geometriája. |
| B | A gyári pályapóz helyi tengelyei. P-vel azonos irányok, a pálya referenciapontjával mint origóval. |
| I | A YAML IMU-tengelyei, B-vel közös origóval. |
| S | Az I2000 nyers csatornáinak tengelyei. |
| Q | A normalizált `pcl2imuR` forgatása. |
| T | A pályaorigótól a lézerorigóhoz mutató `pcl2imuT` vektor, B tengelyein. |
| K | A vizsgált I2000 csatornáiról az I tengelyekre vivő állandó forgatás. |

```text
K = Ry(+16,5°) · Rx(180°)
M = Q⁻¹ · K
ω_B = M · ω_S                  a_B = M · a_S
p_B = p_P + T                  p_I = Q · (p_P + T)
p_P = Q⁻¹ · p_I − T            p_világ = R_póz · p_B + x_póz
```

A szögsebesség és a fajlagos erő irányvektor, ezért ezekhez nem adunk eltolást. A fenti pontképlet az érzékelőn belüli helyi transzformációt írja le. Mozgás esetén a megfelelő időpontú pályát és a mozgáskompenzációt is figyelembe kell venni. A tengelyváltás nem határozza meg a rotor nullhelyzetét, a világkoordináták tájolását vagy a kamerák korrekcióit.

| Azonos IMU → lézer vektor | X (mm) | Y (mm) | Z (mm) |
|---|---:|---:|---:|
| B, közvetlenül a YAML-ból | +58,130 | −2,160 | +102,760 |
| I, azaz Q · T | +57,664 | +0,489 | +103,044 |
| S, azaz M⁻¹ · T | +26,023 | −0,489 | −115,178 |

Mindhárom hossza **118,082 mm**. A fordított irányú vektor ugyanazon tengelyeken az ellentettjük. A nyers IMU és a póz közti M forgatás XYZW kvaterniója ezen az eszközön közelítőleg `[0.98925551, -0.00353267, -0.14576501, -0.01065867]`. A korábbi empirikus profilhoz képest a tájolás 0,341°-kal, az eltolás 3,597 mm-rel tér el. Az eredeti profilt és a feldolgozás alapbeállításait megtartottuk. A [C# átszámítás](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexPclFrame.cs) a `STONEXINFO` kísérleti diagnosztikájában érhető el. A [FactoryYaml](StonexFactoryYaml.md) mód ezt a keretet használja a fej és a forgórész transzformációjával együtt.

## A forgatás ellenőrzése

A nyers csatornákat kalibrációs profil és óraeltolás nélkül exportáltuk. A `SlamCoreV1` 22 darab double mezőből álló `IMUPOS.bin` rekordjaiban az időt követő három Euler-szögből állítottuk elő a tájolást. A sebességhez a nullától számozott 4–6. mezőt használtuk. A szomszédos tájolások relatív forgatását osztottuk az időközzel. A gyári időbélyeggel záruló négy nyers I2000 minta átlagát vettük. Az egymást követő szögsebességek különbsége elnyomja a lassú bias hatását.

A használható mintapárok első felén illesztettünk szabad forgatást robusztus kiugrószűréssel. A második felén a képletből számított forgatás maradékát mértük. Külön ellenőrzésként a gyári sebességből és a gravitációból becsült fajlagos erő változását is összevetettük a nyers gyorsulásmérővel.

| Felvétel | Giroszkópból illesztett M eltérése | Gyorsulásból illesztett M eltérése | Ellenőrző mintapárok | Kihagyott giroszkópváltozások medián hibája (rad/s) |
|---|---:|---:|---:|---:|
| SN56/002 | 0,000246° | 0,00142° | 53 301 | 0,0000180 |
| SN56/003 | 0,000894° | 0,00736° | 3 288 | 0,0000609 |
| SN56/004 | 0,000220° | 0,01024° | 3 288 | 0,0000104 |
| SN57/002 | 0,000576° | 0,01042° | 4 876 | 0,0000688 |

Az eredeti YAML mellett a Q · K változat kb. 2,627°, a K · Q⁻¹ változat kb. 0,967°, a csak K-t használó változat kb. 1,314° hibát adott. A Q⁻¹ · K sorrend az identitásra, majd az X, Y és Z tengely körül külön 0,18 radiánra állított Q mellett is működött. A [forgatási eredmények](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/pcl_axes.csv) tartalmazzák az alternatívák hibáit. Ezek a gyári feldolgozás reprodukciós hibái. Nem jelentik a műszer abszolút szögpontosságát.

## Az eltolás tengelyei és előjele

Az SN56/004 azonos nyers adatain a kalibráció másolatát változtattuk. A `largeR` próbában szándékosan nagy, `[0.13, 0.09, -0.145]` radiános forgásvektort használtunk, hogy a forgatott és a közvetlen eltolás elkülönüljön. A motor változó mennyiségű pontot tart meg. Az első tíz, egyenként legfeljebb 5 ms időeltérésű kulcskockapárban az egyedi, nyolc intenzitásmintából álló sorozatokat párosítottuk. Minden pontot a saját gyári pózának inverzével hoztunk helyi rendszerbe. A merev illesztés maradékára 100, 25 és 10 mm-es egymás utáni szűrést alkalmaztunk. A táblázat a tíz külön illesztés komponensenkénti mediánját mutatja.

| A T változtatása (mm) | Mért változás (X, Y, Z) mm | Vektorhiba | Hiba, ha Q-val forgatnánk a vektort |
|---|---|---:|---:|
| +300 az X tengelyen | +299,40 / +2,04 / −0,71 | 2,25 mm | 52,33 mm |
| +300 az Y tengelyen | +1,71 / +300,44 / −1,86 | 2,57 mm | 58,27 mm |
| +300 a Z tengelyen | −0,74 / +0,29 / +300,22 | 0,82 mm | 47,99 mm |
| +340 / −240 / +150 | +338,67 / −237,16 / +149,98 | 3,14 mm | 96,22 mm |

A [további kontrollok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/pcl_controls.csv) között a `normal → r` során csak Q változott 5,019°-kal. A helyi felhők között 0,039° medián forgatás és 0,93 mm eltolás maradt. Ez is alátámasztja, hogy a Q-t nem kell még egyszer ráforgatni a már B tengelyein lévő pontokra.

## Visszamérés a négy eredeti REAL_SLAM pontfelhőn

Felvételenként három, egyenként három másodperces, közel álló szakaszt használtunk. Az SN57/002-n kihagytuk a korábbi fejprofil illesztéséhez használt három megállást. A fej nullhelyzete és a rotortengely a korábbi profilból származott. A térbeli szomszédkeresést is a korábbi eltolással indítottuk. A gyári pályát pontidőre interpoláltuk. Szakaszonként 45 000 visszaverődést mintáztunk, a környezetükben 18 gyári pontból illesztettünk síkot, végül összesen 75 979 pont maradt. Ugyanazon síkokon hasonlítottuk össze az előjeleket. A visszabecsült vektorhoz az eltolás mellett kis szögkorrekciót is szabadon hagytunk.

| Felvétel | Illesztett X / Y / Z (mm) | Vektor eltérése a YAML-tól | +T | Nulla | −T |
|---|---|---:|---:|---:|---:|
| SN56/002 | 61,97 / 2,03 / 104,75 | 6,02 mm | 9,90 mm | 91,76 mm | 182,32 mm |
| SN56/003 | 60,53 / 1,71 / 102,17 | 4,59 mm | 8,74 mm | 80,13 mm | 161,12 mm |
| SN56/004 | 62,69 / −5,05 / 103,83 | 5,51 mm | 8,40 mm | 79,79 mm | 161,81 mm |
| SN57/002 | 60,57 / −2,75 / 104,66 | 3,15 mm | 9,11 mm | 81,47 mm | 162,85 mm |

Az első számoszlop a három vektor számtani átlaga. Az utolsó három oszlop a szakaszonkénti abszolút pont–sík távolságok mediánjainak számtani átlaga. A [12 szakasz](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/pcl_windows.csv) egyenlő súlyú átlagvektora (61,44, −1,02, 103,85) mm, a YAML-tól 3,67 mm-re. A kiinduló szomszédkeresés vektorát ±(25, −25, 25) mm-rel változtatva az átlagvektor 3,02, illetve 1,94 mm-rel változott a [külön érzékenységi próbában](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/pcl_sensitivity.csv).

A gyári felhő maga is a készülék kalibrációjából származik. Ez a próba az előjelet, a koordinátakonvenciót és a modell geometriai összhangját ellenőrzi. Az IMU érzékelési középpontja és a lézer fizikai középpontja közötti távolság milliméteres, független igazolásához külön mérés kell. Az ellenőrzés nem oldja meg önmagában a [mozgásból történő eltolásbecslés](StonexLidarImu.md) bizonytalanságát.

## Megismétlés

A gyári motort a [dokumentált hívással](GOpost_Eszkozok.md) futtattuk. A méréseket külön munkamappába másoltuk. A bemeneti `.fmimr` és `.fmraster` fájlok teljesek voltak. A LiDAR-fájlból a fejléc után az SN56/003-nál 720 000, az SN56/004-nél 430 000, az SN57/002-nél 1 430 000 teljes csomagot használtunk. Az SN56/002 esetén a már meglévő, teljes `cli_v1/IMUPOS.bin` szolgált ellenőrzésre. A másik három kimenethez a `--time-offset` és `--duration` másodpercben 1 és 35, 1 és 35, illetve 87 és 45 volt. A kezdőidő itt a gyári motor saját kezdőidőpontjához viszonyított. A fejexport a LiDAR első csomagjához képest számol.

Az SN57/002 eredeti nevén a V1 az XT16 olvasót választotta, és folyamatos csomaghibát jelzett. Ezt a próbát leállítottuk. A 32 csatornát a csomagfejléc igazolta. A munkamásolatban kizárólag a LiDAR-fájlnév `_00057_` részét cseréltük `_00056_`-ra. Mindkét 430 000 csomagos próbamásolat SHA-256 lenyomata `967A9A63710BE3FD4C1432A9306604241B47A2E183BE1B5D7EF7CD5E54B73D34` volt. A második néven a napló az XT32M2X olvasót jelezte. A rövid kezdeti próbán nem készült menthető pálya, ezért a fenti hosszabb részletet használtuk változatlan szenzoradatokkal. Az eredeti fájlok neve és tartalma végig megmaradt.

A kontrollokban a gyári YAML egyetlen másolatát módosítsd futásonként. A `normal` az eredeti. A `t` változatban a T-hez (110, −70, 50) mm-t adtunk, az `r` változatban a Q-t (0,049, −0,031, 0,057) radiános forgásvektor kvaterniójára cseréltük. Az `axiso` esetén mindkét mező semleges, az `axisx`, `axisy` és `axisz` esetén a T nulla és a Q egyetlen tengely körüli +0,18 radián. A `largeR` az eredeti T-t tartja meg, a `largeRT`, `deltax`, `deltay` és `dz` ehhez adja a táblázatban jelölt változást. A forgásvektorból a SciPy `Rotation.from_rotvec(v).as_quat()` adja az XYZW sorrendet. A nagy módosítások csak mérési kontrollok.

A [kiértékelő](../scripts/check_stonex_pcl.py) Python 3, NumPy, SciPy és laspy használatával fut. A nyers IMU-export soronként hét little-endian double érték, sorrendben UTC Unix-idő, három szögsebesség és három gyorsulás. A `surfaces` a gyári bináris pálya mellett várja a számozott LAS-részeket. A `control` két, egyenként egy LAS-t és egy `optimised*.bin` állományt tartalmazó rövid kimenetre készült.

```powershell
$cli = "Source/CloudScope.CommandChecks/bin/Release/net11.0/CloudScope.CommandChecks.dll"
$raw = "D:\SN_00056\SLAM_PRJ_004"
$poses = (Get-ChildItem "$raw/REAL_SLAM/optimised*.bin").FullName
dotnet $cli --stonex-info $raw
dotnet $cli --stonex-export-raw-imu $raw raw.imu
dotnet $cli --stonex-export-head $raw head69.bin 69 3
python scripts/check_stonex_pcl.py axes raw.imu normal/IMUPOS.bin "$raw/slam_calib.yaml"
python scripts/check_stonex_pcl.py surfaces head69.bin $poses "$raw/slam_calib.yaml"
python scripts/check_stonex_pcl.py surfaces head69.bin $poses "$raw/slam_calib.yaml" --anchor-shift-mm 25 -25 25
python scripts/check_stonex_pcl.py control largeR deltax
```
