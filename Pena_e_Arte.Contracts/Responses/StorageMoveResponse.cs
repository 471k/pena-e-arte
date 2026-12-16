namespace Pena_e_Arte.Contracts.Responses;

/// <summary>What a run of the private-storage move found and did. Counts only: no key, address or studio.</summary>
/// <param name="Rows">Stored values that name a file this run is about (one row can hold several).</param>
/// <param name="Files">The distinct files behind them, plus industry reports, which no row names.</param>
/// <param name="Copied">Files copied to the other bucket, or that a dry run would copy.</param>
/// <param name="AlreadyCopied">Files that were in the other bucket before this run.</param>
/// <param name="Missing">Files in neither bucket. Their rows are left as they are.</param>
/// <param name="KeptPublic">Files a portfolio or profile also shows, so they stay public.</param>
/// <param name="RowsUpdated">Stored values rewritten, or that a dry run would rewrite.</param>
/// <param name="PublicCopiesDeleted">Public copies deleted, or that a dry run would delete.</param>
/// <param name="Orphans">Public files of these kinds that no row names. Never moved or deleted.</param>
/// <param name="Bytes">The size of the files in <paramref name="Copied"/>.</param>
/// <param name="StoppedBecause">Why the run stopped early; null when it finished.</param>
/// <param name="Kinds">Rows and files per kind of file, by folder name.</param>
public record StorageMoveResponse(
    int Step,
    string Mode,
    int Rows,
    int Files,
    int Copied,
    int AlreadyCopied,
    int Missing,
    int KeptPublic,
    int RowsUpdated,
    int PublicCopiesDeleted,
    int Orphans,
    long Bytes,
    string? StoppedBecause,
    List<StorageMoveKindResponse> Kinds);

public record StorageMoveKindResponse(string Kind, int Rows, int Files);
