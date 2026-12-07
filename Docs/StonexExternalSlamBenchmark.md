# Külső LiDAR SLAM próbák a Stonex X200GO adataival

A bemenet exportálása a meglévő Feima-dekódert és a műszer mért rotor- és IMU-kalibrációját használja. A könyvtárak a kísérleti Python-futtatókban indulnak. A gyári `REAL_SLAM` pályát csak a kiértékelő olvassa be.

Minden tizedik LiDAR-csomagot exportáltunk. A pontok a rotorforgás kompenzálása után a szenzorhoz rögzített koordináta-rendszerben vannak, eredeti pontidővel. A jármű mozgásának kompenzálását a vizsgált algoritmus vagy a futtató végzi. Egy képkocka alapból 0,2 s. A második próba nyolc szomszédos képkockát csoportosít. Az eredmények a gyári pálya és a `VehicleTurn` közös időtartományán belüli ténylegesen kiadott pózokon készülnek. A kiértékelő a `VehicleTurn` pályát ugyanazokra az időpontokra interpolálja, az első közös póznál igazít, és kiírja a lefedettséget, az RMS-t, a maximumot és a végponteltérést.

## Jelöltek

| Könyvtár | Vizsgált megvalósítás és előfeltétel |
| --- | --- |
| [KISS-ICP](https://github.com/PRBonn/kiss-icp) | 1.3.0, hivatalos Windows Python-csomag. LiDAR-odometria, adaptív egyezési küszöb, pontonkénti mozgáskompenzálás. |
| [small_gicp](https://github.com/koide3/small_gicp) | 1.0.1, hivatalos Windows Python-csomag. Önálló regisztrációs könyvtár. A kísérleti futtató állandó sebességű előrejelzést és gördülő Gauss-voxel térképet ad hozzá. |
| [FAST_LIO_PY](https://github.com/HViktorTsoi/FAST_LIO_PY) | A FAST-LIO2 független Python-újraimplementálása, `5041be98d15344621548e2267b45f4cd5d0cd3fc`. Valódi, időbélyegzett I2000 gyorsulást és szögsebességet kap. Az IMU tengelyeit az export a LiDAR testkoordinátáihoz forgatja. Ebben a kísérletben a két origó egybeesését feltételeztük. |
| [KISS-SLAM](https://github.com/PRBonn/kiss-slam) | KISS-ICP, helyi térképek és hurokzárás, a `3d4d1fab` revízió Windowsra fordított 0.0.2 csomagjával. A külső forráskönyvtárban a CMake-csomagolási kulcsok és az MSVC figyelmeztetéseinek kezelése változott. |
| [CT-ICP](https://github.com/jedeschaud/ct_icp) | Folytonos idejű LiDAR-odometria, `d4678131`. Az upstream Windows-fordításhoz a külső tesztkönyvtárban CMake-, fejléc- és fájlútvonal-javítások kellettek. |
| [LIO-SAM](https://github.com/TixiaoShan/LIO-SAM) | Az eredeti bemenet pontidőt, gyűrűazonosítót és külső orientációt szolgáltató IMU-t vár. A Stonex külső rotora miatt külön ellenőrizendő, hogy a nyers lézercsatorna alapján képzett tartománykép a várt geometriát adja-e. |
| [FAST-LIVO2](https://github.com/hku-mars/FAST-LIVO2), [R3LIVE](https://github.com/hku-mars/r3live) | A fotón szereplő vizuális LiDAR–IMU rendszerek. A teszthez ellenőrzött kameraképek és közös pont–kép időalap szükséges. A FAST-LIVO2 kamera nélkül is választható LIO módja külön ROS-os jelölt. |

## Lefutott rövid kontrollok

Cellánként RMS / maximum / végpont, méterben. Az itt megadott 0,2 s-os `VehicleTurn` kontroll a LiDAR-odometriai képkockák időpontjait használja. A FAST_LIO_PY pontideje néhány ezredmásodperccel eltérhet a névleges képkockavégtől. A kiértékelő minden futáshoz a saját közös időpontjain újraszámolja a kontrollt.

| Futás 0,2 s-os képkockákkal | SN56/002 | SN56/003 | SN56/004 |
| --- | ---: | ---: | ---: |
| VehicleTurn | 4,600 / 9,624 / 9,579 | 1,881 / 3,870 / 3,812 | 1,143 / 2,356 / 1,451 |
| KISS-ICP | 3,416 / 5,565 / 5,005 | 2,355 / 4,182 / 4,132 | 3,235 / 6,484 / 6,266 |
| KISS-SLAM | 3,298 / 5,416 / 4,499 | 2,281 / 4,001 / 3,967 | 3,191 / 6,392 / 6,170 |
| small_gicp | Kevés kezdő átfedés | — | 5,024 / 9,437 / 9,424 |
| FAST_LIO_PY | 1,222 / 2,344 / 2,324 | 2,274 / 5,059 / 5,011 | 2,167 / 3,653 / 3,477 |

A KISS-SLAM a négy teljes SN56 futásban nulla hurokzárást fogadott el. A FAST_LIO_PY az SN56/002 saját időpontjain a `VehicleTurn` 9,589 m-es végponteltérését 2,324 m-re csökkentette. Az álló kontrollon a gyári végponthoz képest 0,043 m a `VehicleTurn`, 0,077 m a KISS-ICP és a KISS-SLAM, 0,167 m a FAST_LIO_PY eltérése. A small_gicp az első illesztésnél a 20%-os átfedési küszöb alatt maradt az álló kontrollon és az SN56/002-n.

Az 1,6 s-os keretek javították az álló KISS-ICP kontrollt (0,028 m-es végponteltérés). Mozgás közben az átfedés javulása mellett megnőtt a képkockán belül becsülendő elmozdulás. Az SN56/002 és az SN56/004 végponteltérése KISS-ICP-vel 17,247 és 19,218 m-re, small_gicp-vel 374,141 és 194,719 m-re nőtt. Az SN56/004-en a FAST_LIO_PY ezen a beállításon 152 pózt adott ki 197 bemeneti keretből, és a közösen lefedett 236,8 s végén már 2357 m volt az eltérés.

## Teljes SN57/002, 4,609 km

| Futás | Közös pózok | RMS / maximum / végpont (m) | Legrosszabb 100 / 500 m-es szakasz (m) |
| --- | ---: | ---: | ---: |
| VehicleTurn, 0,2 s | 11 011 | **5,269 / 10,314 / 5,070** | 0,759 / 6,469 |
| FAST_LIO_PY, 0,2 s | 11 011 | 65,261 / 135,759 / 126,459 | **0,669 / 6,334** |
| KISS-ICP, 0,2 s | 11 011 | 90,404 / 195,266 / 185,480 | 1,079 / 9,721 |
| KISS-SLAM, 0,2 s | 11 011 | 90,285 / 194,595 / 184,839 | 1,062 / 9,682 |
| small_gicp, 0,2 s | 11 011 | 111,982 / 180,597 / 159,172 | 1,886 / 13,839 |
| KISS-ICP, 1,6 s | 1376 | 218,291 / 430,937 / 423,557 | 8,560 / 14,332 |
| small_gicp, 1,6 s | 1376 | 1585,862 / 2409,690 / 2409,433 | 111,074 / 490,329 |

A FAST_LIO_PY saját időpontjain a `VehicleTurn` legrosszabb 100 és 500 m-es hibája 0,745 és 6,408 m, a végpontja 5,074 m. A FAST_LIO_PY teljes gyári egyezése ennek ellenére gyenge. A gyári pályára utólag illesztett diagnosztikai merev transzformáció az RMS-t 65,261-ről 12,448 m-re csökkentette 9,466° forgatással. Az orientáció és az első közös póz ezért fontos a hosszú eltérés értelmezéséhez. Az elfogadási mérésekhez az első közös póz szerinti igazítást használtuk.

A KISS-SLAM a hosszú futásban is nulla hurokzárást fogadott el. A teszt legígéretesebb külső jelöltje a FAST-LIO2-vonal, főleg az SN56/002 javulása és a hosszú út helyi szakaszhibái alapján. A teljes pályák közül a `VehicleTurn` egyezett a legjobban a gyártó rekonstrukciójával.

## CT-ICP követési próba

A 0,2 s-os keretekkel a robusztus vezetési profil az első két illesztés egyikénél hibával állt le mind a négy vizsgált felvételen. Az alap vezetési profil ugyanezt tette az SN56/004-en. Az 1,6 s-os keretekkel az alap profil az SN56/004-en 46, az SN56/002-n 75, az SN57/002 elején 91 elfogadott keret után állt le. Az utolsó közös pózon rendre 21,198, 161,077 és 12,109 m volt az eltérés. Ezek részpályák. A robusztus profil az álló kontroll 78 keretét végigfeldolgozta, a 73 közös pózon 0,060 m RMS-t és 0,045 m végponteltérést adott. A hosszabb, sűrűbb számítású robusztus próbákat a mozgó felvételeken a mért feldolgozási sebesség miatt megszakítottuk. Az SN57-en addig a 1,41 GB-os exportból 62 MB-ot olvasott be. A megszakított futások adatai kimaradtak a pontossági táblázatokból.

## A FAST-LIO2 próba folytatása

A FAST_LIO_PY hosszú visszajátszásán a dőléseltérés az első közös póztól számított 300 s-nál 1,84°, 900 s-nál 7,48°, a végén 10,31°. A végponti irányszögeltérés nagysága 0,85°. Az álló IMU-szakaszokból a becsült világrendszerbe transzformált függőleges az első és az utolsó megfigyelés között 8,53°-ot változik. Az álló megfigyelés megerősíti, hogy a dőlés eltérése menet közben épül fel.

A végponti eltérésből a gyári Z tengelyen −122,186 m az orientáció és −3,006 m a testkoordinátákban becsült elmozdulás hozzájárulása. Ha a kész FAST_LIO_PY pálya helyi lépéseit a gyári orientációkkal vetítjük vissza, 7,443 m a végpont és 4,810 m a pozíció RMS-eltérése. Ez diagnosztikai számítás gyári orientációval. Egy álló IMU-ablakokból utólag felépített, menetirányra merőleges dőléskorrekció a hosszú pálya végpontját 27,459 m-re javította, az SN56/002-ét 5,979 m-re rontotta. A két eredmény együtt az orientációbecslés vizsgálatát indokolja.

Az IMU-inicializálás két próbája az SN57/002 első 430 másodpercén és a teljes SN56/002, SN56/004 felvételen futott. A `VehicleTurn` mindhárom felvételen elfogadta a kezdeti 4,8 s-os ablakot álló IMU-mérésként.

- A `--imu-init-samples 4800` a FAST_LIO_PY saját inicializálását hosszabbítja meg, így a térkép indulása is későbbre esik. Az SN57 részlet végponteltérése 5,901-ről 5,943 m-re, az SN56/004-é 3,477-ről 3,766 m-re változott. Az SN56/002-n a futás elvesztette a követést, és csak 682 pózt adott ki a szokásos 2163 helyett.
- A `--imu-prior-seconds 4.8` ugyanabból az álló időablakból veszi az inicializáló IMU-mintákat, az eredeti térképkezdés mellett. Az alábbi értékeket azonos időpontokon és az első közös póz szerinti igazítással mértük.

| Felvétel | Eredeti RMS / végpont (m) | 4,8 s-os IMU-előzetes RMS / végpont (m) | Végső dőléseltérés előtte / utána |
| --- | ---: | ---: | ---: |
| SN57/002 első 430 s | 2,241 / 5,901 | 2,212 / 6,109 | 2,588° / 2,638° |
| SN56/002 | 1,222 / 2,324 | 1,210 / 2,577 | 0,582° / 0,774° |
| SN56/004 | 2,167 / 3,477 | 1,967 / 3,423 | 1,577° / 1,426° |

Az inicializálás változtatása egyik próbában sem adott egyenletes javulást. A teljes pályás mérce az SN57-en 5,269 m RMS, 10,314 m maximum és 5,070 m végpont. A 100/500 m-es szakaszhibák, az álló függőleges ismételhetősége és a rövidebb futások eredményei jelzik, hogy egy javulás több útvonalon is megmarad-e.

## Windowsos C++ FAST-LIO2 visszajátszás

A különálló tesztfuttató a FAST-LIO `7cc4175` állapotából veszi át az IMU-predikciót, a pontfelhő mozgáskompenzációját, az IKFoM szűrőt, a pont–sík mérést és az ikd-Tree térképkezelését. A ROS adatátvitel helyén közvetlenül a bináris exportokat használja. A C++ és a Python futás ugyanazokat a pont- és IMU-időket, tengelyeket és fő paramétereket kapja, köztük a 0,5 m-es voxeleket, a 60 m-es térképkezelési paramétert és a három iteráció beállítását. A C++ saját 200 m oldalú térképdoboza, PCL szűrője és IMU-szinkronja megmaradt. A Windowsos háttérszálas ikd-Tree újraépítés több futásban hosszú várakozást okozott, ezért a tesztbuild az upstream szinkron újraépítési útját használja minden faméretnél. A pont–sík munkapuffereket indexelés előtt a szükséges méretre állítja. [FAST-LIO2 tanulmány](https://arxiv.org/abs/2107.06829) · [Vizsgált upstream forrás](https://github.com/hku-mars/FAST_LIO/tree/7cc4175de6f8ba2edf34bab02a42195b141027e9)

A három módszert a FAST_LIO_PY azon pózidőpontjain értékeltük, amelyeket minden pálya és a gyári referencia is lefed. Az igazítás minden esetben az első közös pózhoz történt.

| Felvétel | Közös pózok | C++ FAST-LIO2 RMS / végpont (m) | FAST_LIO_PY RMS / végpont (m) | VehicleTurn RMS / végpont (m) |
| --- | ---: | ---: | ---: | ---: |
| SN56/001 álló | 583 | 0,024 / 0,029 | 0,173 / 0,167 | 0,026 / 0,043 |
| SN56/002 | 2132 | 2,434 / 4,098 | 1,222 / 2,324 | 4,602 / 9,589 |
| SN56/004 | 1514 | 1,838 / 3,202 | 2,167 / 3,477 | 1,143 / 1,451 |
| SN57/002 első 430 s | 1731 | 2,067 / 4,562 | 2,241 / 5,901 | 1,284 / 3,027 |
| SN57/002 teljes | 11 011 | 42,503 / 86,018 | 65,261 / 126,459 | 5,270 / 5,074 |

Az SN57-részletből 346 s, azaz 713 m értékelhető a gyári pálya időbeli lefedése alapján. A végső dőléseltérés a C++-nál 1,378°, a Pythonnál 2,588°, a `VehicleTurn` esetén 0,908°. Négy álló ablakban a gyári pálya látszólagos függőlegesének változása 0,554°, a C++ pályáé 0,612°, a Pythoné 0,955° az első és az utolsó álló megfigyelés között.

A teljes C++ futás 11 439 LiDAR-keretet dolgozott fel, 11 436 pózt adott, és minden pozíciófrissítéshez talált illesztéseket. A közös szakasz 4609 m. A maximális pozícióeltérés 90,277 m, a legrosszabb 100 és 500 m-es szakaszhibák 0,736 és 5,142 m. Ugyanezek a szakaszhibák a `VehicleTurn` futásán 0,745 és 6,408 m. A külön futtatott 430 s-os C++ pálya bájtról bájtra egyezik a teljes futás azonos részével.

A C++ pálya a végén 5,187° dőléseltérést mutat. A gyári Z irányban mért −84,702 m végponti eltérésből −83,078 m az orientáció és −1,624 m a helyi elmozdulások hozzájárulása. Ha diagnosztikai célból a saját becsült lépéseket a gyári orientációkkal vetítjük vissza, a 3D végponteltérés 8,197 m. Mindkét FAST-LIO futásban az orientáció eltérése kilométeres távon erősen összeadódik. A teljes gyári pályához a `VehicleTurn` áll közelebb.

A C++ naplók, pályák és a közös időpontokon számolt CSV-eredmények a `D:/CloudScopeCache/X200GO_ExternalSLAM_20261125` könyvtárban vannak. A teljes eredmények fájlnevei `cpp_sync_57_002_full.csv`, `57_002-full-sync-cpp-metrics.csv` és `57_002-full-orientation-metrics.txt`.

### A LiDAR–IMU karhossz hatása

A két felvétel kalibrációs fájljában ugyanaz a `pcl2imuT` szerepel, `[0.05813, -0.00216, 0.10276]` m. A tengelyek már az exportkor a szenzorház koordinátarendszerébe kerültek. A gyári eltolás pontos tengely- és origókonvenciója nincs igazolva, ezért mindkét megvalósításban kipróbáltuk a fájlban szereplő vektort és az ellentettjét. Minden esetben a LiDAR origóját hasonlítottuk össze közös időpontokon. [A FAST-LIO extrinzikus konvenciója](https://github.com/hku-mars/FAST_LIO/tree/7cc4175de6f8ba2edf34bab02a42195b141027e9#2-prerequisites) · [LiDAR–IMU kalibráció megfigyelhetősége](https://arxiv.org/abs/2205.03276)

| Megvalósítás | Felvétel | Nulla karhossz RMS / végpont (m) | YAML szerinti előjel RMS / végpont (m) | Ellentett RMS / végpont (m) |
| --- | --- | ---: | ---: | ---: |
| Python | SN57/002 első 430 s | 2,241 / 5,901 | 2,081 / 5,643 | 2,347 / 6,393 |
| Python | SN56/002 | 1,222 / 2,324 | 1,703 / 2,519 | 1,748 / 2,944 |
| C++ | SN57/002 első 430 s | 2,067 / 4,562 | 2,390 / 5,444 | 1,995 / 4,733 |
| C++ | SN56/002 | 2,434 / 4,098 | 2,965 / 5,577 | 1,728 / 2,715 |

A névleges, 11,8 cm-es karhossz egyik előjellel sem javította következetesen a végpontot. A YAML-ban szereplő vektor SN57-részleten a Pythonnál 0,26 m javulást, a C++-nál 0,88 m romlást adott. A teljes C++ referenciapróbához ezért nulla eltolást használtunk.

## Menetirány, állások és dőléseltérés

A gyári és a `VehicleTurn` pálya elmozdulásait két másodperces, középre igazított ablakokban visszavetítettük a szenzor testkoordinátáiba. Felvételenként a legalább 1 m/s-os mintákból becsültük a jármű hossztengelyét, pozitívnak véve a domináns menetirányt. Előre- vagy hátramenetnek legalább 0,35 m/s hosszirányú sebességet és a sebességvektor hosszának legalább 90%-át kitevő tengelyirányú vetületet számoltunk. Legfeljebb 0,15 m/s teljes sebesség esetén állást jelöltünk. Az időpontok a `VehicleTurn` első exportált pózához viszonyítottak.

Külön ellenőrzésként a nyers `Rtk.dfnav` állomány ellenőrző összeggel igazolt RMC-mintáiból vettük a GNSS-sebességet és a haladási irányt. A GNSS és a térkép vízszintes irányai között egyetlen állandó szögeltolást illesztettünk. A GNSS a mozgás irányát méri, a jármű becsült hosszirányát a pózok adják. Az SN57/002-n a `VehicleTurn` pályával 2285 GNSS-epoch fedett át, ezekből 1919-ben legalább 0,35 m/s volt a GNSS-sebesség. Az irányegyeztetés medián és 95. percentilis maradéka a legalább 1 m/s-os mintákon 1,81° és 6,76°. Egyetlen értékelhető mozgó GNSS-minta sem mutatott a hossztengellyel ellentétes haladást.

| Felvétel | Közös pálya (s) | Előremenet a gyári pálya szerint (s) | Hátramenet a gyári pálya és a VehicleTurn szerint (s) | Ellentétes irányú GNSS-minta / mozgó GNSS-minta |
| --- | ---: | ---: | ---: | ---: |
| SN57/002 | 2201,99 | 1925,98 | 0,00 / 0,00 | 0 / 1919 |
| SN56/002 | 426,23 | 291,60 | 0,00 / 0,00 | 0 / 293 |
| SN56/004 | 302,59 | 276,00 | 0,00 / 0,00 | 0 / 276 |
| SN56/001 álló | 116,42 | 0,00 | 0,00 / 0,00 | 0 / 0 |

Az SN57/002-n 0,8 s-os sebességablakkal is nulla hátrameneti jelölés született. A korábbi sűrű feldolgozás 398,2–399,8 és 403,0–404,6 s közötti két téves megállásában a gyári pálya szerint átlagosan +2,51 és +2,86 m/s volt a hosszirányú sebesség. A számok a megadott ablakban és küszöb fölött felismerhető hátramenetre vonatkoznak.

A C++ dőléseltérése 270,0 s-nál érte el először legalább öt másodpercre a 0,5°-ot, 405,6 s-nál az 1°-ot és 1225,0 s-nál az 5°-ot. A három legnagyobb növekedést mutató tíz másodperces ablak mindegyike teljes egészében előremeneti volt. Kettő a Pythonnál is a legerősebbek között szerepelt. Ezek 1264–1274 és 2094–2104 s közé estek. Az igazolt 20 álló IMU-szakasz 184,4 s-ot fedett le. Egy álláson belül a C++ dőléseltérése legfeljebb 0,40°-kal változott. Az álló SN56/001 kontrollon is elérte a 0,80°-ot, miközben a tájolás magassági hozzájárulása 4 mm volt.

Az SN57/002 végpontján az előremeneti lépések −82,995 m-rel, az állónak jelölt lépések −0,018 m-rel járultak hozzá a C++ tájolás miatti függőleges eltéréshez. Különösen nagy volt a növekedés 1614–1824 s között, ahol ez a tag −39,88 m-rel változott. A kijelölt 30 s-os részablakok közül a négy legnagyobb negatív hozzájárulás ebbe az időszakba esett. Az adatok alapján a nagy végponteltéréshez elegendő az előremenetben fennálló hibás dőlés. A mérés az eltérés keletkezésének pontos okát nyitva hagyja.

A részletes idősort a `57_002-motion-tilt.csv`, az ábrát a `57_002-motion-tilt.png` tartalmazza a benchmark gyorsítótárában. A három kontroll azonos nevű CSV-i a felvétel azonosítójával kezdődnek.

## A dőlés ellenőrzése a nyers IMU-val és GNSS-szel

A nyers giroszkópot testkoordinátákban integráltuk. Az SN57 közös időszakában a legnagyobb mintaköz 1,02 ms. A 200 és 500 Hz-re újramintavételezett integrációt az első igazolt állásban mért állandó biasszal és az állások közé interpolált biasszal is lefuttattuk. A dőlést minden vizsgált ablak kezdetén közös orientációhoz kötöttük, így a táblázat a helyi dőlésváltozás eltérését méri. A szűrő IMU-előrejelzést és iterált LiDAR-frissítést végez. A két lépés állapotát a FAST_LIO_PY külön naplózza. [FAST-LIO2, az állapotbecslés leírása](https://arxiv.org/abs/2107.06829)

| SN57/002 időablak (s) | C++ eltérése a gyáritól | C++ eltérése az állásokból becsült biasú giroszkóptól, 500 Hz | Gyári eltérés ugyanettől a giroszkóptól |
| --- | ---: | ---: | ---: |
| 1124–1134 | 0,904° | 0,273° | 0,676° |
| 1264–1273,8 | 1,001° | 0,100° | 0,902° |
| 1614–1824 | 0,896° | 1,352° | 1,630° |
| 2093,8–2104 | 1,020° | 0,137° | 0,956° |

A két korábban kiemelt rövid dőlésváltozásnál a C++ és a `VehicleTurn` követte szorosabban a nyers giroszkópot. A ±250 ms-os érzékenységi próbában az 1264 s-nál kezdődő gyári eltérés +240 ms giroszkóp-időeltolásnál volt legkisebb, a 2093,8 s-nál kezdődő eltérés −155 ms-nál. Mindkét kiugrás magyarázatához további információ kell a gyári pózok időzítéséről és simításáról.

A 1614–1824 s között keletkezett −39,875 m-es orientációs magassági tagból −37,707 m a kezdőponton már meglévő tájolási eltérésből származik. A szakaszon belüli tájolásváltozás további −2,169 m-t adott hozzá. A 19 egymást követő álláspárnál az álló gyorsulásmérőből becsült függőlegessel szemben a fix kezdeti biasú giroszkóp RMS-eltérése 0,589°, az interpolált biasúé 1,067°. Ebben az adatsorban az egyszerű interpoláció növelte a hibát.

A nyers GNSS 2201 közös, 1-es minőségkódú GGA-magasságot adott. A pályák függőlegesét az első közös állás gyorsulásméréséhez igazítottuk, és az 1614, illetve 1824 s körüli ±5 s-os ablakok magasságmediánjainak különbségét számoltuk. A gyári pálya −13,32 m-t, a VehicleTurn −19,27 m-t, a nyers GNSS −34,81 m-t, a C++ −53,13 m-t és a Python −81,51 m-t adott. Az első három állásból számolt függőlegessel is ugyanez a sorrend. A nyers GNSS önálló megoldásának pontosságát itt nem igazoltuk, ezért a nagy eltérés irányának és nagyságrendjének ellenőrzésére használjuk. Egy hibás formátumú GGA-rekord kimaradt.

### Az előrejelzés és a LiDAR-frissítés szétbontása

Az SN57/002 első 850 s-os Python-futásában 3831 közös pózhoz mentettük a LiDAR-frissítés előtti és utáni állapotot. A naplózott végső orientáció egyezett a kimeneti pályával, és a pálya a korábbi teljes futás azonos részével is egyezett a közös időpontokon számolt mutatók szerint. A dőléseltérés két előjeles komponensét a teljes változás irányára vetítettük, hogy a tagok összeadhatók legyenek.

| A 83,8–849,8 s közötti nettó dőléseltérés összetevője | Szög |
| --- | ---: |
| Az első állás biasával korrigált nyers giroszkóp, képkockánként az előző szűrt pózból indítva | +1,126° |
| A naplózott szűrőbias többlethatása ugyanazon giroszkóplépéseken | +6,549° |
| Az IMU-előrejelzés fennmaradó tagja | −0,109° |
| A közvetlen LiDAR-pózfrissítések nettó hatása | −0,234° |
| Nettó változás | 7,331° |

A bias többlethatását a naplózott és az első állásból becsült bias különbségével számoltuk. Minden giroszkóplépés két oldalán a fél időlépés korrekcióját alkalmaztuk. Az előrejelzés közvetlenül ezt a biast használja, miközben a bias értékét a korábbi LiDAR-frissítések is alakítják. A számítás a hiba felhalmozódásának útját mutatja a Python-változatban. Annak oka még nyitott, hogy a szűrő miért ilyen biasértéket becsül.

Külön ellenpróbában minden IMU-előrejelzéshez az első összefüggő állás giroszkópbiasának mediánját adtuk meg. A LiDAR-frissítés és a kovariancia számítása a szűrő eredeti eljárását követte. A gyári pályához mért eredmények a két futás közös időpontjain, az első közös póz szerinti igazítás után készültek.

| Felvétel | Eredeti RMS / végpont (m) | Rögzített előrejelzési bias RMS / végpont (m) |
| --- | ---: | ---: |
| SN57/002 első 430 s | 2,241 / 5,901 | 2,579 / 6,819 |
| SN56/002 | 1,222 / 2,324 | 2,001 / 3,250 |
| SN56/004 | 2,167 / 3,477 | 1,709 / 2,721 |

A rögzített biasú SN57-próbában az előrejelzés nettó dőlési hozzájárulása +0,444°, a közvetlen LiDAR-pózfrissítéseké +2,465° volt a 83,8–429,8 s közötti közös pályán. A kettő együtt 2,910° a kerekítés előtt. A szűrő új állapota és az abból épített térkép is változott, így a frissítések átvették a dőléseltérés nagyobb részét. A rögzített bias az egyik rövid felvételen javított, a másik két próbán nőtt a végponteltérés. Az új adatsoron külön ellenőrizhető, hogy a becsült bias és a LiDAR-frissítés közti visszacsatolás ismét előáll-e.

Az SN57 naplói `57_002-gyro-500hz-gnss.txt`, `57_002-gyro-trace-budget.txt` és `57_002-prefix430-pin-bias-metrics.csv` néven szerepelnek a gyorsítótárban. A két független szenzorral készült összevetést a `57_002-gyro-gnss.png` ábra mutatja.

## Az SN56 helyi visszajátszása

A `D:/SN_00056` négy nyers felvételét közvetlenül a helyi példányból dolgoztuk fel. Mindegyik LiDAR- és IMU-export bájtról bájtra egyezett a korábbi `H:` meghajtóról készült exporttal. A négy új `VehicleTurn` pálya és álló IMU-napló is pontosan reprodukálta a korábbi futást. A Python-futtatások időpontjai egyeztek, a legnagyobb pozíciókülönbség egy tengelyen 5,1 nanométer alatt maradt. A `003` felvételen ebben a körben futott először a natív C++ FAST-LIO2 és a rögzített biasú Python-változat.

A teljes futások pályáit az eredeti, `REAL_SLAM` mappában lévő gyári referenciához mértük. Az értékelés minden algoritmusnál ugyanazt a közös pózidősort és az első közös póz szerinti igazítást használja.

| Felvétel | Közös pózok | VehicleTurn RMS / végpont (m) | FAST-LIO2 C++ RMS / végpont (m) | FAST_LIO_PY RMS / végpont (m) | Rögzített biasú Python RMS / végpont (m) |
| --- | ---: | ---: | ---: | ---: | ---: |
| SN56/001 álló | 583 | 0,026 / 0,043 | 0,024 / 0,029 | 0,173 / 0,167 | 0,090 / 0,093 |
| SN56/002 | 2132 | 4,602 / 9,589 | 2,434 / 4,098 | 1,222 / 2,324 | 2,001 / 3,250 |
| SN56/003 | 2167 | 2,009 / 4,038 | 1,421 / 2,881 | 2,274 / 5,011 | 2,110 / 4,560 |
| SN56/004 | 1514 | 1,143 / 1,451 | 1,838 / 3,202 | 2,167 / 3,477 | 1,709 / 2,721 |

A C++ változat a `003` felvételen mind RMS-ben, mind végpontban jobb egyezést adott a gyári pályával a VehicleTurnnél. A VehicleTurn legrosszabb 100 m-es szakaszhibája itt 0,529 m, a C++-é 0,715 m. A legrosszabb 500 m-es szakaszra 2,271 m és 1,386 m adódott.

A `003` alap Python-futás dőléseltérésének nettó irányában az IMU-előrejelzés +2,751°, a közvetlen LiDAR-frissítés −1,432° hozzájárulást adott. Az előrejelzés és a kezdeti biasú nyers giroszkóp különbségéből a naplózott bias +2,038°-ot magyarázott. A rögzített biasú futás saját nettó irányában az előrejelzés +0,641°, a LiDAR-frissítés +0,719°-ot adott. Így a bias rögzítése után a két lépés hozzájárulása átrendeződött, és a nettó dőléseltérés 1,319°-ról 1,359°-ra változott. A pozíció végponteltérése ugyanitt 5,011-ről 4,560 m-re csökkent. Az eltérés két összetevőjét mindkét futásban a saját nettó változás irányára vetítettük.

### Két gyári rekonstrukció ugyanarról a 002 felvételről

Az `Ultra_teszt_leNORTK.sprj` ugyanazokra a `SLAM_PRJ_002` nyers LiDAR- és IMU-fájlokra mutat. A projekt `optimised_odometry.txt` exportjában a kvaternió sorrendje `w,x,y,z`. Az átrendezést a fájlban szereplő XYZ Euler-szögekkel ellenőriztük, a legnagyobb forgatási eltérés 0,000051° alatt maradt. A négy algoritmust a két gyári pálya által egyaránt lefedett 2129 Python-pózidőponton, az első közös pózhoz igazítva értékeltük.

| Algoritmus | Eredeti gyári RMS / végpont (m) | Ultra gyári RMS / végpont (m) |
| --- | ---: | ---: |
| VehicleTurn | 4,591 / 9,585 | 2,432 / 5,411 |
| FAST-LIO2 C++ | 2,431 / 4,112 | 0,609 / 1,229 |
| FAST_LIO_PY | 1,220 / 2,319 | 1,523 / 2,584 |
| FAST_LIO_PY rögzített biasszal | 1,999 / 3,246 | 1,233 / 2,357 |

Ezen a közös időablakon maguknak a gyári pályáknak a végpontjai 4,220 m-re vannak egymástól. Az Ultra pálya végponteltéréséből a gyári Z tengelyen +3,831 m az orientáció és +0,384 m a helyi elmozdulások hozzájárulása. A választott gyári pályától függ, melyik FAST-LIO-változat egyezik a legjobban, és az is, hogy a rögzített bias javításnak látszik-e a `002` felvételen. Az Ultra második gyári feldolgozás ugyanarról a felvételről. Az abszolút pontosság értékeléséhez független referencia szükséges.

A teljes futások naplói a `D:/CloudScopeCache/X200GO_SN56_LocalValidation_20261125` mappában vannak. A `summary.csv` a négy felvételt összesíti, az `56_002/ultra-reference-comparison.csv` a két gyári pályán végzett közös összevetést tartalmazza.

### A gyári SLAM-motor parancssorból

A GOpost a feldolgozást a `slamtool` mappa parancssori motorjaival végzi. Az Ultra futás naplója a `Release V5 20251106-1515` változatot írja ki, ez a telepítésben a `SlamCoreV1.exe`. A `SlamCoreV3/V4.exe` alagúti változat (`Release Tunnel`). A V4 ugyanerre a felvételre mérési másodpercenként kb. 25 s processzoridőt használt, a V1 kb. 1,5 s-ot.

A naplóban szereplő argumentumokkal (`--time-offset 1 --duration 0 --range-min 0.300 --range-max 100.000 --stable-level 1`) a `SlamCoreV1.exe` kb. 12,5 perc alatt az Ultra projekt `optimised_*.bin` és `IMUPOS.bin` állományával bájtra azonos eredményt adott. Öt párhuzamos futás mellett is azonos maradt. A gyári utófeldolgozás tehát determinisztikusan megismételhető, és egyes paraméterei külön vizsgálhatók.

A paraméterek hatását a 7 bemért SN56/002 tárcsán a `scripts/score_stonex_engine_runs.py` méri. A gyári felhő tárcsapontjait a REAL_SLAM kulcspózával a testkeretbe, majd a vizsgált futás pózával vissza a térképbe visszük. A tárcsaközpontokra 7 paraméteres hasonlósági transzformációt illesztünk az EOV-koordinátákhoz, és tárcsánként kihagyásos (LOO) hibát számolunk. Az eredmények a [sn56_002_engine_sweep.csv](Reference/Jeltarcsak/sn56_002_engine_sweep.csv) fájlban vannak.

| Futás | Lépték (ppm) | LOO vízszintes (m) | LOO magasság (m) | LOO 3D (m) |
| --- | ---: | ---: | ---: | ---: |
| REAL_SLAM (készüléken) | −882 | 0,085 | 0,916 | 0,920 |
| Ultra = `SlamCoreV1` alapbeállítás | −768 | 0,185 | 0,412 | 0,451 |
| `--range-min 1.0` | −938 | 0,146 | 0,373 | 0,401 |
| `--range-max 50` | −943 | 0,146 | 0,556 | 0,575 |
| `--range-max 30` | −102 | 0,768 | 0,633 | 0,996 |
| `--time-offset 0` | −808 | 0,194 | 0,382 | 0,428 |
| `--loop-err-max 1.0 --loop-score-min 0.1` (5 hurok) | −605 | 0,166 | 0,405 | 0,437 |

A `--stable-level 0`, `2` és `3`, valamint a `--loop-err-max 0.3 --loop-score-min 0.5` beállítás bájtra az alapfutást adta. A lazább hurokküszöbök öt hurkot fogadtak el egy olyan menetben, amely nem tér vissza a kiindulópontjára, a tárcsahibán ez alig változtatott. A hét tárcsán 0,05 m-nél kisebb különbségek nem tekinthetők valós javulásnak. A motor paraméterei nem javítják lényegesen a −600…−900 ppm léptéket és a 0,4 m körüli LOO magassághibát. A legnagyobb hiba mindegyik futásban az első (20) és az utolsó (28) tárcsán van, ez a pálya két végén felhalmozódó sodródásra utal. A javításhoz kontrollpontos kiegyenlítés kell, ahogy a GOpost `SLAM-Nonrigid.exe` megállásos GCP-modellje is teszi.

### Saját helymeghatározás GOpost-orientációval

A saját pozícióbecslést a GOpost-orientáció rögzítése mellett is lefuttattuk. A `Calibrated` visszajátszás a 11. és 431. másodperc között futott. Ezt a szakaszt teljesen lefedi a `SlamCoreV1` által előállított GOpost-pálya. A `diagnose_stonex_endpoint.py --write-controls` a GOpost 1 Hz-es pózain lassú orientációkorrekciót számol, a pózok közötti mozgás a sajátunk marad. A `--stonex-attitude-diagnostic` ezzel rögzített orientációval regisztrálja a pozíciót.

| Orientáció | 3D RMS / végpont (m) | Orientáció RMS (°) | 100 m szakasz medián / legrosszabb (m) | Végponttávolság (m) |
| --- | ---: | ---: | ---: | ---: |
| Saját (`Calibrated`) | 3,106 / 5,754 | 0,955 | 0,386 / 0,832 | 440,388 |
| Saját, a diagnosztikai úton visszaírva | 3,106 / 5,771 | 0,955 | 0,384 / 0,824 | 440,363 |
| Csak a GOpost-dőlés | 2,243 / 4,361 | 0,741 | 0,362 / 0,425 | 440,501 |
| Csak a GOpost-irányszög | 2,176 / 3,664 | 0,650 | 0,250 / 0,867 | 442,041 |
| Teljes GOpost-orientáció | 0,354 / 0,605 | 0,244 | 0,186 / 0,506 | 442,159 |

A GOpost-pálya végponttávolsága 442,753 m. A teljes GOpost-orientációval a saját LiDAR-regisztráció 0,35 m RMS-re és 0,6 m végpontra közelíti a GOpost-pályát. A rögzítés nélküli futásnál ez 3,1 m, illetve 5,8 m. Az eltérés kb. 90%-a tehát az orientációból ered. A dőlés és az irányszög külön-külön csak kb. egyharmadát magyarázza, a kettő együtt kell. A maradék 0,6 m végponteltérés nagyrészt a −1340 ppm-mel rövidebb úthosszból jön. A korrekció csak a 1 Hz-es GOpost-pózokon köt, ezért 0,24° orientációs RMS megmarad. A futások a `D:/CloudScopeCache/X200GO_GOpostAttitude_20261207` mappában vannak.

### Robusztus konstans giroszkóp-bias próba

A GOpost `IMUPOS.bin` 10–12. mezőjét a megállásonként mért saját giroszkóp-biasszal vetettük össze. Az SN56/002 11 megállásából 9-en az eltérés tengelyenként legfeljebb 0,17 mrad/s. Két 9,6 s-os megállásnál, a 124. és a 305. másodpercnél viszont a saját z-bias 0,46 és 0,52 mrad/s. A GOpost ugyanott 0,12 és 0,08 mrad/s-ot becsül. Ez a két blokk a felvétel időátlagolt konstans z-biasát 0,139 mrad/s-ra emeli. A GOpost-idősor átlaga 0,039, mediánja 0,056 mrad/s.

Kipróbáltuk, hogy a tengelyenkénti mediántól 3 robusztus szórásnál (MAD, legalább 0,02 mrad/s) jobban eltérő blokkok ne számítsanak a biasba. Az SN56/002-n így z = 0,048 mrad/s adódott. A VehicleTurn mégis romlott: a GOpost-pályától 1,595/3,067 m helyett 2,088/3,772 m RMS/végpont lett. Az orientáció RMS-e 0,817°-ról 0,692°-ra javult. A végpont orientációs hozzájárulásában a Z-irányú rész 2,048-ról 1,234 m-re csökkent, az Y-irányú −1,629-ről −2,750 m-re nőtt. A 7 tárcsán a LOO 3D hiba 0,630-ról 0,793 m-re nőtt. Az SN56/004 pályája vegyes eredményt adott a gyári REAL_SLAM-hoz képest: RMS 0,544 → 0,430 m, végpont 0,884 → 1,152 m. Az SN57/002 romlott: 19,2/36,1 m → 23,8/44,8 m. Az SN56/003 bájtra azonos maradt, mert ott nem volt kiugró blokk. A változtatást nem tartottuk meg. A GOpost-biashoz igazított konstans érték önmagában nem adja vissza a GOpost-orientációt. A korábbi FAST-LIO-próbában az időben változó GOpost-bias javított. A futások a `D:/CloudScopeCache/X200GO_RobustBias_20261207` mappában vannak.

## További gyári adatok a felvételek mellett

Az SN56/002 GOpost-projekt `Ultra_teszt_leNORTK/temp/IMUPOS.bin` állománya 106 603 darab 176 bájtos rekordot tartalmaz. Egy rekord 22 little-endian `float64` értékből áll. A medián mintaköz 4 ms. A rekord első mezője a hét másodperce, az 1–3. index a `yaw, pitch, roll` radiánban, a 4–6. index a térképrendszerbeli sebesség, a 7–9. index a pozíció. A sebességet 100 ms-on differenciált pozícióval ellenőriztük, tengelyenként 0,005–0,009 m/s RMS-eltéréssel. A gyártó kézikönyve az `HF_odometry.txt` állományt nagyfrekvenciás odometriaként, az `optimised_odometry.txt` állományt optimalizált odometriaként írja le. [GOpost kézikönyv](H:/_STONEX/X200GO_szoftverek/GOpost_UserGuide.pdf)

Az `IMUPOS.bin` és az `HF_odometry.txt` időpontjai pontosan egyeznek. A pozíciók eltérése legfeljebb 0,5 mm tengelyenként, ami megfelel a szöveges export kerekítésének. A bináris Euler-szögek ugyanazt a forgatást adják, mint a szöveges fájl `w,x,y,z` kvaterniója. Az Ultra végső pályája és a nagyfrekvenciás állomány a 469 közös gyári időponton az eredeti világkoordinátákban 1,14 mm pozíció- és 0,044° orientációs RMS-eltérést adott. A nagyfrekvenciás állomány így az Ultra pálya sűrű orientációs és sebességi ellenőrzésére használható.

A 10–12. index giroszkópbiasra utal. Az értéküket levonva a nyers, testkoordinátás giroszkópjelből 1785 mozgó, 100 ms-os ablakban a gyári forgássebességhez mért Y tengelyű medián abszolút eltérés 0,000949-ről 0,000475 rad/s-ra csökkent. A Python állapotnapló 2132 közös időpontján a három gyári mező mediánja `[+0.000398, -0.000834, +0.000056]`, a Python giroszkópbiasáé `[+0.000445, -0.000848, +0.000007]` rad/s. Ez a három mező lehetséges szerepét támasztja alá. A teljes belső fájlséma és a 13–21. index jelentése továbbra is tisztázandó.

Az öt nyers felvétel `slam_calib.yaml` fájlja bájtra azonos. A kamera transzformációi és a LiDAR–IMU eltolás mellett egy 3268 bájtos kódolt kalibrációs blokkot tartalmaz. Az Ultra naplója ezt V2-es kódként ismeri fel. A jelenlegi CloudScope-olvasó a fájl ujjlenyomatához választja a mért szenzorprofilt. A V2 blokk mezőinek kiosztása ismeretlen.

Az SN57/002 két `h265` kamerafolyamának eleje FFmpeg-gel dekódolható, 3000 × 3000 képponttal és névlegesen 15 képkocka/s sebességgel. Mindkét `.ts` állomány 34 416 szöveges képidőt tartalmaz. Az időpontok páronként legfeljebb 0,48 ms-ra térnek el. Mindkettőben egy azonos helyen ismétlődő időbélyeg van. A képek idő szerinti párosításánál ezt kezelni kell. A `pano_calib.yaml` tartalmazza a kamera belső paramétereit és az IMU–kamera transzformációkat. [Stonex X200GO termékoldal](https://www.stonex.it/product/x200go-slam-laser-scanner/)

Az SN57 fedélzeti naplója nulla hurokzárást és sikertelen RTK-optimalizálást jelez, a hiányzó `oriented.txt` fájlt is megnevezve. A `H:/_STONEX/SN_00057/Ultrak_1` ugyanahhoz a nyers felvételhez tartozik, és 20 Hz-es `RTK_odometry.txt` állományt ad. Az ott elérhető GOpost-napló 64,34%-nál ér véget, és az átnézett SN57-mappákban nincs `IMUPOS.bin`. A naplóban látható `--time-offset 1` az adatkezdéshez képest egy másodperccel későbbi feldolgozási indulásnak felel meg. A nagyfrekvenciás gyári állapot és a biasra utaló oszlopok számszerű ellenőrzése ezért jelenleg az SN56/002-re épül.

### Az IMUPOS biasra utaló mezőinek időbeli ellenőrzése

Az `IMUPOS.bin` időpontjait és pózait ismét összevetettük a 106 603 soros `HF_odometry.txt` exporttal. A nyers giroszkópot ezután 500 Hz-es időrácson integráltuk. Azonos, átfedésmentes mozgó időablakokon a relatív forgatást a HF pályához hasonlítottuk. A mozgás kiválasztása minden korrekciónál azonos, legalább 0,025 rad/s nyers átlagos szögsebességgel. A 60 s-os eltolás körbefordul az idősor végén.

| Giroszkóp-korrekció | Forgássebesség-eltérés RMS 0,1 s-os ablakokon (mrad/s) | 1 s (mrad/s) | 5 s (mrad/s) | Dőléseltérés RMS tíz megálláspár között (°) |
| --- | ---: | ---: | ---: | ---: |
| Korrekció nélkül | 2,582 | 1,318 | 0,987 | 2,448 |
| Első állásban mért konstans bias | 2,401 | 0,916 | 0,275 | 0,193 |
| Az IMUPOS-mezők konstans mediánja | 2,401 | 0,916 | 0,275 | 0,191 |
| Az IMUPOS-mezők időben változó értéke | 2,308 | 0,730 | 0,227 | 0,144 |
| Az IMUPOS-idősor 60 s-mal eltolva | 2,473 | 0,994 | 0,316 | 0,247 |
| Az IMUPOS-idősor ellentétes előjellel | 3,184 | 2,213 | 1,918 | 4,794 |

A helyes előjelű és időzítésű idősor a négy negyed mindegyikében javította a 100 ms-os egyezést a konstans IMUPOS-mediánhoz képest. A megálláspárok értékelése a nyers gyorsulásmérőből megfigyelt függőleges változását használja. Az előjel, az időbeli kontroll és a gyorsulásmérős ellenőrzés együtt alátámasztja a giroszkóp-bias értelmezést ezen a felvételen. A gyártói mezőleírás továbbra is hiányzik.

Az SN56/002 FAST_LIO_PY futásában az idősorból képkockánként a pásztázás középső időpontjára interpoláltuk a biast. A lefedett 2132 pásztázáson ezt kapta az IMU-előrejelzés, a kívül eső 31 pásztázáson mindkét próba ugyanazt a konstans mediánt használta. A naplózott előrejelzésben az alkalmazott bias legnagyobb eltérése az ellenőrző interpolációtól 3,3 × 10⁻⁸ rad/s. A LiDAR-frissítés és a szűrő kovarianciaszámítása azonos eljárást használt. Az eredetileg mért kezdeti állás és az online szűrő változata kontrollként szerepel. A hat pálya közös időalapját a két gyári kimenet együttes lefedettsége 2129 időpontra szűkítette.

| FAST_LIO_PY beállítás | Eredeti gyári RMS / végpont (m) | Ultra gyári RMS / végpont (m) |
| --- | ---: | ---: |
| Online biasbecslés | 1,220 / 2,319 | 1,523 / 2,584 |
| Első állásban mért konstans bias | 1,999 / 3,246 | 1,233 / 2,357 |
| IMUPOS konstans medián | 1,976 / 3,435 | 1,264 / 2,130 |
| IMUPOS változó bias | 1,680 / 3,034 | 0,925 / 1,672 |

Az időfüggő korrekció mindkét gyári pályához közelebb hozta a végpontot a konstans IMUPOS-mediánhoz képest. A végponti különbség felbontásában a gyári függőleges körüli irányszög Y irányú hozzájárulása az eredeti referencián +2,631-ről +1,810 m-re, az Ultrán +2,441-ről +1,622 m-re csökkent. A Z irányú dőlési hozzájárulás csak 0,047 m-rel, illetve 0,060 m-rel változott. A teljes LiDAR–IMU pálya álló gyorsulásmérőhöz viszonyított dőlési RMS-e mindkét próbán 0,366° volt. A nyers giroszkóp javulása tehát ebben a futásban főként az irányszögön keresztül érvényesült a végpontban.

Az idősor ugyanennek a felvételnek a gyári utófeldolgozásából származik, ezért ez diagnosztikai visszajátszás. A mérések és a végpont felbontásai a `D:/CloudScopeCache/X200GO_SN56_IMUPOS_Study_20261125` mappában szerepelnek.

## A pont–sík mérések irány szerinti súlyozása

Az SN57/002 430–630 s-os szakaszát vizsgáltuk, a felvétel elejétől felépített FAST_LIO_PY térképpel. Az időt az első névleges pásztázás végétől mértük. Az SN56/003 és SN56/004 teljes visszajátszása ugyanazt a súlyozást kapta kontrollként. Minden pásztázásnál a két próba azonos IMU-előrejelzéssel, kovarianciával, pont–sík párokkal és lineárisítással indult. Mindkettő az upstream szűrő első iterációját futtatta. A két próbából csak napló készült, a következő pásztázás állapota és térképe a szokásos iterált frissítésből érkezett.

A mért síknormálisokat a becsült függőlegessel vett abszolút skalárszorzat alapján három csoportba osztottuk, 1/3 és 2/3 határokkal. A kiegyensúlyozott próba minden csoport súlyát a létszámarány négyzetgyökének reciprokával skálázta, 0,5 és 2 közé korlátozta, majd a súlyok átlagát egyre normalizálta. A legkisebb négyzetek számításában a Jacobi-mátrix és a reziduum ugyanannak a súlynak a négyzetgyökét kapta. A normálisirányok kiegyensúlyozásához Rusinkiewicz és Levoy normálistérben végzett ICP-mintavételezése adta az ötletet. A jelen próba ugyanazokat a pontokat súlyozta át. [Efficient Variants of the ICP Algorithm](https://graphics.stanford.edu/papers/fasticp/)

A rövid ívek kezdetén mindkét próbát az előző, szokásos FAST_LIO_PY-pózhoz kötöttük. Az ív végén a nyers giroszkóppal számított relatív forgatáshoz mértük a dőlést. A nyers giroszkóp a LiDAR-illesztéstől független, és az IMU-előrejelzés is ezt a szenzort használja. A megállásokon a gyorsulásmérőből megfigyelt függőlegest ellenőriztük, felvételenként az első igazolt álláshoz viszonyítva. A gyári elmozdulást csak a két egymást követő póz közötti íven, a kezdő testkoordinátákban mértük.

| Felvétel | Páros ívek | Dőlés RMS a nyers giroszkóphoz (°), egyenletes → kiegyensúlyozott | Álló dőlés RMS (°) | Helyi elmozdulás RMS a gyárihoz (mm) |
| --- | ---: | ---: | ---: | ---: |
| SN57/002, 430–630 s | 1000 | 0,11801 → 0,11736 | 2,40294 → 2,40438 (1 állás) | 16,341 → 16,362 |
| SN56/003 | 2325 | 0,10827 → 0,10754 | 0,73316 → 0,73291 (8 állás) | 19,328 → 19,323 |
| SN56/004 | 1571 | 0,11471 → 0,11451 | 0,80927 → 0,80895 (2 állás) | 17,843 → 17,863 |

A medián ívhossz 0,200 s volt, és mindhárom normáliscsoport minden páros íven jelen volt. Az SN57 vizsgált szakaszán a csoportok arányának mediánja rendre 30,1%, 28,5% és 41,5%. A rövid ívek dőlési RMS-e az SN57 tíz 20 s-os blokkjából hatban javult. Az állások között interpolált giroszkópbias használatával is ugyanekkora volt a dőlésváltozás. Az SN57 giroszkópbias-frissítésének RMS-nagysága 0,07509-ről 0,07478 mrad/s-ra változott, és a jármű hossztengelye körüli előjeles korrekciók összege közel azonos maradt. A két kontroll biasfrissítési RMS-e nőtt.

A három felvételen a dőlés rövid ívű javulása 0,001° alatti. A célablakban az álló dőlés és a gyári helyi elmozdulás kis mértékben romlott. Ez a súlyozás a vizsgált ablakban nem igazolt érdemi javulást. Az eredmények az első iteráció közvetlen hatását mutatják. A visszacsatolt szűrő viselkedéséhez és az útvonal végpontjához külön visszajátszás szükséges. A három naplózott, normál frissítésekkel számolt kontrollpálya mind a 7050 kimeneti póza numerikusan pontosan egyezik a korábban elmentett alapfutások megfelelő pózaival.

A páros CSV-k, az értékelések és a kontrollpályák összevetése a `D:/CloudScopeCache/X200GO_NormalWeightStudy_20261125` mappában található.

## Álló helyzetben mért függőleges és giroszkópbias

Az SN57/002 visszajátszásában az első 4,8 s-os igazolt megállási blokkot választottuk a 465. másodperc után. Ez a 465,4–470,2 s közötti blokk. Az SN56/003 és SN56/004 kontrollon a 60. másodperc utáni első megfelelő blokkot használtuk, rendre 62,2–67,0 és 65,4–70,2 s között. A választott blokkokat közvetlenül újabb igazolt, 4,8 s-os álló blokk követi. A frissítés a mért blokk zárása utáni első LiDAR-frissítés végén, a térkép frissítése előtt lépett életbe. A következő blokk és a későbbi megállás adatai csak az ellenőrzéshez kellettek. A világfüggőlegest a felvétel eleji első álló blokk gyorsulásirányából és az azonos időpontban becsült orientációból rögzítettük.

A `gravity` próba a testben mért függőleges iránnyal és 0,3°-os mérési szórással közvetlenül a dőlést frissítette. A `bias` próba a mért álló szögsebességgel és tengelyenként 0,12 mrad/s szórással közvetlenül a giroszkóp-nullpontot frissítette. Mindkét próbában a kiválasztott állapotkomponensre korlátozott erősítéssel és a Joseph-képlettel frissítettük a kovarianciát. Dőléskorrekció esetén a kovarianciát az új orientáció érintőterébe transzformáltuk. A `gravity-align` pozitív kontroll a legkisebb szükséges forgatással a mért függőlegeshez igazította a pózt, és az eredeti bizonytalanságot az új érintőtérbe vitte át. Így a térképpel való kölcsönhatás akkor is mérhető, ha az eredeti szűrő kicsi erősítést számol a gyorsulásmérőhöz. [Solà, hibállapotú Kalman-szűrés](https://arxiv.org/abs/1711.02508) · [InertialSense, álló szögsebességmérés](https://docs.inertialsense.com/user-manual/imx/application-config/zero_motion_command/)

A gyári helyi pályaablak a beavatkozás előtti utolsó közös póztól a beavatkozás utáni 160 s-ig tart. A nyers giroszkópos vizsgálat az ellenőrzésre félretett álló blokk függőlegesét szállítja tovább a mozgásban. A giroszkóp számítását a kezdeti konstans és az igazolt állások között interpolált biasszal is elvégeztük. Az interpolált változat a későbbi álló méréseket is használja. Az SN57 visszajátszása a különálló későbbi, 643,2–648,0 s közti megállásig is elér. Az SN56/004 későbbi, 308,6–313,4 s közti megállását a gyári pálya időfedésétől függetlenül ellenőriztük.

| Felvétel | Teljes dőlésigazítás az alapfutáshoz képest, azonnal → öt pásztázás után (°) | Az eltérés változása az IMU-előrejelzésekben / a LiDAR-frissítésekben (°) |
| --- | ---: | ---: |
| SN57/002 | 2,31461 → 0,00921 | +0,00092 / −2,30632 |
| SN56/003 | 0,56813 → 0,01043 | −0,00021 / −0,55748 |
| SN56/004 | 0,09904 → 0,00050 | +0,00063 / −0,09917 |

Az öt pásztázás 0,98–1,00 s-ot fed le, még az igazolt megállásban. A táblázat minden szűrőlépésnél a két futás által becsült testfüggőleges szögtávolságának változását összegzi. A LiDAR-frissítések mindhárom felvételen eltüntették a korrekció több mint 98%-át, miközben az IMU-előrejelzés hozzájárulása mindhárom esetben 0,001° alatti. Az SN57 félretett álló blokkjában 2,256° volt az alapfutás dőléseltérése, a teljes igazítás után 2,272°. Ez megmutatja, hogy a meglévő helyi térképhez futó illesztés visszahúzza az egyszer korrigált orientációt. A próba a dőlés fennmaradását vizsgálta. Az eredeti dőlés felhalmozódásának teljes okát egyéb mérésekkel kell ellenőrizni.

| Felvétel | Alapfutás | Mért függőleges | Mért giroszkópbias | Teljes dőlésigazítás |
| --- | ---: | ---: | ---: | ---: |
| SN57/002 | 1,333 / 0,445 | 1,142 / 0,425 | 0,516 / 0,491 | 1,372 / 0,604 |
| SN56/003 | 2,009 / 0,328 | 1,939 / 0,356 | 1,831 / 0,391 | 2,235 / 0,441 |
| SN56/004 | 1,592 / 0,382 | 1,659 / 0,375 | 1,345 / 0,347 | 1,557 / 0,365 |

A pályatáblázat cellái a 160 s-os ablak gyári végponteltérését és a legrosszabb 100 m-es szakasz hibáját adják méterben. Az egyszeri biasfrissítés az SN57-en 0,204 mrad/s-mal módosította a nullpontot. Az ablak végpontja mindhárom felvételen közelebb került a gyárihoz, a legrosszabb 100 m-es szakasz az SN57-en és az SN56/003-on romlott. Az SN57 következő igazolt állásában a dőlés 3,811°-ról 3,876°-ra nőtt. A véges szórású függőlegesmérés az SN57-en 0,00469°, az SN56/003-on 0,00017°, az SN56/004-en 0,00005° azonnali dőlésváltozást adott. A teljes igazítás és a biasfrissítés így egyaránt külön diagnosztikai mód maradt.

Mindhárom változat ugyanazt a beavatkozásig számolt alapállapotot reprodukálta mindhárom felvételen. A pályák, a frissítés előtti és utáni naplók, valamint az `stonex-tilt-correction-retention.png` ábra a `D:/CloudScopeCache/X200GO_StopUpdateStudy_20261125` mappában találhatók.

## Új helyi térkép indítása az igazolt megállásnál

A kiválasztott álló blokk után két visszajátszás ugyanabban a pásztázásban indította újra a helyi illesztési térképet. A `submap` a szokásos pózt adta tovább. A `submap-gravity` az előző kísérlet teljes, gyorsulásmérős dőléskorrekcióját alkalmazta a pózra, mielőtt a helyi térképet újraépítette. A szűrő pozícióját, sebességét és giroszkópbiasát a beavatkozás egyik ága sem módosította közvetlenül. A térképet a megálláskor megfigyelt egyetlen, mozgáskompenzált és ritkított LiDAR-pásztázásból építettük újra. A következő pásztázások már ehhez illeszkedtek. A két futás így elkülöníti a térképcsere és a dőlésigazítás hatását. A lokális illesztés alkalmazására példa a gördülő helyi térképet használó LIO-SAM. [Shan és mtsai., LIO-SAM](https://arxiv.org/abs/2007.00258)

A vizsgálat két gyári pályaigazítást használ. A helyi 160 s-os ablak az új térkép előtti utolsó pózhoz igazodik. A felvétel első közös pózához rögzített második mérés azt mutatja, mennyit módosult az addig felhalmozott eltérés. A dőlés fennmaradásának mértéke a két új térképes pálya orientációkülönbségének vetülete az induló korrekció irányára. A félretett álló blokkok függőlegese ettől független ellenőrzés.

| Felvétel | A régi és az új térkép pontszáma | Dőlés a következő igazolt állásban, alapfutás / új térkép / függőlegeshez igazított új térkép (°) |
| --- | ---: | ---: |
| SN57/002 | 245 582 → 2 768 | 3,811 / 3,576 / 1,566 |
| SN56/003 | 328 752 → 4 687 | 0,525 / 0,492 / 0,809 |
| SN56/004 | 325 080 → 2 976 | 1,149 / 0,617 / 0,537 |

Az SN57-en ugyanaz a 2,315°-os korrekció a régi térképen öt pásztázás után 0,009°-ra csökkent. A két új térképes futás között öt pásztázás után 1,838° maradt. Körülbelül 160 s után az induló irányra vetített korrekció 2,160°, az induló érték 93%-a volt. A közvetlenül félretett álló blokkban a gyorsulásmérőhöz mért dőlés 2,256°-ról 0,412°-ra csökkent. A két új térképes futás a beavatkozás pontján pozícióugrás nélkül, az alapfutás pályaepochjaival egyező időpontokon folytatódott mindhárom felvételen.

| Felvétel | Alapfutás | Új térkép | Függőlegeshez igazított új térkép |
| --- | ---: | ---: | ---: |
| SN57/002 | 1,333 / 0,445 | 1,813 / 0,443 | 4,307 / 0,927 |
| SN56/003 | 2,009 / 0,328 | 2,388 / 0,634 | 3,841 / 0,682 |
| SN56/004 | 1,592 / 0,382 | 1,701 / 0,496 | 2,074 / 0,605 |

A cellák a gyári helyi végpont és a legrosszabb 100 m-es szakasz eltérését adják méterben. A függőlegeshez igazított változat mindhárom felvételen növelte mindkét gyári eltérést. Az SN57-en a felvétel kezdetéhez rögzített összevetésben is nőtt az ablak végi eltérés, 12,103 m-ről 15,521 m-re. Az új térképes két SN57-futás között a helyi végpont Z irányú eltérésében az orientációhoz tartozó tag +3,100 m-rel, a testkoordinátás elmozdulások tagja +0,038 m-rel változott. Az egyszeri indítás így megtartotta a korrekciót, és az SN57 álló dőlése javult, de a gyári útszakasz-eredmények nem javultak.

Az SN57 nyers GGA-magasságai eltérnek a gyári magasságváltozástól ezen a szakaszon. A félretett állás négy mintájának és az ablak utolsó öt másodperce öt mintájának mediánjai között a nyers GNSS −13,74 m-t, a gyári pálya −4,91 m-t, az alapfutás −17,50 m-t, a sima térképcsere −17,87 m-t, a függőlegeshez igazított változat −14,76 m-t ad. A GNSS mind a 160 közös mintája 1-es minőségkódú. A különbség független jelzés, a GNSS magassági pontossága és az antennaeltolás hatása nincs meghatározva.

A naplók és az `stonex-submap-restart-sn57.png` ábra a `D:/CloudScopeCache/X200GO_SubmapRestartStudy_20261125` mappában találhatók.

## Átfedéses térképcsere az SN57/002 és az SN56/003–004 felvételeken

A FAST_LIO_PY korábbi megállási próbáját felvételenként két új visszajátszással egészítettük ki. A beavatkozás pillanatában a LiDAR origója körüli 30 m sugarú gömbből átvittük a régi térkép pontjait, beleértve a keresőfába még be nem illesztett pontokat is. A sima ágon az eredeti pózban használtuk őket. A dőléskorrigált ágon ugyanazokat a pontokat a régi LiDAR-pózból az újba transzformáltuk. Mindkét térképhez hozzáadtuk az aktuális mozgáskompenzált pásztázást. A 30 m-es sugarat a három pálya kiértékelése előtt választottuk.

A pályahibát a térképcsere előtti utolsó közös pózhoz igazítva, mintegy 160 s-on mértük. A megmaradó korrekció a korrigált és a sima ág orientációkülönbségének vetülete az induló dőléskorrekció tengelyére. A 100% feletti értéknél a két pálya orientációja ezen a tengelyen tovább távolodott egymástól. A tényleges dőléshibáról külön információt ad a szűrőfrissítéshez fel nem használt álló IMU-blokk és a következő igazolt megállás.

| Felvétel | Átvitt pont + aktuális pásztázás | Induló → megmaradó korrekció kb. 160 s-nál | Dőléshiba a félretett blokkban, alap / átfedés korrigálva | Dőléshiba a következő állásban, alap / átfedés korrigálva |
| --- | ---: | ---: | ---: | ---: |
| SN57/002 | 82 765 + 2 768 | 2,315° → 2,450° (105,9%) | 2,256° / 0,429° | 3,811° / 1,634° |
| SN56/003 | 153 557 + 4 687 | 0,568° → 0,682° (120,0%) | 0,314° / 0,201° | 0,525° / 0,690° |
| SN56/004 | 110 065 + 2 976 | 0,099° → 0,060° (60,3%) | 0,269° / 0,309° | 1,149° / 1,096° |

Az SN57 első öt pásztázása után 2,153° volt a két átfedéses ág közötti dőléskülönbség. Az egypásztázásos új térképnél ugyanez 1,838°, a régi térképhez visszaillesztve 0,009° volt. A következő állás közepe az SN57-en 175,4 s, az SN56/003-on 74,2 s, az SN56/004-en 240,6 s után következett. Az SN57-en az alapfutáshoz képest mindkét álló ellenőrzés számottevő javulást mutatott. A korábbi egypásztázásos, korrigált futás dőléshibái (0,412° és 1,566°) valamivel kisebbek voltak az átfedéssel mérteknél.

A cellák a gyári pályától mért **helyi végponteltérést / legrosszabb 100 m-es szakaszhibát** adják méterben.

| Felvétel | Alapfutás | Egy pásztázás, sima | Egy pásztázás, korrigált | 30 m átfedés, sima | 30 m átfedés, korrigált |
| --- | ---: | ---: | ---: | ---: | ---: |
| SN57/002 | 1,333 / 0,445 | 1,813 / 0,443 | 4,307 / 0,927 | 1,281 / 0,503 | 2,718 / 0,561 |
| SN56/003 | 2,009 / 0,328 | 2,388 / 0,634 | 3,841 / 0,682 | 1,908 / 0,429 | 3,499 / 0,595 |
| SN56/004 | 1,592 / 0,382 | 1,701 / 0,496 | 2,074 / 0,605 | 1,714 / 0,369 | 1,829 / 0,440 |

Az átfedés mindhárom korrigált futásban csökkentette a végponteltérést és a legrosszabb 100 m-es hibát az egypásztázásos indításhoz képest. A térképcsere nélküli FAST_LIO_PY-alapfutás mindhárom felvételen kisebb értéket adott mindkét mutatónál. Az SN57-en a dőléskorrekció bekapcsolása azonos átfedés mellett 1,281 m-ről 2,718 m-re növelte a végponteltérést. Az SN57 nyers GGA-magasságváltozása −13,737 m, a gyári pályáé −4,912 m, az átfedéses sima és korrigált futásé −18,088 m és −15,203 m volt. A 160 közös GGA-minta minőségkódja 1 volt. A függőleges pontosság megítélését továbbra is korlátozza a független magassági referencia hiánya.

Mind a hat új pálya egyezett a saját alapfutásával a beavatkozás előtt, azonos pózidőpontokon folytatódott, és a térképcserénél 0,000 mm pozícióugrást adott a napló felbontásán. Az SN57-ből az első 653 s-ot, az SN56-kontrollokból a teljes felvételt játszottuk vissza. Az SN57 4,61 km-es teljes útvonalának végponteltérését ez a próba nem mérte. Naplók, pályák és az idősorokat bemutató `Stonex_atfedes_30m.png` ábra: `artifacts/X200GO_SubmapOverlap_20261130/`.

### Miért nő a helyi végponteltérés, ha a függőleges javul?

A meglévő átfedéses párokat bontottuk fel, új visszajátszás nélkül. A végponteltérést a gyári térkép tengelyein vízszintes normára és előjeles függőleges részre osztottuk. A sima és a korrigált ág közötti különbséget pontosan két tagra bontottuk: ugyanazon testkoordinátás lépések eltérő orientációval vetítve, illetve maguknak a LiDAR-ból becsült testkoordinátás lépéseknek a változása. A két tag sorrendjét felcserélve legfeljebb 3 mm különbség adódott.

| Felvétel | Végpont sima → korrigált (vízsz. / függ.) | Különbség | Vetítés | Lépésváltozás |
| --- | ---: | ---: | ---: | ---: |
| SN57/002 | 0,945 / −0,864 → 1,832 / +2,008 | 3,011 | 3,004 (függ. +2,864) | 0,036 |
| SN56/003 | 0,661 / +1,790 → 0,809 / +3,404 | 1,641 | 1,638 (függ. +1,616) | 0,029 |
| SN56/004 | 0,895 / −1,461 → 0,859 / −1,615 | 0,159 | 0,170 (függ. −0,154) | 0,043 |

A sima és a korrigált ág testkoordinátás lépései szinte azonosak. Az SN57 421,8 m-es útján a lépések összegzett eltérése 4,4 cm, lépésenkénti RMS-e 12,8 mm. **A növekmény lényegében teljes egészében az orientáció különbségéből adódik.** Az SN57-en a két ág között végig 2,32–2,45° a dőléskülönbség, ennek nagyobb része azonban a haladási irány körüli forgatás. A 418 m-es vízszintes húron csak 0,39°-os hosszirányú lejtésként jelenik meg, ez +2,86 m függőleges eltérést okoz.

A helyi mérőszám a csere előtti utolsó pózban a becslő orientációját a gyári orientációhoz igazítja. Az SN57-en ez az igazítás a becslő saját függőlegesét 2,49°-kal, a húr irányában 1,70°-kal forgatja el a gyári +Z felé. Egy vízszintes, 418 m-es húron ez +12,38 m függőleges eltolásnak felel meg. A mérőszám tehát a gyári pálya csere előtti dőlését tekinti helyesnek, és minden ettől eltérő későbbi dőlésjavítást hibaként számol. A gyári orientáció nem vízszintes az igazolt megállásokban. Felvételenként egy állandó test–gyári tengelyforgatást illesztettünk a gyorsulásmérő álló függőlegeséhez. Ennek maradéka az SN57 19 megállásában 1,31° RMS, 0,96° medián, legfeljebb 2,62°. A félretett blokkban a gyári pálya 0,96°, a sima ág 2,30°, a korrigált ág 0,12° dőléshibát mutatott. A következő megállásban ugyanez 0,59°, 4,14° és 1,78° volt. Az SN56/003 8 megállásában a gyári maradék 0,31° RMS. Az SN56/004-ben csak két megállás van, ott ezt nem lehetett meghatározni.

A saját függőlegesben mért magasságváltozást a csere előtti megállástól az ablak utolsó 5 s-áig mértük. A két forrás eltérését külön mutatjuk.

| Felvétel | Nyers GNSS − gyári | Sima − GNSS | Korrigált − GNSS | Sima − gyári | Korrigált − gyári |
| --- | ---: | ---: | ---: | ---: | ---: |
| SN57/002 | −8,825 (1,21° a 418 m-es húron) | −4,351 | −1,466 | −13,176 | −10,291 |
| SN56/003 | −1,506 (0,49° a 176 m-es húron) | +0,058 | +1,614 | −1,449 | +0,107 |
| SN56/004 | −3,079 (0,52° a 339 m-es húron) | −0,110 | −0,282 | −3,189 | −3,361 |

**Következtetés.** Az SN57-en a 1,281 → 2,718 m-es növekedés nem a LiDAR-odometria romlásából fakad. A korrekció ugyanazt a becsült mozgást a gyorsulásmérő szerinti függőlegeshez közelebb vetíti. Ez a nyers GNSS-magasságváltozáshoz képest 4,35 m-ről 1,47 m-re csökkenti az eltérést. A gyári pálya dőlésétől viszont eltávolít, ami a helyi mérőszámban hibaként jelenik meg. A gyári pálya magasságváltozása 8,8 m-rel tér el a nyers GNSS-étől, és álló helyzetben sem vízszintes. Az SN57-en ezért a gyári pályához mért helyi végponteltérés nem alkalmas a dőléskorrekció megítélésére. Az SN56/003 ellenpélda. Ott a sima ág egyezett a GNSS-magassággal (+0,06 m), a korrigált ág 1,61 m-rel eltávolodott tőle, és a következő megállásban a dőléshiba is nőtt. Az SN56/004-en a hatás 0,2 m alatti. A GNSS-magasság minőségkódja mindenhol 1, a pontossága nincs igazolva. A felbontás alapján a további változatokat a helyi végponteltérés mellett a saját függőlegesben mért magasságváltozással és a félretett álló dőlésellenőrzéssel együtt kell értékelni. A vízszintes és függőleges komponenst külön kell közölni. Az eredmények: `artifacts/X200GO_SubmapOverlap_20261130/*-pair-diagnosis.txt`.

## Megismétlés

```powershell
dotnet build Source/CloudScope.CommandChecks -c Release
$checks = 'Source/CloudScope.CommandChecks/bin/Release/net11.0/CloudScope.CommandChecks.dll'
$survey = 'D:/SLAM_PRJ_002'
dotnet $checks --stonex-export-scans $survey D:/CloudScopeCache/scan.bin 0 10
dotnet $checks --stonex-export-imu $survey D:/CloudScopeCache/samples.imu

python -m pip install kiss-icp==1.3.0 small-gicp==1.0.1 scipy
python scripts/benchmark_stonex_odometry.py kiss-icp D:/CloudScopeCache/scan.bin D:/CloudScopeCache/kiss.csv
python scripts/benchmark_stonex_odometry.py small-gicp D:/CloudScopeCache/scan.bin D:/CloudScopeCache/gicp.csv --group 8

$reference = (Get-ChildItem "$survey/REAL_SLAM/*.bin").FullName
$baseline = 'D:/CloudScopeCache/X200GO_VehicleTurn_20261125/57_002/trajectory.csv'
python scripts/compare_stonex_benchmark.py $reference $baseline D:/CloudScopeCache/kiss.csv D:/CloudScopeCache/gicp.csv --reference-minus-utc 18
```

Az SN57/002 páros normálissúlyozási próba a korábban exportált LiDAR- és IMU-fájlokkal futtatható. Az SN56/003 és SN56/004 kontrolloknál a megfelelő helyi exportokra, a hozzájuk tartozó `VehicleTurn` naplóra és a gyári pályára kell cserélni a bemeneteket, a teljes futáshoz `--seconds` nélkül és `--compare-normal-weights 0 10000` ablakkal.

```powershell
$base = 'D:/CloudScopeCache/X200GO_ExternalSLAM_20261125'
$vehicle = 'D:/CloudScopeCache/X200GO_VehicleTurn_20261125/57_002'
$out = 'D:/CloudScopeCache/X200GO_NormalWeightStudy_20261125/57_002-repeat'
$env:PYTHONPATH = "$base/fast-deps"
$env:OPENBLAS_NUM_THREADS = '1'
$env:OMP_NUM_THREADS = '1'
$reference = 'D:/SLAM_PRJ_002/REAL_SLAM/optimised_2026-07-07_18-25-30_132.bin'
python scripts/benchmark_stonex_fast_lio.py "$base/FAST_LIO_PY" "$base/57_002.bin" "$base/57_002.imu" $out --seconds 631 --compare-normal-weights 430 630
python scripts/score_stonex_normal_weights.py "$out/normal-pairs.csv" "$out/trajectory.csv" "$base/57_002.imu" "$vehicle/stationary_imu.csv" "$vehicle/trajectory.csv" $reference --reference-minus-utc 18
```

Az álló IMU-próba ugyanazokat az exportokat használja. Az SN56 kontrolljaihoz az adott helyi exportot és az álló IMU-naplót, valamint a `--stationary-after 60` paramétert használjuk, időkorlát nélkül.

```powershell
$stopStudy = 'D:/CloudScopeCache/X200GO_StopUpdateStudy_20261125'
foreach ($mode in @('gravity', 'bias', 'gravity-align')) {
    python scripts/benchmark_stonex_fast_lio.py "$base/FAST_LIO_PY" "$base/57_002.bin" "$base/57_002.imu" "$stopStudy/57_002-$mode-repeat" --seconds 653 --trace-updates --stationary-update $mode --stationary-imu "$vehicle/stationary_imu.csv" --stationary-after 465
    if ($LASTEXITCODE -ne 0) { throw "Stationary replay failed in mode $mode" }
}
python scripts/score_stonex_stationary_update.py "$base/lio_57_002_trace_v2" "$stopStudy/57_002-gravity-repeat" "$stopStudy/57_002-bias-repeat" "$vehicle/stationary_imu.csv" "$base/57_002.imu" $reference --reference-minus-utc 18 --gravity-align "$stopStudy/57_002-gravity-align-repeat"
```

Az új térképes próba ugyanazt a kiválasztási időt és álló IMU-naplót használja. A pontosságmérés az előző próba eredményeivel közös pózidőpontokon fut.

```powershell
$restart = 'D:/CloudScopeCache/X200GO_SubmapRestartStudy_20261125'
foreach ($mode in @('submap', 'submap-gravity')) {
    python scripts/benchmark_stonex_fast_lio.py "$base/FAST_LIO_PY" "$base/57_002.bin" "$base/57_002.imu" "$restart/57_002-$mode-repeat" --seconds 653 --trace-updates --stationary-update $mode --stationary-imu "$vehicle/stationary_imu.csv" --stationary-after 465
    if ($LASTEXITCODE -ne 0) { throw "Map restart replay failed in mode $mode" }
}
python scripts/score_stonex_stationary_update.py "$base/lio_57_002_trace_v2" "$stopStudy/57_002-gravity-repeat" "$stopStudy/57_002-bias-repeat" "$vehicle/stationary_imu.csv" "$base/57_002.imu" $reference --reference-minus-utc 18 --gravity-align "$stopStudy/57_002-gravity-align-repeat" --submaps "$restart/57_002-submap-repeat" "$restart/57_002-submap-gravity-repeat" --gnss 'D:/SLAM_PRJ_002/20260707-174626_Rtk.dfnav'
```

A 30 m-es átfedéses próba megismétléséhez a repó gyökeréből indítsuk az alábbi parancsokat. A kiértékelőnek az előbbi álló IMU-próba és az egypásztázásos térképcsere eredményeire is szüksége van. A kimenethez új mappát adjunk meg.

```powershell
$cacheRoot = 'D:/CloudScopeCache'
$base = "$cacheRoot/X200GO_ExternalSLAM_20261125"
$stopStudy = "$cacheRoot/X200GO_StopUpdateStudy_20261125"
$restart = "$cacheRoot/X200GO_SubmapRestartStudy_20261125"
$out = 'artifacts/X200GO_SubmapOverlap_repeat'
New-Item -ItemType Directory -Path $out -ErrorAction Stop | Out-Null
$env:PYTHONPATH = "$base/fast-deps"
$env:PYTHONUTF8 = '1'
$env:OPENBLAS_NUM_THREADS = '1'
$env:OMP_NUM_THREADS = '1'
foreach ($id in @('57_002', '56_003', '56_004')) {
    $extraScore = @()
    $duration = @()
    if ($id -eq '57_002') {
        $survey = 'D:/SLAM_PRJ_002'
        $scan = "$base/57_002.bin"
        $imu = "$base/57_002.imu"
        $stationary = "$cacheRoot/X200GO_VehicleTurn_20261125/57_002/stationary_imu.csv"
        $baselineDir = "$base/lio_57_002_trace_v2"
        $after = 465
        $duration = @('--seconds', 653)
        $extraScore = @('--gnss', (Get-Item "$survey/*Rtk.dfnav").FullName)
    } else {
        $survey = 'D:/SN_00056/SLAM_PRJ_' + $id.Substring(3)
        $local = "$cacheRoot/X200GO_SN56_LocalValidation_20261125/$id"
        $scan = "$local/scans.bin"
        $imu = "$local/samples.imu"
        $stationary = "$local/vehicle/stationary_imu.csv"
        $baselineDir = "$local/python"
        $after = 60
    }
    foreach ($mode in @('submap', 'submap-gravity')) {
        python scripts/benchmark_stonex_fast_lio.py "$base/FAST_LIO_PY" $scan $imu "$out/$id-$mode" @duration --trace-updates --stationary-update $mode --stationary-imu $stationary --stationary-after $after --submap-overlap-radius 30
        if ($LASTEXITCODE -ne 0) { throw "Overlap replay failed for $id $mode" }
    }
    $reference = (Get-Item "$survey/REAL_SLAM/*.bin").FullName
    python scripts/score_stonex_stationary_update.py $baselineDir "$stopStudy/$id-gravity" "$stopStudy/$id-bias" $stationary $imu $reference --reference-minus-utc 18 --submaps "$restart/$id-submap" "$restart/$id-submap-gravity" --overlap-submaps "$out/$id-submap" "$out/$id-submap-gravity" @extraScore > "$out/$id-score.txt"
    if ($LASTEXITCODE -ne 0) { throw "Overlap scoring failed for $id" }
    $gnss = (Get-Item "$survey/*Rtk.dfnav").FullName
    python scripts/diagnose_stonex_overlap_pair.py "$out/$id-submap" "$out/$id-submap-gravity" $stationary $reference --gnss $gnss --reference-minus-utc 18 > "$out/$id-pair-diagnosis.txt"
    if ($LASTEXITCODE -ne 0) { throw "Overlap pair diagnosis failed for $id" }
}
```

A párbontás a kész átfedéses futásokon önállóan is lefut. Ehhez a fenti ciklusban csak az utolsó három sor kell, `$out` helyén `artifacts/X200GO_SubmapOverlap_20261130` mappával.

A KISS-SLAM 0.0.2 tesztjéhez a Windowsra fordított wheel, `map-closures==2.2.0` és `open3d==0.19.0` kell. A futtató neve `kiss-slam`. A CT-ICP külön fordítandó a `scripts/benchmark_stonex_ct_icp.cpp` forrásból, a `CT_ICP` CMake-célhoz linkelve. A futtató ugyanazt a bináris exportot olvassa. Argumentumai sorrendben a bemenet, a kimeneti CSV, az időtartam (0 a teljes felvételhez), a csoport mérete és a vezetési profil (`default` vagy `robust`). A Windows build javításai, a teszt wheel és a futások itt maradtak meg: `D:/CloudScopeCache/X200GO_ExternalSLAM_20261125`.

A FAST_LIO_PY-hoz külön Python 3.12 környezetben a `numpy==1.26.4`, `scipy==1.13.1`, `PyYAML==6.0.4` verziókat használtuk. A NumPy 2 eltérő kötegelt lineáris egyenletmegoldása az upstream kódban hibát adott. Windows alatt az upstream napló Unicode karaktereihez szükséges a UTF-8 mód. A futtató a pontokat és az IMU mintáit közös helyi időalapon adja át, hogy az upstream egyszeres pontosságú pontidői mellett is megmaradjon az időfelbontás. A kész pálya visszakapja az eredeti UTC-időalapot.

```powershell
git clone https://github.com/HViktorTsoi/FAST_LIO_PY
git -C FAST_LIO_PY checkout 5041be98d15344621548e2267b45f4cd5d0cd3fc
python -m pip install numpy==1.26.4 scipy==1.13.1 PyYAML==6.0.4
$env:PYTHONUTF8 = '1'
python scripts/benchmark_stonex_fast_lio.py FAST_LIO_PY D:/CloudScopeCache/scan.bin D:/CloudScopeCache/samples.imu D:/CloudScopeCache/fast-lio
```

A C++ teszthez Visual Studio Build Tools, CMake, Python, valamint külön conda-forge környezetben PCL 1.15.1 és `pthreads-win32` kell. Az utolsó futtatási argumentum az export elejétől számított időtartam másodpercben, a `0` a teljes felvételt kéri. Megadható utána három további szám a LiDAR origójának IMU-tengelyek szerinti eltolásához.

```powershell
$cache = 'D:/CloudScopeCache/X200GO_ExternalSLAM_20261125'
$upstream = "$cache/FAST_LIO_CPP"
$prefix = "$cache/micromamba/pcl-env"
micromamba create -p $prefix -c conda-forge --override-channels -y 'pcl=1.15.1' pthreads-win32
git clone https://github.com/hku-mars/FAST_LIO $upstream
git -C $upstream checkout 7cc4175de6f8ba2edf34bab02a42195b141027e9
git -C $upstream submodule update --init --recursive
$env:PATH = "$prefix/Library/bin;$env:PATH"
$build = "$cache/fast-lio-cpp-build"
cmake -S scripts/stonex_fast_lio_cpp -B $build -A x64 "-DFAST_LIO_SOURCE=$upstream" "-DCMAKE_PREFIX_PATH=$prefix/Library"
cmake --build $build --config Release
& "$build/Release/stonex_fast_lio.exe" D:/CloudScopeCache/scan.bin D:/CloudScopeCache/samples.imu "$cache/cpp-replay-430.csv" 430
python scripts/benchmark_stonex_fast_lio.py FAST_LIO_PY D:/CloudScopeCache/scan.bin D:/CloudScopeCache/samples.imu "$cache/py-replay-430" --seconds 430
python scripts/compare_stonex_benchmark.py $reference $baseline "$cache/py-replay-430/trajectory.csv" "$cache/cpp-replay-430.csv" --reference-minus-utc 18 --common-epochs
```

A menetirányhoz és a dőlés idősorához a teljes C++ és Python benchmarkpályát használtuk.

```powershell
$stationary = Join-Path (Split-Path $baseline) 'stationary_imu.csv'
$gnss = (Get-ChildItem "$survey/*Rtk.dfnav").FullName
python scripts/diagnose_stonex_motion_tilt.py $reference "$cache/cpp_sync_57_002_full.csv" "$cache/lio_57_002_g1/trajectory.csv" $baseline $stationary --reference-minus-utc 18 --gnss $gnss --output "$cache/57_002-motion-tilt-repeat.csv"
```

```powershell
python scripts/diagnose_stonex_gyro.py $reference "$cache/cpp_sync_57_002_full.csv" "$cache/lio_57_002_g1/trajectory.csv" $baseline $stationary "$cache/57_002.imu" --reference-minus-utc 18 --rate 500 --gnss $gnss --window 1264 1273.8 --window 1614 1824 --window 2093.8 2104
```

```powershell
$env:OPENBLAS_NUM_THREADS = '1'
$env:OMP_NUM_THREADS = '1'
python scripts/benchmark_stonex_fast_lio.py FAST_LIO_PY D:/CloudScopeCache/scan.bin D:/CloudScopeCache/samples.imu "$cache/py-trace-850" --seconds 850 --trace-updates
python scripts/diagnose_stonex_gyro.py $reference "$cache/cpp_sync_57_002_full.csv" "$cache/py-trace-850/trajectory.csv" $baseline $stationary D:/CloudScopeCache/samples.imu --reference-minus-utc 18 --rate 500 --updates "$cache/py-trace-850/updates.csv"
python scripts/benchmark_stonex_fast_lio.py FAST_LIO_PY D:/CloudScopeCache/scan.bin D:/CloudScopeCache/samples.imu "$cache/py-fixed-bias-430" --seconds 430 --trace-updates --prediction-gyro-bias 0.000365976480 -0.000925453670 -0.000005714240
```

```powershell
$sn56 = 'D:/CloudScopeCache/X200GO_SN56_LocalValidation_20261125/56_002'
$study = 'D:/CloudScopeCache/X200GO_SN56_IMUPOS_Study_20261125'
$ultra = 'D:/SN_00056/Ultra_teszt_leNORTK'
$reference56 = (Get-ChildItem 'D:/SN_00056/SLAM_PRJ_002/REAL_SLAM/*.bin').FullName
python scripts/diagnose_stonex_imupos.py "$ultra/temp/IMUPOS.bin" "$ultra/odometer/HF_odometry.txt" $reference56 "$sn56/python/trajectory.csv" "$sn56/samples.imu" "$sn56/vehicle/stationary_imu.csv" --reference-minus-utc 18 --export-candidate-bias "$study/candidate-bias-repeat.csv"
python scripts/benchmark_stonex_fast_lio.py FAST_LIO_PY "$sn56/scans.bin" "$sn56/samples.imu" "$study/imupos-series-repeat" --trace-updates --prediction-gyro-bias 0.000398749698 -0.000834497064 0.000055742817 --prediction-gyro-bias-series "$study/candidate-bias-repeat.csv"
```
