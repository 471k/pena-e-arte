using System.Reflection;
using FluentAssertions;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Application.Reports.Queries;
using Pena_e_Arte.Application.Studios.Queries;

namespace Pena_e_Arte.UnitTests.Common;

/// <summary>
/// The named list of requests that hold one database connection for the whole handler
/// (docs/claude/architecture.md, "One database connection per marked handler"). Every mark is a reviewed decision that
/// the handler only reads the database: a new mark must be added here and to that list, and the requests rejected for
/// an external call must stay unmarked.
/// </summary>
public class HoldsOneConnectionMarkerTests
{
    public static readonly Type[] Marked =
    [
        typeof(GetPublicStudioQuery),
        typeof(GetOwnerExceptionsQuery),
        typeof(GetPublicAvailableSlotsQuery),
        typeof(CheckPublicSlotAvailabilityQuery),
        typeof(GetMyStudioQuery),
        typeof(GetPublicArtistQuery),
        typeof(GetRevenueSummaryQuery),
        typeof(GetStudioReviewsQuery),
        typeof(GetArtistReviewsQuery),
        typeof(GetPortfolioImageReviewsQuery),
        typeof(GetNearbyStudiosQuery),
        typeof(GetPublicArtistInstagramPostsQuery),
    ];

    /// <summary>Rejected on 1 Dec and re-checked on 10 Dec: each makes an external call or writes.</summary>
    public static readonly Type[] NeverMarked =
    [
        typeof(GetPortfolioFeedQuery),            // Redis MGET of view counts between its queries
        typeof(GetSharedDesignQuery),             // writes (SaveChanges) and uses the storage service
        typeof(GetPresignedGuestUploadUrlQuery),  // object storage presign, plan limits and a job enqueue
        typeof(GetVisitorGeoQuery),               // GeoIP lookup
        typeof(GetLatestEurAllRateQuery),         // exchange-rate provider
    ];

    public static TheoryData<Type> MarkedRequests() => ToTheoryData(Marked);

    public static TheoryData<Type> NeverMarkedRequests() => ToTheoryData(NeverMarked);

    [Theory]
    [MemberData(nameof(MarkedRequests))]
    public void NamedRequest_ImplementsTheMarker(Type request)
    {
        typeof(IHoldsOneConnection).IsAssignableFrom(request).Should().BeTrue(
            $"{request.Name} is on the named list of requests that hold one connection");
    }

    [Theory]
    [MemberData(nameof(NeverMarkedRequests))]
    public void RequestWithAnExternalCallOrAWrite_DoesNotImplementTheMarker(Type request)
    {
        typeof(IHoldsOneConnection).IsAssignableFrom(request).Should().BeFalse(
            $"{request.Name} would hold a pool slot through an external call or a write");
    }

    [Fact]
    public void EveryMarkedRequestInTheApplication_IsOnTheNamedList()
    {
        Assembly application = typeof(IHoldsOneConnection).Assembly;

        List<Type> marked = application.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IHoldsOneConnection).IsAssignableFrom(t))
            .ToList();

        marked.Should().BeEquivalentTo(Marked,
            "a new mark must be reviewed for external calls and named here and in architecture.md");
    }

    private static TheoryData<Type> ToTheoryData(IEnumerable<Type> types)
    {
        TheoryData<Type> data = new();
        foreach (Type type in types)
            data.Add(type);
        return data;
    }
}
