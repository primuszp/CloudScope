# Stonex X200GO felmérés georeferálása EOV-be

[A mérési fájlok előkészítése](Reference/README.md)

A saját SLAM-feldolgozás helyi koordinátákban adja a pályát és a pontfelhőt. Ez a folyamat a pályát a bemért jeltárcsákra és a felmérés saját GNSS-pontjaira illeszti, majd a pontfelhőt EOV-ben (EPSG:23700) írja ki LAS 1.2 fájlokba.

## Lépések

1. **Szintezett pálya.** A `VehicleTurnLevel` visszajátszás a VehicleTurn-pályát a megállásokban mért átlagos függőlegesre forgatja:

   ```
   dotnet CloudScope.CommandChecks.dll --stonex-replay <felmérés> <kimenet>/level 0 0 VehicleTurnLevel
   ```

2. **Pontfolyam.** A LiDAR-visszaverődések időbélyeggel, a LAS-exporthoz:

   ```
   dotnet CloudScope.CommandChecks.dll --stonex-export-returns <felmérés> <kimenet>/returns.bin 0
   ```

3. **Georeferálás.** A `scripts/georeference_stonex_trajectory.py` illeszti a pályát:

   ```
   python scripts/georeference_stonex_trajectory.py <felmérés> <kimenet>/level/trajectory.csv <kimenet>/georef \
       --plates D:/CloudScopeData/Reference/Jeltarcsak/jeltarcsak_eov.csv <jeltárcsa-találatok.csv> <kivágások mappa> <REAL_SLAM/optimised_*.bin>
   ```

   A kimenet egy új mappa a következő fájlokkal:
   - `trajectory.csv` – a pálya EOV-ben: x = EOV Y (kelet), y = EOV X (észak), z = magasság;
   - `gnss_fixes.csv` és `gnss_fixes.las` – a GNSS-pontok a maradék eltérésekkel;
   - `plates.csv` – a jeltárcsák illesztési és kihagyásos hibái;
   - `report.txt` – összefoglaló.

4. **LAS-fájlok.** A georeferált pálya szerint, EOV-jelöléssel:

   ```
   python scripts/export_stonex_factory.py <felmérés> <kimenet>/georef/trajectory.csv <kimenet>/returns.bin <kimenet>/las_part_<i> \
       --rate 100000 --epsg 23700 --part <i>
   ```

   A felmérés kb. 550 s-os részekre oszlik. A `--part` nélkül egy futás írja ki az összes részt. A `--rate` a másodpercenként kiírt pontok felső határa.

## Az illesztés modellje

A szintezett helyi pályára:

world(t) = Rz(ψ) · local(t) + eltolás + c(t)

- **ψ és az eltolás:** egyetlen irányszög és 3D eltolás. Legalább két jeltárcsa esetén ezeket a jeltárcsák határozzák meg, egyébként a GNSS.
- **c(t):** a lassan változó sodródás-korrekció. Darabonként lineáris, 60 s-onként van egy csomópontja, és egy második differenciás előfeltétel (0,5 m csomópontonként) simán tartja.
- **Súlyok:** a jeltárcsák 3 cm-es szórással szerepelnek. A GNSS-pontok 1,5 m-es vízszintes és 3 m-es magassági szórással, robusztus (Huber) súlyozással.
- **A GNSS rendszeres hibája:** a vevő önálló GPS-megoldást ad, RTK nélkül. Az állandó GNSS-eltérést a jeltárcsák mellett külön ismeretlenként becsüljük.
- **Irányszög-korrekció:** a c(t) hajlásából minden póz kap egy függőleges tengely körüli fordulatot is, így a pásztázások követik a korrigált útvonalat. A jeltárcsák megfigyelése a karjuk ugyanilyen elfordulásával számol.
- **Magasság:** a GNSS-magasság a GGA-üzenet tengerszint feletti magassága (EGM96 geoid). A vonatkoztatást a jeltárcsák bemért magasságai adják.

**Ellenőrzés:**
- minden jeltárcsát egyszer kihagyunk, és a többiből jósoljuk meg az EOV-helyzetét;
- a GNSS-pontok minden második 60 s-os szakaszát felváltva kihagyjuk és megjósoljuk.

## SN57/002 (D:\SLAM_PRJ_002)

A felmérés 38 perces és 4,6 km hosszú, 6 bemért jeltárcsával, 2287 GNSS-ponttal (GGA-minőség 1: önálló GPS). A futás a `D:/CloudScopeCache/X200GO_Georef_57_002` mappában van.

| Mérőszám | Vízszintes | Magassági |
|---|---:|---:|
| Jeltárcsák illesztési RMS-e | 0,026 m | 0,024 m |
| Jeltárcsák kihagyásos RMS-e | 0,87 m | 2,15 m |
| GNSS-pontok kihagyásos RMS-e | 1,42 m | 1,91 m |
| A GNSS állandó eltérése (K / É / magasság) | +0,87 / +2,07 m | +3,00 m |

A pálya a jeltárcsáknál centiméterre illeszkedik. A közöttük lévő 0,7–1 km-es szakaszokon a jeltárcsák kihagyásos hibája mutatja a pontosságot: kb. 0,9 m vízszintesen és 2 m magasságban. Ott a pályát a SLAM és a zajos GNSS együtt tartja.

A GNSS-pontok a jeltárcsákhoz képest kb. 2,3 m-rel északkeletre és 3 m-rel magasabban vannak. Csak GNSS-szel illesztve a jeltárcsákon 2,4 m vízszintes és 3,7 m magassági RMS-hibát mértünk.

A beállítások próbájában (simítás 0,02–5 m, csomóköz 30–120 s, GNSS-szórás 1–3 m, valamint GNSS nélkül) az alapértékek adták a legkisebb kihagyásos hibát a jeltárcsákon. GNSS nélkül, merev simítással a hiba 1,9 m vízszintesen és 5,3 m magasságban volt.

**Javítási lehetőségek:**
- **Sűrűbb jeltárcsák:** néhány száz méterenként egy jeltárcsa a teljes útvonalon centiméteres közelébe vinné a pontosságot.
- **RTK-s GNSS:** ugyanezt a hatást érné el.
- **A SLAM magassági sodródása:** a gyengébbik összetevő. A pont–sík illesztés kísérletben ez felére csökkent (`VehicleTurnPlane`).
