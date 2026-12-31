using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;

namespace Pena_e_Arte.UnitTests.Appointments;

// Mirrors ClientEndpointsAuthorizationTests — mapping endpoints registers routing metadata only,
// so a real HTTP host/JWT isn't needed to assert which authorization policy a route carries.
public class AppointmentEndpointsAuthorizationTests
{
    private static WebApplication BuildApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(Substitute.For<ISender>());
        builder.Services.AddAuthorization();
        WebApplication app = builder.Build();
        app.MapAppointmentEndpoints();
        return app;
    }

    [Fact]
    public void ExportAppointmentsCsvEndpoint_RequiresOwnerOnlyPolicy()
    {
        using WebApplication app = BuildApp();

        RouteEndpoint endpoint = FindEndpoint(app, "GET", "/api/v1/appointments/export.csv");

        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Should().ContainSingle(a => a.Policy == "OwnerOnly");
    }

    [Fact]
    public void ExportAppointmentsCsvEndpoint_DoesNotCollideWithGetAppointmentsRoute()
    {
        using WebApplication app = BuildApp();

        FindEndpoint(app, "GET", "/api/v1/appointments/export.csv");
        FindEndpoint(app, "GET", "/api/v1/appointments/");
    }

    [Fact]
    public void GetMyAppointmentEndpoint_RequiresClientAndAbovePolicy()
    {
        using WebApplication app = BuildApp();

        RouteEndpoint endpoint = FindEndpoint(app, "GET", "/api/v1/appointments/mine/{id:guid}");

        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Should().ContainSingle(a => a.Policy == "ClientAndAbove");
    }

    [Fact]
    public void StaffGetAppointmentEndpoint_StaysArtistAndAbove()
    {
        using WebApplication app = BuildApp();

        RouteEndpoint endpoint = FindEndpoint(app, "GET", "/api/v1/appointments/{id:guid}");

        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Should().ContainSingle(a => a.Policy == "ArtistAndAbove");
    }

    // STAFF-BOOKING: read by the staff booking form, and not mistaken for an appointment's id.
    [Fact]
    public void BookingConfirmationEndpoint_IsForStaffOnly()
    {
        using WebApplication app = BuildApp();

        RouteEndpoint endpoint = FindEndpoint(app, "GET", "/api/v1/appointments/booking-confirmation");

        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Should().ContainSingle(a => a.Policy == "ArtistAndAbove");
    }

    private static RouteEndpoint FindEndpoint(WebApplication app, string method, string pattern) =>
        ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(ds => ds.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e =>
                e.RoutePattern.RawText == pattern &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) ?? false));
}
