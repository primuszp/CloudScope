# Automatikus LiDAR–IMU kalibráció

2026. december 16. • [Stonex munkafolyamat](StonexFeldolgozas.md) • [Profilkezelés](StonexCalibration.md) • [Részletes mérések](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/rig_validation.csv)

**A kísérleti `Auto` mód a LiDAR és az IMU közti elfordulást, a két origó közti vektort és az állandó óraeltolást becsüli.** A három összetevő elfogadása külön feltételekhez kötött. A négy járműves mérésből a teljes fizikai eltolást egyik esetben sem lehetett megbízhatóan meghatározni. A meglévő, bemért műszerprofilokat megtartottuk.

## Használat

```text
STONEXINFO "D:\Meres\Nyers"
STONEXSLAM "D:\Meres\Nyers" "D:\Munka\auto-kalibracio" 0 300 Auto
```

A `STONEXCALIBRATE` továbbra is csak az álló helyzetből mérhető forgástengelyt számítja. A teljes kísérlethez használd a fenti `Auto` módot. A helyi LiDAR-pálya elkészülte után az eljárás újraolvassa a kiválasztott szakaszok nyers pontjait és az I2000 adatait. Megfelelő mozgás hiányában az önálló LiDAR-eredmény megmarad.

| Kimenet | Mit jelent? |
|---|---|
| `cloudscope-rotor.json` | Két álló söprésen ellenőrzött forgástengely. |
| `cloudscope-rig-check.json` | Két kiértékelhető illesztés esetén készül. Az `a` és `b` mező a szabad fizikai eltolású próbákat, a `fixedA` és `fixedB` szükség esetén a rögzített origóval megismételt próbákat tartalmazza. A visszautasított vektorok csak diagnosztikai adatok. |
| `cloudscope-calibration.json` | Csak elfogadott tájolás esetén készül. A `leverArmEstimated` jelzi, hogy használható-e a fizikai eltolás. A `false` melletti nullvektor helyi origó. A hiányzó vagy `null` értékű `imuOffsetSeconds` ismeretlen időkorrekciót jelent. |

A forgatás a nyers IMU-tengelyektől a helyi LiDAR-rendszerbe visz. Az eltolás az IMU origójától a lézer origójáig mutat, helyi tengelyekben, méterben. A program a LiDAR `t` időpontjához az IMU `t + imuOffsetSeconds` időpontját használja. Az időeltolás a videók expozíciós késleltetésétől és a rotorjeladó idejétől független. Órafrekvencia-eltérést vagy menet közben változó késést ez a modell nem becsül.

A helyi profilt csak külön ellenőrzés után tedd a nyers mappába. Elsőbbséget élvez a beépített profillal szemben. A következő `Calibrated` vagy `Timed` futás már alkalmazza a mentett értékeket, az eredeti `Auto` pálya változatlan. Az automatikus profilból hiányzik a kamerakalibráció. A `STONEXINFO` jelzi a profil eredetét és az alkalmazott óraeltolást.

## Számítás és ellenőrzés

1. A [kezdő tájolás](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexImuAlignment.cs) az 1,6 másodperces LiDAR- és giroszkóp-elfordulásokból készül. Legalább 24 használható elfordulás és több forgástengely szükséges. Ha van elegendő álló mérés, annak átlagából korrigáljuk a giroszkóp alapeltérését.
2. A [mozgásszakaszok kiválasztása](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexRigCalibration.Input.cs) legfeljebb 36, egymást át nem fedő, 3,2 másodperces szakaszt tart meg a nagyobb elfordulások alapján. Az IMU-méréseket 1 ms-os lépésekben integráljuk. A hiányos szakaszokat kizárjuk. A LiDAR-pálya és a kezdő- és végpontot összekötő egyenes eltérése segít a kezdeti gravitációbecslésben.
3. A [síkillesztés](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexRigCalibration.Planes.cs) a lézerpontokat a saját mérési idejükön vetíti közös rendszerbe. Szakaszonként külön kezeli a sebességet és a gravitációt. Közösen becsüli a három forgatási és három eltolási összetevőt, valamint az időeltolást. Az eltérő időpontokban észlelt síkfelületek vastagságát robusztusan súlyozva minimalizálja.
4. A [minőségi ellenőrzés](../Source/CloudScope.Core/Loading/Stonex/Calibration/StonexRigCalibration.cs) időrendben váltakozva kettéosztja a szakaszokat. Mindkét rész ugyanabból a kezdő tájolásból indul, majd külön illeszkedik. Az egyezés ismételhetőségi próba. A második rész nem független külső etalon.

