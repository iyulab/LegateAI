# Changelog

## Unreleased

### Added

- A sixth record, `correction` (rule 7 across records): the owner changed a decision the agent settled alone. It carries no text and is never agreement; the placement treats it like a disagreement — the kind narrows and must show the minimum sample of judged rechecks after it (reason `corrected`) — and it never lowers a grant. Three conformance records and four logs added.
- Weight placement (`Placement.Place`, op `place`): the floor, then the criteria (a cap holds a kind down; a grant lets it settle alone above the floor), then what the kind has earned — the lower Wilson bound of its agreement rate over the latest blind rechecks, with a minimum sample counted since the last disagreement, per agent revision. Deterministic; returns the weight, the reasons (a closed vocabulary) and the evidence read. Starting parameters: bound 0.85, 20 rechecks, window 30, one-sided 95%.
- Specification `legate/0.2-draft` (0.1 records stay valid): a criterion may carry `weight` (a `cap` or a `grant`); a decision may carry `agent` (an opaque agent-revision label) and `placement`; the recheck of a decision may now draw one settled provisionally as well as alone (rule 5), so a kind that is not yet alone can show agreement. New conformance examples: three valid records, three invalid ones, a log with a provisional recheck.
- Recheck draw (`RecheckDraw`, op `draw`): a keyed, repeatable draw of decisions settled alone or provisionally for blind re-judgment; the probability follows the kind's judged rechecks (it falls with a run of agreement and rises with a disagreement lately, between a floor and a ceiling) and is recorded with the method in the recheck made.
- A reference implementation in .NET (`src/`): a library that validates a record against the specification's schemas, checks the rules across a log of records, and judges the floor; and the `legate` command, which does the same over a process boundary (one JSON request per line in, one JSON response per line out, or `legate check` over a log). No package dependencies; the schemas it checks are the specification's own files, embedded unchanged.
- Conformance data for the rules across records: a log every implementation must accept, and fifteen logs it must refuse, each breaking one rule (`spec/examples/logs/`).
