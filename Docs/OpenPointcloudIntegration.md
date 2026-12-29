# Integrated point-cloud exchange tools

CloudScope implements the useful Open Pointcloud Studio workflows in its existing .NET architecture. Commands, menus and the local API use the same command registry. These are original C# implementations; the reference project is LGPL and its TypeScript was not copied into the MIT codebase.

## Commands

| Command | Function |
| --- | --- |
| OPENPLY / OPENXYZ / OPENPTS | Resident text/binary point import |
| OPENPTX | PTX grids, multiple scans, scanner transforms, intensity and RGB |
| OPENE57 | E57 numeric bitpack streams, multiple scans, Cartesian/spherical coordinates, poses, invalid-point masks and CRC32C checks |
| THIN 25 / THIN 100 | Repeatable thinning / restore full filtered density |
| EXPORT PlyBinary path.ply | Binary PLY export |
| EXPORT PlyAscii path.ply | ASCII PLY export |
| EXPORT Xyz / Pts / Csv path | Other point exports |
| RECONSTRUCT 15 0 | Estimate local normals and triangulate; 15 neighbours, automatic maximum edge |
| SURFACE On / Off / Clear | Show, hide or discard the reconstructed surface |
| EXPORTOBJ path.obj | Export the surface in original coordinates |
| API On 47830 / API Off | Enable / stop authenticated loopback HTTP automation |

File-open prompts accept paths containing spaces. In a complete command quote the path, for example `OPENXYZ "scan one.xyz" 5000`; at a separate file prompt type the full path, then answer the point-limit prompt (Enter means all). Import remains resident in memory; these commands do not create a streaming tile index.

Exports contain the current attribute-filtered and thinned sample, original RGB, mapped attributes and current classification annotations. Coordinates are restored to the original frame. Viewport section clipping is not an export filter. PLY preserves intensity/classification; XYZ preserves coordinates/RGB; PTS adds normalized intensity; CSV names each available column. Export uses a temporary file and protects the loaded source path.

## Cloud panel

The Avalonia inspector shows the resident source, streaming store layers and point counts. Store checkboxes control visibility, the close buttons remove layers, and Add tile store runs the existing ADDSTORE command. Surface counts and reconstruction progress appear in the same inspector.

## Surface limits

Reconstruction operates on the current resident sample, without a fixed point-count ceiling. Available memory and execution time still constrain large inputs. Thin large inputs when needed. It uses exact k-d-tree nearest-neighbour queries, scale-normalized analytic PCA, centroid-based normal orientation, and angular fan triangulation. Unlike the reference grid search, neighbour discovery has no five-cell cutoff and cannot stop merely because a cell cube contains enough points. Automatic maximum edge length retains twice the reference density-derived cell size; this is an approximate visualization surface, not a watertight solid or a replacement for a CAD mesher. Filtering, thinning, replacing or resetting the cloud invalidates its surface and cancels the current reconstruction. Surface Clear resets progress immediately and permits a new reconstruction without waiting for an obsolete completion callback. Worker and upload failures leave the operation available for retry. OBJ uses one-based face indices, world coordinates, per-vertex normals and optional vertex RGB. Both OpenGL and Metal display the surface. Viewport section clipping is currently applied to points only; the reconstructed mesh remains whole.

## LAS/LAZ

OPEN and INDEX accept compressed LAZ through the shared LASzip-backed reader, including LAS 1.4 formats 6–10. No full temporary LAS is created. Iterator, batch and prefix reads share the same seekable decoder. The record reader retains flags, GPS, NIR and waveform fields; resident datasets retain the existing XYZ/RGB/class/intensity/return attribute set. Labels and projects work with either source type. Classification patch export still requires an uncompressed LAS source: it cannot safely patch compressed record offsets, and compressed input is explicitly rejected. Use project/JSON labels or the existing point exports for LAZ annotations. The pinned Apache-2.0 source, ABI check and packaging are described in `ThirdParty/LASzip-NOTICE.txt`.

## E57 limits

The reader supports standard numeric bitpack streams with Float, Integer and ScaledInteger prototypes. Explicit alternative codecs and unsupported prototype types fail with an error. Image2D records are not imported. Checksums are validated before decoding. Loading can consume substantial memory because scan streams and resident points are held in memory.

## Local API

Disabled by default. API On binds only 127.0.0.1. All requests require the per-process bearer token from the discovery JSON under the platform LocalApplicationData directory, CloudScope/instances/<pid>.json. On Unix it is owner-readable only. The file is removed when the server stops.

- GET /health: server health
- GET /status: viewer status
- POST /exec with JSON {"command":"THIN 25"}: dispatch through the existing command runtime

Use Authorization: Bearer <token>. Commands execute on the viewer thread and return the normal command result, including any pending prompt. File-open commands accept a quoted path and point limit in one request, or separate prompt-answer requests. HTTP replies acknowledge command dispatch; imports/reconstruction finish asynchronously, so inspect status for completion. There is no code-evaluation endpoint.

## Verification

Run `dotnet build Source/CloudScope.slnx -warnaserror` and `dotnet run --project Source/CloudScope.CommandChecks --no-build`.

Exchange checks cover all five point exports, PTX transforms/truncation, an independently generated libE57 multi-scan fixture, E57 checksum rejection, triangulation/OBJ indices, and authenticated HTTP command dispatch. Four reconstruction fixtures generated by the original TypeScript implementation check triangle indices/winding and PCA normals. A cancellation test verifies that an input above 200,000 points reaches indexing without a point-count rejection. Exact neighbours are additionally checked against brute force on uniform/nonuniform samples and duplicates, and planar normals are checked across coordinate scales from 1e-6 to 1e6. The current review verifies command workflows without a GPU and renders the Avalonia shell with its native viewport replaced. Native Metal/OpenGL rendering and picking still need a desktop run; see [CodeReview.md](CodeReview.md).

### Reconstruction adaptations

The C# implementation expresses the reference numerical algorithm independently, without including the LGPL TypeScript source. It uses exact spatial queries and scale-normalized PCA. For collinear neighbours, the query point supplies the missing plane direction when it lies off the line. A fully collinear neighbourhood falls back to CloudScope's Z-up direction.

The angular fans reject zero-area triangles. When all four faces of an exact parallelogram are present, reconstruction keeps just one diagonal to avoid double coverage on regular grids. Irregular samples can still produce overlapping or nonmanifold faces. Use TIN for a single-valued terrain surface. The neighbour count must be at least three. Reconstruction supports cancellation and has no fixed 200,000-point cutoff.

## Stonex surveys

See the [processing and vehicle mask guide (HU)](StonexFeldolgozas.md) for validation scope, video and raw file checks. `STONEXMODES` lists the interactive presets. None of the raw reconstruction presets has been independently validated for general survey accuracy.

The [SLAM200 calibration guide (HU)](StonexCalibration.md) describes the experimental `Auto` preset and `STONEXCALIBRATE`. A local mounting profile takes precedence over the built-in profile. The measured-mount examples below use the original X200GO2601217 configuration.

<details>
<summary>Experimental reconstruction modes and links to the four-survey comparisons</summary>

