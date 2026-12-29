# SN57/002 · A gyári orientáció reprodukciója

**2026. november 30.** A 4,61 km-es felvételen egy állandó giroszkóp-nullpontkorrekció az illesztésből kihagyott második félidőben 0,469° RMS-eltéréssel követi a gyári irányszöget. Ha csak ezt az irányszög-korrekciót alkalmazzuk a VehicleTurn lépéseire, a végponteltérés 36,144 m-ről 16,781 m-re csökken. A gyári irányszöggel megismételt kontroll 16,115 m-t ad. A gyári dőlés időbeli változása ezért külön reprodukciós feladat.

[Orientáció és megállásonkénti függőleges](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/SN57_FactoryAttitude/orientation.png)

## Melyik futás és melyik időszak?

A finomított LiDAR-rögzítéssel számolt pálya az `X200GO_MountRefine_20261130/57_002-VehicleTurn` futásból származik. Az első közös VehicleTurn-pózhoz igazított teljes 3D orientációeltérés 2,007° RMS, a végén 2,710°. A korábbi `X200GO_VehicleTurn_20261125/57_002` ugyanilyen összevetésben 5,070 m végponteltérést és 1,584° orientációs RMS-t ad.

A közös szakasz az első exportált VehicleTurn-póz után 83,8 s-mal kezdődik. A gyári órából 18 s-ot vontunk le. A helyzeti mérés 11 011 pályapózt, 2202,0 s-ot fed le. Az orientáció idősorában a gyári kulcskockák időpontjait és a közös szakasz két határát használtuk. A módszereket egyszer, a kezdőpózban igazítottuk egymáshoz. A giroszkópot az eredeti minták időközeivel, trapézszabállyal és sorrendhelyes térbeli forgatásokkal integráltuk. A leghosszabb IMU-mintaköz 1,02 ms volt.

## Irányszög és nullponthiba

| Orientáció forrása | Irányszög RMS, teljes szakasz | Irányszög RMS, második félidő | Előjeles eltérés a végén |
|---|---:|---:|---:|
| VehicleTurn | 0,942° | 1,252° | −1,738° |
| Giroszkóp az induláskor mért állandó nullponttal | 2,378° | 3,091° | −4,244° |
| Giroszkóp a megállásokból időben interpolált nullponttal | 3,036° | 2,726° | +1,991° |
| Giroszkóp az első félidőben illesztett állandó nullponttal | 0,346° | 0,469° | +0,308° |

Az első megállás összefüggő IMU-blokkjaiból vett medián nullpont a szenzor tengelyein (+0,000366, −0,000925, −0,000006) rad/s. Ezzel a giroszkóp irányszöge közelebb fut a VehicleTurn-höz (1,457° RMS), mint a gyárihoz (2,378°). Az interpolált nullpont utólagos kontroll, a későbbi megállások méréseit is felhasználja.

Az állandó nullpont hipotézisét egyetlen skalár illesztésével vizsgáltuk. Az első 1101 s gyári irányszögéhez illesztve a nullpont módosítása az induláskori testbeli függőleges mentén −0,000036372 rad/s. A módosított nullpontot az eredeti szögsebességből vontuk ki, majd újraintegráltuk a teljes pályát. A második félidő kezdetén a becslés folyamatosan haladt tovább. A mérés egy felvételen igazolja a modell előrejelző erejét. A gyári szűrő belső súlyai és egy másik felvétel megfelelő nullpontja ebből nyitott kérdés marad.

## Hol gyűlik össze az eltérés?

A gyárihoz viszonyított forgatásvektort három ortogonális tengelyre vetítettük. Az irányszög a gyári térképi Z, a másik két tengely a pillanatnyi vízszintes járműhossztengely és a rá merőleges balra mutató tengely. A karosszéria domináns haladási tengelyét a gyári pályából becsültük. A négyzetes irányegyezés 0,997. A VehicleTurn hossztengely körüli dőléseltérése 1,402° RMS és +1,661° a végén, a kereszttengely körül 1,069° RMS és −1,252°. A két dőléskomponens eredője 400 s-nál 1,015°, 800 s-nál 2,143°, a végén 2,080°. A maximum 2,926° az 1340. másodperc körül.

