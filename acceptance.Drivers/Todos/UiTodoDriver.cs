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
