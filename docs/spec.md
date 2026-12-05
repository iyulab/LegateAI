# Records — the method as data

> Status: **draft.** The roles of the records come from [the method](method.md) and are settled there; the fields below are a first proposal, to be tuned when a first adopter writes real records. Version tag: `legate/0.2-draft` (a reader of 0.2 accepts 0.1 records unchanged — everything 0.2 adds is optional).

The method says what an agent weighs and what it brings back. This page says what is **written down** when it does, so that every adopter keeps the same records and any tool can read them. The schemas are [JSON Schema 2020-12](https://json-schema.org/draft/2020-12/release-notes) files in [`spec/`](../spec/); worked examples and conformance data are under [`spec/examples/`](../spec/examples/).

## Six records

```mermaid
flowchart LR
  K["Counsel<br/>(an instruction read<br/>against criteria)"] -- "conflicts or uncovered" --> Q["Question<br/>(an Ask)"]
  Q --> D["Decision"]
  C["Criterion"] -. "by version" .-> D
  C -. "conflicting" .-> Q
  D -- "override answer" --> C
  D -- "drawn" --> R["Recheck"]
  D -- "changed afterwards<br/>by the owner" --> X["Correction"]
```

| Record | Holds | Schema |
|---|---|---|
| **Criterion** | the statement · the kinds of decision it covers · where it came from (stated, or from an override or a counsel) · precedence (breadth, exception to) · status (active, revised, exception, retired) · the version it supersedes · optionally what it says about weight (a cap, or a grant) | [`criterion.schema.json`](../spec/criterion.schema.json) |
| **Question** | what is to be decided, as the adopter verified it · the floor reading · the agent's proposal (options with grounds and trade-offs, one recommendation — or one question about a criterion and the criteria in conflict — or, about a call, the two answers `proceed` and `decline` and a recommendation only if the agent has one) | [`question.schema.json`](../spec/question.schema.json) |
| **Counsel** | an instruction, read against the owner's criteria: agrees · conflicts · uncovered, with the criteria concerned and the question it started | [`counsel.schema.json`](../spec/counsel.schema.json) |
| **Decision** | kind · weight · who decided · the floor reading · options and recommendation · what was chosen · the criteria relied on, by version · the way back · the «to correct» line · the override answer · optionally the agent revision that decided and how the weight was placed | [`decision.schema.json`](../spec/decision.schema.json) |
| **Recheck** | the decision drawn · the draw's probability and method, recorded before re-judging · the owner's blind second judgment · whether it agreed | [`recheck.schema.json`](../spec/recheck.schema.json) |
| **Correction** | the decision the owner changed after the agent settled it alone · its kind · when · by the owner — and no text: what the owner said is not in the record. It is not a second judgment, so it is never agreement; it narrows only | [`correction.schema.json`](../spec/correction.schema.json) |

## Conventions

- **Text is plain and bounded.** One line, no control characters, no markup or links interpreted. Labels ≤ 80, short texts ≤ 200, grounds and subjects ≤ 400, statements ≤ 300 characters; at most five options. A host that renders a record never has to guess what is formatting.
- **Who wrote what is in the type.** A question's `subject` is written by the adopter from what it checked (`authored_by: "adopter"`); its `proposal` is the agent's text (`authored_by: "agent"`). An instruction is the owner's (`authored_by: "owner"`). A host can therefore show what was verified and what the agent says apart — the agent's recommendation never stands in for the verified facts beside an approval.
- **Shortening a longer text is the adopter's, and is done one way.** When what the adopter verified is longer than a bound, the record carries a shortened form (the full text stays with the adopter, reachable by `subject.ref`): control characters become spaces, runs of spaces fold to one, and what is still too long is cut at the bound with a closing `…` (U+2026, counted in the bound), never in the middle of a surrogate pair. This is a recommendation — no validator can check it — so that two adopters shorten alike.
- **A subject may point at its input.** `subject.ref` (0.2) is an opaque address the adopter resolves — one token, at most 200 characters, no whitespace. The method reads nothing in it and no content crosses through it; it lets an adopter show the same input again when a decision is judged again. What the owner said and how the agent weighed its lenses are not records of this method: they stay with the adopter.
- **A kind is the adopter's.** `kind` is an opaque string the adopter declares (agreement is counted per kind); the floor applies whatever the kind.
- **An agent revision is a label.** `agent` on a decision is an opaque label for the version of the agent (its model, prompt, tools) that decided. Evidence of agreement counts only for the label in force, so when the adopter changes the agent, the kinds start their record anew.
- **Criteria are cited by version.** A revision is a new version under the same id, naming the one it supersedes; old versions stay, so an old decision still reads against what it relied on.

## Rules the schemas enforce

- **A decision without its grounds is not expressible** — `criteria` has at least one entry.
- **The floor.** A decision settled without asking (`alone`, `provisional`) has a named way back, is inside the commission and is not visible outside it, and was taken by the agent. Anything else is an `ask`, decided by the owner.
- **The middle weight is correctable.** A `provisional` decision carries its options, the recommendation it acted on, the way back and the «to correct» line.
- **An override asks for the criterion.** An `ask` records whether the owner followed the recommendation — required when there was a recommendation (a decision with no `recommended`, as a question about a call may have, leaves it out); when the owner did not follow it, the decision carries the answer to «revise the criterion, or a one-off exception?» (`pending` until the owner gives it).
- **A question recommends, or asks about the criterion — not both.** About the case: at least two options and one recommendation. About a criterion: the criterion question and no recommendation.
- **A call is a yes or no on one specific action** (0.2). A question about a call has exactly two answers, the closed words `proceed` and `decline`, so records of different adopters read alike; the recommendation is optional — an adopter that asks every time, whatever the agent thinks, has none to give. Its decision is an `ask` like any other: the owner decides, the criteria relied on are named, and it carries the two options so that `chosen` names one of them (rule 2).
- **Counsel never ends silently.** A conflict, or an instruction no criterion covers, is put to the owner as a question.
- **A recheck is blind,** and agreement exists only with a second judgment. A decision settled provisionally can be drawn as well as one settled alone: a kind that is not yet alone has no other way to show agreement, and the owner makes the second judgment before being shown the recommendation the agent acted on.
- **A criterion speaks of weight in one way at most:** a cap (the kinds it covers are not settled above `ask` or `provisional`) or a grant (they may be settled alone without having earned it — above the floor only). Never both.
- **A placement names its reasons** from a closed vocabulary, and the evidence it read when it read the kind's record.

## Rules across records

A schema sees one record; these need the set. A conforming reader checks them.

1. Every criterion a decision, question or counsel cites exists at that id and version, and was active at the time it was cited.
2. A decision's `recommended` and `chosen.option` name options of that decision; a question's `recommended` names one of its options.
3. A decision with `question` cites a question of the same kind, asked before it was decided.
4. An override answered `revise` cites a criterion whose new version supersedes one the decision relied on; `exception` cites a criterion with status `exception`.
5. A recheck's `draw.drawn_at` is before `second.judged_at`, and the decision it draws was settled by the agent (`alone` or `provisional`) and is of the same kind.
6. **Agreement comes from rechecks, not from approvals.** An owner approving a question saw the agent's recommendation; that is a choice, not a blind second judgment, and is never counted as agreement. **This holds above all for a question about a call**: an approval or a refusal of one specific action is the owner's decision about that action, never a measure of agreement and never a sample for the trust port. An owner may still widen what the agent settles alone by *stating* a criterion — but only above the floor: a criterion cannot make a decision with no way back, or one visible outside the commission, settled without asking.
7. A correction names a decision of the log that the agent settled alone and is of the same kind, and is dated after it. It is read by the placement, below: it narrows, and is never agreement (rule 6 holds).

## The trust port (sketch, not frozen)

Per kind of decision, over a window: the number of rechecks, how many agreed, how recent they are, and the draw probabilities. No content of any decision crosses the port. The shape is settled only against one real measurement system ([starting position 6](method.md#decisions-starting-positions)).

## Building it in — a proposal

The open question is how agents written in different languages, running in different processes, embed this. Proposal:

- **The records are the contract.** An adopter keeps them as an append-only log of JSON objects (one per line), each record carrying its `spec` tag. Anything that reads the log — a review screen, a measurement system, another agent — needs only this page.
- **A reference implementation does three things,** whatever its language: validate a record (the schemas plus the rules across records), place a decision on a weight (the floor, then the criteria, then what the kind has earned), and draw rechecks with recorded odds. Which language comes first is a decision for the first adopter's path; a second language implements the same page and passes the same conformance data.
- **No implementation decides what a tool may do.** It decides how the agent decides whether to act; enforcing that is the host's.

## Reference implementation

[`src/`](../src/) holds a .NET reference implementation of the three things above: it validates a record against the schemas, checks the rules across a log of records, judges the floor (a decision may be settled without asking only with a named way back, inside the commission and not visible outside it), places a decision on a weight, and draws rechecks. It has no package dependencies: its schema engine implements the keywords these schemas use and **refuses any other keyword**, so a schema that grows one cannot be checked less than it says.

The `legate` command is the process-boundary form — an agent in any language starts it and talks one JSON line at a time:

```
{"op":"validate","record":{…}}                         → {"ok":true} | {"ok":false,"errors":[{"path":"/id","message":"…"}]}
{"op":"check_log","records":[{…},{…}]}                 → {"ok":true} | {"ok":false,"errors":[{"index":1,"id":"d-1","rule":"1","path":"/criteria","message":"…"}]}
{"op":"floor","floor":{"way_back_named":true,"inside_commission":true,"visible_outside":false}}
                                                       → {"permits_alone":true,"reasons":[]}
{"op":"draw","decision":{…},"history":[{…decisions, rechecks…}],"key":"hex digits","at":"2026-11-09T09:30:00Z","recheck_id":"r-1","policy":{"base":0.2,"floor":0.02,"ceiling":1,"window":5}}
                                                       → {"drawn":false,"probability":0.2,"method":"…"} | {"drawn":true,"probability":0.2,"method":"…","recheck":{…}}
{"op":"place","kind":"…","floor":{…},"history":[{…criteria, decisions, rechecks…}],"agent":"rev-3","conflicting":false,"policy":{"threshold":0.85,"min_samples":20,"window":30,"z":1.645}}
                                                       → {"weight":"alone","placement":{"reasons":["earned"],"evidence":{"n":24,"agreed":24,"fresh":24,"lower":0.9,"threshold":0.85,"min_samples":20}}}
```

Rules across records 1 to 5 are checked, each error naming its rule; rule 6 is about counting agreement, which belongs to whatever reads the trust port. **The draw** is the adopter's, never the agent's: it holds the key, so the agent cannot know which decisions will be looked at again. A decision settled alone or provisionally is drawn when the first 8 bytes of HMAC-SHA256 of its id under the key, read as a fraction, fall below the probability — repeatable by anyone holding the key. The probability is `base × 2^(disagreements among the latest window) ÷ (1 + the run of agreements that ended the history)`, held between a floor and a ceiling (the method's starting position: small, falling as agreement is shown, rising on disagreement), read over the judged rechecks of the kind whose decision was taken by the agent revision of the decision drawn — the same record the placement reads, so a new agent revision begins its rate anew as it begins its evidence anew (the history therefore carries the decisions, for their labels; a judged recheck of the kind whose decision it does not carry is refused, since its revision cannot be read and dropping it would lose a disagreement); the parameters are the adopter's and the probability and method are recorded in the recheck before anyone judges.

**The placement** is a pure function of the records and the parameters — no clock, no key, no state — so the same inputs give the same weight and the same reasons: `weight = min(floor, caps, earned)`.

1. **The floor** first: a decision without a named way back, outside the commission, or visible outside it is asked, with those reasons.
2. **The criteria**: the latest standing version of each criterion that covers the kind. None covers it → ask (`no_criterion`), because the question is about the criterion, not the case; the adopter may report the covering criteria as in conflict (`criteria_conflict`) — statements are read by people, so the implementation cannot compare them. A cap holds the kind down; a grant lets it settle alone above the floor without a record; a cap beats a grant.
3. **What the kind has earned**: the judged rechecks of that kind whose decision was taken by the agent revision in force (a decision without an `agent` label counts for a request without one). Over the latest `window` of them, the lower end of the Wilson score interval of the agreement rate at the given confidence must reach `threshold`, and `min_samples` judged rechecks must have been made since the last disagreement. Then the kind may settle alone; until then, provisionally. A disagreement narrows at once and the count starts again, and so does an owner's correction of a decision the agent settled alone (reason `corrected`): what counts toward earning again is what was judged after the latest of the two. A new agent revision begins the kind's record anew (the old rechecks stay in the log). An approval, a non-response and a correction are not a second judgment, so none of them is agreement. A correction never lowers a grant — only the owner's own criterion does.

The starting parameters (`threshold` 0.85, `min_samples` 20, `window` 30, a one-sided 95% confidence) are the method's starting positions — configuration to be tuned against real corrections, not constants. The result carries the reasons (`no_way_back`, `outside_commission`, `visible_outside`, `no_criterion`, `criteria_conflict`, `cap`, `grant`, `earned`, `not_earned`, `corrected`) and the evidence it read, in the shape a decision keeps as `placement`.

## Conformance data

[`spec/examples/valid/`](../spec/examples/valid/) holds records every implementation must accept, and [`spec/examples/invalid/`](../spec/examples/invalid/) records it must refuse, with the rule each one breaks in [`expected.json`](../spec/examples/invalid/expected.json). Any JSON Schema 2020-12 validator can run them (resolve `common.schema.json` by its `$id`).

The rules across records need the set, so they have their own data, as logs (one record per line): [`spec/examples/logs/valid/`](../spec/examples/logs/valid/) holds logs every implementation must accept, and [`spec/examples/logs/invalid/`](../spec/examples/logs/invalid/) holds logs it must refuse — each valid record by itself, each breaking exactly one rule across records (or the rule that ids are unique), named in its [`expected.json`](../spec/examples/logs/invalid/expected.json).
