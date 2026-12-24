# Native: drop a mirrored outer shell before healing a volume

PR record. Branch `claude/native-volume-limit-q4` into `claude/stepped-wall-caps-q4` (#117), from its head `d4fad7b`. Finding H2
of the independent review of #117. The native source is identical on `sow/2026-Q4` `0e7252a`, so the fix does not depend on
#112 or #117; the third test does.

## Status

Draft, not merged. Tested content SHA: `653b96a`; this record follows as a record-only commit. The final head and the hosted checks
are in the PR description. While the base is not a `sow/*` branch, the hosted build and native checks do not run.

## Problem

`Create.Spaces` never returned on one six-room building of 36 panels (1 of about 1000 random buildings).

- **The slow step is healing, not the volume builder.** The first envelope passes 23 sewn faces (fuzzy 0.001 m, parallel, avoid internal
  shapes, no glue). `BOPAlgo_MakerVolume` finishes in 0.02 s. `ShapeFix_Shape`, called next in the same native function, does not.
- **Cause.** The volume builder returns one solid with two shells of 25 faces: the correct closed envelope, 476.807 m3, and the same
  25 faces reversed, attached as a hole. The solid encloses nothing. `ShapeFix_Solid` then builds a CompSolid with
  33 554 432 = 2^25 solids, of which 2 are distinct, and `ShapeBuild_ReShape::Apply` visits them all.
- **It is extremely slow, not endless.** The work doubles with each shared face. A prism with its own mirror gives 32, 64, 128 and 256
  solids for 5, 6, 7 and 8 faces. With 14 shared faces one `Apply` ends after 7.5 s and returns 229 376 faces instead of 28.
- **Q4 has the same fault.** The Q4 binaries (managed `0e7252a` with its own native library) do not finish within 50 s on the reduced faces.
  Q4 finishes the six-room building only because it passes other faces.
- **A second, silent form.** When healing does not multiply the solids, the envelope has no volume, every cell is Unknown and spaces are
  refused or missing. Q4 shows this too.

## Change

`remove_mirrored_shells` (`CellComplexBuilder.cpp`) runs before each of the three `ShapeFix_Shape` calls that heal a volume builder
result. When one shell of a solid holds exactly the faces of another, each reversed, it removes the one with the smaller signed volume. Any
other shape is passed on as it is. No export, ABI version, option or tolerance changes. The native library must be rebuilt and deployed.

**No time limit was added.** OCCT does not poll its progress range inside `Apply` (last poll at 0.05 s in a 40 s run), so the call cannot
be cancelled that way, and .NET cannot stop a native thread. A limit would also have left the rooms Unknown, where this gives the right
answer. Another kernel fault could still hang a call; stopping one safely would need a separate process.

Files: `CellComplexBuilder.cpp`, `History.cpp`, `OcctNativeCore.h`, `MirroredShellIntegrationTests.cs`, `native-test-inventory.txt`
(3 new ids). Golden values, `native-test-baseline.json` and existing tests are unchanged.

## Tests

`MirroredShellIntegrationTests`, each with a 60 s limit of its own. All three fail with the original native library:

| Test | Original | Fixed |
| --- | --- | --- |
| 29 faces, mirrored shell | every room Unknown | rooms Interior, outside point Exterior |
| the same faces in an order that multiplies the solids | not finished in 60 s | the same roles |
| `Create.Spaces`, the six rooms | not finished in 60 s | 4 spaces for 4 cells |

A native call cannot be stopped, so a test that hits its limit leaves a background thread until the test process ends.

## Validation (local; OCCT 8.0.0, SAM `74c67019`, SAM_Solver `a208875b`, private APPDATA and TEMP)

- Unit: 2355 passed.
- Native suite: 909 tests ran with the fixed library: 836 passed, 66 failed, 7 not run. The review's run on `d4fad7b` has 898 of them, and
  each has the same outcome and message. The other 11 pass. The 66 are the failures already known on #117. The 3 new tests were
  run separately and pass.
- The 1100 random buildings of the review: 1095 the same as on `d4fad7b`; the hanging one finishes; 4 get the spaces they lacked (3 were
  refused, 1 had 4 of 5). None loses a room or a space.
- The hanging building finishes in 5 s on the managed route, the default route and with shuffled panels (seed 5).

Reproduce: `.\build-native.ps1` with a private `APPDATA`, build `SAM.OCCT.IntegrationTests`, then
`dotnet test --no-build --filter "FullyQualifiedName~MirroredShell"`. Machine-local evidence (probes, captured faces, logs):
`SAM-BIM/.work-occt-h2-20261224`.

## Open

- **Wrong hole in one of several blocks.** In 9 of about 15 000 volumes the shells of a solid share only part of their faces (up to 41). In most of
  them the skin of the whole building is attached as a hole to one block, so that solid has a wrong, negative volume. None of them hung,
  nor did 8 synthetic ones, but that is no proof that none can. Not changed here.
- Why the volume builder attaches the mirrored shell is not known; it is inside OCCT.

## Next step

Owner decision of 24 December 2026, relayed by the session that reviews #112: this fix comes first, and #117 and #112 wait for it. So:
independent review, then, with the owner's approval, merge into the #117 branch, and #117 and #112 after that. The hosted build and native
checks first run on this code when it reaches a pull request into `sow/2026-Q4` (#112).
