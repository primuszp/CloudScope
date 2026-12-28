# CloudScope – architektúra és pontfelhő-feldolgozás

2026. december 28. · Kiinduló verzió `7ab3102` · macOS 27.3.1, Arm64, 10 logikai processzor, 24 GiB RAM, .NET SDK 11.0.100, Release

**A meglévő réteghatárok megtarthatók.** A nyolc projekt függőségi gráfja körmentes. A legsúlyosabb hibák a mentés, a forráscsere és az indexépítés során jelentkeztek. A módosítások ezekre, valamint a nagy tömbök ismételt előállítására összpontosítanak. A projekt és a pontindex fájlformátuma változatlan.

## Hatókör és felelősségek

Az áttekintés a megoldás összes projektjére, a natív dekóder bekötésére, a parancsokra, a segédszkriptekre és a CI-re terjedt ki. A részletes kézi vizsgálat a beolvasástól az exportig vezető adatútra, az adatvesztési lehetőségekre és a mért teljesítményre összpontosult. A külső könyvtárak, a kutatási szkriptek és a platformkód minden sorára kiterjedő audit, illetve a SLAM geodéziai hitelesítése kívül esett a vizsgálaton.

| Réteg | Feladat és határ |
| --- | --- |
| CloudScope.Core | Fájlformátumok, koordináták, térbeli index, szűrés, rekonstrukció, projektadatok. Nincs felületi projektfüggősége. |
| CloudScope.MacOS | AppKit és Metal illesztés a Core fölött. |
| CloudScope | Közös vezérlő, dokumentum, parancsok, OpenGL és opcionális Metal. A dokumentum tartja nyilván a védendő fájlokat, a vezérlő koordinálja a GPU és a dokumentum cseréjét. |
| CloudScope.Avalonia | Asztali felület és natív nézet. A feldolgozási szabályok a közös rétegekben maradnak. |
| CommandChecks, UiChecks | A parancsok és az asztali felület külön ellenőrző programjai. |
| MetalTriangleTest, MetalNetTriangle | Külön futó grafikai kísérletek. Az alkalmazás egyikre sem hivatkozik. |

## Javítások kockázati sorrendben

1. **Adatvesztés mentéskor.** A `ProjectFile.Save` a végleges fájl cseréje előtt ellenőrzi a tömörítetlen `project.json` 256 MiB-os korlátját. Egy külön túlméretes próbában a régi kód olvashatatlanra cserélte a jó projektet. A javítás után a korábbi fájl bájtra egyezett és újra megnyílt.
2. **Forrás felülírása.** A `ViewerDocument` közösen védi a projektet, a megnyitott forrásokat és a rejtett rétegek indexfájljait is. A pont-, címke-, vonal-, mérés-, szelvény- és OBJ-export ezt a szabályt használja. A `FilePathIdentity` a létező fájlokra és szülőmappákra mutató szimbolikus linkeket is feloldja. Az OBJ mentése ideiglenes fájlon keresztül történik.
3. **Sikertelen GPU-feltöltés.** A `ViewerController.StageScene` előbb feltölti az új jelenetet. Hiba esetén visszatölti az előzőt. A `ReplaceScene` csak sikeres feltöltés után engedi el a korábbi rétegeket és törli a visszavonási előzményt. A `ProjectChecks` szándékosan előidézett hibákkal is vizsgálja ezt.
4. **Térbeli index.** A `PointTileCellBuilder` két, újrahasznosított tömb megfelelő részeibe rendezi a pontokat. A cellán belüli sorrend és a forrásindex megmarad. Az egybeeső pontok felosztásához nincs szükség mély rekurzióra. A `ChunkPlan.LevelOf` az adott régió mélységét adja. Az építő ellenőrzi a kapacitást, a megszakítást és a kiírt pontszámot.
5. **Beolvasás és színek.** Az E57 érvényességi maszkja és a PTX érvénytelen mintái mellett is a használható pontok számítanak a korlátba. Az XYZ/PTS és PLY olvasó kevesebb átmeneti objektumot hoz létre. A LAS közvetlen és indexelt feldolgozása közös színskálát és koordináta-átalakítást használ.
6. **Szűrés és felület.** A `PointCloudDataset.SetView` együttesen építi fel a szűrt és ritkított nézetet. A `SurfaceReconstruction.Build` pontonként egyszer keresi meg a szomszédokat a normálvektor és a háromszögek számításához. A tesztek a forrásindexeket, a legközelebbi szomszédokat, a háromszögek sorrendjét és a normálvektorokat is ellenőrzik.
7. **Megjelenítés.** A memóriából és lemezről rajzolt cellák vetítését a `PointRenderView.TryProject` végzi. Egy túl nagy cella mellett a többi réteg még beleférő lapjai kirajzolhatók. A lapok számítása nagy pontszámnál is elkerüli az egész túlcsordulását.

## Valós felmérés

A helyi `jeli_off_ground.las` 61 598 322 pontot tartalmaz. A táblázat verziónként három futás mediánját mutatja, azonos gépen és alapértelmezett indexbeállításokkal. A rendszer fájlgyorsítótárát nem ürítettük.

