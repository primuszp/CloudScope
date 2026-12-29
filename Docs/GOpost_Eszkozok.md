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

A paraméterek mért hatását a [StonexExternalSlamBenchmark.md](StonexExternalSlamBenchmark.md) „A gyári SLAM-motor parancssorból” fejezete és a [sn56_002_engine_sweep.csv](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/Jeltarcsak/sn56_002_engine_sweep.csv) tartalmazza.

### Egy futás menete a napló alapján

A napló sorai ` I ` (információ) vagy ` E ` (hiba) jellel kezdődnek. Egy SN56/002-futás menete:

1. **Bemenet beolvasása.** A motor kiírja a verziót és a parancssort (`I input:`). Beolvassa a `slam_calib.yaml`-t, és elkészíti a három adatfolyam értelmezőjét: Hp IMU, rotorjeladó (raster) és Hesai XT32M2X LiDAR. Ezután kiírja az adatok időtartományát (`I data from … to …`, GPS-hét másodperce).
2. **Térképezés** (`update st 1` → `st 3`). Másodpercenként egy `cpu … data … stamp … remain` sor jelzi a haladást. A kulcskockák egy LevelDB-tárba (`SLAM-TEMP-*\*.ldb`) kerülnek. Az „odometry server disconnected” sor szerint a motor a futó pályát hálózaton is közzéteszi a GOpost felületének, amely parancssori futásnál nem figyel. Az `E gcp file wrong!!!` illesztőpont-fájl nélkül is megjelenik, ártalmatlan.
3. **Utólagos optimalizálás** (`st 5`). Hurokzárás keresése (`Got loop N`). A gyári beállítással N = 0.
4. **Fúzió** (`st 7` → `st 8`, `FusionV2 type 2`). A nagyfrekvenciás pálya elkészítése. Ebből lesz az `IMUPOS.bin` és a `HF_odometry.txt`.
5. **Mentés** (`st 9` → `st 11`). Kulcskocka-pózok (`optimised_*.bin`), LAS-felhő, áttekintő kép, végül `I exit`.

A napló végén szakaszidők állnak másodpercben. Az SN56/002-n: `A1` térképezés 652, `B` hurokkeresés 2, `C` fúzió 45, `D` LAS-mentés 25, `T0` összesen 729.

| Kimenet | Tartalom |
| --- | --- |
| `optimised_*.bin` | 52 bájtos kulcskocka-rekordok, kb. 0,9 s-onként: `u4` sorszám, `f8` GPS-heti idő, 3×`f8` hely, 4×`f4` xyzw kvaternió. |
| `IMUPOS.bin` | 22 `f8` mintánként, 250 Hz. A 0. oszlop az idő, az 1–3. a z-y-x Euler-szögek (rad), a 7–9. a hely. A többi szűrőállapot, lásd `diagnose_stonex_imupos.py`. |
| `optimised_*.las` | LAS 1.2, 3-as pontformátum, 0,1 mm lépték, helyi rendszer. Az RGB üres, osztályozás nincs. |
| `optimised_*.fmi` | A GOpost saját pontfelhő-formátuma (`FeimaLiDAR` fejléc, befoglaló doboz, kb. 34 bájt/pont). A nézegetője ezt használja. |
| `temp\HF_odometry.txt`, `tiepoint.txt`, `overview_map.png` | Szöveges nagyfrekvenciás pálya, kötőpontok, áttekintő kép a jelentéshez. |
| `output.yaml` | Csak a `tmp_data_path` (a `SLAM-TEMP-*` mappa). |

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
| `ImageMatcher.exe`, `PostRefine.exe` | nem ír súgót; beágyazott COLMAP-kapcsolók: `--database_path`, `--image_path`, `--gps_path`, `--input_path`, `--output_path` | Módosított COLMAP. Az `ImageMatcher` a `sfm_pos\sfm_data.txt` pózelőzetessel párosít, a `PostRefine` az `IMUPOS.txt`-ből `refine_pose.txt`-t számol. |
| `3dgs_pre.exe`, `3dgs_fish.exe` | `3dgs_fish.exe Project_path 3dgs_raw_ply_path output_path` (beágyazott használati sor); a `3dgs_pre` PyInstaller-csomag | Gaussian-splatting előkészítés. A `3dgs_fish` a projekt `gcp\IMUPOS.bin`-je alapján 7 paraméteres transzformációt becsül (`Translation.txt`, `Rotation.txt`). |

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
| `utility\fmtool_001.exe` | Panorámavideó-eszköz (Insta360 MediaSDK-ra épül): `-inputs`, `-output`, `-bitrate`, `-output_size` (alapérték 1920x960), `-image_sequence_dir`. Videót vagy képsorozatot ír, villódzásszűrővel. |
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

