# Records — the method as data

> Status: **draft.** The roles of the records come from [the method](method.md) and are settled there; the fields below are a first proposal, to be tuned when a first adopter writes real records. Version tag: `legate/0.1-draft`.

The method says what an agent weighs and what it brings back. This page says what is **written down** when it does, so that every adopter keeps the same records and any tool can read them. The schemas are [JSON Schema 2020-12](https://json-schema.org/draft/2020-12/release-notes) files in [`spec/`](../spec/); worked examples and conformance data are under [`spec/examples/`](../spec/examples/).

## Five records

```mermaid
flowchart LR
  K["Counsel<br/>(an instruction read<br/>against criteria)"] -- "conflicts or uncovered" --> Q["Question<br/>(an Ask)"]
  Q --> D["Decision"]
  C["Criterion"] -. "by version" .-> D
  C -. "conflicting" .-> Q
  D -- "override answer" --> C
  D -- "drawn" --> R["Recheck"]
```

| Record | Holds | Schema |
|---|---|---|
| **Criterion** | the statement · the kinds of decision it covers · where it came from (stated, or from an override or a counsel) · precedence (breadth, exception to) · status (active, revised, exception, retired) · the version it supersedes | [`criterion.schema.json`](../spec/criterion.schema.json) |
| **Question** | what is to be decided, as the adopter verified it · the floor reading · the agent's proposal (options with grounds and trade-offs, one recommendation — or one question about a criterion and the criteria in conflict) | [`question.schema.json`](../spec/question.schema.json) |
| **Counsel** | an instruction, read against the owner's criteria: agrees · conflicts · uncovered, with the criteria concerned and the question it started | [`counsel.schema.json`](../spec/counsel.schema.json) |
| **Decision** | kind · weight · who decided · the floor reading · options and recommendation · what was chosen · the criteria relied on, by version · the way back · the «to correct» line · the override answer | [`decision.schema.json`](../spec/decision.schema.json) |
| **Recheck** | the decision drawn · the draw's probability and method, recorded before re-judging · the owner's blind second judgment · whether it agreed | [`recheck.schema.json`](../spec/recheck.schema.json) |

## Conventions

- **Text is plain and bounded.** One line, no control characters, no markup or links interpreted. Labels ≤ 80, short texts ≤ 200, grounds and subjects ≤ 400, statements ≤ 300 characters; at most five options. A host that renders a record never has to guess what is formatting.
- **Who wrote what is in the type.** A question's `subject` is written by the adopter from what it checked (`authored_by: "adopter"`); its `proposal` is the agent's text (`authored_by: "agent"`). An instruction is the owner's (`authored_by: "owner"`). A host can therefore show what was verified and what the agent says apart — the agent's recommendation never stands in for the verified facts beside an approval.
- **A kind is the adopter's.** `kind` is an opaque string the adopter declares (agreement is counted per kind); the floor applies whatever the kind.
- **Criteria are cited by version.** A revision is a new version under the same id, naming the one it supersedes; old versions stay, so an old decision still reads against what it relied on.

## Rules the schemas enforce

- **A decision without its grounds is not expressible** — `criteria` has at least one entry.
- **The floor.** A decision settled without asking (`alone`, `provisional`) has a named way back, is inside the commission and is not visible outside it, and was taken by the agent. Anything else is an `ask`, decided by the owner.
- **The middle weight is correctable.** A `provisional` decision carries its options, the recommendation it acted on, the way back and the «to correct» line.
- **An override asks for the criterion.** An `ask` records whether the owner followed the recommendation; when not, the decision carries the answer to «revise the criterion, or a one-off exception?» (`pending` until the owner gives it).
- **A question recommends, or asks about the criterion — not both.** About the case: at least two options and one recommendation. About a criterion: the criterion question and no recommendation.
- **Counsel never ends silently.** A conflict, or an instruction no criterion covers, is put to the owner as a question.
- **A recheck is blind,** and agreement exists only with a second judgment.

## Rules across records

A schema sees one record; these need the set. A conforming reader checks them.

1. Every criterion a decision, question or counsel cites exists at that id and version, and was active at the time it was cited.
2. A decision's `recommended` and `chosen.option` name options of that decision; a question's `recommended` names one of its options.
3. A decision with `question` cites a question of the same kind, asked before it was decided.
4. An override answered `revise` cites a criterion whose new version supersedes one the decision relied on; `exception` cites a criterion with status `exception`.
5. A recheck's `draw.drawn_at` is before `second.judged_at`, and the decision it draws is an `alone` decision of the same kind.
6. **Agreement comes from rechecks, not from approvals.** An owner approving a question saw the agent's recommendation; that is a choice, not a blind second judgment, and is never counted as agreement. An owner may still widen what the agent settles alone by *stating* a criterion — but only above the floor: a criterion cannot make a decision with no way back, or one visible outside the commission, settled without asking.

## The trust port (sketch, not frozen)

Per kind of decision, over a window: the number of rechecks, how many agreed, how recent they are, and the draw probabilities. No content of any decision crosses the port. The shape is settled only against one real measurement system ([starting position 6](method.md#decisions-starting-positions)).

## Building it in — a proposal

The open question is how agents written in different languages, running in different processes, embed this. Proposal:

- **The records are the contract.** An adopter keeps them as an append-only log of JSON objects (one per line), each record carrying its `spec` tag. Anything that reads the log — a review screen, a measurement system, another agent — needs only this page.
- **A reference implementation does three things,** whatever its language: validate a record (the schemas plus the rules across records), place a decision on a weight (the floor, then the criteria, then what the kind has earned), and draw rechecks with recorded odds. Which language comes first is a decision for the first adopter's path; a second language implements the same page and passes the same conformance data.
- **No implementation decides what a tool may do.** It decides how the agent decides whether to act; enforcing that is the host's.

## Conformance data

[`spec/examples/valid/`](../spec/examples/valid/) holds records every implementation must accept, and [`spec/examples/invalid/`](../spec/examples/invalid/) records it must refuse, with the rule each one breaks in [`expected.json`](../spec/examples/invalid/expected.json). Any JSON Schema 2020-12 validator can run them (resolve `common.schema.json` by its `$id`); the rules across records are not covered yet.
