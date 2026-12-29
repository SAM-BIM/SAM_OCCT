# Project progress: SAM_OCCT (2027-Q1)

Last updated: 2026-12-29. Active quarter: `sow/2027-Q1`. Frozen quarter: `sow/2026-Q4`.

This file starts the 2027-Q1 record. It does not repeat Q4 history: read the frozen Q4 record with `git show 503eccd6f9d54ec78d7e56c64a9b38dfb98776d1:PROJECT_PROGRESS.md`.

## Closeout: SAM_OCCT#131 (2027-Q1 bootstrap) - 2026-12-29

- **PR/status:** [SAM_OCCT#131](https://github.com/SAM-BIM/SAM_OCCT/pull/131) merged into `sow/2027-Q1` at `f5f5f13ea14af06d3f0677ddb56216172bc63e02` on 2026-12-29, on the owner's instruction.
- **Work:** agent files restored from Q4 with 2027-Q1 references (stale Q4 wording corrected before merge), progress record started, 36 deferred internal files removed (lists in the PR).
- **Validation:** PR checks passed; post-merge runs: [Build (Windows) success](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52587276231), [Native integration tests (Windows) success](https://github.com/SAM-BIM/SAM_OCCT/actions/runs/52587276344).
- **Remaining gaps:** no review was posted. Removed files remain on `sow/2026-Q4`.
- **Follow-up:** keep `sow/2027-Q1` open until the end of March 2027, then release to `master` through `release/2027-Q1` without the internal agent files.

## Frozen Q4 reference

- Frozen branch: `sow/2026-Q4` at `503eccd6f9d54ec78d7e56c64a9b38dfb98776d1`. Do not commit to it, except a post-merge docs-only closeout the owner has approved.
- Q4 release: `master` at `18e09b4ebb39c7e11a81ce270bcab44d1aba06df` after [SAM-BIM/SAM_OCCT#130](https://github.com/SAM-BIM/SAM_OCCT/pull/130) (release PR, merged by the owner).

## Unfinished work carried into 2027-Q1

- `ValidateSpaces` can misreport a flat room in a mixed pitched and flat model (open).
- README `sow/2026-Q2` badge and submodule wording are stale: fix in 2027-Q1.
- CLAUDE.md keeps the `@AGENTS.md` import and the attribution line from the Q4 branch; the master version differs only by these lines.

## Log

- 2026-12-29: `sow/2027-Q1` created from `master`. `AGENTS.md` and `CLAUDE.md` restored from the frozen Q4 commit; quarter references updated. Deferred internal documents removed in the bootstrap PR (lists in its description).