## A GOpost feldolgozási lánca

A lánc a felület gombjaihoz tartozó lépésekből áll, ezeket a GOpost egymás után indítja. A sorrendet az Ultra projekt mappáiból és időbélyegeiből (`D:\SN_00056\Ultra_teszt_leNORTK`) raktuk össze. Egy lépés neve a projektmappa almappája.

| # | Lépés (mappa) | Program | Bemenet → kimenet | Idő (SN56/002) |
| --- | --- | --- | --- | --- |
| 1 | SLAM (`temp\`) | `SlamCoreV1.exe` a gyári kapcsolókkal | felvétel → `optimised_*.bin/.las/.fmi`, `IMUPOS.bin`, napló, `processing_report.pdf` | 13,5 perc |
| 2 | Pályák szövegben (`odometer\`) | GOpost | `HF_odometry.txt` (250 Hz, = `IMUPOS.bin`), `optimised_odometry.txt` (= `optimised_*.bin`), `RTK_odometry.txt` (a `.fmnav` 20 Hz-es GNSS-e: hét, idő, hossz, szél, magasság, minőség), `LF_odometry.txt` (üres) | |
| 3 | Megállók (`gcp\`) | GOpost | `local_benchmark.txt`: megállóhelyek a helyi rendszerben, kezdő és záró GPS-idővel. A `_org` változat az antennaeltolás levonása előtti. Ezekhez lehet illesztőpontot rendelni a `SLAM-Nonrigid`-hez. | |
| 4 | Pontfelhő-optimalizálás (`optimizer\`) | GOpost (`FmDataProcess.dll`, feltételezés) | `optimised_*.las` → `optimize_*.las/.fmi`. Kivágás és ritkítás: SN56/002-n 152 → 46 millió pont, 1 mm lépték, a magas és távoli pontok kimaradnak. | 8 perc |
| 5 | Kameraképek (`frames\`, `pos\`) | GOpost, időszinkron feltehetően `TimeMatch_Gyro`-val | kb. 1 s-onként kockák mindkét halszemkamerából (`frames\0`, `frames\1`). `camera_map.txt` párosítja a két kamerát, `blk_pos_*.txt` a kiválasztott kockák helye. A `pos\camera_pos.txt` (Euler) és `camera_pos_opk.txt` (omega-phi-kappa) a képek pózai. | |
| 6 | Színezés (`texture\`) | GOpost (`log\texture\*_time.txt`) | `optimize_*` felhő + képek → `texture_*.fmi`. Blokkokban dolgozik, 5 cm-es voxelritkítással és rejtettpont-szűréssel (HPR). | 62 perc |
| 7 | Opcionális | `SLAM-Nonrigid` (GCP/RTK-kiegyenlítés), `LidarDynamicObjFilter` (mozgó tárgyak), `SLAM_MultiDataFusion` (több felvétel), `sfmtool\` (COLMAP-finomítás, 3DGS), `densetool\` (sűrítés, maszkolás) | Az Ultra projektben ezek mappái (`fusion`, `register`, `transform`, `filter`, `denoise`, `clip`, `subdiv`, `pano`, `dimages`) üresek maradtak. | |

Ebből következik, hogy a pálya minőségét egyedül az 1. lépés dönti el. A 2–6. lépés a SLAM-pályát csak formázza, vágja és színezi. GNSS a gyári láncban nem szól bele a pályába (`rtk opt fail`, `Got loop 0`); a GNSS-be illesztés a 7. lépés `SLAM-Nonrigid` programjának feladata.

## Python-könyvtár (`scripts/gopost`)

Kutatáshoz és fejlesztéshez. A `scripts/` mappából futtatható, mert a meglévő olvasókat (pózok, GGA, IMU-keretek, hasonlósági illesztés) újrahasznosítja. A telepítés helyét a `GOPOST_HOME` környezeti változó módosítja.

```
python -m gopost tools                                   # a programok, ismert hívásuk, megvannak-e
python -m gopost slam D:/SN_00056/SLAM_PRJ_002 D:/runs/rmax50 --set range_max=50 --dry-run
python -m gopost slam D:/SN_00056/SLAM_PRJ_002 D:/runs/rmax50 --set range_max=50
python -m gopost info D:/SN_00056/Ultra_teszt_leNORTK    # projekt vagy futás összefoglalója
python -m gopost compare <referencia .bin> <becslés .bin|.csv>
```

Pythonból:

```python
from gopost import Recording, SlamRun, run_slam, run_tool, compare_poses, read_imu

out = run_slam(Recording.find("D:/SN_00056/SLAM_PRJ_002"), "D:/runs/loop", loop_score_min=0.1)
run = SlamRun(out)
print(run.log()["times"], len(run.poses()))
print(compare_poses("D:/SN_00056/Ultra_teszt_leNORTK/temp/optimised_2026-07-08_08-41-49_261.bin", run.poses_file))
t, acc, gyro = read_imu(Recording.find("D:/SN_00056/SLAM_PRJ_002").imu)   # 1 kHz, m/s², rad/s
r = run_tool("las2point3d", "-i", "in.las", "-o", "points3D.bin")      # bármely nem grafikus eszköz
```

| Elem | Feladat |
| --- | --- |
| `Recording.find` | Megkeresi a felvétel mappájában a LiDAR-, IMU-, raster-, kalibrációs és `.dfnav` fájlt. |
| `slam_command`, `run_slam` | A gyári parancssor felépítése és futtatása tetszőleges motorral és kapcsolóval (aláhúzással: `range_max`, `rtk_path`, `start_same_to_end=True`). A `slamtool` mappából indít, a kimenetet `stdout.txt`/`stderr.txt`-be menti. |
| `run_tool` | Bármely eszköz a saját mappájából. A grafikus programokat csak `allow_gui=True` mellett indítja. |
| `SlamRun` | Futás- vagy projektmappa: `poses()`, `imupos()`, `log()`, `las_files`. |
| `read_log` | Verzió, parancssor, időtartomány, szakaszbélyegek, szakaszidők, hurkok száma, hibasorok. |
| `read_poses`, `read_imupos`, `read_odometry`, `read_rtk_odometry`, `read_stops`, `read_camera_poses`, `read_project`, `read_imu`, `gga` | A fenti állományok olvasói. |
| `compare_poses` | Hasonlósági illesztés utáni RMS és maximális eltérés a referencia kulcskockáin. |

Önellenőrzés: `python -m unittest test_gopost` a `scripts/` mappában. A valós adatos esetek az SN56/002 felvételen ellenőrzik, hogy:

- a felépített parancssor megegyezik a naplózott gyári hívással;
- az `IMUPOS.bin` megegyezik a `HF_odometry.txt`-vel;
- az IMU 1 kHz-es, és álló helyzetben 9,81 m/s²-t mér.

Az adat hiányában ezek az esetek kimaradnak. A parancssori `cli_v1` futás `compare` szerint 4·10⁻¹³ m-re egyezik a GOpost-projekttel.