`STONEXSLAM` estimates an experimental local map and trajectory from X200GO LiDAR and rotor data. Its `Gyro` mode reads synchronized I2000 rotations. For the measured X200GO mounting profile, `Calibrated` uses the rotor axis and three-axis gyro rotation. `Timed` adds firing-time gyro compensation and denser LiDAR sampling. `TwoPass` uses stationary IMU measurements from the entire raw recording to estimate gyro bias and constrain tilt during reconstruction. For a rigidly mounted scanner, `Vehicle` uses the calibrated gyro to estimate roll about the measured direction of travel. `VehicleTurn` also weights heading toward the gyro as the measured body rotation rate increases. `ReverseVehicle` estimates the trajectory from the other end of the raw recording for comparison at shared scan times and stops. The experimental `Surface` mode weights scan-matching rotation by the directions constrained by nearby surfaces.

The following GNSS variants share a measured mounting profile and development surveys. Use their reported errors as internal comparisons.

- For the X200GO, `AdaptiveGnss` checks RMC headings and stop coverage before gyro smoothing, then tests slow yaw corrections against withheld minutes of GNSS positions. Use `STONEXSLAM <project> <output> 0 0 AdaptiveGnss` for the whole recording. [Four-survey accuracy results](StonexExternalSlamBenchmark.md#adaptív-gnss-irányszög-korrekció-2026-12-15).
- The optional `HybridGnss` mode adds a point-to-point and point-to-plane registration pass for height and tilt when stops provide enough coverage. [Hybrid registration results](StonexExternalSlamBenchmark.md#hibrid-pontpont-és-pontsík-regisztráció-2026-12-15).
- Use `STONEXSLAM <project> <output> 0 0 WeightedHybridGnss` to weight height and tilt separately from repeated surfaces and stationary IMU measurements. Accepted corrections include a per-scan `hybrid_weights.csv`. [Weighted hybrid results](StonexExternalSlamBenchmark.md#adaptív-magassági-és-dőlési-súlyozás-2026-12-15).
- The experimental `JointGnss` mode combines weighted hybrid and dense odometry at shared keyframes using stationary IMU measurements to weight height. [SN57/002 keyframe experiment](StonexExternalSlamBenchmark.md#közös-kulcspózok-az-sn57002-felvételen-2026-12-15).
- Use `STONEXSLAM <project> <output> 0 0 MotionGnss` to estimate height from motion-compensated accelerometer readings and combine horizontal positions from adaptive and dense odometry. [Four-survey motion results](StonexExternalSlamBenchmark.md#menet-közbeni-magasságkorrekció-2026-12-15).
- The experimental `FusionGnss` mode selects a horizontal odometry weight using GNSS positions. It can also correct horizontal distance scale on routes spanning at least 2 km. [Horizontal fusion and scale results](StonexExternalSlamBenchmark.md#adaptív-vízszintes-pályafúzió-2026-12-15).
- Use `STONEXSLAM <project> <output> 0 0 LocalFusionGnss` to estimate separate along-track and cross-track weights on long recordings. With insufficient continuous GNSS coverage the mode preserves the global fusion result. [Local fusion and height filter results](StonexExternalSlamBenchmark.md#szakaszonkénti-vízszintes-pályafúzió-2026-12-15).
- Use `STONEXSLAM <project> <output> 0 0 PoseFusionGnss` to fit local rigid transforms to both odometry tracks and refine the scan positions and orientations after local fusion. [Pose refinement and accuracy checks](StonexExternalSlamBenchmark.md#helyi-helyzet--és-orientációkorrekció-2026-12-15).
- Use `STONEXSLAM <project> <output> 0 0 LateralGnss` for the experimental vehicle constraint. It checks signed lateral corrections against GNSS positions and verifies heading consistency in bends. [Vehicle model and target checks](StonexExternalSlamBenchmark.md#oldalirányú-mozgáskorlátozás-kanyarokban-2026-12-15).
- Use `STONEXSLAM <project> <output> 0 0 SubmapGnss` to refine the lateral trajectory with local LiDAR planes. This experimental mode keeps the input trajectory when held-out planes show too little improvement. [Submap registration and target checks](StonexExternalSlamBenchmark.md#helyi-lidar-térképek-újraillesztése-2026-12-15).
- The optional `LongRangeGnss` mode adds longer LiDAR baselines and tilt compensation. [Accuracy and sensitivity tests](StonexExternalSlamBenchmark.md#hosszabb-lidar-illesztés-és-magasságkorrekció-2026-12-16).
- The optional `PlaneConfidenceGnss` mode weights plane pairs by scan support and surface geometry and accounts for bends in the tilt estimate. [Accuracy and sensitivity across four recordings](StonexExternalSlamBenchmark.md#a-síkpárok-adaptív-súlyozása-2026-12-16).
- The experimental `ContinuousGnss` mode estimates the IMU time shift and integrates motion between scan poses. [Motion compensation, accuracy and limits](StonexExternalSlamBenchmark.md#folytonos-mozgáskompenzáció-és-az-imu-időeltolása-2026-12-16).
- The experimental `MultiScaleGnss` mode combines two pose grids on long routes and checks for horizontal scale drift on shorter routes. [Surveyed target results and limitations](StonexExternalSlamBenchmark.md#robusztus-többfelbontású-pályaoptimalizálás-2026-12-16).
- The experimental `DeformGnss` mode jointly refines local position and attitude using plane residuals and stationary tilt constraints. [Accuracy and sensitivity to plane selection](StonexExternalSlamBenchmark.md#lokális-térbeli-pályadeformáció-és-dőlési-bizonytalanság-2026-12-16).
- The experimental `RobustGnss` mode tests directional horizontal corrections against held-out LiDAR planes. [Results across 60 trials](StonexExternalSlamBenchmark.md#robusztus-vízszintes-pályabecslés-2026-12-16).
- The experimental `StrainGnss` mode estimates local scale changes and vertical drift together. [Surveyed target results and 80 sensitivity trials](StonexExternalSlamBenchmark.md#lokális-méretarány-és-magassági-sodródás-együttes-javítása-2026-12-16).

</details>

Use **File → Import → Stonex survey folder** or run:

```text
OPENSTONEX "D:\Surveys\SLAM_PRJ_002" "D:\CloudScopeCache\Stonex"
```

CloudScope first looks in `REAL_SLAM` and then in the supplied directory for LAS/LAZ. When Stonex-named optimized results are present, it imports one result set and checks that all numbered parts are present. For a separate GOpost or Genesys export, point the command at a folder with the files for one survey. `STONEXINFO` reports the raw LiDAR, IMU, raster, and GNSS files and whether the SLAM calibration is present.

For the X200GO `.fmlidar` layout tested here, `STONEXINFO` checks packet alignment at the start, middle and end, derives the packet count from the file length, and decodes the range values in the middle packet. These are sensor ranges. A mapped point cloud also needs LiDAR calibration, scanner orientation, timestamp synchronization and motion compensation. [Hesai XT packet definition](https://github.com/HesaiTechnology/HesaiLidar_SDK_2.0/blob/master/libhesai/UdpProtocol/udp_protocol_v6_1.h)

The cache defaults to the CloudScope folder in local application data. The optional second argument lets you put it on a drive with more space. The first import needs space for the tile files and temporary indexing data. CloudScope preserves source point numbers for LAS classification export, and each completed part can be reused after cancellation. Save measurements, sections and annotations with `SAVEPROJECT`, and keep the indexed stores with the saved project. Sections and measurements work on streamed layers. For algorithms that require an in-memory cloud, use `OPEN <part.las> [max points]` on a part or a smaller LAS export.

### Experimental reconstruction from raw X200GO data

```text
STONEXSLAM "D:\Surveys\SLAM_PRJ_002" "D:\Surveys\SLAM_PRJ_002_map" 100 10
OPENPLY "D:\Surveys\SLAM_PRJ_002_map\map.ply"
```

The optional arguments select a start offset from the first LiDAR packet and a duration in seconds. The defaults are 0 and 30. A duration of 0 processes the remaining overlap between the LiDAR and encoder streams. For long runs, use a local copy of the recording. The source folder needs one `.fmlidar`, one `.fmraster`, and `slam_calib.yaml` with the SLAM200 hardware rotations. The destination must be new or empty. A successful run publishes `map.ply` and `trajectory.csv` together. Cancel with `CANCEL` or Escape.

The pipeline aligns Hesai packet timestamps to interpolated rotor ticks, projects the strongest returns, estimates rigid motion by scan-to-map ICP, and applies geometrically matched revisits as pose constraints. It holds the pose when consecutive rotor sweeps match without motion. The output is voxel-sampled at 0.18 m in a local frame. Trajectory rows carry UTC Unix time, position in metres and an orientation quaternion. The command stops if registration loses tracking.

The nominal XT32M2X channel angles can be replaced with the sensor's own angle-correction file named `lidar_angles.csv`. The first row is the CSV header followed by the 32 channel numbers, elevation angles and azimuth offsets in degrees. Registration RMS measures agreement between matched points during the run. Ground-truth pose and map accuracy require a separate comparison.

#### I2000 gyroscope

```text
STONEXSLAM "D:\Surveys\SLAM_PRJ_002" "D:\Surveys\SLAM_PRJ_002_gyro" 100 10 Gyro
```

The final argument selects `Lidar` (default), `Gyro`, `Calibrated`, `Timed`, `TwoPass`, `Vehicle`, `VehicleTurn`, `ReverseVehicle` or `Surface`. All gyro modes need the high-precision I2000 `.fmimr` from the same survey. CloudScope verifies frame checksums, reconstructs UTC from week and 24-bit microsecond timestamps, and integrates the three signed gyro channels between scan boundaries. A detected turn vetoes a stationary pose. In `Gyro` mode the measured angle limits scan deskew and ICP rotation. LiDAR still determines the rotation axis and translation. Scans with missing IMU coverage use LiDAR alone. The completion message reports the number of covered scans.

Gyro mode also writes `gyro_deltas.csv`. Each row contains the scan's start and end Unix times and its integrated relative rotation in the IMU's own axes, in quaternion order x, y, z, w. Multiplying consecutive deltas in time order gives the relative orientation for a continuous interval. Empty quaternion fields mark an uncovered interval.

On survey `SLAM_PRJ_002`, the measured rotation magnitude agreed with the vendor trajectory to a median absolute difference of 0.072° across 2,190 intervals of approximately one second. This comparison used the observed 18-second offset between the vendor trajectory clock and the IMU clock. On two moving six-second excerpts, adding the angle-only constraint reduced the estimated endpoint displacement in both cases and increased the displacement error against the vendor trajectory.

#### Calibrated X200GO reconstruction

```text
STONEXSLAM "D:\SLAM_PRJ_002" "D:\CloudScopeCache\X200GO_turn_test" 1973.267752 6 Calibrated
```

This mode selects the measured mounting profile for X200GO2601217 by the SHA-256 of its original `slam_calib.yaml`. It rotates each return from the laser head at encoder zero around the measured rotor axis and adds the scanner offset. The IMU-to-body rotation converts the integrated gyro quaternion into the same body frame. Its axis and angle drive scan deskew and the initial orientation for ICP. ICP estimates translation and can refine orientation by up to 0.10° per 0.2-second scan. Reconstruction reads the raw streams and calibration. The result is a local map.

During a rotor sweep, the stationary detector composes consecutive gyro rotations. A turn that moves a point at 15 m by more than one 0.12 m stationary-detection voxel vetoes a stationary pose. IMU coverage gaps restart the rotation check. Scan-to-map registration keeps the first point observed in each 0.18 m voxel while it is within the 60 m sensor range. During tracking, the search index refreshes after four new scans or one metre of displacement from its last centre. A failed fit includes newly acquired geometry before retrying. KISS-ICP also bounds its voxel map by distance from the sensor. [KISS-ICP local map implementation](https://github.com/PRBonn/kiss-icp/blob/main/cpp/kiss_icp/core/VoxelHashMap.cpp)

The profile was fitted on `SLAM_PRJ_002` by matching eight-return reflectivity sequences between raw packets and the vendor LAS, checking the ranges, and fitting head orientation, rotor axis and translation to 1,241 distinct matched LAS returns from the first pose. Five other poses gave median point differences of 0.024–0.073 m. Aligning integrated gyro rotation vectors to reference body rotations used 203 motion intervals in the first 1,300 intervals. On the subsequent 890 intervals the median rotation-vector difference was 0.159°. These measurements use the manufacturer's solution from the same recording. Independent field accuracy and other mounting profiles still need validation. The two-pass mode below uses stationary accelerometer observations for relative tilt. Translational accelerometer integration, GNSS fusion and camera colouring remain open.

To compare a result with the vendor trajectory, run the following from the repository with Python, NumPy and SciPy. Supply the observed clock offset for the recording. The script compares timestamps in their shared interval and expresses both trajectories in the first shared body frame.

```powershell
python scripts/check_stonex_trajectory.py (Get-ChildItem 'D:\SLAM_PRJ_002\REAL_SLAM\*.bin').FullName 'D:\CloudScopeCache\X200GO_turn_test\trajectory.csv' --reference-minus-utc 18
```

At baseline commit `5b134d5`, the six-second turn starting at 1973.267752 seconds gave an estimated rotation of 83.03° and a vendor reference of 83.23°. The table gives baseline 3D position differences against that reference, aligned at the first common pose.

| Start offset (s) | Requested duration (s) | Poses | Position RMS (m) | Endpoint position difference (m) |
| ---: | ---: | ---: | ---: | ---: |
| 100.267752 | 120 | 600 | 0.137 | 0.186 |
| 100.267752 | 180 | 900 | 0.191 | 0.369 |
| 811 | 45 | 225 | 0.280 | 0.341 |
| 1962.267752 | 30 | 150 | 0.406 | 0.512 |

On the same 120-second section the earlier eight-scan map and per-scan stationary test gave 4.031 m RMS and 8.735 m endpoint difference. Changing only the stationary test gave 1.244 m RMS and 3.104 m endpoint difference. These runs used the same raw measurements and start frame.

#### Firing-time motion compensation and map checks

`Timed` uses the same instrument profile. It integrates the gyro in intervals of at most 10 ms and interpolates the measured body orientation at each return's firing time. It projects every fifth LiDAR packet, twice the sampling density of `Calibrated`, with the same 0.18 m map voxels. Missing IMU samples invalidate the rotation profile for that scan. LiDAR estimates the translational motion. The command takes the same arguments as `Calibrated`.

To compare the reconstructed map with the manufacturer's time-matched LAS export, install the following packages in a Python environment. The optional `--fit-gicp` switch uses small_gicp 1.0.1.

```powershell
python -m pip install numpy scipy laspy plyfile small-gicp==1.0.1
$reference = (Get-ChildItem 'D:\SLAM_PRJ_002\REAL_SLAM\*.bin').FullName
python scripts/check_stonex_map.py $reference 'D:\CloudScopeCache\X200GO_turn_test' --reference-minus-utc 18 --fit-gicp
```

The comparison uses up to 300,000 samples per map and registers the coordinate frames using the first trajectory pose. It reports nearest-point distances in both directions. It also measures perpendicular distance to nearby planar patches and reports the fraction of probes with usable geometry. Each patch requires 12 neighbours within 1 m and two resolved tangent directions. Point density, visibility and the manufacturer's batch timestamps affect these results. The optional GICP diagnostic estimates one rigid transform on a separate third of each sample and repeats both measurements on the same held-out points. The transform is used only in this diagnostic. The script supports the observed, time-ordered uncompressed X200GO LAS format 3 parts within one GPS week.

The manufacturer's 2026 specification lists 4 mm relative and 2 cm global accuracy for the X200GO under controlled conditions after Cube-3d Genesys processing. The global figure also specifies elastic compensation. Establishing comparable field accuracy requires independently surveyed checkpoints. [Stonex 3D Products Catalog, page 8](https://stonexdocs.s3.eu-central-1.amazonaws.com/Catalog/STONEX_3D_Catalog_2026.pdf#page=8)

`STONEXINFO` checks the NMEA checksum on GGA records in the observed `.dfnav` format and counts standalone, RTK fixed, RTK float, other and invalid records. All 2,294 GGA epochs in `SLAM_PRJ_002` reported standalone positioning. This stream provides no RTK-fixed reference for checking the manufacturer's global specification.

Four disjoint excerpts gave the following baseline (`5b134d5`) position differences in metres against the vendor trajectory. The 1500 s excerpt was added after selecting the denser sampling for testing. Each row starts a fresh reconstruction.

| Start (s) | Duration (s) | Calibrated RMS / endpoint (m) | Timed RMS / endpoint (m) | Experimental VGICP replay RMS (m) |
| ---: | ---: | ---: | ---: | ---: |
| 100.267752 | 180 | 0.191 / 0.369 | 0.330 / 0.690 | 1.292 |
| 811 | 45 | 0.280 / 0.341 | 0.350 / 0.412 | 0.518 |
| 1500 | 45 | 0.117 / 0.171 | 0.059 / 0.077 | — |
| 1962.267752 | 30 | 0.406 / 0.512 | 0.397 / 0.452 | 0.508 |

On the 1500 s excerpt the median reconstructed-point to vendor-plane distance fell from 0.064 m to 0.053 m before rigid fitting. The respective eligible counts were 2,754 and 2,309 out of 25,000 probes. These conditional distances describe the sampled planar surfaces. Denser sampling increased the median reconstructed-point to nearest vendor point from 0.204 m to 0.223 m on that excerpt. The two metrics capture different aspects of the geometry.

At the original packet density, firing-time gyro compensation alone gave 0.196, 0.302 and 0.400 m position RMS on the 180 s drive, 811 s excerpt and 30 s turn. An additional translation deskew using a second ICP fit gave 0.175, 0.314 and 0.466 m respectively. The results support keeping `Timed` optional. The second fit and the VGICP replay were development experiments.

#### Robust registration and stationary gyro bias

The ICP update estimates rotation around the weighted source centroid, applies the IMU angular limit, then computes translation for that accepted rotation. Each iteration estimates the upper quartile and interquartile range of nearest-neighbour distances in 32 bins. Returns beyond the upper quartile plus 1.5 interquartile ranges lose their vote in the next update. The cutoff stays between one quarter and the full search radius. The reported overlap and RMS include every correspondence in the full search radius at the returned pose. Coincident or nearly collinear support on either side of a fit fails the rotational observability check.

`Calibrated` and `Timed` use covered 4.8 s blocks classified as stationary to estimate a three-axis body-frame gyro bias. Interruptions discard the partial block. A block whose accumulated angular displacement exceeds the stationary geometry resolution is also discarded. Accepted observations are weighted by elapsed time. Moving scans use the available estimate, with the correction applied at each gyro interpolation interval in `Timed`. The completion message reports the observations used. The exported `gyro_deltas.csv` records the original IMU measurements.

To replay a comparison without a viewer, choose a new output directory. The replay runs the production reconstruction. For the baseline revision use `STONEXSLAM` with the same start, duration and sensor mode. All rows below use `SLAM_PRJ_002`, a separate starting frame for each interval, Release builds and the measured 18 s offset.

```powershell
$survey = 'D:\SLAM_PRJ_002'
$output = 'D:\CloudScopeCache\X200GO_calibrated_comparison'
dotnet run -c Release --project Source/CloudScope.CommandChecks -- --stonex-replay $survey $output 100.267752 180 Calibrated
$reference = (Get-ChildItem "$survey\REAL_SLAM\*.bin").FullName
python scripts/check_stonex_trajectory.py $reference "$output\trajectory.csv" --reference-minus-utc 18
python scripts/check_stonex_map.py $reference $output --reference-minus-utc 18
```

| Start (s) | Duration (s) | Baseline Calibrated RMS / endpoint (m) | Revised Calibrated RMS / endpoint (m) |
| ---: | ---: | ---: | ---: |
| 100.267752 | 180 | 0.191 / 0.369 | 0.157 / 0.236 |
| 420 | 75 | 0.630 / 1.063 | 0.559 / 0.919 |
| 500 | 300 | 2.240 / 4.025 | 1.855 / 3.052 |
| 811 | 45 | 0.280 / 0.341 | 0.266 / 0.313 |
| 1250 | 60 | 0.561 / 0.919 | 0.562 / 0.949 |
| 1500 | 45 | 0.117 / 0.171 | 0.103 / 0.178 |
| 1680 | 60 | 0.392 / 0.680 | 0.375 / 0.656 |
| 1962.267752 | 30 | 0.406 / 0.512 | 0.396 / 0.482 |

On the 180 s section the estimator used 14.4 s of stationary data. Without the bias correction, the same quartile-based ICP gave 0.409 m position RMS. The median distance from sampled CloudScope points to eligible vendor planes changed from 0.147 m to 0.105 m before rigid fitting (1,948 and 1,923 of 25,000 probes). Orientation RMS changed from 0.778° to 0.784°. On the 1250 s validation section the algorithm found no qualifying stationary interval and the corresponding median plane distance rose from 0.326 m to 0.354 m.

The 300 s section was selected after fixing the algorithm. Both runs produced all 1,500 poses across 761.6 m of endpoint displacement. Median reconstructed-point to nearest vendor point distance fell from 0.874 m to 0.798 m. On the subset with eligible vendor planes the median perpendicular distance rose from 0.092 m to 0.124 m, with 916 and 756 eligible probes respectively out of 25,000. The new trajectory still ended 3.052 m from the vendor endpoint.

In `Timed` mode, position RMS on the 180 s drive, 811 s excerpt, 1500 s excerpt and 30 s turn was 0.244, 0.335, 0.060 and 0.396 m respectively. Both modes use a mounting profile fitted on this recording. Independent checkpoints and other surveys are needed to validate absolute accuracy and transfer to other sites.

#### Source of the 300 s endpoint difference

On the 500–800 s excerpt of `SLAM_PRJ_002`, the displacement error after aligning the first pose was **(−0.366, +0.046, +3.029) m** in the manufacturer's map axes. Its projection along the 761.605 m start-to-end chord was +0.122 m. The Z difference grew from +0.061 m at 60 s to +1.284 m at 150 s and +3.142 m at 240 s. Shifting the reference clock over ±200 ms in 5 ms steps and repeating the initial alignment gave a minimum endpoint difference of 2.922 m. The vendor processing log reports zero loops and an unsuccessful RTK optimization.

For each scan step, rotate the estimated body-frame translation by the vendor attitude at the preceding scan. The difference from the original step measures the effect of attitude on displacement. The remaining difference from the vendor step measures local translation error. The two signed contributions to endpoint Z were **+3.389 m from attitude and −0.359 m from local translation**. This decomposition uses the translations of the existing trajectory. The following replays also rerun scan-to-map registration and re-estimate every translation.

| 500–800 s experiment, Calibrated | Position RMS (m) | Endpoint (m) |
| --- | ---: | ---: |
| Normal reconstruction | 1.855 | 3.052 |
| Fix the original estimated orientations, as a control | 1.855 | 3.052 |
| Apply the vendor tilt correction only | 0.400 | 0.486 |
| Apply the vendor yaw correction only | 1.983 | 3.279 |
| Apply both vendor orientation corrections | 1.027 | 1.851 |
| Disable stationary gyro-bias estimation | 2.148 | 4.113 |
| Initialize gyro bias from an earlier raw excerpt, continue estimating it | 0.443 | 0.296 |

The reference interventions use attitude at vendor keyframes and preserve estimated motion between them. Yaw is the twist about vendor Z. In the full-attitude replay the remaining endpoint error was predominantly horizontal. In an experimental fit to 17,820 matched raw and vendor LAS returns, a small revision to the LiDAR mounting transform (largest rotation component −0.152°) reduced the full-attitude endpoint from 1.851 to 0.447 m. With native attitude, the same change increased the endpoint difference to 3.679 m. This supports a secondary mounting contribution and shows how attitude and translation errors partly cancel. The profile in the viewer is unchanged.

On the target excerpt the first stationary scans occur 144 s after the first pose. The first 4.8 s bias block therefore arrives about halfway through reconstruction. A later estimate affects subsequent moving scans. The previously built local map retains its accumulated tilt. Initializing from 14.4 s of accepted stationary observations in the **earlier 100.267752–280.267752 s raw interval** gives a body-frame rate of (+0.016385, −0.048559, −0.003075) °/s. Only angular sums and observed duration carry over. The target builds its own map from its first scan. The gyro initialization uses raw IMU and LiDAR observations. The vendor trajectory is used for scoring. As a cross-check, direct integration of the mounted gyro across the 300 s excerpt gives a final body-Y rotation-vector error component of −15.31° relative to the vendor. Applying the earlier bias throughout gives −0.71° in the same gyro-only calculation.

For the initialized reconstruction the accumulated attitude contribution to endpoint Z fell from +3.389 to +0.059 m. Peak 3D position error fell from 3.504 to 0.882 m. The full endpoint attitude difference rose from 3.205° to 3.362°. An exploratory initialization calculated from the exported gyro deltas of the earlier interval gave a 0.165 m endpoint. The table uses the in-process transfer of accepted observations from the raw replay. The range of results matters when interpreting sub-metre endpoints. Repeating the earlier raw initialization on six other excerpts gave the following endpoint differences.

| Start (s) | Duration (s) | Cold start (m) | Initialized (m) |
| ---: | ---: | ---: | ---: |
| 420 | 75 | 0.919 | 1.125 |
| 811 | 45 | 0.313 | 0.364 |
| 1250 | 60 | 0.949 | 1.182 |
| 1500 | 45 | 0.178 | 0.174 |
| 1680 | 60 | 0.656 | 0.688 |
| 1962.267752 | 30 | 0.482 | 0.487 |

On the 300 s map the median sampled CloudScope-to-vendor nearest-neighbour distance fell from 0.798 to 0.622 m after initialization. The median distance to eligible vendor planes rose from 0.124 to 0.190 m, with coverage increasing from 756 to 1,583 of 25,000 probes. These comparisons use the same initial pose alignment as the trajectory check. The survey has no independent surveyed checkpoints in this comparison.

Both diagnostic commands below use new output folders. The bias replay reconstructs the earlier interval first, then the target interval. The attitude replay checks that every supplied orientation matches a raw scan end and rejects runs with loop adjustments. Use `control.csv`, `tilt.csv`, `yaw.csv` or `full.csv` for the corresponding intervention.

```powershell
$survey = 'D:\SLAM_PRJ_002'
$reference = (Get-ChildItem "$survey\REAL_SLAM\*.bin").FullName
$root = 'D:\CloudScopeCache\X200GO_endpoint_study'
dotnet run -c Release --project Source/CloudScope.CommandChecks -- --stonex-replay $survey "$root\baseline" 500 300 Calibrated
python scripts/diagnose_stonex_endpoint.py $reference "$root\baseline\trajectory.csv" --reference-minus-utc 18 --write-controls "$root\controls"
dotnet run -c Release --project Source/CloudScope.CommandChecks -- --stonex-attitude-diagnostic $survey "$root\tilt" 500 300 Calibrated "$root\controls\tilt.csv"
dotnet run -c Release --project Source/CloudScope.CommandChecks -- --stonex-bias-diagnostic $survey "$root\prior" 500 300 Calibrated 100.267752 180
python scripts/check_stonex_trajectory.py $reference "$root\prior\bias-diagnostic\trajectory.csv" --reference-minus-utc 18
```

#### Offline two-pass reconstruction

```text
STONEXSLAM "D:\SLAM_PRJ_002" "D:\CloudScopeCache\X200GO_two_pass_example" 500 300 TwoPass
```

Use a new output directory. A start and duration of `0 0` reconstruct the complete overlapping recording. For an excerpt, the first pass still reads the entire survey. It uses the measured X200GO mounting profile, the rotor, the raw LiDAR and the I2000. The second pass reconstructs the requested interval in its own first-pose frame. Manufacturer poses, LAS and GNSS are used only in separate validation tools.

The I2000 reader decodes the three signed 28-bit accelerometer channels at offsets 8, 12 and 16 of a checksum-verified 0x1b39 frame. It applies the verified header scale at byte 256 and integrates over the same bracketed UTC interval as the gyro. A sequence gap invalidates both measurements for that interval. The mounting transform expresses specific force in the trajectory body axes. The first pass accepts a 4.8 s block when the existing geometric motion detector holds the sensor stationary, the integrated gyro passes the zero-rate check, every scan-mean force magnitude is within 0.3 m/s² of 9.80665 m/s², and the vector RMS variation across scan means is at most 0.2 m/s². The output file `stationary_imu.csv` records the UTC limits, mean body acceleration and mean angular rate for each accepted block across the survey.

Each accepted block contributes to the duration-weighted body gyro bias. The first pass integrates the corrected body rotations between stops, transports the observed gravity directions into that gyro frame, then interpolates the directions between observations. At the ends it propagates from the nearest stop in the same continuous IMU segment. The local gravity direction at the target's first covered pose preserves an inclined start frame. ICP estimates pose and translation with a gyro rotation limit and a tilt limit. The tilt correction uses the shortest rotation between predicted and observed up. The map uses the resulting poses after any loop optimization. If the first pass finds no accepted block, the solver uses the existing calibrated reconstruction and its online bias estimator.

The base tilt tolerance is the stationary detector's angular resolution, 0.12 m at 15 m. Carrying an observation through a long gyro interval increases the tolerance by the median block-rate deviation times the interpolation-weighted distance in time to its supporting stops. The uncertainty at the initial pose also contributes to the tolerance. A single block uses the stationary detector's angular resolution divided by the observed time as its rate uncertainty. The allowance is an empirical bound.

On `SLAM_PRJ_002`, 56 blocks contributed 268.8 s across the survey. Their mean specific-force magnitudes ranged from 9.801 to 9.813 m/s². The estimated body gyro bias was (+0.0230, −0.0501, −0.0019) °/s. A separate axis check compared smoothed acceleration in vendor map coordinates to the second derivative of the vendor positions, after subtracting a constant gravity vector. Among signed axis permutations yielding upward specific force, the decoded XYZ order gave the smallest median residual (0.274 m/s², next candidate 0.667 m/s²). The stationary force directions in the body frame spanned only 10.7°. Fitting three accelerometer offsets and a free gravity magnitude from those directions was poorly conditioned (condition number 1,753). The solver uses the verified header scale and the existing mounting profile.

| Start (s) | Duration (s) | Calibrated RMS / endpoint (m) | TwoPass RMS / endpoint (m) |
| ---: | ---: | ---: | ---: |
| 100.267752 | 180 | 0.157 / 0.236 | 0.157 / 0.241 |
| 420 | 75 | 0.559 / 0.919 | 0.666 / 1.125 |
| 500 | 300 | 1.855 / 3.052 | 0.609 / 0.650 |
| 811 | 45 | 0.266 / 0.313 | 0.294 / 0.364 |
| 1250 | 60 | 0.562 / 0.949 | 0.684 / 1.189 |
| 1500 | 45 | 0.103 / 0.178 | 0.103 / 0.176 |
| 1680 | 60 | 0.375 / 0.656 | 0.374 / 0.671 |
| 1962.267752 | 30 | 0.396 / 0.482 | 0.397 / 0.491 |

On the 500 s excerpt the peak 3D difference fell from 3.504 to 1.280 m. The vendor-Z endpoint component fell from +3.029 to +0.605 m and the endpoint attitude difference from 3.205° to 2.683°. Using the same 56 blocks for bias alone gave a smaller 0.335 m position endpoint with a larger 3.436° attitude difference. A fixed 0.008 rad tilt tolerance throughout the trajectory gave 2.737 m and 1.079°. The stepwise position and attitude comparisons use only the first shared pose for alignment.

For the same excerpt, the median sampled CloudScope-to-vendor nearest-point distance fell from 0.798 to 0.637 m. Median distance to eligible vendor planes changed from 0.124 to 0.148 m, with coverage increasing from 756 to 1,286 of 25,000 probes. These are comparisons with the vendor reconstruction on one instrument and site.

Both modes also completed the entire raw recording with `0 0`. TwoPass published 21,711,710 points and 11,439 poses with full scan gyro coverage. The manufacturer's trajectory covers 11,011 of those poses over 2,202 s. The interpolated reference path length over the common interval is 4,609.06 m and its endpoint displacement is 2,794.74 m. All figures below use the first common pose for alignment and the last common timestamp for the endpoint.

| Full recording, common reference interval | Calibrated | TwoPass |
| --- | ---: | ---: |
| 3D position RMS (m) | 88.209 | 21.924 |
| 3D endpoint difference (m) | 182.827 | 11.778 |
| Peak 3D position difference (m) | 190.854 | 42.733 |
| Signed endpoint difference along vendor Z (m) | −176.618 | +4.319 |
| Attitude RMS / endpoint (°) | 8.552 / 11.125 | 3.643 / 4.518 |

Transforming the body-frame displacements with the vendor attitude at each preceding scan accounts for −174.14 m of the Calibrated endpoint Z difference through attitude and −2.48 m through local translation. For TwoPass those contributions are +7.86 m and −3.55 m. The remaining endpoint difference in vendor XY is (−9.436, −5.570) m. The largest TwoPass discrepancy occurred 1,132 s after the first common pose, with +42.38 m along vendor Z. The per-excerpt and complete runs start in different frames and accumulate different odometry histories.

#### Vehicle-mounted X200GO reconstruction

```text
STONEXSLAM "D:\SLAM_PRJ_002" "D:\CloudScopeCache\X200GO_vehicle_example" 0 0 Vehicle
```

Select `VehicleTurn` in the same command for turn-weighted heading. It runs the same scan matching as `Vehicle` and takes the duration-weighted mean stationary acceleration as the scanner's nominal up direction. The part of up perpendicular to the travel axis defines the heading correction. For measured bias-corrected angular speed ω in rad/s, the gyro weight is ω² / (ω² + 0.06²). The scale is the existing rotation threshold in the stationary detector. Slow motion retains the LiDAR heading correction. The full three-axis rotation rate determines this weight. The algorithm estimates the trajectory and the map from the raw recording without reading the manufacturer trajectory.

Use this experimental mode for a scanner fixed to a platform with a repeatable direction of travel in the scanner frame. It starts with TwoPass and measures that axis from the local scan displacements. Forward and reverse travel contribute to the same axis. The solver requires at least 25 steps of 0.18 m or more and at least 95% of the mean squared direction along one axis. For the full SN_00057 recording the measured fraction was 99.44%.

For each moving scan with a continuous bias-corrected gyro interval, the solver measures the difference between the LiDAR and gyro rotations in the midpoint body frame. It removes the component of the residual rotation vector along the travel axis and applies the transverse correction between two half gyro steps. The travel-axis estimate and the translation update also use the midpoint orientation. For identical LiDAR and gyro increments, processing the inverse increments in reverse order gives the inverse relative motion. Loop optimization and map construction use the resulting poses. Missing gyro intervals retain their relative odometry. A recording without accepted stationary calibration or an interval without a dominant travel axis uses the TwoPass trajectory.

The following Vehicle and Surface benchmark tables used the original scan-end roll estimator (revision `02bc7c8`). On SN_00057/SLAM_PRJ_002 the full Vehicle replay refined 9,832 scans and published 11,439 poses and 21,745,048 map points. The comparison uses 11,011 common poses over 4,609 m with alignment at the first common pose.

| Difference from manufacturer trajectory | TwoPass | Vehicle |
| --- | ---: | ---: |
| Position RMS (m) | 21.924 | 7.828 |
| Maximum position difference (m) | 42.733 | 12.403 |
| Endpoint difference (m) | 11.778 | 9.057 |
| Attitude RMS / endpoint (°) | 3.643 / 4.518 | 1.656 / 2.113 |

The Vehicle peak occurred 1,130 s after the first common pose, two seconds before the TwoPass peak. Its vendor-Z component fell from +42.38 m at the TwoPass peak to +9.8 m at the Vehicle peak. Replacing only the axial rotation correction explains much of the previous peak on this survey. At the endpoint the orientation contribution was (−7.41, −5.00, +9.55) m and the body-displacement contribution was (+6.92, −1.76, −3.55) m in the manufacturer's map axes.

The independent SN_00056/SLAM_PRJ_002 recording used the same instrument and calibration. On its 656 m vendor track the TwoPass and Vehicle RMS differences were 3.818 and 4.673 m, and the respective endpoints were 6.939 and 9.700 m. On the mostly stationary SN_00056/SLAM_PRJ_001 both modes produced a 0.043 m endpoint difference. Its I2000 file interleaves three additional checksum-valid auxiliary frame types with the gyro samples.

On the 500–800 s excerpt of SN_00057 the attitude RMS fell from 1.814° to 0.446°. Position RMS increased from 0.609 to 1.290 m and the endpoint from 0.650 to 3.037 m. The median sampled CloudScope-to-vendor nearest-point distance increased from 0.637 to 0.751 m. Use both pose and map comparisons when evaluating this mode on a new survey.

#### Surface-weighted scan matching

The experimental `Surface` mode refines a moving scan after point-to-point ICP and before inserting it into the local map. It uses the survey's stationary gyro calibration. The reconstruction interpolates gyro rotations at each firing time from intervals of up to 10 ms and retains the TwoPass packet sampling density. Up to 192 probes sample the matched scan. A map point and its eight nearest neighbours define a candidate plane within a radius of 1 m. The smaller tangent variance must exceed both the voxel quantization variance and four times the normal variance. These checks reject lines and noisy patches.

The plane normals, lever arms about the scanner and residual weights give a rotational information matrix after eliminating translation. The solver uses that matrix to weight the ICP rotation relative to the gyro prediction. A flat floor supports pitch and roll while leaving rotation about its normal to the gyro. The translation preserves the centroid of the matched probes. The existing gyro and gravity bounds apply, and the solver checks overlap and RMS again before accepting the pose. This is an implementation of direction-dependent weighting in CloudScope. X-ICP describes the use of correspondence geometry to detect weak registration directions. [X-ICP paper](https://arxiv.org/abs/2211.16335)

The trajectory checker also reports endpoint differences in successive 100 m and 500 m intervals. It interpolates the times of the distance marks along the common reference track, aligns both position and attitude at each interval start, and omits the final partial interval. The complete-track metrics continue to use a single alignment at the first shared pose.

| Common reference track | TwoPass RMS / peak / endpoint (m) | Vehicle RMS / peak / endpoint (m) | Surface RMS / peak / endpoint (m) |
| --- | ---: | ---: | ---: |
| SN_00057/002, 4,609 m | 21.924 / 42.733 / 11.778 | 7.828 / 12.403 / 9.057 | 24.742 / 45.493 / 22.982 |
| SN_00056/002, 656 m | 3.818 / 6.971 / 6.939 | 4.673 / 9.736 / 9.700 | 4.067 / 7.924 / 7.859 |
| SN_00056/004, 655 m | 1.859 / 4.030 / 3.211 | 1.322 / 2.487 / 1.712 | 1.783 / 3.972 / 3.149 |
| SN_00057/002, 500–800 s excerpt | 0.609 / 1.280 / 0.650 | 1.290 / 3.037 / 3.037 | 0.582 / 1.138 / 0.466 |

On the long survey, median / worst endpoint differences for Vehicle and Surface were 0.351 / 0.717 m and 0.369 / 0.709 m on 46 successive 100 m segments. Across nine 500 m segments these were 2.525 / 5.915 m and 1.916 / 8.124 m. At the Surface peak (1,132 s), the accumulated attitude contribution along manufacturer Z was +47.24 m and the body-displacement contribution was −1.91 m. At the Vehicle peak (1,130 s) these terms were +11.62 m and −1.86 m. The two estimators' body-displacement contributions at the endpoint agreed within 0.14 m on every axis. The larger discrepancy comes principally from projecting those steps with different attitudes. Vehicle remains the best measured mode for this full survey.

On the independently started 500–800 s excerpt of SN_00057, Surface reduced the median CloudScope-to-manufacturer plane distance from 0.148 m (TwoPass) to 0.104 m. Eligible neighbourhoods covered 1,286 and 1,391 of 25,000 probes respectively. The median nearest-point distance over the broader samples was 0.637 m and 0.638 m respectively. Both checks used a fixed first-pose alignment and up to 300,000 points per cloud.

Two other implementations were replayed on the same recordings. Using surface residuals to solve the orientation and translation directly gave a 5.514 m endpoint on SN_00056/002 and 35.000 m on SN_00057/002. Weighting ICP rotation with scan-end motion compensation gave 8.272 m and 19.698 m on those recordings. On the 500–800 s excerpt their endpoints were 8.763 m and 1.571 m respectively. The selectable Surface mode uses the weighted rotation and firing-time motion compensation.

Use `--stationary-imu <reconstruction>/stationary_imu.csv` with `scripts/check_stonex_trajectory.py` to compare apparent up at stops. The checker rotates the same measured accelerations by each trajectory at the block midpoints, combines adjacent blocks into stops, and measures the angle from the first stop in each frame. On SN_00057/002 the maximum / final angles across 20 shared stops were 4.016° / 3.958° with the manufacturer poses and 3.273° / 2.833° with Vehicle. This comparison is sensitive to accelerometer calibration, the frame convention and pose drift. The manufacturer logs for all three moving recordings report `Got loop 0` and `rtk opt fail`. Their exported trajectories provide a comparison between reconstructions, while absolute accuracy requires independent control.

A separate mounting and clock check used 147 turning intervals on SN_00057/002 and 59 on SN_00056/002. The intervals were consecutive manufacturer poses spanning more than 3° of rotation. Bias-corrected 1 kHz gyro increments were composed into eight-sample intervals and interpolated at the manufacturer times. Fitting a constant rotation and clock adjustment on the long survey gave a time shift of −0.7 ms, and fitting on the short survey gave −2.4 ms. Applying the short-survey fit to the long survey retained 0.178° interval RMS to three decimals. The long-survey fit changed short-survey RMS from 0.164° to 0.161°. These are comparisons against the manufacturer pose clock and frame. The existing instrument calibration is used in the reconstructions.

#### Comparing both directions of a vehicle replay

`ReverseVehicle` estimates a second trajectory from the raw firings. It uses the same chronological stationary classification, mounting calibration and gyro bias as `Vehicle`, then builds a fresh local map starting at the last scan. It applies the inverse of each bias-corrected gyro increment, compensates each firing to the physical scan start and evaluates gravity there. It buffers the selected scans in memory. The exported map and trajectory share the first chronological pose frame. CSV rows are in increasing UTC order, with reverse poses at scan starts and forward poses at scan ends. The raw gyro export retains its original interval and sign.

```text
STONEXSLAM "D:\SLAM_PRJ_002" "D:\CloudScopeCache\vehicle_forward" 0 0 Vehicle
STONEXSLAM "D:\SLAM_PRJ_002" "D:\CloudScopeCache\vehicle_reverse" 0 0 ReverseVehicle
```

```powershell
python scripts/compare_stonex_directions.py D:\CloudScopeCache\vehicle_forward D:\CloudScopeCache\vehicle_reverse --tilt-threshold-deg 0.5
```

The comparison aligns the first shared position and attitude once and reports the separation of later poses. It decomposes the endpoint difference along the first stationary up direction into accumulated attitude and body-displacement contributions. At each stop the tilt gap is the angle between the same stationary acceleration vectors transformed by the two trajectories. The last column realigns the attitudes at the preceding stop to isolate the intervening part of the route. Processing direction changes the local map against which the scans register, so pose disagreement also reflects registration history.

With a manufacturer `.bin` file, `scripts/check_stonex_trajectory.py --alignment-sensitivity` additionally reports the discrepancy after alignment at the last common pose and after a least-squares rigid fit to all common positions. The latter estimates a rotation and translation from the reference for diagnostic purposes. The first-pose comparison remains the accuracy metric for these replays.

| Full survey | Previous Vehicle RMS / peak / endpoint (m) | Midpoint Vehicle RMS / peak / endpoint (m) | ReverseVehicle RMS / peak / endpoint (m) |
| --- | ---: | ---: | ---: |
| SN_00057/002 | 7.828 / 12.403 / 9.057 | 7.721 / 11.948 / 8.362 | 70.095 / 110.049 / 110.036 |
| SN_00056/002 | 4.673 / 9.736 / 9.700 | 4.689 / 9.766 / 9.731 | 3.696 / 7.239 / 7.222 |
| SN_00056/004 | 1.322 / 2.487 / 1.712 | 1.340 / 2.502 / 1.738 | 0.826 / 1.849 / 1.344 |

On SN_00057/002, reversing just the order of the saved forward TwoPass increments and gyro steps with the previous axial estimator changed the recovered endpoint by 2.179 m. A synthetic turn-and-reverse regression checks reciprocity of the midpoint estimator, including a missing gyro step. The full raw forward replay published 11,439 poses and 21,744,938 map points. The reverse replay published the same number of poses and 21,913,285 points. Both had identical raw gyro increments and stationary observations. The reverse endpoint displacement magnitude was 2,794.185 m against the manufacturer's 2,794.739 m, while the endpoint positions differed by 110.036 m. A whole-track rigid fit needed a 2.355° rotation relative to first-pose alignment and yielded 4.724 m position RMS. This fit uses the manufacturer positions only for evaluation.

Comparing the two raw estimates at 11,438 shared scan boundaries, the tilt gap first stayed at or above 0.5° for five seconds at 152.8 s, after 50.6 m of forward travel. At the third stop, 403.2 m from the start, the position gap was 7.158 m and the tilt gap was 1.236°. At the endpoint the signed gap along the first stationary up direction was +91.454 m, with +92.025 m from accumulated attitude differences and −0.572 m from the differences in body-frame steps. The decomposition identifies attitude as the dominant contribution to the disagreement between directions. It cannot identify which trajectory is physically correct.

On a separate replay of just the first 320 seconds of SN_00057/002, the second stop was at 14 m and the third at 403 m of forward travel. The forward/reverse position and tilt gaps were 0.045 m / 0.165° and 5.838 m / 0.982° respectively. At the end of this excerpt, the attitude and body-displacement contributions along first-stop up were +5.474 m and −0.280 m. Both directions used the same whole-survey calibration, and neither ICP map contained scans from beyond this excerpt.

On the 500–800 s excerpt, the two midpoint runs shared 1,499 scan boundaries. The forward position RMS / endpoint was 1.320 / 3.105 m, and reverse gave 2.562 / 4.597 m. In map checks using each replay's own anchor and time bounds, the median sampled CloudScope-to-manufacturer nearest-point distances were 0.758 m forward and 0.997 m reverse. The median eligible plane distances were 0.220 m (1,086 of 25,000 probes) and 0.248 m (399 of 25,000). The mostly stationary SN_00056/001 reverse run reported 0 m of endpoint displacement and a 0.043 m difference from the manufacturer.

The [X200GO endpoint investigation and experiment plan (Hungarian)](StonexSlamKiserletiTerv.md) records the controlled submap comparisons, packet-density replays and validation criteria.

#### Independent GNSS observations

For a coarse vertical check on SN_00057/002, the median standalone GGA antenna altitude fell by 188.1 m between the first and last of the 20 common stops. The manufacturer's map Z fell by 161.5 m between the corresponding stop times. The calculation used checksum-valid single-point records with numeric metre altitudes during each stationary interval. Map Z depends on the orientation of the manufacturer's local frame, and the GNSS receiver reports antenna altitude. Surveyed height control is still needed to establish absolute accuracy. [GGA altitude and fix fields](https://docs.novatel.com/OEM7/Content/Logs/GPGGA.htm)

The SN_00057 rover recorded 11,474 epochs of compressed range and carrier-phase observations at 5 Hz in its raw `.fmcompb`. RTKLIB 2.4.3 b34 reads the stream following the Stonex file header. The example exports the decoded GPS, Galileo and BeiDou observations. GLONASS carrier recovery requires the satellite frequency channels, which the standard converter did not recover from this stream. [NovAtel RANGECMP format](https://docs.novatel.com/OEM7/Content/Logs/RANGECMP.htm) · [RTKLIB tools](https://www.rtklib.com/)

```powershell
$raw = (Get-ChildItem 'D:\SLAM_PRJ_002\*.fmcompb').FullName
convbin -r nov -v 3.03 -od -os -y R -o rover.obs $raw
```

The separate Ultrak_1 project contains no GCP entries. Its RTK_odometry.txt reproduces the raw receiver latitude, longitude and time for all 45,897 positions within export rounding, so it supplies no independent horizontal check.

An offline kinematic check used 7 July 2026 observations from the SPRN00HUN station, sampled every 30 s, and the daily broadcast navigation file. With GPS L1/L2, interpolated base observations, a 15° elevation mask and an ambiguity ratio threshold of 3, the forward and backward runs each produced 710 one-second epochs. They shared zero epochs classified as fixed in both directions. A separate GPS/GLONASS trial restored the carrier wavelengths using the station's slot table. Of 1,497 common epochs, 12 were fixed in both directions and three agreed within 0.10 m. This is insufficient to establish centimetre accuracy for the trajectory. Vehicle reconstruction uses only LiDAR, rotor and IMU data. [EUREF Sopron station and data licence](https://epncb.oma.be/_networkdata/siteinfo4onestation.php?station=SPRN00HUN) · [Station observations](https://epncb.oma.be/pub/RINEX/2026/188/SPRN00HUN_R_20261880000_01D_30S_MO.crx.gz) · [Broadcast navigation data](https://igs.bkg.bund.de/root_ftp/IGS/BRDC/2026/188/BRDC00IGS_R_20261880000_01D_MN.rnx.gz)

#### Registration libraries evaluated

- KISS-ICP uses robust point-to-point ICP, adaptive correspondence distances and scan motion compensation. Its implementation is a reference for LiDAR-only odometry. [KISS-ICP paper](https://arxiv.org/abs/2209.15397)
- small_gicp provides GICP and voxelized GICP in C++ with Python bindings under the MIT licence. The map checker uses its GICP implementation. A separate scan-to-map replay on this survey used 0.8 m Gaussian voxels, a 0.8 m correspondence gate, 0.18 m sampling, ten covariance neighbours and up to 20 iterations. It reused CloudScope's deskewed scans and stationary decisions, initialized each orientation from the gyro and let registration optimize all six degrees of freedom. Finite fits with at least 20% inliers were retained, including fits at the iteration limit. [small_gicp implementation and benchmarks](https://github.com/koide3/small_gicp)
- FAST-LIO2 fuses IMU measurements with direct scan-to-map matching in an iterated Kalman filter. An X200GO adapter would need calibrated acceleration and angular velocity, the IMU-to-scanner transform and consistent per-point times. The upstream package targets ROS and uses the GPL-2.0 licence. [FAST-LIO2 implementation](https://github.com/hku-mars/FAST_LIO)
- LI-Init jointly estimates the LiDAR-to-IMU transform, time offset, gravity and IMU bias. It provides a reference for testing whether these quantities are observable during an X200GO initialization interval. [LI-Init paper](https://arxiv.org/abs/2202.11006)
- LIO-SAM uses factor graphs to combine odometry, IMU preintegration, GPS and loop closures. Its optimizer, GTSAM, is also available as a C++ library. This is a candidate for combining long-range constraints once their uncertainties and the GNSS antenna offset have been verified. [LIO-SAM](https://github.com/TixiaoShan/LIO-SAM) · [GTSAM](https://gtsam.org/)
