# Algoritmusok számszerű ellenőrzése

## CSF meredek terepen és alacsony növényzetnél, 2026. december 29.

A vizsgált, méterben mért adatokon alacsony növényzethez a `GROUNDSEG 1 3 0.65 0.1 500 ON` jó kiindulópont. A 10 cm-es besorolási küszöb a pont és az interpolált felület függőleges távolságára vonatkozik. A változatlan 50 cm-es alapértékbe a 15 cm magas növényzet is belefér. A küszöb a szimulált felületet nem módosítja.

### Jeli

A referencia a két forrásfájl besorolása. A teljes állományon a CloudScope feldolgozókódját közvetlenül futtattuk a közös befoglaló doboz középpontjához viszonyított koordinátákon, a talajfájl 39 924 441 és az egyéb fájl 61 598 322 pontján. A kiinduló verzió a `05b07a5` commit. A hibaszámokat a visszaadott pontindexekből külön is kiszámítottuk.

| Rács és küszöb | F1 előtte → utána | Kihagyott talajpont | Téves talajtalálat összesen | Ebből a 10–30 cm-es sávban |
| --- | ---: | ---: | ---: | ---: |
| 1 m és 10 cm | 97,110% → 97,440% | 1 399 619 → 837 012 | 893 154 → 1 216 750 | 52 363 → 21 445 |
| 0,5 m és 10 cm | 98,123% → 97,429% | 572 925 → 623 220 | 932 955 → 1 450 935 | 51 900 → 16 669 |
| 1 m és 50 cm | 95,896% → 95,791% | 1 580 → 4 | 3 415 109 → 3 508 785 | 360 729 → 361 503 |

A magassági sávot a 10 × 10 cm-es cellákban legalább hét referencia-talajpont átlagához mértük. A helyi XY-rács kezdőpontja (−85, −135) m volt. A sávba 361 732 egyéb pont esett. Ez a növényzet közelítő vizsgálata, a pontok növényzeti eredetét külön terepi felmérés nem igazolja. A 10 cm-es küszöbnél ebben a sávban csökkent a hiba, más magasságokon több lett a téves talajtalálat. A félméteres rács összesített F1-értéke is romlott a teljes adatsoron.

| A natív alkalmazásban megnyitott minta | Pontok | F1 előtte → utána, 1 m-es rács, 10 cm-es küszöb |
| --- | ---: | ---: |
| Jeli teljes területe, mindkét fájl minden 51. rekordja az elsőtől | 1 990 644 | 96,862% → 97,364% |
| Jeli középső 100 × 100 m-es kivágata | 658 687 | 97,571% → 98,306% |
| Jeli északi 60 × 60 m-es kivágata | 250 221 | 94,972% → 95,777% |
| Jeli déli 60 × 60 m-es kivágata | 146 752 | 99,401% → 99,696% |
| Jeli középső minta mesterséges 70%-os lejtéssel | 658 687 | 51,678% → 98,007% |
| Pilis-kivágat ismert, mesterséges talajsíkkal | 355 122 | 82,250% → 99,984% |

