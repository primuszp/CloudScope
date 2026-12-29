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

A GOpost a feldolgozást a `slamtool` mappa parancssori motorjaival végzi. Az Ultra futás naplója a `Release V5 20251106-1515` változatot írja ki, ez a telepítésben a `SlamCoreV1.exe`. A `SlamCoreV3/V4.exe` alagúti változat (`Release Tunnel`). A telepítés összes eszközének ismert paraméterkészlete a [GOpost_Eszkozok.md](GOpost_Eszkozok.md) leírásban van. A V4 ugyanerre a felvételre mérési másodpercenként kb. 25 s processzoridőt használt, a V1 kb. 1,5 s-ot.

A naplóban szereplő argumentumokkal (`--time-offset 1 --duration 0 --range-min 0.300 --range-max 100.000 --stable-level 1`) a `SlamCoreV1.exe` kb. 12,5 perc alatt az Ultra projekt `optimised_*.bin` és `IMUPOS.bin` állományával bájtra azonos eredményt adott. Öt párhuzamos futás mellett is azonos maradt. A gyári utófeldolgozás tehát determinisztikusan megismételhető, és egyes paraméterei külön vizsgálhatók.

A paraméterek hatását a 7 bemért SN56/002 tárcsán a `scripts/score_stonex_engine_runs.py` méri. A gyári felhő tárcsapontjait a REAL_SLAM kulcspózával a testkeretbe, majd a vizsgált futás pózával vissza a térképbe visszük. A tárcsaközpontokra 7 paraméteres hasonlósági transzformációt illesztünk az EOV-koordinátákhoz, és tárcsánként kihagyásos (LOO) hibát számolunk. Az eredmények a [sn56_002_engine_sweep.csv](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_002_engine_sweep.csv) fájlban vannak.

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

### A gyári motor válasza mesterséges IMU-hibákra

A `scripts/perturb_stonex_imu.py` a nyers `_Hp_Imu.fmimr` 0x1b39-es mintakereteinek 28 bites gyorsulás- és szögsebesség-csatornáit módosítja, és újraszámolja az ellenőrző összeget. A felső 4 jelzőbitet és minden más keretet változatlanul hagy. Módosítás nélkül az eredetivel bájtra azonos fájlt ír. A `SlamCoreV1.exe` a gyári argumentumokkal futott az SN56/002-n. A kimenetet az alapfutás `IMUPOS.bin` állományával vetettük össze. Az időt az első IMU-mintától mérjük, az `IMUPOS` 9,5 s-nál kezdődik. A lépcső 60 s-nál indul, mozgás közben. A futások a `D:/SN_00056/GOpost_002_CloudScope/bb` mappában vannak.

| Kísérlet | Beavatkozás | `IMUPOS`-bias változása (test x, y, z; mrad/s) | Dőlés, irányszög változása | Végponti eltérés |
| --- | --- | --- | --- | --- |
| E1 | +0,5 mrad/s nyers z giroszkóp 60 s-tól | 62–65 s: −0,12; −0,01; −0,42. 80 s után: −0,13…−0,16; 0,0; −0,48 | Állandó −0,077° dőlés már a lépcső előtt is. Irányszög a végén +0,06° | 0,71 m |
| E2 | +0,5 mrad/s nyers x giroszkóp 60 s-tól | 62–65 s: +0,52; −0,05; −0,03. Utána +0,46…+0,49; 0,0; −0,14 | Dőlés 0,02°, irányszög a végén −0,10° | 0,41 m |
| E3 | +0,05 m/s² nyers x gyorsulás 60 s-tól | nincs tartós változás | Állandó −0,175° dőlés a teljes menetben, a lépcső előtti megállásban is | 1,44 m |
| E4 | +0,5 mrad/s nyers z giroszkóp a teljes felvételen | az első megállásban már −0,43, utána −0,48 | Dőlés ≤ 0,16° | 0,59 m |
| E5 | +1% z giroszkóp-skálahiba 60 s-tól | nincs tartós változás (±0,07) | Dőlés ≤ 0,05°, irányszög ≤ 0,08° | 0,40 m |

**A bias koordináta-rendszere.** A nyers z lépcső a −z, a nyers x a +x tengelyen jelenik meg, és mindkettő kb. 0,14-es arányban átszivárog a másik tengelyre. Ez a `StonexMountCalibration.ImuToBody` forgatása: 180° egy (0,989; 0; −0,146) tengely körül, ami az x és z tengelyt kb. 16,8°-kal keveri. Az `IMUPOS` 10–12. oszlopa tehát a mi testrendszerünkben adott giroszkóp-bias.

**A bias követése.** A teljes, 0,5 mrad/s-os lépcső 2–5 s alatt beépül a becslésbe, és a menet végéig pontosan tartja. A motor tehát a LiDAR-illesztés forgásából gyorsan becsli a biast: a bolyongás nagy, a LiDAR-forgás súlya erős. A nyílt hurkú integrálás a 380 s alatt 10,9° irányszöghibát halmozna fel, a gyári pályán viszont csak 0,06–0,10° lett. Az irányszöget hosszú távon a LiDAR tartja, a giroszkóp csak rövid távon. Az E4 az induló álló szakasz kalibrációját mutatja: a teljes felvételre adott eltolás már az első megállásban megjelenik a biasban.

**Skálahiba.** Az 1%-os z skálahibát a motor nem modellezi, de a kimenet csak a zajszinten változik.

**Utólagos globális szintezés.** Mindegyik kísérletben, az E3-ban a legnagyobb mértékben, már a lépcső előtti szakaszon, az első megállásban is megváltozik a dőlés. Az eltérés a menet alatt nagyjából állandó. A végponti eltérés a dőléssel arányosan nő a megtett úttal: 0,175° × 440 m ≈ 1,3 m. Ez az egész térkép merev elforgatása, nem helyi hiba. Az E3-ban a 0,05 m/s²-es gyorsulásbias 0,29°-os függőleges-hibát jelentene, a teljes térkép ennek kb. 0,6-szorosával dőlt el. A megállások összes ideje 86,4 s, ebből 57,6 s (0,67) esik a lépcső utánra. Az arány összhangban van azzal, hogy a kész térképet a megállásokban mért gyorsulások közös függőlegesére szintezi a motor. A feltevést két további futás ellenőrizte, amelyek csak egyetlen megállásban változtattak a gyorsuláson:

- **E6:** +0,5 m/s² nyers x gyorsulás csak a 386,6–391,4 s-os késői megállásban. Ez a teljes térképet az első megállástól a végéig állandó 0,145°-kal dönti meg. A megállások időtartamával súlyozott közös függőleges ennek 2,9° × 4,8/86,4 = 0,16°-ot jósol.
- **E7:** ugyanez a 221,8–226,6 s-os középső megállásban. Az eredmény 0,091°.

A gyári motor tehát utólag, merev elforgatással a megállásokban mért gyorsulások közös függőlegesére szintezi a kész pályát. Egy késői megállás az egész térkép dőlését befolyásolja. A két megállás eltérő súlyának oka nem tisztázott. Lehet, hogy a megállásfelismerés a hirtelen gyorsulásváltozás miatt a megállás egy részét nem tekintette állónak.

**IMU-késleltetés.** Az E8-ban a teljes IMU-adatfolyamot 5 mintával (5 ms) késleltettük. A gyári orientáció irányszög-eltérése fordulásban nem függ a fordulási sebességtől: a meredekség 2×10⁻⁷ s, a kompenzálatlan késés −5×10⁻³ s-ot adna. A végpont 0,22 m-rel mozdult, ez zajszint. Az 5 ms-os IMU-késés tehát nem jelenik meg a kimenetben. Vagy a motor becsli az IMU–LiDAR időeltolást, vagy a kimeneti orientációt a LiDAR-illesztés határozza meg. Ez a kísérlet a kettőt nem választja szét.

**Érzékenység.** Bármely kis beavatkozás 0,3–0,7 m-rel mozdítja el a 440 m-es pálya végpontját. Ez a motor zajszintje, ennél kisebb különbségek egy futásból nem értelmezhetők.

### A megismert gyári lépések a saját kódban

A `GOpost`, `GOpostSlow` és `GOpostFast` replay mód a fekete dobozos kísérletekből megismert lépéseket kapcsolja össze:

- **Indulás:** a gyro-bias az első megállásból indul.
- **Bias-követés:** a `StonexGyroBiasFilter` a LiDAR-illesztett forgásból követi a biast. A bolyongás 7×10⁻⁴, 2×10⁻⁴, illetve 2×10⁻³ rad/s/√s. A 7×10⁻⁴-es érték egy 0,5 mrad/s-os lépcsőt 10 s-on belül követ, ezt egy új ellenőrzés rögzíti.
- **Szintezés:** a kész pályát a `StonexStopGravity.LevelGlobally` egyetlen merev, legkisebb szögű elforgatással a megállásokban mért függőlegesek átlagára fordítja. Az irányszög nem változik.

A szintező forgatás az SN56-on 8,2–16,7°, az SN57-en 12,2°. Ez a készülék ferde felszerelése, a kimenet így vízszintes.

| Felvétel | REAL_SLAM | VehicleTurn | lassú szűrő (1×10⁻⁵) | `GOpostSlow` | `GOpost` | `GOpostFast` |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| SN56/002 | 0,920 | **0,630** | 1,393 | 1,470 | 1,406 | 1,356 |
| SN56/003 | 0,678 | **0,463** | 0,552 | 0,596 | 0,612 | 0,703 |
| SN56/004 | **0,313** | 0,961 | 0,971 | 0,970 | 0,971 | 1,015 |
| SN57/002 | 9,904 | **3,638** | 6,428 | 6,547 | 7,407 | 7,101 |

A cellák LOO 3D-hibák méterben. A globális szintezés merev forgatás, ezért a hasonlósági illesztésen alapuló LOO-hibát nem változtatja. A bias-követés sebessége a 20-szoros tartományban sem javított, minden változat a lassú szűrő szintjén maradt. Az SN56/002-n a GOpost-pályától mért eltérés 2,84/5,36 m RMS/végpont, a lassú szűrőé 2,93/5,43 m volt. A GOpost az SN56-on vízszintesen 0,085–0,103 m LOO-hibát ér el, a `GOpost` mód 0,08–1,34 m-t. A futások a `D:/CloudScopeCache/X200GO_GOpostLike_20261208` mappában vannak.

A különbség tehát nem a bias-modellből ered. A korábbi rögzített orientációs próba szerint az eltérés kb. 90%-a orientációs, így a GOpost a LiDAR-illesztéssel pontosabb forgást kap, mint a mi regisztrációnk. Valószínű okai a pásztázás és a térkép illesztése (térképkezelés, kulcspózok, folytonos IMU-alapú torzításmentesítés) vagy a forgási korlát. A bias-modell és a szintezés a kódban marad, mert a kimenetet vízszintessé teszi, és a GOpost-folyamat részei.

### Pont–sík illesztés a pont–pont ICP helyett

**A hiba jellege.** A saját pálya forgását egy másodperces lépésekben vetettük össze a GOpost SN56/002-pályájával (`cli_v1`). Az ismeretlen, állandó testkeret-eltérést a lépések forgásvektoraiból illesztettük. A lépésenkénti eltérés RMS-e:

| Összevetés | Dőlés | Irányszög |
|---|---:|---:|
| Saját pálya vs. GOpost | 0,13–0,17° | 0,13–0,17° |
| Két gyári futás egymás között (`REAL_SLAM` vs. `cli_v1`) | 0,2–0,3° | 0,2–0,3° |

A rövid távú zajunk tehát nem nagyobb, mint a gyári futások egymás közötti eltérése.

A hiba lassú, rendszeres sodródás. A `GOpost` módban menet közben kb. 0,2°/perc az irányszög-sodródás, és egyenes szakaszon is felgyűlik. Az SN56/002 végén ez +1,2°, a VehicleTurn-nél +0,2°. A legnagyobb közös ugrás mindkét módban ugyanazon a 315–363 s közötti egyenes szakaszon van (+0,4°). Ez a helyszín geometriájára utal.

**A kísérlet.** A `StonexRegistration.AlignPlanes` pont–sík Gauss–Newton-illesztés:
- minden pontot a legközelebbi térképpont nyolc szomszédjára illesztett síkhoz köt;
- Cauchy-súlyozást használ, 5 cm-es skálával;
- a giroszkópos forgási korlátot ugyanúgy alkalmazza, mint a pont–pont ICP.

Két kapcsolási mód készült:
- **tiszta pont–sík:** a pont–sík illesztés helyettesíti a pont–pont ICP-t;
- **kétlépcsős:** a pont–sík illesztés a pont–pont eredményéből indul.

A replay módok a `VehicleTurnPlane` és a `GOpostPlane`. A futások a `D:/CloudScopeCache/X200GO_PlaneIcp_20261208` (tiszta) és a `…PlaneIcp2_20261208` (kétlépcsős) mappában vannak.

| Felvétel | VehicleTurn | VehicleTurnPlane, tiszta / kétlépcsős | GOpost | GOpostPlane, tiszta / kétlépcsős |
|---|---:|---:|---:|---:|
| SN56/002 | **0,630** | 11,641 / 1,150 | 1,406 | 0,528 / 1,180 |
| SN56/003 | 0,463 | 0,320 / **0,283** | 0,612 | 0,429 / 0,480 |
| SN56/004 | 0,961 | 1,195 / 1,143 | 0,971 | 0,894 / **0,886** |
| SN57/002 | **3,638** | 6,442 / 5,693 | 7,407 | 9,888 / 9,568 |

A cellák LOO 3D-hibák méterben.

**Függőleges összetevő.** A pont–sík illesztés minden változatban és felvételen csökkentette: a VehicleTurnPlane kétlépcsős módban 0,46 → 0,25 m (SN56/002), 0,46 → 0,27 m (SN56/003) és 1,39 → 0,70 m (SN57/002). A dőlést tehát a felületekre illesztés pontosabban adja.

**Vízszintes összetevő.** Nem javult rendszeresen. Ugyanaz a mód kis változtatásra is ±0,6 m-t ugrik (SN56/002 `GOpostPlane`: 0,49 → 1,13 m vízszintesen). Az irányszög-sodródás tehát véletlen bolyongásként viselkedik, nem a pont–pont illesztés rendszeres torzítása.

**Tiszta pont–sík mód.** Az SN56/002 134–164 s közötti szakaszán a pálya haladásirányban megcsúszott, és 25 m-rel rövidebb lett. Ott a látható felületek nem kötik meg a haladási irányt. A kétlépcsős mód ezt megszünteti.

**Döntés.** A `UsePlaneRegistration` kísérleti, belső kapcsoló, alapból kikapcsolva. Az irányszög pontossága más eszközt igényel, például hurokzárást, kulcspózos térképet vagy GNSS-irányt.

### A GOpost felépítése és a giroszkóp-orientáció próbái

A `SlamCoreV1.exe` szimbólumtáblája alapján a GOpost felépítése LIO-SAM-szerű. Elöl hibaállapotú Kalman-szűrő (`eskf`) áll, utána GTSAM `ISAM2`, `PreintegratedImuMeasurements`/`ImuFactor` és `BetweenFactor<imuBias::ConstantBias>` következik. Ez utóbbi a giroszkóp-bias véletlen bolyongását modellezi a kulcspózok között. Mellette `BetweenFactor<Pose3>` LiDAR-odometria, `GPSFactor` és `LevenbergMarquardtOptimizer` hurokzárás található. A gépi kódot nem fejtettük vissza, csak az exportált nevekből és a naplóból következtettünk.

Csak a nyers giroszkópot integrálva az SN56/002-n a GOpost-orientációtól mért eltérés több bias-modellel is számolható. Konstans, minden megállóból átlagolt biasszal 1,706° RMS. A tengelyenkénti mediántól 3 MAD-nél jobban eltérő megállók elhagyásával 0,459°. A megállók között lineárisan interpolált, robusztus biasszal 0,388°. A GOpost saját `IMUPOS` bias-idősorával 0,515°. A `GyroAttitude` mód a giroszkópot követi az interpolált robusztus biasszal, és az álló pásztázásokban is alkalmazza a giroszkóp-forgást. Az utóbbi nélkül 0,1–0,16°-os ugrások maradtak a megállások után.

A `GyroBiasFilter` mód kauzális, véletlen bolyongásos biasbecslő. Mérésként 1 s-os ablakonként a nyers giroszkóp és a LiDAR-illesztett forgás pásztázásonkénti különbségét, valamint a megállási blokkokat használja. A mért zaj 1–2 mrad/s ablakonként, a megállók között tengelyenként 0,06–0,29 mrad/s. A végleges hangolás 2 mrad-os ablakzajt, 0,1 mrad/s-os megállózajt, 1×10⁻⁵ rad/s/√s bolyongást és 3σ kaput használ.

| Felvétel | VehicleTurn | `GyroAttitude` | `GyroAttitude` + 10% ICP | `GyroAttitude` + 30% ICP | `GyroBiasFilter` |
| --- | ---: | ---: | ---: | ---: | ---: |
| SN56/002 (7 tárcsa) | 0,630 | 0,662 | 0,610 | 1,090 | 1,393 |
| SN56/003 (5 tárcsa) | 0,463 | 0,186 | 0,364 | 0,553 | 0,552 |
| SN56/004 (7 tárcsa) | 0,961 | 0,619 | 0,596 | 0,604 | 0,971 |
| SN57/002 (6 tárcsa) | 3,638 | 12,381 | 20,568 | 28,152 | 6,428 |

A cellák a tárcsákon mért kihagyásos (LOO) 3D hibát adják méterben. Az SN56/002-n a GOpost-pályától mért RMS/végpont eltérés: VehicleTurn 1,595/3,067 m, `GyroAttitude` 0,709/1,228 m, +10% ICP mellett 0,927/1,750 m, `GyroBiasFilter` 2,925/5,434 m. A „+10% / +30% ICP” azt jelenti, hogy a LiDAR-illesztés a VehicleTurn forgási keretének ekkora részén belül javíthat. A 7–8 perces SN56-meneteken a giroszkóp vezette orientáció kettőn egyértelműen jobb a VehicleTurn-nél, egyen azonos. A 38 perces SN57-en a megállások között sodródik, magasságban is, mert a gravitációs kényszert elhagyja. Az első, szigorúbb zajú szűrőváltozat az SN57-en vízszintesen 0,788 m LOO-hibát adott, a VehicleTurn 3,362 m-t, de a magassága 3,646 m-re romlott. A futások a `D:/CloudScopeCache/X200GO_GyroAttitude_20261207` és a `D:/CloudScopeCache/X200GO_GyroBiasFilter_20261207` mappában vannak.

### Kötegelt giroszkóp-bias simítás gravitációs horgonnyal

A `scripts/smooth_stonex_gyro_bias.py` utólag, egyetlen közös legkisebb négyzetes feladatban becsli a biast (ISAM2-szerű simítás). Az ismeretlenek a testkoordinátás giroszkóp-bias 30 s-onkénti csomópontokban, köztük lineárisan, valamint a gyorsulásmérő 3 tengelyes biasa. A mérések négyfélék:

- a `GyroBiasFilter`-futás LiDAR-illesztett forgásának és a nyers giroszkópnak a pásztázásonkénti különbsége, robusztusan (Huber) és gyenge súllyal;
- a megállási blokkok átlagos szögsebessége, 0,1 mrad/s-os zajjal és 3σ-ás leszorítással;
- gravitációs konzisztencia: két egymást követő megálló között az integrált giroszkóp-forgásnak a gyorsulásmérő által mért fajlagos erőt egymásba kell vinnie, 5 mm/s² zajjal;
- véletlen bolyongásos simasági prior, 2×10⁻⁶ rad/s/√s.

Az egyenletrendszert Gauss–Newton-iterációval, IRLS-súlyokkal oldjuk meg. A gravitációs tag a megállók közötti dőlést rögzíti. A gyorsulásmérő vízszintes biasa nélkül 0,57°-os ellentmondás maradt, mert a jármű a megállók között megfordul. Vele a medián 0,004–0,011 m/s² (≈0,03–0,06°). A `scripts/write_stonex_gyro_attitude.py` ezzel a biasszal integrálja a pásztázásonkénti giroszkóp-deltákat, és a rögzített orientációjú `--stonex-attitude-diagnostic` replay a LiDAR-ral csak a pozíciót regisztrálja.

| Felvétel | REAL_SLAM | VehicleTurn | `GyroAttitude` | kötegelt, LiDAR + megálló | kötegelt + gravitáció |
| --- | ---: | ---: | ---: | ---: | ---: |
| SN56/002 | 0,920 | 0,630 | 0,662 | 1,128 | **0,519** |
| SN56/003 | 0,678 | 0,463 | 0,186 | **0,163** | 0,198 |
| SN56/004 | **0,313** | 0,961 | 0,619 | 0,861 | 0,678 |
| SN57/002 | 9,904 | **3,638** | 12,381 | 12,778 | 5,260 |

A cellák LOO 3D-hibák méterben. A gravitációs horgony az SN57-en a magassághibát 11,9 m-ről 1,95 m-re csökkenti, de a vízszintes 4,88 m marad. Ez yaw-sodródás: a nyílt hurkú irányszög a menet végén −2,1°-kal tér el, és a LiDAR-forgás sem jobb ennél. A VehicleTurn vízszintes hibája 3,36 m.

A gyári (REAL_SLAM = GOpost) orientáció a megállókban az SN56/002-n +0,8°-ról −0,5°-ra dől el a gyorsulásmérő függőlegeséhez képest. Ezért a GOpost-pálya dőlésben nem tekinthető igazságnak, és a GOpost-attitűdhöz mért nyílt hurkú eltérés rossz célfüggvény. A futások a `D:/CloudScopeCache/X200GO_BatchBias_20261208` mappában vannak.

