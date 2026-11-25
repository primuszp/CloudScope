# Stonex X200GO – a végponteltérés vizsgálata

## Kiinduló mérések

A cél a nyers LiDAR-, forgójeladó- és IMU-adatokból becsült pálya javítása. A gyári pályával az első közös pozíció és orientáció szerint illesztünk, majd minden további pózt ebben a rögzített rendszerben értékelünk. A három mozgó felvétel gyári naplója nulla hurokzárást és sikertelen RTK-optimalizálást jelez. A gyári pálya az egyezés mércéje. Az abszolút térbeli pontossághoz függetlenül bemért ellenőrzőpont vagy igazolt pontosságú antennapálya szükséges.

| Felvétel és közös úthossz | Vehicle előre, RMS / maximum / végpont (m) | Vehicle visszafelé, RMS / maximum / végpont (m) |
| --- | ---: | ---: |
| SN57/002, 4609 m | 7,721 / 11,948 / 8,362 | 70,095 / 110,049 / 110,036 |
| SN56/002, 656 m | 4,689 / 9,766 / 9,731 | 3,696 / 7,239 / 7,222 |
| SN56/004, 655 m | 1,340 / 2,502 / 1,738 | 0,826 / 1,849 / 1,344 |

Az SN57/002 hosszú pályán a visszafelé számolt végpont kezdőponttól mért távolsága csak 0,554 m-rel tér el a gyáritól, a végpontok mégis 110,036 m-re vannak egymástól. Az előre és visszafelé számolt pálya között már 50,6 m után öt másodpercen át fennáll a legalább 0,5°-os dőléseltérés. A végponton az első megálláskor mért függőleges mentén az orientációk különbségének hozzájárulása +92,025 m, a szenzorhoz rögzített rendszerben mért lépéseké −0,572 m. Ez a két feldolgozási irány **egymás közti** eltérésének felbontása. Az előremeneti 8,362 m-es gyári eltérés eredete ettől még nyitott.

A gyári pályával közös 11 011 időponton külön felbontottuk az előremeneti eltérést. Minden lépést az előző gyári orientációval is a térképre vetítettünk. A két vetület különbsége az orientációs tag, a maradék a helyi lépés hozzájárulása. A tengelyek a gyári térképhez tartoznak.

| SN57/002, előre | Orientációs tag XYZ (m) | Helyi lépések tagja XYZ (m) | Eredő XYZ (m) |
| --- | --- | --- | --- |
| Legnagyobb eltérés, 1130 s | +2,74 / −1,03 / +10,88 | +3,96 / −3,07 / −1,88 | +6,69 / −4,10 / +9,01 |
| Végpont, 2202 s | −6,93 / −4,91 / +8,61 | +6,92 / −1,76 / −3,57 | −0,01 / −6,67 / +5,04 |

A végponton X-ben szinte teljes a kioltás, Y-ban összeadódnak a tagok. A magassági komponens javításához a dőlést, a teljes végpont javításához a helyi lépések irányát is vizsgálni kell. Ez a felbontás egy adott pályán számszerűsíti a hatást. Egy orientációs beavatkozás az újraillesztett lépéseket is megváltoztathatja.

A csak az első 320 másodpercből épített térképen a harmadik megállásnál már 5,838 m és 0,982° az irányok közötti rés. Ezért itt olcsón próbálható egy beavatkozás. A korábbi felületsúlyozás egy másik, 500–800 s közötti részleten 0,466 m-es végponteltérést adott, a teljes felvételen viszont 22,982 m-t. Egyetlen jó részlet alapján ezért kockázatos becslőt választani. [Korábbi kísérletek, pálya- és térkép-összehasonlítások](OpenPointcloudIntegration.md)

## Páros próba a nyers adatokon

Minden második másodpercben ugyanazt a pásztázást illesztettük nyolc korábbi, majd nyolc későbbi pásztázásból épített helyi térképhez. A vizsgált pásztázás mindkét térképből kimaradt. Oldalanként megfordítottuk a beszúrás sorrendjét is, mert a térkép voxelenként az első pontot tartja meg. Egy összehasonlításon belül közös a kiinduló póz, a mozgáskompenzáció, a 0,18 m-es voxel és a 0,65 m-es egyezési sugár. A próba egyszer az előremeneti, egyszer a visszameneti mentett pálya pózait rögzítette. A gyári pózok egyik illesztésbe sem kerültek be.

