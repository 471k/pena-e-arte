namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// S4-auto: an upgrade of a POK card plan is charged to the card POK saved for the studio's current subscription, with
/// no checkout page (<see cref="PokSavedCardUpgrade"/>). Read from <c>PokSubscriptions:SavedCardPlanChangeEnabled</c>;
/// <b>off in every environment</b> until Phi switches it on. Off = a plan change behaves exactly as before.
/// </summary>
public interface ISavedCardPlanChange
{
    bool Enabled { get; }
}
