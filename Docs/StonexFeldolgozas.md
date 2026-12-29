# Stonex GO feldolgozás és videós színezés

2026. december 16. • X200GO • SN56/002, SN56/003, SN56/004 és SN57/002

## Mit lehet új felvételre átvinni?

**Új mérésnél először a `STONEXINFO` parancsot futtasd.** Megmutatja a nyers fájlokat, a GNSS-megoldások típusát, az ismert rögzítési profil egyezését és a kamerák időbélyegeinek állapotát. A fájl megléte és a helyes fejléc önmagában még nem igazolja a teljes adatsor épségét.

| Feladat | Parancs vagy mód | Érvényesség |
|---|---|---|
| Gyári eredmény megnyitása | `OPENSTONEX` | A meglévő LAS/LAZ részek betöltése és közös koordinátarendszerben való megjelenítése tesztelt funkció. A pontosságot az elkészült felmérés határozza meg. |
| Nyers fájlok leltára | `STONEXINFO` | A [megismert formátumokra](StonexX200GO_Fajlleltar.md) használható. A méretet a fájlrendszerből vesszük. Az SN57/002 leírófájlja például 2048 bájtot ír a 18 759 028 684 bájtos LiDAR-fájlhoz. |
| Kísérleti alapmódszer | `Lidar` (alapértelmezés), `Gyro` | Az ismert SLAM200 fájlformátum és a saját YAML szükséges. A két mód a bemért rögzítési profil nélkül is fut. A nyalábszögek alapból névlegesek. |
| Önálló tengelykalibráció | `STONEXCALIBRATE`, `STONEXSLAM … Auto` | Kísérleti. A [műszerprofil nélküli eljárás](StonexCalibration.md) két álló söprésből becsüli a tengelyt. Mozgásból ellenőrzi a [LiDAR–IMU tájolást, fizikai eltolást és időszinkront](StonexLidarImu.md). |
| X200GO gyári geometria | `STONEXSLAM … FactoryYaml` | Kísérleti. A [YAML szerinti rögzítés](StonexFactoryYaml.md) a felvétel négy kalibrációs mezőjét és a fej becsült azimut-nullpontját használja. A `Calibrated` móddal összevetve a helyi és a pályapontosság eltérően változik. |
| X200GO pályafúzió | `STONEXSLAM … FactoryGnss` | [Kísérleti járműves módszer](StonexFactoryGnss.md). A gyári YAML-geometriából indul. A megállások, az IMU és az RMC adatai alapján ellenőrzi a korrekciókat. |
| Rögzítési profilt igénylő kísérlet | `Calibrated`, `Timed`, `TwoPass`, `Vehicle`, `VehicleTurn`, `ReverseVehicle`, `Surface` | Saját helyi profil vagy az X200GO2601217 beépített profilja. A járműmodellek merev rögzítést feltételeznek. |
| Ugyanezeken a méréseken fejlesztett változatok | A bemért profilt használó `Gnss` végű módok, köztük a `StrainGnss` | Járműves kísérletek. A négy felvétel közös műszerrel készült, a paraméterválasztás során a tárcsaeredményeket is ismertük. |
| Videós színezés | `STONEXCOLOR` | Kísérleti. A fenti bemért műszerprofilhoz és a felvétel tényleges rögzítéséhez illő kameramaszk kell. |