A táblázat a két illesztés között mért dőléskülönbség mediánját mutatja az előremeneti pályán kijelölt 50–400 m közötti mintákon. A dőlést az első megálláskor mért függőlegeshez viszonyítjuk. A forgatás legfeljebb 0,10°-kal térhetett el a közös kezdőorientációtól egy 0,2 s-os pásztázás alatt. A két sorrenddel kapott oldaleltérést időpontonként átlagoljuk, majd az időpontokon veszünk mediánt. A sorrendhatást ugyanígy, azonos oldalon mérjük.

| Felvétel, rögzített pálya | Időpont | Korábbi ↔ későbbi térkép, minden 10. csomag | Fordított beszúrás, minden 10. csomag | Korábbi ↔ későbbi térkép, minden 5. csomag |
| --- | ---: | ---: | ---: | ---: |
| SN57/002, előre | 70 | 0,0504° | 0,0117° | 0,0418° |
| SN57/002, vissza | 70 | 0,0528° | 0,0121° | 0,0471° |
| SN56/004, előre | 79 | 0,0416° | 0,0107° | 0,0338° |
| SN56/004, vissza | 79 | 0,0496° | 0,0093° | 0,0327° |

Mindegyik időponton használható volt mind a négy illesztés. Az SN57 előremeneti pályán 66/70 esetben nagyobb az oldalhatás a sorrendhatásnál. A korábbi és későbbi térkép közötti medián pozíciókülönbség itt 1,86 cm, a beszúrási sorrendé 0,45 cm. Szögkorlát nélkül a két dőlésérték 0,0787° és 0,0166°. A második felvétel külön mérés, de már szerepelt a korábbi fejlesztési kísérletekben.

Az álló kontrollhoz a teljes pásztázási ablaknak egy álló IMU-szakaszba kellett esnie. Az SN57 előremeneti pályán 57 ilyen időpont volt. A korábbi és későbbi térképekhez illesztés medián dőléskülönbsége 0,1002°, sűrűbb mintával 0,0957°. A szenzor haladása tehát nem szükséges ennek a helyi hatásnak a megjelenéséhez. A normál odometria álló helyzetben kihagyja az ICP-pózfrissítést. A szomszédos ablakok átfednek, ezért az időpontok darabszáma nem független megfigyelések száma.

A szögkorlátos, minden tizedik csomagot használó próbában a korábbitól a későbbi térkép felé mért átlagos dőléskorrekció a szenzor XYZ tengelyein rendre (+0,0166°, −0,0210°, +0,0060°) az SN57 és (+0,0161°, −0,0164°, +0,0060°) az SN56 előremeneti pózaival, az 50–400 m-es szakaszon. A visszafelé becsült pózokkal is azonosak az előjelek. A következő próbában ezért a szenzorhoz rögzített irányokat és a felületek látószögét is ellenőrizzük eltérő irányú meneteken.

A külső rotor helyzetét a nyers jeladóból interpolálva az SN57 összes 159 vizsgált időpontja lefedte mind a tizenkét 30°-os szektort (12–18 minta szektoronként). A 10 ms alatt megtett szögből számolt medián fordulatszám 40,4 fordulat/perc, az SN56 esetén 40,3. Nyolc 0,2 s-os pásztázás alatt ez körülbelül 388°, tehát egyes szektorok kétszer kerülhetnek ugyanabba a térképbe. Ez konkrét indok az azonos szöglefedettségű térképek kipróbálására. A kétmásodperces mintavételt eltérő kezdőfázissal is érdemes ellenőrizni.

## A sűrűbb mintavétel hatása a számított pályára

Az alábbi, sűrű megállásdetektorral kapott eredmények a `d27e0d8` revízióhoz tartoznak. Azóta a sűrű módokban is az eredeti, minden tizedik csomagból vett pontokkal döntünk a megállásról. A jelenlegi `DenseVehicle` és a korábbi javított `DenseVehicleFixedMotion` ugyanazt a feldolgozást választja.
A `DenseVehicle` és `DenseReverseVehicle` kísérletben csak a rekonstrukciós bemenet változik minden tizedikről minden ötödik LiDAR-csomagra. Az első, kalibrációs menet mindkét esetben minden tizedik csomagot használ. A két irány saját térképet épít, és minden illesztés eredményét felhasználja a következő pásztázáshoz.

