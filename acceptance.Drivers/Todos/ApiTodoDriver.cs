using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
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

    /// <summary>DELETE: 2xx.</summary>
    public static string TodoById(int id) => $"/api/todos/{id}";

    /// <summary>POST with no body: 2xx.</summary>
    public static string Complete(int id) => $"/api/todos/{id}/complete";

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
}

internal class ApiTodoDriver(HttpClient http) : ITodoDriver
{
    public Task<DriverResult> Add(string title) =>
        Add(new ApiTodoContract.NewTodo { Title = title });

    public Task<DriverResult> Add(string title, Priority priority) =>
        Add(new ApiTodoContract.NewTodo { Title = title, Priority = ApiTodoContract.Wire(priority) });

    public Task<DriverResult> Complete(string title) =>
        SendAbout(title, todo => http.PostAsync(ApiTodoContract.Complete(todo.Id), null));

    public Task<DriverResult> Delete(string title) =>
        SendAbout(title, todo => http.DeleteAsync(ApiTodoContract.TodoById(todo.Id)));

    public async Task<bool> IsShown(string title) =>
        await Find(title) is not null;

    public async Task<bool> IsComplete(string title) =>
        (await Find(title))?.Completed == true;

    public async Task<bool> HasPriority(string title, Priority priority) =>
        (await Find(title))?.Priority == ApiTodoContract.Wire(priority);

    public async Task<bool> IsGone(string title) =>
        await Find(title) is null;

    private Task<DriverResult> Add(ApiTodoContract.NewTodo todo) =>
        Send(() => http.PostAsJsonAsync(ApiTodoContract.Todos, todo), canBeRejected: true);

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