A három Jeli-kivágat forrásindex-lépése fájlonként 39 és 61. A két szélső kivágat középpontja 87 m-rel északra, illetve délre van a [középső minta](#jeli-referencia-összevetés-2026-11-06) középpontjától. A középső mintát a `--ground-reference` kapcsolóval 0,5, 1 és 2 m-es ráccsal, 50 és 10 cm-es küszöbbel lehet összehasonlítani. A parancssori mérés és a natív LAS-betöltés eltérő helyi origója miatt 1 m és 10 cm mellett öt pont besorolása eltért. A parancssori mérés összesen hárommal több talajpontot talált. A táblázat a natív eredményeket mutatja. A meredek kontrollhoz a középső kivágat összes Z értékéhez 0,7 × (X − 486 897,0175) métert adtunk, a referenciacímkék megmaradtak.

### Pilis és visszavonás

A változatlan `pilis_100_off-ground_points.las` mind a 2 559 535 pontjának LAS-osztálya 0. Külön talajreferencia hiányában az F1 nem mérhető. Az 1 m-es rácson 10 cm-es küszöbnél 878 135 helyett 883 517, 50 cm-es küszöbnél 1 233 031 helyett 1 231 922 pont kapott Ground címkét.

A külön kontrollhoz a (640 227, 258 488) m középpontú 100 × 100 m-es kivágat 194 321 pontjának eredeti Z értékét talaj feletti magasságként kezeltük. Alájuk 25 cm-es közű, kelet felé 70%-kal emelkedő síkrácsot helyeztünk. Az 1 m-es rácson, 10 cm-es küszöbbel a javítás után mind a 160 801 talajpontot megtalálta a CSF. Az 51 téves találat mindegyike 10 cm-nél alacsonyabban volt. A 10–30 cm-es sáv 46 035 pontjából egy sem kapott Ground címkét. Ez a próba a hozzáadott síkra érvényes.

A naplózó macOS-alkalmazásban a parancskezelőn keresztül, Metal megjelenítéssel futott az `OPEN`, a `GROUNDSEG`, a `SAVELABELS`, az `UNDO` és a `REDO`. Mind a 25 futásnál az első mentés és az újraalkalmazás utáni mentés pontazonosítói is egyeztek a közvetlen számítással. Korábban a nagy Pilis-művelet azonnal kiesett a 128 MiB-os előzménykeretből. A címkemódosítás most egy tömbben tárolja az előző és az új értékeket. Az 1 231 922 címke visszavonása után nulla címke maradt, az újraalkalmazás mindet helyreállította. Az előzménykeret továbbra is véges.

### Mit változtat a lejtősimítás?

Bekapcsolva a rácspont vízszintes távolsága és a visszaverődés magassága együtt dönt. Sűrű mérésnél a rácspont közvetlen közelében lévő, hasonló értékű minták átlaga csökkenti a zaj miatti lefelé torzítást. Folytonos lejtőn a rácsponttól eltolt mérés magasságát a helyi meredekség korrigálja. A simítás a nagyobb szintváltozást csak folytatódó lejtőn követi, a szabad csomópontok számára vonatkozó korábbi 50-es alsó határ megszűnt. A ±70%-os sík, a 15 cm-es fedőréteg, a rövid lejtő és a különálló 15, 25 és 45 cm-es lépcsők külön tesztet kaptak. Kikapcsolt simításnál 14 összehasonlításban bájtra egyezett a korábbi és az új pontindexlista.

## Korábbi algoritmusvizsgálat a CSF módosítása előtt, 2026. december 29. – macOS, Apple Silicon, .NET 11, Metal

A natív próbában egy elkülönített, naplózó alkalmazáspéldány a CloudScope parancskezelőjén keresztül hajtotta végre a 70 lépést. A javítások után három külön indításból, üres kimeneti mappákban azonos számszerű eredmény született. A beolvasás után ellenőriztük az aktív fájl nevét is. A háttérfeladat elindítása önmagában még nem igazolja az eredményt. Az exportokat külön Python-olvasókkal (laspy, lazrs, plyfile), NumPy-számítással és ismert pontazonosítókkal vetettük össze.

Egy további, 19 lépéses natív próbában az [újragenerálható felmérés](NativeWorkflow.md) mind a 8 529 pontjának koordinátáit ellenőriztük XYZ és PTS export után. A `XSECTION -10,0,0 10,0,0 0.08` szelvényben a memóriából és a lemezes indexből is ugyanaz a 245 forráspont szerepelt. Az ezdxf ellenőrzője a szelvény és a két mérés DXF-fájljában egyaránt nulla hibát és nulla javítást jelzett. A szelvénypontok koordinátáit, a mérési vonal végpontjait és a téglalap zártságát külön is ellenőriztük.

### Valós felmérések

| Adat | Teljes beolvasás és indexelés | A Z-tartomány szűrése után | Dobozos kijelölés, index és teljes bejárás |
| --- | ---: | ---: | ---: |
| Jeli, talaj feletti állomány | 61 598 322 | 34 513 434 | 1 967 egyező pont |
| Pilis | 2 559 535 | 1 604 643 | 5 egyező pont |

Mindkét állományon 300 kameraképes CPU-bejárást és 360 képes, 1920×1080-as képernyőn kívüli Metal-próbát futtattunk. Ezekből asztali képkockasebesség nem következik. A lent részletezett 658 687 pontos Jeli-kivágaton a három CSF-hibamátrix és a talaj-TIN mérete a javítások előttivel egyezett. A mérés a helyi talaj és egyéb fájlok szerinti besorolást tekinti referenciának.

| Művelet a 21 374 pontos Jeli-részleten | Ellenőrzött eredmény |
| --- | --- |
| LAS és a belőle készített LAZ, bináris PLY visszaolvasása | Azonos osztály, intenzitás, exportált RGB és Z. Az X és Y legnagyobb abszolút eltérése az eredetitől 1,19 × 10⁻⁷ alatt maradt. |
| LAZ → INDEX Source → OPENSTORE → szelvény | Mind a 21 374 forrásazonosító pontosan egyszer szerepelt. A tárolt helyi koordináták és a színek egyeztek a referenciaértékekkel. |
| Visszaverődés, osztály, intenzitás és magasság szerinti szűrés | Első visszaverődés 21 210, 2-es osztály 551, 100–20 000 intenzitás 80, 230–231 közötti Z 2 537 pont. A kiválasztott sorok is egyeztek. |
| THIN 37 | Két megnyitás után ugyanaz a 7 908 pont, forrássorrendben. |
| Címkeátvitel és LAS-mentés | Három kijelölt rekord lett 6-os osztályú. Az összes pontrekord bájtonként egyezett az elvárt eredménnyel. Az ASCII PLY-ben az osztály és az intenzitás is egyezett. |

### Ismert geometriák és független ellenőrzések

| Algoritmus | Próba és eredmény |
| --- | --- |
| Legközelebbi szomszédok, sugárkeresés | 6 144 kNN- és 4 608 sugárlekérdezés egyezett a teljes bejárással. Külön teszt fedi a közel azonos távolságok sorrendjét. |
| Doboz, gömb és henger illesztése | 3 000 pontfelhő 192 000 bemeneti pontján egyik illesztett alakzatból sem esett ki saját pont a kijelölés vagy az előszűrés miatt. |
| Szelvény és mérés | 10 000 ferde szelvénynél a végpontvesztések száma 2 653-ról nullára csökkent. A natív átlós szelvény 41 pontja, szelvényszáma és nulla oldaleltérése helyes volt. Mentés és projekt-visszanyitás után a CSV bájtra egyezett. A 3–4–12-es mérés térbeli hossza 13, vízszintes hossza 5, esése 240%. A 3×4-es téglalap kerülete 14, területe 12. |
| CSF, 0,25 időlépés | A lejtős és hullámos mintán a korábbi 27, illetve 26 helyett mindkét esetben 1 681 helyes talajpont, nulla téves találat. A natív próbában a visszavonás 0, a megismétlés 1 681 címkét adott. |
| TREESEG | A [natív próbaadat](NativeWorkflow.md) két, 1,2 m átmérőjű törzsén külön-külön pontosan 984 helyes találat, nulla idegen pont. A 24 cm-es függőleges mintaközű próba és a közeli törzsek 22 különböző kijelölése is pontosan visszaadta a várt pontokat. |
| Terep-TIN | 300 véletlen készlet 29 990 helyén 53 328 lap. A körülírt kör, a tájolás és a konvex burok területének vizsgálata nem talált hibát. 1 600 kihagyott cellaközéppontban a sík magasságának RMSE-je 0. A natív próba 6 561 talajpontból 12 800 lapot és 400 m² vetületet adott, 2,3 × 10⁻⁷ m alatti magassághibával. |
| PCA és RECONSTRUCT | A hárompontos függőleges fal és a keskeny ferde pontsáv normálisa helyes irányú a normális előjelétől eltekintve. A 41×41-es síkrácson a két átló miatti kettős fedés megszűnt. 6 400 lap és 200 m² helyett 3 200 lap és 100 m² a vetület. |
| Adatcsere | Két E57-szkennelés négy pontjának koordinátái és attribútumai, a PTX transzformációja és érvénytelen sora, valamint a PTS előjeles intenzitása és az eredeti Z exportja megfelelt a referenciának. |

### Beállítások és korlátok

- A 70%-os mesterséges lejtőn 0,5 m ruhafelbontás és 0,2 m küszöb mellett csak 83 talajpontot talált meg a CSF az 1 681-ből. A felbontást 0,25 m-re finomítva mind az 1 681-et felismerte. A szomszédos rácspontok 0,35 m-es szintkülönbsége meghaladta a lejtősimítás 0,3 m-es határát.
- A talajtól 0,15 m-re lévő pontok közül 0,5 m-es felbontással és 0,2 m-es küszöbbel 558 téves talajtalálat született. 0,25 m-es felbontással és 0,1 m-es küszöbbel ezen a mintán minden pont a helyes csoportba került. Az alapbeállítások változatlanok.
- A fatörzsek vizsgálatához szintetikus, egyedenként ismert pontok álltak rendelkezésre. A terepi pontosság megítéléséhez egyedenként címkézett felmérés kell. A RECONSTRUCT hálóján szabálytalan mintázatnál továbbra is lehet átfedés. Terepi magasságokhoz és területekhez a TIN használható.
- A Stonex regisztrációt, időzítést, IMU-kalibrációt és többrétegű megnyitást a helyi tesztadatok fedik. A külső SN56/SN57 nyers mérések és a GOpost-projekt kimaradtak.

## Terep-TIN

A `TIN Ground <cellsize> <maximumedge>` az eredeti Ground osztályú és/vagy Ground címkéjű resident pontokból épít 2,5D terepet. A `TIN All` minden betöltött forráspontot használ; növényzetből ettől még nem lesz automatikusan talaj. A ritkítás és a megjelenítési szűrő nem módosítja a bemenetet. A magasság egyértékű XY-függvény; függőleges fal, áthajlás és több szint egymás felett ebben a modellben nem ábrázolható.

0 cellaméret az összes különböző XY-t tartja meg, pozitív cellaméret rácscellánként a legalacsonyabb tényleges forráspontot. Azonos magasságnál az XY sorrend dönt, így az eredmény nem függ a fájlsorrendtől. Az alapértelmezett 200 000 helykorlát túllépése érthető hibát ad; nagyobb cellamérettel csökkenthető a méret. Nincs csendes ponteldobás a korlátnál.

A triangulációt a [NetTopologySuite 2.6.0](https://www.nuget.org/packages/NetTopologySuite/2.6.0) végzi. Az alkalmazás a forráspontok magasságát rendeli a Delaunay-topológiához, felfelé irányítja a lapokat, és minden olyan háromszöget elhagy, amelynek bármelyik vízszintes éle hosszabb a megadott maximumnál. A pozitív élhossz kötelező: nagy adathiányokat a felhasználó engedélye nélkül nem hidal át. Ez nem kényszervonalas/határpoligonos mérnöki TIN; törésvonalak még nem adhatók meg. A régi RECONSTRUCT megmarad általános, közelítő térbeli vizualizációnak.

Az ellenőrzőprogram független determinánssal vizsgálja az üres körök feltételét, a sík területét, a laporientációt, az élek incidenciáját és az Euler-karakterisztikát. Analitikus síkon 25 helyből 32 háromszög, 16 négyzetegység terület és pontos magasság adódik. Külön próbák fedik a duplikált XY-t, rácsritkítást, kollineáris adatot, megszakítást és két elkülönült felmérési szigetet.

## CSF és TREESEG

A közös `ClassificationMetrics` valódi/hamis pozitív és negatív darabszámot, precisiont, recallt, F1-et és accuracyt számol. A nem értelmezhető arány null marad, nem válik 100%-os eredménnyé. A CSF lejtős és hullámos, ismert referenciafelületén a precision/recall minimuma 98%; a két ismert törzsből álló TREESEG-próbán 99%. Ezek szintetikus regressziós küszöbök, nem általános terepi pontossági ígéretek.

A CSF sorrendfüggetlenségét fordított pontsorrenddel is ellenőrizzük. Kikapcsolt lejtősimításnál a legközelebbi XY-pontot választjuk az [eredeti CSF raszterezése](https://github.com/jianboqi/CSF/blob/master/src/Rasterization.cpp) szerint. Azonos távolságnál az alacsonyabb visszaverődés dönt. Bekapcsolt simításnál a fent ismertetett helyi magasságbecslést használjuk.

## Jeli referencia-összevetés, 2026-11-06

A felhasználó helyi `jeli_ground.las` és `jeli_off_ground.las` fájljának közös 100×100 koordinátaegységes kivágatából egyenletes forrásindex-mintavétellel 358 910 talaj- és 299 777 egyéb pont került az összevetésbe. A forrásindex-lépés fájlonként 39, illetve 61; a precision/F1 a létrejött minta osztályarányára vonatkozik, nem a teljes kivágatra súlyozott becslés. Az eredmények a megadott fájlfelosztással való egyezést mutatják; a fájlok címkézését nem ellenőriztük független terepi referenciával. A környezet megegyezik a [teljesítménymérésével](Performance.md).

| Ruhafelbontás | Precision | Recall | F1 | Feldolgozás |
| --- | ---: | ---: | ---: | ---: |
| 0,5 | 94,857% | 99,978% | 97,350% | 0,648 s |
| 1 | 95,165% | 99,996% | 97,521% | 0,161 s |
| 2 | 95,535% | 99,954% | 97,695% | 0,064 s |

A küszöb mindhárom esetben 0,5; a többi CSF-paraméter alapértelmezett. Az alacsony növényzet/talaj határán 16 766–19 456 nem talaj referencia-pontot sorolt talajnak a módszer. Emiatt az alapértékeket egyetlen kivágat alapján nem írtuk át. Ugyanennek a kivágatnak a referencia-talajpontjaiból 0,5 cellával és 2 maximális éllel 35 241 hely, 69 810 TIN-lap készült 0,647 másodperc alatt. A teljes források áttekintése/mintavétele 5,635 másodperc volt; ez egy helyi futás.

Újrafuttatás:

```sh
dotnet run --project Source/CloudScope.CommandChecks -c Release -- \
  --ground-reference /absolute/jeli_ground.las /absolute/jeli_off_ground.las /absolute/report-directory
```

A JSON-jelentés a pontos paramétereket, referenciakivágatot, mintavételt és nyers hibamátrixokat is tartalmazza. A faalgoritmus terepi pontosságához egyedfánként ellenőrzött referencia még szükséges; a ground/off-ground felosztás erre nem használható.
