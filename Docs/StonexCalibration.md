# Stonex SLAM200 kalibráció és a feldolgozás határai

2026. december 16. • [Feldolgozás és színezés](StonexFeldolgozas.md) • [Fájlformátumok](StonexX200GO_Fajlleltar.md) • [Mérési táblázat](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/validation.csv)

**Ismeretlen sorozatszámú SLAM200 felvételén az `Auto` saját adatokból becsüli a LiDAR forgástengelyét.** Az eredmény helyi térkép és pálya. A [LiDAR–IMU kalibráció](StonexLidarImu.md) a tájolást, a fizikai eltolást és az időeltolást külön ellenőrzi. A kalibráció részleges is lehet. A kamerához és a geodéziai tájoláshoz továbbra is külön illesztés kell.

## Kipróbálás

A nyers könyvtárban egy-egy támogatott Hesai v6.1 `.fmlidar`, jeladó `.fmraster` és az adott egység `slam_calib.yaml` fájlja szükséges. A giroszkópos ellenőrzés és az IMU-illesztés I2000 `.fmimr` adatot igényel. A kalibrációhoz legyen legalább 3,2 másodpercnyi mozdulatlan szakasz, több irányban látható, állandó felületekkel. A későbbi mozgásban több tengely körüli fordulás segíti az IMU-illesztést.

```text
STONEXINFO "D:\Meres\Nyers"
STONEXMODES
STONEXSLAM "D:\Meres\Nyers" "D:\Munka\auto-proba" 0 120 Auto
```

A kezdés és a hossz másodpercben értendő. A kimenethez új könyvtárnevet adj. A pályaszakasz kezdete független a kalibrációs szakasztól. Az `Auto` először a nyers mappa `cloudscope-rotor.json` fájlját keresi. Ennek hiányában az 1., 5., 10., 20., 40. és 80. másodpercnél próbálkozik, rövid felvételnél a legelején. Hibás mentés vagy sikertelen becslés esetén indoklással megáll. A nyers mappát a visszajátszás érintetlenül hagyja.

Ha máshol állt a műszer, az ismert állás kezdetét add meg külön. A parancs csak a forgástengelyt becsüli, és új JSON-fájlt készít. A következő példa a 95. másodperctől dolgozik.

```text
STONEXCALIBRATE "D:\Meres\Nyers" "D:\Munka\tengely.json" 95
```

Az ellenőrzött fájl a nyers könyvtárban `cloudscope-rotor.json` néven aktiválható. Ügyelj a változatlan mechanikai rögzítésre. A sorozatszám, a YAML teljes SHA-256 lenyomata és az opcionális `lidar_angles.csv` lenyomata egyezzen. A korábbi söprés minőségi adatai a kalibráláskor használt mérésre vonatkoznak.

## Eredmények és profilok

- Az `Auto` kimenetében a `map.ply` és a `trajectory.csv` helyi LiDAR-koordinátákban készül, a `cloudscope-rotor.json` a két söprés eredményét tartalmazza. A pálya becslésébe sem a korábbi profil, sem a bemért tárcsák, sem a gyári pálya nem kerül be.
- A mozgásból becsült paraméterek ellenőrző fájlja a `cloudscope-rig-check.json`. A `cloudscope-calibration.json` csak elfogadott IMU-tájolásnál jön létre. Az `autoAlignment` mező jelzi a becslés eredetét. Automatikus profilnál a `leverArmEstimated: false` mellett a nulla eltolás csak a választott helyi origót jelöli. Az `imuOffsetSeconds` értéke hiányozhat vagy null lehet. Ez ismeretlen óraeltolást jelent. Az IMU-becslés nem módosítja visszamenőleg a LiDAR-pályát. Külön ellenőrzés után a profil a nyers könyvtárba helyezve próbálható ki a `Calibrated` vagy `Timed` móddal.
- A helyi `cloudscope-calibration.json` elsőbbséget élvez a [beépített profillal](../Source/CloudScope.Core/Loading/Stonex/Calibration/Profiles/X200GO2601217.profile.json) szemben. Hibás vagy másik műszerhez kötött fájlnál a profilt igénylő módok leállnak. Az `Auto` ettől függetlenül a saját tengelyfájlját használja.
- A `stonex-frame.json` maradjon a pálya mellett. A jelölt helyi és névleges pályák színezését a program megakadályozza. Régi CSV-k mellett ez a jelölés hiányozhat. Azonos kalibráció esetén a fájl önmagában nem igazolja a felvétel azonosságát.

### Saját, bemért profil

A fenti beépített JSON mutatja az 1-es verzió szerkezetét. Saját értékeket adj meg. A `serial` a YAML `sn` mezője, a `calibrationSha256` értéke a PowerShell `Get-FileHash` parancsával kérhető le. A `headAtZero` és az `imuToBody` egységkvaterniók sorrendje X, Y, Z, W. A fej pontját először a nullhelyzeti forgatás, majd a `rotorAxis` egységtengely körüli jeladószög forgatja, végül hozzáadódik az `offsetMeters` vektor. Az IMU forgásait ugyanebbe a rendszerbe kell átvinni. Az opcionális `imuOffsetSeconds` a LiDAR időpontjához adandó, másodpercben értendő. A támogatott tartomány ±40 ms.

