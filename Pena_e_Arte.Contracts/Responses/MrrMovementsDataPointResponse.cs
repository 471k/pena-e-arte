namespace Pena_e_Arte.Contracts.Responses;

/// <summary>One calendar month of recorded MRR movement. Contraction and Churn are negative.
/// All zeros for months that predate the revenue ledger (no movement data is reconstructable).
/// <para>The amounts beside <paramref name="Month"/> are euros; <paramref name="Lek"/> (MRR2, 11 Dec 2026) holds the same
/// ones in lek, never converted. <paramref name="CurrencyChange"/> is customers moving between the two: negative in the
/// currency they left, positive in the one they joined. It is part of <paramref name="Net"/>.</para></summary>
public record MrrMovementsDataPointResponse(
    string Month,
    decimal New,
    decimal Expansion,
    decimal Reactivation,
    decimal Contraction,
    decimal Churn,
    decimal Net,
    decimal CurrencyChange = 0m,
    MrrMovementAmountsResponse? Lek = null);

/// <summary>One month's movements in one currency. See <see cref="MrrMovementsDataPointResponse"/>.</summary>
public record MrrMovementAmountsResponse(
    decimal New,
    decimal Expansion,
    decimal Reactivation,
    decimal Contraction,
    decimal Churn,
    decimal Net,
    decimal CurrencyChange);