### A mentés szabályai

- Mindkét részben legalább 6 illeszthető szakasz és legalább 100 síkfolt kell a közös becslés elfogadásához. A súlyozott síkmaradék RMS-e 20 mm alatt legyen.
- Fizikai eltolásnál a két vektor különbsége 40 mm alatt, a leggyengébb tengely becsült szórása 25 mm alatt legyen. Ha ez nem teljesül, a program az eltolás szabad paraméterei nélkül újrailleszti a másik két mennyiséget. Az eltolást csak elfogadott közös tájolással és órakorrekcióval menti.
- A két becsült tájolás különbsége 2° alatt, az eltolás rögzítésekor tapasztalt szögváltozás és a becsült szórás 1° alatt legyen. Ha a közös megoldás bizonytalan, a korábbi elfordulásalapú módszer csak a saját ellenőrzése és a síkalapú középértékkel való 2° alatti egyezés esetén használható a két sikeresen illesztett rész mellett. A `fallbackUsed` ezt külön jelzi. Ha a síkok eleve nem értékelhetők, csak a korábbi tájolásbecslés áll rendelkezésre.
- A két időeltolás eltérése, becsült szórása és az eltolás rögzítésekor tapasztalt változása egyaránt 1 ms alatti legyen. A ±40 ms-os keresési tartomány határán és elfogadott tájolás hiányában nincs órakorrekció.
- A normálegyenletekből származó szórás a pontmaradékokat függetlennek feltételezi, ezért optimista lehet. A mérésből származó `pcl2imuT` hossza itt csak ellenőrző adat. A program nem írja be egy bizonytalan megoldás helyére. A [gyári YAML külön vizsgálata](StonexPclFrame.md) a tengelyrendszert és az eltolás előjelét ellenőrzi.

## Visszamérés az X200GO2601217 műszeren

Mindegyik felvételből két különböző hosszúságú szakaszt vizsgáltunk, 600 és 1500 pózzal. A szakaszok részben átfedhetik egymást. A négy nyers könyvtár azonos műszert és YAML-fájlt tartalmaz. Sem a tárcsák koordinátáit, sem a bemért műszerprofilt vagy a gyári pályát nem használtuk a becsléshez.

A táblázatban a **szögeltérés** a síkalapú tájolásjelölt és a korábbi profil különbsége közös tengelyrendszerben. A **vektorok eltérése** a két szabad eltolásbecslés különbségének hossza, nem a szenzorok távolsága. Az **órajelölt** a két becslés átlaga. Az utolsó oszlop jelzi, mely értékek kerültek ténylegesen profilba.

| Felvétel | Kezdés + hossz (s) | Szögeltérés | Vektorok eltérése | Órajelölt | Mentett eredmény |
|---|---:|---:|---:|---:|---|
| SN56/002 | 310 + 120 | 0,51° | 1108 mm | −0,158 ms | Tájolás |
| SN56/002 | 130 + 300 | 0,39° | 483 mm | +0,225 ms | Nincs |
| SN56/003 | 25 + 120 | 1,48° | 557 mm | −0,351 ms | Korábbi módszerrel becsült tájolás és órakorrekció |
| SN56/003 | 155 + 300 | 0,61° | 1400 mm | −0,360 ms | Nincs |
| SN56/004 | 180 + 120 | 1,25° | 390 mm | +0,932 ms | Nincs |
| SN56/004 | 10 + 300 | 0,29° | 445 mm | +0,252 ms | Korábbi módszerrel becsült tájolás és órakorrekció |
| SN57/002 | 1560 + 120 | 0,65° | 343 mm | +0,395 ms | Nincs |
| SN57/002 | 1750 + 300 | 0,92° | 625 mm | +0,401 ms | Nincs |

