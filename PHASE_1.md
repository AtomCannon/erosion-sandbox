# Phase 01 | Simulation integrity

**Active · Release 0.2** · Opened 2026-12-15 after [Phase 00 sign-off](PHASE_0.md). The implementation baseline is `f1b3da0`. See the [roadmap](docs/ROADMAP.md), [system map](docs/ENGINE.md) and [deferred work](docs/BACKLOG.md).

## Completion criteria

Set before implementation. Close Phase 01 when all four checks pass, with the test commands, results and limitations recorded here. These are the complete exit criteria. Scope changes require an explicit decision. File unrelated findings in the backlog.

| Check | Deliverable | Passing evidence |
| --- | --- | --- |
| 1. Save compatibility | Validate container, living-world graph and engine versions before applying state. Keep the existing writer compatible. | A supported checkpoint round-trips. The legacy graph still loads. Reject unknown versions, incomplete header/thumbnail data, invalid day or clock values and missing required graph components before replacing world state. Interrupted file replacement leaves the original intact. |
| 2. Clock and sample timing | Define how physical ticks, completed days, pending time and environmental sample times relate. | Force a backlog past the frame cap, pause and restore across a season change. Assert no missed or duplicate days, no future environmental inputs and matching sample dates after resume. Explain any intentional lag. |
| 3. Durable identities | Preserve stable world-local IDs and references for people, households, bands, tribes and wildlife groups through save and load. | A small fixture verifies unique IDs within each kind, resolves relationships after reload, rejects duplicate identities and allocates new IDs without reusing retired ones. Document migration for records without IDs. |
| 4. Events and unfinished work | Persist ordered, dated events with a stable sequence, kind, participant IDs and location when applicable. Exercise a real pending journey or construction action. | Compare an uninterrupted run against one reloaded with the action in flight. Its effect occurs once, event order and IDs match, and the action is neither lost nor duplicated. A missing callback must be detected before applying a damaged state. |

## Verification budget

Start with focused in-memory checks in an isolated Unity editor. For integration use one small 256² river delta, seed 31415, with an uninterrupted and a resumed process. Run only far enough to cross the targeted boundary and complete the fixture. Reuse existing traces when suitable. Do not launch ecological sweeps as an integrity check. Do not modify the live installation or use a player's save.

## Starting observations

The save writer emits container v1, graph root v1 and engine v2. The engine reader also recognizes v1. The original loader discards the container version, does not validate the graph root version and checks the clock separately. The first change will address those gaps. The [Phase 00 tests](PHASE_0.md#completion-evidence) supply the clock, identity and continuation baselines. The new criteria require direct checks of their contracts.
