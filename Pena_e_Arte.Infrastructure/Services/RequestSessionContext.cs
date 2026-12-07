using Microsoft.AspNetCore.Http;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// PB3: the current request's device, read from the HTTP context. Outside a request (a background job) there is no
/// session, the device is unknown and there is no prefix.
/// </summary>
public class RequestSessionContext(IHttpContextAccessor httpContextAccessor, IUserAgentParser userAgentParser)
    : IRequestSessionContext
{
    public Guid? SessionId =>
        Guid.TryParse(httpContextAccessor.HttpContext?.User.FindFirst(RefreshTokens.SessionIdClaim)?.Value, out Guid id)
            ? id
            : null;

    public string DeviceLabel
    {
        get
        {
            HttpContext? http = httpContextAccessor.HttpContext;
            if (http is null) return SessionDevice.Unknown;

            (string? _, string? browser, string? os) = userAgentParser.Parse(http.Request.Headers.UserAgent);
            return SessionDevice.Label(browser, os);
        }
    }

    // RemoteIpAddress is the real client address: ForwardedHeadersMiddleware has already resolved the proxy chain.
    public string? IpPrefix => SessionDevice.IpPrefix(httpContextAccessor.HttpContext?.Connection.RemoteIpAddress);
}
