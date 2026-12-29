# Kamera–LiDAR illesztés és többképes színezés

[A mérési fájlok előkészítése](Reference/README.md)

2026. december 16. • X200GO2601217 • Kísérleti műszerprofil

Ez a mérés az egyképes és az első, ±450 ms-os többképes eljárást hasonlítja össze. Ezek a `--baseline` és a `--previous-fusion` kapcsolóval ismételhetők meg. Az aktuális [STONEXCOLOR](StonexFeldolgozas.md) bővebb nézetkeresését a [terepélek és távolabbi nézetek vizsgálata](StonexVideoLandmarks.md) írja le. A [mérési adatok](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/validation.csv) négy egymásodperces, mozgásban rögzített szakaszból származnak. Mindkét változat pontosan ugyanazokat az XYZ-koordinátákat, sorrendet, intenzitást, beépített járműmaszkot és azonos sűrű StrainGnss pályát használta.

## Eredmények

Az RGB-eltérés a későbbi, külön ellenőrző képhez mért átlagos abszolút csatornaeltérés a 0–255 skálán. Kisebb érték jelent jobb egyezést. A geometriai oszlop egy LiDAR-mélységél vetülete és a legközelebbi képi él közötti távolság mediánja az eredeti 3000 × 3000 képpontos felbontáson.

| Felvétel | Szakasz (s) | RGB-lefedettség | Változás (százalékpont) | RGB-eltérés | Csökkenés | Geometriai eltérés (px) |
|---|---:|---:|---:|---:|---:|---:|
| SN57/002 | 140–141 | 71,45% → 81,85% | +10,40 | 24,70 → 22,36 | 9,5% | 6,21 → 6,16 |
| SN56/002 | 56–57 | 74,78% → 84,90% | +10,12 | 21,71 → 19,18 | 11,6% | **5,10 → 5,27** |
| SN56/003 | 55–56 | 73,67% → 86,58% | +12,91 | 22,75 → 20,94 | 7,9% | 9,16 → 9,07 |
| SN56/004 | 50–51 | 72,61% → 83,46% | +10,85 | 23,94 → 20,97 | 12,4% | 4,35 → 4,16 |
| Együtt | 4 s | 72,76% → 84,04% | +11,28 | 23,47 → 21,10 | 10,1% | |

- **Lefedettség.** 1 350 543 pontból korábban 982 648, most 1 135 045 kapott képi színt. 164 741 újonnan színezett pont mellett 12 344 korábban színes pont maradt csak intenzitással. A nettó többlet 152 397. Az új változat 1 105 662 pontnál több mint egy mintából választhatott. A mélységvizsgálat 2 134 442 vetítést utasított el. Egy ponthoz több vetítés tartozhat.
- **Színegyezés.** A négy mintán rendre 69 376, 34 349, 82 436 és 72 302 közös ellenőrző megfigyelés adta a súlyokat. A mérőszám a nézetek közötti ismételhetőséget mutatja. A megvilágítás, automatikus expozíció, tükröződés és mozgó tárgyak is befolyásolják. Kalibrált színtábla hiányában az abszolút színhűség ismeretlen.
- **Geometria.** A 40 820 élmintából az 5 pixelen belüliek aránya 46,35%-ról 46,66%-ra nőtt. Az SN56/002 mediánja 0,17 pixellel romlott. A legközelebbi képi él növényzetben könnyen lehet más tárgy éle. A geometriai javulás kicsi és nem egységes. A színegyezésben mért javulás a teljes módszerre vonatkozik. A három változtatás egyedi hatását ez a két futás nem választja szét.

## Hogyan választunk színt?

1. A mérési pontokat a lövéskori pályapózzal térképi koordinátákba visszük. A képidőhöz hozzáadjuk a mért közös késést, majd a képidőre interpolált pózból vetítünk. Az [illesztett profil](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/parameters.txt) az eredeti belső paramétereket és a kamera eltolását megtartja. A névleges test–kamera forgatás után kamerakoordinátákban egy kis tengely–szög korrekció következik. A bal kamera forgásvektora (8,452, 2,827, −0,817) mrad, a jobbé (8,593, 1,486, −1,370) mrad. A két kamera időkorrekciója közös, **+22,348 ms**. Ez az adott pályával együtt becsült effektív eltérés, az expozíció hardveres késését önmagában nem határozza meg.
2. A [képkockánkénti feldolgozás](../Source/CloudScope.Core/Loading/Stonex/Colorization/StonexVideoFusion.cs) a mérés körüli ±450 ms-os ablakot használja. A két videó saját képidősort kap, az ismétlődő időpontok kimaradnak. A járműmaszkot minden vetítésre külön alkalmazzuk, még a szín kiolvasása előtt.
3. Kameránként és képenként 6 × 6 pixeles cellákban tároljuk a legközelebbi felület kameraközépponttól mért távolságát. Ha egy pont ennél több mint 20 cm-rel és a legközelebbi távolság további 2,5%-ával hátrébb van, az adott képből nem kap színt. Más nézetből később még kaphat. Ez közelítő takarásvizsgálat. Vékony tárgyaknál, hiányos LiDAR-fedésnél és a választott időablak határain tévedhet.
4. A jelöltek költsége `|Δt| / 0,45 + 0,25 θ²`, ahol az idő másodpercben, a tengelytől mért szög radiánban értendő. Legfeljebb az öt legkisebb költségű mintát tartjuk meg. Közülük azt választjuk, amelyiknek a többihez mért abszolút RGB-eltérésösszege a legkisebb. Holtversenynél a kisebb költség dönt. A mentett szín így egyetlen ténylegesen látott pixelhez és kamerához tartozik.