| Gyári mozgásállapot | Időtartam | VehicleTurn irányszögeltérésének összes előjeles változása |
|---|---:|---:|
| Állás, legfeljebb 0,15 m/s | 245,0 s | +0,596° |
| Lassú mozgás, 0,15–0,35 m/s között | 28,2 s | +0,820° |
| Haladás, 3°/s alatti fordulás | 1789,0 s | −3,936° |
| Kanyar, legalább 3°/s fordulás | 139,8 s | +0,782° |

A mozgásbesorolás kulcskockánként történt, a sebességet a gyári pálya kétszekundumos húrja adja. A teljes előjeles változás visszaadja a végső −1,738°-ot. Az egyenesként besorolt szakaszokon keletkezik a legnagyobb összegzett negatív változás. Ezek a szakaszok adják a menetidő nagy részét is. A kanyarküszöböt 2 és 5°/s között változtatva az egyenes szakaszok összege −3,96 és −3,02° között marad. A dőlés komponensei a járművel fordulnak, így egy éles irányváltáskor a komponensek között átkerülő eltérés önmagában nem jelent új dőléshibát.

## Mit mondanak a megállások?

A húsz megállásban az átlagolt gyorsulás irányát a megfelelő pálya pillanatnyi orientációjával forgattuk a térképbe. Ez az eljárás figyelembe veszi a jármű tényleges dőlését is. A gyári térképi Z-hez képest a mért függőleges 0,415–2,633° között van. Az első közös megállásban mért irányhoz képest a gyári változás maximuma 4,016°, az utolsó megállásban 3,958°. A VehicleTurn megfelelő értékei 2,961° és 2,692°. Az irány több perc alatt elfordul, közben részben vissza is tér. Ez összeegyeztethető lassan változó gravitációbecsléssel. Hasonló megfigyelést okozhat az orientáció sodródása vagy a LiDAR-térképhez igazítás is. A gyári gravitációállapot és az illesztés előtti, illetve utáni gyári orientáció nincs jelen ebben a mérésben.

## Mennyi a javulás az irányszög cseréjéből?

| Az újravetítésben alkalmazott irányszög-korrekció | Helyzeti RMS | Végponteltérés |
|---|---:|---:|
| Eredeti VehicleTurn | 19,248 m | 36,144 m |
| Első félidőben illesztett állandó nullpontú giroszkóp | 10,336 m | 16,781 m |
| Gyári irányszög, diagnosztikai kontroll | 10,068 m | 16,115 m |

A két orientáció közötti forgatásból a gyári Z körüli csavarást vettük ki. Ezzel forgattuk el az eredeti VehicleTurn helyzetlépéseit a lépés kezdőidejében. A vízszintes tengelyek körüli korrekciót kihagytuk. A teljes háromtengelyű gyári orientációval történő visszavetítésből 0,761 m marad. Az eredeti végponteltérés vektorfelbontásában az orientációs tag hossza 36,098 m, a testbeli elmozdulás tagjáé 0,761 m, vektorösszegük hossza 36,144 m.

**Javasolt VehicleTurn-kísérlet.** A tervezett 0,1 s-os, minden csomagot használó alapfutás után a `StonexVehicleTrajectory.Refine` irányszögágában külön lehessen vizsgálni az indulási függőleges menti nullpontot és az egyenes szakaszok giroszkópsúlyát. Az itt illesztett érték mérési kontroll. A tényleges becslőhöz a nullpontot független forrásból kell meghatározni, például megfelelő sebességű egyenes szakaszok GNSS-irányváltozásából, majd az SN56 kontrollokon ellenőrizni. A dőléshez külön kísérletben érdemes naplózni az IMU-előrejelzés és a LiDAR-frissítés orientációját. A teljes 3D orientációra előírt 0,5° RMS és az 5 m-es végpontcél továbbra is nyitott.

## Megismétlés

PowerShellből a CloudScope gyökerében, NumPy, SciPy és Matplotlib használatával futtatható.

```powershell
$run = 'D:/CloudScopeCache/X200GO_MountRefine_20261130/57_002-VehicleTurn'
$ref = 'D:/SLAM_PRJ_002/REAL_SLAM/optimised_2026-07-07_18-25-30_132.bin'
$imu = 'D:/CloudScopeCache/X200GO_ExternalSLAM_20261125/57_002.imu'
python scripts/diagnose_stonex_factory_attitude.py $ref "$run/trajectory.csv" $imu "$run/stationary_imu.csv" artifacts/SN57_FactoryAttitude --reference-minus-utc 18
```