| Felvétel, irány | Eredeti RMS / maximum / végpont (m) | Sűrű RMS / maximum / végpont (m) |
| --- | ---: | ---: |
| SN57/002 teljes, előre | 7,721 / 11,948 / 8,362 | 129,975 / 194,355 / 194,262 |
| SN57/002 első 320 s, előre | 1,071 / 2,007 / 2,004 | 0,931 / 1,712 / 1,709 |
| SN57/002 első 320 s, vissza | 2,846 / 4,996 / 4,965 | 2,845 / 4,911 / 4,883 |
| SN57/002 500–800 s, előre, külön indítva | 1,322 / 3,111 / 3,111 | 0,855 / 1,954 / 1,954 |
| SN56/002 teljes, előre | 4,689 / 9,766 / 9,731 | 4,336 / 9,004 / 8,968 |
| SN56/003 teljes, előre, hangolástól elkülönített felvétel | 1,405 / 2,755 / 2,704 | 1,227 / 2,483 / 2,425 |
| SN56/004 teljes, előre | 1,340 / 2,502 / 1,738 | 1,324 / 2,453 / 1,685 |
| SN56/004 teljes, vissza | 0,826 / 1,849 / 1,344 | 0,909 / 1,748 / 1,487 |

A 320 s-os részlet harmadik megállásánál az irányok közötti távolság 5,838-ról 5,581 m-re, a dőléskülönbség 0,982°-ról 0,871°-ra csökkent. Az első tartós 0,5°-os eltérés ezen a részleten mégis korábban, 56,4 m helyett 47,6 m-nél jelentkezett. Az SN56/004-en a mentett álló IMU-mérések, a giroszkóplépések és a pózok időpontjai egyeztek az eredetivel. A sűrítés ennél a felvételnél előre kis javulást, visszafelé nagyobb RMS- és végponteltérést adott. Az álló SN56/001 kontroll 622 pózából a becsült végponti elmozdulás 0,000 m, a gyárihoz képesti különbség 0,043 m.

Az 500–800 s-os külön futás teljes egészében a gyári időablakba esik. Mindkét felhőből 300 000 pontot mintázva az első póz szerinti illesztés után a medián legközelebbi ponttávolság CloudScope → gyári irányban 0,758-ról 0,732 m-re, fordítva 0,580-ról 0,526 m-re csökkent. A helyi síktávolság az első irányban 0,220-ról 0,162 m-re csökkent (1086 és 1080 értékelhető minta 25 000-ből). Fordítva 0,083-ról 0,100 m-re nőtt, és a síkként értékelhető minták száma 214-ről 92-re esett. A kétirányú ellenőrzés tehát vegyes térképi eredményt ad.

### Két téves megállás a hosszú felvételen

A sűrű változattal a hosszú pálya legrosszabb 100 m-es szakasza 0,717 m helyett 64,630 m-es eltérést adott. A két rekonstrukció pontosan azonos időpontokon adott ki 11 439 pózt. Két nyolcpásztázásos ablakban, összesen 16 lépésnél, csak a sűrű változat tartotta változatlanul a pozíciót.

| Idő az első exportált póztól (s) | Eredeti becslés, megtett út (m) | Sűrű becslés, megtett út (m) | Gyári pálya, végpontok távolsága (m) |
| --- | ---: | ---: | ---: |
| 398,2–399,8 | 3,988 | 0,000 | 4,005 |
| 403,0–404,6 | 4,513 | 0,000 | 4,539 |

A sűrű futásban 400–420 s között összesen 9,63 m a becsült úthossz, az eredeti feldolgozásban 61,13 m. A hibás megállásokat követő illesztések is alábecsülték a mozgást. 398 és 430 s között a sűrű becslés gyári helyzeteltérése 3,046-ról 66,271 m-re, az orientációeltérés 0,632°-ról 4,517°-ra nőtt. Ugyanitt az eredeti feldolgozás 3,503-ról 4,226 m-re tért el. Az eredeti hosszú pálya összes rögzített pozíciójú szakaszán a gyári végpontok távolságából számolt legnagyobb átlagsebesség 0,085 m/s. A sűrű változat fenti két szakaszán ez 2,503 és 2,837 m/s. Az eredeti 8,362 m-es végponteltérésre ilyen megállást nem találtunk.

A megállásdetektor két szomszédos pásztázási ablakban vizsgálja, hogy a 15 méteren belüli közeli pontok mekkora részéhez talál 0,25 m-en belül szomszédot. A sűrűbb mintavétel ugyanazon felületeket több ponttal képviseli, és megváltoztathatja a 66%-os küszöb teljesülését. A célzott ellenpróba neve `DenseVehicleFixedMotion`. Minden ötödik csomag beleszámít a térképbe és a mozgásillesztésbe, a megállásdetektorhoz pedig ebből kivesszük pontosan az eredeti minden tizedik csomag mintáit. A gyári pályát csak az eredmények értékeléséhez használjuk.

