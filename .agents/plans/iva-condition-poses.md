# Stock IVA condition poses

Reuse KSA's degraded and unconscious poses for seated kittens only. Leave
life-support state, EVA, gaze, limb motion, and GEffectsLogic unchanged.

- [x] Verify the installed KSA build has an IVA render scope and applies the
  condition pose before sampling the model.
- [x] Use the occupied seat's existing G-effects instance to raise the stock
  pose targets, preserving stock smoothing and life-support targets.
- [x] Build against the installed KSA assembly without packaging and verify
  Harmony installs both patches.
- [x] User confirmed the stock condition animation is visible in game.

## Earlier degradation and disoriented gaze

- [x] Verify KSA updates stock gaze after the eyelid pose and before skinning.
- [x] Raise the degraded-pose onset to 65% and layer a bounded eye-only offset
  over stock IVA gaze during severe impairment and briefly after waking.
- [x] Build without packaging, verify the updated Harmony patches bind, and
  exercise the gaze intensity through impairment, blackout, and recovery.
- [ ] In game, check that gaze drifts before blackout, stops while the
  kitten is unconscious, fades after waking, and leaves healthy crew alone.

## Apparent-load head motion

- [x] Trace seat-relative acceleration signs and KSA's model-to-seat axes.
- [x] Convert the existing physiology inputs to apparent load in model
  space, then damp and limit the head response as consciousness falls.
  Apply it before stock gaze so the eyes follow the moving head.
- [x] Verify positive and negative load directions and Harmony patch binding.
- [ ] In game, verify the head follows load reversals in a crew portrait
  and settles on recovery without moving the limbs.
