# CloudScope · Stonex X200GO kutatási átadó

**Állapot 2026. november 30-án.** A CloudScope már dekódolja a Stonex X200GO nyers LiDAR-, rotorjeladó- és IMU-adatait, és ezekből önállóan számol pályát és pontfelhőt. A cél a kilométereken felhalmozódó helyzet- és dőléseltérés csökkentése. A döntő próba a 4,609 km-es SN57/002. Olyan megoldást keresünk, amely ezen javít a jelenlegi `VehicleTurn` eredményén, és a rövidebb kontrollokon is megbízhatóan működik. A gyári pályát kizárólag kiértékelésre használjuk.

## Adatok és belépési pontok

| Forrás | Elérési út a Windows-gépen | Mire használható? |
|---|---|---|
| Hosszú nyers felvétel, SN57/002 | `D:/SLAM_PRJ_002` | `*.fmlidar` LiDAR, `*_Ec_Data.fmraster` rotorjeladó, `*_Hp_Imu.fmimr` IMU, `slam_calib.yaml` kalibráció, `*_Rtk.dfnav` nyers GNSS-üzenetek. |
| Rövid felvételek, SN56 | `D:/SN_00056/SLAM_PRJ_001` … `SLAM_PRJ_004` | 001 álló kontroll. 002-höz második gyári feldolgozás is van az `Ultra_teszt_leNORTK` mappában. Az átfedéses kísérlet két mozgó kontrollja 003 és 004. |
| Gyári összehasonlító pálya | Felvételenként `REAL_SLAM/optimised_*.bin` | Időbélyeg, XYZ és orientáció. A kiértékelő a gyári hétmásodpercet UTC-re hozza, a futásoknál `--reference-minus-utc 18` az alkalmazott beállítás. |
| Reprodukálható bemenetek | `D:/CloudScopeCache/X200GO_ExternalSLAM_20261125` és `D:/CloudScopeCache/X200GO_SN56_LocalValidation_20261125` | SN57: `57_002.bin` és `57_002.imu`. SN56: felvételenként `scans.bin`, `samples.imu` és `vehicle/stationary_imu.csv`. A benchmark minden tizedik LiDAR-csomagot használja, megőrzi a pontidőket, a névleges keret 0,2 s. A rotor forgását az export, a jármű mozgását a SLAM-futtató kompenzálja. |
| Kód, eredmények | `D:/Repositories/CloudScope` | A legutóbbi hat futás pályái, naplói, az idődiagram és a három `*-score.txt` az `artifacts/X200GO_SubmapOverlap_20261130/` mappában vannak. |

## Mit tudunk a hibáról?

**Teljes út.** Az első közös helyzethez és orientációhoz igazítva a `VehicleTurn` gyári pályától mért végponteltérése **5,070 m**, helyzeti RMS-e **5,269 m**, maximuma **10,314 m**. A FAST_LIO_PY végponteltérése **126,459 m**, a C++ FAST-LIO2-é **86,018 m**. A Python-változat helyi lépéseit utólag a gyári orientációkkal visszavetítve 7,443 m adódik. Ez diagnosztikai számítás. A hosszú úton a lépések világkoordinátákba forgatása magyarázza az eltérés nagy részét, különösen magasságban.

**Megállási kísérlet.** Az SN57-en az álló gyorsulásmérésből számolt 2,315°-os dőléskorrekciót a régi térképhez illesztő LiDAR-frissítés öt pásztázás, körülbelül egy másodperc alatt 0,009°-ra csökkentette. Ez 99,6%-os visszavétel. Egyetlen aktuális pásztázásból indított új térképen a korrekció vetületének 93,3%-a 160 s után is megmaradt. Ezzel az egyszeri korrekció eltűnésének mechanizmusát azonosítottuk. Az eredeti dőléshiba keletkezésének oka továbbra is nyitott.

**Átfedéses próba.** A régi térkép 30 m-en belüli pontjait átvittük az új térképbe. Mindegyik felvételen lefutott egy sima és egy dőléskorrigált változat. Az utóbbiban az átvitt pontokat ugyanazzal a korrekcióval forgattuk el, mint a szenzor pózát. Az alábbi számok a csere előtti utolsó pózhoz igazított, közel 160 s-os ablak **3D végponteltérései méterben**. Az alapfutás itt a folyamatos FAST_LIO_PY.

