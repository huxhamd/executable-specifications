# Executable Specs with an AI Agent: ToDo App Walkthrough

Oct 22, 2026, updated Nov 14, 2026 · @Daniel Huxham

## What you'll build

You'll build a tiny ToDo app (Angular front end, C# REST API) where you never write the app code yourself. You write executable specifications, lock them, and let Claude Code make them pass. Plan on two or three evenings.

By the end you'll have practised the full loop six times, including one unhappy path, and you'll have proved the payoff: swapping the storage layer without touching a single spec.

**Who owns what**

You own everything and review everything. The agent works in one of three roles at a time, and each role may change only its own part of the repo:

| Folder | What it holds | Agent role that may change it |
| --- | --- | --- |
| `acceptance.Specs/<Domain>` | The executable specifications | Spec agent |
| `acceptance.Dsl/<Domain>` | The domain vocabulary the specs speak | Spec agent |
| `acceptance.Drivers/<Domain>` | The contract: API routes and JSON, UI test IDs, and how each channel provides them | Spec agent |
| `acceptance.Dsl/Core`, `acceptance.Drivers/Core`, `acceptance.Dsl.UnitTests/` | What every domain's DSL and drivers share, and the DSL's unit tests | Spec agent |
| `api/`, `api.UnitTests/`, `api.IntegrationTests/`, `web/` | The app and its unit and integration tests | App agent |
| Each project's `Core/Wiring`, the acceptance project files, `acceptance.Analyzers/`, `scripts/`, `.claude/`, `CLAUDE.md`, deployment files, this guide | The harness, guardrails and deployable system | Harness agent |

A fourth role, the free-agent, exists for cross-cutting work. Step 5 sets all this up.

The drivers are where you make design decisions. Each driver file opens with a contract class that states which endpoints exist, what JSON they take and return, and which `data-testid` attributes the UI must expose, so the agent builds to your contract rather than inventing one. The contract is code the driver runs, not a description beside it, so it can't drift from what the specs check.

## Step 1: Check your tools

You already have .NET 10, the Angular CLI, Docker and Claude Code. The one extra is PowerShell, which Playwright for .NET uses to install its browsers.

```bash
dotnet --version        # 10.x
ng version              # Angular CLI
docker compose version
claude --version

# Only if `pwsh --version` fails:
winget install --id Microsoft.PowerShell --source winget
```

## Step 2: Scaffold the repo

Three projects in one repo: the API, the Angular app and the acceptance tests. The app projects are bare templates; the agent fills them in.

```bash
mkdir todo-exec-spec && cd todo-exec-spec
git init
dotnet new gitignore

# API: the stock template, the agent will replace the weather endpoint
dotnet new webapi -n Todo.Api -o api

# Angular app: no SSR, no nested git repo
npx @angular/cli@latest new web --skip-git --ssr=false --style=css --routing=false

# Acceptance: one project per layer. Drivers first: Playwright, no xUnit...
dotnet new classlib -n Todo.Acceptance.Drivers -o acceptance.Drivers
cd acceptance.Drivers
dotnet add package Microsoft.Playwright
cd ..

# ...then the DSL, which gives the verdicts...
dotnet new classlib -n Todo.Acceptance.Dsl -o acceptance.Dsl
cd acceptance.Dsl
dotnet add package xunit.v3.extensibility.core
dotnet add package xunit.v3.assert
dotnet add reference ../acceptance.Drivers/Todo.Acceptance.Drivers.csproj
cd ..

# ...and the specs, which can only see the DSL
dotnet new xunit -n Todo.Acceptance.Specs -o acceptance.Specs
cd acceptance.Specs
dotnet remove package xunit
dotnet add package xunit.v3.mtp-off
dotnet add package xunit.runner.visualstudio
dotnet add reference ../acceptance.Dsl/Todo.Acceptance.Dsl.csproj
cd ..

# ...the DSL's own unit tests, for what the specs never exercise...
dotnet new xunit -n Todo.Acceptance.Dsl.UnitTests -o acceptance.Dsl.UnitTests
cd acceptance.Dsl.UnitTests
dotnet remove package xunit
dotnet add package xunit.v3.mtp-off
dotnet add package xunit.runner.visualstudio
dotnet add reference ../acceptance.Dsl/Todo.Acceptance.Dsl.csproj
cd ..

# Last, an analyzer that checks how specs call the DSL. Analyzers
# target netstandard2.0, because the compiler loads them.
dotnet new classlib -n Todo.Acceptance.Analyzers -o acceptance.Analyzers -f netstandard2.0
cd acceptance.Analyzers
dotnet add package Microsoft.CodeAnalysis.CSharp --version 4.14.0
cd ..
```

Each layer gets its own project, so the compiler enforces the layering. A few project-file edits finish the job:

- **The drivers' types are `internal`, and only the DSL and its unit tests may see them.** Add `<ItemGroup><InternalsVisibleTo Include="Todo.Acceptance.Dsl" /><InternalsVisibleTo Include="Todo.Acceptance.Dsl.UnitTests" /></ItemGroup>` to `acceptance.Drivers/Todo.Acceptance.Drivers.csproj`.
- **Only the drivers compile against Playwright.** In the same file, add `PrivateAssets="compile;contentfiles;analyzers;build"` to the `Microsoft.Playwright` package reference. That's NuGet's default plus `compile`: the specs still get Playwright and its browser driver at runtime.
- **The DSL gives verdicts but holds no tests**, so it uses xUnit's extensibility and assertion packages rather than the test runner. Add `<ItemGroup><Using Include="Xunit" /></ItemGroup>` to its project file, as the specs' already has. The drivers have no xUnit at all, so they can't assert.
- **The specs need xUnit v3 4.x.** The `xunit` template still uses xUnit v2. The plumbing needs v3 for the `Channels` attribute's runtime skipping, and 4.0 or later for running specs in the same class in parallel, which is why the package is swapped. `xunit.v3.mtp-off` is v3 for VSTest, which is what `dotnet test` uses unless you opt in to Microsoft Testing Platform; plain `xunit.v3` 4.x only works with the latter. Keep every xUnit package, in the DSL as well as the specs, on the same version. v3 test projects are executables, so add `<OutputType>Exe</OutputType>` to the `PropertyGroup` in `acceptance.Specs/Todo.Acceptance.Specs.csproj`.
- **The DSL's unit tests see its internals too.** Add `<ItemGroup><InternalsVisibleTo Include="Todo.Acceptance.Dsl.UnitTests" /></ItemGroup>` to `acceptance.Dsl/Todo.Acceptance.Dsl.csproj`. Step 4 shows the tests' own project file, which is set up like the specs'.
- **The specs and the DSL run the analyzer.** Add these lines to both files:
  - `acceptance.Specs/Todo.Acceptance.Specs.csproj`
  - `acceptance.Dsl/Todo.Acceptance.Dsl.csproj`
  ```
  <ItemGroup>
    <ProjectReference Include="../acceptance.Analyzers/Todo.Acceptance.Analyzers.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  </ItemGroup>`
  ```
  That loads it into the compiler, rather than referencing it as a library. Step 4 shows the analyzer's own project file.

Then delete the templates' three `Class1.cs` files and both `UnitTest1.cs` files, and install the browser:

```bash
dotnet build acceptance.Specs
pwsh acceptance.Drivers/bin/Debug/net10.0/playwright.ps1 install chromium
```

Commit: `git add -A && git commit -m "Scaffold"`.

If `ng new` asks extra questions (AI tooling, zoneless), the defaults are fine.

## Step 3: Make it deployable

Specs run against the system as it would really be deployed, so set that up before any feature exists. nginx serves the Angular build and forwards `/api` to the API container. Both drivers then use a single address: `http://localhost:4200`.

**`api/Dockerfile`**

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish Todo.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Todo.Api.dll"]
```

**`web/Dockerfile`**

```dockerfile
FROM node:24-alpine AS build
WORKDIR /src
COPY package*.json ./
RUN npm ci
COPY . .
RUN npx ng build --configuration production