#### Irányszög-horgony a GNSS haladási irányából

A yaw-sodródásra a megállók nem adnak elég információt. Az SN57 végponti −2,1°-a 38 perc alatt átlagosan 0,016 mrad/s-os biashibának felel meg, ami a megállók közti szórás alatt marad. A felvétel saját `Rtk.dfnav` állományának RMC-mintái abszolút haladási irányt adnak. Ezeket a smoother opcionális mérésként használja, ha a GNSS-sebesség legalább 1 m/s és a giroszkóp szerinti fordulási sebesség 0,05 rad/s alatt van. A modellezett mennyiség a jármű haladási tengelyének irányszöge az első megálló függőlegese körül. A haladási tengelyt a testkoordinátákban az első menet sebességeiből illesztjük, a GNSS és a helyi rendszer közötti állandó eltolás egy további ismeretlen. A zaj 2°, Huber-súlyozással. A felméréses jeltárcsák nem kerülnek a becslésbe. A gyorsulásmérő-biasra 0,05 m/s²-es gyenge prior került, mert a 3 megállós SN56/004-en enélkül 0,24 m/s²-re szaladt el.

| Felvétel | VehicleTurn | kötegelt + gravitáció | + GNSS-irány | + GNSS-irány, gyorsulásmérő-prior |
| --- | ---: | ---: | ---: | ---: |
| SN56/002 | 0,630 | 0,519 | 0,385 | **0,382** |
| SN56/003 | 0,463 | 0,198 | **0,158** | 0,160 |
| SN56/004 | 0,961 | **0,678** | 0,868 | 0,889 |
| SN57/002 | **3,638** | 5,260 | 4,080 | 3,898 |

A cellák LOO 3D-hibák méterben. A GNSS-irány az SN57-en a vízszintes LOO-hibát 4,88 m-ről 3,49 m-re csökkenti, ez közel van a VehicleTurn 3,36 m-éhez. A magassághiba 1,74 m, a VehicleTurn-é 1,39 m. A GNSS-irány maradéka 1,45–1,86° medián, ugyanakkora, mint a VehicleTurn-pályán mért 1,81°. Az SN56/004-en a GNSS-irány rontott: a vízszintes LOO 0,36 m-ről 0,74 m-re nőtt. Itt csak 226 GNSS-minta és 3 megálló van. A négy felvétel összesített LOO-hibája 5,33 m, a VehicleTurn-é 5,69 m.

#### A simítás a saját SLAM-ban

A `StonexGyroBiasSmoother` C#-ban ugyanezt a feladatot oldja meg sűrű normálegyenletekkel és Cholesky-bontással. A `GyroSmoothed` és a `GyroSmoothedGnss` replay mód két menetben fut. Az első menet a `GyroBiasFilter` móddal regisztrál, és a pásztázásonkénti nyers giroszkóp-forgást, a regisztrált pózokat és a megállási blokkokat adja át. Ezután jön a simítás. A második menetben a javított giroszkóp adja az orientációt, a LiDAR csak a pozíciót illeszti. A becsült bias a kimenet `gyro_bias_schedule.csv` fájljába kerül.

| Felvétel | VehicleTurn | Python, gravitáció | `GyroSmoothed` | Python, + GNSS-irány | `GyroSmoothedGnss` |
| --- | ---: | ---: | ---: | ---: | ---: |
| SN56/002 | 0,630 | 0,519 | 0,521 | 0,382 | 0,385 |
| SN56/003 | 0,463 | 0,198 | 0,205 | 0,160 | 0,161 |
| SN56/004 | 0,961 | 0,678 | 0,663 | 0,889 | 0,887 |
| SN57/002 | 3,638 | 5,260 | 5,184 | 3,898 | 3,899 |

A cellák LOO 3D-hibák méterben. A C#-változat 1–8 cm-en belül adja a Python-szkript eredményét. A kis eltérés oka, hogy az első menet újrafutott, a mostani szűrőbeállításokkal. Az SN56/002-n a GOpost-pályától mért RMS/végpont eltérés `GyroSmoothed` mellett 1,320/2,492 m, `GyroSmoothedGnss` mellett 1,145/2,046 m, VehicleTurn mellett 1,595/3,067 m. A futások a `D:/CloudScopeCache/X200GO_GyroSmoothed_20261209` mappában vannak.

### Adaptív GNSS-irányszög-korrekció (2026-12-15)

Az `AdaptiveGnss` választható kétmenetes X200GO-feldolgozás a `STONEXSLAM` parancsban és a visszajátszásban. A pályát a pontfelhő felépítése előtt javítja. A kimenet helyi koordinátás. A simításhoz legalább egy igazolt megállás kell.

1. Az első menetben a LiDAR-pálya haladási irányát hasonlítjuk az RMC-irányhoz. Az 1 m/s alatti, illetve a szomszédos egy másodperces lépések között 3°-nál nagyobb irányváltozást mutató rész kimarad. Egy 30 s-os ablakhoz legalább öt minta és legfeljebb 3° medián abszolút szögeltérés kell. Mindkét időfélben legalább három használható ablak szükséges. Ha a késői ablakok medián abszolút eltérése a korai középértéktől meghaladja a 4°-ot, vagy a megállási megfigyelések közti leghosszabb szünet meghaladja a menet felét, a gravitációs simítót használjuk. Hiányzó GNSS esetén is ez az ág fut. Egyébként a meglévő RMC-iránykényszeres simító fut.
2. A második menet után az RMC-pozíciókat közös helyi érintősíkra vetítjük. A 30 s-os ablakok átlagos pozíciói alapján lassan változó irányszög-korrekciót illesztünk. Körülbelül 300 s-onként van egy csomópont. A modell a vízszintes lépések elfordítását becsüli, közvetlen helyzeti eltolást csak az összehasonlításhoz illeszt. A helyi kezdőpózt megtartja.
3. Legalább 12 helyzeti ablaknál három részben, egész perceket kihagyva ellenőrizzük, hogy a változó irányszög jobban jósolja-e a kihagyott GNSS-pozíciókat a merev modellnél. Mindkettő robusztus súlyozást használ. Legalább két résznek támogatnia kell a változtatást, a medián javulásnak el kell érnie a 20%-ot és a 0,25 m-t. A teljes korrekció terjedelme legfeljebb 5°. A GNSS saját ellenőrzése a döntéshez szolgál, a terepi pontosságot az alábbi tárcsákon mérjük.

**Visszamérés.** A korábbi `GyroSmoothedGnss` és az új `AdaptiveGnss` azonos tárcsáin, méterben mért kihagyásos RMS. Minden tárcsát újra megkerestünk az időbélyegzett nyers lézerpontokból. Minden kihagyásban a többi középpont adja a merev 3D forgatást és eltolást EOV-ba, a lépték 1. A fenti, tárcsákat áthelyező és léptéket is illesztő táblázat számai ezért különböznek. A terepi koordináták a SLAM-becslésben nem szerepelnek.

| Menet | Tárcsa | Vízszintes régi → új | Magassági régi → új | 3D régi → új | 3D hibacsökkenés |
|---|---:|---:|---:|---:|---:|
| SN56/002 | 7 | 0,120 → 0,120 | 0,360 → 0,360 | 0,379 → 0,379 | 0% |
| SN56/003 | 5 | 0,209 → 0,209 | 0,123 → 0,123 | 0,242 → 0,242 | 0% |
| SN56/004 | 6 | 0,815 → 0,439 | 0,381 → 0,330 | 0,900 → 0,549 | 39,0% |
| SN57/002 | 6 | 4,404 → 0,791 | 1,692 → 1,715 | 4,718 → 1,889 | 60,0% |
| Együtt | 24 | 2,242 → 0,467 | 0,891 → 0,896 | 2,413 → 1,011 | 58,1% |

Az összesített RMS mind a 24 kihagyás négyzetes hibájából készült. Az SN57 nagy hibái erősen befolyásolják. Az SN56 három menete részben ugyanazt a terepet fedi, a küszöböket ezek és az SN57 ismeretében választottuk. Új útvonalon még nem ellenőriztük az általánosíthatóságot.

- SN56/002 és /003 esetén az iránykényszer megmaradt, további pályamódosításra nem volt elegendő bizonyíték. A két pálya bájtra azonos a régivel.
- SN56/004 esetén a megállások közti hosszú szünet miatt az algoritmus a `GyroSmoothed` ágat választotta. A gyári 26-os tárcsa ismétlési próbája sikertelen, mindkét módszernél ugyanaz a hat tárcsa maradt. A külön ellenőrzött SN56/27-es tárcsa a 002-es és a 003-as meneten mindkét módszerrel 0,078 és 0,247 m hibát adott. A 004-esen egyik pályával sem volt megbízhatóan újramérhető.
- SN57/002 esetén mindhárom kihagyás támogatta a korrekciót, a GNSS-pozíciók ellenőrzési hibája 2,56-ról 1,19 m-re csökkent. A korrekció terjedelme 1,170°. A legrosszabb tárcsahiba 6,798-ról 2,905 m-re csökkent. A magassági RMS 0,023 m-rel nőtt. A korábbi `VehicleTurnDenseGnss` ezen a meneten továbbra is pontosabb (0,781 m vízszintes, 0,890 m magassági, 1,184 m 3D).

[Összesítés](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/adaptive_gnss_summary.csv) · [Tárcsánkénti eltérések](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/adaptive_gnss_targets.csv) · [Korábbi sűrű pálya és tárcsamérés](StonexX200GO_Jeltarcsak.md)

**Megismétlés.** A négy meneten a mentett első menetet (`X200GO_GyroBiasFilter_20261207`) és a két kész simított változatot (`X200GO_GyroSmoothed_20261209`) használtuk a döntés és az új korrekció futtatására. Az SN56/002 teljes nyers visszajátszása is elkészült, a pálya bájtra egyezett. A következő példában a `$bin` a Release-ben fordított `CloudScope.CommandChecks.dll` elérési útja. A kimenet legyen új.

```powershell
dotnet $bin --stonex-replay $survey $output 0 0 AdaptiveGnss
dotnet $bin --stonex-adaptive-course $survey $firstPassDirectory $gravityDirectory $gnssDirectory $outputCsv
```

A második parancs csak pályát ír. Mindhárom bemenet azonos felvételből és azonos pásztázási időkkel készüljön. A [tárcsás ellenőrzés](../scripts/check_stonex_surveyed_targets.py) a korábbi jeltárcsás leírásban szereplő kapcsolókkal futott, két `--replay` bemenettel, a régi GNSS-es simító és az új adaptív pálya fájljával.


### Hibrid pont–pont és pont–sík regisztráció (2026-12-15)

A `HybridGnss` választható kísérleti mód. Az alapja az `AdaptiveGnss` pálya. Megfelelő megállási lefedettségnél a program egy további LiDAR-menetben előállítja a `VehicleTurnPlane` pályát is. Ebben a [pont–pont ICP](../Source/CloudScope.Core/Loading/Stonex/Slam/StonexRegistration.cs) megadja a kezdőpózt, majd a pont–sík illesztés a helyi térkép nyolcszomszédos síkjain finomít. Ha egy adott pásztázásra nincs használható síkillesztés, marad a pont–pont eredmény.

A [két pálya egyesítése](../Source/CloudScope.Core/Loading/Stonex/Research/Registration/StonexHybridRegistration.cs) azonos pásztázási időpontokban, a pontfelhő felépítése előtt történik.

- A megállások gyorsulásvektoraiból mindkét pályán meghatározzuk a függőlegest. A magassági különbséget a síkos pálya két vízszintes koordinátájának függvényében illesztjük, hogy eltávolítsuk a helyi rendszerek állandó relatív dőlését.
- A kezdőponttól mért magasság és a függőlegeshez viszonyított dőlés eltérésének felét vesszük át. Az 50%-os súly minden meneten azonos kísérleti beállítás. A vízszintes helyzetet és a függőleges körüli forgást az adaptív ág adja. Az EOV-ba történő újraillesztés és a tárcsák újbóli bemérése után a vízszintes hibák is változhatnak.
- Ha a megállási megfigyelések közti leghosszabb szünet meghaladja a menet felét, kimarad a síkos ág. Gyenge keresztirányú geometria, 0,05-nél nagyobb relatív meredekség, 0,05 radiánt meghaladó dőléskorrekció vagy 9 cm-nél nagyobb ugrás a magasságkorrekcióban szintén kizárja a pályák egyesítését. Ilyenkor a program az eredeti adaptív pályát adja vissza.

**Visszamérés az AdaptiveGnss-hez képest.** A korábbi ellenőrzéssel egyezően újrakerestük a tárcsákat az időbélyegzett nyers lézerpontokból. Menetenként azonos tárcsákon, rögzített léptékkel, egy-egy tárcsát kihagyva illesztettünk EOV-ba. Minden érték RMS-hiba méterben. A tárcsakoordináták nem szerepelnek a SLAM-ban.

| Menet | Pont | Vízszintes alap → hibrid | Magassági alap → hibrid | Magassági hibacsökkenés | 3D alap → hibrid |
|---|---:|---:|---:|---:|---:|
| SN56/002 | 7 | 0,120 → 0,119 | 0,360 → 0,247 | 31,2% | 0,379 → 0,275 |
| SN56/003 | 5 | 0,209 → 0,212 | 0,123 → 0,073 | 40,5% | 0,242 → 0,224 |
| SN56/004 | 6 | 0,439 → 0,439 | 0,330 → 0,330 | 0% | 0,549 → 0,549 |
| SN57/002 | 6 | 0,791 → 0,812 | 1,715 → 0,983 | 42,7% | 1,889 → 1,275 |
| Együtt | 24 | 0,467 → 0,476 | 0,896 → 0,536 | 40,2% | 1,011 → 0,717 |

Az összesített vízszintes RMS 9,2 mm-rel (2,0%) nőtt. A térbeli RMS 29,1%-kal csökkent, a legnagyobb 3D hiba 2,905-ről 1,767 m-re mérséklődött. A 24 kihagyás azonos súlyú, az SN57 hibái erősen befolyásolják az összesítést. Az SN56/004-en a megállások közti hosszú szünet miatt az eredeti pálya maradt. A 26-os tárcsa az ismétlési próbán kiesett.

A külön vizsgált SN56-os 27-es tárcsa 3D hibája a 002-es menetben 0,078-ról 0,131 m-re, a 003-asban 0,247-ről 0,366 m-re nőtt. A 004-esben egyik pályán sem volt ismételhető. A 27-es itt nincs a 24 pont között, az SN57-en viszont része az elsődleges hat tárcsának. A hibrid az SN57-en továbbra is elmarad a `VehicleTurnDenseGnss` korábban mért 0,781 m vízszintes és 0,890 m magassági eredményétől.

**Kísérleti előzmény.** A közvetlen, egymást követő pásztázások közös felületeire illesztett magasság- és dőléskorrekció az SN56/002-n 0,478 m, az SN57/002-n 1,804 m magassági hibát adott. A programba ezért a külön kétlépcsős ág és az adaptív pálya egyesítése került. Az útvonalakat már ismertük a módszer kiválasztásakor. Az eredmény új helyszínen még ellenőrzendő.

[Összesített hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/hybrid_gnss_summary.csv) · [Tárcsánkénti eltérések](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/hybrid_gnss_targets.csv) · [Külön ellenőrzött 27-es tárcsa](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/hybrid_gnss_extra27.csv)

**Megismétlés.** A négy meneten a mentett `AdaptiveGnss` és a `X200GO_PlaneIcp2_20261208` kétlépcsős `VehicleTurnPlane` eredményeit, továbbá a `X200GO_GyroBiasFilter_20261207` első menetének megállási adatait használtuk. Az SN56/002 nyers adatoktól indított teljes visszajátszása a mentett pályákból számolt eredménnyel bájtra azonos, 2167 pózból álló pályafájlt adott. A következő parancsokban a `$bin` a Release-ben fordított `CloudScope.CommandChecks.dll` elérési útja.

```powershell
dotnet $bin --stonex-replay $survey $output 0 0 HybridGnss
dotnet $bin --stonex-hybrid $firstPassDirectory $adaptiveCsv $vehicleTurnPlaneCsv $outputCsv
```

A második parancs azonos időbélyegű mentett pályákból csak pályát ír. Az első menet mappájában a `trajectory.csv` és a `stationary_imu.csv` is szükséges. A tárcsaellenőrző parancs a fenti adaptív vizsgálattal azonos, a két `--replay` bemenet itt az adaptív és a hibrid pálya.


### Adaptív magassági és dőlési súlyozás (2026-12-15)

A `WeightedHybridGnss` azonos pályákból indul, mint a `HybridGnss`. A két rögzített 50%-os súly helyett minden pásztázáshoz külön magassági és dőlési súlyt számol. A két módban közös a megállási lefedettség, a vízszintes geometria és a folytonosság ellenőrzése. A vízszintes helyzetet és az irányszöget továbbra is az `AdaptiveGnss` adja.

**A súlyok becslése**

1. A [felületek ellenőrzése](../Source/CloudScope.Core/Loading/Stonex/Research/Registration/StonexPlaneSupport.cs) a síkos pálya pózait az egyes LiDAR-visszaverődések idejére interpolálja. A szenzortól legfeljebb 15 m-re lévő pontokat 1 m élű cellákba sorolja. Egy síkhoz legalább nyolc pont, két kiterjedt vízszintes irány, legfeljebb 0,6-os meredekség és legfeljebb 2,5 cm magassági RMS-maradék kell. A szomszédos pásztázások közös cellái akkor számítanak, ha a két normális skalárszorzata legalább 0,995. Három centiméteres normálirányú eltérés felezi a cella hozzájárulását.
2. A [súlyozás](../Source/CloudScope.Core/Loading/Stonex/Research/Registration/StonexHybridWeights.cs) az előző és következő öt másodpercben mért felületi egyezéseket átlagolja. Az IMU-ból igazolt álló blokkok közepén összeveti mindkét pálya függőlegesét a mért gyorsulás irányával. A két közeli blokk közötti interpolációt a menet átlagával egyenlő arányban kombinálja. Az IMU bizonytalansága a legközelebbi álló blokktól eltelt idővel nő, a magasság súlyát a megtett távolság is befolyásolja.
3. A síkos ág részesedése magasságnál legfeljebb 85%, dőlésnél legfeljebb 50%. Ha a síkok dőlése ellentmond az álló IMU-nak, a dőlés súlya lecsökkenhet akkor is, ha a magassági profilnak nagy a súlya. A súlyokat a megtett úton előre és hátra, 40 m karakterisztikus hosszal simítjuk. Megálláskor változatlanok. A két pálya magasságkülönbségéből súlyozás előtt kivonjuk az átlagot, majd az első pozíciót rögzítjük.

A súlyok mérnöki becslések. A fenti paramétereket mind a négy meneten azonosan használtuk. A program nem kap jeltárcsakoordinátákat a pályabecsléshez. A korábbi méréseket a fejlesztés során ismertük, ezért a négy menet nem tekinthető új, független tesztkészletnek.

| Menet | Síkos ág magassági súlya, átlag (min–max) | Síkos ág dőlési súlya, átlag (min–max) |
|---|---:|---:|
| SN56/002 | 55,9% (52,2–59,3%) | 3,7% (2,2–5,2%) |
| SN56/003 | 42,0% (36,9–51,0%) | 9,2% (6,0–10,2%) |
| SN56/004 | 0% | 0% |
| SN57/002 | 73,8% (62,2–83,5%) | 2,0% (0,7–4,3%) |

Az SN56/004-en a megállások közti hosszú szünet miatt mindkét hibrid mód a változatlan `AdaptiveGnss` pályát használta. Ez a menet a visszaesés elleni védelem ellenőrzése.

**Visszamérés a rögzített súlyú HybridGnss-hez képest**

Az értékeléshez az előző vizsgálat mentett pályáit használtuk. A felületi egyezéseket mind a négy felvétel nyers LiDAR-adataiból számoltuk újra. A két eredmény tárcsaközépeit az időbélyegzett nyers lézerpontokból újra megkerestük. A kihagyott tárcsa EOV-koordinátáját a többi tárcsa alapján, rögzített léptékű merev illesztéssel becsültük. A térképen tartott vízszintes pálya ellenére a dőlés, a tárcsaközép és az illesztés változásai befolyásolják a vízszintes hibát is. Az összesített RMS a 24 kihagyás négyzetes hibájából készül, így az SN57 hibáinak nagy a hatása.

| Felvétel | Tárcsa | Vízszintes RMS (m) | Magassági RMS (m) | Magassági hibacsökkenés | 3D RMS (m) |
|---|---:|---:|---:|---:|---:|
| SN56/002 | 7 | 0,1190 → 0,1191 | 0,2474 → 0,2433 | 1,7% | 0,2745 → 0,2709 |
| SN56/003 | 5 | 0,2117 → 0,2113 | 0,0732 → 0,0371 | 49,4% | 0,2240 → 0,2145 |
| SN56/004 | 6 | 0,4393 → 0,4393 | 0,3296 → 0,3296 | 0% | 0,5492 → 0,5492 |
| SN57/002 | 6 | 0,8121 → 0,8273 | 0,9826 → 0,7361 | 25,1% | 1,2748 → 1,1073 |
| Együtt | 24 | 0,4760 → 0,4825 | 0,5362 → 0,4245 | 20,8% | 0,7170 → 0,6426 |