A `video` szakasz elhagyható. Színezéskor a két `T_imu2…_refine` mátrixnak a profil rendszeréhez kell tartoznia. A két kamera korrekciója radiánban megadott forgásvektor, az `exposureLagSeconds` másodperc. A támogatott nyers halszemmodell 3000 × 3000 képpontos. Helyi profilban hagyd el a `maskResource` mezőt, és készíts [saját járműmaszkot](StonexFeldolgozas.md#a-jármű-kitakarása). Automatikus IMU-profilhoz nem társítható kamera. A [gyári tengelykonvenciót](StonexPclFrame.md) a program diagnosztikai célra használja. A fej és a rotor önálló kalibrációjára továbbra is szükség van.

## Mi stabil és mi kísérlet?

A [Stonex forrásai](../Source/CloudScope.Core/Loading/Stonex) feladat szerint különülnek el, a meglévő CloudScope.Core projekten belül. A felület és a parancssori ellenőrzőprogram ugyanazt a [módlistát](../Source/CloudScope.Core/Loading/Stonex/Slam/StonexSlamModes.cs) használja.

| Terület | Szerep és hatókör |
|---|---|
| `OPENSTONEX`, `STONEXINFO` | Bejáratott munkafolyamat a kész LAS/LAZ betöltésére és a támogatott nyers fájlok leltárára. A leltár nem pontossági tanúsítvány. |
| `IO`, `Calibration` | Szenzoradatok, időbélyegek, YAML és profilok. A forgástengely és az IMU önkalibrációja kísérleti. |
| `Slam` | Közös pályaszámítás. Öt kísérlethez elég a bemért profil nélküli felvétel. Ezek a `Lidar` (alapértelmezés), a `Gyro`, az `Auto` és az X200GO [FactoryYaml](StonexFactoryYaml.md) és [FactoryGnss](StonexFactoryGnss.md) módja. |
| [Research](../Source/CloudScope.Core/Loading/Stonex/Research/StonexResearchModes.cs) | 7 profilhoz kötött és 18 járműves GNSS-változat. Az inerciális, regisztrációs és pályakorrekciós eljárások külön almappákban vannak. Csak kifejezett módválasztással indulnak. |
| `Colorization`, `Georeferencing`, `Export` | Külön vetítés és maszkolás, illesztőpont-kezelés, valamint kimenetírás. A videós színezés kísérleti. |

## A korábbi, csak tájolást becslő változat ellenőrzése négy felvételen

Az alábbiak a kiinduló módszer eredményei. Az új változatot a [közös kalibráció visszamérése](StonexLidarImu.md) ismerteti.

A [tengelybecslő](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexRotorCalibration.cs) két 1,6 másodperces söprést vizsgál. A keresés több felbontásban minimalizálja az elfoglalt tércellák számát. A helyi síkok szerinti finomítás csak érvényes ellenőrzéssel fogadható el. Érvényes rácsos eredményt akkor cserél le, ha javul az átfedés és nem nő a második söprés cellaszáma. A két szög becslése egyenként legfeljebb 0,25°-kal térhet el. A 12 cm-es cellák Dice-átfedése legalább 20% legyen. Az eljárás a ±2°-os elforgatások megkülönböztethetőségét is vizsgálja.

Az [IMU-illesztő](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexImuAlignment.cs) legalább 24 használható elfordulást kér, minden negyediket kihagyja az illesztésből. Mindkét részben több forgástengely szükséges. A kihagyott mozgások relatív szögsebesség-RMS-ének 20% alatt, a két rész külön becsült tájolása közötti szögnek 5° alatt kell maradnia.

Mind a négy próbán az 1. másodperctől sikerült a tengelybecslés. Az alábbi 120 másodperces, fordulókat is tartalmazó szakaszokon 600–600 póz készült. A parancssori ismétlés alakja `dotnet CloudScope.CommandChecks.dll --stonex-replay <nyers> <új-kimenet> <kezdés> 120 Auto`.

| Felvétel | Kezdés (s) | Tengelyeltérés | Átfedés | IMU relatív RMS | Két IMU-becslés eltérése | IMU-profil |
|---|---:|---:|---:|---:|---:|---|
| SN56/002 | 310 | 0,151° | 39,86% | 20,9% | 2,83° | elutasítva |
| SN56/003 | 25 | 0,030° | 32,72% | 13,4% | 3,57° | mentve |
| SN56/004 | 180 | 0,078° | 35,41% | 8,2% | 7,10° | elutasítva |
| SN57/002 | 1560 | 0,046° | 35,49% | 20,4% | 3,32° | elutasítva |

Az összehasonlításhoz a korábbi profil és a becslés tengelyét is visszaforgattuk a nyers fej koordinátáiba a saját nullhelyzeti forgatásuk inverzével. A mentett IMU-tájolás a közös rendszerbe forgatás után 1,34°-kal tért el a korábbi profiltól. A korábbi profil összehasonlítási alap, saját bizonytalansággal. Ezekből az értékekből nem következik a pálya centiméteres pontossága.

Mind a négy felvétel az X200GO2601217 egységről származik. Külön próbában eltérő szögű szintetikus fejjel ellenőriztük a becslőt. Egy megváltoztatott sorozatszámú rövid másolaton a mentett és a frissen becsült tengely azonos pályát és térképet adott, a beépített profil nem aktiválódott. A második fizikai műszerrel való ellenőrzés még hiányzik.