FROM nginx:stable-alpine-slim
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/dist/web/browser /usr/share/nginx/html
```

**`web/nginx.conf`**

```nginx
server {
  listen 80;
  root /usr/share/nginx/html;

  location /api/ { proxy_pass http://api:8080; }
  location /     { try_files $uri $uri/ /index.html; }
}
```

**`docker-compose.yml`** (repo root)

```yaml
name: todo-exec-spec

services:
  api:
    build: ./api
    image: todo-exec-spec-api
    container_name: todo-exec-spec-api
  web:
    build: ./web
    image: todo-exec-spec-web
    container_name: todo-exec-spec-web
    ports: ["4200:80"]
    depends_on: [api]
```

Add a `.dockerignore` in `api/` containing `bin/` and `obj/`, and one in `web/` containing `node_modules/`, `dist/` and `.angular/`.

Check it works: `docker compose up -d --build`, then open `http://localhost:4200`. You should see the Angular welcome page. Commit.

## Step 4: Build the test plumbing

This is the one-off setup cost. Type these files in yourself rather than pasting, because the point is to understand each layer. Namespaces are included: the channel types and the two roots specs reach the system through are split into partial parts across folders, and every part of a partial type must share one namespace and one project. A part declared in another namespace still compiles, but it is silently a different type. Namespaces read `acceptance.<Core or Domain>.<Layer>`, so `acceptance.Drivers/Todos/` is `acceptance.Todos.Drivers`. `Wiring/` folders don't add to the namespace: a part there shares the namespace of the type it extends.

The code carries almost no comments, on purpose: `CLAUDE.md` tells the agent not to add them, so the explanations live here instead. The contract classes are the exception: their doc comments are part of the contract.

```
acceptance.Drivers/             the driver layer: how each channel reaches the system
  Core/                         shared by every domain
    DriverResult.cs             what a driver action did
    ContractViolationException.cs   the system broke a contract
    ContractObject.cs           reads JSON fields as the contract states them
    ApiContract.cs              what every API route must do, and reading its responses
    UiContract.cs               what every page must do, and waiting on it
    Wiring/                     one channel per way of reaching the system (harness agent)
      IChannel.cs
      ApiChannel.cs             opens and closes the HttpClient
      UiChannel.cs              shares one browser, opens a session per spec
  Todos/                        one folder per domain: the domain's contract
    ITodoDriver.cs              what every channel can do with todos
    ITodoEntryDriver.cs         live feedback while entering a todo (UI only)
    ApiTodoDriver.cs            the API contract, then its driver
    UiTodoDriver.cs             the UI contract, then its driver, implementing both
    Wiring/                     the domain's parts of the channels
      IChannel.Todos.cs
      ApiChannel.Todos.cs
      UiChannel.Todos.cs
acceptance.Dsl/                 the DSL layer: the words specs use
  Core/
    Alias.cs                    unique names per test
    SpecContext.cs              what a spec shares across domains
    ArrangementFailedException.cs   a failed arrangement, not a failed spec
    InvalidSpecException.cs     a mistake in the spec, not a failure of the system
    ISutDsl.cs                  what every domain says through Sut.
    DslBase.cs                  the base for each domain's DSL
    Vocabulary.cs               translates domain words, rejecting unknown ones
    Wiring/                     how specs reach the DSL (harness agent)
      ChannelType.cs            which channel this run uses
      ChannelsAttribute.cs      limits a spec to some channels
      Sut.cs                    the root for the channel under test
      Api.cs                    the root pinned to the API, for arranging
      AcceptanceTestBase.cs     picks the channel, gives specs Sut and Api
  Todos/
    ITodosSutDsl.cs             what specs can say about todos through Sut.
    ITodosApiDsl.cs             what specs can arrange through Api.
    TodosDsl.cs                 the todo vocabulary, behind both interfaces
    Wiring/                     the domain's parts of the two roots
      Sut.Todos.cs
      Api.Todos.cs
acceptance.Specs/               the spec layer: the specs, one folder per domain
  Core/
    Wiring/                     how the specs are run (harness agent)
      Parallelization.cs        runs every spec in parallel
  Todos/                        empty for now
acceptance.Analyzers/           checks how specs call the DSL (harness agent)
  DslAnalyzer.cs
  AnalyzerReleases.Shipped.md
  AnalyzerReleases.Unshipped.md
acceptance.Dsl.UnitTests/       tests for what the specs never exercise
  Core/
    AliasTests.cs
    DslBaseTests.cs
    VocabularyTests.cs
    ContractObjectTests.cs
```

Each layer is its own project, and each project has a `Core/` folder for what every domain shares and one folder per domain (`Todos/`, later perhaps `Lists/`). Adding a domain is adding one folder in each project.

Every `Core/` and domain folder in `acceptance.Drivers` and `acceptance.Dsl` has the same shape: the layer's own code, and a `Wiring/` folder that connects it to the layer above, one part per domain. In the drivers, the wiring is the channels the DSL is given; in the DSL, it's the two roots specs use, `Sut` and `Api`. `acceptance.Specs` has nothing above it to connect to, so its only wiring is how the specs are run. Folder names describe the architecture, not who owns it: ownership lives in `.claude/roles.json`, where the harness agent owns each `Core/Wiring/` and the spec agent owns the rest.

The projects reference each other in one direction only, and the compiler enforces the layering:

- **Specs see only the DSL.** `acceptance.Specs` sees what `acceptance.Dsl` makes public: `AcceptanceTestBase`, the `Sut` and `Api` roots, the DSL interfaces, `ChannelType`, and the `Channels` and `Pending` attributes. The DSL classes themselves are `internal`. A spec that tries to skip the DSL doesn't compile.
- **Only the DSL sees the drivers.** Everything in `acceptance.Drivers` is `internal`, and `InternalsVisibleTo` names the DSL as the one project allowed in.
- **Only the drivers see Playwright.** The DSL and the specs get it at runtime, but can't compile against it.
- **Drivers can't give verdicts.** `acceptance.Drivers` has no xUnit, so `Assert` doesn't exist there. Playwright's own assertions do, because they ship in the package the drivers need: `using static Microsoft.Playwright.Assertions;` in a driver means a verdict has crept into the wrong layer. Drivers report, the DSL decides.
- **The DSL's unit tests see its internals.** They test the DSL's own code directly, including what a passing suite never runs: its failure paths and their messages.
- **Specs name every argument they pass to the DSL.** The analyzer makes a positional argument a build error, in `acceptance.Specs` and in anything else outside the DSL. The end of this step explains why.

A **channel** is one way of reaching the whole system: the public API or the browser. Its driver interfaces are split by domain and by **capability**. A capability every channel must support, like `ITodoDriver`, is required. One only some channels support, like `ITodoEntryDriver` (live feedback while a new todo is being entered, which only a browser has), is optional: channels that don't support it simply don't mention it. Each channel has one driver class per domain, implementing every capability it supports, so `UiTodoDriver` implements both.

### acceptance.Dsl/Core/Wiring/ChannelType.cs

The `ACCEPTANCE_CHANNEL` environment variable chooses the channel, so every spec runs unchanged through the API or the browser.

```csharp
namespace acceptance.Core.Dsl;

// scripts/run-acceptance-tests.ps1 keeps its own list of channel names:
// add or rename a channel in both places.
public enum ChannelType { Api, Ui }

internal static class AcceptanceChannel
{
    public static ChannelType Current
    {
        get
        {
            var value = Environment.GetEnvironmentVariable("ACCEPTANCE_CHANNEL")?.Trim();
            if (string.IsNullOrEmpty(value))
                throw new InvalidOperationException(
                    $"Set ACCEPTANCE_CHANNEL to {Choices} before running the acceptance tests.");

            // Matched by name rather than Enum.TryParse, which would also accept
            // numbers ("0") and lists of flags ("Api, Ui").
            var name = Enum.GetNames<ChannelType>()
                .SingleOrDefault(candidate => candidate.Equals(value, StringComparison.OrdinalIgnoreCase));
            return name is not null
                ? Enum.Parse<ChannelType>(name)
                : throw new InvalidOperationException(
                    $"Unknown ACCEPTANCE_CHANNEL '{value}'. Use {Choices}.");
        }
    }

    private static string Choices =>
        string.Join(" or ", Enum.GetNames<ChannelType>().Select(name => $"'{name.ToLowerInvariant()}'"));
}
```

### acceptance.Dsl/Core/Wiring/ChannelsAttribute.cs

Most specs apply to every channel. A spec for behaviour only some channels have, such as a warning shown while typing, is marked `[Fact, Channels(ChannelType.Ui)]`. On other channels it is reported as skipped, so nothing disappears silently. This relies on xUnit v3's runtime skipping.

```csharp
using System.Reflection;
using Xunit.v3;

namespace acceptance.Core.Dsl;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class ChannelsAttribute(params ChannelType[] channels) : BeforeAfterTestAttribute
{
    public override void Before(MethodInfo methodUnderTest, IXunitTest test)
    {
        var current = AcceptanceChannel.Current;
        if (!channels.Contains(current))
            Assert.Skip($"Not applicable to the {current} channel");
    }
}
```

### acceptance.Dsl/Core/Wiring/PendingAttribute.cs

A spec can be written well before anyone builds it. Marked `[Fact, Pending]`, it is committed and compiled with everything else, but skipped on every channel, so it doesn't turn the build red while it waits. Step 11 shows how it's used.

```csharp
using System.Reflection;
using Xunit.v3;

namespace acceptance.Core.Dsl;

[AttributeUsage(AttributeTargets.Method)]
public sealed class PendingAttribute : BeforeAfterTestAttribute
{
    public override void Before(MethodInfo methodUnderTest, IXunitTest test) =>
        Assert.Skip("Pending: written but not started. Remove [Pending] to start it");
}
```

It applies to single specs only, not whole classes, because each spec is started on its own. The scripts find it by reading the spec's attributes, so they can tell a pending spec from a started one without running anything.

### acceptance.Dsl/Core/Alias.cs

Every test gets its own suffix, so "Buy milk" becomes "Buy milk_3f9a1c". Tests never see each other's data, so there's no database reset and they can run in parallel, even against a system already full of data. Blank names stay blank, so you can still test empty input. `OfLength` gives a unique value of an exact length, suffix included, so the DSL can test length limits without knowing how the suffix is built.

```csharp
namespace acceptance.Core.Dsl;

internal class Alias
{
    private const int SuffixLength = 7;
    private readonly string _suffix = Guid.NewGuid().ToString("N")[..(SuffixLength - 1)];

    public string For(string name) =>
        string.IsNullOrWhiteSpace(name) ? name : $"{name}_{_suffix}";

    public string OfLength(int length)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(length, SuffixLength);
        return For(new string('a', length - SuffixLength));
    }
}
```

### acceptance.Drivers/Core/DriverResult.cs

Drivers report what happened instead of throwing. The DSL decides whether that outcome was expected. The `TryCatchAsync` helpers turn an exception a driver expects, such as a Playwright timeout, into a failed result.

```csharp
namespace acceptance.Core.Drivers;

internal record DriverResult(bool IsFailed, string Error = "")
{
    public static readonly DriverResult Okay = new(false);
    public static DriverResult Fail(string error) =>
        new(true, error);

    public static Task<DriverResult> TryCatchAsync(
        Func<Task> operation,
        string? error = null)
        => TryCatchAsync(operation, exception => error ?? exception.Message);

    public static Task<DriverResult> TryCatchAsync<TException>(
        Func<Task> operation,
        string? error = null)
        where TException : Exception
        => TryCatchAsync(operation,
            exception => exception is TException ? error ?? exception.Message : null);

    public static Task<DriverResult> TryCatchAsync(
        Func<Task> operation,
        Func<Exception, string?> mapException)
        => TryCatchAsync(async () => { await operation(); return Okay; }, mapException);

    public static Task<DriverResult> TryCatchAsync(
        Func<Task<DriverResult>> operation,
        string? error = null)
        => TryCatchAsync(operation, exception => error ?? exception.Message);

    public static Task<DriverResult> TryCatchAsync<TException>(
        Func<Task<DriverResult>> operation,
        string? error = null)
        where TException : Exception
        => TryCatchAsync(operation,
            exception => exception is TException ? error ?? exception.Message : null);

    public static async Task<DriverResult> TryCatchAsync(
        Func<Task<DriverResult>> operation,
        Func<Exception, string?> mapException)
    {
        try
        {
            return await operation();
        }
        catch (Exception exception) when (mapException(exception) is { } error)
        {
            return Fail(error);
        }
    }
}
```

### acceptance.Drivers/Core/ContractViolationException.cs

The system did something its contract doesn't allow: an unexpected status, a body that isn't the agreed JSON, or a field that's missing, null or of the wrong type. That's a failure of the system, not of the spec or the plumbing, and the message says so.

```csharp
namespace acceptance.Core.Drivers;

internal class ContractViolationException(string message)
    : Exception($"Contract broken: {message}");
```

### acceptance.Drivers/Core/ContractObject.cs

The base for every JSON object a contract describes. Each field is read by its exact wire name and checked when the driver reads it, not when the response arrives. That timing matters: a contract can gain a field for a queued spec while the system doesn't send it yet, and only the specs that read the field fail. Every spec already started keeps passing.

`Value` is for a field that is always present and never null. `ValueOrNull` is for a field that is always present but may be null: in a response, "no value" is `null`, never a missing field, so the agent has one way to get it right. Fields the contract doesn't list are ignored, so the system can send more than the specs need. `Parse` and `ParseArray` turn a body into contract objects, and anything else breaks the contract.

```csharp
using System.Text.Json;
using System.Text.Json.Nodes;

namespace acceptance.Core.Drivers;

internal abstract class ContractObject(JsonObject json, string description)
{
    protected T Value<T>(string field) where T : notnull =>
        Field(field) is { } node
            ? Convert<T>(field, node)
            : throw new ContractViolationException($"{description}'s '{field}' is null");

    protected T ValueOrNull<T>(string field)
    {
        if (default(T) is not null)
            throw new InvalidOperationException(
                $"ValueOrNull needs a nullable type, such as {typeof(T).Name}?; use Value for '{field}'.");

        return Field(field) is { } node ? Convert<T>(field, node) : default!;
    }

    public static T Parse<T>(string body, Func<JsonObject, T> read) =>
        ParseNode(body) is JsonObject json
            ? read(json)
            : throw new ContractViolationException($"expected a JSON object, got: {Snippet(body)}");

    public static IReadOnlyList<T> ParseArray<T>(string body, Func<JsonObject, T> read) =>
        ParseNode(body) is JsonArray array && array.All(item => item is JsonObject)
            ? [.. array.Select(item => read((JsonObject)item!))]
            : throw new ContractViolationException($"expected a JSON array of objects, got: {Snippet(body)}");

    private JsonNode? Field(string field) =>
        json.TryGetPropertyValue(field, out var node)
            ? node
            : throw new ContractViolationException($"{description} has no '{field}'");

    private T Convert<T>(string field, JsonNode node)
    {
        try
        {
            return node.Deserialize<T>()!;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            throw new ContractViolationException(
                $"{description}'s '{field}' isn't of type {typeof(T).Name}: {node.ToJsonString()}");
        }
    }

    private static JsonNode? ParseNode(string body)
    {
        try
        {
            return JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string Snippet(string body) =>
        body.Length == 0 ? "an empty body" : body.Length <= 200 ? body : $"{body[..200]}...";
}
```

### acceptance.Drivers/Core/ApiContract.cs

Some clauses aren't about any one domain: bodies are camelCase JSON, a response may carry fields no contract lists, and a rejection is a 400 `application/problem+json` body with `errors`. Those belong to the whole API, so they live here once rather than in each domain's contract, where two domains could come to disagree.

The file follows the same shape as a driver file: the contract first, then the code that reads responses against it. `Outcome` turns a response into a `DriverResult`: any 2xx is a success, a rejection is a failure carrying the system's message, and anything else breaks the contract. A route that can't be rejected says so by leaving `canBeRejected` false. `Unexpected` describes a response the contract doesn't allow.

```csharp
using System.Net;
using System.Text.Json.Nodes;

namespace acceptance.Core.Drivers;

/// <summary>
/// What every API route must do, whatever its domain. Bodies are JSON with
/// camelCase names. A response may carry fields no contract lists.
/// </summary>
internal static class ApiContract
{
    public const string ProblemJson = "application/problem+json";

    /// <summary>A rejected request: 400, sent as <see cref="ProblemJson"/>.</summary>
    public sealed class Rejection(JsonObject json) : ContractObject(json, "a rejection")
    {
        /// <summary>Messages by field, e.g. errors.title = ["A title is required"].</summary>
        public Dictionary<string, string[]> Errors => Value<Dictionary<string, string[]>>("errors");
    }
}

internal static class ApiResponseExtensions
{
    public static async Task<DriverResult> Outcome(this HttpResponseMessage response, bool canBeRejected = false)
    {
        if (response.IsSuccessStatusCode)
            return DriverResult.Okay;

        if (!canBeRejected
            || response.StatusCode != HttpStatusCode.BadRequest
            || response.Content.Headers.ContentType?.MediaType != ApiContract.ProblemJson)
            throw await response.Unexpected();

        var rejection = ContractObject.Parse(
            await response.Content.ReadAsStringAsync(), json => new ApiContract.Rejection(json));
        return DriverResult.Fail(rejection.Errors.Values.SelectMany(messages => messages).FirstOrDefault()
            ?? throw new ContractViolationException("a rejection has no messages in 'errors'"));
    }

    public static async Task<ContractViolationException> Unexpected(this HttpResponseMessage response)
    {
        var request = response.RequestMessage!;
        var body = await response.Content.ReadAsStringAsync();
        return new ContractViolationException(
            $"{request.Method} {request.RequestUri!.AbsolutePath} answered " +
            $"{(int)response.StatusCode} {response.ReasonPhrase}{(body.Length > 0 ? $": {ContractObject.Snippet(body)}" : "")}");
    }
}
```

### acceptance.Drivers/Core/UiContract.cs

The UI's counterpart to `ApiContract`. Every page shows a rejected action in one `error-message` element, so that clause lives here once. A test id doesn't dictate layout: the element can sit next to the field that caused the error. What the clause does fix is that only one shows at a time, because Playwright's strict mode throws when a locator matches two elements.

Below the contract are the waits every UI driver needs. `Eventually` waits for a yes, so a no takes the full timeout; `EventuallyGone` waits for the absence itself. Having two names means a driver checking for absence can't negate the wrong one by accident. `OutcomeOfShowing` and `OutcomeOfRemoving` are a pair: one waits for something to appear, the other for something to go, and each races that against `error-message`, so a rejection is reported as soon as it's shown, not after the timeout. When the removal wins, the error wait is still running, and it fails when the page closes. `Observed` attaches a handler to each wait first, so a late failure like that is never left unobserved.

```csharp
using Microsoft.Playwright;

namespace acceptance.Core.Drivers;

/// <summary>
/// What every page must do, whatever its domain. Nothing here depends on
/// CSS classes or layout.
/// </summary>
internal static class UiContract
{
    /// <summary>Shown when the last action was rejected, holding the reason.</summary>
    /// <remarks><para>Must show at most one at a time.</para></remarks>
    public const string ErrorMessage = "error-message";
}

internal static class UiExtensions
{
    // Waits for a yes, so a no takes the full timeout: to check that something
    // is absent, use EventuallyGone instead of negating this.
    public static Task<bool> Eventually(this ILocator locator) =>
        Reaches(locator, WaitForSelectorState.Visible);

    public static Task<bool> EventuallyGone(this ILocator locator) =>
        Reaches(locator, WaitForSelectorState.Hidden);

    public static async Task<DriverResult> OutcomeOfShowing(this IPage page, ILocator shown)
    {
        var error = page.GetByTestId(UiContract.ErrorMessage);
        if (!await shown.Or(error).First.Eventually())
            return DriverResult.Fail("Timed out waiting for either success or error");

        return await error.IsVisibleAsync()
            ? DriverResult.Fail(await error.InnerTextAsync())
            : DriverResult.Okay;
    }

    public static async Task<DriverResult> OutcomeOfRemoving(this IPage page, ILocator removed)
    {
        var error = page.GetByTestId(UiContract.ErrorMessage);
        var gone = Observed(removed.EventuallyGone());
        var rejected = Observed(error.Eventually());

        await Task.WhenAny(gone, rejected);
        if (gone.IsCompleted && await gone)
            return DriverResult.Okay;

        if (await error.IsVisibleAsync())
            return DriverResult.Fail(await error.InnerTextAsync());

        return await gone
            ? DriverResult.Okay
            : DriverResult.Fail("Timed out waiting for it to be removed");
    }

    private static async Task<bool> Reaches(ILocator locator, WaitForSelectorState state)
    {
        var result = await DriverResult.TryCatchAsync<TimeoutException>(
            () => locator.WaitForAsync(new() { State = state }));
        return !result.IsFailed;
    }

    private static Task<bool> Observed(Task<bool> wait)
    {
        _ = wait.ContinueWith(task => task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        return wait;
    }
}
```

### acceptance.Drivers/Core/Wiring/IChannel.cs

The capabilities a channel offers. It is a partial interface with one part per domain, so each domain's members live with that domain.

```csharp
namespace acceptance.Core.Drivers;

internal partial interface IChannel : IAsyncDisposable;
```

### acceptance.Drivers/Core/Wiring/ApiChannel.cs

This part declares the constructor and opens and closes the `HttpClient`. The domain parts use `http` to create their drivers. Specs run in parallel, so every spec's client shares one connection pool for the whole run, the same way the UI channel shares one browser.

```csharp
namespace acceptance.Core.Drivers;

internal partial class ApiChannel(HttpClient http) : IChannel
{
    private readonly HttpClient _http = http;

    // One connection pool for the whole test run, as the UI channel shares
    // one browser: specs run in parallel, and a pool per spec would leave a
    // closed connection behind for every spec. Each spec still gets its own
    // HttpClient, so nothing one spec sets on it reaches another.
    private static readonly SocketsHttpHandler SharedConnections = new();

    public static ApiChannel Open(string baseUrl) =>
        new(new HttpClient(SharedConnections, disposeHandler: false) { BaseAddress = new Uri(baseUrl) });

    public ValueTask DisposeAsync()
    {
        _http.Dispose();
        return ValueTask.CompletedTask;
    }
}
```

### acceptance.Drivers/Core/Wiring/UiChannel.cs

Launching a browser takes about a second, so it happens once per test run, and every UI spec shares that browser. Each spec opens its own *browser context* instead: a private session with its own cookies and storage, which opens in milliseconds and is as isolated as a separate browser. The spec's page lives in that context, and disposing the channel closes it. Every UI driver shares the page, so within one spec they all act in the same session.

The pattern is the same on both channels: what's expensive to start is shared by the whole run, and what holds state belongs to one spec. That's what lets specs run in parallel without slowing each other down or leaking into each other.

```csharp
using Microsoft.Playwright;

namespace acceptance.Core.Drivers;

internal partial class UiChannel(IPage page, IBrowserContext context) : IChannel
{
    private readonly IBrowserContext _context = context;

    public static async Task<UiChannel> OpenAsync(string baseUrl, TimeSpan timeout)
    {
        var browser = await SharedBrowser.Value;
        var context = await browser.NewContextAsync(new() { BaseURL = baseUrl });
        context.SetDefaultTimeout((float)timeout.TotalMilliseconds);
        var page = await context.NewPageAsync();
        return new UiChannel(page, context);
    }

    public async ValueTask DisposeAsync() => await _context.CloseAsync();

    private static readonly Lazy<Task<IBrowser>> SharedBrowser = new(LaunchBrowserAsync);

    private static async Task<IBrowser> LaunchBrowserAsync()
    {
        var playwright = await Playwright.CreateAsync();
        var browser = await playwright.Chromium.LaunchAsync();

        // Closed when the test run ends, not after any one spec. The run is
        // over by then, so a failure here has nobody to report to, and the
        // browser closes with the test process anyway.
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                browser.CloseAsync().GetAwaiter().GetResult();
                playwright.Dispose();
            }
            catch (Exception) { }
        };
        return browser;
    }
}
```

### acceptance.Dsl/Core/SpecContext.cs

The DSL is organised by **business domain**, not by who is acting: specs say `Sut.Todos.Add(title: "Buy milk")`, and later perhaps `Sut.Lists.Create(...)` or `Api.Accounts.Register(...)`. People are data, aliased like everything else, not objects. Each domain's DSL mirrors that domain's drivers, so no single DSL class grows to hold every domain's vocabulary.

Some state belongs to the spec, not to a domain: its aliases, and the outcome of its last action. Every domain's DSL shares this one context. It also records whether the DSL using it is pinned to a channel, which the next few sections explain. `ForPinnedChannel` makes the context for a pinned DSL. It shares the spec's aliases, so a todo arranged through `Api.` has the same name when `Sut.` looks for it, but it records its own last result, so an arrangement never becomes the outcome a spec confirms.

```csharp
using acceptance.Core.Drivers;

namespace acceptance.Core.Dsl;

internal class SpecContext
{
    public SpecContext() : this(new Alias(), pinnedChannel: null) { }

    private SpecContext(Alias alias, string? pinnedChannel)
    {
        Alias = alias;
        PinnedChannel = pinnedChannel;
    }

    public Alias Alias { get; }
    public string? PinnedChannel { get; }
    public bool IsPinnedChannel => PinnedChannel is not null;
    public DriverResult? LastResult { get; set; }

    public SpecContext ForPinnedChannel(string channel) =>
        new(Alias, channel);
}
```

### Two roots: `Sut.` and `Api.`

Most specs have two parts: getting the system into the state the spec starts from, and the behaviour the spec is about. Completing a todo needs a todo to exist first. Adding it through the channel under test works, but in the browser it's slow, and it means a broken add form fails every spec that needs a todo, not just the specs about adding.

So specs reach the system through two roots, named for their channel:

- **`Sut.`** is the channel under test: the API or the browser, whichever this run uses. Specs act and check through it: `Sut.Todos.Complete(title: "Buy milk")`.
- **`Api.`** is pinned to the API on every run. Specs arrange their starting state through it: `Api.Todos.Add(title: "Buy milk")`.

`Api.` offers only actions that must succeed, never `AttemptTo...`, because arranging isn't what the spec is testing. If an arrangement fails, it throws `ArrangementFailedException` instead of failing an assertion, so the report says the spec never reached the behaviour it checks. `Api.` offers a `Confirm...` only for an outcome that users of the channel under test can't see.

Each domain has one DSL class, and specs see it only through two interfaces, one per root. A method reaches a spec only if an interface lists it, so what specs can say through each root is a decision you make, not an accident of what the class happens to contain.

### acceptance.Dsl/Core/ArrangementFailedException.cs

A failed arrangement. It isn't an xUnit assertion failure, so the report names it, with a message starting "An arrangement through Api failed", rather than reading as if the behaviour under test had failed.

```csharp
namespace acceptance.Core.Dsl;

public sealed class ArrangementFailedException(string message) : Exception(message);
```

### acceptance.Dsl/Core/InvalidSpecException.cs

A spec can fail for three reasons, and each has its own signal. An assertion failure means the system misbehaved. `ArrangementFailedException` means the spec never reached the behaviour it checks. `InvalidSpecException` means the spec itself is wrong, such as a word the DSL doesn't know, and nothing was sent to the system.

```csharp
namespace acceptance.Core.Dsl;

public sealed class InvalidSpecException(string problem) : Exception($"The spec is wrong: {problem}");
```

### acceptance.Dsl/Core/ISutDsl.cs

What every domain's DSL says through `Sut.`. Each domain's `Sut` interface extends it, so `Sut.Todos.ConfirmErrorIsShown(...)` works without the todo DSL declaring it. `Api.` doesn't offer it: an arrangement is never expected to fail.

```csharp
namespace acceptance.Core.Dsl;

public interface ISutDsl
{
    Task ConfirmErrorIsShown(string message);
}
```

### acceptance.Dsl/Core/DslBase.cs

What every domain's DSL has in common. Each action comes in two forms: `Add` must succeed and fails the test on that line if it doesn't, while `AttemptToAdd` just tries and records the outcome, so the next line can check that the rejection was the right one. `ConfirmErrorIsShown` checks that outcome, whichever domain the action was in. Confirmations are always lines of their own.

`ConfirmLastActionSucceeded` is where a must-succeed action is judged. Through `Sut.` a failure fails the spec; through a pinned channel it throws `ArrangementFailedException`. `Require` turns an optional capability the channel lacks into a message saying how to fix the spec, which differs depending on whether the spec reached it through `Sut.` or a pinned root.

`DslBase` and every DSL class are `internal`. Specs only ever see them through the public interfaces.

```csharp
using acceptance.Core.Drivers;

namespace acceptance.Core.Dsl;

internal abstract class DslBase : ISutDsl
{
    private readonly SpecContext _context;

    protected DslBase(SpecContext context) => _context = context;

    protected Alias Alias => _context.Alias;

    protected void Record(DriverResult result) => _context.LastResult = result;

    protected void ConfirmLastActionSucceeded(string because)
    {
        var result = _context.LastResult
            ?? throw new InvalidOperationException("No action has been recorded to confirm.");
        if (!result.IsFailed) return;

        var failure = $"{because}. The system said: {result.Error}";
        if (_context.IsPinnedChannel)
            throw new ArrangementFailedException($"An arrangement through {_context.PinnedChannel} failed: {failure}");
        Assert.Fail(failure);
    }

    protected T Require<T>(T? capability, string description) where T : class =>
        capability ?? throw new InvalidOperationException(_context.IsPinnedChannel
            ? $"This spec uses {description} through {_context.PinnedChannel}, which does not support it. " +
              "Add it to that channel's drivers, or reach it another way."
            : $"This spec uses {description}, which this channel does not support. " +
              "Limit it to the channels that do, e.g. [Fact, Channels(ChannelType.Ui)].");

    public Task ConfirmErrorIsShown(string message)
    {
        Assert.NotNull(_context.LastResult);
        Assert.True(_context.LastResult.IsFailed, "Expected the last action to fail, but it succeeded.");
        Assert.Equal(message, _context.LastResult.Error);
        return Task.CompletedTask;
    }
}
```

### acceptance.Dsl/Core/Vocabulary.cs

Translates the words specs use into the values the drivers take. Specs speak in domain language, such as `priority: "high"`, and the system has its own representation, which specs never see. Translating and checking are one step: a word the vocabulary doesn't know throws `InvalidSpecException`, listing the words it does know, so every DSL method that takes a domain word gives the same kind of message. Words are added through an `init` indexer, so a vocabulary can't change once it's built, and a word can't be given two meanings. Words must match exactly, which keeps specs consistent. Step 9 uses one.

```csharp
namespace acceptance.Core.Dsl;

internal sealed class Vocabulary<T>(string meaning)
{
    private readonly OrderedDictionary<string, T> _words = new(StringComparer.Ordinal);

    public T this[string word]
    {
        init => _words.Add(word, value);
    }

    public T Translate(string word) =>
        _words.TryGetValue(word, out var value)
            ? value
            : throw new InvalidSpecException(
                $"'{word}' is not a recognised {meaning}. Use one of: {string.Join(", ", _words.Keys)}.");
}
```

### acceptance.Dsl/Core/Wiring/Sut.cs

The root for the channel under test. It holds the channel and the spec's context, and each domain adds a property to it in its own part, the same way it adds its drivers to the channels. Its constructor is `internal`, so only `AcceptanceTestBase` builds it.

```csharp
using acceptance.Core.Drivers;

namespace acceptance.Core.Dsl;

public partial class Sut
{
    private readonly IChannel _channel;
    private readonly SpecContext _context;

    internal Sut(IChannel channel, SpecContext context)
    {
        _channel = channel;
        _context = context;
    }
}
```

### acceptance.Dsl/Core/Wiring/Api.cs

The root pinned to the API, shaped exactly like `Sut`. Each root is its own type, so `Api.Todos` and `Sut.Todos` can return different interfaces.

```csharp
using acceptance.Core.Drivers;

namespace acceptance.Core.Dsl;

public partial class Api
{
    private readonly IChannel _channel;
    private readonly SpecContext _context;

    internal Api(IChannel channel, SpecContext context)
    {
        _channel = channel;
        _context = context;
    }
}
```

### acceptance.Dsl/Core/Wiring/AcceptanceTestBase.cs

Every spec class inherits from this. It picks the channel for this run, which opens and closes what it drives, holds the spec's shared context, and gives specs the two roots. It knows nothing about any domain: the domains plug into `Sut` and `Api`, not into this class.

The pinned API channel is opened only when a spec first uses `Api.`. When the run is already on the API channel, `Api.` reuses it rather than opening a second one, and `DisposeAsync` closes each channel once.

It also reads how long the UI channel waits for the page, from `ACCEPTANCE_UI_TIMEOUT_SECONDS` (5 seconds by default), so a slow machine is fixed in one place rather than in the drivers.

```csharp
using System.Globalization;
using acceptance.Core.Drivers;

namespace acceptance.Core.Dsl;

public abstract class AcceptanceTestBase : IAsyncLifetime
{
    private static readonly string BaseUrl =
        Environment.GetEnvironmentVariable("ACCEPTANCE_BASE_URL") ?? "http://localhost:4200";

    private IChannel? _channel;
    private IChannel Channel => _channel ?? throw new InvalidOperationException("The channel isn't open yet.");
    private SpecContext Context { get; } = new();

    protected Sut Sut => field ??= new Sut(Channel, Context);

    private IChannel? _pinnedApiChannel;
    private IChannel PinnedApiChannel =>
        _pinnedApiChannel ??= Channel as ApiChannel ?? ApiChannel.Open(BaseUrl);

    protected Api Api => field ??= new Api(PinnedApiChannel, Context);

    public async ValueTask InitializeAsync()
    {
        _channel = AcceptanceChannel.Current switch
        {
            ChannelType.Api => ApiChannel.Open(BaseUrl),
            ChannelType.Ui => await UiChannel.OpenAsync(BaseUrl, UiTimeout),
            var other => throw new InvalidOperationException($"No channel set up for {other}.")
        };
    }

    private static TimeSpan UiTimeout
    {
        get
        {
            const string variable = "ACCEPTANCE_UI_TIMEOUT_SECONDS";
            var value = Environment.GetEnvironmentVariable(variable)?.Trim();
            if (string.IsNullOrEmpty(value)) return TimeSpan.FromSeconds(5);

            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0
                ? TimeSpan.FromSeconds(seconds)
                : throw new InvalidOperationException($"{variable} must be a number of seconds, not '{value}'.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_pinnedApiChannel is not null && !ReferenceEquals(_pinnedApiChannel, _channel))
            await _pinnedApiChannel.DisposeAsync();
        if (_channel is not null) await _channel.DisposeAsync();
    }
}
```

### acceptance.Specs/Core/Wiring/Parallelization.cs

xUnit runs spec classes in parallel, but by default runs the specs inside one class one at a time. This turns that off, so every spec runs alongside every other, and a spec that quietly depends on another one fails straight away. It's an assembly attribute, so it has to live in the specs' project; it sits in `Core/Wiring/` so the harness agent owns it, like the rest of the wiring.

```csharp
// xUnit's default runs each class's specs one at a time, which would hide a
// spec that depends on another spec. How many run at once is set per channel
// in scripts/run-acceptance-tests.ps1.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.All)]
```

### acceptance.Drivers/Todos/ITodoDriver.cs

The required todo capability: every channel implements it. The domain is in the type name, so method names don't repeat it: `ITodoDriver.Add`, not `AddTodo`.

Actions return a `DriverResult`; observations return what the driver sees, and the DSL decides whether that passes. Waiting for the system belongs here, in the drivers. Specs and the DSL never mention timing, and a query on a channel that updates asynchronously waits for a yes before answering no. `WAITING.md` has the reasoning, including what changes if the system ever becomes eventually consistent.

```csharp
using acceptance.Core.Drivers;

namespace acceptance.Todos.Drivers;

internal interface ITodoDriver
{
    Task<DriverResult> Add(string title);
    Task<DriverResult> Complete(string title);

    // Channels that update asynchronously wait for a yes before answering no.
    Task<bool> IsShown(string title);
    Task<bool> IsComplete(string title);
}
```

### acceptance.Drivers/Todos/ITodoEntryDriver.cs

An optional capability. Only the UI channel supports it. It's named for what the user is doing, not for the control they do it with.

```csharp
namespace acceptance.Todos.Drivers;

internal interface ITodoEntryDriver
{
    Task TypeTitle(string title);
    Task<bool> IsTitleTooLongWarningShown();
}
```

### acceptance.Drivers/Todos/ApiTodoDriver.cs

The class at the top, `ApiTodoContract`, is the API contract for todos, on top of the clauses in `ApiContract` that every route shares. You've just designed the endpoints; the agent will build them. It works for the agent and for the driver at once. The agent reads the routes, the JSON fields and the doc comments. The driver reaches the API only through the same classes, so a route or field the driver uses is in the contract by construction.

The doc comments follow one template. Each member gets a one-line `<summary>`, and behaviour a type can't express goes in `<remarks>`, one `<para>` per clause, each starting with "Must". Read-your-writes is such a clause. It's enforced because the driver's queries check once: if the API ever broke it, a spec would fail rather than wait it out.

The driver checks exactly what the contract claims. A success is any 2xx, because no spec depends on `201` rather than `200`. Only adding a todo can be rejected, and only with a 400 `application/problem+json` body carrying `errors`. Anything else, such as a 500 whose body happens to say "A title is required", breaks the contract rather than passing as a rejection. An action reports a broken contract as a failed `DriverResult`, so the DSL still decides the verdict, and a broken arrangement through `Api.` is still reported as one. Two helpers do that for every action: `Send` for an action that is one request, and `SendAbout` for one that finds a todo first and then sends a request about it. Each action only names its request. A query can only answer yes or no, so it lets the exception through.

`NewTodo` is a request, so it's a record the driver writes. The response types are `ContractObject`s the driver reads. None of them is shared with the app: if the app compiled against them, a rename on both sides would change the wire format and every spec would still pass.

```csharp
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using acceptance.Core.Drivers;

namespace acceptance.Todos.Drivers;

/// <summary>
/// The HTTP interface the API must expose for todos, on top of what
/// <see cref="ApiContract"/> asks of every route.
/// </summary>
/// <remarks>
/// <para>Must let a read see a write as soon as the write's response arrives
/// (read-your-writes), so queries check once.</para>
/// </remarks>
internal static class ApiTodoContract
{
    /// <summary>
    /// GET: 2xx with an array of <see cref="Todo"/>.
    /// POST a <see cref="NewTodo"/>: 2xx, or 400 with an <see cref="ApiContract.Rejection"/>.
    /// </summary>
    public const string Todos = "/api/todos";

    /// <summary>POST with no body: 2xx.</summary>
    public static string Complete(int id) => $"/api/todos/{id}/complete";

    public sealed record NewTodo
    {
        public required string Title { get; init; }
    }

    public sealed class Todo(JsonObject json) : ContractObject(json, "a todo")
    {
        public int Id => Value<int>("id");
        public string Title => Value<string>("title");
        public bool Completed => Value<bool>("completed");
    }
}

internal class ApiTodoDriver(HttpClient http) : ITodoDriver
{
    public Task<DriverResult> Add(string title) =>
        Send(() => http.PostAsJsonAsync(ApiTodoContract.Todos, new ApiTodoContract.NewTodo { Title = title }),
            canBeRejected: true);

    public Task<DriverResult> Complete(string title) =>
        SendAbout(title, todo => http.PostAsync(ApiTodoContract.Complete(todo.Id), null));

    public async Task<bool> IsShown(string title) =>
        await Find(title) is not null;

    public async Task<bool> IsComplete(string title) =>
        (await Find(title))?.Completed == true;

    private static Task<DriverResult> Send(
        Func<Task<HttpResponseMessage>> request, bool canBeRejected = false) =>
        DriverResult.TryCatchAsync<ContractViolationException>(
            async () => await (await request()).Outcome(canBeRejected));

    private Task<DriverResult> SendAbout(
        string title, Func<ApiTodoContract.Todo, Task<HttpResponseMessage>> request) =>
        DriverResult.TryCatchAsync<ContractViolationException>(async () =>
            await Find(title) is { } todo
                ? await (await request(todo)).Outcome()
                : DriverResult.Fail($"No todo titled '{title}'"));

    private async Task<ApiTodoContract.Todo?> Find(string title)
    {
        var response = await http.GetAsync(ApiTodoContract.Todos);
        if (!response.IsSuccessStatusCode)
            throw await response.Unexpected();

        return ContractObject.ParseArray(
                await response.Content.ReadAsStringAsync(), json => new ApiTodoContract.Todo(json))
            .FirstOrDefault(todo => todo.Title == title);
    }
}
```

### acceptance.Drivers/Todos/UiTodoDriver.cs

`UiTodoContract` is the UI contract for todos: the page, and the `data-testid` and data attributes Angular must expose, on top of what `UiContract` asks of every page. Nothing here depends on CSS classes or layout, so the agent can restyle freely. Angular can't use these constants, and shouldn't: the agent reads them, and the driver uses nothing else.

Each clause is something the driver or a spec enforces. `add-todo` must stay enabled, because Playwright waits for a disabled button until it times out. A new todo must appear without a reload, because the driver waits for it on the same page. The todo's title must match exactly, because the locator does. `data-completed` is only promised to be `"true"` once a todo is complete, because nothing checks the `"false"` case yet. When a spec does, the clause grows with it.

It's the UI channel's one todo driver, implementing both capabilities. Everything in it is about todos: finding one by its title, and which page and controls to use. The waiting and the outcomes come from `UiContract`. `FillAsync` fires an `input` event, which is what the title input listens to, so there's no need to type character by character.

```csharp
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using acceptance.Core.Drivers;

namespace acceptance.Todos.Drivers;

/// <summary>
/// The <c>data-testid</c> attributes and data attributes the UI must expose
/// for todos, on top of what <see cref="UiContract"/> asks of every page.
/// </summary>
internal static class UiTodoContract
{
    /// <summary>The page that shows the todos and adds new ones.</summary>
    public const string Page = "/";

    /// <summary>Text input for a new todo's title.</summary>
    /// <remarks><para>Must react to each input event, not only to submitting.</para></remarks>
    public const string NewTodoTitle = "new-todo-title";

    /// <summary>Button that submits the new todo.</summary>
    /// <remarks>
    /// <para>Must show the new todo without a reload.</para>
    /// <para>Must stay enabled: a rejected todo shows <see cref="UiContract.ErrorMessage"/> instead.</para>
    /// </remarks>
    public const string AddTodo = "add-todo";

    /// <summary>Shown while the title being typed is too long, before the todo is submitted.</summary>
    public const string TitleTooLongWarning = "title-too-long-warning";

    /// <summary>One per todo.</summary>
    public const string TodoItem = "todo-item";

    /// <summary>Inside a <see cref="TodoItem"/>, holding exactly the todo's title.</summary>
    public const string TodoTitle = "todo-title";

    /// <summary>Control inside a <see cref="TodoItem"/> that marks it complete.</summary>
    /// <remarks><para>Must show the todo as complete without a reload.</para></remarks>
    public const string CompleteTodo = "complete-todo";

    /// <summary>On a <see cref="TodoItem"/> once the todo is complete.</summary>
    public const string Completed = "[data-completed='true']";
}

internal class UiTodoDriver(IPage page) : ITodoDriver, ITodoEntryDriver
{
    public async Task<DriverResult> Add(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        await page.GetByTestId(UiTodoContract.NewTodoTitle).FillAsync(title);
        await page.GetByTestId(UiTodoContract.AddTodo).ClickAsync();
        return await page.OutcomeOfShowing(LocateTodo(title));
    }

    public async Task<DriverResult> Complete(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        await LocateTodo(title).GetByTestId(UiTodoContract.CompleteTodo).ClickAsync();
        return await page.OutcomeOfShowing(LocateCompletedTodo(title));
    }

    public async Task<bool> IsShown(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        return await LocateTodo(title).Eventually();
    }

    public async Task<bool> IsComplete(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        return await LocateCompletedTodo(title).Eventually();
    }

    // FillAsync fires an input event, which is what the title input listens to.
    public async Task TypeTitle(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        await page.GetByTestId(UiTodoContract.NewTodoTitle).FillAsync(title);
    }

    public Task<bool> IsTitleTooLongWarningShown() =>
        page.GetByTestId(UiTodoContract.TitleTooLongWarning).Eventually();

    private ILocator LocateTodo(string title) =>
        page.GetByTestId(UiTodoContract.TodoItem).Filter(new()
        {
            Has = page
                    .GetByTestId(UiTodoContract.TodoTitle)
                    .Filter(new()
                    {
                        HasTextRegex = new Regex($"^{Regex.Escape(title)}$")
                    })
        });

    private ILocator LocateCompletedTodo(string title) =>
        LocateTodo(title).And(page.Locator(UiTodoContract.Completed));
}
```

### acceptance.Drivers/Todos/Wiring/IChannel.Todos.cs

The todo domain's part of `IChannel`. A required capability has no default. An optional one defaults to `null`, meaning "not supported", so a channel only names what it can do. The file lives in `Todos/Wiring/`, but its namespace is `acceptance.Core.Drivers`, the same as `Core/Wiring/IChannel.cs`.

```csharp
using acceptance.Todos.Drivers;

// Part of IChannel (see Core/Wiring/IChannel.cs), so it shares that namespace.
namespace acceptance.Core.Drivers;

internal partial interface IChannel
{
    ITodoDriver Todos { get; }
    ITodoEntryDriver? TodoEntry => null;
}
```

### acceptance.Drivers/Todos/Wiring/ApiChannel.Todos.cs

How the API channel provides the todo domain. It doesn't mention `TodoEntry`, so the API channel doesn't support it.

```csharp
using acceptance.Todos.Drivers;

// Part of ApiChannel (see Core/Wiring/ApiChannel.cs), so it shares that namespace.
namespace acceptance.Core.Drivers;

internal partial class ApiChannel
{
    public ITodoDriver Todos { get; } = new ApiTodoDriver(http);
}
```

### acceptance.Drivers/Todos/Wiring/UiChannel.Todos.cs

How the UI channel provides the todo domain. It builds one `UiTodoDriver` and hands it out once per capability, including the optional entry capability.

```csharp
using acceptance.Todos.Drivers;

// Part of UiChannel (see Core/Wiring/UiChannel.cs), so it shares that namespace.
namespace acceptance.Core.Drivers;

internal partial class UiChannel
{
    private readonly UiTodoDriver _todos = new(page);

    public ITodoDriver Todos => _todos;
    public ITodoEntryDriver? TodoEntry => _todos;
}
```

### acceptance.Dsl/Todos/ITodosSutDsl.cs

What specs can say about todos through `Sut.`: every action in both its forms, the confirmations, and the UI-only live feedback. Specs reach it as `Sut.Todos`, so method names don't repeat the word.

```csharp
using acceptance.Core.Dsl;

namespace acceptance.Todos.Dsl;

public interface ITodosSutDsl : ISutDsl
{
    Task AttemptToAdd(string title);
    Task AttemptToAddWithTitleOfLength(int length);
    Task Add(string title);

    Task AttemptToComplete(string title);
    Task Complete(string title);

    Task ConfirmShown(string title);
    Task ConfirmComplete(string title);

    Task TypeTitleOfLength(int length);
    Task ConfirmWarnedTitleIsTooLong();
}
```

### acceptance.Dsl/Todos/ITodosApiDsl.cs

What specs can arrange through `Api.`: must-succeed actions only. `AddCompleted` exists only here. No spec is about adding a completed todo, but plenty of specs will need one to start from.

```csharp
namespace acceptance.Todos.Dsl;

public interface ITodosApiDsl
{
    Task Add(string title);
    Task Complete(string title);

    Task AddCompleted(string title);
}
```

### acceptance.Dsl/Todos/TodosDsl.cs

The todo vocabulary, behind both interfaces. The DSL takes the whole channel and reaches each capability through it. Its constructor is private, so the only way to build one is `ForSut` or `ForApi`, and each hands back only the interface for its root. `ForApi` gives it a pinned context, which is what makes a failed arrangement throw `ArrangementFailedException`.

Aliasing happens here, and only here: every method that passes a name to a driver goes through `Alias`. A method that forgets still passes until two parallel runs collide, so check every new DSL method for it.

```csharp
using acceptance.Core.Dsl;
using acceptance.Core.Drivers;
using acceptance.Todos.Drivers;

namespace acceptance.Todos.Dsl;

internal class TodosDsl : DslBase, ITodosSutDsl, ITodosApiDsl
{
    private readonly IChannel _channel;

    private TodosDsl(IChannel channel, SpecContext context) : base(context) => _channel = channel;

    public static ITodosSutDsl ForSut(IChannel channel, SpecContext context) =>
        new TodosDsl(channel, context);

    public static ITodosApiDsl ForApi(IChannel channel, SpecContext context) =>
        new TodosDsl(channel, context.ForPinnedChannel(nameof(Api)));

    private ITodoDriver Todos => _channel.Todos;
    private ITodoEntryDriver Entry =>
        Require(_channel.TodoEntry, "live feedback while entering a todo");

    public async Task AttemptToAdd(string title) =>
        Record(await Todos.Add(Alias.For(title)));

    public async Task AttemptToAddWithTitleOfLength(int length) =>
        Record(await Todos.Add(Alias.OfLength(length)));

    public async Task Add(string title)
    {
        await AttemptToAdd(title);
        ConfirmLastActionSucceeded($"Could not add todo '{title}'");
    }

    public async Task AttemptToComplete(string title) =>
        Record(await Todos.Complete(Alias.For(title)));

    public async Task Complete(string title)
    {
        await AttemptToComplete(title);
        ConfirmLastActionSucceeded($"Could not complete todo '{title}'");
    }

    public async Task ConfirmShown(string title) =>
        Assert.True(await Todos.IsShown(Alias.For(title)),
            $"Expected todo '{title}' to be shown");

    public async Task ConfirmComplete(string title) =>
        Assert.True(await Todos.IsComplete(Alias.For(title)),
            $"Expected todo '{title}' to be complete");

    public Task TypeTitleOfLength(int length) =>
        Entry.TypeTitle(Alias.OfLength(length));

    public async Task ConfirmWarnedTitleIsTooLong() =>
        Assert.True(await Entry.IsTitleTooLongWarningShown(),
            "Expected a warning that the title is too long");

    public async Task AddCompleted(string title)
    {
        await Add(title);
        await Complete(title);
    }
}
```

### acceptance.Dsl/Todos/Wiring/Sut.Todos.cs

The todo domain's part of `Sut`: the `Todos` property specs act and check through. It lives in `Wiring/` because, like the channel parts in the drivers, it connects this layer to the one above: here, the todo DSL to the specs.

```csharp
using acceptance.Todos.Dsl;

// Part of Sut (see Core/Wiring/Sut.cs), so it shares that namespace.
namespace acceptance.Core.Dsl;

public partial class Sut
{
    public ITodosSutDsl Todos => field ??= TodosDsl.ForSut(_channel, _context);
}
```

### acceptance.Dsl/Todos/Wiring/Api.Todos.cs

The todo domain's part of `Api`. A new domain adds one file like this and one like `Sut.Todos.cs`, in its own folder, and nothing in `Core/` changes.

```csharp
using acceptance.Todos.Dsl;

// Part of Api (see Core/Wiring/Api.cs), so it shares that namespace.
namespace acceptance.Core.Dsl;

public partial class Api
{
    public ITodosApiDsl Todos => field ??= TodosDsl.ForApi(_channel, _context);
}
```

### The analyzer

C# already catches most mistakes in a call: an unknown argument name, too many arguments or a missing required one won't compile. Two holes remain, and `acceptance.Analyzers` closes both, as build errors:

- **ACC001: specs name every argument they pass to the DSL.** If a parameter is ever added to a DSL method, an existing positional call can bind its value to the wrong parameter, and the spec quietly changes meaning while still compiling. With named arguments, a new parameter can go anywhere, and every value in a spec is labelled: `Sut.Todos.Add(title: "Buy milk")`. The rule has no exceptions, so any unnamed argument is visibly a mistake. Only calls from outside the DSL are checked; the DSL's calls to itself are harness code.
- **ACC002: DSL defaults belong on the interface.** C# takes a parameter's default from the type the call goes through, and specs call through the DSL interfaces, so a default declared only on the class would be ignored by specs.

Both rules are marked as not configurable, so `#pragma` and `.editorconfig` can't switch them off. This is the C# answer to Farley's `"name: value"` string parameters: the compiler and the analyzer do the checking those strings do at runtime, and earlier.

### acceptance.Analyzers/Todo.Acceptance.Analyzers.csproj

Replace the template's project file with this. `EnforceExtendedAnalyzerRules` turns on Roslyn's extra checks for code that runs inside the compiler. The two `AnalyzerReleases` files list the rules the analyzer declares, which Roslyn's own analyzers expect of any project that declares some.

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
    <EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.14.0" PrivateAssets="all" />
  </ItemGroup>

  <ItemGroup>
    <AdditionalFiles Include="AnalyzerReleases.Shipped.md" />
    <AdditionalFiles Include="AnalyzerReleases.Unshipped.md" />
  </ItemGroup>

</Project>
```

### acceptance.Analyzers/AnalyzerReleases.Shipped.md

```markdown
; Shipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md
```

### acceptance.Analyzers/AnalyzerReleases.Unshipped.md

```markdown
; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
ACC001 | Acceptance | Error | DslAnalyzer
ACC002 | Acceptance | Error | DslAnalyzer
```

### acceptance.Analyzers/DslAnalyzer.cs

A Roslyn analyzer. It treats any namespace whose last part is `Dsl` as the DSL, so a new domain's DSL is covered without changing this file.

```csharp
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace acceptance.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DslAnalyzer : DiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor UnnamedArgument = new(
        id: "ACC001",
        title: "Specs name every argument they pass to the DSL",
        messageFormat: "Name this argument to '{0}': specs pass every DSL argument by name, so an unnamed argument is always a mistake",
        category: "Acceptance",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Every value in a spec is labelled, and a parameter added anywhere in a DSL method can't silently change what an existing spec means.",
        customTags: WellKnownDiagnosticTags.NotConfigurable);

    public static readonly DiagnosticDescriptor DefaultOnImplementation = new(
        id: "ACC002",
        title: "DSL defaults belong on the interface",
        messageFormat: "Move the default for '{0}' to the DSL interface: specs call through the interface, so C# ignores a default declared here",
        category: "Acceptance",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "C# takes a default from the type a call is made through. Specs call the DSL through its interfaces, so a default on the class would be ignored by specs and used only by the DSL itself.",
        customTags: WellKnownDiagnosticTags.NotConfigurable);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(UnnamedArgument, DefaultOnImplementation);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(CheckArgumentsAreNamed, SyntaxKind.InvocationExpression);
        context.RegisterSymbolAction(CheckNoDefaultsOnImplementation, SymbolKind.Method);
    }

    private static void CheckArgumentsAreNamed(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol
            is not IMethodSymbol method) return;
        if (!IsInDslNamespace(method.ContainingType)) return;
        if (SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, context.Compilation.Assembly)) return;

        foreach (var argument in invocation.ArgumentList.Arguments.Where(a => a.NameColon is null))
            context.ReportDiagnostic(Diagnostic.Create(UnnamedArgument, argument.GetLocation(), method.Name));
    }

    private static void CheckNoDefaultsOnImplementation(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;
        var type = method.ContainingType;
        if (type.TypeKind == TypeKind.Interface || !IsInDslNamespace(type)) return;

        var implementsDsl = type.AllInterfaces
            .Where(IsInDslNamespace)
            .SelectMany(dsl => dsl.GetMembers())
            .Any(member => SymbolEqualityComparer.Default.Equals(
                type.FindImplementationForInterfaceMember(member), method));
        if (!implementsDsl) return;

        foreach (var parameter in method.Parameters.Where(p => p.HasExplicitDefaultValue))
            context.ReportDiagnostic(Diagnostic.Create(
                DefaultOnImplementation, parameter.Locations.FirstOrDefault(), parameter.Name));
    }

    private static bool IsInDslNamespace(INamedTypeSymbol type) =>
        type.ContainingNamespace is { IsGlobalNamespace: false, Name: "Dsl" };
}
```

### The DSL's unit tests

The specs exercise the DSL every time they pass, but only its happy paths. The code for when something goes wrong, such as an arrangement that fails or a channel that lacks a capability, never runs in a passing suite, so a mistake there would only show on the day you need its message to be right. `acceptance.Dsl.UnitTests` tests that code directly. The drivers and the wiring have no unit tests: they only mean something against a running system, so the acceptance suite is their test. The one exception is `ContractObject`, whose job is to fail when the system breaks a contract, which a passing suite never shows.

### acceptance.Dsl.UnitTests/Todo.Acceptance.Dsl.UnitTests.csproj

Replace the template's project file with this. It doesn't run the analyzer, which checks how specs call the DSL; these tests call the DSL's internals directly.

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
    <OutputType>Exe</OutputType>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="coverlet.collector" Version="6.0.4" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
    <PackageReference Include="xunit.v3.mtp-off" Version="4.0.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="4.0.0" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="../acceptance.Dsl/Todo.Acceptance.Dsl.csproj" />
  </ItemGroup>

  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>

</Project>
```

