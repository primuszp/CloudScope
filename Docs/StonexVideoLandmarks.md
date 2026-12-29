# Terepélek és távolabbi kameranézetek az X200GO színezésében

[A mérési fájlok előkészítése](Reference/README.md)

2026. december 16. • Négy mozgó szakasz • X200GO2601217

**A 90% feletti színlefedettség mind a négy egymásodperces mintán teljesült. A 3 pixel alatti geometriai medián egyik mintán sem teljesült.** A színezésben a nézetkeresést bővítettük. A két új geometriai modell kísérlet maradt, mivel a korábbi profilhoz képest mindkettő két szakaszon javított és kettőn rontott.

## Azonos pontokon összehasonlított színezés

| Mérés | Időablak (s) | Eddigi | Új | Többlet (százalékpont) | Új színes pontszám / összes pont |
|---|---:|---:|---:|---:|---:|
| SN57/002 | 140–141 | 81,85% | 92,51% | +10,66 | 389 695 / 421 254 |
| SN56/002 | 56–57 | 84,90% | 95,75% | +10,86 | 111 250 / 116 182 |
| SN56/003 | 55–56 | 86,58% | 95,15% | +8,58 | 397 198 / 417 435 |
| SN56/004 | 50–51 | 83,46% | 93,70% | +10,24 | 370 755 / 395 672 |
| Együtt | 4 s | 84,04% | 93,95% | +9,91 | 1 268 898 / 1 350 543 |

A [tételes eredményben](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/landmarks/coverage.csv) a régi futás az első, ±450 ms-os többképes változat. A mérés azonos sorrendű és azonos XYZ-koordinátájú, azonos intenzitású pontokat követel meg. A lefedettséget a `color_valid` jelzőből számoljuk. Összesen 137 215 korábban színezetlen pont kapott videós színt. A kibővített takarásvizsgálat mellett 3362 korábban színes pont csak intenzitással maradt. A nettó többlet 133 853 pont. A százalékpontos különbségeket kerekítés előtt számoltuk.

### Működés

A [STONEXCOLOR](StonexFeldolgozas.md) továbbra is elsőbbséget ad a ±450 ms-on belüli nézeteknek. Amennyiben ezekből nincs érvényes szín, mindkét irányban legfeljebb 3 másodpercig minden negyedik képkockát is figyelembe vesz. A távolabbi jelölteket elveti, ha később közelebbi, alkalmas képet talál. A kiválasztás minden nézeten ugyanazt a járműmaszkot, optikai látóhatárt és mélységi tűrést használja. A módszer közvetlenül a videóból vesz színt. A kibővített keresés 250 ms-nál nagyobb pályahézagot nem lép át.

A közeli és távoli vizsgálathoz külön mélységpuffer tartozik, hogy egy több másodperccel eltérő visszaverődés ne ronthassa el a közeli nézetet. A kért szakasz előtt és után legfeljebb 3,45 s további LiDAR-adat szolgálja a takarásvizsgálatot. Ezek a pontok nem kerülnek az exportba. A bővítés növeli a memóriaigényt és a futásidőt. A szakasznál hosszabb pálya kell a távolabbi képekhez. A mérésben a teljes sűrű StrainGnss pálya állt rendelkezésre. A pályabecslés és a bemért tárcsák szerepe változatlan.

### Független képkockás színellenőrzés

Az ellenőrző kamera képét a képsorszám alapján is szűrjük. A néggyel osztható sorszámú képek távoli jelöltek lehetnek, ezért azokat kizárjuk. Az ellenőrzött pont legalább 0,50 másodperccel előzze meg a referencia expozícióját. Csak a képen takarás nélkül, a maszktól és peremtől távol látható pontokat értékeljük.

A 272 898 közös megfigyelésen az átlagos abszolút RGB-csatornaeltérés 20,76-ról 20,78-ra változott a 0–255 skálán. A lefedettség javulása mellett a színegyezés lényegében változatlan maradt. Az újonnan színezett pontok közül 2163 megfigyelés volt külön képen ellenőrizhető, azokon 14,11 az átlagos eltérés. Ez kis, láthatóság szerint kiválasztott részhalmaz. A többi új szín pontossága ebből nem következik. A korábbi jegyzőkönyvben más mintaszám és referencia-vetítés szerepel, ezért az ottani RGB-hibákat ezzel a táblázattal közvetlenül nem szabad összevonni.

## Geometriai illesztés

