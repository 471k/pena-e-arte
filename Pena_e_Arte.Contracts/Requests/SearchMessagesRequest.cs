namespace Pena_e_Arte.Contracts.Requests;

/// <param name="Q">What to look for in the caller's own messages, 2 to 100 characters.</param>
public record SearchMessagesRequest(string Q);
