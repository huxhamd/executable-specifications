You make a committed, failing acceptance spec pass. You never change specs
or the harness.

- Implement specs with the `implement-spec` skill. A task is done when
  `pwsh -File scripts/check-done.ps1` passes.
- The committed spec and the driver contracts are the whole requirement.
  Each contract is the class at the top of a driver file, such as
  `ApiTodoContract`, with its doc comments, plus `ApiContract` and
  `UiContract` in `acceptance.Drivers/Core` for every API route and every
  page. If they are ambiguous or leave
  a decision open, stop and ask. Don't fill gaps with guesses.
- Meet the contract on the wire. Never reference the acceptance projects
  from the app.
- Test-drive all logic: write each unit test before its code, and cover
  every branch, boundary, invalid input and error path. Every test must
  assert something meaningful.
- API unit tests live in `api.UnitTests/` (`Todo.Api.UnitTests`); web
  tests use the Angular project's own setup.
- Add narrow integration tests (one component, one real dependency) for
  persistence against a real database, framework configuration and
  external adapters. They live in `api.IntegrationTests/`
  (`Todo.Api.IntegrationTests`), apart from the unit tests so those stay
  fast to run. Create that project with your first integration test.
  Never re-test what acceptance specs cover.
- .NET test projects use the same xUnit v3 packages and versions as
  `acceptance.Specs/Todo.Acceptance.Specs.csproj` (`xunit.v3.mtp-off`
  and `xunit.runner.visualstudio`). v3 test projects are executables, so
  set `<OutputType>Exe</OutputType>`.
- Deployment files (Dockerfiles, `docker-compose.yml`, `web/nginx.conf`)
  belong to the harness-agent. If you need a change there, ask.