A vízszintes RMS összesítve 6,4 mm-rel nőtt (1,35%). A magassági RMS 11,2 cm-rel, a térbeli 7,4 cm-rel csökkent. A legnagyobb 3D hiba 1,767-ről 1,267 m-re mérséklődött. Az SN57/002 magassági hibája 24,7 cm-rel csökkent, a vízszintes hibája 1,5 cm-rel nőtt. A korábbi sűrű GNSS-es futás ugyanezen a meneten 0,781 m vízszintes, 0,890 m magassági és 1,184 m 3D hibát adott.

Az SN56/002 elsődleges tárcsáin mért néhány milliméteres javulást óvatosan kell értékelni. A legnagyobb térbeli hiba ezen a meneten 0,463-ról 0,483 m-re nőtt. A külön ellenőrzött 27-es tárcsa 3D hibája a 002-es menetben 0,131-ről 0,146 m-re nőtt, a 003-ason 0,366-ról 0,330 m-re csökkent. A 004-es menetben a 27-es egyik változattal sem volt megbízhatóan újramérhető, a 26-os a gyári ellenőrzésen esett ki. A 003-as öt elsődleges tárcsája közel egy egyenesre esik.

A négy korábbi, rögzített súlyú pályát a friss kóddal is újraszámoltuk, mindegyik bájtra egyezett az előző változattal. Az SN56/002 teljes nyers feldolgozásából származó 2167 póz fájlja bájtra azonos a mentett ágakból előállított súlyozott pályáéval. A két számításban az alkalmazott súlyok legnagyobb abszolút eltérése 1,2 × 10⁻¹⁰ alatt maradt.

[Összesített hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/weighted_hybrid_summary.csv) · [Tárcsánkénti hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/weighted_hybrid_targets.csv) · [A külön ellenőrzött 27-es tárcsa](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/weighted_hybrid_extra27.csv) · [A súlyok tartománya](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/weighted_hybrid_weights.csv)

**Futtatás**

```powershell
dotnet $bin --stonex-replay $survey $output 0 0 WeightedHybridGnss
```

A `$bin` a Release-ben fordított `CloudScope.CommandChecks.dll` elérési útja. Teljes feldolgozáskor a felületeket az utolsó LiDAR-menetben vizsgáljuk. Elfogadott súlyozáskor a `hybrid_weights.csv` tartalmazza a pásztázás idejét, a felületi egyezések súlyozott számát és a két alkalmazott súlyt. Elutasításkor a napló megadja az okot.

A mentett pályákból a következő két parancs ismétli meg a vizsgálatot. Az első a teljes `VehicleTurnPlane` visszajátszás mappájában lévő pályát és megállási adatokat használja. A második ugyanannak a menetnek a `GyroBiasFilter` első menetét, az `AdaptiveGnss` és a `VehicleTurnPlane` pályafájljait, valamint a frissen mért felületi egyezéseket olvassa. Az időbélyegeknek egyezniük kell.

```powershell
dotnet $bin --stonex-plane-support $survey $planeDirectory $supportCsv
dotnet $bin --stonex-weighted-hybrid $firstPassDirectory $adaptiveCsv $planeCsv $supportCsv $weightedCsv
```


### Közös kulcspózok az SN57/002 felvételen (2026-12-15)

A `JointGnss` kísérleti célja az 1 m alatti térbeli RMS volt a bemért jeltárcsák pályabecslésbe vonása nélkül. A hat tárcsán mért eredmény **0,9397 m**, ebből a vízszintes RMS 0,5644 m, a magassági 0,7513 m. A `WeightedHybridGnss` változathoz viszonyítva a térbeli hiba 15,1%-kal, a vízszintes 31,8%-kal csökkent. A magassági hiba 1,5 cm-rel nőtt.

| Módszer | Vízszintes (m) | Magassági (m) | Térbeli (m) | Legnagyobb 3D hiba (m) |
|---|---:|---:|---:|---:|
| VehicleTurnDenseGnss | 0,781 | 0,890 | 1,184 | 1,849 |
| WeightedHybridGnss | 0,827 | 0,736 | 1,107 | 1,267 |
| Közös, azonos súly mindhárom irányban | 0,562 | 0,841 | 1,012 | 1,421 |
| JointGnss, IMU-val súlyozott magasság | 0,564 | 0,751 | **0,940** | 1,219 |

**Becslés.** A [kulcspózok közös optimalizálása](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexJointKeyframes.cs) az ugyanabból a mérésből előállított 0,2 s-os súlyozott hibrid és 0,1 s-os sűrű járműpályát használja. Az álló szakaszok túlsúlyának elkerülésére a súlyozott ágon körülbelül 10 méterenként választunk kulcspózt. Mindkét pályát azonos időpontra interpoláljuk. A 463 kulcspózon léptékváltoztatás nélküli, merev 3D illesztéssel közös helyi keretbe hozzuk a két pályát. Ekkor a pályák közti 3D RMS 1,038 m. Ez a két becslés egymástól való eltérése.

A kulcspózok helyzeti korrekcióit együtt számítjuk, a szomszédos korrekciók különbségét 20 m-es simítási hosszal büntetjük. A vízszintes komponensekben a két pálya egyenlő súlyú. A magassághoz a megállási blokkok közepén a két orientációval külön-külön helyi rendszerbe forgatjuk a gyorsulásmérőből kapott egységvektort. Az átlagos függőlegestől vett eltérés RMS-e a hibrid ágon 2,73 mrad, a sűrű ágon 16,26 mrad. A négyzetes eltérések átlagához hozzáadjuk a megállási modell 3 mrad-os zajának négyzetét. Így a fordított variancia szerinti magassági súly a sűrű ágon 5,67%, a hibrid ágon 94,33%. Ez a függőlegessel való egyezésből becsült súly, a két ág hibái korrelálhatnak.

A korrekciót a megtett út szerint interpoláljuk. A hibrid ág orientációja és kezdőpontja megmarad, állás közben a korrekció állandó. A legnagyobb helyzeti korrekció 0,871 m. A program rövid, közel egyenes vagy egymással nem összhangban mozgó pályák esetén elveti a közös becslést.

**Ellenőrzés.** A SLAM-becslés bemenete a két pálya és a megállási IMU-adat. A bemért tárcsák, a gyári pálya és a gyári pontfelhő csak a már elkészült pálya ellenőrzésében szerepelnek. Az eredeti hat tárcsát újra megkerestük a nyers lézerpontokban, mindegyiket egyszer kihagytuk az öt másik tárcsán végzett merev 3D EOV-illesztésből, rögzített léptékkel. A hat térbeli hiba a 49, 3, 19, 27, 31 és 45 azonosítók sorrendjében 0,788 / 0,468 / 1,211 / 0,975 / 0,745 / 1,219 m. A középpontokból külön SVD-alapú számítással ellenőriztük a táblázatot.

Az azonos súlyú kísérlet után a magassági eltérés miatt külön IMU-súlyozást vezettünk be. Az útvonal és az előző tárcsaeredmények ismertek voltak. A tárcsákból sem pozíciókényszert, sem súlyt nem számoltunk. Az eredmény erre az egy felvételre vonatkozik. A 0,940 m a kihagyott pontok RMS-e a többi ponttal végzett tájékozás után, a GNSS önálló abszolút EOV-pontosságát ez a vizsgálat nem méri.

[Összesített eredmények](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_joint_summary.csv) · [Tárcsánkénti eltérések](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_joint_errors.csv) · [Újramért tárcsaközéppontok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_joint_targets.csv)

**Megismétlés.** Az SN57/002 kísérletben a két teljes pálya mentett köztes feldolgozásaiból indultunk. A GNSS-korrekciók, a súlyozott hibrid és a közös becslés megismétlése bájtra azonos fájlokat adott. A teljes nyers LiDAR-regisztrációt ebben a kísérletben nem futtattuk újra. A `$bin` a Release-ben fordított `CloudScope.CommandChecks.dll` elérési útja.

```powershell
$weighted = 'artifacts/WeightedHybrid_20261215/57_002_weighted.csv'
$dense = 'artifacts/GnssCourseStudy/57_refit_course.csv'
$stops = 'artifacts/FactoryReplay/dense57/stationary_imu.csv'
dotnet $bin --stonex-joint-keyframes $weighted $dense $stops $outputCsv
```

A `$stops` elhagyása a külön azonos súlyú kontrollt adja. A teljes nyers feldolgozás parancsa `STONEXSLAM <felvétel> <új kimenet> 0 0 JointGnss`. Ez a súlyozott hibrid mellett egy további sűrű LiDAR-menetet is futtat a pontfelhő előállítása előtt.


### Menet közbeni magasságkorrekció (2026-12-15)

Az SN57/002 hat jeltárcsáján a `MotionGnss` **0,655 m térbeli RMS-t** adott. A `JointGnss` 0,940 m-es eredményéhez képest ez 0,285 m (30,3%) javulás. A magassági RMS 0,751-ről 0,243 m-re csökkent (67,6%), a vízszintes 0,564-ről 0,608 m-re nőtt (7,8%). Mind a hat térbeli hiba 1 m alatti. A legnagyobb eltérés a 49-es tárcsán 0,8905 m. A 19-es és a 45-ös tárcsa előjeles magassági hibája +1,151 és +1,142 m-ről +0,236 és +0,380 m-re csökkent.

**Eljárás.** A [magasságkorrekció](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexMotionHeight.cs) bemenete az `AdaptiveGnss` pálya, a kalibráció és az I2000 nyers gyorsulásmérése. A [közös kulcspózok](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexJointKeyframes.cs) vízszintes megoldásához a `VehicleTurnDenseGnss` pályát is használjuk. A külön pont–sík menet kimarad.

1. Az egymást követő pózok között idő szerint átlagoljuk a fajlagos erőt. Az IMU szerelési forgatásával és az időköz közepére interpolált orientációval a helyi térképrendszerbe forgatjuk. A helyzetkülönbségből ugyanarra az időközre sebességet számolunk.
2. A fajlagos erő és a sebesség simításához ugyanazt a 15 s szórású, kétoldalt 60 s-ig számított Gauss-szűrőt használjuk. A széleken a legközelebbi mintával folytatjuk a jelet. A simított fajlagos erőből kivonjuk a simított sebesség idő szerinti deriváltját. A deriváltat a szűrő súlyain keresztül számoljuk.
3. A maradék egységvektora adja a pillanatnyi felfelé irányt. A lépés erre vett vetületéből kivonjuk a megállási függőlegesre vett vetületét. A különbségeket összegezzük, és a megállási függőleges mentén alkalmazzuk. Álló helyzetben a nulla lépéshez nulla növekmény tartozik. Az első pozíció és az adaptív orientációk megmaradnak.
4. A sűrű pálya csak a vízszintes korrekcióban kap 50% súlyt. A közös becslés korábbi feltételei mellett legalább 60 s-nyi szabályos mintavétel és folytonos IMU-lefedés kell. Ha a simított maradék nagysága legalább 0,3 m/s²-rel eltér a 9,80665 m/s² értéktől, vagy az egységvektorok különbségének hossza eléri a 0,05-öt, a teljes korrekció kimarad. A nyers feldolgozás ilyenkor megtartja az adaptív pályát és jelzi az okot.

**Visszamérés.** A táblázat celláiban a vízszintes / magassági / térbeli RMS szerepel méterben. Minden sorban ugyanazokat a tárcsákat értékeltük. Az összesített RMS az összes kihagyott pont négyzetes hibájából készült.

| Felvétel | Tárcsák | WeightedHybridGnss | JointGnss | MotionGnss | Csak mozgáskorrekció, sűrű ág nélkül |
|---|---:|---:|---:|---:|---:|
| SN56/002 | 7 | 0,119 / 0,243 / 0,271 | 0,323 / 0,180 / 0,370 | 0,326 / 0,099 / 0,340 | 0,118 / 0,138 / 0,181 |
| SN56/003 | 5 | 0,211 / 0,037 / 0,215 | 0,253 / 0,110 / 0,276 | 0,253 / 0,017 / 0,253 | 0,211 / 0,015 / 0,212 |
| SN56/004 | 6 | 0,439 / 0,330 / 0,549 | 0,383 / 0,367 / 0,531 | 0,362 / 0,367 / 0,515 | 0,418 / 0,387 / 0,569 |
| SN57/002 | 6 | 0,827 / 0,736 / 1,107 | 0,564 / 0,751 / 0,940 | 0,608 / 0,243 / 0,655 | 0,837 / 0,249 / 0,873 |
| Összesen | 24 | 0,482 / 0,424 / 0,643 | 0,400 / 0,432 / 0,589 | 0,412 / 0,227 / 0,470 | 0,482 / 0,242 / 0,539 |

Az új mód a `JointGnss` térbeli hibáját mind a négy meneten csökkentette. A sűrű ág az SN57/002-n és az SN56/004-en segített, az SN56/002-n és /003-on rontott. Az utóbbi kettőn a `WeightedHybridGnss` is jobb térbeli eredményt adott a teljes `MotionGnss` módnál. Az SN56/004-en a gyári pálya 0,458 m térbeli RMS-sel továbbra is pontosabb. A 28-as tárcsa 1,027 m-es hibája a `MotionGnss` egyetlen 1 m feletti eltérése a 24 mérésben. A következő vizsgálatban érdemes a sűrű ág vízszintes súlyát független érzékelőadatokkal ellenőrizni.

Az SN57/002-n egy további kontrollban a `JointGnss` pályán csak a megállások függőlegeseit interpoláltuk az időben a pásztázások közötti időközök közepére, és a lépések vetületkülönbségeit összegeztük (`StopIntegral`). Ez 0,600 / 0,412 / 0,728 m-t adott. A folyamatos IMU-val végzett kísérletben a kiinduló pálya is változott, így a két eredmény különbségét nem lehet kizárólag a menet közbeni IMU-nak tulajdonítani.

**Az értékelés határai.** A pályabecslés nem kapott tárcsakoordinátákat, gyári pályát vagy gyári pontfelhőt. A korábban gyári LAS-adatok segítségével meghatározott [szerelési kalibráció](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexMountCalibration.cs) változatlan maradt. Az elkészült pályák ellenőrzéséhez a gyári időablakokban újra megkerestük a tárcsaközépeket a nyers lézerpontokból. A kihagyott tárcsa hibáját a többi alapján végzett, rögzített léptékű merev 3D EOV-illesztés után mértük. Ez a pálya alakjának ellenőrzése. Önálló abszolút GNSS-pontosságot nem mér. Az SN57/002 ismert fejlesztési felvétel, az eredményei több kísérlet összevetéséből származnak. A három SN56-felvételen ugyanazzal a szűrővel és súlyozással futott a program.

**Érzékenység a tájékozó pontokra.** Az SN57/002-n mind a [15 tárcsapárt](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_motion_pairs.csv) külön is kihagytuk az EOV-illesztésből. A fennmaradó négy ponttal tájékozva a 30 előrejelzett térbeli eltérés RMS-e a `JointGnss` esetében 2,377 m, a `MotionGnss` esetében 0,955 m. Az új mód 13 párnál javított. A legérzékenyebb eset a két út eleji tárcsa (49 és 3) együttes kihagyása. A négy későbbi pont alapján a két eltérés még az új módban is 3,047 és 2,463 m. Ez a kiegészítő próba ugyanazokat a középpontokat használja. A 0,75 m-es cél az eredeti, egyesével kihagyott tárcsákra teljesült.

Az SN56/003 öt pontja közel egy egyenesre esik. Az SN56/004-en a gyári 26-os találat ismétlési próbája sikertelen volt, így egyik mód RMS-ébe sem került be. Az SN56 külön ellenőrző 27-es tárcsája az RMS-en kívül maradt. A `JointGnss` és a `MotionGnss` térbeli hibája ezen a ponton a három meneten rendre 0,391 → 0,379 m, 0,418 → 0,460 m és 0,391 → 0,278 m. A táblázat minden hibáját külön SVD-alapú merev illesztéssel ellenőriztük.

[Összesített RMS és legnagyobb hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/motion_gnss_summary.csv) · [Tárcsaközéppontok és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/motion_gnss_targets.csv)

**Megismétlés.** A négy teljes felvétel mentett adaptív és sűrű pályáit, megállási blokkjait és nyers IMU-ját használtuk. A teljes LiDAR-regisztrációt nem ismételtük meg. Mind a négy mentett bemenetből bájtra azonos pálya készült a második futtatáskor. A `$bin` a Release-ben fordított `CloudScope.CommandChecks.dll` elérési útja. A kimenethez új fájlnevet kell megadni.

```powershell
$survey = 'D:/SLAM_PRJ_002'
$adaptive = 'artifacts/AdaptiveGnss_20261215/57_002_adaptive.csv'
$dense = 'artifacts/GnssCourseStudy/57_refit_course.csv'
$stops = 'artifacts/FactoryReplay/dense57/stationary_imu.csv'
dotnet $bin --stonex-motion-height $survey $adaptive $dense $stops $outputCsv
```

A sűrű ág nélküli kontrollhoz (`MotionSingle`) a `$dense` helyén is a `$adaptive` pályát adtuk meg. A két azonos pálya között a vízszintes korrekció nulla. A teljes nyers feldolgozás parancsa `STONEXSLAM <felvétel> <új kimenet> 0 0 MotionGnss`. Az alapértelmezett mód változatlan.

### Adaptív vízszintes pályafúzió (2026-12-15)

A `FusionGnss` a `MotionGnss` magasságbecslését és az adaptív pálya orientációit használja. Két külön döntést hoz az [RMC-pozíciók alapján](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexHorizontalFusion.cs). Először a teljes felvételre közös vízszintes súlyt választ. Ezután hosszú pályán ellenőrzi a vízszintes távolságok arányát. A mód választható, az alapbeállítás változatlan.

**A sűrű pálya súlya.** A két becslést közös kulcspózokban mereven illesztjük, majd a korábbi térbeli simítást alkalmazzuk a helyzetkülönbségekre. Az első pozíció rögzített. A program a sűrű ág részesedését 0 és 100% között, 10 százalékpontos lépésekkel vizsgálja. A 0% az adaptív pálya vízszintes helyzetét hagyja meg, az 50% a korábbi keverést adja.

- A vevő és a pályák vízszintes pozícióit azonos időpontokban, 30 másodperces ablakokban átlagoljuk. Ablakonként legalább 15 érvényes RMC-pozíció kell.
- A perceket sorszámuk szerint körforgásban három csoportba osztjuk. Mindegyiket egyszer kihagyjuk a vízszintes eltolás és elfordulás becsléséből. Az illesztéshez legalább hat, a kiértékeléshez legalább két ablak szükséges, összesen legalább kilenc. A tájékozást minden súlynál és csoportnál újraszámoljuk öt robusztus iterációval.
- A kihagyott ablakokon a méterben mért vízszintes eltérésből számolt `sqrt(1 + r²) − 1` átlagát vizsgáljuk. A három csoport legjobb súlyának mediánját akkor alkalmazzuk, ha az 50%-os keveréshez képest legalább két csoportban 0,005-nél nagyobb a veszteség csökkenése. Ez döntési küszöb, nem a GNSS mérési pontossága. Gyenge lefedés vagy geometria esetén a `MotionGnss` eredménye marad meg.
- Ugyanezek az RMC-mérések korábban az irányszög-becslésben is szerepelhettek. A kihagyás csak a vízszintes tájékozásra vonatkozik. A súly kiválasztásához használt GNSS-hibák önmagukban nem igazolják a pontosságjavulást.

**Vízszintes távolságkorrekció.** A kiválasztott súllyal a helyi pályán megkeressük a két legtávolabbi ablak közötti távolságot. Az ennek legalább felét elérő húrokon a GNSS-távolság és a helyi távolság hányadosának mediánja adja a szorzót. A korrekció az első póztól vett vízszintes elmozdulásokra hat. A lézeres távolságmérések és a magassági növekmények változatlanok.

A kísérleti korlát 24–1024 ablak, legalább 2 km kiterjedés és legalább 12 hosszú húr. A korrekció abszolút értéke legfeljebb 1000 ppm. Egy-egy perccsoportot kihagyva a becslésnek mindhárom esetben a teljes korrekció abszolút értékének felénél kisebb eltéréssel kell megismétlődnie. A húrok közös végpontjaik miatt korreláltak. A próba a vízszintes pályára vonatkozik, a műszer távmérőjének kalibrációjára nem ad következtetést.

**SN57/002.** A 76 GNSS-ablak kiterjedése 2787,66 m volt. A 896 hosszú húr mediánja −335,7 ppm korrekciót adott, ez kilométerenként 33,6 cm rövidítés. A perccsoportokat egyenként kihagyva −355,3, −365,1 és −305,2 ppm adódott. A sűrű ág súlya 50% maradt. A csak súlyozást használó kontroll pályája bájtra megegyezik a `MotionGnss` pályájával, így ezen a meneten **a távolságkorrekció adta a javulást**.

A kísérlet előtt ismertük a korábbi tárcsahibákat, és ezekből is láttuk a közös távolságeltérés lehetőségét. A fejlesztés során az SN57/002-n előzetes becsléseket is összevetettünk a tárcsaeredményekkel. A program sem a súlyhoz, sem a távolságkorrekcióhoz nem olvas tárcsakoordinátákat, gyári pályát vagy gyári pontfelhőt. Az új eredmény az ismert felvétel kísérleti eredménye. A távolságkorrekciót másik, legalább 2 km kiterjedésű felvételen még ellenőrizni kell.