A `STONEXMODES` felsorolja a 3 alapmódot és a [25 kutatási módot](../Source/CloudScope.Core/Loading/Stonex/Research/StonexResearchModes.cs). A felület és a parancssori visszajátszás ugyanazt a [módlistát](../Source/CloudScope.Core/Loading/Stonex/Slam/StonexSlamModes.cs) használja. A külön diagnosztikai próbák a parancssori ellenőrzőprogramban maradtak. A `VehicleTurnDenseGnss` ott továbbra is csak pályát ment. A [módszerek részletes leírása](OpenPointcloudIntegration.md#stonex-surveys) és a [mérési napló](StonexExternalSlamBenchmark.md) őrzi a korábbi kísérleteket.

**Még nincs független adatokon igazolt, általános saját SLAM-mód.** A négy nyers könyvtárban ugyanaz a `slam_calib.yaml`. A [profilválasztás](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexDeviceProfile.cs) ellenőrzi a sorozatszámot és a fájl teljes SHA-256 lenyomatát. A helyi `cloudscope-calibration.json` elsőbbséget élvez. Hibáját a program jelzi. Az egyező lenyomat sem garantálja, hogy a jármű ugyanott látszik.

A `StrainGnss` futás közben szenzoradatokat használ, a bemért tárcsák koordinátái nem kerülnek a pályabecslésbe. A 960 m-es útvonalhatár és a korrekciós súlyok általánosíthatósága viszont nyitott. A [korábbi térbeli RMS](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/strain_gnss_summary.csv) sorrendben 9,54, 5,14, 7,36 és 1,15 cm volt a négy fenti mérésen. A tárcsánként kihagyásos merev illesztés és a [80 ritkítás](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/strain_gnss_splits.csv) ugyanazokra a felvételekre épült. Az általánosíthatóságot előre rögzített paraméterekkel, új helyszínen, másik műszeren és eltérő GNSS-fedettség mellett kell vizsgálni. A tárcsák maradjanak kizárólag az utólagos értékelésben.

## Színezés a CloudScope-ban

Az FFmpeg futtatható állománya legyen a `PATH`-on. A két eredeti videó és a két időfájl a nyers könyvtár `COLOR_CAM` almappájában legyen. Helyi, méteres, **ugyanebből a mérésből a bemért rögzítéssel** számított pályát válassz. Az új pályák mellett a `stonex-frame.json` rögzíti a koordinátarendszer típusát és a kalibráció lenyomatait. Tartsd együtt a fájlokat. A színező elutasítja az eltérő profilt és a jelölt `Lidar`, `Gyro` és `Auto` pályákat. A fájl nem azonosítja az azonos műszerrel készült felvételeket egymás között. Régi, jelöletlen CSV-nél a teljes ellenőrzés a kezelő feladata. Gyári bináris pálya és georeferált LAS nem alkalmas közvetlen bemenetnek.

```text
STONEXINFO "D:\SN_00056\SLAM_PRJ_004"
STONEXMODES
STONEXSLAM "D:\SN_00056\SLAM_PRJ_004" "D:\Munka\proba" 21 3 Calibrated
```

A háttérben futó pályaszámítás befejezése után indítsd a színezést. Ha van `continuous_trajectory.csv`, érdemes azt választani a sűrűbb időbeli mintavétel miatt.

```text
STONEXCOLOR "D:\SN_00056\SLAM_PRJ_004" "D:\Munka\proba\trajectory.csv" "D:\Munka\proba\rgb.ply" 22 1
```

Az utolsó két szám a kezdés az első LiDAR-csomagtól és az időtartam másodpercben. Az alapérték 0 és 30, a 0 hossz a felvétel hátralévő részét kéri. A program új PLY-t készít, meglévőt nem ír felül. A mentés után az `OPENPLY` paranccsal nyitható meg. A videókat az elejüktől kell dekódolni, így a késői kezdés is időigényes lehet. Egy millió pont körülbelül 18 MB a lemezen, a néző memóriában dolgozik. Érdemes rövid szakaszon kezdeni.

A fenti példát a néző nélkül is lefuttattuk. A 15 pózos pálya középső másodpercében 392 462 pontból 277 498 kapott videós színt (70,71%). A térkép és a színezett PLY pontszáma eltérhet, mert a színezés a nyers adatokat a térkép ritkítása nélkül olvassa újra.

```powershell
$cli = "Source/CloudScope.CommandChecks/bin/Release/net11.0/CloudScope.CommandChecks.dll"
$raw = "D:\SN_00056\SLAM_PRJ_004"
$out = "D:\Munka\masodik_proba"
dotnet $cli --stonex-info $raw
dotnet $cli --stonex-replay $raw $out 21 3 Calibrated
dotnet $cli --stonex-color $raw "$out/trajectory.csv" "$out/rgb.ply" 22 1
```

### A jármű kitakarása

A beépített [alapmaszk](../Source/CloudScope.Core/Loading/Stonex/Calibration/Profiles/vehicle-mask.json) a két eredeti halszemképen külön zárja ki a karosszériát, a tartót és a belógó kábelt. A program a mintavétel előtt a képpont helyét ellenőrzi. Az útfestés és más fehér tárgyak színe megmaradhat. A maszk a színforrást korlátozza, a jármű LiDAR-pontjait nem távolítja el.

1. A tároló gyökérkönyvtárából készíts helyi előnézetet. Python 3 és FFmpeg kell hozzá. Az opcionális `--frame` az egyes videók nullától induló képsorszáma, így eltérő kamerakezdésnél a két kép időpontja eltérhet.

   ```powershell
   python scripts/stonex_vehicle_mask.py "D:\SN_00056\SLAM_PRJ_004" "D:\Munka\maszk.html" --frame 0
   ```

2. Nyisd meg a HTML-t böngészőben. A piros mező kizárt terület. Húzd a fehér csúcsokat úgy, hogy a jármű széle és a kábel ráhagyással belül maradjon. A HTML a két képet is tartalmazza, helyben használható.
3. A **Maszk letöltése** gombbal mentsd a fájlt a nyers mérés `COLOR_CAM/vehicle-mask.json` útvonalára. Ez teljesen felülírja az alapmaszkot az adott felvétel feldolgozásakor. Ellenőrizd a körvonalat egy későbbi képkockán is. A beépített maszk csak a beépített profilhoz választható ki automatikusan. Ismeretlen műszernél vagy helyi profilnál saját maszk szükséges. A szerkesztő ilyen esetben meglévő maszk hiányában az egész képet pirossal zárja ki. Mindkét kamerán állítsd be a ténylegesen takart részt.
4. A `corcam_1` és `corcam_2` kulcs alatt egy vagy több egyszerű sokszög szerepel. A normalizált `[x,y]` pároknál a bal felső sarok `[0,0]`, a jobb alsó `[1,1]`. A raszterizálás egy képponttal bővíti a takarást. Hibás vagy üres sokszögnél a színezés leáll.

### Idő és vetítés

- A két `.ts` sorai az eredeti képsorszámokhoz tartoznak. Az SN56 három felvételén 6580/6579, 7072/7071 és 4801/4800 időbélyeg van. A második kamera kb. 66,7 ms-mal később indul. Az SN57/002-n mindkét oldalon 34 416 sor és egy ismétlés van. Az ismételt időhöz tartozó képeket kihagyjuk, a további sorszámok megmaradnak.
- A hétkezdetet az első LiDAR-időhöz legközelebbi UTC-hét alapján választjuk. Az SN56/004 első 1350 képén a szürkeárnyalatos képkülönbségek és a mozgás korrelációja így 0,93, a két 18 másodperces eltolt próbán 0,14 és −0,21 volt. Ez a másodperces nagyságrendet támasztja alá. Az expozíció pontos késése még ismeretlen.
- A program a nyers visszaverődéseket olvassa újra, mert a térképi PLY-ból hiányzik a mérési idő. A lövés és a képfelvétel pillanatára interpolálja a pozíciót és a kvaterniót. A pályán kívüli és a 250 ms-nál nagyobb hézagba eső visszaverődéseket kihagyja. A két kamera időbélyegeit külön kezeli.
- A `slam_calib.yaml` fájlban a `camera_instrinsic_parameters_*` névben valóban szerepel az extra „s”. A megfigyelt 2-es modellnél a vetítési sugár a tengelytől mért szög negyedfokú, a szög négyzetében értelmezett korrekcióját használja. A `T_imu2*cam*_refine` mátrixokkal a mért testkoordinátából a kamerába a `Rᵀ(p − t)` irány illeszkedett az ellenőrzött képeken. A perem 1,5 radiánon túl kimarad. Ez kísérleti értelmezés.
- Az [új színező](StonexVideoLandmarks.md) először a korrigált képidő alapján a mérés előtti és utáni 450 ms-ból választ. Ahol így nem talál színt, legfeljebb 3 másodpercre kiterjeszti a keresést mindkét irányban. Ehhez a kért határokon kívül is szükség lehet pályára, képekre és a takarásvizsgálathoz LiDAR-adatokra. A járműmaszk és a mélységvizsgálat után legfeljebb öt jelöltből választ tényleges képpontszínt. Ha nincs alkalmas kép, a pont szürke intenzitásértéket kap. A PLY az RGB mellett az `intensity`, `color_valid` (0 vagy 1) és `camera` (0, 1 vagy 2) mezőket őrzi. Az `OPENPLY` az RGB-t és az intenzitást jeleníti meg. A külön jelzők külső ellenőrzésre használhatók.

## Többképes visszamérés

A [belső kalibráció ellenőrzése](StonexPanoCalibration.md) elkülöníti a panoráma jelölőit és a nyers kameraképek koordinátáit. A vizsgált alternatív halszemmodellek nem javítottak következetesen, ezért a színező a gyári belső paramétereket használja.

Az [új visszamérésben](StonexVideoLandmarks.md) 1 350 543 azonos pontból 1 268 898 kapott képi színt (93,95%). Az [első többképes mérésben](StonexVideoCalibration.md) 1 135 045 pont (84,04%), az egyképes eljárással 982 648 pont (72,76%) volt színes. Az alapértelmezett kameraillesztés a korábbi profil maradt. A tereptárgyakra számított próbaváltozatokkal a 3 pixeles cél nem teljesült.

## Korábbi egyképes próba más időablakokon

A korábban számított sűrű `StrainGnss` pályákat és a beépített maszkot használtuk. A szakaszok egy másodpercesek. Az SN56/004-en a jármű közben körülbelül 1,1 métert haladt. Az eredmény mind a négy fájlban tartalmazta az összes pályával lefedett, a nyers olvasó által elfogadott pontot.

| Mérés | Idő (s) | Pont | 1. kamera | 2. kamera | Csak intenzitás | Maszkolt vetítés | RGB-lefedettség |
|---|---:|---:|---:|---:|---:|---:|---:|
| SN56/002 | 1–2 | 119 418 | 41 756 | 47 600 | 30 062 | 23 637 | 74,83% |
| SN56/003 | 1–2 | 352 066 | 114 597 | 150 882 | 86 587 | 61 810 | 75,41% |
| SN56/004 | 21–22 | 382 610 | 108 994 | 177 413 | 96 203 | 66 751 | 74,86% |
| SN57/002 | 1–2 | 307 591 | 107 060 | 124 610 | 75 921 | 44 691 | 75,32% |

A maszkolt vetítések száma kameránkénti elutasításokat mér. Egy másik kamerán használható pont is belekerülhet. A korábbi próbán a legközelebbi, 40 ms-on belüli képet használtuk, mélységvizsgálat nélkül. Az első három álló mintát és az SN56/004 indulását tartalmazó táblázat közvetlenül nem hasonlítható össze az új mozgó szakaszok eredményeivel.
