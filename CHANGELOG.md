# Changelog

## Unreleased

### Added

- Recheck draw (`RecheckDraw`, op `draw`): a keyed, repeatable draw of decisions settled alone for blind re-judgment; the probability follows the kind's judged rechecks (it falls with a run of agreement and rises with a disagreement lately, between a floor and a ceiling) and is recorded with the method in the recheck made.
- A reference implementation in .NET (`src/`): a library that validates a record against the specification's schemas, checks the rules across a log of records, and judges the floor; and the `legate` command, which does the same over a process boundary (one JSON request per line in, one JSON response per line out, or `legate check` over a log). No package dependencies; the schemas it checks are the specification's own files, embedded unchanged.
- Conformance data for the rules across records: a log every implementation must accept, and fifteen logs it must refuse, each breaking one rule (`spec/examples/logs/`).
