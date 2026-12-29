namespace acceptance.Core.Drivers;

internal class ContractViolationException(string message)
    : Exception($"Contract broken: {message}");
