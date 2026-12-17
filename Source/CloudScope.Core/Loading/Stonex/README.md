# Stonex GO processing in CloudScope.Core

Entry points for operators are in the [workflow guide](../../../../Docs/StonexFeldolgozas.md).
Check the device and calibration with `STONEXINFO` before selecting a mode.
The viewer and headless replays use [one preset catalogue](Slam/StonexSlamModes.cs).

| Area | Responsibility | Validation scope |
|---|---|---|
| [IO](IO) | Feima containers, Hesai packets, clocks, encoder ticks and scan assembly | Observed X200GO files. Treat unknown layouts as unsupported. |
| [Calibration](Calibration) | Device YAML, frame conventions, beam tables, profile matching, automatic fits, camera models | Calibration provenance travels with the trajectory in `stonex-frame.json`. |
| [Slam](Slam) | Registration, pose graph and common reconstruction loop | Experimental. `Lidar`, `Gyro`, `Auto`, [FactoryYaml](../../../../Docs/StonexFactoryYaml.md) and [FactoryGnss](../../../../Docs/StonexFactoryGnss.md) need no measured mount. |
| [Research](Research) | Profile-based experiments, vehicle motion and GNSS variants | Opt-in. Results on SN56 and SN57 are development data. |
| [Export](Export) and [Georeferencing](Georeferencing) | Output files and explicit transformation to survey coordinates | Keep reference coordinates out of pose estimation and preserve units. |
| [Colorization](Colorization) | Decoding, camera masks, projection, visibility and multi-frame color | Experimental. Requires a compatible measured camera profile and trajectory. |

The supported workflows are processed LAS/LAZ import and inventory of the known files.
The baseline group describes the required inputs. It does not certify survey accuracy.

## Changing a model

1. Keep file parsing and physical units in IO and Calibration. Express rotations in the destination frame and test order with rotations about different axes.
2. Register presets once. Keep device-specific values in checked profiles and isolate survey-tuned variants in Research. Preserve the default unless independent validation supports changing it.
3. Build `Source/CloudScope.slnx`, then run CloudScope.CommandChecks, CloudScope.UiChecks and the Python tests in `scripts`. For geometry, compare both fixed-pose surface distances and held-out control errors over complete runs.
4. Record input requirements, rejected cases and benchmark definitions under [Docs](../../../../Docs). Check another instrument and independent routes before broadening a claim of accuracy.