Az [orientációs idősor](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/SN57_FactoryAttitude/attitude.csv) a kezdethez igazított, felhalmozódott eltéréseket adja meg. Az [intervallumok táblázatában](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/SN57_FactoryAttitude/intervals.csv) az orientációt minden intervallum elején újra a gyárihoz igazítottuk, így az ott szereplő szögek az egyes intervallumokon keletkezett helyi forgáseltérések. A [megállási táblázat](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/SN57_FactoryAttitude/stops.csv) külön közli a térképi Z-hez és az első megállás függőlegeséhez viszonyított szöget.

## 2026. december 1. · Az IMU-előrejelzés és a LiDAR-illesztés

A sűrű, 0,1 másodperces VehicleTurn visszajátszásban a LiDAR-illesztés egy mozgó szkennelés alatt körülbelül 0,050°-kal módosíthatja a giroszkóp által előre jelzett orientációt. Az SN57/002 felvétel 1260–1320. másodpercét nyers adatokból, a szakasz elején újraindított helyi térképpel számolva 527 mozgó frissítésből 479 elérte a megengedett szög 99%-át. A gyári orientációhoz viszonyított 3D RMS a giroszkóplépéseket önállóan integrálva 0,264°, az elfogadott ICP-pózokkal 0,318°, a VehicleTurn utófeldolgozása után 0,230°. Az SN56/002 felvétel 100–160. másodpercén mind a 407 mozgó frissítés elérte a korlátot, miközben az ICP 0,615°-ról 0,373°-ra javította az RMS-t.

A kísérleti `VehicleTurnDenseHalf` minden érvényes giroszkóplépésnél megfelezi a VehicleTurn által megtartott maradék forgást. Az elmozdulást a módosított lépés középorientációjával viszi tovább. A súly rögzített, a becslő bemenete a nyers mérés. A négy teljes, hurokzárás nélküli sűrű futás mentett lépésein azonos kezdőpóz-illesztéssel az alábbi értékeket kaptuk.

| Felvétel | VehicleTurnDense végpont | Felezett korrekció, újravetített végpont | 3D orientáció RMS, eredeti → felezett |
|---|---:|---:|---:|
| SN56/002 | 6,341 m | 4,855 m | 1,178° → 0,969° |
| SN56/003 | 2,892 m | 2,570 m | 0,515° → 0,458° |
| SN56/004 | 1,140 m | 1,069 m | 0,621° → 0,639° |
| SN57/002 | 62,796 m | 19,459 m | 2,538° → 1,544° |

A régi sűrű futásoknál a giroszkóplépés rekonstrukciója az X200GO2601217 IMU-rögzítését, a teljes mérés igazolt álló blokkjaiból időtartammal súlyozott nullpontot és a rögzített álló pózokat használja. A két részfutásban a közvetlenül naplózott és a rekonstruált giroszkóplépés közötti legnagyobb különbség 0,000004° alatti volt. A szakasz elején újraindított nyers futások és a meneten belül kivágott időablakok eltérő térképi előzményekből indulnak.

Mindkét 60 másodperces részszakaszt az új C#-módban is újraszámoltuk nyers adatokból. A felezés az SN57 szakaszán 0,204 m-ről 0,202 m-re csökkentette, az SN56 szakaszán 0,317 m-ről 0,357 m-re növelte a végponteltérést. Az újravetített és a tényleges C#-pálya között mind az 1200 pózt ellenőrizve a legnagyobb különbség 0,025 mm és 0,000025° volt.

Az alábbi parancsok a tároló gyökeréből reprodukálják az SN57 részfutást. A `rotation_trace.csv` közös térképi rendszerben rögzíti az előző ICP-pózból előre jelzett és az elfogadott ICP-orientációt. Az álló vagy szinkronizált előrejelzés nélküli sorokban a predikció mezői üresek. A `trajectory.csv` tartalmazza a végső orientációt.

