# ReviewRoomSkinGaps in Grasshopper

Use this component when two rooms have separate surfaces on opposite sides of a
wall or floor. A small gap may represent the thickness of a solid partition.
A shaft, movement joint or space between buildings can look similar. Check the
plan or section before choosing a change.

The component lists parallel faces that overlap by more than 55% of the smaller
face and are farther apart than the limit already in force: the panel's own bucket
setting, or 0.50 m for walls and 0.15 m for slabs. `SolveRooms` joins smaller gaps
itself, so they are not candidates.

## Try it in the v5 example

1. Leave **Run Tas** off. Select **Model 5**. The example uses original panels
   with a 0.500 m joining limit on two walls. The walls are about 0.531 m apart.
2. Right-click **ReviewRoomSkinGaps** and choose **Preview gap → Gap 2**.
   Look for the blue and orange outlines in Rhino. Hide other previews if they
   obscure the outlines. Gaps 1 and 3 are for inspection only.
3. Right-click the component again and choose **Approve gap 2**. This records
   the decision for those two faces. No list, code or file editing is needed.
4. Switch **Apply approved** on. The component sets 0.532 m on two panel copies.
   Grasshopper runs the connected solver again (Solve3D in this saved v5 example). Check Diagnostics for the applied count.
   There should be 23 shared walls instead of 22 and still 31 spaces.
5. Turn **Apply approved** off to undo the effect while keeping the decision.
   To forget it, preview the same gap and choose **Remove approval**.
   **Clear all saved gap approvals** removes decisions across all input models
   on this component. Use **Show all gaps** to end a single preview.

Switch to Model 6 to try the tilted tower. It has its own geometry and requires
its own approval. Models 7 and 8 already contain the corrected values. Gap numbers
are positions in the current review, so a saved decision follows the surfaces
and their settings. A changed input can require a new review. Save your definition
to retain decisions. The isolated demo launcher always starts a fresh example.

## Connect your own model

Connect FromFile or original room panels to **ReviewRoomSkinGaps**, and its **Panels**
output to **SolveRooms** `_panels`. Set `_run` on both to True. Connect Review and both
Diagnostics outputs to text panels. Keep Apply approved off during inspection, then
approve, switch it on and compare `RoomCount` and `SharedWalls`.

`SolveRooms._closeGaps_` is the automatic alternative: it applies every supported trial
without your approval and compares counts only. Use the review component when the
intent of a gap matters.

Use separate branches for separate buildings. Keep one review component per model
when several branches reuse identical copies of the same panels. Do not feed
already extended panels back into the scan.

*Legacy note:* older definitions connect **Panels** to **Solve3D** `_panels` with
`_joinRoomSkins_` and `_run` enabled. A global SolverProperties bucket placed after the
review can then overwrite your changes. The legacy `approvedPairs_` input and
`ApprovalKeys` output are hidden ports.

## Inputs

| Input | Meaning |
| --- | --- |
| `_panels` | Original planar room surfaces in metres, including local solver settings if present. |
| `_run` | True scans the input. False passes the original panels through. Default False. |
| `_searchDistance_` | Largest separation to inspect, in metres. Default 0.75. This controls the search only. |
| `_includeCovered_` | Show gaps above the usual thresholds already covered by local bucket settings. Default False. |
| `_applyApproved_` | Use local trial values on copies of approved panels. Default False. With this enabled, approving another gap immediately recomputes the result. |

## Outputs

| Output | How to read it |
| --- | --- |
| **First** | Source panels on the blue side of each preview. |
| **Second** | Matching panels on the orange side. Each list position matches First. |
| **Gaps** | Measured perpendicular separation in metres. The distance is not the movement of each wall. |
| **TrialBuckets** | Text explaining the local joining limit to test. “Covered” means the existing setting reaches the gap. “Check only” means no supported trial is available. |
| **Review** | Original gap, proposed action, effective limit and overlap relative to the smaller panel. Gap 1 is list index 0. |
| **Diagnostics** | Whether anything changed, what was skipped and why a request was blocked. A partial scan needs a smaller input region. It does not report room recovery: read the SolveRooms Diagnostics for that. |
| **Panels** | Complete list for SolveRooms in original order. Only approved panels are copied and stamped. Source files are unchanged. With `_run` False the original panels pass through. |

## When to stop

No candidates is **not** proof of closure: the building may still be open, and gaps
beyond `_searchDistance_` are not looked at. Check the SolveRooms Diagnostics for the
first failed check, lost rooms, openings and unsupported inputs. A skipped panel or an
incomplete scan blocks application. A third overlapping neighbour or a panel requested
by two pairs can block the batch. Review the region rather than increasing all limits.
Verify shared walls and floors, room ownership, closure, internal points and volume
against the original design (`ValidateSpaces` compares the rooms with the Spaces you
expect). A successful solve alone does not confirm a valid room model.
