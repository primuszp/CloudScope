# Stonex X200GO fájlleltár és a gyári feldolgozás

**Állapot 2026. november 30-án, az SN57/002 (`D:/SLAM_PRJ_002`) felvétel alapján.** A cél a nyers mérési fájlok teljes megértése, majd a gyári `REAL_SLAM` eredmény reprodukálása. A pálya javítása ezután következik.

## Nyers fájlok

Minden `fm*` fájl `feimarobotics-slam-…` fejléccel kezdődik. A második név adja a tartalmat: `imu`, `raster`, `nav-rtk`, `raw-rtk`.

| Fájl | Méret (SN57) | Tartalom | Állapot a CloudScope-ban |
|---|---:|---|---|
| `*_SLAM_Pandar_*.fmlidar` | 18,8 GB | Hesai XT32M2X v6.1 UDP-csomagok, 32 csatorna, erős és utolsó visszaverődés. | **Dekódolva** (`StonexLidarRecording`). A csatornaszögek névlegesek, lásd lent. |
| `*_Ec_Data.fmraster` | 65 MB | A forgó LiDAR-fej rotorjeladója. | **Dekódolva** (`StonexEncoderRecording`). A pontidőket rotorjelhez igazítjuk. |
| `*_Hp_Imu.fmimr` | 76 MB | I2000 IMU, gyorsulás és szögsebesség, ellenőrzőösszeggel. | **Dekódolva** (`StonexGyroRecording`, `--stonex-export-imu`). |
| `*_Rtk.dfnav` | 0,4 MB | NMEA-szöveg: GGA és RMC, kb. 1 Hz. | **Olvasva** (Python-szkriptek, `STONEXINFO`). Mind a 2294 GGA önálló (minőségkód 1). |
| `*_Rtk.fmnav` | 8,7 MB | NovAtel bináris BESTPOS (42) és BESTVEL (99), 20 Hz, mindkettőből 45 897 üzenet. | **Most azonosítva.** Mind `SINGLE` megoldás. Medián σ: 2,6 m (szélesség), 1,5 m (hosszúság), 2,7 m (magasság). 33 műhold látszik, ebből 24 vesz részt a megoldásban. |
| `*_Rtk.fmcompb` | 21,6 MB | NovAtel RANGECMP nyers kód- és fázismérés, 5 Hz. | **RTKLIB `convbin` olvassa.** Utólagos PPK-hoz bázisállomás kell. A GLONASS-fázis visszaállítása nyitott. |
| `COLOR_CAM/corcam_{1,2}.h265` | 3,8 + 4,0 GB | Két színes kamera H.265-videója. | Nem dekódoljuk. |
| `COLOR_CAM/corcam_{1,2}.ts` | 0,5 MB | Képkockánkénti GPS-hét másodperc szövegesen, kb. 15 kép/s. | Nem olvassuk. |
| `slam_calib.yaml` | 5,7 KB | Hardverkalibráció és kamera-paraméterek. | Részben használt, lásd lent. |
| `pano_calib.yaml` | 19,8 KB | Kamerakalibráció AprilTag-célpont-azonosítókkal és pixelkoordinátákkal (OpenCV YAML). | Nem használjuk. |
| `Description_File.txt` | 1,3 KB | Fájllista, tartalom, méret és CRC64. | Nem ellenőrizzük. Az `.fmlidar` sorában a méret hibásan 2048. |

### `slam_calib.yaml`

| Mező | Jelentés | Használat |
|---|---|---|
| `lidar2rasterR`, `raster2bodyR` | Fej–rotor és rotor–test forgatás (kvaternió, 1,74° és 0,39°). | `StonexScanSource` olvassa. |
| `pcl2imuR`, `pcl2imuT` | Pontfelhő–IMU forgatás (1,31°) és eltolás: (0,05813; −0,00216; 0,10276) m. | **Nem olvassuk.** A `StonexMountCalibration` egy SHA-256 alapján kiválasztott, a gyári LAS-hoz illesztett profilt használ. Ennek eltolása (0,0563; −0,0101; 0,1025) m, közel a gyárihoz. |
| `lidarCorrect` | [2,0; 0,010649; 0,001506]. Jelentése ismeretlen, talán távolság- vagy időkorrekció. | Nem használjuk. |
| `code` | Base64, 817 db float32, az első 32 bites egész 2. Benne van 31 elevációszerű érték −20,817° és +19,345° között, összekevert helyeken. A névlegestől való eltérésük három csoportot alkot: az 1–6. csatornán kb. −0,15°, a 7–25.-en kb. −0,09°, a 26–32.-n kb. −0,03°. A 0° körüli csatorna és az esetleges azimutkorrekciók a 426 kis érték (±0,12°) között lehetnek. Ezek sorrendje nem fejthető vissza egyértelműen. | **Nem használjuk, és a mérés szerint nem is érdemes.** Lásd lent. |
| `mountTolaserTransform_*`, `camera_instrinsic_*`, `T_imu2*cam*_refine` | Két kamera belső paraméterei és rögzítése. | Nem használjuk. |