```powershell
dotnet run -c Release --project Source/CloudScope.CommandChecks -- --stonex-replay D:/SLAM_PRJ_002 artifacts/sn57-trace 1260 60 VehicleTurnDense --trace-rotations
$ref = (Get-ChildItem D:/SLAM_PRJ_002/REAL_SLAM/optimised_*.bin).FullName
python scripts/diagnose_stonex_rotation_stages.py $ref artifacts/sn57-trace --reference-minus-utc 18 --window-seconds 10 --windows artifacts/sn57-ablakok.csv
dotnet run -c Release --project Source/CloudScope.CommandChecks -- --stonex-replay D:/SLAM_PRJ_002 artifacts/sn57-half 1260 60 VehicleTurnDenseHalf
```

## GNSS-menetirány mint független irányszögmérés

A `scripts/stonex_gnss_heading.py` offline kísérlet a SLAM-pálya vízszintes menetirányát a nyers RMC-üzenetek menetirányával veti össze. A vízszintes síkot az első közös igazolt megállás gyorsulásvektora adja. A becslés legalább 2 m/s haladási sebességű mintákat használ. A GNSS-minta mindkét oldalán legfeljebb 3°/s-os irányváltozás megengedett. Minden legalább három használható mintát tartalmazó 30 másodperces ablak egy szavazatot kap.

Az első félidő ablakain a szögkülönbség és a mozgásban töltött idő közé Theil–Sen-egyenest illesztünk. A második félidő külön ablakain az állandó szögeltolás és az egyenes előrejelzésének medián abszolút szöghibáját hasonlítjuk össze. Ha az egyenes pontosabb, a teljes pálya lépésein az első félidőből származó meredekséget alkalmazzuk az indulási függőleges körül. Rögzített póznál a korrekció időszámlálója áll. Az eljárás a gyári pályához csak a kész eredmény pontozásakor fér hozzá.

| SN57/002 bemeneti futás | Végpont a GNSS-kísérlet előtt | Végpont a GNSS-kísérlet után | Helyzeti RMS előtte → utána |
|---|---:|---:|---:|
| VehicleTurnDense | 62,80 m | 34,97 m | 36,26 → 22,76 m |
| VehicleTurnDenseHalf | 19,46 m | 15,88 m | 14,00 → 12,37 m |
| VehicleTurn, finomított rögzítés | 36,14 m | 23,98 m | 19,25 → 13,30 m |
| VehicleTurn, november 25. | 5,07 m | 5,07 m | 5,27 → 5,27 m |

Az SN57 felezett futásán a 27 tanítóablakból becsült sodródás −0,105°/1000 mozgásban töltött másodperc. A 23 későbbi ablakon az állandó eltolás 0,536°-os hibájához képest a sodródásos modell 0,496°-ot ad. Egy-egy tanítóablak kihagyásával a meredekség −0,354 és +0,118°/1000 s között változik. A 27 ismétlésből csak 9 támogatja egyszerre az eredeti előjelet és a kisebb ellenőrzési hibát. A sűrű alapfutásnál ugyanez 25/27, a finomított rögzítésű normál futásnál 26/27. A kihagyásos próba az eredmény érzékenységét jelzi. A kísérleti program a teljes tanítófélidő és az ellenőrző félidő összevetése alapján választ.

Mindhárom mozgó SN56-mérésnél az állandó eltolás adott kisebb ellenőrzési hibát, a sűrű és a felezett futásnál egyaránt. A külön gyári irányszögkontrollban az SN57 felezett, GNSS-sel korrigált pályáján a gyári irányszög időbeli változását átvéve 4,92 m végponteltérés maradt. Csak a gyári dőléskorrekcióval 12,08 m, a teljes gyári orientációs korrekcióval 1,03 m adódott. Ezekben a kontrollokban az eredeti testbeli elmozdulásokat vetítettük újra.

```powershell
$gnss = (Get-ChildItem D:/SLAM_PRJ_002/*_Rtk.dfnav).FullName
python scripts/stonex_gnss_heading.py artifacts/RotationStudy/SN57_002_half_trajectory.csv artifacts/FactoryReplay/dense57/stationary_imu.csv $gnss artifacts/sn57-course.csv
$ref = (Get-ChildItem D:/SLAM_PRJ_002/REAL_SLAM/optimised_*.bin).FullName
python scripts/check_stonex_trajectory.py $ref artifacts/sn57-course.csv --reference-minus-utc 18
```