**Visszamérés.** A tárcsaközépeket a mentett, időbélyeges nyers lézerpontokból kerestük meg újra. A gyári pálya az ellenőrzés keresési ablakaihoz kellett. Minden tárcsát egyszer kihagytunk a többi alapján végzett, rögzített léptékű merev 3D EOV-illesztésből. Az értékelés nem illesztett további méretarányt. A táblázatban az RMS-értékek méterben szerepelnek.

| Felvétel | Tárcsák | RMC-ablak | Sűrű ág súlya | Vízszintes, Motion → Fusion | Magassági, Motion → Fusion | Térbeli, Motion → Fusion |
|---|---:|---:|---:|---:|---:|---:|
| SN56/002 | 7 | 14 | 0% | 0,326 → 0,118 | 0,099 → 0,138 | 0,340 → 0,181 |
| SN56/003 | 5 | 16 | 0% | 0,253 → 0,211 | 0,017 → 0,015 | 0,253 → 0,212 |
| SN56/004 | 6 | 11 | 50% | 0,362 → 0,362 | 0,367 → 0,367 | 0,515 → 0,515 |
| SN57/002 | 6 | 76 | 50% | 0,608 → 0,337 | 0,243 → 0,240 | 0,655 → 0,413 |
| Összesen | 24 | | | 0,412 → 0,273 | 0,227 → 0,232 | 0,470 → 0,358 |

Az összesített RMS-t a 24 kihagyott pont hibáiból számoltuk. A vízszintes RMS 33,7%-kal, a térbeli 23,8%-kal csökkent, a magassági 2,1%-kal nőtt. Az új módban 21 pont térbeli hibája 0,50 m alatti, korábban 15 ilyen pont volt. A legnagyobb hiba változatlanul 1,027 m az SN56/004 28-as tárcsáján. Ezen a felvételen a gyári pálya 0,458 m térbeli RMS-e kedvezőbb.

Az SN56 három felvételén a távolságkorrekció kimaradt. A 002-n és a 003-on a javulás a vízszintes súlyválasztásból származik. A 002-n a magassági RMS 39 mm-rel nőtt. A 003-on a pontok közel egy egyenesre esnek. A 004-en a gyári 26-os találat ismétlési próbája sikertelen volt, így ezt a pontot mindegyik eredményből kihagytuk. Az RMS-től külön kezelt 27-es tárcsa térbeli hibája a három SN56-felvételen rendre 0,379 → 0,098 m, 0,460 → 0,453 m és 0,278 → 0,278 m. A táblázatot és a külön kontrollpontok hibáit a középpontokból SVD-alapú merev illesztéssel ellenőriztük.

Az SN57/002-n a térbeli RMS 36,9%-kal, a vízszintes 44,6%-kal csökkent. A 49, 3, 19, 27, 31 és 45 azonosítójú tárcsák térbeli hibája rendre 0,314, 0,267, 0,596, 0,304, 0,472 és 0,430 m. A 19-es tárcsa hibája 0,428-ról 0,596 m-re nőtt. A függőleges lépésekre a program nem alkalmazza a vízszintes szorzót. A magassági RMS a tárcsaközéppontok újramérése és a teljes 3D tájékozás miatt ettől még változhat.

Az SN57/002-n a két tárcsát egyszerre kihagyó kiegészítő próbában 15 párból 14 javult. A 30 térbeli eltérés RMS-e 0,955-ről 0,791 m-re csökkent. A 49-es és a 3-as tárcsa együttes kihagyásakor a fennmaradó négy pontból számított tájékozással a két hiba 2,837 és 2,323 m. A 0,50 m-es cél az egyenkénti kihagyásos RMS-re teljesült. A mérésből nem következik ekkora önálló abszolút GNSS-pontosság.

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/fusion_gnss_summary.csv) · [Tárcsaközéppontok és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/fusion_gnss_targets.csv) · [Tárcsapárok kihagyása](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_fusion_pairs.csv)

**Megismétlés.** A négy teljes felvétel mentett adaptív és sűrű LiDAR-pályáiból indultunk. Az IMU- és RMC-adatokat újra feldolgoztuk. A teljes nyers LiDAR-regisztrációt nem futtattuk újra. A második futtatás mind a négy meneten bájtra azonos pályát adott. A fenti `MotionGnss` példa bemeneteivel és két új fájlnévvel a teljes korrekció és a csak súlyozást használó kontroll így indítható.

```powershell
dotnet $bin --stonex-horizontal-fusion $survey $adaptive $dense $stops $outputCsv
dotnet $bin --stonex-horizontal-fusion $survey $adaptive $dense $stops $weightOnlyCsv --weight-only
```

A teljes nyers feldolgozás parancsa `STONEXSLAM <felvétel> <új kimenet> 0 0 FusionGnss`. A jelentés kiírja az RMC-ablakok számát, a sűrű ág vízszintes súlyát és a korrekciót ppm-ben.

### Szakaszonkénti vízszintes pályafúzió (2026-12-15)

A `LocalFusionGnss` az SN57/002 hat tárcsáján **0,277 m térbeli RMS-t** adott. Az egyenként kihagyott tárcsákon a 0,30 m-es cél teljesült. A hat tárcsából öt hibája 0,30 m alatti. A legnagyobb eltérés a 19-es ponton 0,440 m. A térbeli hiba mind a hat ponton csökkent.

| SN57/002 változat | Vízszintes RMS (m) | Magassági RMS (m) | Térbeli RMS (m) |
|---|---:|---:|---:|
| FusionGnss, teljes menetre közös súly | 0,337 | 0,240 | 0,413 |
| LocalHorizontal, helyi vízszintes súlyok, 15 s-os magassági simítás | 0,224 | 0,240 | 0,329 |
| LocalFusionGnss, helyi vízszintes súlyok, 4,8 s-os magassági simítás | 0,224 | 0,163 | 0,277 |

A vízszintes súlyozás önmagában 0,085 m-rel csökkentette a térbeli RMS-t. A rövidebb magassági szűrés további 0,051 m javulást adott. A két időérték a Gauss-szűrő szórása. A szűrőt mindkét oldalon négy szórásig számoljuk.

**Eljárás.** A [helyi becslés](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexLocalFusion.cs) a `FusionGnss` teljes menetre meghatározott súlyából és vízszintes méretarányából indul ki. Az SN57/002-n ez 50% és −335,7 ppm. A helyi korrekcióhoz nem illesztünk újabb méretarányt.

1. Az adaptív pálya közel 10 m-enként felvett kulcspózainál az 50 m szórással simított érintő adja a menetirányt. Erre merőlegesen külön számoljuk az oldalirányú súlyt. Ha az érintő iránya bizonytalan, a helyi súly a teljes menetre számított értéken marad.
2. A 30 másodperces ablakokra átlagolt RMC-pozíciókat mereven illesztjük a vízszintes pályához. Az illesztési maradékból és a két pálya különbségéből levonjuk a 180 s szórással simított trendet. Mindkét jelet felbontjuk menetirányú és oldalirányú összetevőkre.
3. Irányonként 90 s szórással átlagoljuk a két jel súlyozott szorzatát és a pályakülönbség súlyozott négyzetét. Az előbbit elosztjuk az utóbbi 0,125 m²-rel növelt értékével. A nagy GNSS-maradékok kisebb súlyt kapnak. Így a súlyváltozás kevésbé érzékeny a zajra, ha a két pálya közel azonos. A sűrű ág részesedése 0 és 100% között marad.
4. A súlyokat megtett út szerint interpoláljuk. A két pálya középértéktől megtisztított eltéréséből számolt helyi korrekciót 50 m szórással simítjuk, majd az első értéket kivonjuk. Álló helyzetben nincs további eltolódás. A pálya orientációit megtartjuk.
5. Legalább 18 egymást követő félperces RMC-ablak szükséges. A helyi korrekciót elvetjük, ha a változása két szomszédos kulcspóz között eléri a lépés 1%-át. Ha kimarad a helyi becslés, a `FusionGnss` teljes menetre számolt eredménye és 15 s-os magassági szűrője marad érvényben. Elfogadott helyi korrekciónál a [magasságbecslés](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexMotionHeight.cs) egy megállási IMU-blokk hosszával, 4,8 s szórással is követi a függőleges változását. Ha ez az IMU-ellenőrzés sikertelen, a program újra megpróbálja a 15 s-os szűrést.

Az SN57/002-n 76 RMC-ablakkal és 463 kulcspózzal a sűrű pálya részesedése menetirányban 6,8–70,2%, oldalirányban 11,5–100,0% között változott. A súlyokat és a helyi korrekciót a nyers feldolgozás `local_weights.csv` fájlba írja. Az utolsó három oszlop a globális keveréshez hozzáadott eltolást tartalmazza a helyi térképrendszerben, a közös vízszintes méretarány alkalmazása előtt.

**Négy felvétel.** Az RMS-ek méterben szerepelnek. Ugyanazokat a tárcsákat hagytuk ki egyenként a rögzített léptékű merev 3D EOV-illesztésből, mint az előző vizsgálatban.

| Felvétel | Tárcsák | RMC-ablak | Vízszintes, Fusion → Local | Magassági, Fusion → Local | Térbeli, Fusion → Local |
|---|---:|---:|---:|---:|---:|
| SN56/002 | 7 | 14 | 0,118 → 0,118 | 0,138 → 0,138 | 0,181 → 0,181 |
| SN56/003 | 5 | 16 | 0,211 → 0,211 | 0,015 → 0,015 | 0,212 → 0,212 |
| SN56/004 | 6 | 11 | 0,362 → 0,362 | 0,367 → 0,367 | 0,515 → 0,515 |
| SN57/002 | 6 | 76 | 0,337 → 0,224 | 0,240 → 0,163 | 0,413 → 0,277 |
| Összesen | 24 | | 0,273 → 0,242 | 0,232 → 0,214 | 0,358 → 0,323 |

A 24 egyenként kihagyott pont térbeli RMS-e 9,6%-kal csökkent. A 0,30 m-nél kisebb térbeli hibák száma 15-ről 19-re nőtt.

Az SN56 három rövidebb felvételén a helyi becsléshez kevés volt az ablak. Mindhárom pálya bájtra azonos a `FusionGnss` pályájával, így ezek a futások a visszaállást ellenőrzik. Az új helyi eljárás hatása egyedül az SN57/002-n mérhető. Az SN56/004-en továbbra is kimarad a gyári ellenőrzésben bizonytalan 26-os találat. Az SN56 külön ellenőrző 27-es tárcsái nincsenek benne az összesítésben.

**Érzékenység és korlátok.** A pályabecslés csak a két saját odometriai pályát, a kalibrációt és az IMU-, illetve GNSS-megfigyeléseket használja. A gyári pálya az ellenőrzés időablakainak kijelöléséhez kell. A bemért tárcsák nem vesznek részt a pálya vagy a súlyok kiszámításában. A szűrési lehetőségeket az ismert SN57/002 felvételen, előzetes tárcsaeredményeket is összevetve választottuk ki. A paraméterek általánosíthatóságát másik hosszú felvételen kell ellenőrizni.

Az SN57/002-n két tárcsát egyszerre kihagyva mind a 15 pár térbeli RMS-e csökkent. A 30 kihagyott eltérés RMS-e 0,791-ről 0,518 m-re javult. A 49-es és a 3-as tárcsa együttes kihagyásakor a többi négy tárcsából visszaszámított két hiba 1,821 és 1,516 m. Az egyenkénti kihagyással mért 0,277 m a pálya alakját jellemzi az öt másik tárcsával végzett tájékozás után. Az önálló abszolút GNSS-pontosságot ez a próba nem méri.

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/local_fusion_gnss_summary.csv) · [Tárcsaközéppontok és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/local_fusion_gnss_targets.csv) · [Mind a 15 kihagyott tárcsapár](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_local_fusion_pairs.csv)

**Megismétlés.** A négy teljes felvétel mentett adaptív és sűrű pályájával, a nyers IMU- és RMC-adatokkal futtattuk az új becslést. A teljes nyers LiDAR-regisztrációt nem ismételtük meg. Az időbélyeges nyers lézerpontokból újra megkerestük a tárcsaközéppontokat, és az eredményeket külön SVD-alapú merev illesztéssel ellenőriztük. A második futtatás bájtra azonos pályákat és az SN57/002-n azonos helyi súlyokat adott.

A `MotionGnss` példánál megadott bemenetekkel és új kimeneti fájlnevekkel a teljes változat és a kizárólag helyi vízszintes korrekciót használó kontroll így indítható.

```powershell
dotnet $bin --stonex-local-fusion $survey $adaptive $dense $stops $outputCsv
dotnet $bin --stonex-local-fusion $survey $adaptive $dense $stops $horizontalOnlyCsv --horizontal-only
```

A mentett pályás futásnál a helyi súlyok fájlneve a kimeneti fájlnévhez fűzött `.weights.csv`. A teljes nyers feldolgozás parancsa `STONEXSLAM <felvétel> <új kimenet> 0 0 LocalFusionGnss`. A mód kísérleti, az alapbeállítás változatlan.

### Helyi helyzet- és orientációkorrekció (2026-12-15)

A `PoseFusionGnss` az SN57/002 hat jeltárcsáján **0,1954 m térbeli RMS-t** adott, 4,6 mm-rel a 0,20 m-es kísérleti cél alatt. A `LocalFusionGnss` eredményéhez képest a vízszintes RMS 18,6%-kal, a magassági 57,5%-kal, a térbeli 29,6%-kal csökkent.

| SN57/002 változat | Vízszintes RMS (m) | Magassági RMS (m) | Térbeli RMS (m) |
|---|---:|---:|---:|
| LocalFusionGnss | 0,2245 | 0,1630 | 0,2774 |
| PosePositionsOnly, az új helyzetek a korábbi orientációkkal | 0,1829 | 0,0718 | 0,1964 |
| PoseFusionGnss, helyzet és orientáció együtt | 0,1827 | 0,0693 | 0,1954 |

A helyzetek módosítása önmagában 81,0 mm-rel csökkentette a térbeli RMS-t. Az orientációk alkalmazása azonos helyzetek mellett további 1,1 mm javulást adott. A 19-es ponton az orientációk külön hatása kedvezőtlen volt (0,3391 → 0,3429 m). A teljes változat mind a hat tárcsán javult a korábbi módhoz képest.

| Tárcsa | LocalFusionGnss térbeli hiba (m) | PoseFusionGnss térbeli hiba (m) |
|---|---:|---:|
| 49 | 0,1937 | 0,0784 |
| 3 | 0,2073 | 0,1802 |
| 19 | 0,4396 | 0,3429 |
| 27 | 0,2478 | 0,1914 |
| 31 | 0,2146 | 0,1177 |
| 45 | 0,2839 | 0,1496 |

**Eljárás.** A [helyi merev illesztés](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexPoseRefinement.cs) a `LocalFusionGnss` után, a pontfelhő előállítása előtt fut. A két saját LiDAR-pálya helyi alakjából közös eltolást és elfordulást becsül. A korábban meghatározott vízszintes GNSS-méretarány érvényben marad, az új illesztés nem becsül további léptéket.

1. Az adaptív és a sűrű pálya azonos időponthoz tartozó kulcspózait külön-külön illesztjük a fuzionált pálya megfelelő pontjaihoz. A közel 10 m-enként vett kulcspózok körül a megtett út szerinti Gauss-súly szórása 200 m, a számítás határa mindkét oldalon 800 m. Egyenes szakaszokon a menetirány körüli elfordulást három egymásra merőleges, egy kulcspóztávolság hosszú segédvektor stabilizálja.
2. A két illesztésből kapott középpont-eltolást átlagoljuk. A kezdőpont eltolásának levonása után a menetirányú és függőleges részt tartjuk meg. Az oldalirányú helyzetet a korábbi helyi fúzió határozza meg. Az orientációhoz az adaptív illesztés elfordulását használjuk, mert az eredeti orientációk ebből az ágból származnak.
3. Az eltolásokat és a forgásvektorokat 20 m szórással simítjuk, majd a megtett út szerint interpoláljuk. A forgást térképrendszerben alkalmazzuk az eredeti orientációra. Az első pozíció rögzített, állás közben a korrekció állandó.
4. Sikertelen illesztésnél, legalább 1 m eltolásnál, 0,05 radiánt elérő elfordulásnál vagy a kulcspóztávolság 1%-át elérő lépésenkénti eltolásváltozásnál kimarad az új korrekció. Ugyanez történik, ha a megállási gravitációvektorok irányszórása nő vagy nem mérhető. Az SN57/002-n a legnagyobb további eltolás 0,558 m, az elfordulás 0,249° volt. Az álló függőlegesek RMS-eltérése 2,577-ről 2,449 mrad-ra csökkent.

**A négy felvétel visszamérése.** Minden tárcsát egyenként kihagytunk a többi alapján végzett, rögzített léptékű merev 3D EOV-illesztésből. A táblázat RMS-értékei méterben szerepelnek.

| Felvétel | Tárcsák | Vízszintes, Local → Pose | Magassági, Local → Pose | Térbeli, Local → Pose |
|---|---:|---:|---:|---:|
| SN56/002 | 7 | 0,118 → 0,118 | 0,138 → 0,138 | 0,181 → 0,181 |
| SN56/003 | 5 | 0,211 → 0,211 | 0,015 → 0,015 | 0,212 → 0,212 |
| SN56/004 | 6 | 0,362 → 0,362 | 0,367 → 0,367 | 0,515 → 0,515 |
| SN57/002 | 6 | 0,224 → 0,183 | 0,163 → 0,069 | 0,277 → 0,195 |
| Összesen | 24 | 0,242 → 0,233 | 0,214 → 0,201 | 0,323 → 0,308 |

Az SN56 három rövidebb menetén a helyi fúzióhoz szükséges 18 folyamatos RMC-ablak hiányzott. A program megtartotta a korábbi pályákat, amit bájtonkénti összehasonlítással is ellenőriztünk. A külön félretett 27-es tárcsa térbeli hibája rendre 0,098, 0,453 és 0,278 m. Ezek a 24 pont összesítésében nem szerepelnek. Az SN56/004 26-os találata a gyári ismétlési próbán továbbra is kiesett.

**Érzékenység.** Ugyanazon az SN57/002 pályán a nyers pásztázások páros és páratlan sorszámú feléből külön megkerestük mind a hat tárcsát. A térbeli RMS 0,1992 és 0,1936 m. Ez a középpontkeresés érzékenységét vizsgálja. A két mérés ugyanazt a már elkészült pályát használja.

Két tárcsát egyszerre kihagyva mind a 15 pár térbeli RMS-e csökkent. A 30 előrejelzés RMS-e 0,5180-ról 0,2677 m-re javult. A 49-es és a 3-as tárcsa együttes kihagyásakor a két hiba 0,689 és 0,563 m. A 0,20 m-es cél az eredeti egyenkénti kihagyásos próbán teljesült. Az önálló abszolút GNSS-pontosságot ez a mérés nem igazolja.

A pályabecsléshez nem használtunk bemért jeltárcsákat vagy gyári pályát. Az ellenőrzés időablakait a gyári adatokból vettük. Az illesztési változatok és a simítási távolságok kiválasztásakor az SN57/002 előzetes tárcsaeredményeit is összevetettük. A javulást ezért másik hosszú felvételen még ellenőrizni kell.

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/pose_fusion_gnss_summary.csv) · [Tárcsaközéppontok és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/pose_fusion_gnss_targets.csv) · [Mind a 15 kihagyott tárcsapár](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_pose_fusion_pairs.csv)

**Megismétlés.** A mentett teljes adaptív és sűrű pályákból, a megállási blokkokból és a nyers IMU- és RMC-adatokból indultunk. A teljes nyers LiDAR-regisztrációt nem futtattuk újra. Az új helyzetekkel és orientációkkal a nyers lézerpontokból újramértük a tárcsaközéppontokat, az eltéréseket külön SVD-illesztéssel ellenőriztük. A második futtatás mind a négy meneten bájtra azonos pályát adott.

A `MotionGnss` példánál megadott bemenetekkel és új kimeneti fájlnevekkel a teljes korrekció és a változatlan orientációjú kontroll így indítható.

```powershell
dotnet $bin --stonex-pose-fusion $survey $adaptive $dense $stops $outputCsv
dotnet $bin --stonex-pose-fusion $survey $adaptive $dense $stops $positionsOnlyCsv --positions-only
```

A [tárcsaellenőrző](../scripts/check_stonex_surveyed_targets.py) `--scan-parity 0` és `--scan-parity 1` kapcsolójával a nullától számozott nyers pásztázások páros és páratlan része külön értékelhető. A teljes nyers feldolgozás parancsa `STONEXSLAM <felvétel> <új kimenet> 0 0 PoseFusionGnss`. A mód kísérleti, az alapbeállítás változatlan.

### Oldalirányú mozgáskorlátozás kanyarokban (2026-12-15)

A `LateralGnss` az SN57/002 hat tárcsáján **0,14777 m térbeli RMS-t** adott. Az egyenkénti kihagyásos eredmény 2,23 mm-rel maradt a 0,15 m-es cél alatt. A `PoseFusionGnss` eredményéhez képest a térbeli RMS 24,4%-kal, a vízszintes 28,4%-kal, a magassági 0,9%-kal csökkent.

| SN57/002 változat | Vízszintes RMS (m) | Magassági RMS (m) | Térbeli RMS (m) |
|---|---:|---:|---:|
| PoseFusionGnss | 0,18266 | 0,06934 | 0,19538 |
| LateralPositionsOnly, korrigált helyzetek, korábbi orientációk | 0,13030 | 0,06875 | 0,14732 |
| LateralGnss, helyzet és irányszög együtt | 0,13082 | 0,06871 | 0,14777 |

