using FluentAssertions;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.UnitTests.Helpers;

/// <summary>
/// A new artist starts with the studio's open days (Phi, 23 Dec 2026). Three commands create an artist; each is checked
/// with the same hours.
/// </summary>
internal static class StartingSchedule
{
    /// <summary>The studio is open on Monday 10:00–19:00 and closed on Sunday; another studio is open on Tuesday.</summary>
    public static async Task SeedHoursAsync(FakeDbContext db, Guid studioId, Guid otherStudioId)
    {
        db.StudioHours.AddRange(
            Hours(studioId, DayOfWeek.Monday, 10, 19, isOpen: true),
            Hours(studioId, DayOfWeek.Sunday, 9, 18, isOpen: false),
            Hours(otherStudioId, DayOfWeek.Tuesday, 7, 23, isOpen: true));
        await db.SaveChangesAsync();
    }

    /// <summary>The one artist in the database works on that Monday, and on no other day.</summary>
    public static void ShouldBeTheOpenDay(FakeDbContext db, Guid studioId)
    {
        ArtistSchedule day = db.ArtistSchedules.Should().ContainSingle().Subject;
        day.ArtistId.Should().Be(db.Artists.Single().Id);
        day.StudioId.Should().Be(studioId);
        day.DayOfWeek.Should().Be(DayOfWeek.Monday);
        day.StartTime.Should().Be(TimeSpan.FromHours(10));
        day.EndTime.Should().Be(TimeSpan.FromHours(19));
        day.IsAvailable.Should().BeTrue();
    }

    private static StudioHours Hours(Guid studioId, DayOfWeek day, int from, int to, bool isOpen) =>
        new() { StudioId = studioId, DayOfWeek = day, StartTime = TimeSpan.FromHours(from), EndTime = TimeSpan.FromHours(to), IsOpen = isOpen };
}
