# Interface fonts

The desktop app's interface uses the same fonts as the web UI, built into the app so it works
offline: [Inter](https://rsms.me/inter/) (Medium, SemiBold; Regular and Bold come from
`Tapeory.Api/Fonts/Inter`) and [Space Grotesk](https://github.com/floriankarsten/space-grotesk)
(Medium, SemiBold, Bold). Both are licensed under the SIL Open Font License 1.1: see
`OFL-SpaceGrotesk.txt` here and `Tapeory.Api/Fonts/licenses/OFL-1.1.txt` for Inter.

## Simplified Chinese

`NotoSansSC-UI.ttf` is a regular-weight subset of [Noto Sans SC](https://github.com/google/fonts/tree/a85815a42757630ce188fdad368c2dfc444d4773/ofl/notosanssc)
(SIL OFL 1.1, see `OFL-NotoSansSC.txt`). It covers the interface and language picker, not arbitrary
label text. To refresh it after translation changes, download `NotoSansSC[wght].ttf` from that
revision and run this in the repository root with fontTools 4.63.0:

```python
from pathlib import Path
from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

font = TTFont("NotoSansSC[wght].ttf", recalcTimestamp=False)
text = Path("Tapeory.Web/src/i18n/locales/zh.json").read_text(encoding="utf-8") + "简体中文"
chars = {ord(c) for c in text if ord(c) > 127}
subsetter = subset.Subsetter()
subsetter.populate(unicodes=chars)
subsetter.subset(font)
instantiateVariableFont(font, {"wght": 400}, inplace=True)
assert chars <= font.getBestCmap().keys()
font.save("Tapeory.Desktop/assets/fonts/NotoSansSC-UI.ttf")
```