### A `code` szögeinek próbája a gyári LAS-on

A gyári kezdés utáni első 10 s-ban a műszer állt. Ennek a szakasznak minden LiDAR-csomagját négyféle szögtáblával exportáltuk a CloudScope rögzítési profiljával. Ugyanezen idő gyári LAS-pontjait (2,19 millió pont, 10 kulcskocka) az első gyári pózzal testkoordinátákba vittük. Az összevetés pont–sík távolsággal történt, 2–40 m közötti távolságon. Mindkét exportra külön merev illesztést is számoltunk: a páros mintákon illesztettünk, a páratlanokon értékeltünk.

| Szögtábla | Pont–sík medián, illesztés nélkül | Merev illesztés után: 2–10 / 10–20 / 20–40 m |
|---|---:|---:|
| Névleges (19,5° − 1,3°·i) | **13,2 mm** | **9,1 / 12,3 / 17,6 mm** |
| `code`-értékek, monoton sorrend, 0-s azimut | 16,6 mm | 13,5 / 17,6 / 27,6 mm |
| Ugyanez a közös −0,091°-os eltolás nélkül | – | 9,6 / 12,5 / 17,7 mm |
| Ugyanez ellentétes előjellel | – | 9,1 / 12,7 / 19,1 mm |

A gyári pontfelhőhöz a névleges szögek illeszkednek a legjobban. A `code`-értékek közös −0,09°-os eltolása rontja az egyezést. A csatornák közötti eltérés alakja a mérés felbontásán belül semleges. A gyári feldolgozás tehát vagy nem így használja ezeket az értékeket, vagy a rögzítéssel együtt kompenzálja őket. A csatornaszögek ezért nem magyarázzák a reprodukciós eltérést, és a dőlés-sodródásnak sem valószínű okai. A távolsággal növekvő, kb. 0,03°-nak megfelelő maradékot a rögzítési profil finomítása csökkentheti.

## Gyári kimenet (`REAL_SLAM`)

| Fájl | Tartalom |
|---|---|
| `log-*.log` | A műszeren futó feldolgozás naplója, 22 179 sor. |
| `optimised_*.bin` | 2191 póz, 52 bájtos rekord: `uint32` index, `float64` GPS-hét másodperc, 3×`float64` pozíció, 4×`float32` xyzw-kvaternió. **1,005 s-onként egy kulcskocka.** |
| `optimised_*_4_{1..4}.las` | LAS 1.2, 3-as pontformátum, 34 bájt pontonként, RGB. Összesen 605,6 millió pont, helyi méteres rendszerben, 0,1 mm-es skálával, georeferencia nélkül. A pontok GPS-idője a kulcskocka ideje. A négy rész időben egymást követő kb. 550 s-os szakasz. A visszaverődés-bájt értéke 9, az osztály 0. |
| `output.yaml` | Csak az ideiglenes mappa útvonala. |

### Amit a napló a gyári feldolgozásról elárul

- Verziók: `SLAM200 alg 20251020-1020 post 251021-1325 rtk 20251024_1330`.
- **Valós idejű feldolgozás a műszeren**: 21 924 keret 2204,6 s alatt, 0,101 s-onként. A processzoridő végig tartotta a valós időt. A kimeneti pálya minden tizedik keretből vesz egy kulcskockát.
- Az alkalmazás felé kb. 10 s-onként ment előnézeti pontfelhő.
- Hat rövid adatvesztés (`Read 0 loss 2–3`).
- Utófeldolgozás: `Got loop 0`, tehát nem volt hurokzárás. Az RTK-optimalizálás nem futott le: a `../oriented.txt` UTM-transzformációs beállítás hiányzott (`rtk opt fail`).
- **A gyári pálya ezért a valós idejű LiDAR–IMU-odometria kimenete, RTK és hurokzárás nélkül.** Ez magyarázza, hogy a gyári pálya is dől: álló helyzetben kb. 1,3° RMS-sel tér el a gyorsulásmérő függőlegesétől. A nyers GNSS-hez mért magasságváltozása a teljes úton 29 m-rel kisebb.

## Eltérések a CloudScope és a gyári feldolgozás között

| Tárgy | Gyári | CloudScope most |
|---|---|---|
| Keretidő | 0,101 s, minden csomag | 0,2 s; a benchmark minden 10., a `Timed` mód minden 5. csomagot olvassa |
| Csatornaszögek | A gyári LAS a névleges szögekkel egyezik a legjobban | Névleges (felülírható `lidar_angles.csv`-vel) |
| Fej–IMU rögzítés | `pcl2imuR/T` | A gyári LAS-hoz illesztett, egyetlen műszerre rögzített profil, 2026-11-30-án három megállás összes visszaverődésével finomítva |
| Kimenet | 1 Hz-es kulcskockák, pontok a kulcskocka idejével | Minden keret egy póz, 0,18 m-es voxelezés |
| GNSS, hurokzárás | Egyik sem jutott érvényre | VehicleTurn: hurokzárás, ritkán. GNSS nincs. |

