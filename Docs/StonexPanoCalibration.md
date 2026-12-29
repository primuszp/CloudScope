# X200GO panorámakoordináták és a nyers halszemmodell

[A mérési fájlok előkészítése](Reference/README.md)

2026. december 16. • X200GO2601217 • SN56/002–004, SN57/002

**A próbaprofil mind a négy mozgó szakaszon 90% feletti lefedettséget adott. A 3 pixel alatti geometriai mediánt egyik szakaszon sem érte el.** A színező továbbra is a `slam_calib.yaml` eredeti belső paramétereit használja. A próbát kizárólag az ellenőrzőprogram külön kapcsolójával lehet bekapcsolni.

## Mi van a pano_calib.yaml fájlban?

A négy nyers könyvtárban bájtra ugyanaz a két kalibrációs fájl található. A `pano_calib.yaml` bal oldalon 221, jobb oldalon 239 azonosítót és azonosítónként egy képi pontot ad. 198 azonosító közös. A fájl nem tartalmaz nyers 3D jelölőpozíciókat, a nyers érzékelőn mért eredeti sarokpontokat, kameramátrixot vagy torzítási együtthatókat. A 3000-nél nagyobb vízszintes koordináták miatt a pontok közvetlenül nem használhatók a 3000 × 3000 képpontos videókon.

[A bal és jobb jelölők a feltételezett gömbpanorámán. A zöld tartomány a színezéshez használt optikai látóhatárt jelzi.](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/panorama/panorama.png)

A [vizsgálat](../scripts/check_stonex_pano.py) két, az azonosítók és a képi elrendezés alapján szabályosnak látszó, öt oszlopból álló rácsrészt használ. A 0–49 és 169–173, illetve az 537–586 közötti azonosítók alkotják a feltételezett sorokat. A mérés 172 megfigyelésen, három részre osztva, teljes sorokat kihagyva ellenőrzi a síkbeli transzformációt. A 23-as azonosító kiugró eltérése szerepel a statisztikában. A táblák alakja és a vetítés típusa az adatokból levezetett hipotézis.

| A tárolt koordináták értelmezése | Medián (px) | 90. percentilis (px) |
|---|---:|---:|
| Két síkkép egymás mellett | 6,81 | 18,04 |
| Két ideális, azonos szöglépésű halszemkép | 2,33 | 6,08 |
| Két halszemkép a nyers kalibráció szerint | 3,28 | 7,86 |
| 6000 × 3000-es, hosszúság–szélesség szerinti gömbpanoráma | **0,86** | **2,53** |

A [rácspróba](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/panorama/grids.csv) a gömbpanorámás értelmezést támogatja. A 0,86 px ennek a rácsnak a hibája a panorámán. A kamera és a LiDAR egyezéséhez másik teszt szükséges.

A közös azonosítókon további ellenőrzést végeztünk. A feltételezett panorámából egységvektorokat képeztünk, és öt csoportban, mindig más jelölőket kihagyva becsültük a két nézet relatív forgatását és a bázis irányát. A kihagyott párok epipoláris szöghibájának mediánja 0,165, 90. percentilise 0,409 panorámapixelnek felel meg. A [mérési összesítés](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/panorama/panorama.json) szerint csak a 23-as pár eltérése haladja meg az 5 pixelt. Ez egyben az egyetlen pár, amely mindkét oldalon a feltételezett optikai tengelytől legfeljebb 1,50 radiánra esik. Az eltérés okát a fájl nem azonosítja. A többi közös megfigyelés elsősorban az illesztési peremet jellemzi. Ebből a fájlból önmagában nem becsülhető függetlenül a teljes nyers kép torzítása.

## A nyers kameraképek ellenőrzése

A nyers modell szögfüggvénye `ρ(θ) = θ (1 + k₁θ² + k₂θ⁴ + k₃θ⁶ + k₄θ⁸)`. A főpont és a két fókusztávolság adja a képpontkoordinátákat. A `STONEXINFO` ellenőrzi a két fájl műszerszámát és az ismert profilnál mindkét kamera sugárfüggvényét. A `STONEXCOLOR` induláskor ellenőrzi a bemeneteket, a képhatárt és a sugárfüggvény pozitív deriváltját 0–1,50 radián között, 0,001 radiánonként. A [legkisebb mintavett derivált](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/panorama/radial.csv) az eredeti bal és jobb oldalon 0,858 és 0,854. A vizsgált tartományban nem találtunk visszahajlást.

