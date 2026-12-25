using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Constants;

namespace Pena_e_Arte.SupportEval;

/// <summary>
/// For the load test: the whole API on a real port, with the real MySQL, Redis, limits, search and checks. Only the
/// provider is a stand-in that takes as long as the real one did, so 50 people at once cost nothing.
/// </summary>
internal static class StandIn
{
    private const string Database = "pena_support_load";
    private const string LocalSigningKey = "local-load-test-only-not-a-real-signing-key-012345";

    public static async Task ServeAsync(int port, int seconds, string folder)
    {
        foreach ((string name, string value) in new Dictionary<string, string>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Development",
            ["ConnectionStrings__Default"] =
                $"Server=127.0.0.1;Port=3306;Database={Database};User=root;Password=root;SslMode=None;AllowPublicKeyRetrieval=true;Allow User Variables=true",
            ["Redis__ConnectionString"] = "localhost:6379,defaultDatabase=9",
            ["Jwt__SecretKey"] = LocalSigningKey,
            ["Jwt__Issuer"] = "local",
            ["Jwt__Audience"] = "local",
            ["App__BaseUrl"] = "http://localhost:5173",
            ["Cors__AllowedOrigins__0"] = "http://localhost:5173",
            ["Hangfire__DashboardUsername"] = "x",
            ["Hangfire__DashboardPassword"] = "x",
            ["VirtualSupport__Enabled"] = "true",
            ["VirtualSupport__GuestEnabled"] = "true",
            ["VirtualSupport__ApiKey"] = "stand-in",
        })
            Environment.SetEnvironmentVariable(name, value);

        // Fifty owners of fifty studios: a studio's month is 300 questions, and nobody may send more than ten a minute.
        await File.WriteAllTextAsync(Path.Combine(folder, "load-tokens.json"),
            JsonSerializer.Serialize(Enumerable.Range(0, 50).Select(_ => Token()).ToList()));

        await using Api api = new();
        api.UseKestrel(port);
        api.StartServer();
        Console.WriteLine($"listening on http://127.0.0.1:{port} for {seconds} s");
        await Task.Delay(TimeSpan.FromSeconds(seconds));
    }

    private static string Token() => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
        issuer: "local", audience: "local",
        claims:
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Role, SupportAudiences.Owner),
            new Claim("tenant_id", Guid.NewGuid().ToString()),
        ],
        expires: DateTime.UtcNow.AddHours(1),
        signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(LocalSigningKey)), SecurityAlgorithms.HmacSha256)));

    /// <summary>Any type of the API names its assembly; this project has a Program of its own.</summary>
    private sealed class Api : WebApplicationFactory<ExceptionMiddleware>
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) =>
            builder.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Scoped<ISupportModelClient, SlowModel>()));
    }

    /// <summary>Between 1.2 and 3 seconds, as Haiku 5.5 took on staging, and always the same sensible answer.</summary>
    private sealed class SlowModel : ISupportModelClient
    {
        private const string Answer =
            """{"citedSectionIds":["S1"],"outcome":"answered","blocks":[{"kind":"paragraph","items":[[{"text":"Here's how it works.","bold":false,"link":null}]]}],"suggestedRoute":null,"suggestedTarget":null}""";

        public bool TakesPictures => true;

        public async Task<SupportModelReply> AskAsync(string system, string user, SupportPicture? picture = null)
        {
            await Task.Delay(Random.Shared.Next(1200, 3000));
            return new SupportModelReply(true, Answer, new SupportTokens(3000, 150, 0, 0));
        }
    }
}