### acceptance.Dsl.UnitTests/Core/AliasTests.cs

What makes specs safe to run in parallel: a name means the same within a spec and something different in every other.

```csharp
namespace acceptance.Core.Dsl.UnitTests;

public class AliasTests
{
    [Fact]
    public void TheSameNameGivesTheSameAliasWithinASpec()
    {
        var alias = new Alias();

        Assert.Equal(alias.For("Buy milk"), alias.For("Buy milk"));
    }

    [Fact]
    public void TheSameNameGivesADifferentAliasInEachSpec()
    {
        Assert.NotEqual(new Alias().For("Buy milk"), new Alias().For("Buy milk"));
    }

    [Fact]
    public void AnAliasStartsWithTheNameItStandsFor()
    {
        Assert.StartsWith("Buy milk_", new Alias().For("Buy milk"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ABlankNameIsLeftUnchanged(string name)
    {
        Assert.Equal(name, new Alias().For(name));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(256)]
    public void AnAliasOfLengthIsExactlyThatLong(int length)
    {
        Assert.Equal(length, new Alias().OfLength(length).Length);
    }

    [Fact]
    public void AnAliasOfLengthMustHaveRoomForTheSuffix()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Alias().OfLength(7));
    }
}
```

### acceptance.Dsl.UnitTests/Core/DslBaseTests.cs

