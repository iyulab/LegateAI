# Changelog

## Unreleased

### Added

- A reference implementation in .NET (`src/`): a library that validates a record against the specification's schemas, checks the rules across a log of records, and judges the floor; and the `legate` command, which does the same over a process boundary (one JSON request per line in, one JSON response per line out, or `legate check` over a log). No package dependencies; the schemas it checks are the specification's own files, embedded unchanged.
- Conformance data for the rules across records: a log every implementation must accept, and fifteen logs it must refuse, each breaking one rule (`spec/examples/logs/`).
