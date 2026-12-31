using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using StackExchange.Redis;

namespace Pena_e_Arte.Infrastructure.Services.TwoStep;

/// <summary>
/// <see cref="ITwoStepTickets"/> in Redis: one hash for each ticket (<c>second-step:{sha256}</c>) with whose it is, how the
/// first step was done, the device, a hash of the account's security stamp, and the tries so far. Redis never holds the
/// ticket itself, so a look into it opens nothing.
/// <para>Unlike <see cref="RedisSignInPace"/> it doesn't let a request go ahead when Redis is away: that would be a way
/// round the second step.</para>
/// </summary>
public sealed class RedisTwoStepTickets(IConnectionMultiplexer redis, ILogger<RedisTwoStepTickets> logger) : ITwoStepTickets
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    private const string User = "u";
    private const string First = "f";
    private const string Device = "d";
    private const string Account = "a";
    private const string Tries = "n";

    // Counts only while the ticket is there: HINCRBY on a missing key would make one that never ends.
    private const string CountScript = """
        if redis.call('EXISTS', KEYS[1]) == 0 then return -1 end
        return tonumber(ARGV[2]) - redis.call('HINCRBY', KEYS[1], ARGV[1], 1)
        """;

    // One command sets the values and their end, so a ticket without an end can't be left behind.
    private const string IssueScript = """
        redis.call('HSET', KEYS[1], ARGV[1], ARGV[2], ARGV[3], ARGV[4], ARGV[5], ARGV[6], ARGV[7], ARGV[8])
        return redis.call('PEXPIRE', KEYS[1], ARGV[9])
        """;

    public async Task<string> IssueAsync(TwoStepTicket ticket, CancellationToken ct)
    {
        string text = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        await AskAsync(db => db.ScriptEvaluateAsync(IssueScript, [Key(text)],
        [
            User, ticket.UserId.ToString("N"), First, (int)ticket.FirstStep, Device, ticket.DeviceLabel, Account, ticket.Account,
            (long)TwoStepRules.TicketLifetime.TotalMilliseconds,
        ]), ct);
        return text;
    }

    public async Task<TwoStepTicket?> ReadAsync(string ticket, CancellationToken ct)
    {
        RedisValue[] values = await AskAsync(db => db.HashGetAsync(Key(ticket), [User, First, Device, Account]), ct);
        return Guid.TryParse(values[0].ToString(), out Guid userId) && values[1].TryParse(out int first)
            ? new TwoStepTicket(userId, (FirstStep)first, values[2].ToString(), values[3].ToString())
            : null;
    }

    public async Task<int?> CountTryAsync(string ticket, CancellationToken ct)
    {
        int left = (int)await AskAsync(db => db.ScriptEvaluateAsync(CountScript, [Key(ticket)], [Tries, TwoStepRules.MaxTriesPerTicket]), ct);
        return left >= 0 ? left : null;
    }

    public Task<bool> TakeAsync(string ticket, CancellationToken ct) => AskAsync(db => db.KeyDeleteAsync(Key(ticket)), ct);

    internal static RedisKey Key(string ticket) =>
        $"second-step:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ticket)))}";

    private async Task<T> AskAsync<T>(Func<IDatabase, Task<T>> question, CancellationToken ct)
    {
        try
        {
            return await question(redis.GetDatabase()).WaitAsync(Timeout, ct);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            logger.LogError("The second step of a sign-in can't be asked for: Redis unavailable ({ErrorType})", ex.GetType().Name);
            // TODO(marketing): the sentence.
            throw new ServiceUnavailableException("Signing in doesn't work right now. Try again in a minute.");
        }
    }
}
