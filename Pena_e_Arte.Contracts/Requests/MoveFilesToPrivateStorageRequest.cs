namespace Pena_e_Arte.Contracts.Requests;

/// <param name="Step">1: consent forms, client photos, booking photos, conduct-report files. 2: designs, feedback
/// files, industry reports.</param>
/// <param name="Mode">"DryRun" (counts only), "Move", or "Reverse" (see the rollback runbook).</param>
public record MoveFilesToPrivateStorageRequest(int Step, string Mode);
