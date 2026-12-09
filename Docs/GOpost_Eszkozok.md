# A GOpost telepítés parancssori eszközei

Ez a leírás a `C:\Program Files\GOpost\GOpost` telepítés (GOpost 2.5.1) önállóan futtatható programjait és ismert paraméterkészletüket gyűjti össze. A forrásaink:

- a programok saját súgó- és hibaüzenetei (`--help` vagy paraméter nélküli indítás);
- a futásnaplókban rögzített hívások;
- a verzióadatok;
- a futtatható állományokba ágyazott, olvasható kapcsolónevek.

A gépi kódot nem fejtettük vissza. A szerepeket a nevekből, a kimenetekből és a mellékelt könyvtárakból következtettük ki. Ahol egy jelentés csak feltételezés, azt jelöljük.

A grafikus programok (`GOpost.exe`, `3DGS.exe`, `licenceGui.exe`, `nvc.exe`, `assistant.exe`, `ucc.exe`) `--help` hatására ablakot nyitnak. Ezeket nem érdemes parancssori próbára indítani.

## SLAM-motorok (`slamtool\`)

A motorok vékony indítóprogramok (2–3 MB). Az algoritmus a mellettük lévő `FmSlamAlg*.dll`-ben van, amely GTSAM-ot, Ceres-t és PCL-t használ. Kimenetük a `--outcome-path` alá kerül: `optimised_<időbélyeg>.bin` (pózok), `.las`, `IMUPOS.bin`, `output.yaml`, napló és `SLAM-TEMP-*` munkamappa. Súgójuk nincs. A `--help` kimeneti mappának értelmeződik, ezért „Create outcome directory fail!” hibát ad.

| Program | Naplóbeli verzió | Szerep |
| --- | --- | --- |
| `SlamCoreV1.exe` | `Release V5 20251106-1515` | Az X200GO gyári motorja. A GOpost ezt hívja, eredménye bájtra megegyezik a GOpost-projektével. |
| `SlamCoreV1_uav.exe` | V5 | Drónos változat (feltételezés a név alapján). |
| `SlamCoreV2.exe`, `SlamCoreV2-old.exe`, `SlamCoreV2-V60.exe` | V6 | Más eszközgeneráció vagy -típus változatai. |
| `SlamCoreV3.exe`, `SlamCoreV4.exe` | `Release Tunnel V3/V4` | Alagúti változat, az X200GO-felvételen kb. 15× lassabb. |
| `SlamCoreP3D.exe` | V5 | P3D eszköztípus (feltételezés). |

### Közös kapcsolókészlet

Mindegyik `SlamCore*` ugyanezt a 21 kapcsolót ismeri. A gyári hívás az Ultra projekt naplójából (`temp/log_*.log`, `I input:` sor) származik:

```
SlamCoreV1.exe --data-path <felvétel mappa>/ --lidar <..._SLAM_Pandar_0002_0.fmlidar> --imu <..._Hp_Imu.fmimr> --raster <..._Ec_Data.fmraster> --calib slam_calib.yaml --outcome-path <kimeneti mappa>/ --time-offset 1 --duration 0 --range-min 0.300 --range-max 100.000 --stable-level 1
```

