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
