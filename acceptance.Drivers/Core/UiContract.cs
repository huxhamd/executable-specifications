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