Az elmentett tájolások eltérése a korábbi profiltól az SN56/002 rövid szakaszán 0,51°, az SN56/003 rövid szakaszán 1,34°, az SN56/004 hosszú szakaszán 0,47°. A korábbi profil összehasonlítási alap, saját bizonytalansággal. A szögeltérés nem minősíti a pálya geodéziai pontosságát.

A YAML-ban szereplő eltolás hossza 118,1 mm. A szabad eltolásbecslések közötti 343–1400 mm-es eltérés minden próbában meghaladta a 40 mm-es határt. A négy felvétel egyikéből sem jött létre teljes, újrahasználható LiDAR–IMU kalibráció. A 120 másodperces szakaszokon a LiDAR-pálya és a térkép SHA-256 lenyomata mind a négy esetben megegyezett az előző `Auto` változat eredményével.

### Kontrollok és ismétlés

- A [szintetikus teszt](../Source/CloudScope.CommandChecks/StonexRigChecks.cs) ismert tengelyekkel, 47, −75 és 93 mm-es vektorkomponensekkel, −7 ms késéssel, változó sebességgel és zajos falpontokkal ellenőrzi a becslést. A forgatáshiba 0,12° alatti, a vektorhiba 5 mm alatti, az időhiba 0,5 ms alatti. Egyetlen tengely körüli forgásnál a program elutasítja a térbeli megoldást.
- Az SN56/003 nyers IMU-fájljának külön másolatában [nyolc mintával késleltettük](../scripts/perturb_stonex_imu.py) mind a hat csatornát. Ugyanazon a 25–145 s közötti szakaszon −0,351 ms helyett +7,638 ms lett a becslés. A 7,990 ms változás jól követi a beadott késést. A próba az abszolút időszinkron hibáját nem méri. Visszatöltés után a 72. másodperctől indított 8 másodperces `Timed` próba mind a 40 pásztázása kapott giroszkópadatot.
- A [CSV](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexCalibration/rig_validation.csv) tartalmazza a két külön vektort, az időeltolásokat, a síkmaradékokat és az elfogadási állapotot. Az összehasonlításhoz a korábbi profil nullhelyzeti fejforgatásának inverzét balról megszoroztuk a becsült nullhelyzeti fejforgatással. Ezzel a forgatással vittük át a korábbi tájolást és eltolást a helyi rendszerbe. A késleltetett másolat külön kontrollsor.

A parancssori ismétléshez a táblázat kezdetét és hosszát használd, minden futásnál új kimeneti könyvtárral. A felvétel nyers könyvtárában a kísérlethez nem volt mentett rotorprofil.

```powershell
$cli = "Source/CloudScope.CommandChecks/bin/Release/net11.0/CloudScope.CommandChecks.dll"
dotnet $cli --stonex-replay "D:\SN_00056\SLAM_PRJ_004" "D:\Munka\auto-004" 10 300 Auto
```

**Következő terepi próba.** A fizikai eltolás ellenőrzéséhez azonos merev szenzorrögzítéssel, állandó felületek között, álló kezdéssel és befejezéssel érdemes külön kalibrációs felvételt készíteni. Több tengely körül, mindkét irányban, változó szögsebességgel ismételt mozdulatok szükségesek. Független fizikai bemérés és egy másik műszer adata segítene különválasztani a becslési hibát a korábbi referencia bizonytalanságától.