### A célzott javítás eredménye és a következő döntés

| Teljes SN57/002, 11 011 közös póz | Helyzeti RMS | Maximum | Végpont | Legrosszabb 100 m-es szakasz | Legrosszabb 500 m-es szakasz |
| --- | ---: | ---: | ---: | ---: | ---: |
| Eredeti Vehicle | 7,721 m | 11,948 m | **8,362 m** | 0,717 m | 5,889 m |
| Sűrű térkép és sűrű megállásdetektor | 129,975 m | 194,355 m | 194,262 m | 64,630 m | 68,552 m |
| Sűrű térkép, eredeti megállásdetektor | **7,415 m** | 12,264 m | 12,123 m | **0,706 m** | **5,606 m** |

A detektor mintavételének visszaállítása megszüntette a két téves megállást. A teljes felvételen az eredeti és a javított változat azonos 11 439 időpontot adott ki. A javított futás 32 081 781 pontot tartalmaz. Mind a négy SN56 felvételt ugyanezzel a javítással is újrafuttattuk. A pálya-CSV minden esetben bájtra megegyezett a sűrű változatéval, beleértve a beállítások rögzítése után értékelt SN56/003 felvételt is.

**Döntés.** A hosszú út végpontjára továbbra is az eredeti `Vehicle` adja a legjobb eredményt a három vizsgált változat közül. A sűrű, javított változatban a helyi lépések végponti hozzájárulása az eredetihez képest (+0,152, −0,347, −0,296) m-rel, az orientációs hozzájárulás (−5,686, +0,004, +3,445) m-rel változott a gyári XYZ tengelyeken. A 194 m-es meghibásodás okát a beavatkozás igazolta. A megmaradó végponteltérés következő kísérlete az előjeles dőléskorrekció és a térképek szöglefedettségének vizsgálata azonos mozgásdöntések mellett. A sűrítés önmagában nem teljesíti a hosszú pályára kijelölt végpont- és maximumfeltételt.

### Megállásfelismerés és irányszög forgás közben

A sűrű rekonstrukció megállásdetektora most mindig ugyanazokat a csomagokat kapja, mint az eredeti detektor. A jelenlegi `DenseVehicle` móddal a nyers SN57/002 első 430 másodpercét is újrafuttattuk. A két korábban tévesen állónak minősített időablakban 3,982 és 4,507 m a becsült úthossz. A gyári végpontok távolsága ugyanitt 4,005 és 4,539 m.

Az opcionális `VehicleTurn` mód az eredeti `Vehicle` pontsűrűségét használja. Megtartja az előjeles elmozdulást, a gördülés giroszkópos korrekcióját és a LiDAR sebességbecslését. A megállások gyorsulásméréseiből becsüli a járműre szerelt szenzor névleges függőlegesét. E tengelynek a haladási tengelyre merőleges része körül erősebb mért forgáskor nagyobb súlyt ad a giroszkópnak. A 0,06 rad/s súlyozási skála a mozgásfelismerő meglévő értéke. A gyári pózokat csak a kész pályák összehasonlításához olvastuk be.

A pályánként azonos időpontú, mentett lépésekkel előzetesen ellenőriztük az egyszerűbb beavatkozásokat is. Az SN57/002-n a giroszkóp tengelyirányú biasának időbeli lineáris korrekciója 7,022 m-re csökkentette a végponteltérést, de 16,237 m-re növelte a maximumot. A teljes giroszkópos irányszögre áttérés 19,289 m-es végponteltérést adott. Ezért ezek a próbák nem kerültek a választható feldolgozások közé.

| Teljes nyers felvétel | Vehicle RMS / maximum / végpont (m) | VehicleTurn RMS / maximum / végpont (m) |
| --- | ---: | ---: |
| SN57/002 | 7,721 / 11,948 / 8,362 | 5,269 / 10,314 / 5,070 |
| SN56/002 | 4,689 / 9,766 / 9,731 | 4,600 / 9,624 / 9,579 |
| SN56/003 | 1,405 / 2,755 / 2,704 | 1,881 / 3,870 / 3,812 |
| SN56/004 | 1,340 / 2,502 / 1,738 | 1,143 / 2,356 / 1,451 |