A térbeli javulást a helyzetkorrekció adta. Az új irányszögekkel 0,45 mm-rel nagyobb lett a térbeli RMS, mint a csak helyzetet változtató kontrollban. Az irányszögek módosítása a kinematikai összhangot javítja. A magasságot a program közvetlenül nem módosítja. Az új tárcsaközéppontok és a merev 3D tájékozás miatt a kiértékelt magassági hiba változhat.

| Tárcsa | PoseFusionGnss térbeli hiba (m) | LateralGnss térbeli hiba (m) |
|---|---:|---:|
| 49 | 0,0784 | 0,0587 |
| 3 | 0,1802 | 0,1004 |
| 19 | 0,3429 | 0,2759 |
| 27 | 0,1914 | 0,1892 |
| 31 | 0,1177 | 0,0623 |
| 45 | 0,1496 | 0,0412 |

**Eljárás.** A [járműmozgás modellje](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexLateralConstraint.cs) a `PoseFusionGnss` pályájából indul ki. A szenzor kanyarban a jármű elfordulása miatt is elmozdul oldalra. A teljes megfigyelt oldalmozgás egyszerű visszavonása az előzetes próbában rontott.

1. Az egymást követő pózok között a félidőre interpolált orientációval testkoordinátákba forgatjuk az elmozdulást. Az összegzett menetirány és a megállási gyorsulások határozzák meg a jármű tengelyeit. Ha az összegzett testkoordinátás elmozdulás hossza nem haladja meg az út 90%-át, a program elveti a modellt.
2. Az oldalirányú elmozdulást a hosszirányú lépéssel, az irányszög és a hossztengely körüli dőlés változásával, valamint a hosszirányú lépés és az oldaldőlés szinuszának szorzatával magyarázzuk. Egy másodperc szórású simítást és nyolc robusztus illesztési iterációt használunk. A becsléshez legalább 100, előre 1 m/s-nál gyorsabb minta kell. Az SN57/002 elfordulási és dőlési együtthatói 3,257 m és −0,935 m. Ezek a mozgásból becsült együtthatók, fizikai szerelési méretként nem igazoltak.
3. A megmaradó oldalmozgást a helyi vízszintes rendszerben összegezzük. A körülbelül 10 m-enkénti kulcspózokon levonjuk a 200 m szórású trendet, majd a maradékot 10 m szórással simítjuk. A kezdőpont rögzített, állás közben a megtett út szerinti korrekció nem változik.
4. A [GNSS-illesztés](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexHorizontalFusion.cs) a −1, −0,5, 0, +0,5 és +1 szorzókat vizsgálja a három, teljes percekből képzett csoporton. A maradék származhat helyzeti vagy irányszöghibából, ezért az előjelet is az RMC-pozíciók alapján választjuk. Legalább két csoportban 0,005-nél nagyobb javulás kell a korábban definiált robusztus veszteségben. Az SN57/002-n +1 lett a szorzó, a legnagyobb eltolás 0,207 m volt.
5. Az irányszög-korrekciókat a kulcspózok között tridiagonális legkisebb négyzetes feladatból számoljuk. A hosszirányú lépésre az átlagos szögkorrekció, a forgási tagra a szögkorrekció különbsége hat. A szakaszonkénti oldalirányú bizonytalanság 2 cm, az irányszög előzetes szórása 3 mrad, változásáé 1 mrad. A legnagyobb mért irányszög-korrekció 5,00 mrad volt.
6. Az eltolásnak 0,5 m, a szögkorrekciónak 0,02 rad alatt kell maradnia. A program újraszámolja a modell oldalirányú maradékát az eredeti együtthatókkal. Az RMS-nek a teljes pályán és a legalább 0,1 rad irányváltozású szakaszokon is több mint 5%-kal kell csökkennie. Legalább három ilyen szakasz szükséges. Sikertelen ellenőrzéskor minden helyzet és orientáció változatlan marad.

Az SN57/002-n a szakaszonként összegzett oldalirányú modellmaradék RMS-e 21,78-ról 19,21 mm-re, a 88 kanyarodó szakaszon 26,16-ról 22,54 mm-re csökkent. Ezek belső mozgásellenőrzési értékek. A jeltárcsákon mért hibák külön szerepelnek.

**Négy felvétel.** Az RMS-ek méterben szerepelnek. Minden tárcsát egyszer kihagytunk a többivel végzett, rögzített léptékű merev 3D EOV-illesztésből.

| Felvétel | Tárcsák | Vízszintes, Pose → Lateral | Magassági, Pose → Lateral | Térbeli, Pose → Lateral |
|---|---:|---:|---:|---:|
| SN56/002 | 7 | 0,1178 → 0,1178 | 0,1379 → 0,1379 | 0,1813 → 0,1813 |
| SN56/003 | 5 | 0,2115 → 0,2115 | 0,0146 → 0,0146 | 0,2120 → 0,2120 |
| SN56/004 | 6 | 0,3621 → 0,3621 | 0,3669 → 0,3669 | 0,5155 → 0,5155 |
| SN57/002 | 6 | 0,1827 → 0,1308 | 0,0693 → 0,0687 | 0,1954 → 0,1478 |
| Összesen | 24 | 0,2334 → 0,2245 | 0,2011 → 0,2011 | 0,3081 → 0,3014 |

Az SN56 három felvételén az új korrekció nem kapott elegendő támogatást a GNSS-ellenőrzésben. A pályák bájtra azonosak a `PoseFusionGnss` pályáival. A 27-es kiegészítő tárcsa térbeli hibája rendre 0,098, 0,453 és 0,278 m. Ezeket a pontokat kihagytuk az összesítésből. Az SN56/004 26-os találata a gyári ellenőrzésben továbbra sem ismétlődött meg.

**Érzékenység és korlátok.** Az SN57/002 páros és páratlan nyers pásztázásaiból külön újramértük mind a hat tárcsát. A térbeli RMS 0,14993 és 0,14691 m lett. A páros eredmény mindössze 0,07 mm-rel van a küszöb alatt. A két részhalmaz ugyanarra a pályára támaszkodik, így ebből csak a középpontkeresés érzékenységére lehet következtetni.

Két tárcsát egyszerre kihagyva a 15 párból 14 javult. A 49-es és a 27-es tárcsa együttes kihagyásakor a pár RMS-e 0,1401-ről 0,1486 m-re nőtt. A 30 térbeli eltérés RMS-e 0,26775-ről 0,21587 m-re csökkent. A 49-es és a 3-as tárcsa együttes kihagyásakor a két hiba 0,616 és 0,453 m. A 0,15 m-es cél az eredeti, egyenkénti kihagyásos próbán teljesült. A mérésből nem következik ekkora önálló abszolút GNSS-pontosság.

A program a pályabecsléshez nem kapott bemért tárcsakoordinátákat vagy gyári pályát. A gyári adatok az ellenőrzés keresési ablakaihoz kellettek. A mozgásmodelleket és simítási változatokat a már ismert SN57/002 előzetes tárcsaeredményei alapján is összehasonlítottuk. A javulást másik hosszú, kanyarokat tartalmazó felvételen még igazolni kell.

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/lateral_gnss_summary.csv) · [Tárcsaközéppontok és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/lateral_gnss_targets.csv) · [Kihagyott tárcsapárok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_lateral_pairs.csv)

**Megismétlés.** A négy teljes felvétel mentett adaptív és sűrű pályáit, megállási blokkjait, nyers IMU- és RMC-adatait használtuk. A teljes nyers LiDAR-regisztrációt nem ismételtük meg. Az új pózokkal a nyers lézerpontokból újramértük a tárcsákat. A középpontok hibáit külön SVD-illesztéssel ellenőriztük. A második futtatás mind a négy meneten bájtra azonos pályát adott.

A `MotionGnss` példánál megadott bemenetekkel és új kimeneti fájlnévvel a mentett pályás mérés így indítható.

```powershell
dotnet $bin --stonex-lateral $survey $adaptive $dense $stops $outputCsv
```

A `LateralPositionsOnly` kontrollhoz az új pálya helyzeteit párosítottuk a `PoseFusionGnss` azonos időpontú orientációival. A teljes nyers feldolgozás parancsa `STONEXSLAM <felvétel> <új kimenet> 0 0 LateralGnss`. A mód kísérleti, az alapbeállítás változatlan.

## Helyi LiDAR-térképek újraillesztése (2026-12-15)

A kísérleti `SubmapGnss` az SN57/002 hat jeltárcsáján **0,09828 m térbeli RMS-t** ért el. Ez 1,72 mm-rel van a 10 cm-es cél alatt. A `LateralGnss` eredményéhez képest a vízszintes RMS 42,6%-kal, a magassági 7,7%-kal, a térbeli 33,5%-kal csökkent.

A pályabecslés csak a saját pályát, az időbélyeges LiDAR-pontokat és az álló helyzetben mért gyorsulásokat kapta meg. A bemért koordinátákat az utólagos ellenőrzésben használtuk, a gyári pályát és a gyári kivágatokat a keresési ablakok meghatározásához. Minden tárcsát újra megkerestünk a korrigált pályával vetített nyers pontokban. A térbeli hibát az adott tárcsa kihagyásával, a többi középpontra illesztett merev, egységnyi méretarányú EOV-transzformáció után számítottuk. Ez a felvétel belső geometriáját ellenőrzi. Az önálló abszolút GNSS-pontosságra ebből nem lehet következtetni.

### Eredmények a közös tárcsákon

Az értékek méterben szerepelnek. A nyíl a `LateralGnss` és a `SubmapGnss` közötti változást mutatja. Az összesítés a 24 hiba négyzetes közepéből készült.

| Felvétel | Db | Vízszintes RMS | Magassági RMS | Térbeli RMS |
|---|---:|---:|---:|---:|
| SN56/002 | 7 | 0,11777 → 0,11777 | 0,13787 → 0,13787 | 0,18132 → 0,18132 |
| SN56/003 | 5 | 0,21149 → 0,21149 | 0,01461 → 0,01461 | 0,21199 → 0,21199 |
| SN56/004 | 6 | 0,36206 → 0,35271 | 0,36690 → 0,33925 | 0,51546 → 0,48938 |
| SN57/002 | 6 | 0,13082 → 0,07510 | 0,06871 → 0,06340 | 0,14777 → 0,09828 |
| Együtt | 24 | 0,22453 → 0,21418 | 0,20105 → 0,18806 | 0,30139 → 0,28503 |

Az SN56/004 gyenge 26-os jelöltje a gyári adatokon nem volt megismételhető. A korábbi méréssel azonos hat tárcsát vettük figyelembe. Az SN56 külön ellenőrzött 27-es tárcsája egyik RMS-ben sem szerepel. Az SN56/002 és /003 külön hibája változatlanul 0,098 és 0,453 m. Az SN56/004-en az új pálya két részmérésében a középpontok 32,84 mm-re kerültek egymástól, a korábbi 28,78 mm helyett. A 30 mm-es határ miatt itt nincs érvényes új mérés (`nan`).

| SN57/002 tárcsa | Korábbi térbeli hiba (m) | Új térbeli hiba (m) |
|---|---:|---:|
| 49 | 0,05870 | 0,03072 |
| 3 | 0,10042 | 0,08134 |
| 19 | 0,27587 | 0,13219 |
| 27 | 0,18923 | 0,15487 |
| 31 | 0,06228 | 0,06392 |
| 45 | 0,04115 | 0,06967 |

A legtöbbet a 19-es javult. A 31-es és a 45-ös hibája nőtt. Négy tárcsa került 10 cm alá. Ha az új helyzetekhez megtartjuk a korábbi orientációkat (`SubmapPositionsOnly`), a térbeli RMS 0,09865 m. A javulás nagy része tehát már a helyzetváltozásban látszik.

**Érzékenység.** Ugyanazon a pályán, csak páros vagy csak páratlan pásztázásokból újramérve a középpontokat az RMS 0,09998 és 0,09782 m. A különbség összemérhető a cél alatti tartalékkal. Két tárcsa együttes kihagyásakor a 15 lehetséges párból 12 javult, a 30 előrejelzés RMS-e 0,21587-ről 0,14210 m-re csökkent. A 19-es és 27-es páros hibája 0,20809-ről 0,14449 m-re csökkent. A legrosszabb a 49-es és a 3-as együtt, 0,29884 m RMS-sel. A szigorúbb próbán a 10 cm-es cél még nem teljesült. A változatokat az ismert SN57/002 előzetes tárcsaeredményei alapján is összehasonlítottuk, ezért másik hosszú felvételen is szükség van ellenőrzésre.

### Működés és elfogadás

1. A [helyi térképek](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexSubmaps.cs) a megtett út mentén nagyjából 6 méterenként készülnek. A motor 100 ms-onként legfeljebb 5000 egyenletesen kiválasztott visszaverődést vetít a mérés időpontjára interpolált pózzal. A távolsághatár 1–40 m. A 0,5 és 1 m élű cellákban több pásztázásból síkot becsül, majd a négy előző térkép azonos celláival keres párokat. A két felület középpontjának közös normálisra vetített különbsége adja az előjeles hibát.
2. A [kiegyenlítés](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexSubmapSolver.cs) a rögzített síkpárokon háromszor újrasúlyozott, sávos egyenletrendszert old meg, térképenként három eltolással és három kis forgással. A vízszintes síknormális-összetevőkből megállapítja, hogy a menetirány mekkora részét támasztja alá a geometria. Gyenge irányban elhagyja a helyi vízszintes hozzájárulást. Megőrzi a végpontok helyzetét, a lassú magassági változásokat és a megállások közepén az IMU szerinti dőlést.
3. Az egyméteres cellákból térbeli hash alapján körülbelül egyötödöt félreteszünk, az alcelláikkal együtt. Ezek csak az elfogadást ellenőrzik. Mindkét csoportnak a térképek legalább 90%-át le kell fednie. A félretett párokon csökkennie kell a linearizált síkhiba RMS-ének, és több mint 20%-kal a robusztus veszteség átlagának. A veszteség `log(1 + hiba² / (0,025² + síkszórásnégyzetek összege))`. Elutasításkor a bemeneti pálya változatlan marad.

| Felvétel | Térképek | Illesztett / félretett párok | Veszteség | Síkhiba RMS (mm) | Döntés |
|---|---:|---:|---:|---:|---|
| SN56/002 | 111 | 20 127 / 4 994 | 0,23656 → 0,20655 | 22,92 → 20,99 | Korábbi pálya |
| SN56/003 | 112 | 31 805 / 8 443 | 0,17588 → 0,16769 | 18,16 → 17,91 | Korábbi pálya |
| SN56/004 | 110 | 28 760 / 7 585 | 0,23882 → 0,14045 | 20,02 → 15,40 | Korrekció |
| SN57/002 | 770 | 235 753 / 59 935 | 0,18837 → 0,14678 | 17,82 → 16,19 | Korrekció |

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/submap_gnss_summary.csv) · [Tárcsaközéppontok és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/submap_gnss_targets.csv) · [Kihagyott tárcsapárok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_submap_pairs.csv)

**Megismétlés.** A négy teljes felvétel mentett `LateralGnss` pályájáról indultunk. A korábbi odometriai lépéseket nem futtattuk újra. Az új regisztrációhoz az időbélyeges, testkoordinátás `X200XYZI` export és a sűrű menet megállási blokkjai szükségesek. Az előre mintavételezett pontfájlokkal, majd az eredeti pontfájlokat közvetlenül olvasva mind a négy esetben bájtra azonos kimeneti pályát kaptunk. A jeltárcsák hibáit külön SVD-illesztéssel ellenőriztük. A parancsokhoz új kimeneti fájlneveket kell megadni.

```powershell
dotnet $bin --stonex-export-returns $survey $returns 0
dotnet $bin --stonex-submap $lateralCsv $returns $stops $outputCsv
```

A teljes nyers feldolgozás parancsa `STONEXSLAM <felvétel> <új kimenet> 0 0 SubmapGnss`. A mód külön választható, az alapbeállítás változatlan.

## Hosszabb LiDAR-illesztés és magasságkorrekció (2026-12-16)

Az SN57/002 felvétel hat tárcsáján a `LongRangeGnss` **7,713 cm térbeli RMS-t** adott. Az előző `SubmapGnss` értéke 9,828 cm volt. A vízszintes RMS 22,4%-kal, a magassági 20,3%-kal, a térbeli 21,5%-kal csökkent. Az azonos pályán végzett páros és páratlan visszamérés is 8 cm alatt maradt. A páros mérésnél a tartalék csak 0,45 mm.

A pályabecslés a saját `LateralGnss` pályát, időbélyeges lézerpontokat és állóhelyzeti IMU-blokkokat használja. Az előző módhoz hasonlóan a gyári pálya csak a tárcsák visszakeresésében, a bemért koordináták csak a kiértékelésben szerepelnek. Minden tárcsát újramértünk, majd a többi középponttal, rögzített méretaránnyal illesztettük a pályát az EOV-ba. A mérés a belső geometria pontosságát jellemzi. A szűrési és súlyozási változatok összehasonlításakor felhasználtuk az ismert SN57/002 előzetes hibáit is, így az eredmény más útvonalra való átvihetőségét új felvételen kell ellenőrizni.

### A két korrekció hatása

A két részpróba a korábbi orientációkat használta. Az új és a korábbi pálya helyzetkülönbségét az állóhelyzeti gyorsulásokból számított függőleges szerint bontottuk fel. Az egyik próbában csak a függőleges, a másikban csak a vízszintes részt cseréltük ki.

| SN57/002, 6 tárcsa | Vízszintes RMS (cm) | Magassági RMS (cm) | Térbeli RMS (cm) |
|---|---:|---:|---:|
| SubmapGnss | 7,510 | 6,340 | 9,828 |
| Csak az új magasság | 7,480 | 5,042 | 9,021 |
| Csak az új vízszintes helyzet | 5,889 | 6,385 | 8,686 |
| LongRangeGnss | 5,828 | 5,054 | 7,713 |
| Páros pásztázásokból újramérve | 6,180 | 5,008 | 7,955 |
| Páratlan pásztázásokból újramérve | 5,597 | 5,112 | 7,580 |

| Tárcsa | SubmapGnss térbeli hiba (cm) | LongRangeGnss térbeli hiba (cm) |
|---|---:|---:|
| 49 | 3,07 | 5,85 |
| 3 | 8,13 | 5,61 |
| 19 | 13,22 | 6,80 |
| 27 | 15,49 | 12,10 |
| 31 | 6,39 | 7,04 |
| 45 | 6,97 | 7,01 |

Öt tárcsa hibája 8 cm alatti. A három javuló tárcsa közül a 19-es hibája csökkent a legtöbbet. A 27-esnél a maradék északi irányban +7,89 cm, magasságban −9,16 cm. Két tárcsa együttes kihagyásakor a 15 párból 13 javult, a 30 előrejelzés RMS-e 14,21-ről 9,63 cm-re csökkent. A legrosszabb a 19-es és a 45-ös együttes kihagyása, 16,66 cm RMS-sel.

**A pályabecslés érzékenysége.** A páros és páratlan mérés csak a tárcsakereséshez használt pontokat felezi. Külön próbában tízszer újraszámoltuk a pályát. A síkpárok középpontját egyméteres cellákba soroltuk, a térbeli hash alapján tíz csoportot képeztünk, és az illesztésből mindig másik csoportot hagytunk ki. A 60 121 ellenőrző pár végig azonos maradt. Mind a tíz pálya átment a síkhiba szerinti szűrésen. A nyers pontokból újramért tárcsákon a tíz térbeli RMS **7,86–8,44 cm** közé esett. Két futás maradt 8 cm alatt, a 60 előrejelzés együttes RMS-e 8,13 cm. A teljes mérés eredménye megismételhető, de a 8 cm-es határ a geometriai megfigyelések ritkításakor még nem stabil. [A tíz próba tárcsánkénti eredménye](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_long_range_splits.csv)

### A négy eredeti felvétel

A táblázatban az értékek méterben szerepelnek, a nyíl a `SubmapGnss` és a `LongRangeGnss` közötti változást jelöli. A tárcsakészlet változatlan. Az összesítés a 24 külön hiba négyzetes közepét mutatja.

| Felvétel | Db | Vízszintes RMS | Magassági RMS | Térbeli RMS |
|---|---:|---:|---:|---:|
| SN56/002 | 7 | 0,11777 → 0,11777 | 0,13787 → 0,13787 | 0,18132 → 0,18132 |
| SN56/003 | 5 | 0,21149 → 0,21149 | 0,01461 → 0,01461 | 0,21199 → 0,21199 |
| SN56/004 | 6 | 0,35271 → 0,34742 | 0,33925 → 0,32455 | 0,48938 → 0,47543 |
| SN57/002 | 6 | 0,07510 → 0,05828 | 0,06340 → 0,05054 | 0,09828 → 0,07713 |
| Összesen | 24 | 0,21418 → 0,21068 | 0,18806 → 0,18044 | 0,28503 → 0,27739 |

Az SN56/004 gyenge 26-os jelöltje továbbra sem része az összehasonlításnak. A három SN56-menet külön mért 27-es tárcsájának hibája 0,098, 0,453 és 0,306 m. Ezek nem szerepelnek a fenti RMS-ben. Az SN56/004-en ezúttal sikerült azonosítani a 27-est, az előző móddal nem volt érvényes összehasonlító mérés.

### Regisztráció és védelem a hibás korrekció ellen

