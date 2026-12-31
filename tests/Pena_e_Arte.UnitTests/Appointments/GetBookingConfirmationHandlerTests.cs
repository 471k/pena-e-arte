using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.UnitTests.Appointments;

public class GetBookingConfirmationHandlerTests
{
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly INotificationPreferenceService _preferences = Substitute.For<INotificationPreferenceService>();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_AnswersWithThisStudiosSwitchForTheConfirmationEmail(bool switchedOn)
    {
        _tenant.StudioId.Returns(_studioId);
        // The other switches say the opposite: only the confirmation's own email counts.
        _preferences.IsEnabledAsync(Arg.Any<Guid>(), Arg.Any<NotificationType>(), Arg.Any<NotificationChannel>(), Arg.Any<CancellationToken>())
            .Returns(!switchedOn);
        _preferences.IsEnabledAsync(_studioId, NotificationType.AppointmentConfirmed, NotificationChannel.Email, Arg.Any<CancellationToken>())
            .Returns(switchedOn);

        BookingConfirmationResponse result = await new GetBookingConfirmationHandler(_tenant, _preferences)
            .Handle(new GetBookingConfirmationQuery(), default);

        result.EmailsClient.Should().Be(switchedOn);
    }
}
