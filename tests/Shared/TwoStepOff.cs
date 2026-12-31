using NSubstitute;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Tests.Shared;

/// <summary>AUTH-SECOND-STEP: an account without two-step sign-in, for tests that are about something else.</summary>
public static class TwoStepOff
{
    public static ITwoStepService Create()
    {
        ITwoStepService service = Substitute.For<ITwoStepService>();
        service.GetStatusAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(new TwoStepStatus(false, null, 0));
        return service;
    }
}
