using System.Text.RegularExpressions;
using Microsoft.Playwright;
using acceptance.Core.Drivers;

namespace acceptance.Todos.Drivers;

/// <summary>
/// The <c>data-testid</c> attributes and data attributes the UI must expose
/// for todos. Nothing here depends on CSS classes or layout.
/// </summary>
internal static class UiTodoContract
{
    /// <summary>The page that shows the todos and adds new ones.</summary>
    public const string Page = "/";

    /// <summary>Text input for a new todo's title.</summary>
    /// <remarks><para>Must react to each input event, not only to submitting.</para></remarks>
    public const string NewTodoTitle = "new-todo-title";

    /// <summary>Select for a new todo's priority, with an option for each priority's <see cref="Value"/>.</summary>
    public const string NewTodoPriority = "new-todo-priority";

    /// <summary>Button that submits the new todo.</summary>
    /// <remarks>
    /// <para>Must show the new todo without a reload.</para>
    /// <para>Must stay enabled: a rejected todo shows <see cref="ErrorMessage"/> instead.</para>
    /// </remarks>
    public const string AddTodo = "add-todo";

    /// <summary>Shown while the title being typed is too long, before the todo is submitted.</summary>
    public const string TitleTooLongWarning = "title-too-long-warning";

    /// <summary>The list of todos.</summary>
    public const string TodoList = "todo-list";

    /// <summary>On the <see cref="TodoList"/> once the todos have been fetched.</summary>
    /// <remarks><para>Must not be set until the fetched todos are shown, so a todo that isn't shown is really gone.</para></remarks>
    public const string Loaded = "[data-loaded='true']";

    /// <summary>One per todo.</summary>
    public const string TodoItem = "todo-item";

    /// <summary>Inside a <see cref="TodoItem"/>, holding exactly the todo's title.</summary>
    public const string TodoTitle = "todo-title";

    /// <summary>Control inside a <see cref="TodoItem"/> that marks it complete.</summary>
    /// <remarks><para>Must show the todo as complete without a reload.</para></remarks>
    public const string CompleteTodo = "complete-todo";

    /// <summary>Control inside a <see cref="TodoItem"/> that deletes it.</summary>
    /// <remarks><para>Must remove the todo without a reload.</para></remarks>
    public const string DeleteTodo = "delete-todo";

    /// <summary>On a <see cref="TodoItem"/> once the todo is complete.</summary>
    public const string Completed = "[data-completed='true']";

    /// <summary>On a <see cref="TodoItem"/>: its priority, as <c>data-priority</c>.</summary>
    public static string HasPriority(Priority priority) => $"[data-priority='{Value(priority)}']";

    /// <summary>How the UI spells each priority.</summary>
    public static string Value(Priority priority) => priority switch
    {
        Priority.Low => "low",
        Priority.Normal => "normal",
        Priority.High => "high",
        _ => throw new ArgumentOutOfRangeException(nameof(priority)),
    };

    /// <summary>Shown when the last action was rejected, holding the reason.</summary>
    public const string ErrorMessage = "error-message";
}

internal class UiTodoDriver(IPage page) : ITodoDriver, ITodoEntryDriver
{
    public async Task<DriverResult> Add(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        await page.GetByTestId(UiTodoContract.NewTodoTitle).FillAsync(title);
        await page.GetByTestId(UiTodoContract.AddTodo).ClickAsync();
        return await Outcome(LocateTodo(title));
    }

    public async Task<DriverResult> Add(string title, Priority priority)
    {
        await page.GotoAsync(UiTodoContract.Page);
        await page.GetByTestId(UiTodoContract.NewTodoTitle).FillAsync(title);
        await page.GetByTestId(UiTodoContract.NewTodoPriority).SelectOptionAsync(UiTodoContract.Value(priority));
        await page.GetByTestId(UiTodoContract.AddTodo).ClickAsync();
        return await Outcome(LocateTodo(title));
    }

    public async Task<DriverResult> Complete(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        await LocateTodo(title).GetByTestId(UiTodoContract.CompleteTodo).ClickAsync();
        return await Outcome(LocateCompletedTodo(title));
    }

    public async Task<DriverResult> Delete(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        var todo = LocateTodo(title);
        await todo.GetByTestId(UiTodoContract.DeleteTodo).ClickAsync();
        return await OutcomeOfRemoving(todo);
    }

    public async Task<bool> IsShown(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        return await Eventually(LocateTodo(title));
    }

    public async Task<bool> IsComplete(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        return await Eventually(LocateCompletedTodo(title));
    }

    public async Task<bool> HasPriority(string title, Priority priority)
    {
        await page.GotoAsync(UiTodoContract.Page);
        return await Eventually(
            LocateTodo(title).And(page.Locator(UiTodoContract.HasPriority(priority))));
    }

    public async Task<bool> IsGone(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        await page.GetByTestId(UiTodoContract.TodoList).And(page.Locator(UiTodoContract.Loaded))
            .WaitForAsync(new() { State = WaitForSelectorState.Attached });
        return await Eventually(LocateTodo(title), WaitForSelectorState.Hidden);
    }

    // FillAsync fires an input event, which is what the title input listens to.
    public async Task TypeTitle(string title)
    {
        await page.GotoAsync(UiTodoContract.Page);
        await page.GetByTestId(UiTodoContract.NewTodoTitle).FillAsync(title);
    }

    public Task<bool> IsTitleTooLongWarningShown() =>
        Eventually(page.GetByTestId(UiTodoContract.TitleTooLongWarning));

    // Waits for a yes, so a no takes the full timeout: to check that something
    // is absent, wait for it to be hidden instead of negating this.
    private static async Task<bool> Eventually(
        ILocator locator, WaitForSelectorState state = WaitForSelectorState.Visible)
    {
        var result = await DriverResult.TryCatchAsync<TimeoutException>(
            () => locator.WaitForAsync(new() { State = state }));
        return !result.IsFailed;
    }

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

    private async Task<DriverResult> OutcomeOfRemoving(ILocator todo)
    {
        if (await Eventually(todo, WaitForSelectorState.Hidden))
            return DriverResult.Okay;

        var error = page.GetByTestId(UiTodoContract.ErrorMessage);
        return await error.IsVisibleAsync()
            ? DriverResult.Fail(await error.InnerTextAsync())
            : DriverResult.Fail("Timed out waiting for the todo to be removed");
    }

    private async Task<DriverResult> Outcome(ILocator success)
    {
        var error = page.GetByTestId(UiTodoContract.ErrorMessage);
        var result = await DriverResult.TryCatchAsync<TimeoutException>(
            () => success.Or(error).First.WaitForAsync()
        );

        if (result.IsFailed)
            return DriverResult.Fail("Timed out waiting for either success or error");

        return await error.IsVisibleAsync()
            ? DriverResult.Fail(await error.InnerTextAsync())
            : DriverResult.Okay;
    }
}