A [kutatási program](../scripts/refine_stonex_video.py) két felbontáson keres egyenes képi éleket. A felezett képméretnél helyi kontrasztjavítást is használ. A vonalszakaszokhoz megfelelő irányú, hasonló mélységű, legalább három LiDAR-mélységélmintát rendel. A táblák szélei, oszlopok, fatörzsek és más, közel egyenes határok így kaphatnak nagyobb szerepet. Az eljárás geometriai feltételek alapján párosít. Az egyes tárgyak típusát nem azonosítja automatikusan. A két felbontáson ugyanaz a tárgy több szakaszt adhat.

A becslés a párosított vonalak normálisára vetített eltérést robusztusan súlyozza. Emellett nagyobb súlyt kapnak a helyi főirányuk szerint rendezett és térben összefüggő mélységélek. A közös illesztés 48 korábbi kalibrációs képen történt, 258 vonalszakasz-megfigyeléssel. A vizsgálat a [korábbi mérés](StonexVideoCalibration.md) külön fenntartott 24 képén ugyanazt a 40 820 LiDAR-élmintát vetítette újra. A két próbaváltozat a négy mérésen azonos paramétereket használ.

- A **merev** változat együtt forgatja a két kamerát, és közös időkorrekciót becsül.
- A **közös eltolású** változat kameránkénti forgatást, egy közös időkorrekciót és testkoordinátás térbeli eltolást enged.

| Mérés | Eddigi profil (px) | Merev (px) | Közös eltolású (px) | Ellenőrző vonalszakaszok |
|---|---:|---:|---:|---:|
| SN57/002 | 6,16 | 6,20 | 6,26 | 82 |
| SN56/002 | 5,27 | 5,20 | 5,05 | 0 |
| SN56/003 | 9,07 | 9,04 | 9,06 | 70 |
| SN56/004 | 4,16 | 4,22 | 4,20 | 24 |

A fő mérőszám a LiDAR-mélységél vetületének medián távolsága a legközelebbi képi éltől az eredeti 3000 × 3000 képpontos felbontáson. A külön párosított egyenesek normális menti mediánja az SN56/004-en 4,23-ról 3,18 pixelre csökkent a közös eltolású változattal, miközben az összes él mediánja 4,16-ról 4,20-ra nőtt. Az SN56/002-n nem volt megfelelő ellenőrző egyenes. Ott a külön vonalmérőszám hiányzik. A 3 pixeles célt a teljes korábbi élmintára ellenőriztük.

A [részletes geometriai CSV](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/landmarks/geometry.csv) és a [próbaprofilok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/landmarks/profiles.json) a reprodukcióhoz tartoznak. A profilok sorrendje a bal és jobb kamera forgásvektora mrad-ban, a közös időeltolás ms-ban, majd a közös testkoordinátás eltolás mm-ben. Ezeket a színező nem tölti be automatikusan.

### A mérés korlátai

A négy rövid részlet ugyanahhoz a műszerhez tartozik. A legközelebbi képi él nem feltétlenül ugyanannak a tárgynak a határa. A növényzet és a ritkán mintavételezett felületek miatt ez különösen bizonytalan. A hosszabb időablak mozgó járműveknél és szélben mozgó ágaknál téves színt eredményezhet. A következő független geometriai ellenőrzéshez mindkét kamerában több távolságban, a látómező közepén és szélén is jól látható, álló, merev tárgyakra van szükség.

## Megismétlés

Az [előző mérés előkészítésével](StonexVideoCalibration.md#megismétlés) hozzuk létre a négy munkakönyvtárat, a `fusion.ply` fájlokat a `--previous-fusion` kapcsolóval. A következő parancsok az ott megadott PowerShell-változókkal, új kimeneti fájlokkal futnak.

```powershell
foreach ($job in $jobs) {
    $id = $job.id
    $track = "$tracks/$($job.mode)/${id}_strain.csv"
    dotnet $cli --stonex-color $job.raw $track "$root/$id/extended.ply" $job.start 1
}
$profile = "D:/CloudScopeData/Reference/StonexVideo/parameters.txt"
python scripts/refine_stonex_video.py fit $profile "$root/landmarks" @folders
python scripts/refine_stonex_video.py check $profile "$root/landmarks" @folders
```

A `fit` önállóan illeszti és vizsgálja a próbaprofilokat. A `check` a színezőben használt korábbi profillal értékeli a két PLY-változatot. A színező időrendben dolgozik, a késői kezdéshez az előző videóképeket is dekódolnia kell.
