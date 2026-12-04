# Ready checks

The simplest way: at step 2 press `+ Ready checks`, tick the ones you want and press `Add ticked to the pack`.

`Pick by these words` ticks checks by the pack's description. With a model, it gets only these words and the list of checks - never
a photo.

A **starting limit** is a place to begin, not the truth: most are not calibrated on K200D photos. Tune them on your own photos at
step 4. Shares are written from 0 to 1: 0.02 is 2 % of the frame.

## For every genre

| Check | Warns when | Starting limit |
|---|---|---|
| `Frame too dark` | the frame is much darker than normal | average brightness below 70 of 255 |
| `Blown highlights` | part of the picture is pure white | more than 0.02 of the frame |
| `Blocked shadows` | large parts are pure black | more than 0.05 of the frame |
| `Flat, low contrast` | the picture is grey and flat | contrast below 0.12 |
| `Shutter too slow` | a hand-held frame is likely soft | more than 0.5 stops slower than safe |
| `High ISO` | noise and lost detail are likely | ISO above 800 |
| `Soft at the focus point` | the AF point is less sharp than elsewhere | below 0.6 of the sharpest area |
| `Highlights almost clipped` | the brightest tones are near their limit | less than 0.1 EV left |
| `Midtones too dark` | the middle tones are well below mid-grey | below -1 EV |

## By genre

| Check | Genres | Warns when |
|---|---|---|
| `Red channel clipped` | Product, Landscape | strong reds lose detail |
| `Much of the frame in deep shadow` | Landscape, Architecture, Product | a large share of very dark tones |
| `Aperture wide open` | Landscape, Architecture, Product | wider than f/5.6, shallow depth of field |
| `Aperture very small` | Landscape, Architecture, Product | smaller than f/16, diffraction softens |
| `Subject not sharper than the background` | Product, Portrait | the subject does not stand out by sharpness |
| `Subject darker than the background` | Product | the background is brighter than the subject |
| `Busy background` | Product, Portrait | many sharp details behind the subject |
| `Subject far from the centre` | Product | the subject sits well off the middle |
| `Something else draws the eye` | Product, Portrait, Architecture | a second spot competes with the subject |

## Portrait only

These need local AI: without a face found they stay silent.

| Check | Warns when |
|---|---|
| `Face too small` | the face is below 0.12 of the frame height |
| `Face in shadow` | the face is darker than the rest |
| `Eyes not sharp` | the eyes are softer than the face |
| `Eyes shut` | a blink or half-closed eyes |
| `Face blown out` | part of the face is pure white |
| `Skin without detail` | patches of skin are blown |
| `Hard light on the face` | sharp shadow edges on the face |
| `Eyes in shadow` | the eye sockets are darker than the cheeks |
| `Face lit from below` | the light comes from under the face |
| `Person darker than the background` | the background is brighter than the person |
| `Cut at a joint` | the frame edge cuts at an elbow, wrist, knee or ankle |
| `Hand at the face` | a hand is close to the face |
| `Mouth open` | caught mid-word |

Next: [checking and connecting](rules-test).
