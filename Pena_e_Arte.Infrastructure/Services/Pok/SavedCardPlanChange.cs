using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing.PokSubscriptions;

namespace Pena_e_Arte.Infrastructure.Services.Pok;

/// <summary>Reads <see cref="PokSubscriptionOptions.SavedCardPlanChangeEnabled"/> (S4-auto; false unless set).</summary>
public sealed class SavedCardPlanChange(IOptions<PokSubscriptionOptions> options) : ISavedCardPlanChange
{
    public bool Enabled => options.Value.SavedCardPlanChangeEnabled;
}
