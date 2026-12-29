# Stonex mérési adatok

A mérési fájlokat a munkakönyvtáron kívül tartsd. A példákban szereplő `D:/CloudScopeData/Reference` helyére a saját adatmappád útvonalát írd. Az új eredményeknek válassz külön, üres mappát.

| Ellenőrzés | Szükséges fájlok a választott mappán belül |
| --- | --- |
| `check_stonex_factory_yaml.py --reference <mappa>` | `Jeltarcsak/jeltarcsak_eov.csv`, `Jeltarcsak/strain_gnss_targets.csv`, `StonexCalibration/factory_yaml_epochs.csv` |
| `check_stonex_pano.py audit` | A `--pose` kapcsolóval add meg a `StonexVideo/parameters.txt` fájl útvonalát. A `coverage` parancshoz ez nem szükséges. |

A dokumentáció hivatkozásai a korábbi mérések rögzített változatára mutatnak. Az alábbi parancs a tároló gyökeréből futtatva a négy bemenetet a tárolón kívüli ZIP-fájlba menti. Kicsomagoláskor megmarad a táblázat szerinti mappaszerkezet. A nyers felvételeket külön kell megadni.

```sh
git archive --format=zip --output=../CloudScope-Stonex.zip 379918a1f7df083aee996931c179a3c7f99d89f6:Docs/Reference Jeltarcsak/jeltarcsak_eov.csv Jeltarcsak/strain_gnss_targets.csv StonexCalibration/factory_yaml_epochs.csv StonexVideo/parameters.txt
```