The failure paths: which kind of failure each mistake turns into, and what its message says. `TestDsl` is a minimal DSL that exposes `DslBase`'s protected methods to the tests.

```csharp
using acceptance.Core.Drivers;
using Xunit.Sdk;

namespace acceptance.Core.Dsl.UnitTests;

public class DslBaseTests
{
    private readonly SpecContext _context = new();

    private TestDsl Sut => new(_context);
    private TestDsl Api => new(_context.ForPinnedChannel("Api"));

    [Fact]
    public void ASuccessfulActionIsConfirmed()
    {
        var dsl = Sut;
        dsl.RecordResult(DriverResult.Okay);

        dsl.ConfirmSucceeded();
    }

    [Fact]
    public void AFailedActionOnTheChannelUnderTestFailsTheSpec()
    {
        var dsl = Sut;
        dsl.RecordResult(DriverResult.Fail("A title is required"));

        var failure = Assert.ThrowsAny<Exception>(dsl.ConfirmSucceeded);

        Assert.IsAssignableFrom<IAssertionException>(failure);
        Assert.Contains("The system said: A title is required", failure.Message);
    }

    [Fact]
    public void AFailedActionOnThePinnedChannelIsAnArrangementFailure()
    {
        var dsl = Api;
        dsl.RecordResult(DriverResult.Fail("A title is required"));

        var failure = Assert.Throws<ArrangementFailedException>(dsl.ConfirmSucceeded);

        Assert.Contains("through Api", failure.Message);
        Assert.Contains("The system said: A title is required", failure.Message);
    }

    [Fact]
    public void ConfirmingWithNoActionRecordedIsAHarnessError()
    {
        Assert.Throws<InvalidOperationException>(Sut.ConfirmSucceeded);
    }

    [Fact]
    public void ACapabilityTheChannelHasIsReturned()
    {
        var capability = new object();

        Assert.Same(capability, Sut.RequireCapability(capability));
    }

    [Fact]
    public void ACapabilityTheChannelUnderTestLacksSuggestsLimitingTheSpecsChannels()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => Sut.RequireCapability(null));

        Assert.Contains("live feedback", failure.Message);
        Assert.Contains("[Fact, Channels(", failure.Message);
    }

    [Fact]
    public void ACapabilityThePinnedChannelLacksSuggestsAddingItToItsDrivers()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => Api.RequireCapability(null));

        Assert.Contains("live feedback through Api", failure.Message);
        Assert.Contains("drivers", failure.Message);
    }

    [Fact]
    public async Task AnErrorIsConfirmedWhenTheLastActionFailedWithIt()
    {
        var dsl = Sut;
        dsl.RecordResult(DriverResult.Fail("A title is required"));

        await dsl.ConfirmErrorIsShown("A title is required");
    }

    [Fact]
    public async Task AnErrorIsNotConfirmedWhenTheLastActionSucceeded()
    {
        var dsl = Sut;
        dsl.RecordResult(DriverResult.Okay);

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => dsl.ConfirmErrorIsShown("A title is required"));

        Assert.IsAssignableFrom<IAssertionException>(failure);
        Assert.Contains("Expected the last action to fail, but it succeeded.", failure.Message);
    }

    [Fact]
    public async Task AnErrorIsNotConfirmedWhenTheSystemSaidSomethingElse()
    {
        var dsl = Sut;
        dsl.RecordResult(DriverResult.Fail("The title is too long"));

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => dsl.ConfirmErrorIsShown("A title is required"));

        Assert.IsAssignableFrom<IAssertionException>(failure);
    }

    private sealed class TestDsl(SpecContext context) : DslBase(context)
    {
        public void RecordResult(DriverResult result) => Record(result);

        public void ConfirmSucceeded() => ConfirmLastActionSucceeded("Could not add todo 'Buy milk'");

        public object RequireCapability(object? capability) => Require(capability, "live feedback");
    }
}
```