| Művelet | Korábbi | Javított |
| --- | ---: | ---: |
| Teljes beolvasás | 1,76 s | 1,72 s |
| Magasságszűrés | 552 ms | 389 ms |
| Teljes indexelés | 7,09 s | 3,89 s |
| Indexelés közben összesen kiosztott kezelt memória | 44,19 GB | 6,34 GB |
| Indexelés alatti mintázott folyamatmemória csúcsa | 8,55 GB | 6,16 GB |
| 300 kameranézet térbeli bejárása | 24,84 ms | 23,59 ms |

Az indexelés futásideje 5,52–7,36 s, majd 3,73–3,91 s közé esett. A medián 45%-kal, az összes kiosztott kezelt bájt 86%-kal, a 25 ms-onként mintázott memóriacsúcs 28%-kal csökkent. A mintavétel rövid csúcsokat kihagyhat, és a folyamatmemória a memóriatérképezett fájllapokat is tartalmazhatja. A GB itt 10⁹ bájt.

- Mind a hat mérésnél 34 513 434 pont maradt a magasságszűrés után. Az indexelt kijelölés mind a 815 találata egyezett az adott fájl teljes bejárásával.
- A párhuzamos feldolgozás miatt változhat a régiók fájlbeli sorrendje. Térbeli határok alapján párosítva mind a 4584 cella gyerekei, valamint pont- és attribútumbájtjai egyeztek. A régi mélység 3398 cellánál egy vagy két szinttel eltért a cellaméretből számolt értéktől. Az új indexben mind a 4584 egyezett.
- Metal, 1920 × 1080, 360 képkocka, legfeljebb 1 081 559 kirajzolt pont. A képkockánként megvárt GPU-munka mediánja 1,22 ms, a 95. percentilis 1,61 ms. Ez ablak nélküli mérés, az interaktív asztali képfrissítésre ebből nem lehet következtetni.

## Elkülönített szintetikus mérések

Öt váltott futáspár mediánja azonos mérőkóddal. A szűrési és felületi mintát a `PerformanceChecks` állítja elő.

| Minta | Korábbi idő | Javított idő | Kiosztott kezelt memória |
| --- | ---: | ---: | ---: |
| 1 millió pontos LAS indexelése | 208,83 ms | 209,52 ms | 635,76 → 184,84 MB |
| 750 000 szűrt pont 5%-ának megtartása | 27,67 ms | 8,51 ms | 1,18 → 1,05 MB |
| 128 × 128 pont, 8 szomszéd, 1,5 maximális élhossz | 265,20 ms | 59,30 ms | 89,39 → 13,04 MB |

A kis LAS indexelési ideje lényegében változatlan. Mindhárom indexfájl bájtra egyezett minden ismétlésben. A ritkítás 37 500 pontot, a rekonstrukció 64 516 háromszöget adott. A szabályos rácson mért gyorsulás szabálytalan terepfelületre külön mérés nélkül nem általánosítható.

## Ellenőrzés és használati korlátok

- Debug és Release fordítás figyelmeztetéseket hibaként kezelve, konfigurációnként 999 sikeres parancssori és 24 felületi ellenőrzéssel. A hordozható nézegető ImGui és SharpMetal nélkül is lefordult. A [parancsjegyzék](CommandInventory.md) a futtatható programból készült.
- A Metal-próba 2400 rajzolást, eltolt rétegeket és metszést ellenőrzött képpontok visszaolvasásával. A macOS kijelződiagnosztika sikeres volt. A kézi 3D munkamenet, a Windows és a Linux natív futtatása külön ellenőrzést igényel.
- A Python-csomagban 42 teszt sikeres, három GoPost-próba a külső felmérések hiányában kimaradt.
- A `--benchmark` kapcsoló a ritkítást és a felületépítést méri. A [felmérési mérőparancsok](Performance.md) minden új indexhez üres célmappát igényelnek. A jeli adat és az elkészült indexek nem részei a repónak.
- Az eredeti LAS útvonala csak az azt rögzítő indexből ismert (`INDEX … Source`). Enélkül a megnyitott indexfájlok védettek, a külső LAS útvonalát az alkalmazás nem tudja azonosítani.
- A meglévő indexek változatlanok. A javított színekhez vagy mélységértékekhez külön könyvtárban építs új indexet, illetve az `OPENSTONEX` parancsnál adj meg új gyorsítótárat. A korábbi projekt és címkék mellé őrizd meg az eredeti indexet, mert újraépítéskor a pontsorrend eltérhet.
- Az RGB-skála legfeljebb az első 1000 pontból becsült érték. Sötét 16 bites adaton bizonytalan lehet. A Stonex gyorsítótár az útvonalat, méretet és módosítási időt használja. Az E57 olvasó pontkorlát mellett is pufferelhet teljes adatfolyamot. Egyetlen rendkívül sűrű régióban a 36 bájtos belső rekordok miatt körülbelül 59,65 millió pont a tömbkezelés határa. Ez régiónként értendő.