- A [helyi térképek](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexSubmaps.cs) az előző négy helyett tíz korábbi térképpel keresnek átfedést, legfeljebb körülbelül 60 m megtett úton. Az SN57/002-n ténylegesen legfeljebb hét térközt átfogó párokat találtunk. A 0,5 és 1 m-es cellák mellett a 2 m-es cellákból legalább 12 m megtett úttal elválasztott megfigyeléseket párosítunk. A nagy cellákba az ellenőrzésre félretett egyméteres cellákból egyetlen pont sem kerül.
- A [kiegyenlítés](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexSubmapSolver.cs) a vízszintes eltolást lazábban köti az alaphelyzethez (10 m), a három kis forgásra azonos 4 mrad szórást használ. A menetirány szerint szűrt eltolás kísérleti szorzója 1,25. A helyi koordinátarendszer változását az útlépésre alkalmazott inverz kis forgással kompenzáljuk. A vízszintes változásnál 80 m, a dőlésnél 20 m szórású trendet vonunk le. A közvetlen dőlési magasságkorrekcióból csak a 10 m szórású simításhoz képesti eltérést tartjuk meg. A végpontok rögzítettek, a dőléskorrekció a megállási blokkok közepén eltűnik.
- Az eredeti elfogadási feltételek mellett a legalább 12 m-es, félretett párok száma érje el a térképek számát, és ezen a részen külön is csökkenjen a linearizált síkhiba RMS-e. A félretett párokat a motor az elfogadáshoz használja. Az SN57/002-n 248 552 illesztési és 60 121 ellenőrző pár volt. A teljes ellenőrző készleten 18,04-ről 16,12 mm-re csökkent az RMS. Az egyes távolságtartományok eltérően viselkednek, a 18 m feletti 1347 pár előzetes ellenőrzésén 42,27-ről 42,41 mm-re nőtt az RMS.

| Felvétel | Legalább 12 m-es ellenőrző párok | Síkhiba RMS (mm) | Eredmény |
|---|---:|---:|---|
| SN56/002 | 444 | 32,75 → 28,18 | A teljes veszteség javulása kevés, marad a bemenet |
| SN56/003 | 1140 | 26,11 → 27,54 | A távoli egyezés romlott, marad a bemenet |
| SN56/004 | 779 | 27,63 → 19,09 | Korrekció elfogadva |
| SN57/002 | 6454 | 31,70 → 30,09 | Korrekció elfogadva |

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/long_range_gnss_summary.csv) · [Tárcsaközéppontok és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/long_range_gnss_targets.csv) · [Kihagyott tárcsapárok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_long_range_pairs.csv)

**Megismétlés.** A korábbi odometriai lépéseket a négy mentett `LateralGnss` pályával vettük át. Az új illesztést előre mintavételezett, majd eredeti `X200XYZI` pontfájlokkal is futtattuk. A két futás mind a négy felvételen bájtra azonos pályát adott. A programban a teljes nyers feldolgozás a `STONEXSLAM <felvétel> <új kimenet> 0 0 LongRangeGnss` paranccsal választható. Az alapbeállítás változatlan.

```powershell
dotnet $bin --stonex-long-range $lateralCsv $returns $stops $outputCsv --check-splits
```

A `--check-splits` elhagyható. Megadása esetén a fő pálya mellett tíz további pálya készül `.omit-0.csv` és `.omit-9.csv` közötti utótagokkal. A célpontok újbóli mérésére a `scripts/check_stonex_surveyed_targets.py` szolgál az előző próba bemeneteivel.

## A síkpárok adaptív súlyozása (2026-12-16)

Az SN57/002 hat tárcsáján az új `PlaneConfidenceGnss` **5,95 cm térbeli RMS-t** adott. A `LongRangeGnss` 7,71 cm-es eredményéhez képest a térbeli RMS 22,9%-kal, a vízszintes 17,4%-kal, a magassági 30,8%-kal csökkent.

### Mi változott?

Az új mód ugyanazokból a `LateralGnss` pózokból és ugyanazokból a síkpárokból indul, mint a `LongRangeGnss`. A két módszert egymás mellett lehet használni. A pályabecslés nem olvas bemért tárcsakoordinátákat, célpontazonosítókat vagy gyári pályát.

1. A [síkillesztés](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexSubmaps.cs) mindkét síknál megtartja a síkra merőleges szórásnégyzetet (`v`), a kisebb síkbeli főirány menti szórásnégyzetet (`m`) és a különböző pásztázások számát (`n`). Két középpont `d` távolságánál az illesztéshez használt bizonytalanság a két sík `v/n + d²·v/(4·n·m)` tagjának összege. A második tag a keskeny foltok iránybizonytalanságát veszi figyelembe. A pásztázásszámok harmonikus közepét tízhez viszonyítjuk, majd az arány négyzetgyökével szorozzuk a robusztus súlyt. Ez egy tapasztalati súlyozási modell.
2. A [pályakorrekció](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexSubmapSolver.cs) a kiinduló síkhibák súlyozott négyzetes átlagából helyi megbízhatóságot számol. Ehhez hozzáadja az 1 cm-es zajszint négyzetét, majd a reciprokot 20 m szórású Gauss-szűrővel simítja. A mediánhoz viszonyított, 0,5 és 2 közé korlátozott arány szabályozza, mennyit korrigáljon a vízszintes lépésen a helyi forgás miatt.
3. A dőlés 20 m-es trendjében nagyobb súlyt kapnak az irányt változtató pályaszakaszok. A súly az egységnyi térbeli érintő vektorváltozásának nagysága térképenként, 0,01 állandó hozzáadásával. A megállási blokkok közepén a dőléskorrekció eltűnik. A kezdő- és végpont helyzete rögzített.

Az SN57/002-n 248 552 síkpár került az illesztésbe és 60 121 az ellenőrzésbe. A félretett párokon az eredeti szórásnégyzetet és az előző elfogadási feltételeket használjuk. Az ellenőrző síkhiba RMS-e 18,04-ről 16,37 mm-re, a legalább 12 m-es 6454 páron 31,70-ről 30,57 mm-re csökkent. A korábbi mód ugyanezeken 16,12 és 30,09 mm-t adott. Az új pálya tehát kissé nagyobb helyi síkhibával járt, miközben a távolabbi tárcsák egymáshoz viszonyított helyzete összességében pontosabb lett.

### Az SN57/002 ellenőrzése

A tárcsákat az egyes pályák alapján külön kerestük meg az eredeti pontokban. A gyári pálya csak az ellenőrzés keresési ablakaihoz kellett. Minden tárcsát a másik öt alapján, rögzített méretarányú merev EOV-illesztés után ellenőriztünk. A hibákat külön SVD-számítással is visszaellenőriztük. A részpróbákban az előző orientációkat tartottuk meg, és az állóhelyzeti függőleges szerint bontottuk fel a két pálya helyzetkülönbségét.

| Változat | Vízszintes RMS (cm) | Magassági RMS (cm) | Térbeli RMS (cm) |
|---|---:|---:|---:|
| LongRangeGnss | 5,828 | 5,054 | 7,713 |
| Csak az új magasság | 5,818 | 3,516 | 6,798 |
| Csak az új vízszintes helyzet | 4,839 | 5,037 | 6,985 |
| PlaneConfidenceGnss | 4,812 | 3,497 | 5,948 |
| Páros pásztázásokból újramérve | 4,983 | 3,435 | 6,052 |
| Páratlan pásztázásokból újramérve | 4,724 | 3,543 | 5,905 |

| Tárcsa | Korábbi térbeli hiba (cm) | Új térbeli hiba (cm) |
|---|---:|---:|
| 49 | 5,85 | 6,38 |
| 3 | 5,61 | 6,57 |
| 19 | 6,80 | 3,48 |
| 27 | 12,10 | 8,56 |
| 31 | 7,04 | 5,11 |
| 45 | 7,01 | 4,11 |

Négy tárcsa hibája csökkent, a 49-esé és a 3-asé nőtt. Öt tárcsa hibája 7 cm alatti. A legnagyobb hiba a 27-esé maradt. Északi eltérése +7,45 cm, magassági eltérése −4,16 cm. Az előző változatban a két komponens +7,89 és −9,16 cm volt.

### Stabilitás és korlátok

A páros és páratlan próbában csak a tárcsakereséshez használt pásztázások változtak. A pályabecslés érzékenységét külön ellenőriztük a `LongRangeGnss` vizsgálatával azonos tíz térbeli csoporttal. Minden futásban az illesztési síkpárok másik tizedét hagytuk el, újraszámoltuk a teljes korrekciót, majd újramértük a hat tárcsát. Az ellenőrző síkpárok végig azonosak voltak.

| SN57/002 próba | LongRangeGnss | PlaneConfidenceGnss |
|---|---:|---:|
| A tíz futás térbeli RMS-ének tartománya | 7,86–8,44 cm | 5,81–6,95 cm |
| 8 cm alatti futások | 2/10 | 10/10 |
| A 60 előrejelzés együttes térbeli RMS-e | 8,13 cm | 6,42 cm |
| Két tárcsa együttes kihagyása, 30 előrejelzés | 9,63 cm | 7,85 cm |

A 15 tárcsapárból 13 javult, 12 pár került 8 cm alá. A 19-es és a 27-es együtt 9,50 cm-t adott. A legrosszabb páros a 49-es és a 3-as együtt, 16,26 cm RMS-sel. Az összesített RMS nem felső korlát az egyedi tárcsákra.

A változatok kiválasztásakor az ismert SN57/002 előzetes tárcsaeredményeit is összehasonlítottuk. A tíz ismétlés ugyanannak a felvételnek az érzékenységét méri. Új útvonalon külön ellenőrzés szükséges. A merev illesztés utáni hibák a felvétel belső geometriájára vonatkoznak, önálló abszolút GNSS-pontosságot nem igazolnak.

### A négy eredeti felvétel

A nyíl a `LongRangeGnss` és a `PlaneConfidenceGnss` közötti változást jelöli. Az egység méter. A közös tárcsakészlet változatlan.

| Felvétel | Db | Vízszintes RMS | Magassági RMS | Térbeli RMS |
|---|---:|---:|---:|---:|
| SN56/002 | 7 | 0,11777 → 0,11777 | 0,13787 → 0,13787 | 0,18132 → 0,18132 |
| SN56/003 | 5 | 0,21149 → 0,21149 | 0,01461 → 0,01461 | 0,21199 → 0,21199 |
| SN56/004 | 6 | 0,34742 → 0,34571 | 0,32455 → 0,33095 | 0,47543 → 0,47858 |
| SN57/002 | 6 | 0,05828 → 0,04812 | 0,05054 → 0,03497 | 0,07713 → 0,05948 |
| Összesen | 24 | 0,21068 → 0,20933 | 0,18044 → 0,18242 | 0,27739 → 0,27766 |

Az SN56/002-n a teljes veszteség csökkenése kevés volt, az SN56/003-on a távoli síkpárok hibája nőtt, így a program mindkét esetben megtartotta a bemeneti pályát. Az SN56/004-en a gyenge 26-os jelölt továbbra sem része az összehasonlításnak. A külön vizsgált 27-es középpont két részmérése 39,79 mm-rel tért el egymástól, a korábbi 27,74 mm helyett. A 30 mm-es határ átlépése miatt az új mérés érvénytelen (`nan`). A másik két SN56-menet külön 27-es hibája 0,098 és 0,453 m. A külön mérések egyik RMS-be sem kerültek bele.

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/plane_confidence_gnss_summary.csv) · [Tárcsák és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/plane_confidence_gnss_targets.csv) · [Tíz kihagyásos próba](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_plane_confidence_splits.csv) · [Kihagyott tárcsapárok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_plane_confidence_pairs.csv)

**Megismétlés.** A korábbi odometriát a négy mentett `LateralGnss` pálya adta. Az új regisztráció az előre mintavételezett és az eredeti `X200XYZI` fájlokból bájtra azonos pályát adott mind a négy meneten és az SN57/002 tíz kihagyásos próbájában. A korábbi `SubmapGnss` és `LongRangeGnss` kimenete az SN57/002-n bájtra egyezik a fejlesztés előtti mentéssel.

```powershell
dotnet $bin --stonex-plane-confidence $lateralCsv $returns $stops $outputCsv --check-splits
```

A `--check-splits` a tíz kiegészítő pályához kell. A visszamérés az előző fejezetben szereplő parancsfájllal és azonos tárcsaazonosítókkal végezhető. A teljes nyers feldolgozás a `STONEXSLAM <felvétel> <új kimenet> 0 0 PlaneConfidenceGnss` paranccsal indítható. A mód kísérleti, az alapbeállítás változatlan.

## Folytonos mozgáskompenzáció és az IMU időeltolása (2026-12-16)

A `ContinuousGnss` az SN57/002 hat tárcsáján **4,686 cm térbeli RMS-t** adott a korábbi 5,948 cm helyett. A térbeli hiba 21,2%-kal, a vízszintes 25,3%-kal, a magassági 14,1%-kal csökkent. Az 5 cm-es cél a teljes mérésen és a két pásztázási részhalmazon teljesült. A pályabecsléshez használt síkpárok ritkításakor a tíz próbából kettő maradt 5 cm alatt.

### Mi változott?

- A [köztes pózok számítása](../Source/CloudScope.Core/Loading/Stonex/Research/Inertial/StonexIntraScan.cs) két szomszédos odometriai póz között 20 részre osztja az időt. A szokásos 200 ms-os szakaszon ez 10 ms-os lépés. A motor integrálja a giroszkópot, az orientáció záróhibáját szétosztja a szakaszon, majd a gyorsulást a kezdőpóz rendszerébe forgatja. A gravitáció levonása után kétszeri integrálással számolja az elmozdulást. A kezdősebességet a két rögzített pozíció határozza meg. A lézerpontot a saját időbélyegére interpolált póz vetíti a térképbe. Megálláskor és hiányos IMU-lefedettségű szakaszon a motor megtartja a korábbi interpolációt.
- Az [időeltolás becslése](../Source/CloudScope.Core/Loading/Stonex/Research/Inertial/StonexImuSync.cs) minden negyedik másodpercben ugyanazokat a lézerpontokat vizsgálja −10, 0 és +10 ms-os IMU-időeltolással. A cellákat a középső próba rögzíti. Csak a mindhárom próbában elfogadható síkok számítanak. A szórásnégyzetből képzett robusztus veszteség három értékére parabolát illesztünk. A kiválasztott másodperceket felváltva két csoportba soroljuk. Mindkét csoportban legalább 100 sík és legalább három közös időnegyed szükséges. A becslések előjelének egyeznie kell, legfeljebb 2 ms eltéréssel. Lapos vagy a próbatartományon kívüli minimum esetén az eltolás nulla. A közös becslést egész ezredmásodpercre kerekítjük. A pozitív előjel későbbi IMU-mintát jelent. Ez a feldolgozásban használt effektív időeltolás, hardveres órakésést önmagában nem igazol.
- A [hosszú útvonalakon](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexSubmapSolver.cs) a mozgáskompenzált pontokból újraépülnek a helyi térképek. A pálya érintőjét 20 m, a síknormálisok vízszintes irányinformációját 120 m szórással simítjuk. Az iránymátrix három egymás utáni alkalmazása erősíti a jobban megfigyelhető irányt. A véges Gauss-szűrő kétoldali szélessége 8 × 120 m. A 960 m-nél rövidebb útvonalakon megmaradnak a `PlaneConfidenceGnss` alappózai, és a köztes pózok számításánál használjuk az időkorrekciót. Ezt a döntést az SN56/004 előzetes romlása is indokolta.

| Felvétel | Első csoport (ms) | Második csoport (ms) | Alkalmazott (ms) | Integrált mozgási szakasz |
|---|---:|---:|---:|---:|
| SN56/002 | +0,36 | +0,13 | 0 | 1608 |
| SN56/003 | +3,71 | +4,28 | +4 | 1640 |
| SN56/004 | +5,59 | +5,85 | +6 | 1400 |
| SN57/002 | +2,90 | +3,02 | +3 | 9832 |

### Az SN57/002 kontrollmérései

Azonos hat tárcsát mértünk újra a nyers pontokból minden változatban. Egyenként kihagytuk őket az egységnyi méretarányú merev EOV-illesztésből, majd az öt másik tárcsából számoltuk ki a kihagyott középpont hibáját. A gyári pálya csak a keresési ablakokhoz kellett. A motor nem olvas bemért jeltárcsákat. A változatokat és a simítási távolságokat a már ismert felvétel előzetes tárcsaeredményei alapján is összehasonlítottuk. A számok a felvétel belső geometriájára vonatkoznak. Az önálló abszolút GNSS-pontosság és az új útvonalakon várható pontosság további ellenőrzést igényel.

| Változat | Vízszintes RMS (cm) | Magassági RMS (cm) | Térbeli RMS (cm) |
|---|---:|---:|---:|
| PlaneConfidenceGnss | 4,812 | 3,497 | 5,948 |
| Köztes mozgás az illesztésben, 0 ms, régi iránybecslés | 9,539 | 3,413 | 10,132 |
| Ugyanez +3 ms-mal | 5,307 | 3,032 | 6,112 |
| Új iránybecsléssel, csak az alappózokból visszamérve | 3,658 | 2,994 | 4,727 |
| ContinuousGnss, sűrű pályával visszamérve | 3,595 | 3,005 | 4,686 |
| Páros pásztázásokból újramérve | 3,906 | 2,923 | 4,878 |
| Páratlan pásztázásokból újramérve | 3,692 | 3,098 | 4,820 |

Az időkorrekció sokat javított az új mozgásmodell eredményén. A régi módszernél jobb eredményhez a vízszintes iránybecslés módosítása is kellett. A végleges pálya sűrűbb mintavétele a tárcsakeresésnél további 0,41 mm-rel csökkentette a térbeli RMS-t.

| Tárcsa | Korábbi térbeli hiba (cm) | Új térbeli hiba (cm) |
|---|---:|---:|
| 49 | 6,38 | 3,36 |
| 3 | 6,57 | 3,63 |
| 19 | 3,48 | 3,69 |
| 27 | 8,56 | 7,36 |
| 31 | 5,11 | 4,62 |
| 45 | 4,11 | 4,27 |

Öt tárcsa hibája 5 cm alatti. A 19-es és a 45-ös kis mértékben romlott. A 27-es maradt a leggyengébb. Két tárcsa együttes kihagyásakor mind a 15 pár RMS-e csökkent, a 30 előrejelzés együtt 7,85 helyett 6,82 cm-t adott. A legrosszabb a 49-es és a 3-as együtt, 15,96 cm RMS-sel.

A síkpárok különböző tizedeinek kihagyásakor a tíz pálya RMS-e 4,74–5,59 cm volt. A 60 előrejelzés együttes RMS-e 6,42-ről 5,28 cm-re csökkent. A kihagyásos próba az illesztéshez használt síkpárokat ritkítja. Az óraeltolást és a köztes mozgást egyszer becsültük meg, a tíz próbában ezek azonosak voltak.

### Négy felvétel, azonos tárcsakészlet

A nyíl a `PlaneConfidenceGnss` és a `ContinuousGnss` közötti változást jelöli. Az egység méter.

| Felvétel | Db | Vízszintes RMS | Magassági RMS | Térbeli RMS |
|---|---:|---:|---:|---:|
| SN56/002 | 7 | 0,11777 → 0,11762 | 0,13787 → 0,13837 | 0,18132 → 0,18160 |
| SN56/003 | 5 | 0,21149 → 0,21145 | 0,01461 → 0,01410 | 0,21199 → 0,21192 |
| SN56/004 | 6 | 0,34571 → 0,34761 | 0,33095 → 0,33515 | 0,47858 → 0,48287 |
| SN57/002 | 6 | 0,04812 → 0,03595 | 0,03497 → 0,03005 | 0,05948 → 0,04686 |
| Összesen | 24 | 0,20933 → 0,20948 | 0,18242 → 0,18421 | 0,27766 → 0,27895 |

**Az SN56/004 eltérő viselkedése.** A három SN56-pálya alappózai bájtra azonosak az előző módéval. A változás a köztes mozgás és a tárcsák újbóli felismerésének hatása. Az SN56/004-en a 20-as és a 28-as adja a négyzetes hibák 88,3%-át. A 28-as kihagyásakor a másik öt pont vízszintes főtengelyre merőleges RMS-szórása 8,50 m, miközben a 28-as ettől a tengelytől 177,41 m-re van. Ilyen elrendezésnél a dőlés kis hibája is nagy magassági eltérést eredményezhet a kihagyott tárcsán. A 28-as magassági maradéka +0,791 m. A 20–28 távolság már az előző móddal 0,620 m-rel hosszabb volt a bemértnél, az újjal 0,623 m-rel. Ezt merev illesztés nem változtatja meg. A 25–28 távolság hibája ugyanakkor csak −0,028 m. A jelenséget önmagában az időeltolás nem magyarázza meg. A gyenge 26-os jelölt továbbra is kimarad. A külön ellenőrző 27-es mindkét móddal érvénytelen ezen a felvételen.

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/continuous_gnss_summary.csv) · [Tárcsák és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/continuous_gnss_targets.csv) · [Tíz kihagyásos próba](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_continuous_splits.csv) · [Kihagyott tárcsapárok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_continuous_pairs.csv) · [SN56/004 geometria](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_geometry.csv)

**Megismétlés.** A korábbi odometriát a négy mentett `LateralGnss` pályával vettük át. A regisztrációhoz az előző fejezet egyenletesen mintavételezett `X200XYZI` fájljait, az időkorrekcióhoz és a köztes mozgáshoz az eredeti IMU-fájlokat használtuk. A tárcsákat a teljes pontfájlokból kerestük vissza. A négy új pálya és az SN57/002 tíz ritkított pályája ismétléskor bájtra azonos volt. A hibákat külön SVD-számítás is ellenőrizte.

