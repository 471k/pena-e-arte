using FluentAssertions;
using Pena_e_Arte.Application.Legal;

namespace Pena_e_Arte.UnitTests.Legal;

// PRIVACY-NOTICE §5.2 (24 Dec 2026): seven full days between the last email and the change, counted in Tirana.
public class PolicyNoticeScheduleTests
{
    [Fact]
    public void InWinter_BothMomentsAreMidnightInTirana()
    {
        PolicyNoticeSchedule schedule = new(new DateOnly(2027, 1, 5));

        schedule.EffectiveAtUtc.Should().Be(new DateTime(2027, 1, 4, 23, 0, 0, DateTimeKind.Utc));
        schedule.EmailDeadlineUtc.Should().Be(new DateTime(2026, 12, 28, 23, 0, 0, DateTimeKind.Utc));
        schedule.EmailDeadlineUtc.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void WhenTheClocksChangeInBetween_BothAreStillMidnight()
    {
        // Summer time starts on 28 March 2027: the deadline is in winter time, the change day in summer time.
        PolicyNoticeSchedule schedule = new(new DateOnly(2027, 4, 1));

        schedule.EmailDeadlineUtc.Should().Be(new DateTime(2027, 3, 24, 23, 0, 0, DateTimeKind.Utc));
        schedule.EffectiveAtUtc.Should().Be(new DateTime(2027, 3, 31, 22, 0, 0, DateTimeKind.Utc));
    }

    [Theory]
    [InlineData(0, "2027-01-04")]
    [InlineData(1, "2027-01-05")]
    [InlineData(40, "2027-01-05")]
    [InlineData(41, "2027-01-06")]
    [InlineData(400, "2027-01-14")]
    public void TheEarliestDate_LeavesTheSendingDaysAndThenSevenDays(int accounts, string expected)
    {
        DateOnly earliest = PolicyNoticeSchedule.EarliestEffectiveDate(accounts, 40, new DateOnly(2026, 12, 28));

        earliest.Should().Be(DateOnly.ParseExact(expected, "yyyy-MM-dd"));
    }

    [Theory]
    [InlineData(2026, 12, 28)] // winter
    [InlineData(2027, 3, 26)]  // over the change to summer time
    [InlineData(2027, 7, 1)]   // summer
    [InlineData(2027, 10, 29)] // over the change to winter time
    public void WithTheEarliestDate_TheLastSendingDayStillHasTimeToSend(int year, int month, int dayOfMonth)
    {
        DateOnly firstDay = new(year, month, dayOfMonth);
        foreach (int accounts in new[] { 1, 40, 41, 400 })
        {
            PolicyNoticeSchedule schedule = new(PolicyNoticeSchedule.EarliestEffectiveDate(accounts, 40, firstDay));
            int days = (accounts + 39) / 40;
            DateTime lastDay = firstDay.AddDays(days - 1).ToDateTime(new TimeOnly(21, 0), DateTimeKind.Utc);

            schedule.EmailDeadlineUtc.Should().BeAfter(lastDay, "{0} accounts go out on {1} days", accounts, days);
            schedule.EmailDeadlineUtc.Should().BeBefore(lastDay.AddDays(1), "one day fewer is not enough and one more is not needed");
        }
    }
}