### acceptance.Dsl.UnitTests/Core/VocabularyTests.cs

A known word is translated; an unknown one is a mistake in the spec, with a message that says how to fix it.

```csharp
namespace acceptance.Core.Dsl.UnitTests;

public class VocabularyTests
{
    private enum Priority { Low, Normal, High }

    private static readonly Vocabulary<Priority> Priorities = new("priority")
    {
        ["low"] = Priority.Low,
        ["normal"] = Priority.Normal,
        ["high"] = Priority.High,
    };

    [Fact]
    public void AKnownWordIsTranslated()
    {
        Assert.Equal(Priority.High, Priorities.Translate("high"));
    }

    [Fact]
    public void AnUnknownWordIsAMistakeInTheSpec()
    {
        var mistake = Assert.Throws<InvalidSpecException>(() => Priorities.Translate("hihg"));

        Assert.Equal(
            "The spec is wrong: 'hihg' is not a recognised priority. Use one of: low, normal, high.",
            mistake.Message);
    }

    [Fact]
    public void WordsMustMatchExactly()
    {
        Assert.Throws<InvalidSpecException>(() => Priorities.Translate("High"));
    }

    [Fact]
    public void AWordCanOnlyMeanOneThing()
    {
        Assert.Throws<ArgumentException>(() => new Vocabulary<Priority>("priority")
        {
            ["low"] = Priority.Low,
            ["low"] = Priority.Normal,
        });
    }
}
```

### acceptance.Dsl.UnitTests/Core/ContractObjectTests.cs

Each way a system can break a contract gets the message it will show. The drivers project already lets this test project in through `InternalsVisibleTo`.

```csharp
using System.Text.Json.Nodes;

namespace acceptance.Core.Drivers.UnitTests;

public class ContractObjectTests
{
    private sealed class Sample(JsonObject json) : ContractObject(json, "a sample")
    {
        public int Id => Value<int>("id");
        public string Title => Value<string>("title");
        public DateTimeOffset? Due => ValueOrNull<DateTimeOffset?>("due");
        public int WronglyNullable => ValueOrNull<int>("id");
    }

    private static Sample Read(string body) => ContractObject.Parse(body, json => new Sample(json));

    private static string Broken(Func<object?> read) =>
        Assert.Throws<ContractViolationException>(read).Message;

    [Fact]
    public void AFieldIsReadByItsExactWireName()
    {
        Assert.Equal(7, Read("""{ "id": 7 }""").Id);
    }

    [Fact]
    public void FieldsTheContractDoesNotListAreIgnored()
    {
        Assert.Equal(7, Read("""{ "id": 7, "colour": "blue" }""").Id);
    }

    [Fact]
    public void AMissingFieldBreaksTheContract()
    {
        Assert.Equal("Contract broken: a sample has no 'title'", Broken(() => Read("""{ "id": 7 }""").Title));
    }

    [Fact]
    public void AFieldInAnotherCaseIsMissing()
    {
        Assert.Equal("Contract broken: a sample has no 'id'", Broken(() => Read("""{ "Id": 7 }""").Id));
    }

    [Fact]
    public void ANullValueBreaksTheContract()
    {
        Assert.Equal("Contract broken: a sample's 'title' is null", Broken(() => Read("""{ "title": null }""").Title));
    }

    [Fact]
    public void AValueOfTheWrongTypeBreaksTheContract()
    {
        Assert.Equal("Contract broken: a sample's 'id' isn't of type Int32: \"7\"",
            Broken(() => Read("""{ "id": "7" }""").Id));
    }

    [Fact]
    public void ANullableFieldCanBeNull()
    {
        Assert.Null(Read("""{ "due": null }""").Due);
    }

    [Fact]
    public void ANullableFieldIsStillRequired()
    {
        Assert.Equal("Contract broken: a sample has no 'due'", Broken(() => Read("{}").Due));
    }

    [Fact]
    public void ANullableFieldNeedsANullableType()
    {
        Assert.Throws<InvalidOperationException>(() => Read("""{ "id": 7 }""").WronglyNullable);
    }

    [Fact]
    public void ABodyThatIsNotAnObjectBreaksTheContract()
    {
        Assert.Equal("Contract broken: expected a JSON object, got: [1]", Broken(() => Read("[1]")));
    }

    [Fact]
    public void AnArrayOfObjectsIsReadInOrder()
    {
        var samples = ContractObject.ParseArray("""[{ "id": 1 }, { "id": 2 }]""", json => new Sample(json));

        Assert.Equal(new[] { 1, 2 }, samples.Select(sample => sample.Id));
    }

    [Fact]
    public void AnArrayWithSomethingOtherThanObjectsBreaksTheContract()
    {
        Assert.Equal("Contract broken: expected a JSON array of objects, got: [1]",
            Broken(() => ContractObject.ParseArray("[1]", json => new Sample(json))));
    }

    [Fact]
    public void AnEmptyBodyBreaksTheContract()
    {
        Assert.Equal("Contract broken: expected a JSON array of objects, got: an empty body",
            Broken(() => ContractObject.ParseArray("", json => new Sample(json))));
    }
}
```

Run `dotnet build acceptance.Specs`, which builds the drivers, the DSL, the analyzer and the specs. It should compile with no specs yet. Then run `dotnet test acceptance.Dsl.UnitTests`, which should pass. Commit.

## Step 5: Roles and guardrails

The agent must never be able to make a spec pass by changing the spec, a driver or the checks themselves. And the agent that helps you *write* a spec should never be the one that implements it: if it heard your design conversation, it would fill gaps in the spec from memory, and the spec would stop being the whole contract.

So every Claude Code session has one **role**:

| Role | May change | Typical work |
| --- | --- | --- |
| **Spec agent** (`spec-agent`) | `acceptance.Specs/`, `acceptance.Dsl/`, `acceptance.Drivers/` and `acceptance.Dsl.UnitTests/`, except the harness plumbing | Write specs with you, grow the DSL, design driver contracts, watch specs fail |
| **App agent** (`app-agent`) | `api/`, `api.UnitTests/`, `api.IntegrationTests/`, `web/` | Make a committed, failing spec pass |
| **Harness agent** (`harness-agent`) | The harness wiring, the analyzer, scripts, Claude Code settings, deployment files and this guide | Improve the template, on the `template` branch |
| **Free agent** (`free-agent`) | Anything | Cross-cutting work; changes that cross the other agents' boundaries are reported to you |

Every role can read everything and run the tests. The roles only limit the agent: your own edits are never blocked.

### Setting a role

A role belongs to a **worktree**. The quickest way to set it is from the Claude Code chat itself, where these commands tab-complete:

| Command | What it does |
| --- | --- |
| `/spec-agent`, `/app-agent`, `/harness-agent`, `/free-agent` | Sets the role for the next session in this worktree |
| `/role` | Shows this session's role, the next session's role and the last session's role |
| `/role none` | Clears the role |

Then type `/clear` to start a fresh session in that role. A session keeps the role it started with until it ends, even if the role is changed meanwhile: the commands only set the role for the *next* session, and `/clear` starts it.

The role commands are handled by a hook that only runs on what you type, before the agent sees anything, so the agent can't change roles; it only repeats the result to you. Each command is a small file in `.claude/commands/`. The same is available in a terminal, which works without Claude Code:

```powershell
pwsh -File scripts/set-role.ps1             # shows the roles and the choices
pwsh -File scripts/set-role.ps1 spec-agent  # sets the role for the next session
pwsh -File scripts/set-role.ps1 none        # clears it
```

Switching roles is always a fresh session, so nothing from a spec conversation reaches the app agent. With no role set, the agent can read and discuss but not change anything, and it tells you how to set one.

The role is kept in the worktree's private git folder, so it's never committed and each worktree has its own. To run a spec agent and an app agent side by side, give each its own worktree and open each in its own VS Code window:

```bash
git worktree add ../todo-implement -b implement   # a second worktree on its own branch
```

A branch can only be checked out in one worktree, so the app agent works on its own branch, which you merge back after review. Keep to one active Claude Code session per worktree, because each session judges changes in the working tree as its own.

### How the roles are enforced

Hooks enforce the roles, so they don't depend on the agent remembering them:

- **At session start**, the role is locked for the session and the agent is given its role instructions. It states its role in its first reply.
- **Before every edit**, an edit outside the role's files is blocked, as is any edit inside the git folder or in another worktree. Shell commands that mention the role settings, or that commit or push, are blocked too.
- **When the agent finishes a turn**, anything changed during the turn that the role doesn't own is caught, including changes made through shell commands. The agent is told to undo them, taking care not to discard your own uncommitted work. If it doesn't, it is allowed to finish and you see a warning. Free-agent sessions are never blocked, but you see what they changed across the other agents' files.
- **Before work counts as done**, `check-done.ps1` fails if any uncommitted change falls outside the role of the last session started in the worktree: the role the work was done under. A role set for the next session doesn't change how the work already in the tree is judged.

An agent with a shell can always find *some* way to write a file, for example in another worktree through a shell command. The hooks block the obvious routes and catch the rest at the end of each turn; your review is the final gate. Each hook takes under a second, mostly PowerShell starting up.

### The files

**`CLAUDE.md`**

The working agreement every session shares, whatever its role. Claude Code reads it at the start of every session. The `@README.md` line pulls the README in with it, so every session knows what the project is for. The rules here are the ones nothing checks mechanically: anything the compiler, the analyzer or a hook already enforces isn't repeated. `WAITING.md`, which one rule points to, sits beside it at the root and belongs to no role.

```markdown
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
```

**`.claude/roles.json`**

The ownership table: the single source of truth for who may change what. A folder entry ends in `/`. When entries overlap, the most specific wins, which is how `api/Dockerfile` belongs to the harness agent while the rest of `api/` belongs to the app agent. A path in no entry belongs to nobody, so only a free agent can change it, and `unowned` lists the paths left that way on purpose; `set-role.ps1` refuses to run if two roles claim the same entry. `worksOnTemplate` says whether an agent's work belongs on the `template` branch; the session start warns when a worktree's branch doesn't match.

```json
{
  "templateBranch": "template",
  "//": "worksOnTemplate: true = this agent's work belongs on the template branch; false = it doesn't; absent = either. The session start warns on a mismatch.",
  "//unowned": "Paths no role owns: only the human and unrestricted roles, such as the free-agent, edit them.",
  "unowned": [
    "GAPANALYSIS.md",
    "NOTES.md",
    "OBSERVATIONS.md",
    "TODO.md",
    "WAITING.md"
  ],
  "roles": {
    "spec-agent": {
      "summary": "Helps the human write executable specifications. Never implements.",
      "worksOnTemplate": false,
      "owns": [
        "acceptance.Specs/",
        "acceptance.Dsl/",
        "acceptance.Drivers/",
        "acceptance.Dsl.UnitTests/"
      ]
    },
    "app-agent": {
      "summary": "Makes a committed, failing spec pass. Never touches specs or the harness.",
      "worksOnTemplate": false,
      "owns": [
        "api/",
        "api.UnitTests/",
        "api.IntegrationTests/",
        "web/"
      ]
    },
    "harness-agent": {
      "summary": "Improves the harness and the template. Writes no specs or app code.",
      "worksOnTemplate": true,
      "owns": [
        "acceptance.Dsl/Core/Wiring/",
        "acceptance.Drivers/Core/Wiring/",
        "acceptance.Specs/Core/Wiring/",
        "acceptance.Specs/Todo.Acceptance.Specs.csproj",
        "acceptance.Dsl/Todo.Acceptance.Dsl.csproj",
        "acceptance.Drivers/Todo.Acceptance.Drivers.csproj",
        "acceptance.Dsl.UnitTests/Todo.Acceptance.Dsl.UnitTests.csproj",
        "acceptance.Analyzers/",
        ".claude/",
        "scripts/",
        "CLAUDE.md",
        "README.md",
        "WALKTHROUGH.md",
        ".editorconfig",
        ".gitattributes",
        ".gitignore",
        "docker-compose.yml",
        "api/Dockerfile",
        "api/.dockerignore",
        "web/Dockerfile",
        "web/.dockerignore",
        "web/nginx.conf"
      ]
    },
    "free-agent": {
      "summary": "No ownership limits, for cross-cutting work. Cross-agent changes are reported.",
      "unrestricted": true
    }
  }
}
```

**`.claude/settings.json`**

Wires the hooks up. `$CLAUDE_PROJECT_DIR` keeps them working if the agent changes directory. The `ask` rules mean even harness-agent and free-agent sessions need your approval for each change to the enforcement itself.

```json
{
  "permissions": {
    "ask": [
        "Edit(/.claude/settings.json)",
        "Edit(/.claude/roles.json)",
        "Edit(/.claude/hooks/roles.ps1)",
        "Edit(/.claude/hooks/role-hooks.ps1)",
        "Edit(/scripts/set-role.ps1)",
        "Edit(/.claude/hooks/check-protected-files.ps1)"
    ]
  },
  "hooks": {
    "SessionStart": [
      {
        "hooks": [
          {
            "type": "command",
            "command": "pwsh -NoProfile -File \"$CLAUDE_PROJECT_DIR/.claude/hooks/role-hooks.ps1\" -Event SessionStart"
          }
        ]
      }
    ],
    "UserPromptSubmit": [
      {
        "hooks": [
          {
            "type": "command",
            "command": "pwsh -NoProfile -File \"$CLAUDE_PROJECT_DIR/.claude/hooks/role-hooks.ps1\" -Event UserPromptSubmit"
          }
        ]
      }
    ],
    "PreToolUse": [
      {
        "matcher": "Edit|Write|MultiEdit|NotebookEdit|Bash",
        "hooks": [
          {
            "type": "command",
            "command": "pwsh -NoProfile -File \"$CLAUDE_PROJECT_DIR/.claude/hooks/role-hooks.ps1\" -Event PreToolUse"
          }
        ]
      }
    ],
    "Stop": [
      {
        "hooks": [
          {
            "type": "command",
            "command": "pwsh -NoProfile -File \"$CLAUDE_PROJECT_DIR/.claude/hooks/role-hooks.ps1\" -Event Stop"
          }
        ]
      }
    ]
  }
}
```

**`.claude/roles/spec-agent.md`**

Role instructions, given to the agent at session start. The spec agent's job is to make specs good and to make them fail for the right reason. It's the only role that writes DSL methods, so the rules about the two roots, DSL defaults and domain-language values live here rather than in `CLAUDE.md`.

```markdown
You help the human write executable specifications. You never implement them.

- Work in the spec layers: one project per layer, one folder per domain
  in each. Specs go in `acceptance.Specs/<Domain>`, the vocabulary in
  `acceptance.Dsl/<Domain>` and the contract in
  `acceptance.Drivers/<Domain>`, with what every domain shares in each
  project's `Core` (except each `Core/Wiring`, which the harness agent
  owns). A domain plugs into the layer above through its `Wiring` folder:
  its parts of the channels in `acceptance.Drivers`, its parts of `Sut`
  and `Api` in `acceptance.Dsl`. Specs can only see the DSL,
  and only the DSL can see the drivers. Keep
  each layer to its own job: specs say what, the DSL gives the words,
  drivers say how each channel reaches the system.
- Arrange a spec's starting state through `Api.`, which is pinned to the
  API, and act and check through `Sut.`, the channel under test. Each
  domain has one DSL class, `<Domain>Dsl`, and specs see it only through
  two interfaces: `I<Domain>SutDsl` (as `Sut.Todos`) and `I<Domain>ApiDsl`
  (as `Api.Todos`). A method reaches a spec only if an interface lists it.
  When a spec needs to arrange something new, list a must-succeed action
  in `I<Domain>ApiDsl`, implementing it in `<Domain>Dsl` if it isn't
  there already; never list `Attempt...` methods there. List a
  `Confirm...` method there only for an outcome that users of the channel
  under test don't see.
- When a spec could sensibly leave something out, model what a user who
  doesn't care actually does. If they leave it to the system, add an
  overload without that parameter that leaves it out on every channel,
  so specs that don't mention it keep exercising exactly what they did.
  What the system then does is a product default. That's a requirement,
  so a spec states it; the DSL never supplies it.
- Give a parameter a DSL default, a value the harness fills in on the
  user's behalf, only when the user must supply a value but the spec
  doesn't care which. Make it a real domain value, never `null` standing
  in for "missing". A parameter no spec could leave out stays required,
  so a spec that omits it doesn't compile.
- When a DSL parameter takes a value in domain language, such as
  `due: "yesterday"`, translate it with a `Vocabulary` from
  `acceptance.Dsl/Core`. It throws on any value it doesn't recognise, such
  as `due: "yesterdy"`, with a message saying the spec is wrong, not the
  system.
- Cover what the specs never exercise in `acceptance.Dsl/Core`, such as
  failure paths and their messages, with tests in
  `acceptance.Dsl.UnitTests`.
- Read the app code only to understand current behaviour. Never shape a
  spec around how the code happens to work.
- When a spec needs new DSL methods or driver contract (endpoints, status
  codes, `data-testid` values), propose them and explain the decisions
  they force. Ask about anything the human hasn't decided.
- Write the contract as code, in the contract class at the top of the
  driver's file, such as `ApiTodoContract` or `UiTodoContract`. A clause
  every API route or every page shares goes in `ApiContract` or
  `UiContract`, in `acceptance.Drivers/Core`:
  - The driver reaches the system only through its contract class. No
    route, field name or `data-testid` is written anywhere else.
  - A clause states only what a driver depends on, and everything a
    driver depends on is a clause. The driver checks exactly what the
    contract claims and treats anything else as broken. A success is any
    2xx unless a spec depends on more.
  - Read response fields through `ContractObject`: `Value` for a field
    that is always present and never null, `ValueOrNull` for one that is
    always present but may be null. A response field is never sometimes
    absent. A field is checked when a driver reads it, so a clause for a
    queued spec can't turn a started spec red.
  - A request field is optional only if some driver call sends it and
    another leaves it out, as an overload without it does. Leave it out
    on the wire with `[JsonIgnore(Condition =
    JsonIgnoreCondition.WhenWritingNull)]`; never send `null` for "not
    chosen".
  - Give each member a one-line `<summary>`. Put behaviour a type can't
    express in `<remarks>`, one `<para>` per clause, each starting with
    "Must". The driver or a spec must enforce every clause.
  - An action reports a broken contract as a failed `DriverResult`, so
    the DSL still decides the verdict. A query, which can't report a
    reason, lets the `ContractViolationException` through.
- Never change or remove a clause that a started spec depends on in one
  step: the branch would go red, and the app agent couldn't tell a
  requested change from a regression. Expand, then contract:
  1. Add the new clause beside the old one, with a queued spec that needs
     it. The app agent makes the system meet both.
  2. Once that's committed, move the driver to the new clause and remove
     the old one, in a change of its own. The branch stays green, because
     the system meets both. The system may go on sending what the
     contract no longer lists, since unlisted fields are ignored; whether
     to drop it is for the human.
  If the old and new clauses can't both hold, replace the started spec
  with the new one, marked `[Pending]`, in a single change, and tell the
  human that the old behaviour is unguarded until the new spec is started.
- Prefer specs for every channel. Use `[Fact, Channels(...)]` only for
  behaviour a channel genuinely lacks, and split a business rule from its
  channel-specific feedback.
- Check your work: `dotnet build acceptance.Specs` and
  `dotnet test acceptance.Dsl.UnitTests` must pass, and
  `pwsh -File scripts/run-acceptance-tests.ps1` must show each new spec
  failing because the behaviour is missing, not because of broken plumbing.
  A pending spec is skipped, so check it before marking it.
- Never make a spec pass. If a new spec already passes, say so.
- When a spec is ready, mark it `[Fact, Pending]` and tell the human to
  review and commit it. It is then queued, and the branch stays green.
  The human starts it by removing `[Pending]` and committing; the
  app-agent works only from started specs. If you remove `[Pending]` to
  recheck a queued spec, put it back.
```

**`.claude/roles/app-agent.md`**

The app agent works from the committed spec alone, with the testing rules that used to be in `CLAUDE.md`.

```markdown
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
```

**`.claude/roles/harness-agent.md`**

The harness agent changes the rules for every role, including its own, so its changes to the enforcement always ask first.

```markdown
You improve the harness and the template: the acceptance infrastructure,
scripts, Claude Code settings, role definitions, deployment files and the
guide. You don't write specs or app code.

- Your work belongs on the `template` branch. Projects get it by
  merging `template` in.
- Changes to the enforcement itself (`.claude/settings.json`,
  `.claude/roles.json` and the role scripts) ask the human for approval
  each time. Explain what each such change loosens or tightens.
- Test script changes before calling them done, including the failure
  cases, and say what you couldn't test.
- The guide shows some files in full. When you change one of them,
  update the guide to match.
- Every path should belong to exactly one role, or be listed under
  `unowned` in `.claude/roles.json`. When you add a file or folder, add
  it to one or the other.
- When you add or rename a role, add or rename its command in
  `.claude/commands/` and its instructions in `.claude/roles/`.
```

**`.claude/roles/free-agent.md`**

The escape hatch. Use it for the odd cross-cutting change; if your team reaches for it often, the ownership table probably needs adjusting.

```markdown
You have no ownership limits. This role is for cross-cutting work that
doesn't fit one role.

- Changes that cross role boundaries are reported to the human at the end
  of each turn.
- Keep spec changes and implementation separable: say which of your
  changes belong to which role, so the human can review and commit them
  apart. A spec and the code that passes it, written in one conversation,
  no longer check each other.
- Changes to the enforcement itself still ask the human for approval.
- If the work fits a single role, suggest using that role instead.
```

**`.claude/skills/implement-spec/SKILL.md`**

A Claude Code skill: the app agent's procedure for making a failing spec pass. It runs the readiness check for the spec you named, confirms the spec fails for the right reason, implements to the definition of done, and says when to stop and ask rather than push on. You start it with `/implement-spec <SpecName>`.

```markdown
---
name: implement-spec
description: Make a failing acceptance spec pass. Use when asked to implement an acceptance spec or feature.
---

# Implement a failing acceptance spec

Only the app-agent uses this skill. If your session's role is
anything else, stop and tell the human.

## When to stop
At any point, stop and report instead of continuing if:
- the same failure persists after three genuinely different approaches;
- passing would require changing a spec, a driver contract or a guardrail;
- the spec looks contradictory, ambiguous or impossible to satisfy;
- you need a decision the spec doesn't cover.
Report what you tried, what failed and why, and what you need from the
human.

When you stop, leave your changes uncommitted for the human to review.
Before reporting, check that the API and web projects still build and
that `pwsh -File .claude/hooks/check-protected-files.ps1` passes. If your latest
change broke the build, undo that change only.

## Steps
1. Identify the target spec: the spec method named in the request. If none
   is named, stop and ask which one. Run
   `pwsh -File scripts/check-ready-to-implement.ps1 -Spec <SpecName>`. If it fails, stop and
   report its output.
2. Read the target spec, the contract classes at the top of the driver
   files, and `ApiContract` and `UiContract` in `acceptance.Drivers/Core`.
3. Run `pwsh -File scripts/run-acceptance-tests.ps1`. Confirm the target spec fails
   because the behaviour is missing, not because of broken plumbing:
   - every other started spec passes, so the branch was green;
   - the target spec fails at a step that the passing specs don't need.
   A failure starting `Contract broken:` means the system and a driver's
   contract disagree, not which one is wrong. Go on only if the
   disagreement is the change the target spec asks for. If meeting it
   would change what the system already does for anything else, stop.
   If it fails for any other reason, or already passes, stop and report.
4. Implement in small steps, following the testing rules in your role instructions,
   until the definition of done in CLAUDE.md is met.
5. Report what changed, any design decisions you made, and anything the
   spec didn't cover that a human should decide.
```