```powershell
dotnet $bin --stonex-continuous $survey $lateralCsv $returns $stops $outputCsv --check-splits
```

A parancssori mérés a sűrű pályát az adott fájlba, az alappózokat `.anchors.csv` utótaggal menti. A `--check-splits` a tíz kiegészítő pályához kell. A teljes nyers feldolgozás a `STONEXSLAM <felvétel> <új kimenet> 0 0 ContinuousGnss` paranccsal választható. Sikeres közös pályabecsléskor az alkalmazás a `trajectory.csv` mellé `continuous_trajectory.csv` fájlt ír, és a térképhez a lézerpontokat újraolvassa. Az alapbeállítás változatlan.

## Robusztus többfelbontású pályaoptimalizálás (2026-12-16)

A `MultiScaleGnss` az SN57/002 hat tárcsáján **4,686 cm-ről 3,435 cm-re** csökkentette a térbeli RMS-t. Az SN56/004-en a 15 tárcsapár távolsághibájának RMS-e **27,62 cm-ről 11,81 cm-re** csökkent. A 4 cm-es cél a teljes SN57/002 felvételen teljesült. Ritkított síkpárokkal az eredmény érzékeny maradt arra, melyik csoportot hagytuk el.

### Összehasonlítás a ContinuousGnss móddal

Az értékek centiméterben szerepelnek. Minden tárcsát a többi alapján meghatározott, egységnyi méretarányú térbeli merev transzformációval ellenőriztünk. A négy felvétel összesítése mind a 24 kihagyott tárcsát azonos súllyal veszi figyelembe.

| Felvétel | Db | Vízszintes RMS | Magassági RMS | Térbeli RMS |
|---|---:|---:|---:|---:|
| SN56/002 | 7 | 11,76 → 11,76 | 13,84 → 13,84 | 18,16 → 18,16 |
| SN56/003 | 5 | 21,15 → 10,67 | 1,41 → 1,15 | 21,19 → 10,73 |
| SN56/004 | 6 | 34,76 → 22,80 | 33,52 → 32,55 | 48,29 → 39,74 |
| SN57/002 | 6 | 3,60 → 3,23 | 3,01 → 1,17 | 4,69 → 3,43 |
| Összesen | 24 | 20,95 → 14,02 | 18,42 → 17,93 | 27,90 → 22,76 |

A pályabecslés kizárólag szenzoradatokat használ. A gyári pálya és a bemért koordináták a tárcsák visszakereséséhez, illetve az ellenőrzéshez kellettek. Az eredmény a felvétel belső geometriáját jellemzi. Az abszolút GNSS-helyzet pontossága ebből nem állapítható meg. A módszerváltozatokat ezeken az ismert felvételeken hasonlítottuk össze, ezért új helyszínen külön ellenőrzés kell.

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/multiscale_gnss_summary.csv) · [Tárcsák és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/multiscale_gnss_targets.csv)

### SN57/002 – két felbontás és érzékenység

A legalább 960 m-es pályákon, ha van köztes IMU-mozgás, ugyanazokat a síkpárokat körülbelül 6 és 12 méterenként elhelyezett pózokra illesztjük. Mindkét rácson háromszor oldjuk meg a súlyozott egyenletrendszert, a nagy maradékok súlyát csökkentve. A ritkább rács egy csomópontjára kétszeres előzetes súly jut, a szomszédos pózok különbségére feleakkora. A finom és a simított durva elfordulások különbségéből számolt helyzetkorrekciót 60 m-es szórású Gauss-szűrővel simítjuk. A két végpont helyzete rögzített, az orientáció a finom rácsról származik.

Az SN57/002-n 770 és 385 csomópontot, 260 653 illesztési és 62 598 ellenőrzési síkpárt használtunk. A +3 ms-os IMU-időeltolás változatlan. Az ellenőrző síkpárok RMS-e 18,11-ről 16,52 mm-re, a legalább 12 m-es bázisokon 31,09-ről 30,22 mm-re csökkent. Ezek kissé magasabbak a `ContinuousGnss` 16,33 és 29,70 mm-es értékeinél. A helyi síkilleszkedés és a tárcsákon mért térbeli pontosság itt eltérően rangsorolja a két megoldást.

- A vízszintes hiba 10,2%-kal, a magassági 61,0%-kal, a térbeli 26,7%-kal csökkent. Mind a hat tárcsa javult, ötnél a hiba 3 cm alatt maradt. A 27-es hibája a legnagyobb, 7,36 → 6,02 cm.
- Csak az alappózokkal visszamérve 3,508 cm az RMS. Azonos sűrű pályával, külön a páros és a páratlan pásztázásokból újrakeresve a tárcsákat 3,721 és 3,508 cm-t kaptunk.
- Két tárcsát egyszerre kihagyva mind a 15 pár javult. A 30 előrejelzés RMS-e 6,82 → 4,10 cm. A legrosszabb a 49-es és a 3-as együtt, 15,96 → 7,65 cm.
- Az illesztési síkpárokat tíz térbeli csoportba osztottuk. Egy-egy csoportot kihagyva, azonos óraeltolással, köztes mozgással és ellenőrző párokkal tízszer újrabecsültük a pályát. Az RMS 3,59–4,67 cm, **3/10 próba 4 cm alatt**, 10/10 próba 5 cm alatt. A 60 előrejelzés együttes RMS-e 5,28 → 4,23 cm. A próbák közös nyers adatokon alapulnak.

[Kihagyott tárcsapárok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_multiscale_pairs.csv) · [SN57/002 ritkítások](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_multiscale_splits.csv)

### SN56/004 – hosszirányú torzulás

A 960 m-nél rövidebb pályákon a durva lépés a pálya vízszintes méretarányát becsüli. A LiDAR-síkok előjeles hibáját a pályapontok vízszintes elmozdulásának síknormálisra vetített komponensével magyarázzuk. A legalább 2, 6 és 12 méteres, egymást átfedő báziscsoportok robusztus becsléseinek előjele egyezzen meg. A mediánt ±1000 ppm-re korlátozzuk. A helyi javulást 120 m-es szórású ablakkal értékeljük az illesztési párokon. Ahol a rövidítés vagy nyújtás rontana, ott a hatása nullára csökken.

A korrekciót csak akkor fogadjuk el, ha a félretett síkpárokon a robusztus veszteség legalább 0,5%-kal csökken és az RMS is javul, mind az összes vizsgált, mind a hosszú bázisokon. A finom illesztés ezután a maradék hibákból indul. Ha ez a lépés megbukik a saját ellenőrzésén, a már elfogadott méretarány-korrekció megmarad.

Az SN56/002-n a méretarány-javítás nem érte el a küszöböt, a pálya bájtra változatlan. Az SN56/003-on csak a −1000 ppm-es korrekció maradt meg. Az SN56/004 három becslése −1484, −1450 és −1194 ppm volt. A helyi súlyozás után átlagosan −748 ppm érvényesült. A veszteség 1,01 és 1,91%-kal csökkent, a finom illesztés is átment az ellenőrzésen.

A 20, 22, 23, 24, 25 és 28 azonosítójú tárcsák közötti **egyenes térbeli távolságok** hibája a mért és a bemért távolság különbsége. Ezt a merev illesztés nem befolyásolja. A 20–28 távolság 442,156 m, a bejárt út hossza ettől eltér. A vízszintes hosszirányú hibát külön, a hat tárcsa közös merev illesztése után a bemért vízszintes összekötő egyenesre vetítve számoltuk.

| Mutató (cm) | ContinuousGnss | MultiScaleGnss |
|---|---:|---:|
| 15 térbeli távolsághiba RMS-e | 27,62 | 11,81 |
| 15 vízszintes hosszirányú hiba RMS-e | 27,61 | 12,00 |
| 20–28 távolsághiba | +62,32 | +23,04 |
| 20–25 távolsághiba | +42,25 | +4,29 |
| 22–23 távolsághiba | −1,02 | −6,63 |
| 24–25 távolsághiba | +0,96 | −16,34 |
| 24–28 távolsághiba | +2,40 | −12,48 |
| 25–28 távolsághiba | −2,79 | −10,75 |

A 15 párból 11 javult, a négy romló pár a táblázat utolsó négy sora. Az egységes −1000 ppm-es kísérlet a 20–28 távolságon kisebb hibát adott (+18,29 cm), de az összes páron 13,42 cm volt az RMS, és a 24–28 pár hibája −23,02 cm-re nőtt. Ezért a helyi súlyozást tartottuk meg. A tíz ritkított pályán a 15 távolság RMS-e 10,88–12,70 cm, a 20–28 pár hibája +22,77 és +23,78 cm közötti.

A 28-as tárcsa magassági maradéka még +76,55 cm. A korábban leírt kedvezőtlen tárcsaelrendezés továbbra is befolyásolja a térbeli ellenőrzést. A 26-os gyenge jelölt maradt, a külön vizsgált 27-est ezen a felvételen egyik mód sem azonosította megbízhatóan.

[Távolságok és előjeles eltérések](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_multiscale_distances.csv) · [SN56/004 ritkítások](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_multiscale_splits.csv)

### A többfelbontású mérés megismétlése

A mentett `LateralGnss` pályákról indultunk. A regisztráció a korábbi mintavételezett `X200XYZI` fájlokat, az időkorrekció az eredeti IMU-adatokat használta. A tárcsákat a teljes pontfájlokból újra megkerestük. A négy sűrű pálya, az alappózok és a két kiemelt felvétel húsz ritkított pályája ismétléskor bájtra egyezett. A kihagyásos hibákat külön SVD-számítással ellenőriztük.

```powershell
dotnet $bin --stonex-multiscale $survey $lateralCsv $returns $stops $outputCsv --check-splits
```

A `--check-splits` a tíz kiegészítő pályához szükséges. A teljes nyers feldolgozás az alkalmazásban a `STONEXSLAM <felvétel> <új kimenet> 0 0 MultiScaleGnss` paranccsal érhető el. Az alapértelmezett mód változatlan.

## Lokális térbeli pályadeformáció és dőlési bizonytalanság (2026-12-16)

A `DeformGnss` az SN57/002 felvételen **2,535 cm**, az SN56/004-en **18,295 cm** térbeli RMS-t ért el. A korábban használt tíz ritkítás mindkét felvételen teljesítette a kitűzött határt.

### Tárcsákon mért hibák

A nyíl a `MultiScaleGnss` és a `DeformGnss` közötti változást jelöli. Az egység cm. Minden tárcsát külön kihagytunk a merev, egységnyi méretarányú EOV-illesztésből, majd kiszámítottuk a kihagyott tárcsa előrejelzési hibáját. Az összesítésben minden tárcsa azonos súlyú.

| Felvétel | Db | Vízszintes RMS | Magassági RMS | Térbeli RMS |
|---|---:|---:|---:|---:|
| SN56/002 | 7 | 11,76 → 11,76 | 13,84 → 13,84 | 18,16 → 18,16 |
| SN56/003 | 5 | 10,67 → 10,67 | 1,15 → 1,15 | 10,73 → 10,73 |
| SN56/004 | 6 | 22,80 → 16,21 | 32,55 → 8,47 | 39,74 → 18,30 |
| SN57/002 | 6 | 3,23 → 2,36 | 1,17 → 0,92 | 3,43 → 2,53 |
| Összesen | 24 | 14,02 → 11,45 | 17,93 → 8,62 | 22,76 → 14,33 |

[Összesített eredmények](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/deform_gnss_summary.csv) · [Tárcsák és maradékhibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/deform_gnss_targets.csv)

### Az optimalizálás menete

A kiindulás a `MultiScaleGnss` ellenőrzött pályája. A finom és durva rács csomópontjainak távolsága körülbelül 6 és 12 m. A durva rácson becsült elfordulásokból kiszámítjuk, hogy a szomszédos szakaszok saját középpontjuk körül elfordulva hová vinnék az adott pályapontot. A helyi átlagban a kanyarok és a kisebb síkmaradékú szakaszok nagyobb súlyt kapnak.

- Rövid pályán a függőleges változást 60 m-es szórású ablakkal számítjuk, a kezdőpont magasságát megtartva. A vízszintes elmozdulást a 80 m-es szórással simított irányszög-korrekcióból integráljuk.
- Hosszú, köztes IMU-mozgással rendelkező pályán 20 m-es ablakot használunk. A vízszintes kezdőkorrekcióhoz a helyi elmozdulás kétszeresét és a korábbi eltolásnak a helyi relatív pontossággal fordítottan arányos részét adjuk. A két végpont helyzete rögzített.
- Ezután három robusztusan újrasúlyozott lépésben, csomópontonként együtt becsüljük a három helyzet- és három szögnövekményt. A síkmaradékokból számolt relatív súly 0,5 és 2 közé korlátozott. A helyzet és a dőlés előzetes szórása 1 mm, illetve 1 mrad osztva a súly négyzetgyökével. Állóhely közelében a dőlési szabadság fokozatosan megszűnik. Ezek a szórások a becslés súlyozására szolgálnak, nem jelentik az elért pontosságot.
- Az új pálya csak akkor lép az előző helyébe, ha a korábbi korlátokat is teljesíti, és a félretett síkpárokon mind a robusztus veszteség, mind az összesített RMS, mind a legalább 12 m-es bázisok RMS-e javul az elfogadott előző megoldáshoz képest.

Az SN57/002-n a félretett síkpárok RMS-e 16,52 → 14,39 mm, a hosszú bázisokon 30,22 → 23,32 mm. Az SN56/004-en ugyanez 15,21 → 15,03 mm és 19,46 → 18,44 mm. Az SN56/002 első helyi illesztése nem érte el a szükséges veszteségcsökkenést, az SN56/003-on a hosszú bázisok romlása miatt csak a korábban elfogadott méretarány-korrekció maradt meg.

### SN57/002 – a 4 cm-es határ ellenőrzése

A térbeli RMS 26,2%-kal csökkent. A hat tárcsából öt javult. A 49-es hibája 2,25-ről 2,34 cm-re nőtt, a legnagyobb hiba a 27-esé maradt (6,02 → 4,55 cm). A sűrű pálya helyett az alappózokkal 2,556 cm az RMS. A sűrű pályán külön a páros és páratlan pásztázásokból újrakeresve a tárcsákat 2,746 és 2,769 cm-t kaptunk.

Két tárcsa együttes kihagyásánál a 30 előrejelzés RMS-e 4,10-ről 2,83 cm-re csökkent. A 15 párból 13 javult, a 49–31 és 31–45 pár romlott. A legrosszabb pár (49–3) RMS-e 3,79 cm lett.

A ritkításokban a pályát minden alkalommal újrabecsültük az illesztési síkpárok körülbelül 90%-ából. Az ellenőrző párok, az óraeltolás és a köztes IMU-mozgás változatlanok. A második sorozatban a csoportképzéshez használt 1 m-es rácsot mindhárom tengelyen fél méterrel eltoltuk. A regisztráció eredeti celláit és a teljes adatsoros megoldást ez nem módosítja.

| Síkpárok csoportosítása | Térbeli RMS tartománya (cm) | 60 előrejelzés RMS-e (cm) | 4 cm alatt |
|---|---:|---:|---:|
| Korábbi rács, MultiScaleGnss | 3,589–4,671 | 4,229 | 3/10 |
| Korábbi rács, DeformGnss | 2,742–3,987 | 3,427 | 10/10 |
| Eltolt rács, DeformGnss | 2,963–4,498 | 3,709 | 7/10 |

A korábbi rácson mind a tíz próbában csökkent a hiba. A legrosszabb próba 0,13 mm-rel került a határ alá. Az eltolt rácson a 0., 2. és 3. csoport kihagyása 4 cm fölötti eredményt adott. A legrosszabb esetben 4,41 cm volt a vízszintes és 0,88 cm a magassági RMS. **A 4 cm alatti eredmény még függ a vízszintes pályát meghatározó síkpárok összetételétől.**

[Kihagyott tárcsapárok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_deform_pairs.csv) · [Eredeti csoportosítás](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_deform_splits.csv) · [Eltolt csoportosítás](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_deform_shifted.csv)

### SN56/004 – a 25 cm-es határ ellenőrzése

A 85. méter és a pálya vége között mintegy 570 méteren át nincs közbenső állóhelyi támpont. A 28-as tárcsa kihagyásakor a korábban bemutatott kedvezőtlen elrendezés miatt a csekély dőlési hiba is felerősödhet. A tárcsa magassági maradéka +76,55-ről +18,78 cm-re csökkent. A hat tárcsa magassági RMS-e 74,0%-kal, térbeli RMS-e 54,0%-kal javult. Mind a hat térbeli hiba csökkent, de a 20-as (27,67 cm) és a 28-as (25,85 cm) egyedi hibája még meghaladja a 25 cm-t.

A tíz ritkított pálya térbeli RMS-e **17,82–20,00 cm**, az összesített érték 18,77 cm. A 15 tárcsapár távolsághibájának RMS-e 11,81 → 11,00 cm, a 20–28 távolság hibája +23,04 → +13,97 cm. Nyolc pár javult, hét romlott. A 24–25 távolság továbbra is túl rövid (−16,34 → −16,81 cm). A gyenge 26-os és a külön ellenőrzött, bizonytalan 27-es továbbra sem része a hatpontos mérésnek.

[Ritkítások és távolsághibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_deform_splits.csv) · [Mind a 15 távolság](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_deform_distances.csv)

### A helyi deformáció visszamérése

A mentett `LateralGnss` pályákról indultunk, a korábbi mintavételezett LiDAR-adatokkal és az eredeti IMU-fájlokkal. A tárcsákat a teljes pontfájlokból újra megkerestük. A gyári pálya és a bemért koordináták kizárólag a visszamérésben szerepeltek. A módszerváltozatokat az ismert felvételeken és az eredeti ritkításokon vizsgáltuk. Az eltolt rácsos próbát a paraméterek kiválasztása után futtattuk. A próbák ugyanazokból a felvételekből származnak. Az eredmény a belső geometria pontosságát méri, az abszolút GNSS-pontosságról és más helyszínekről külön mérés kell.

```powershell
dotnet $bin --stonex-deform $survey $lateralCsv $returns $stops $outputCsv --check-splits
dotnet $bin --stonex-deform $survey $lateralCsv $returns $stops $shiftedCsv --check-shifted
```

A kapcsolók elhagyásával csak a teljes pálya készül el. A négy sűrű pálya és az alappózok, valamint az eredeti csoportosítás húsz ritkított pályája ismétléskor bájtra egyezett. A `MultiScaleGnss` mód mind a négy felvétel korábbi eredményét változatlanul adta. Az RMS-ek számítását külön SVD-illesztéssel ellenőriztük. A teljes nyers feldolgozás az alkalmazásban a `STONEXSLAM <felvétel> <új kimenet> 0 0 DeformGnss` paranccsal érhető el. Az alapértelmezett mód változatlan.

## Robusztus vízszintes pályabecslés (2026-12-16)

A `RobustGnss` a teljes felvételeken az SN57/002 térbeli RMS-ét 1,99 cm-re, az SN56/004-ét 11,97 cm-re, az SN56/003-ét 6,69 cm-re csökkentette. A negyedik felvétel, az SN56/002 eredménye változatlan.

### Összehasonlítás a DeformGnss móddal

Minden sorban ugyanazok a tárcsák szerepelnek a két üzemmódban. Minden tárcsát külön kihagytunk a merev, egységnyi méretarányú EOV-illesztésből, majd a kihagyott tárcsa előrejelzési hibáját mértük. Az egység cm.

| Felvétel | Db | Vízszintes RMS | Magassági RMS | Térbeli RMS | Térbeli javulás |
|---|---:|---:|---:|---:|---:|
| SN56/002 | 7 | 11,76 → 11,76 | 13,84 → 13,84 | 18,16 → 18,16 | 0% |
| SN56/003 | 5 | 10,67 → 6,65 | 1,15 → 0,73 | 10,73 → 6,69 | 37,6% |
| SN56/004 | 6 | 16,21 → 10,56 | 8,47 → 5,64 | 18,30 → 11,97 | 34,6% |
| SN57/002 | 6 | 2,36 → 1,76 | 0,92 → 0,92 | 2,53 → 1,99 | 21,5% |
| Összesen | 24 | 11,45 → 8,84 | 8,62 → 8,01 | 14,33 → 11,93 | 16,8% |

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/robust_gnss_summary.csv) · [Tárcsák és előjeles hibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/robust_gnss_targets.csv)

### Irányfüggő korrekció

A döntés alapja a pályahossz, a fedettség, a vízszintes méretarány becsülhetősége és a félretett síkpárokon mért javulás. A motor nem olvas tárcsaazonosítót, bemért koordinátát vagy gyári pályát. Az új változat az illesztési síkpárokból közösen becsüli a helyzet- és szögnövekményeket. A helyzet előzetes szórásának és a szomszédos helyzetnövekmények különbségének névleges értékét 1-ről 2 mm-re növeltük. A szögsúlyozás és a korábbi elfogadási határok változatlanok.