## Kalibráció és ellenőrzés szétválasztása

A [kalibrációs program](../scripts/calibrate_stonex_video.py) kameránként hat időpontot használ a közös illesztéshez. A négy mérés 48 képe ugyanazt a hét paramétert határozza meg. A képkockák körüli nyers pontokból mélységugrásokat keresünk, a közeli oldalon szomszédos támaszt követelve. A járműmaszkot a kiértékeléshez további 40 pixellel tágítjuk. A képi éleket simítás után Canny-operátor adja. Az illesztés képenként azonos súllyal, a vetítés helyi deriváltjaival és 12, 6, majd 3 pixeles Gauss-súllyal dolgozik. Az elfordulások komponensenként ±20 mrad, az időkorrekció ±60 ms korlátot kaptak. A végleges eltérést újravetítéssel ellenőrizzük.

| Mérés | Kalibrációs időpontok (s) | Ellenőrzés kezdete (s) |
|---|---|---:|
| SN57/002 | 2, 115, 117, 120, 134, 136 | 140 |
| SN56/002 | 2, 35, 39, 43, 47, 51 | 56 |
| SN56/003 | 2, 32, 36, 41, 46, 50 | 55 |
| SN56/004 | 2, 23, 27, 32, 38, 44 | 50 |

Az éleket külön képeken, az ellenőrzés kezdetéhez képest 0,5, 0,8 és 1,2 s közelében ellenőriztük mindkét kamerán. A színegyezéshez az első 0,6 s mindkét módszerrel színezett pontjait használtuk. Ezekhez a legkésőbbi jelölt korrigált képidő 1,05 s lehet. A referencia az 1,2 s-hoz legközelebbi későbbi kép. A pontnak mindkét vetítési modellben láthatónak kell lennie ezen a képen. Mindkét kimenetet mindkét modell referenciapixeléhez hasonlítjuk, az eltéréseket átlagoljuk. Ez csökkenti a referencia vetítési modelljéből eredő részrehajlást. Az újonnan színezett pontok hibáját ez a páros mérés nem minősíti.

A mérés csak a négy rövid részletre vonatkozik. A kalibráció és az ellenőrzés külön képeket, de azonos műszert és felvételeket használ. Új helyszínen külön ellenőrizendő. A pályát és a bemért jeltárcsákhoz viszonyított SLAM-eredményeket a színezés nem módosítja.

## Megismétlés

A tároló gyökeréből, Release build után használható. FFmpeg, Python, NumPy, OpenCV, SciPy és az `export_stonex_factory.py` függőségei szükségesek. Az ellenőrzéshez sűrű, azonos pálya, ritkítatlan `X200XYZI` visszaverődés-export, új munkakönyvtár és új kimeneti fájlok kellenek. A példában a négy sor a táblázat sorrendjét követi. A kész pályák helye az itteni mérési környezetre vonatkozik.

```powershell
$cli = "Source/CloudScope.CommandChecks/bin/Release/net11.0/CloudScope.CommandChecks.dll"
$tool = "scripts/calibrate_stonex_video.py"
$root = "artifacts/VideoReplay"
$folders = @()
$tracks = "artifacts/Strain_20261216"
$jobs = @(
    @{id="57_002"; raw="D:/SLAM_PRJ_002"; mode="smooth"; start=140; train=2,115,117,120,134,136},
    @{id="56_002"; raw="D:/SN_00056/SLAM_PRJ_002"; mode="first"; start=56; train=2,35,39,43,47,51},
    @{id="56_003"; raw="D:/SN_00056/SLAM_PRJ_003"; mode="first"; start=55; train=2,32,36,41,46,50},
    @{id="56_004"; raw="D:/SN_00056/SLAM_PRJ_004"; mode="first"; start=50; train=2,23,27,32,38,44}
)
New-Item -ItemType Directory -Path $root
foreach ($job in $jobs) {
    $id = $job.id
    $raw = $job.raw
    $start = $job.start
    $train = $job.train
    $track = "$tracks/$($job.mode)/${id}_strain.csv"
    $folder = "$root/$id"
    $folders += $folder
    dotnet $cli --stonex-export-returns $raw "$root/$id.bin" ($start + 2)
    python $tool prepare $raw $track "$root/$id.bin" $folder --train @train --start $start
    dotnet $cli --stonex-color $raw $track "$folder/baseline.ply" $start 1 --baseline
    dotnet $cli --stonex-color $raw $track "$folder/fusion.ply" $start 1 --previous-fusion
}
python $tool fit "$root/parameters.txt" @folders
python $tool check "D:/CloudScopeData/Reference/StonexVideo/parameters.txt" "$root/validation.csv" @folders
```

A `fit` külön kutatási lépés. A kapott értékeket a tárolt profillal lehet összehasonlítani. A színező a forráskódban rögzített, ellenőrzött műszerprofilt használja, a kutatási kimenet nem módosítja automatikusan. Az SN56/004-en a `--baseline` PLY bájtra megegyezett a módosítás előtti futtatható program kimenetével.
