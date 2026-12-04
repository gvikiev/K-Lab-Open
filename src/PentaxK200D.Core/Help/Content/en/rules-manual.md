# A rule of your own

At step 2 press `+ Manually or in your words`.

## How

1. Under `Warn when` choose a measurement. The text below the list explains it.
2. Choose below (<) or above (>).
3. Type the number. Shares go from 0 to 1 (0.02 is 2 % of the frame), light differences are in stops (EV), brightness is 0 to 255.
4. `What to say` - what is wrong. `What to do about it` - what to do on the next shot.
5. Press `Add to the pack`.

## A second condition and an exception

- `+ Second condition` - one more measurement: `and also` (both must hold) or `or else` (either is enough).
- `+ Exception` - "but not when": cases that need no warning. If the exception cannot be measured on a photo, the rule stays silent
  there too.

## Example: a frame too dark

1. Measurement `Average brightness`, <, 70.
2. `+ Exception`: `Average brightness`, <, 10 - a completely black frame is taken as intended.
3. `What to say`: "The frame is dark". `What to do about it`: "Add a stop of exposure or more light".
4. `Add to the pack`, then check on your photos and move the 70 if the rule is wrong.

## Say it in your own words

Write what to warn about and press `Suggest the fields` (needs a [model](ai-providers)). The model only fills the form: check the
fields and add the rule yourself. A cloud model gets your sentence and the list of measurements, no photos; the app asks first.

## What can be measured

### Exposure and tones

| Measurement | Meaning |
|---|---|
| `Average brightness` | 0 (black) to 255 (white) |
| `Highlight headroom` | stops the highlights can still take before clipping |
| `Midtones against mid-grey` | in stops; below zero is darker |
| `Blown highlights` | share of pure white |
| `Blocked shadows` | share of pure black |
| `Deep shadows` | share of very dark tones |
| `Tonal range` | darkest to brightest, 0 to 255 |
| `Overall contrast` | spread of brightness, 0 to 1 |
| `Local contrast` | contrast of small areas, 0 to 1 |

### Colour

| Measurement | Meaning |
|---|---|
| `Colour saturation` | average colourfulness |
| `Green / magenta shift` | below zero leans green, above magenta |
| `Cool / warm shift` | below zero leans blue, above yellow |
| `Neutrals: green / magenta cast` | cast of grey areas: green (-) or magenta (+) |
| `Neutrals: blue / yellow cast` | cast of grey areas: blue (-) or yellow (+) |
| `Red channel clipped` | share where red is at its limit |

### Sharpness, noise, horizon

| Measurement | Meaning |
|---|---|
| `Sharp detail` | share of pixels on crisp edges |
| `Sharpness at the AF point` | against the sharpest area |
| `Shutter slower than hand-held` | stops slower than 1 / focal length |
| `Noise` | measured noise in brightness levels |
| `Horizon tilt` | angle of the main horizontal line, degrees |
| `Horizon height` | where the horizon sits, 0 to 1 |
| `Converging verticals` | how verticals lean together, degrees |
| `Sky blown` | share of the sky that is pure white |

### Camera settings from the file

| Measurement | Meaning |
|---|---|
| `ISO` | ISO |
| `Shutter time` | exposure time in seconds |
| `Aperture (f-number)` | f-number |
| `Focal length` | in millimetres |
| `Exposure compensation` | in stops |
| `Flash fired` | 1 fired, 0 not |

### Face (local AI)

| Measurement | Meaning |
|---|---|
| `Number of faces` | faces found |
| `Face size` | height of the main face as a share of the frame |
| `Eye sharpness` | the better eye against the face |
| `Face brighter than the frame` | in stops; below zero is darker |
| `Light across the face` | difference between the cheeks, stops |
| `Hardness of the light` | about 6-10 soft, above 15 hard |
| `Eyes shut` | 0 open, 1 shut |
| `Smile` | 0 none, 1 wide |
| `Head tilt` | the eye line, degrees |

### Subject and composition (local AI)

| Measurement | Meaning |
|---|---|
| `Subject size` | share of the frame the subject takes |
| `Subject sharper than background` | subject sharpness against the background |
| `Subject brighter than background` | in stops |
| `Subject distance from the centre` | of the subject or face |
| `Distance from the thirds points` | to a rule-of-thirds point |
| `Busy background` | share of the background with crisp detail |
| `Left / right imbalance` | 0 to 1 |
| `Shoulder tilt` | the shoulder line, degrees |

The list in the app has more measurements; each is explained there.

## Limits

Every rule has a limit field with `Set` at step 2. A rule without a limit is not checked.