- **Hosszú pálya.** A haladási irányt 20 m-es szórású simítással határozzuk meg. A helyi elfordulásokból számított elmozdulást hatszoros súllyal vesszük figyelembe, hozzáadjuk a helyi pontossággal súlyozott korábbi eltolást, majd csak a gravitációra és a haladási irányra merőleges összetevőt tartjuk meg. A korrekció simán telítődik a csomópontköz 1%-ánál, ami nagyjából 6 cm. Az előző megoldás magasságát és dőlését a megállásoknál rögzítjük, majd 20 méteren fokozatosan feloldjuk a kötést. Az SN57/002-n e kötés nélkül 1,70 cm-re nőtt volna a magassági RMS. A teljes útvonalon rögzített magasságú változatot a síkpárok ellenőrzése elvetette.
- **Rövid pálya, elfogadott helyi illesztéssel.** Az irányszög lassú változását 80 m-es szórású ablakkal becsüljük. Az ebből integrált vízszintes elmozdulás szorzója legfeljebb 2,5. Az egész pályán azonos szorzót csökkentjük, ha a korrekció megközelíti a félméteres határt. Az SN56/004-en ez az ág érvényesült.
- **Rövid pálya, csak elfogadott méretaránnyal.** Ha a helyi illesztés elbukik, a végponti trendtől megtisztított eltolásból kivonjuk a már becsült, haladási irányhoz kötött komponenst. A maradék vízszintes elmozdulással újraindítjuk a közös illesztést. Az SN56/003-on ez javított, a −1000 ppm-es méretarány-korrekció változatlan maradt. Az SN56/002-n a méretarány becslése sem volt elég megbízható, a bemeneti pálya maradt érvényben.

A megtartott korábbi helyi megoldást csak akkor cseréljük le, ha mind a robusztus veszteség, mind az összes félretett síkpár RMS-e, mind a legalább 12 m-es bázisok RMS-e csökken. A csak méretarány-korrekcióval induló ágban az új illesztésnek a méretarány után fennmaradó veszteséget több mint 20%-kal kell csökkentenie, és mindkét RMS-nek javulnia kell.

| Felvétel | Félretett síkpárok RMS-e (mm) | Hosszú bázisok RMS-e (mm) |
|---|---:|---:|
| SN57/002 | 14,39 → 14,06 | 23,32 → 22,15 |
| SN56/004 | 15,03 → 14,63 | 18,44 → 17,15 |
| SN56/003, a méretarány-korrekció után | 18,11 → 15,72 | 25,57 → 20,03 |

### Hatvan ritkítási próba

Mindhárom kiemelt felvételen tízszer az eredeti, tízszer a mindhárom tengelyen 0,5 méterrel eltolt rács szerint osztottuk csoportokba az illesztési síkpárokat. Minden próbában egy-egy csoportot kihagytunk, újrabecsültük a pályát, majd a nyers pontokból újra megkerestük a tárcsákat. A kiinduló pálya, az óraeltolás, a köztes IMU-mozgás és az ellenőrző síkpárok azonosak maradtak. A határokat a kerekítés előtti térbeli RMS-re alkalmaztuk.

| Felvétel | Cél (cm) | Eredeti rács (cm) | Eltolt rács (cm) | Együttes RMS (cm) | Cél alatt |
|---|---:|---:|---:|---:|---:|
| SN57/002 | <4 | 1,84–3,57 | 2,28–3,68 | 3,10 | 20/20 |
| SN56/004 | <15 | 11,69–13,98 | 10,60–14,28 | 12,36 | 20/20 |
| SN56/003 | <10 | 6,03–9,60 | 6,36–9,77 | 7,28 | 20/20 |

Az SN57/002-n a korábbi 17/20 helyett mind a húsz próba 4 cm alatt maradt. A legrosszabb érték 4,498-ról 3,677 cm-re csökkent. A legkisebb tartalék az SN56/003-on volt, ahol a legrosszabb próba 2,32 mm-rel maradt a 10 cm-es határ alatt.

[Összesített ritkítások](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/robust_gnss_splits.csv) · [SN57/002](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_002_robust_splits.csv) · [SN56/004](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_robust_splits.csv) · [SN56/003](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_003_robust_splits.csv)

### További ellenőrzések és korlátok

- **SN57/002.** A hat egyedi hiba közül öt csökkent. A 19-es tárcsa hibája 1,32-ről 2,35 cm-re nőtt. A legnagyobb hiba a 27-esé, 3,10 cm. A páros és páratlan pásztázásokkal külön megismételt tárcsakeresés 2,05 és 1,84 cm térbeli RMS-t adott. Két tárcsa együttes kihagyásakor a 15 párból 11 javult, a 30 előrejelzés RMS-e 2,83 → 2,30 cm. [Páronkénti eredmények](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_robust_pairs.csv)
- **SN56/004.** A 20–28 távolság hibája +13,97 cm-ről +0,06 cm-re csökkent. Ugyanakkor a 15 távolságból csak hat javult, az összes távolsághiba RMS-e 11,00-ről 11,40 cm-re nőtt. A 24-es tárcsa térbeli hibája 14,55-ről 17,18 cm-re emelkedett. A gyenge 26-os és a külön ellenőrzött, bizonytalan 27-es továbbra is kimarad. [Távolsághibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_robust_distances.csv)
- **SN56/003.** A változatlan öttárcsás készlet legnagyobb egyedi hibája 10,59 cm a 20-as tárcsán. A készleten kívüli, külön visszamért 27-es hibája 42,95-ről 47,68 cm-re nőtt. Az öt tárcsa eredménye így nem jellemzi egyformán a teljes területet.

A tárcsák és a gyári pálya csak az ellenőrzésben szerepelnek. Az ismert felvételek és mindkét korábbi ritkítási beosztás eredményeit felhasználtuk a módszerváltozatok összehasonlításakor. A 60 próba a három felvétel érzékenységét méri. Új helyszínen és abszolút GNSS-koordinátákban a pontosságot külön kell igazolni.

### A robusztus mérés megismétlése

A mentett `LateralGnss` pályákat, a mintavételezett LiDAR-adatokat és az eredeti IMU-fájlokat használtuk. A teljes pontfájlokból történő visszakeresést befoglaló gömbbel gyorsítottuk. A három kiemelt teljes felvételen a szokásos tárcsakeresővel megismételt mérés bájtra azonos eredményt adott. A kihagyásos hibákat második, SVD-alapú számítással ellenőriztük. A négy teljes pálya, az alappózok és a 60 ritkított pálya megismételve bájtra egyezett.

```powershell
dotnet $bin --stonex-robust $survey $lateralCsv $returns $stops $outputCsv --check-splits
dotnet $bin --stonex-robust $survey $lateralCsv $returns $stops $shiftedCsv --check-shifted
```

A két parancs külön kimeneti fájlnevet igényel a két sorozat megőrzéséhez. A teljes nyers feldolgozás az alkalmazásban a `STONEXSLAM <felvétel> <új kimenet> 0 0 RobustGnss` paranccsal érhető el. Az alapértelmezés változatlan.

## Lokális méretarány és magassági sodródás együttes javítása (2026-12-16)

A `StrainGnss` mind a négy teljes felvételen a kitűzött térbeli RMS-határ alá került. Az SN57/002 hat tárcsáján 1,15 cm, a négy felvétel 24 tárcsáján együttesen 6,78 cm az RMS. A korábbi változatokkal alig változó SN56/002-n a magassági RMS 13,84-ről 5,25 cm-re csökkent.

### Visszamérés a korábbi tárcsakészleteken

A nyíl a `RobustGnss` és az új `StrainGnss` eredményét kapcsolja össze. A táblázat centiméterben adja meg az RMS-t. Minden tárcsát külön kihagytunk a merev, egységnyi méretarányú EOV-illesztésből, majd a többi alapján határoztuk meg a kihagyott tárcsa hibáját. Az összesítés tárcsánként azonos súlyt használ.

| Felvétel | Db | Vízszintes RMS | Magassági RMS | Térbeli RMS | Térbeli javulás |
|---|---:|---:|---:|---:|---:|
| SN56/002 | 7 | 11,76 → 7,97 | 13,84 → 5,25 | 18,16 → 9,54 | 47,4% |
| SN56/003 | 5 | 6,65 → 5,09 | 0,73 → 0,70 | 6,69 → 5,14 | 23,2% |
| SN56/004 | 6 | 10,56 → 7,10 | 5,64 → 1,92 | 11,97 → 7,36 | 38,6% |
| SN57/002 | 6 | 1,76 → 1,06 | 0,92 → 0,46 | 1,99 → 1,15 | 42,1% |
| Összesen | 24 | 8,84 → 6,07 | 8,01 → 3,02 | 11,93 → 6,78 | 43,2% |

[Összesített RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/strain_gnss_summary.csv) · [Tárcsák és maradékhibák](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/strain_gnss_targets.csv)

### Két térbeli beosztás, felvételenként húsz ritkítás

Az eredeti 1 m-es rács és a mindhárom tengelyen 0,5 m-rel eltolt rács szerint is tíz csoportba osztottuk az illesztési síkpárokat. Minden pályát egy-egy csoport kihagyásával becsültünk újra. A célértéket a kerekítés előtti térbeli RMS-sel vetettük össze. Az együttes RMS az adott felvétel húsz próbájának valamennyi tárcsahibájából készült.

| Felvétel | Cél (cm) | Eredeti rács (cm) | Eltolt rács (cm) | Együttes RMS (cm) | Cél alatt |
|---|---:|---:|---:|---:|---:|
| [SN56/002](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_002_strain_splits.csv) | <15 | 7,87–10,44 | 8,50–10,61 | 9,69 | 20/20 |
| [SN56/003](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_003_strain_splits.csv) | <8 | 4,71–6,46 | 4,55–6,80 | 5,43 | 20/20 |
| [SN56/004](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_strain_splits.csv) | <10 | 6,80–9,11 | 6,80–8,87 | 7,72 | 20/20 |
| [SN57/002](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_002_strain_splits.csv) | <3 | 1,88–2,76 | 2,18–2,87 | 2,41 | 20/20 |

Mind a [80 ritkítás](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/strain_gnss_splits.csv) teljesítette a kitűzött RMS-határt. A legkisebb tartalék az SN57/002-n volt, az eltolt rács 2-es csoportjának kihagyásakor 2,866 cm lett a térbeli RMS.

### Az SN57/002 részletei

A teljes felvétel hat egyedi hibája közül öt csökkent. A 45-ös tárcsa hibája 0,52-ről 0,97 cm-re nőtt. A korábban leggyengébb 27-esé 3,10-ről 0,73 cm-re csökkent. Az új maximum a 19-es tárcsán 1,58 cm. A sűrű pálya helyett az alappózokkal 1,10 cm, külön a páros és páratlan pásztázásokból 1,06 és 1,19 cm az RMS.

Az egyszerre [két tárcsát kihagyó vizsgálatban](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn57_strain_pairs.csv) 15 párból 14 javult. A 30 előrejelzés RMS-e 2,30-ról 1,46 cm-re csökkent. A 49–3 pár együttes kihagyásával 3,36 cm lett az RMS, így ezen a szigorúbb ellenőrzésen egy pár meghaladta a 3 cm-t.

Az első változat 12/20 próbán maradt 3 cm alatt. A síkpárok súlyára való érzékenység figyelembevétele 19/20 eredményt adott. A kanyarokban alkalmazott irányfüggő korrekcióval és a helyi változás korlátozásával sikerült a huszadik próbát is a határ alá vinni.

### Az SN56 felvételek részletei

- **SN56/002.** A korábbi egységes méretarány-korrekció a hosszú síkpárokon mindössze 0,06%-os veszteségcsökkenést ért el. A helyi megoldás a teljes ellenőrző halmaz veszteségét 0,23672-ről 0,18093-ra csökkentette. A 28-as tárcsa magassági maradéka +35,17 → +6,76 cm. A legnagyobb egyedi térbeli hiba a 20-asé, 16,02 cm. A külön ellenőrzött 27-es térbeli hibája 9,85 → 8,27 cm.
- **SN56/003.** Az öttárcsás mérésben a 20-as térbeli hibája 10,59-ről 3,83 cm-re csökkent. A 24-esé 5,59-ről 7,26 cm-re nőtt. Az öt tárcsán kívül, külön vizsgált 27-es eltérése 47,68-ról 54,26 cm-re nőtt. A kis RMS nem terjeszthető ki a teljes felvételre további ellenőrzés nélkül.
- **SN56/004.** A 15 tárcsapárból 11 távolsághibája javult. A térbeli távolsághibák RMS-e 11,40 → 6,11 cm, a 24–25 távolság hibája −16,75 → −9,58 cm. A 20–28 távolság hibája +0,06 → −2,78 cm. A 24-es tárcsa 10,03 cm-es egyedi hibája kissé meghaladja a 10 cm-es RMS-célt. A korábban is gyenge 26-os és a külön vizsgált, bizonytalan 27-es továbbra sem része a hatpontos ellenőrzésnek. [Páronkénti távolságok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_004_strain_distances.csv)

### Az eljárás

A `StrainGnss` a `RobustGnss` becsléseiből indul ki. A pályára tett korrekciók számításához kizárólag szenzoradatokat használ. A rövid és hosszú útvonalakat továbbra is a 960 m-es határ különíti el. A kód a [helyi korrekciók](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexLocalStrain.cs) és a [közös pályaillesztés](../Source/CloudScope.Core/Loading/Stonex/Research/Trajectory/StonexSubmapSolver.cs) fájljaiban található.

**Rövid pályák.** Az egymást követő, körülbelül 6 m-re lévő csomópontok eltoláskülönbségét a vízszintes érintőre vetítjük, majd elosztjuk a csomópontközzel. A kapott előjeles relatív hosszváltozást 40 m-es szórású Gauss-szűrővel simítjuk. A korrekciót a pálya tényleges vízszintes lépésein integráljuk. Így külön kezelhető két szakasz megnyúlása és rövidülése akkor is, ha a teljes hossz alig változik.

A magassági változás a durva rács helyi elfordulásaiból származik. A környező szakaszok súlya a kanyarodástól és a síkillesztés szórásától függ. A két végpont közötti lineáris trendet eltávolítjuk. Az induló korrekció attól függ, hogy a korábbi megoldás melyik része ment át az ellenőrzésen.

| Meglévő támpont | Hosszkorrekció szorzója | Magassági szorzó | Magassági simítás szórása | A vizsgált felvétel |
|---|---:|---:|---:|---|
| Teljes helyi megoldás | 1 | 0,75 | 40 m | SN56/004 |
| Kiegészítő vízszintes illesztés | 0,25 | 0,25 | 80 m | SN56/003 |
| Csak a kiinduló pálya és a gravitáció | 0,5 | 0,75 | 80 m | SN56/002 |

A második esetben a simított iránytól való helyi eltérést is integráljuk. A harmadikban a lassú elfordulásból becsüljük a vízszintes sodródást, miközben az elutasított egységes méretarány-korrekció továbbra is kikapcsolva marad.

**Hosszú pálya.** A haladási irányhoz kötött hosszkorrekciót a finom és durva rács elfordulásainak eltéréséből becsüljük, és a síknormálisokkal legjobban meghatározott vízszintes irányra vetítjük. A helyi magassági sodródást 20 m-es környezetben az elfordulások függőleges hatásából számítjuk. A motor egy második egyenletrendszerrel becsüli, hogy a síkpárok súlyának változása mennyire módosítaná a megoldást. A súlyváltozás a sík erőkarjától, szórásától és az azt alátámasztó pásztázások számától függ. A 40 és 240 m-es simítás közötti különbség segít elkülöníteni a helyi változást a hosszabb távú alaktól.

**Elfogadás.** A helyzet- és szögnövekményeket együtt, három újrasúlyozott lépésben becsüljük. Az elfogadott előző megoldáshoz képest a félretett síkpárok robusztus veszteségének, összesített RMS-ének és a legalább 12 m-es bázisok RMS-ének egyaránt csökkennie kell. Ha korábban nem volt elfogadott helyi korrekció, a kiinduló pályához képest 20%-nál nagyobb veszteségcsökkenés és mindkét RMS javulása szükséges. A korábbi geometriai korlátok érvényben maradtak.

A hosszú pálya végső változata külön számolja a kanyarokban a finom rács 10 m-es környezetében adódó keresztirányú elmozdulást, és csökkenti a két rácsról egyaránt átvitt hosszkorrekciót. A túl nagy helyi változást a szomszédos csomópontok között osztjuk el, a két végpont elmozdítása nélkül. A simítás után is ellenőrizzük az 1%-os korlátot.

| Felvétel | Félretett síkpárok RMS-e (mm) | Legalább 12 m-es bázisok RMS-e (mm) |
|---|---:|---:|
| SN56/002 | 22,93 → 19,48 | 32,75 → 25,71 |
| SN56/003 | 15,72 → 15,55 | 20,03 → 19,31 |
| SN56/004 | 14,63 → 14,41 | 17,15 → 16,26 |
| SN57/002 | 14,06 → 13,64 | 22,15 → 20,51 |

### Értelmezés és megismétlés

A gyári pályának és a bemért koordinátáknak a tárcsák visszakeresésében és az eredmény ellenőrzésében volt szerepük. A pályabecslő egyiket sem kapja meg. A módszer és a súlyok kiválasztásakor az ismert felvételek tárcsahibáit és mindkét ritkítási beosztás eredményeit is felhasználtuk. A ritkítások így fejlesztési érzékenységvizsgálatok. Az új helyszínen elérhető és az abszolút GNSS-pontosság külön mérést igényel.

A mérés a mentett `LateralGnss` pályákról indult a korábbi mintavételezett LiDAR-adatokkal és az eredeti IMU-fájlokkal. A teljes pontfájlokból újra megkerestük a tárcsákat. A 80 próbában a kiinduló pálya, az óraeltolás, a köztes mozgás és a félretett síkpárok rögzítve maradtak. A kihagyásos hibákat külön SVD-számítással is újraszámoltuk. A négy teljes pálya és mind a 80 ritkított pálya újrafuttatva bájtra egyezett. A gyorsított és a szokásos tárcsakereső a négy teljes felvételen azonos eredményt adott.

```powershell
dotnet $bin --stonex-strain $survey $lateralCsv $returns $stops $outputCsv --check-splits
dotnet $bin --stonex-strain $survey $lateralCsv $returns $stops $shiftedCsv --check-shifted
```

A két kimenethez eltérő fájlnevet használjunk. A teljes nyers feldolgozás az alkalmazásban a `STONEXSLAM <felvétel> <új kimenet> 0 0 StrainGnss` paranccsal érhető el. Az alapértelmezett mód változatlan.

## További gyári adatok a felvételek mellett

Az SN56/002 GOpost-projekt `Ultra_teszt_leNORTK/temp/IMUPOS.bin` állománya 106 603 darab 176 bájtos rekordot tartalmaz. Egy rekord 22 little-endian `float64` értékből áll. A medián mintaköz 4 ms. A rekord első mezője a hét másodperce, az 1–3. index a `yaw, pitch, roll` radiánban, a 4–6. index a térképrendszerbeli sebesség, a 7–9. index a pozíció. A sebességet 100 ms-on differenciált pozícióval ellenőriztük, tengelyenként 0,005–0,009 m/s RMS-eltéréssel. A gyártó kézikönyve az `HF_odometry.txt` állományt nagyfrekvenciás odometriaként, az `optimised_odometry.txt` állományt optimalizált odometriaként írja le. [GOpost kézikönyv](H:/_STONEX/X200GO_szoftverek/GOpost_UserGuide.pdf)

Az `IMUPOS.bin` és az `HF_odometry.txt` időpontjai pontosan egyeznek. A pozíciók eltérése legfeljebb 0,5 mm tengelyenként, ami megfelel a szöveges export kerekítésének. A bináris Euler-szögek ugyanazt a forgatást adják, mint a szöveges fájl `w,x,y,z` kvaterniója. Az Ultra végső pályája és a nagyfrekvenciás állomány a 469 közös gyári időponton az eredeti világkoordinátákban 1,14 mm pozíció- és 0,044° orientációs RMS-eltérést adott. A nagyfrekvenciás állomány így az Ultra pálya sűrű orientációs és sebességi ellenőrzésére használható.

A 10–12. index giroszkópbiasra utal. Az értéküket levonva a nyers, testkoordinátás giroszkópjelből 1785 mozgó, 100 ms-os ablakban a gyári forgássebességhez mért Y tengelyű medián abszolút eltérés 0,000949-ről 0,000475 rad/s-ra csökkent. A Python állapotnapló 2132 közös időpontján a három gyári mező mediánja `[+0.000398, -0.000834, +0.000056]`, a Python giroszkópbiasáé `[+0.000445, -0.000848, +0.000007]` rad/s. Ez a három mező lehetséges szerepét támasztja alá. A teljes belső fájlséma és a 13–21. index jelentése továbbra is tisztázandó.

Az öt nyers felvétel `slam_calib.yaml` fájlja bájtra azonos. A kamera transzformációi és a LiDAR–IMU eltolás mellett egy 3268 bájtos kódolt kalibrációs blokkot tartalmaz. Az Ultra naplója ezt V2-es kódként ismeri fel. A jelenlegi CloudScope-olvasó a fájl ujjlenyomatához választja a mért szenzorprofilt. A V2 blokk mezőinek kiosztása ismeretlen.

Az SN57/002 két `h265` kamerafolyamának eleje FFmpeg-gel dekódolható, 3000 × 3000 képponttal és névlegesen 15 képkocka/s sebességgel. Mindkét `.ts` állomány 34 416 szöveges képidőt tartalmaz. Az időpontok páronként legfeljebb 0,48 ms-ra térnek el. Mindkettőben egy azonos helyen ismétlődő időbélyeg van. A [videós színezés](StonexFeldolgozas.md) kihagyja a bizonytalan expozíciókat. A belső paraméterek és a finomított transzformációk a `slam_calib.yaml` fájlban vannak. A `pano_calib.yaml` címkeazonosítókat és képi pontokat tartalmaz. [Stonex X200GO termékoldal](https://www.stonex.it/product/x200go-slam-laser-scanner/)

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