A nyers kamerákhoz három változatot vetettünk össze. Az egyik az eredeti modell. A második ugyanazt a főpontot és fókusztávolságot használja, de kikapcsolja a négy torzítási együtthatót. A harmadik a nyers videó és a LiDAR alapján kameránként közösen finomítja a főpontot, a két fókusztávolságot és az első két torzítási együtthatót. A két magasabb rendű együttható rögzített. A robusztus illesztés 8, 4, majd 2 pixeles skálán zajlik, a névleges értékektől való eltérés büntetésével. A [próbalencsék](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/panorama/lenses.json) sorrendje bal, jobb, az értékeké `cx, cy, fx, fy, k1, k2, k3, k4`.

A [korábbi vizsgálat](StonexVideoCalibration.md) 48 illesztési és 24 külön ellenőrző képét használtuk, a korábbi időkorrekcióval és rögzítési profillal. A 40 820 mélységélminta, a pálya, a járműmaszk és a takarásvizsgálat változatlan. Az eredmény a legközelebbi képi éltől mért távolság mediánja nyers képpontban.

| Minta | Eredeti (px) | Torzítás nélkül (px) | Új próba (px) | Eredeti lefedettség | Próba lefedettsége |
|---|---:|---:|---:|---:|---:|
| SN57/002, 140–141 s | 6,158 | 6,091 | 6,206 | 92,51% | 92,49% |
| SN56/002, 56–57 s | 5,269 | 5,225 | 5,263 | 95,75% | 95,78% |
| SN56/003, 55–56 s | 9,072 | 9,172 | 9,089 | 95,15% | 95,16% |
| SN56/004, 50–51 s | 4,163 | 4,183 | 4,216 | 93,70% | 93,69% |

A [geometriai eredmények](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/panorama/geometry.csv) alapján az illesztett változat három mintán rontott. A [színezési visszajátszás](https://github.com/primuszp/CloudScope/blob/379918a1f7df083aee996931c179a3c7f99d89f6/Docs/Reference/StonexVideo/panorama/coverage.csv) során azonos sorrendű, azonos XYZ- és intenzitásértékű 1 350 543 ponton a színes pontok száma 1 268 898-ról 1 268 849-re változott. A lefedettség mindkét esetben 93,95% két tizedesre kerekítve. A rövid minták eredménye nem általánosítható a teljes felvételekre vagy másik műszerre.

## Mennyit érhet el a sugárirányú javítás?

A korábbi modellhez képest legfeljebb ±24 képpontnyi, radiánonként legfeljebb 60 képponttal változó sugárkorrekciót is megvizsgáltunk, rögzített főponttal, tengelyiránnyal, időzítéssel és fókuszaránnyal. A sugárkorrekciót a két fókusztávolság átlagára vonatkoztatjuk. A próba kameránként és mérésenként még az ellenőrző adatokhoz is külön megengedi a legkedvezőbb korrekciót. Ezt a számítást csak felső korlátként használjuk, kalibráció nem készül belőle.

A dinamikus programozás 0,002 radián széles szögsávokban és 0,125 pixeles lépésekben keresi a 3 pixelen belülre vetíthető minták legnagyobb számát. A számlálás javára növeljük a toleranciát a sávon belüli maximális eltolással és a kerekítési hibával. Az interpolált távolságtér gradiensét a legnagyobb szomszédos értékkülönbségből felülről becsüljük. Az egymást követő sávok eltoláskülönbségének korlátját is felfelé kerekítjük.

Az így kapott optimista felső arány az SN57/002-n **42,81%**, az SN56/002-n **49,04%**, az SN56/003-on **35,47%**, az SN56/004-en **48,59%**. Mindegyik 50% alatt marad. Ez kizárja a 3 pixel alatti mediánt a megadott sugárkorrekciós családdal ezen a rögzített élmintán. Más vetítési modellre, eltérő főpontra vagy új térbeli megfeleltetésekre ez a korlát nem vonatkozik. A legközelebbi képi él növényzetben gyakran más tárgy határa. A pontosabb elkülönítéshez az eredeti nyers kalibrációs képek és több irányban, ismert térbeli geometria mellett megfigyelt céltáblák lennének hasznosak.

## Megismétlés

A [többképes mérés](StonexVideoLandmarks.md#megismétlés) előkészített könyvtárai, az ott használt PowerShell-változók és az `extended.ply` állományok szükségesek. Az ellenőrzőprogramot Release módban újra kell fordítani. Az alábbi lépések új kimeneteket készítenek.

```powershell
$report = "$root/panorama"
python scripts/check_stonex_pano.py audit $report @folders --pose $profile
foreach ($job in $jobs) {
    $id = $job.id
    $track = "$tracks/$($job.mode)/${id}_strain.csv"
    dotnet $cli --stonex-color $job.raw $track "$root/$id/lens.ply" $job.start 1 --lens-study "$report/lenses.json"
}
python scripts/check_stonex_pano.py coverage $report @folders
```

A `--lens-study` kutatási kapcsoló csak az adott futást érinti. A gyári YAML-fájlokat és az alapértelmezett optikai paramétereket nem írja át.
