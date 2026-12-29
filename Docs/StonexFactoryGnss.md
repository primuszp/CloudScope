# FactoryGnss – gyári geometria és robusztus pályafúzió

[A mérési fájlok előkészítése](Reference/README.md)

2026. december 17. • X200GO2601217 • Négy teljes járműves felvétel

A `FactoryGnss` a [FactoryYaml](StonexFactoryYaml.md) geometriával számolt LiDAR–IMU pályát korrigálja. A két mód ugyanazt a rögzítést és névleges nyalábszögeket használta. A fúzióhoz a nyers IMU és az elérhető GNSS RMC adatok kellenek. A pályabecslőnek nincs szüksége bemért műszerprofilra, gyári eredményre vagy tárcsakoordinátákra. Az alapértelmezés továbbra is `Lidar`.

## Jeltárcsás pontosság

Minden érték centiméter. A nyíl a FactoryYaml → FactoryGnss váltást jelöli. A zárójelben az RMS csökkenése szerepel.

| Felvétel | Tárcsa | Vízszintes RMS | Magassági RMS | Térbeli RMS |
|---|---:|---:|---:|---:|
| SN56/002 | 7 | 129,85 → 11,62 (91,1%) | 117,18 → 12,71 (89,2%) | 174,91 → 17,22 |
| SN56/003 | 5 | 33,24 → 19,25 (42,1%) | 54,87 → 2,76 (95,0%) | 64,16 → 19,45 |
| SN56/004 | 6 | 61,64 → 38,83 (37,0%) | 72,42 → 28,98 (60,0%) | 95,10 → 48,45 |
| SN57/002 | 6 | 876,64 → 85,77 (90,2%) | 3672,85 → 15,92 (99,6%) | 3776,02 → 87,24 |
| **Összesen** | **24** | **445,22 → 48,30 (89,2%)** | **1838,04 → 17,95 (99,0%)** | **1891,20 → 51,52** |

Az összesített RMS minden tárcsát azonos súllyal vesz figyelembe. Az SN57/002 nagy kiinduló hibája erősen befolyásolja a százalékos változást. Az [összesítés](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/factory_gnss_summary.csv) és a [tárcsánkénti eltérések](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/factory_gnss_targets.csv) méterben vannak. A `trajectory_rms_m` a gyári pályához képesti eltérés az első közös póznál egyeztetett keretben. A jeltárcsás eredményt a `horizontal_m`, `height_m`, `spatial_m` mezők adják.

## Mennyit adott hozzá a GNSS?

A `FactoryGnssNoRmc` ellenpróba ugyanazt a simítást, állóhelyzeti ellenőrzést és magasságbecslést futtatja, a GNSS-adatokat kihagyja. A táblázat centiméterben mutatja a változást a GNSS bekapcsolásakor.

| Felvétel | Vízszintes RMS | Magassági RMS | Elfogadott IMU-blokk | Iránymegfigyelés | RMC pozícióablak |
|---|---:|---:|---:|---:|---:|
| SN56/002 | 35,20 → 11,62 | 15,00 → 12,71 | 18 | 207 | 14 |
| SN56/003 | 22,10 → 19,25 | 2,87 → 2,76 | 24 | 211 | 16 |
| SN56/004 | 38,83 → 38,83 | 28,98 → 28,98 | 6 | 0 | 11 |
| SN57/002 | 843,74 → 85,77 | 44,39 → 15,92 | 55 | 1573 | 76 |
| **Összesen** | **422,87 → 48,30** | **27,75 → 17,95** | | | |

Az SN56/004-en a megállások közötti hosszú szünet miatt az iránymegfigyelések kimaradtak. A pozíciók alapján sem volt elegendő bizonyíték az inerciális irány módosítására. A két pálya itt bájtra egyezik. A fejlesztés során az első súlyozás bizonytalan esetben 50%-os keverést adott, így 48,09 és 30,22 cm lett a vízszintes és a magassági RMS. Az ellenpróba után az elfogadási feltételt minden felvételre azonosan módosítottuk. A másik három pálya változatlan maradt.

## Feldolgozás és korlátok

