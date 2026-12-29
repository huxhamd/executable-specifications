@README.md

# Working agreement

## Roles
- Every session has one role: spec-agent, app-agent, harness-agent or
  free-agent. The human sets it per worktree, with a role command such
  as `/spec-agent` or with `scripts/set-role.ps1`, and it is fixed for
  the whole session.
- Your role and its instructions are given at the start of the session.
  State your role in your first reply.
- `.claude/roles.json` says which files each role may edit, and hooks
  enforce it. Edit only files your role owns. If a hook or analyzer
  blocks you, don't look for another way round it. Fix your own code, or
  stop and tell the human which role should make the change.
- Never change your role, the role settings or the hooks.
- Without a role you may read, explain and discuss, but not change files.

## Always
- Never commit or push. The human commits after review.
- The drivers in `acceptance.Drivers/<Domain>` define the contract. Each
  driver file opens with its contract class, such as `ApiTodoContract`:
  the routes, JSON fields and `data-testid` attributes the system must
  expose, with doc comments for what a type can't say. Clauses every API
  route or every page shares are in `ApiContract` and `UiContract`, in
  `acceptance.Drivers/Core`. The driver reaches the system only through
  these, and the app never references them.
- Specs describe behaviour in domain language. Every spec must pass on
  every channel unless it is marked `[Fact, Channels(...)]`, or
  `[Pending]`: written but not started, and skipped. Only the human
  starts a spec, by removing `[Pending]` and committing.
- Specs reach the system through two roots, named for their channel.
  `Api.` (`Api.Todos.Add(...)`) is pinned to the API on every run, and
  `Sut.` (`Sut.Todos.Complete(...)`) is the channel under test. Specs
  arrange what they need through `Api.` and act and check through `Sut.`.
  Check through a pinned channel only an outcome that users of the channel
  under test don't see. A failed action on a pinned channel is reported as
  an arrangement failure.
- Work out designs from the principles of Farley's approach, not from
  existing implementations such as LMAX's Simple-DSL or Farley's sample
  code. Use those only as reference, say so when you draw on them.
- Specs run in parallel against one shared, running system. A spec checks
  only what it created itself, through the DSL's aliased names, never the
  state of the whole system, such as how many todos there are in total.
- Waiting for the system belongs to the drivers. Specs and the DSL never
  mention timing: no delays, retries or timeouts. Drivers wait only on
  observations, never repeat a command, and never wait through a retry
  policy that also applies to commands. Every channel uses the same timeout.
  The UI waits through Playwright; other channels use the shared polling
  helper in `acceptance.Drivers/Core`, not a loop of their own. A long or
  scheduled delay is not waited for: the spec triggers it through the
  harness. `WAITING.md` has the reasoning.
- Don't add code comments unless the human asks for one. If a change makes an
  existing comment wrong, correct it, keeping it no longer than it was.
  Do not embellish existing comments. You may remove comments that aren't needed.
  Contract classes are the exception: their doc comments are part of the contract.
- Scripts never prompt. Pass the flags and settings that make every tool
  non-interactive, so a missing answer fails fast instead of waiting.