A motort a `slamtool` mappából kell indítani, mert relatív úton olvassa a `config\` állományait.

| Kapcsoló | Érték | Ismert hatás |
| --- | --- | --- |
| `--data-path` | mappa, záró `/`-rel | A nyers felvétel mappája. A többi bemeneti fájlnév ehhez relatív. |
| `--lidar` | fájlnév | `.fmlidar` LiDAR-adat. |
| `--imu` | fájlnév | `_Hp_Imu.fmimr` IMU (1 kHz). |
| `--raster` | fájlnév | `_Ec_Data.fmraster` rotorjeladó. |
| `--calib` | fájlnév | `slam_calib.yaml` eszközkalibráció. |
| `--outcome-path` | mappa, záró `/`-rel | Kimeneti mappa, a motor létrehozza. |
| `--time-offset` | s | Az adatfolyam elejéből kihagyott idő. Gyári érték 1. A `0` kis eltérést ad. |
| `--duration` | s | A feldolgozott hossz, `0` = a teljes felvétel. |
| `--range-min` | m | Legkisebb használt LiDAR-távolság. Gyári érték 0,3. |
| `--range-max` | m | Legnagyobb használt LiDAR-távolság. Gyári érték 100. A 30 m jelentősen rontott. |
| `--stable-level` | egész | Az álló induló szakasz felismerésének szigorúsága. A 0–3 értékek az SN56/002-n bájtra azonos eredményt adtak. Érvénytelen értékre „record stable level %d invalid!” a válasz. |
| `--loop-err-max` | m | Hurokzárás elfogadási hibahatára. |
| `--loop-score-min` | 0–1 | Hurokzárás minimális illeszkedési pontszáma. `1.0 / 0.1` mellett 5 hurok keletkezett az SN56/002-n, a gyári beállítás 0-t ad. |
| `--rtk-path` | út | GNSS/RTK bemenet a pályaoptimalizáláshoz. A gyári hívás nem adja meg, és a készüléken futó feldolgozás naplója „rtk opt fail” üzenetet ír. |
| `--start-same-to-end` | – | Feltehetően kényszer, hogy a pálya ugyanott ér véget, ahol indult. Nem vizsgáltuk. |
| `--cut-box-min-x/-y/-z`, `--cut-box-max-x/-y/-z` | m | Feltehetően a saját test vagy hordozó pontjait kizáró doboz a szenzorrendszerben. Nem vizsgáltuk. |

A paraméterek mért hatását a [StonexExternalSlamBenchmark.md](StonexExternalSlamBenchmark.md) „A gyári SLAM-motor parancssorból” fejezete és a [sn56_002_engine_sweep.csv](Reference/Jeltarcsak/sn56_002_engine_sweep.csv) tartalmazza.

### Konfigurációs állományok

- `slamtool\config.ini`: licencazonosítók (`[FTL]` szakasz).
- `slamtool\config\slam_config.yaml`: üres `config:` csomópont.
- `slamtool\config\slam_srtk_ctl_config.yaml`: a GNSS-antenna eltolása a testrendszerben, `offsetX -0.0645`, `offsetY 0`, `offsetZ 0.15755`. Ugyanezt az eltolást vonja le a GOpost a `gcp\local_benchmark.txt` megállópontjaiból.

## Utólagos SLAM-lépések (`slamtool\`)

Ezek pozicionális argumentumokat várnak, súgójuk nincs. Pontos hívásukat a GOpost-felület által indított parancssor rögzítésével lehetne megállapítani.

| Program | Verzió | Paraméter nélküli válasz | Szerep a beágyazott üzenetek alapján |
| --- | --- | --- | --- |
| `SLAM-Nonrigid.exe` | `V1.0.5 20251104_1800` | `param wrong!!!` | Nem merev pályakiegyenlítés illesztőpontokra (GCP) vagy fix RTK-megoldásra. GTSAM-faktorgráfot használ bias-priorral, hurokzárással (`ClosedLoopFusion`, `LoopDetectProcess`) és `slam_srtk_ctl_config.yaml` antennaeltolással. Legalább 3 GCP kell („gcp data count (%d) < 3”), kimenete `IMUPOS_CTL.bin` és LAS. |
| `LidarDynamicObjFilter.exe` | `20251112-1030` | `params wrong!!!` | Mozgó tárgyak kiszűrése a LAS-felhőből (LASlib olvasó és író). |
| `SLAM_MultiDataFusion.exe` | `SLAM_MULTI_20251104-1910` | `param error` | Több felvétel összefűzése, IMU-állományt is ír. |

## Kamera és színezés (`sfmtool\`)

| Program | Ismert hívás | Szerep |
| --- | --- | --- |
| `TimeMatch_Gyro.exe` | `TimeMatch_Gyro IMU.bin insv_path yaml_path`<br>`TimeMatch_Gyro sparse IMU.bin pano_cam_path yaml_path [output_path]` | A panorámakamera és az IMU időszinkronja a giroszkópjelek alapján. |
| `DataConverter.exe` (`20251225`) | `DataConverter <images_path> <pos.txt> <yaml_path> <output_path> [las_path]` | Képek és pózok átalakítása a rekonstrukció bemenetévé. |
| `las2point3d.exe` | `Las2Point3D -i <input.las> -o <points3D.bin> [-s <lépésköz, 0,5 cm egységben>]` | LAS-felhőből COLMAP `points3D.bin`. |
| `image_processor.exe` | `image_processor <eredeti képek mappa> <maszkok mappa> <kimeneti mappa>` | Képek maszkolása. |
| `PoseRefine_slam100.exe`, `PoseRefine_slam200.exe` (`20250807_v1`) | COLMAP-parancsfelület: `colmap <parancs> [kapcsolók]`, például `feature_extractor`, `exhaustive_matcher`, `mapper` | Módosított COLMAP a kamerapózok finomításához a SLAM-pályán (SLAM100/SLAM200). |
| `gyro2bb-windows64.exe` (`v0.2.8`) | `gyro2bb <input> [-d] [--imuo <tengelysorrend>]` | Nyílt forrású Gyroflow-segédprogram: kamera-giroszkópadat kinyerése (Sony, GoPro, Insta360) Betaflight blackbox CSV-be. |
| `ImageMatcher.exe`, `PostRefine.exe` | nem ír súgót | Képillesztés, utólagos finomítás. |
| `3dgs_pre.exe`, `3dgs_fish.exe` | nem próbáltuk | Gaussian-splatting előkészítés, halszemoptika. |

## Sűrítés és maszkolás (`densetool\`)

| Program | Ismert hívás | Szerep |
| --- | --- | --- |
| `dense.exe` | `-i/--input_dir <LAS mappa>`, `-l/--input_las <LAS>`, `-o/--onnxfile <.onnx modell>`, `-s/--save_path <kimeneti mappa>`, `-t/--total_step <lépésszám>` | Neurális hálós (ONNX) pontfelhő-sűrítés. |
| `fmdetect.exe` (`MaskObject 1.2.0`) | `MaskObject <mode> <config_file> <img_path> <save_path> [privacy_filter]`. A `mode 0` mappát, a `mode 1` egy képet dolgoz fel. `privacy_filter 1` mozaikolja a maszkolt területet. | Objektum- és személyesadat-maszkolás képeken. |

## Gaussian splatting (`3DGS\`)

| Program | Ismert hívás | Szerep |
| --- | --- | --- |
| `feima_3dgs_cli.exe` (`2026_2_2`, Brush) | `feima_3dgs_cli [OPTIONS] [PATH_OR_URL]`. Például `--with-viewer`, `--total-steps` (alapérték 30000), `--render-mode default\|mip`, valamint a tanulási ráták (`--lr-mean`, `--lr-coeffs-dc`, `--lr-opac` stb.). A teljes lista a `--help`-ben. | 3D Gaussian splatting tanítás. |
| `merge_colmap.exe` | Python `argparse` (`gsService.py`). A súgó kínai szövegét a cp1250-es konzol nem tudja kiírni, ezért hibaablakot nyit. `PYTHONIOENCODING=utf-8` mellett sem javul, mert a csomagolt értelmező a saját kódlapját használja. | COLMAP-modellek összevonása. |
| `feima_3dgs.exe`, `3DGS.exe` | grafikus | Nézegető és kezelőfelület. |

## GNSS (`converter\`, `utility\`)

| Program | Ismert hívás | Szerep |
| --- | --- | --- |
| `utility\ppksolver.exe` | paraméter nélkül: `error : no obs data` | PPK GNSS-utófeldolgozás RINEX-megfigyelésekből. |
| `converter\NVC\hatanaka\crx2rnx.exe` (`4.0.7`) | `crx2rnx [file] [-] [-f] [-s] [-h]` | Nyílt forrású Hatanaka-kitömörítő (Compact RINEX → RINEX). A `rnx2crx.exe` az ellenirány. |
| `converter\UCC\ucc.exe` (`Unicore Converter 3.0.6/3.0.7`) | grafikus, a `--help`-et forrásfájlnévnek veszi | Unicore vevő nyers adatainak átalakítása (ASCII, bináris, RINEX). |
| `converter\NVC\nvc.exe`, `converter\CNB\RinexConvert.exe`, `converter\RINEX\RINEX.exe` (`4.7.2`) | grafikus vagy nem vizsgált | Más vevőtípusok RINEX-átalakítói. |

## Egyéb

| Program | Szerep |
| --- | --- |
| `GOpost.exe` (`2.5.1`), `Launcher\GOpost.exe` (`3.0.0`) | Fő kezelőfelület és indító. |
| `utility\fmtool_001.exe` | Nem ír súgót, szerepe ismeretlen. |
| `utility\ffmpeg\ffmpeg.exe`, `ffprobe.exe` | Videókezelés. |
| `license\licenceGui.exe` | Licenckezelés (Sentinel HASP). |
| `parfait_crash_handler.exe` | Hibajelentő. |

## A GOpost-projekt állománya

A `.sprj` XML-állomány a projekt bemeneteit rögzíti:

- `DataRootPath`, `LidarFile`, `IMUFile`, `RasterFile`, `CalibrationFile`;
- `RTKFile`: a `.fmnav`, nem a `.dfnav`;
- koordináta-rendszer (`EPSGCode`);
- illesztőpontok (`GroundControlPoint`: `GCPFile`, `GCPs`, `TiePoints`);
- kimeneti mappa.

A SLAM-motor paraméterei nincsenek benne. Azokat a futásnapló `I input:` sora tartalmazza.