1. A [fúzió](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexFactoryGnss.cs) a regisztráció és a pózgráf után indul. A bemeneti időt mikroszekundumra kerekítjük a mentett pálya felbontásával egyezően. Az IMU-vektorok a YAML szerint kerülnek a test keretébe. Hiányos IMU-lefedettségnél a program hibát jelez.
2. A helyben tartott szakaszokon a giroszkóp és a gyorsulásmérő is ellenőrzi a nyugalmat. Legalább két elfogadott blokk szükséges, az első vége és az utolsó eleje között legalább a pályaidő felével. Elégtelen megfigyelés esetén a FactoryYaml pálya marad meg.
3. A robusztus giroszkópeltolás-becslő a LiDAR forgásait és a megállások függőlegeseit használja. Az egyenes menet és a megállások lefedettségének ellenőrzése után a megbízható RMC-irányszögekkel újra megoldja a feladatot. A LiDAR lépésvektorait a két szomszédos póz közötti középidőre számított forgatás viszi át.
4. A lassú irányszög-korrekciót félretett egész perceken ellenőrizzük. A [vízszintes súlyozás](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexHorizontalFusion.cs) három részre bontott ellenőrzéssel választ a simított és a LiDAR-irány között. Bizonytalan esetben megtartja a simított megoldást. A GNSS abszolút eltolását és méretarányát nem visszük át.
5. A magasságkorrekció az IMU fajlagos erejéből levonja a simított sebesség deriváltját, majd a helyi függőleges változásából becsüli a lépések magassági hibáját. A GNSS-vevő magassága nem szerepel a becslésben. A teljes futás a döntéseket a `stonex-frame.json` fájlban rögzíti.

A [korábbi StrainGnss](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/strain_gnss_summary.csv) összesített térbeli RMS-e 6,78 cm volt. Az a módszer bemért profilt, sűrűbb regisztrációt és az ismert útvonalakon hangolt korrekciókat használ. A FactoryGnss ezeket nem örökli. Mind a négy felvétel egyetlen műszerről származik, a fejlesztéskor az eredmények ismertek voltak. A másik műszerre és új helyszínre való átvihetőség továbbra is ellenőrizendő. A módszer merev járműves rögzítést és használható megállásokat feltételez.

## Visszamérés és ismétlés

A négy korábbi teljes FactoryYaml pályát használtuk, a nyers IMU- és RMC-adatokat újraolvastuk. A fúzió ismétlése mind a négy esetben bájtra azonos pályát adott. Az SN56/004 teljes nyers újrafeldolgozásában mind az 1575 póz bájtra egyezett a mentett pályából kapott eredménnyel.

Mindhárom változaton újra megkerestük mind a 24 tárcsát az eredeti LiDAR-adatokból, azonos 2 cm-es detektorrácson, a [rögzített időablakokkal](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/factory_yaml_epochs.csv). A gyári pálya és a gyári középpont csak az utólagos keresés kezdőhelyéhez kell. Felvételenként egy tárcsát kihagyunk, a többi alapján 3D merev illesztést végzünk egységnyi méretaránnyal, majd megmérjük a kihagyott pont EOV-eltérését. A hibavektorokat külön SVD-számítással is ellenőriztük. Ez a próba a pálya alakhibáját méri. Abszolút geodéziai pontosságot nem igazol.

A teljes feldolgozás a felületen a `STONEXSLAM <felvétel> <új kimenet> 0 0 FactoryGnss` paranccsal indítható. A parancssori példa új kimeneti neveket használ.

```powershell
$cli = "Source/CloudScope.CommandChecks/bin/Release/net11.0/CloudScope.CommandChecks.dll"
$raw = "D:/SN_00056/SLAM_PRJ_004"
dotnet $cli --stonex-replay $raw yaml-run 0 0 FactoryYaml
dotnet $cli --stonex-replay $raw fused-run 0 0 FactoryGnss
dotnet $cli --stonex-factory-gnss $raw yaml-run fused.csv
dotnet $cli --stonex-factory-gnss $raw yaml-run no-rmc.csv --no-gnss
python scripts/check_stonex_factory_yaml.py --reference D:/CloudScopeData/Reference --fusion --inertial no-rmc.csv SN56/004 $raw yaml-run/trajectory.csv fused.csv $cli .
```

A gyors ellenőrzőparancs csak pályát ír. Az eredeti FactoryYaml kimenet kalibrációs és nyalábszög-lenyomatát ellenőrzi, és az új, fúzióként megjelölt kimenetet visszautasítja. Azonos kalibrációjú felvételeknél a helyes nyers könyvtár és pálya párosítását az időbeli lefedettségen túl a lenyomat önmagában nem igazolja.
