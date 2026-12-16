"""Shared input for the historical SN56/SN57 studies. Production profile selection lives in CloudScope.Core."""
import json
from pathlib import Path

PROFILES = Path(__file__).resolve().parents[1] / "Source/CloudScope.Core/Loading/Stonex/Calibration/Profiles"
REFERENCE_MOUNT = json.loads((PROFILES / "X200GO2601217.profile.json").read_text(encoding="utf-8"))
REFERENCE_MASK = PROFILES / "vehicle-mask.json"