| Felvétel | Alapfutás | Egy pásztázás, korrigált | 30 m átfedés, sima | 30 m átfedés, korrigált |
|---|---:|---:|---:|---:|
| SN57/002 | 1,333 | 4,307 | 1,281 | 2,718 |
| SN56/003 | 2,009 | 3,841 | 1,908 | 3,499 |
| SN56/004 | 1,592 | 2,074 | 1,714 | 1,829 |

Az átfedés mindhárom korrigált futásban csökkentette a végponteltérést és a legrosszabb 100 m-es szakaszhibát az egypásztázásos indításhoz képest. Az SN57-en a korrekcióhoz fel nem használt álló IMU-blokkban a dőléshiba 2,256°-ról 0,429°-ra, a következő megállásban 3,811°-ról 1,634°-ra csökkent az alapfutáshoz képest. Az SN56 következő megállásában a 003-on 0,525°-ról 0,690°-ra nőtt, a 004-en 1,149°-ról 1,096°-ra csökkent. A korrekció fennmaradását és a dőlés pontosságát ezért külön mérjük. Az SN57-ből az első 653 s-ot játszottuk vissza. A teljes út átfedéses végponteltérése még ismeretlen.

## Mi korlátozza a következtetést?

- **A gyári referencia bizonytalansága mérhető.** Az SN57 fedélzeti naplója nulla hurokzárást és sikertelen RTK-optimalizálást jelez. Az SN56/002 ugyanazon nyers adataiból készült két gyári rekonstrukció végpontja 4,220 m-re van egymástól azonos időablakon, azonos kezdőpózhoz igazítva. Még a vizsgált algoritmusok sorrendje is függ a választott referenciától.
- **A GNSS magassága külön ellenőrzést igényel.** Az SN57 vizsgált ablakában a magasságváltozás a nyers GGA szerint −13,737 m, a gyári pályán −4,912 m, az átfedéses korrigált futásban −15,203 m. Mind a 160 közös GGA-minta minőségkódja 1. Az antennaeltolás hatása és a magasság pontossága nincs igazolva. Az abszolút pontosság eldöntéséhez bemért ellenőrzőpont vagy igazolt pontosságú antennapálya kell.
- **Az IMU többféle bizonyítékot ad.** Álló helyzetben a gyorsulásmérőből a függőlegest ellenőrizzük. A félretett blokk és a későbbi megállás ugyanannak a műszernek külön megfigyelései. Menet közben a giroszkóp nullponteltérése is befolyásolja a becsült dőlést. A LiDAR–IMU eltolás gyári tengely- és előjelkonvenciója szintén ellenőrzésre szorul.

## A következő agent feladata

Magyarázd meg, miért javulhat a megállásban mért függőleges, miközben ugyanazzal a 30 m-es átfedéssel az SN57 helyi végponteltérése a korrekció bekapcsolásakor 1,281 m-ről 2,718 m-re nő. Indulj a már meglévő párokból. Bontsd fel az eltérést vízszintes és függőleges komponensre, majd az orientáció és a testkoordinátákban becsült elmozdulás hozzájárulására. A gyári magasság és a nyers GNSS közötti eltérést tartsd láthatóan külön a becslő saját változásától. Új változatnál ugyanazon pózidőpontokon közöld a helyzeti RMS-t, maximumot, végpontot, a 100/500 m-es szakaszhibát, ahol az úthossz megengedi, és a félretett álló dőlésellenőrzést. A teljes út javulását a teljes SN57 futás és az SN56 kontrollok alapján lehet megítélni.

**Reprodukció.** A pontos parancsokat, bemeneti útvonalakat és a szükséges korábbi futásokat a benchmark „Megismétlés” része adja meg. A kísérleti beavatkozás a Python-futtatóban található, a CloudScope saját járműmodelljétől elkülönítve. [Mérési jegyzőkönyv](StonexExternalSlamBenchmark.md) · [Kísérleti terv és VehicleTurn](StonexSlamKiserletiTerv.md) · [Pontos átvitel és dőléskorrekció](../scripts/stonex_stationary_update.py) · [Visszajátszás](../scripts/benchmark_stonex_fast_lio.py) · [Kiértékelés](../scripts/score_stonex_stationary_update.py)