A teljes SN57/002 futás 11 439 pózt és 21 752 030 térképpontot adott. Az első közös póz szerinti illesztés után 11 011 időponton hasonlítottuk össze a pályákat. A végponteltérés gyári XYZ komponense (+0,544, −2,225, +4,524) m. A legnagyobb javulás az Y komponensben jelentkezett (korábban −6,674 m). A javulás szakaszfüggő. A legrosszabb 100 m-es szakasz eltérése 0,717-ről 0,759 m-re, a legrosszabb 500 m-esé 5,889-ről 6,469 m-re nőtt. Az álló SN56/001 kontrollon az elmozdulás 0,000 m, a gyári végponttól mért eltérés 0,043 m.

Az önállóan újraépített 500–800 s-os térképrészleten, mindkét felhőből 300 000 pontot mintázva, a kétirányú medián legközelebbi ponttávolság 0,758 / 0,580 m-ről 0,751 / 0,572 m-re csökkent. A medián síktávolság 0,220 / 0,083 m-ről 0,231 / 0,086 m-re nőtt (1089 és 207 értékelhető minta irányonként 25 000-ből). Ezek és az SN56/003 eredménye indokolják a mód külön választhatóságát.

```text
STONEXSLAM "D:\SLAM_PRJ_002" "D:\CloudScopeCache\vehicle_turn_example" 0 0 VehicleTurn
```