## A rögzítési profil finomítása a gyári LAS-hoz

Az új `--stonex-export-head <felvétel> <kimenet> <kezdet s> <hossz s>` minden visszaverődést a LiDAR-fej koordinátáiban ír ki, a rotorjeladó szögével együtt. Három igazolt megállásnál (84, 298 és 466 s) a fej, a rotortengely és az eltolás nyolc paraméterét pont–sík távolsággal illesztettük a gyári LAS-hoz. A gyári pózokat a pontidőre interpoláltuk. Medián maradékok, szakaszonként 120 000 véletlen visszaverődéssel:

| Profil | 84 s | 298 s | 466 s |
|---|---:|---:|---:|
| Korábbi tapasztalati profil | 12,1 mm | 12,4 mm | 10,0 mm |
| Csak a 84 s-ra illesztve | 8,0 mm | 9,4 mm (kihagyott) | 7,3 mm (kihagyott) |
| Mindhárom megállásra illesztve, beépítve | 7,9 mm | 8,9 mm | 7,0 mm |

A korrekció: a fej 0,29°-kal, a rotortengely 0,15°-kal fordul el, az eltolás 4,3 / 8,9 / 2,6 mm-rel módosul. Az új eltolás (60,6 / −1,2 / 105,2 mm) y-összetevője a `pcl2imuT` (58,1 / −2,2 / 102,8 mm) közelébe került.

**Hatás a VehicleTurn-re, azonos kóddal, csak a profilt cserélve:**

| Felvétel | Gyári RMS / végpont, régi → új (m) |
|---|---:|
| SN56/002 | 4,600 / 9,579 → **2,496 / 5,748** |
| SN56/003 | 1,881 / 3,812 → **1,308 / 2,823** |
| SN56/004 | 1,143 / 1,451 → **0,544 / 0,884** |
| SN57/002 | **5,269 / 5,070** → 19,248 / 36,144 |

Az SN57 végpontjának romlása nem a helyi geometria hibája. A végponteltérés testkoordinátás lépésekből adódó tagja 7,14 m vízszintes és −3,57 m függőleges eltérésről 0,63 és +0,43 m-re csökkent a 4,6 km-es úton. **A CloudScope helyi mozgásbecslése az új profillal gyakorlatilag reprodukálja a gyári helyi mozgást.** A teljes eltérést most az orientáció időbeli különbsége adja: a végén 1,74° irányszögben és kb. 2° dőlésben. A nyers GNSS szerint a régi profil és a gyári pálya irányszöge együtt sodródott (+1,29° és +1,47° az út elejétől a végéig). Az új profillal ez −0,03°. A GNSS-hez illesztett 2D alak RMS-e 2,95 m: jobb, mint a gyári pályáé (3,26 m) és a régi profilé (3,48 m). Az álló dőlés RMS-e 1,98°-ról 1,76°-ra, a magasságváltozás eltérése a GNSS-hez 7,0 m-ről 6,2 m RMS-re csökkent.

## Javasolt következő lépések a reprodukcióhoz

1. ~~A `code` mező szögeinek használata.~~ A gyári LAS-on végzett próba szerint nem javít, lásd fent.
2. ~~A rögzítési profil levezetése a `slam_calib.yaml`-ból.~~ Egyetlen műszerrel nem ellenőrizhető. Az SN56 és SN57 mappák **ugyanazt a műszert** jelölik (X200GO2601217, azonos `slam_calib.yaml`). A tapasztalati profilban a rotortengely a fej xy-síkjában fekszik (eleváció 0,05°), de a fej −Y tengelyétől 19,0°-kal elfordulva. Ez egy azimut-nullpont konvenció, amelyet a fájl nem tartalmaz. A `lidar2rasterR` (1,74°) és `raster2bodyR` (0,39°) kis forgatásait egy ilyen öt szabadsági fokú konvenció pontosan elnyelné, ezért két különböző műszer kalibrációja nélkül nem dönthető el, hogy a lánc helyes-e. A `pcl2imuR` közel egység (1,31°), tehát a gyári pontfelhő-rendszer gyakorlatilag az IMU-rendszer. A tapasztalati eltolás a `pcl2imuT`-től 1,8 / 7,9 / 0,2 mm-re van. Az álló kezdés 10 s-án a gyári LAS-hoz számolt merev illesztés még 0,18°-os forgatást és 14 mm-es eltolást talált a tapasztalati profilhoz képest. Ezért a rögzítést a gyári LAS-hoz finomítottuk, lásd fent.
3. **Gyárihoz hasonló keretezés**: 0,1 s-os keretek, minden csomag, 1 Hz-es kulcskocka-kimenet.
4. **Reprodukciós mérce**: a pozíció mellett az orientáció időbeli egyezése (dőlés és irányszög), valamint pontfelhő–pontfelhő eltérés a gyári LAS-hoz (`scripts/check_stonex_map.py`).
5. **Bemért ellenőrzőpontok (jeltárcsák)** az abszolút pontossághoz, a gyári eredménytől függetlenül.
