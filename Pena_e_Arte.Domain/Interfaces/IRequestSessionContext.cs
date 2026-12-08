namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>
/// PB3: what the current request says about the device it comes from. The session id is the access token's
/// <c>sid</c> claim (absent on a token issued before sessions existed, and on an impersonation token).
/// </summary>
public interface IRequestSessionContext
{
    Guid? SessionId { get; }

    /// <summary>Browser and system, for example "Chrome on Windows"; "Unknown device" when the request says nothing.</summary>
    string DeviceLabel { get; }

    /// <summary>A coarse prefix of the caller's address (see <see cref="Services.SessionDevice.IpPrefix"/>); never the address.</summary>
    string? IpPrefix { get; }
}