## Szakirodalom és felhasználása
- Az OpenVINS külön sebességellenőrzést javasol a megállás elfogadása előtt, mert egyenletes sebességnél a gyorsulás és a szögsebesség is kicsi lehet. Ugyanezt a döntést az X200GO-n a közelmúlt LiDAR-odometriájával és az álló, illetve mozgó illesztés összevetésével lehet ellenőrizni. [OpenVINS – Zero Velocity Update](https://docs.openvins.com/update-zerovelocity.html)
- Tuna és munkatársai az egyes forgatási és eltolási irányokat megtámasztó geometriát mérik. A saját adaton ezt a korábbi és későbbi térképpel kapott korrekciók előjelével, az IMU-val és a megállási kontrollal lehet ellenőrizni. [X-ICP](https://arxiv.org/abs/2211.16335)
- Bonnabel és munkatársai megmutatják, hogy pont–pont ICP-nél a rögzített pontpárokból számolt kovariancia félrevezető lehet az újrapárosítás miatt. Ez indokolja a tényleges újraillesztéseket az érzékenységi próbában. [On the Covariance of ICP-based Scan-matching Techniques](https://arxiv.org/abs/1410.7632)
- A KISS-ICP robusztus pont–pont illesztést, adaptív egyezési küszöböt és mozgáskompenzációt kombinál. A már kipróbált small_gicp ugyanazokon a kompenzált pásztázásokon használható külső kontrollként. A szoftvercsere előnyét minden útvonalon külön kell mérni. [KISS-ICP](https://arxiv.org/abs/2209.15397) · [small_gicp](https://github.com/koide3/small_gicp)
- A CT-ICP a pásztázáson belül folytonos mozgást becsül. Akkor érdemes ezzel külön próbát futtatni, ha a helyi maradékhiba a jármű szögsebességével és a pont pásztázáson belüli idejével együtt változik. [CT-ICP](https://arxiv.org/abs/2109.12979)
- Lv és munkatársai informatív mozgásszakaszokat választanak, és csak az azonosítható kalibrációs paramétereket frissítik. Ezt az IMU és a LiDAR közötti időeltolás és tengelyforgatás külön vizsgálatára érdemes alkalmazni. [Observability-Aware Intrinsic and Extrinsic Calibration](https://arxiv.org/abs/2205.03276)

## Kísérleti sorrend és döntési feltételek

Minden új becslőnél ellenőrizzük, hogy mozgás közben mikor rögzítette a pozíciót. A most azonosított két ablak közvetlen regressziós eset. Ott hasonlítsuk össze a nulla mozgással kapott illesztést az előző sebességből számított elmozdulással, és a megtorpanás után mérjük a következő 30 s alatt felhalmozott pályahibát. Új mozgásküszöböt több tényleges megállás és haladó útszakasz eredménye alapján válasszunk.

1. **Rövid, visszacsatolt próba.** Csak a rekonstrukció LiDAR-csomaglépését felezzük. A teljes felvételre becsült IMU-kalibráció a korábbi sűrűségen fut. A változás a mozgásfelismerést és a később épülő térképet is érintheti. A harmadik megállás 5,838 m-es és 0,982°-os iránykülönbségének egyszerre kell csökkennie. Ellenőrizzük az előremeneti gyári RMS-t és végpontot is (1,071 és 2,004 m), illetve az SN56/004 teljes felvételét.
2. **A dőléskorrekció eredete.** A probléma kezdetén külön mérjük az előjeles bólintási és oldalirányú dőléskorrekciót rotorállás és haladási irány szerint. Azonos szögszektorokból és távolságsávokból építsünk azonos méretű térképeket a korábbi és későbbi pásztázásokból. Tartsunk ki teljes pásztázásokat az ellenőrzéshez. Ha ettől mindkét felvételen csökken az oldalhatás, a geometriai lefedettséget próbáljuk ki a visszacsatolt becslőben. Ha a hatás állva is rotorálláshoz kötött, előbb a nyalábszöget, a jeladó fázisát és a pont idejét ellenőrizzük álló síkfelületeken.
3. **Időzítés és IMU-kalibráció.** Ha a hiba fordulás közben nő, külön-külön változtassuk az időeltolást, a szenzorok közti tengelyforgatást, majd a pásztázáson belüli mozgásmodellt. Több tengely körüli mozgást tartalmazó részleten becsüljünk, és másik felvételen, rögzített paraméterekkel értékeljünk. Csak az ismételhető paraméterkorrekció kerüljön be a rekonstrukcióba.
4. **Teljes pálya és térkép.** Az ígéretes változatokat azonos paraméterekkel futtassuk a három mozgó felvételen és az álló SN56/001 kontrollon. A hosszú úton a 7,721 / 11,948 / 8,362 m-es hármas minden tagjának javulnia kell. Mindkét rövid úton ellenőrizzük az RMS-t, a csúcsot, a végpontot, valamint a 100 és 500 m-es szakaszhibákat. Térképen azonos időablakban vizsgáljuk a kétirányú ponttávolságot, a síktávolságot és a síkként értékelhető minták arányát. Az álló kontrollon őrizzük meg a nulla becsült elmozdulást. Az alapértelmezés cseréjéhez további, hangolástól független felvételen is mérjünk.
5. **Abszolút ellenőrzés.** A start, a hiba kezdetének környéke és a pálya vége közelében elosztott, függetlenül bemért pontokkal ellenőrizzük a térképet. Külön mérjük a vízszintes és magassági hibát. Antennapályás ellenőrzéshez ismert karhossz, közös időalap és igazolt GNSS-megoldás szükséges.

## Megismétlés

A repó gyökeréből, .NET 10 SDK-val futtatható. A Python-kiértékeléshez NumPy és SciPy szükséges. Az alábbi példa a már elmentett 320 másodperces előremeneti pályát használja. Az illesztések CSV-jét UTF-8 kódolással írjuk ki.

```powershell
$survey = 'D:\SLAM_PRJ_002'
$forward = 'D:\CloudScopeCache\X200GO_MidpointVehicle_57_prefix320'
$project = 'Source/CloudScope.CommandChecks'
dotnet build $project -c Release
foreach ($stride in 10, 5) {
    $csv = "$env:TEMP/stonex-prefix320-$stride.csv"
    dotnet run --no-build -c Release --project $project -- --stonex-submap-study $survey "$forward/trajectory.csv" 0 320 $stride | Out-File $csv -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw 'Sikertelen nyersadat-próba' }
    python scripts/check_stonex_submaps.py $csv $forward $forward
}
```

A visszafelé mentett pózok vizsgálatakor a C# parancsban a másik pálya CSV-jét, a Python-parancs első könyvtárargumentumaként annak mappáját adjuk meg. Az utolsó argumentum mindig ugyanaz az előremeneti könyvtár. A sűrű pályarekonstrukció parancsa `--stonex-replay <nyers mappa> <új kimeneti mappa> 0 320 DenseVehicle`, visszafelé `DenseReverseVehicle`. A teljes felvételhez az időtartam 0. A két kimenet összevetését a `scripts/compare_stonex_directions.py`, a gyári összehasonlítást a `scripts/check_stonex_trajectory.py` végzi. A közös időszak XYZ-hibafelbontása a `scripts/diagnose_stonex_endpoint.py <gyári .bin> <trajectory.csv> --reference-minus-utc 18 --common-interval` paranccsal ismételhető meg. Ezeken a felvételeken a gyári pálya órakorrekciója `--reference-minus-utc 18`.