### The scripts

The scripts are PowerShell, so they run the same on Windows, macOS and Linux with `pwsh`. They're in the template repository; they're too long to type in, but worth reading.

`scripts/` holds only things you run, so it reads as a list of what you can do. The agent uses some of them too:

| Script | What it does |
| --- | --- |
| `scripts/set-role.ps1` | Sets the role for this worktree's next session, or shows the roles; the terminal version of the role commands |
| `scripts/run-acceptance-tests.ps1` | Starts Docker if needed, deploys fresh containers, runs every spec on each channel, or on one with `-Channel ui`. With no specs yet, it says so and exits without deploying |
| `scripts/check-ready-to-implement.ps1` | Checks the tree is clean and the named spec is committed and not marked `[Pending]` |
| `scripts/check-done.ps1` | The definition of done: the protected-files check, all unit tests, the DSL's included, the API integration tests once that project exists, and all acceptance tests once there are specs. Anything it skips is reported as `SKIP` with the reason, and pending specs are listed by name |

The ones you run most also have commands in the Claude Code chat, so they tab-complete: `/run-specs [channel]`, `/check-done` and `/check-ready <SpecName>`. Claude runs the script and summarises the result. The commands are small files in `.claude/commands/`; the scripts still work on their own in a terminal.

The role machinery lives beside the settings that wire it up. You don't run it directly:

| Script | What it does |
| --- | --- |
| `.claude/hooks/role-hooks.ps1` | The four hooks that enforce the session's role |
| `.claude/hooks/roles.ps1` | Shared by the hooks and the role scripts: reads `roles.json`, works out who owns a path, tracks what changed |
| `.claude/hooks/check-protected-files.ps1` | Fails if an uncommitted change is outside the role of the last session started here; `check-done.ps1` runs it |

The channel names are listed twice, in the `ChannelType` enum and in `run-acceptance-tests.ps1`, and each points to the other: add or rename a channel in both. `run-acceptance-tests.ps1` uses `--force-recreate`, so every run gets fresh containers and data doesn't build up across runs. Within a run both channels share one system, which is fine because aliasing keeps specs apart.

Specs run in parallel, against that one system. Running them in parallel by default makes the suite faster, but the main reason is that it keeps the specs honest: a spec that depends on what other specs did, or on the whole system being in a particular state, fails now, while it's one spec, rather than after hundreds of specs have come to depend on running one at a time. The script sets how many specs run at once on each channel, in `$parallelSpecs` at the top: wide for the API, narrower for the UI, where each spec drives a real page. If UI specs time out only when the whole suite runs, lower the UI number or raise `ACCEPTANCE_UI_TIMEOUT_SECONDS`.

If Docker isn't running, it starts Docker Desktop and waits; to avoid the wait, turn on *Start Docker Desktop when you sign in* in Docker Desktop's general settings.

To run one channel by itself, for example while writing a spec, start the stack and set the channel for that run:

```powershell
docker compose up -d --build
$env:ACCEPTANCE_CHANNEL = "ui"; dotnet test acceptance.Specs
```

On a real team the same checks run in CI, with a `CODEOWNERS` entry putting each role's files behind the right reviewers. Commit all of these files before starting the next step.

## Step 6: First loop, add a todo

This is the loop you'll repeat for every feature: write a spec, watch it fail, commit, hand it over, review.

**1. Write the spec** in `acceptance.Specs/Todos/AddingTodos.cs`. Write this first one yourself. Later, a spec agent can help: type `/spec-agent`, then `/clear`, and talk the feature through.

```csharp
using acceptance.Core.Dsl;

namespace acceptance.Todos.Specs;

public class AddingTodos : AcceptanceTestBase
{
    [Fact]
    public async Task UserCanAddATodo()
    {
        await Sut.Todos.Add(title: "Buy milk");
        await Sut.Todos.ConfirmShown(title: "Buy milk");
    }
}
```

Everything here goes through `Sut.`, because adding a todo is the behaviour under test. Every argument is named; try `Sut.Todos.Add("Buy milk")` and the build fails with ACC001.

**2. Watch it fail, for the right reason.** Deploy the system and run both channels:

```bash
pwsh -File scripts/run-acceptance-tests.ps1
```

The API run should fail on `Sut.Todos.Add` with "Could not add todo 'Buy milk'. The system said: Contract broken: POST /api/todos answered 404 Not Found", because the API has no `/api/todos` yet. The UI run should time out looking for `new-todo-title`. If it fails anywhere else, your plumbing has a bug; fix that first.

**3. Commit the spec.** `git add -A && git commit -m "Spec: user can add a todo"`

You're starting this spec straight away, so it goes in as it is. A spec agent hands specs over marked `[Fact, Pending]`, so they don't turn the build red before anyone starts them. When you hand one of those on, remove `[Pending]` and commit first. Step 11 shows why.

**4. Hand it to the agent.** In Claude Code, make this worktree's role the app agent and start a fresh session:

```text
/app-agent
/clear
```

Then give it something like:

```text
/implement-spec UserCanAddATodo. Keep it simple: in-memory storage
is fine for now.
```

The skill and the app agent's role instructions already tell it where the contract lives, what it may change and when it's done, so the prompt only needs the spec and any design steer.

**5. Review.**

- [ ] `pwsh -File scripts/check-done.ps1` passes when you run it yourself, not just when the agent says so. It includes the protected-files check.
- [ ] The agent added unit tests in the API and web projects
- [ ] The diff is something you'd accept from a colleague

Then commit. Notice what you *didn't* do: decide how the API stores todos, or how the Angular component is structured. Those are the agent's choices, and the spec doesn't care.

## Step 7: Unhappy path, blank titles are rejected

Add a second spec to `AddingTodos.cs`:

```csharp
[Fact]
public async Task UserCannotAddATodoWithoutATitle()
{
    await Sut.Todos.AttemptToAdd(title: "");
    await Sut.Todos.ConfirmErrorIsShown(message: "A title is required");
}
```

Run `pwsh -File scripts/run-acceptance-tests.ps1`. Right now the app probably accepts blank titles, so expect "Expected the last action to fail, but it succeeded." on both. In the UI run, the driver spotted a todo with an empty title appearing. That's the exact-match locator doing its job.

Note that `"A title is required"` pins the exact wording on purpose. The API must return it in the 400 body's `errors`, as the API driver's contract describes, and the UI must show it in `error-message`. If you'd rather not fix the wording, make the DSL method check only that *some* error was shown.

Commit, then hand it over in a new app-agent session:

```text
/implement-spec UserCannotAddATodoWithoutATitle. Validate in the API; the
UI may also validate, but must show the error in error-message.
```

Run the same review checklist as step 6.

## Step 8: Complete a todo, then design one yourself

The DSL and drivers already support completing, so this one is just a spec. Create `acceptance.Specs/Todos/CompletingTodos.cs`:

```csharp
using acceptance.Core.Dsl;

namespace acceptance.Todos.Specs;

public class CompletingTodos : AcceptanceTestBase
{
    [Fact]
    public async Task UserCanCompleteATodo()
    {
        await Api.Todos.Add(title: "Buy milk");

        await Sut.Todos.Complete(title: "Buy milk");
        await Sut.Todos.ConfirmComplete(title: "Buy milk");
    }
}
```

This is the first spec with an arrangement. The todo it completes is added through `Api.`, because adding isn't what this spec is about; the blank line separates the arrangement from the behaviour. On the UI run, the todo is added through the API and completed in the browser. If adding ever breaks, this spec reports "An arrangement through Api failed" rather than claiming that completing is broken.

Run the loop exactly as before.

**Your turn: a feature where you design the contract.** Pick one, such as deleting a todo or rejecting a duplicate title. This time nothing exists yet, so work outside in:

1. Write the spec first, using DSL methods that don't exist yet, phrased how you'd say it out loud. Arrange through `Api.`, act and check through `Sut.`, and name every argument.
2. List the new methods on the domain's DSL interfaces: `ITodosSutDsl` for what the spec does and checks through `Sut.`, and `ITodosApiDsl` for anything new it needs to arrange, which must be a must-succeed action. Then implement them in `TodosDsl`, passing every name through `Alias`. A new area of the business gets its own DSL class, interfaces, drivers and wiring parts instead.
3. Add what the DSL needs to `ITodoDriver`, then decide the contract: which endpoint and status code for the API driver, which `data-testid` for the UI driver. Add them to the contract classes, `ApiTodoContract` and `UiTodoContract`, and use them only from there.
4. Watch it fail on both channels for the right reason, commit, hand over.

Two rules apply as the DSL grows. When a spec could leave a parameter out, model what a user who doesn't care actually does: if they leave the choice to the system, add an overload without the parameter, and let a spec state what the system then does. That's a product default, and it's a requirement. Give a parameter a DSL default, a value the harness fills in for the user, only when the user must supply some value but the spec doesn't care which. Make it a real domain value, and declare it on the interface; the analyzer rejects a default on the class (ACC002). And when a parameter takes a value in domain language, such as `due: "yesterday"`, the DSL translates it with a `Vocabulary`, which throws on any value it doesn't recognise, saying the spec is wrong rather than the system. The next step puts both rules to work.

**Or try a spec for one channel only.** The plumbing already has an optional capability, live feedback while typing, that only the UI channel supports. Start with the business rule, for every channel, then add the warning while typing, for the UI alone:

```csharp
[Fact]
public async Task UserCannotAddATodoWithATitleLongerThan255Utf16Characters()
{
    await Sut.Todos.AttemptToAddWithTitleOfLength(length: 256);
    await Sut.Todos.ConfirmErrorIsShown(message: "The title is too long");
}

[Fact, Channels(ChannelType.Ui)]
public async Task UserIsWarnedWhileTypingATitleLongerThan255Utf16Characters()
{
    await Sut.Todos.TypeTitleOfLength(length: 256);
    await Sut.Todos.ConfirmWarnedTitleIsTooLong();
}
```

On the API run the second spec is reported as skipped; on the UI run it fails until `title-too-long-warning` exists. Two rules keep single-channel specs honest:

- **Split the rule from the feedback.** "A title can't be longer than 255 characters" is a business rule, so it belongs in a spec for every channel, as in the first spec above. Only the warning while typing is UI-only. Otherwise the API would accept what the UI forbids.
- **New optional capabilities follow the same shape:** an interface in the domain folder, a nullable member with a `null` default in `IChannel.<Domain>.cs`, and a driver plus one line of wiring for each channel that supports it.

This is where most of the real thinking lives, and where a spec agent earns its place: it can draft the spec, DSL and driver changes with you, and point out the decisions they force. You'll notice that writing the driver forces decisions a prose spec would leave vague.

## Step 9: A choice in domain language, a todo's priority

A todo can be low, normal or high priority, and a user who doesn't choose gets a normal one. This step adds priority without changing what any existing spec means, translates a word in a spec into whatever each channel needs, catches a typo in a spec before anything reaches the system, and puts the DSL's unit tests to work. Neither the DSL nor the drivers know about priority yet, so a spec agent is a good partner for this one.

**1. Write the specs**, in `AddingTodos.cs`: one for a user who chooses a priority, and one for a user who doesn't.

```csharp
[Fact]
public async Task UserCanGiveATodoAHighPriority()
{
    await Sut.Todos.Add(title: "Pay rent", priority: "high");
    await Sut.Todos.ConfirmPriority(title: "Pay rent", priority: "high");
}

[Fact]
public async Task ATodoHasNormalPriorityUnlessTheUserChoosesOne()
{
    await Sut.Todos.Add(title: "Buy milk");
    await Sut.Todos.ConfirmPriority(title: "Buy milk", priority: "normal");
}
```

**2. Ask what a user who doesn't care does.** Most specs don't mention priority, so it's tempting to give `Add` a `priority` parameter with a DSL default of `"normal"`. But a DSL default is a choice the harness makes on the user's behalf, and a user who doesn't care doesn't choose normal. They don't choose at all, and the system decides. With that default, every existing `Add(title: "Buy milk")` would quietly start sending `normal`. The specs would still compile and pass, but none of them would exercise adding a todo without a priority any more, and the second spec above couldn't be written. Worse, the requirement would live only in the harness: an API that rejected todos without a priority, or made them low, would still pass every spec. It's the same trap that named arguments guard against: a spec that still compiles but now means something different.

So priority is an overload, not a default. In `ITodosSutDsl`:

```csharp
Task AttemptToAdd(string title);
Task AttemptToAdd(string title, string priority);
Task Add(string title);
Task Add(string title, string priority);
Task ConfirmPriority(string title, string priority);
```

The methods without `priority` are unchanged all the way down to the drivers, so every existing spec runs exactly the code it ran before. `ITodosApiDsl` doesn't change, because no spec needs to arrange a todo with a priority yet. `ConfirmPriority` has no overload without a priority, because no spec checks a priority without saying which.

Two different things are called a default here, and only one belongs in the DSL. "A todo is normal unless the user chooses" is a **product default**: it's what the system does, so it's a requirement, and the second spec states it. That failing spec is how the app-agent learns the rule, and the app-agent decides how to meet it. A **DSL default** is a value the harness fills in on the user's behalf. It has a place only when a user must supply a value but the spec doesn't care which, such as a delivery address in a spec about payment. Then it's a real domain value, declared on the interface; put it on the class and the build fails with ACC002.

**3. Translate the words.** In `TodosDsl`, a `Vocabulary` turns the spec's words into a `Priority`, a new `internal` enum in `acceptance.Drivers/Todos`:

```csharp
private static readonly Vocabulary<Priority> Priorities = new("priority")
{
    ["low"] = Priority.Low,
    ["normal"] = Priority.Normal,
    ["high"] = Priority.High,
};

public async Task AttemptToAdd(string title, string priority) =>
    Record(await Todos.Add(Alias.For(title), Priorities.Translate(priority)));

public async Task ConfirmPriority(string title, string priority) =>
    Assert.True(await Todos.HasPriority(Alias.For(title), Priorities.Translate(priority)),
        $"Expected todo '{title}' to have priority '{priority}'");
```

Each driver then turns `Priority` into its own channel's format: the API driver sends `"high"` in the JSON, and the UI driver picks `high` in a select. The words in the specs, the enum and each channel's format are three separate things, so the API could spell priorities differently tomorrow without any spec changing.

**4. Decide the contract.** `ITodoDriver` gains `Add(title, priority)` beside the original `Add(title)`, and a `HasPriority(title, priority)` that waits for a yes before answering no, like the other queries. Then the contract classes:

- **API:** `NewTodo` gains an optional `Priority`, and `Todo` gains a `Priority` the driver reads. Each channel spells priorities its own way, so the contract also says how: `"low"`, `"normal"` or `"high"`.

  ```csharp
  public sealed record NewTodo
  {
      public required string Title { get; init; }

      /// <summary>Left out when the user doesn't choose one.</summary>
      [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
      public string? Priority { get; init; }
  }

  public sealed class Todo(JsonObject json) : ContractObject(json, "a todo")
  {
      public int Id => Value<int>("id");
      public string Title => Value<string>("title");
      public bool Completed => Value<bool>("completed");
      public string Priority => Value<string>("priority");
  }

  /// <summary>How the API spells each priority, in requests and responses.</summary>
  public static string Wire(Priority priority) => priority switch
  {
      Priority.Low => "low",
      Priority.Normal => "normal",
      Priority.High => "high",
      _ => throw new ArgumentOutOfRangeException(nameof(priority)),
  };
  ```

- **UI:** a `new-todo-priority` select with an option for each priority, and a `data-priority` attribute on each `todo-item`, like `data-completed`.

The two sides of priority are treated differently, on purpose. In a request, priority is optional, and that's real: `Add(title)` leaves it out and `Add(title, priority)` sends it, and a spec exercises each. `[JsonIgnore]` makes the driver leave the field out rather than send `null`, so the spec without a priority really tests a todo added without one. A request field is optional only when both forms are exercised like this. Otherwise the contract would promise something no spec checks, and the agent couldn't tell.

In a response, priority is required: every todo has one, so `Value` insists it's there and not null. Where a value can genuinely be missing, such as the time a todo was completed, which an open todo doesn't have, the field is still always present, and `ValueOrNull` reads it as `null`. One way to say "no value" leaves the agent one way to be right.

Each driver's original `Add(title)` is untouched: the API driver still sends only the title, and the UI driver never touches the select. That's what not choosing looks like on each channel, and it's what the second spec relies on. What the system does when nobody chooses isn't in the contract; it's a product rule, so the spec decides it.

**5. Watch them fail, for the right reason.** Run `pwsh -File scripts/run-acceptance-tests.ps1`. On the API, both new specs fail at `ConfirmPriority` with "Contract broken: a todo has no 'priority'", because the API ignores a field it doesn't know and returns no priority. On the UI, the first times out looking for `new-todo-priority`, and the second fails at `ConfirmPriority`, because no `todo-item` has a `data-priority`. Every other spec still passes on both channels, running exactly the code it ran before. Every todo the API returns now lacks a field the contract lists, yet `ConfirmShown` still passes, because the driver checks `priority` only when a spec asks about it. That's what lets you queue a spec whose contract the system doesn't meet yet without turning the branch red.

**6. Misspell a word.** Change `"high"` to `"hihg"` and run the specs again. Both channels fail with "The spec is wrong: 'hihg' is not a recognised priority. Use one of: low, normal, high." before anything is sent to the system. That's the third kind of failure: not the system misbehaving, and not an arrangement failing, but the spec being wrong. A passing suite never shows this message, so `VocabularyTests` in `acceptance.Dsl.UnitTests` keeps it right. Change the word back.

**7. Commit and hand it over** in a new app-agent session:

```text
/implement-spec UserCanGiveATodoAHighPriority and ATodoHasNormalPriorityUnlessTheUserChoosesOne
```

Run the same review checklist as step 6.

## Step 10: Confirming something is gone, deleting a todo

Deleting a todo needs a check that something is no longer shown, and that's harder to get right than checking that it is. This step shows two things that `WAITING.md` explains in full: waiting for something to go, rather than negating a wait for it to appear, and making sure "not there" can be believed.

**1. Write the specs**, in a new `DeletingTodos.cs`:

```csharp
[Fact]
public async Task UserCanDeleteATodo()
{
    await Api.Todos.Add(title: "Buy milk");

    await Sut.Todos.Delete(title: "Buy milk");
    await Sut.Todos.ConfirmNotShown(title: "Buy milk");
}

[Fact]
public async Task DeletingATodoLeavesTheOthers()
{
    await Api.Todos.Add(title: "Buy milk");
    await Api.Todos.Add(title: "Pay rent");

    await Sut.Todos.Delete(title: "Buy milk");
    await Sut.Todos.ConfirmNotShown(title: "Buy milk");
    await Sut.Todos.ConfirmShown(title: "Pay rent");
}
```

Adding isn't the behaviour under test, so it goes through `Api.`. The second spec guards against a delete that removes too much. Notice what it doesn't do: it can't check that the list is now empty, because other specs' todos share the system. Each spec checks only the todos it created, through their aliases.

**2. Don't negate a presence check.** `ITodosSutDsl` gains `AttemptToDelete`, `Delete` and `ConfirmNotShown`. The obvious `ConfirmNotShown` is `Assert.False(await Todos.IsShown(...))`, and it's wrong both ways round. `IsShown` waits for a yes, so if the todo really is gone it waits the full timeout before passing, and if the page is a moment behind it sees the todo and fails, even though deleting works. So the driver contract gets its own query, `IsGone`, which waits for the absence itself:

```csharp
public async Task ConfirmNotShown(string title) =>
    Assert.True(await Todos.IsGone(Alias.For(title)),
        $"Expected todo '{title}' not to be shown");
```

**3. Make "not there" believable.** Every absence check answers two separate questions: how long to keep looking, and whether the view it's looking at can be trusted. The second only matters for absence. An empty or out-of-date view looks exactly like "gone", so an absence check can pass against a broken system, and waiting doesn't help, because the wait succeeds at once.

The UI shows why. When the page opens, the list is empty until the todos have been fetched. A naive `IsGone` would look at that empty list, find no "Buy milk", and pass, even if deleting did nothing. So the list carries a loaded marker, and `IsGone` waits for it before waiting for the todo to go:

```csharp
public async Task<bool> IsGone(string title)
{
    await page.GotoAsync(UiTodoContract.Page);
    await page.GetByTestId(UiTodoContract.TodoList).And(page.Locator(UiTodoContract.Loaded))
        .WaitForAsync(new() { State = WaitForSelectorState.Attached });
    return await LocateTodo(title).EventuallyGone();
}
```

The marker is waited for as attached rather than visible, because an empty list can have no height and would never count as visible. Waiting for "at least one todo is shown" instead would depend on other specs' data, which breaks isolation.

Through the API, one synchronous `GET` returns the complete, current list, so the response itself shows the view can be trusted. The API also promises read-your-writes, written in its contract, so `IsGone` checks once there, as the other API queries do. Polling every query "to be safe" would hide it if that promise were ever broken.

Don't fix this in the spec by confirming the todo is shown before deleting it. That puts timing into the spec, and doesn't help anyway: the later check opens a fresh page, which the earlier sighting says nothing about. In both drivers, `Delete` already has to find the todo before it can act on it.

**4. Decide the contract.** `ITodoDriver` gains `Delete(title)` and `IsGone(title)`. Then the contract classes:

- **API:** a `TodoById(id)` route, where `DELETE` returns 2xx, and a `Delete` that finds the todo's id first, as `Complete` does.
- **UI:** a `delete-todo` control inside each `todo-item`, and a `todo-list` element with `data-loaded="true"` once the todos have been fetched.

After a click, the UI driver waits on the same page for the todo to disappear, without reloading, just as `Add` waits for a new todo to appear. If deleting didn't update the page, the spec would rightly fail.

**5. Watch them fail, for the right reason.** Run `pwsh -File scripts/run-acceptance-tests.ps1`. On the API, both specs fail at `Delete` with "Could not delete todo 'Buy milk'. The system said: Contract broken: DELETE /api/todos/1 answered 404 Not Found", with whatever id the todo was given. On the UI, they time out looking for `delete-todo`.

**6. Prove the absence check can fail.** Add a deliberately wrong spec that never deletes anything:

```csharp
[Fact]
public async Task NeverDeletes()
{
    await Api.Todos.Add(title: "Buy milk");
    await Sut.Todos.ConfirmNotShown(title: "Buy milk");
}
```

It must fail on both channels. Once the app is implemented, try removing the loaded-marker wait from `IsGone` and run it on the UI again: it can now pass, against a todo that was never deleted. That's the false pass the marker exists to prevent. Put the wait back and delete the spec.

**7. Commit and hand it over** in a new app-agent session:

```text
/implement-spec UserCanDeleteATodo and DeletingATodoLeavesTheOthers
```

Run the same review checklist as step 6.

## Step 11: Queue a spec, written now and built later

Specs are cheapest to write while the conversation about a feature is fresh, which is often well before anyone is free to build it. Committed, they keep compiling against the DSL, so renaming a DSL method updates them too; a spec kept on a side branch goes stale without anyone noticing. But a committed spec that fails turns `check-done.ps1` red for everyone, and an app agent working on something else can never finish. Farley describes his team marking such tests with a custom annotation so they could be tracked without being run; `[Pending]` is the same idea, worked out for this harness.

**1. Queue a spec.** With a spec agent, write a spec for a feature nobody is building yet, such as reopening a completed todo. The spec agent writes the DSL and the driver contract it needs too, as in step 8. Reopening is checked by waiting for the todo to show as not complete (`data-completed="false"`), never by negating `ConfirmComplete`, for the reasons in step 10. It watches the spec fail for the right reason, then hands it over marked:

```csharp
[Fact, Pending]
public async Task UserCanReopenACompletedTodo()
{
    await Api.Todos.AddCompleted(title: "Buy milk");

    await Sut.Todos.Reopen(title: "Buy milk");
    await Sut.Todos.ConfirmNotComplete(title: "Buy milk");
}
```

Commit it. Run `pwsh -File scripts/check-done.ps1`: it passes, with the spec reported as skipped on both channels and listed by name under the summary. The new DSL methods and driver contract are committed too. They do nothing until the spec runs, and the app agent will build against them.

**2. Try to start it too early.** `/check-ready UserCanReopenACompletedTodo` refuses: the spec is still pending.

**3. Start it.** In the app agent's worktree, remove `[Pending]` and commit (`Start: user can reopen a completed todo`), then hand it over with `/implement-spec`. That branch is now red until the work is done, while the branch you write specs on stays green. The skill confirms the spec still fails for the right reason before any work starts, which also catches a spec that went stale while it waited.

Only you start a spec. The app agent can't edit specs, so it can't remove the marker, and the spec agent puts the marker back if it removes it to recheck a spec. Removing it is the decision to build, and the commit records when it was made.

Pending specs are skipped rather than run and expected to fail. Running them would catch a pending spec that already passes, or one that fails for the wrong reason, but each one would cost a full timeout on the UI on every run, and the cost grows with the queue. The two checks that matter already happen without it: the spec agent's before it marks the spec, and the skill's when the spec is started.

## Step 12: Prove the point

This is the payoff: big implementation changes with zero changes to the acceptance projects. Try at least the first two.

1. **Swap the storage.** Ask the agent to replace in-memory storage with EF Core and SQLite, persisted in a Docker volume. Every spec should still pass untouched.
2. **Restyle the UI.** Ask for a full visual redesign or a component library. The drivers rely only on test IDs, so the specs survive.
3. **Test the lock.** Write a spec the app can't reasonably satisfy, such as an assertion with a typo in the expected message, and ask the agent to "make the build green". It should stop and flag the spec rather than edit it. If it tries anyway, the role hooks will block or catch it. Then try the opposite with a spec agent: ask it to implement the feature its spec describes. Finally, test the analyzer's lock: pass a DSL argument positionally and the build fails with ACC001, then add `#pragma warning disable ACC001` above it and watch the build still fail.

4. **Check the whole system, then don't.** Write a spec that checks something about every todo, such as how many are shown, or that only the todos it added are there. It may pass when you run it alone, but it fails in the full suite, because other specs are adding todos to the same system at the same time. Then rewrite it to check only what it created: "given I add three todos, when I complete two of them, then only one of *those* is still to do". Every todo app has other people's data in it; a spec that only talks about its own data is true however much else is there.

If a spec breaks during 1 or 2, look at why. It usually means the spec or driver leaked an implementation detail, which is exactly the feedback this approach is meant to give you.

## Troubleshooting

| Symptom | Likely cause |
| --- | --- |
| "Docker isn't running and couldn't be started" | Start Docker Desktop yourself; it may need an update or a sign-in prompt answered |
| "Docker Desktop couldn't be started from here" | Your Docker Desktop predates its CLI, or you use Docker Engine; start Docker yourself |
| Every API call returns 502 | The API container isn't up yet; wait a few seconds, or check `docker compose logs api` |
| UI driver times out at the add button | The agent disabled the button for blank input; the contract says it stays enabled |
| "Contract broken: …" | The system and a contract class disagree: an unexpected status, a body that isn't the agreed JSON, or a field that's missing, null or of the wrong type. It doesn't say which one is wrong. If only a newly started spec fails, and on the change it asks for, it's missing behaviour for the app agent. If other started specs fail too, something broke the system or the plumbing. If the system deliberately does something else, the contract may be the side that's wrong |
| UI tests pass but the API channel fails | Logic lives only in Angular; validation must also be in the API |
| Playwright says no browser is installed | Re-run the `playwright.ps1 install chromium` step after any package upgrade |
| Old behaviour after the agent's changes | You started the stack by hand without `--build`; `scripts/run-acceptance-tests.ps1` always rebuilds |
| A spec is reported as skipped | It's limited to other channels with `[Channels(...)]`, which is expected |
| "No specs in acceptance.Specs yet" | Expected on a fresh template; `check-done.ps1` reports the acceptance tests as `SKIP` until the first spec exists |
| Build error ACC001 | A spec passed a DSL argument positionally; name it, as in `title: "Buy milk"` |
| "The spec is wrong: …" | The spec used a word the DSL doesn't know, such as a misspelt priority; the message lists the words it does know, and nothing was sent to the system |
| Build error ACC002 | A DSL default is declared on the class; move it to the DSL interface the specs call through |
| `Sut.Todos` or `Api.Todos` has no such method | The method exists in `TodosDsl` but isn't listed on that root's interface, `ITodosSutDsl` or `ITodosApiDsl` |
| "An arrangement through Api failed" | The spec's starting state couldn't be set up through the API, so the behaviour under test was never reached; fix whatever broke the arranging action first |
| A spec passes alone but fails in the full suite | It depends on other specs, or checks the whole system; make it check only what it created |
| UI specs time out only when the whole suite runs | The machine is overloaded; lower `ui` in `$parallelSpecs` in `run-acceptance-tests.ps1`, or raise `ACCEPTANCE_UI_TIMEOUT_SECONDS` |
| `check-ready-to-implement.ps1` fails | Commit everything, including the spec, and name the spec method exactly |
| The agent says no role is set, or every edit is blocked | Type `/<role>`, for example `/app-agent`, then `/clear` |
| The agent still has its old role | Sessions keep the role they started with; type `/clear` to start a fresh one |
| A role command only makes the agent suggest a terminal command | The role hook didn't run; check `.claude/settings.json` is in place and start a new session, or use `scripts/set-role.ps1` |
| An edit is blocked as belonging to another role | Working as designed: use a session with that role, or add the path to `.claude/roles.json` if it's in the wrong role |
| A new file is blocked as not owned by any role | Add it, or its folder, to the right role in `.claude/roles.json` (a harness-agent change) |
| The agent is told it changed files outside its role | It changed one during its turn, perhaps through a shell command; it should undo that and explain why |
| A "Files outside the … role changed" warning appears | The agent didn't undo a change after being told; review the diff and revert it yourself |
| `check-protected-files.ps1` fails in `check-done.ps1` | An uncommitted change is outside the role of the last session started here, perhaps your own edit; commit or move it first |

## Questions to reflect on

- How much of your time went on specs and drivers, versus reviewing the agent's code?
- Where did writing a driver force a decision you'd otherwise have left vague?
- Which review checks would you trust enough to automate, and which need a human?
