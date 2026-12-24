using NSubstitute;
using NSubstitute.Core;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Middleware;

/// <summary>A stand-in for Redis that answers the rate limiter's script: one count per key, in memory, within one window.</summary>
internal static class CountingRedis
{
    public static IConnectionMultiplexer Create()
    {
        IDatabase db = CountingDatabase();
        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object>()).ReturnsForAnyArgs(db);
        return redis;
    }

    private static IDatabase CountingDatabase()
    {
        Dictionary<string, long> counts = [];

        RedisResult Increment(CallInfo callInfo)
        {
            RedisKey[] keys = callInfo.ArgAt<RedisKey[]>(1);
            string key = keys[0].ToString()!;
            long count = counts.TryGetValue(key, out long existing) ? existing + 1 : 1;
            counts[key] = count;
            RedisResult[] resultArray = [RedisResult.Create(count), RedisResult.Create(60L)];
            return RedisResult.Create(resultArray, ResultType.Array);
        }

        IDatabase db = Substitute.For<IDatabase>();
        // Only the async path reaches Redis (AttemptAcquireCore declines without calling it, see
        // RateLimiterAsyncOnlyTests); the sync mock stays so a regression fails that test, not this one.
        db.ScriptEvaluate(
                Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>(), Arg.Any<CommandFlags>())
            .Returns(Increment);
        db.ScriptEvaluateAsync(
                Arg.Any<string>(), Arg.Any<RedisKey[]>(), Arg.Any<RedisValue[]>(), Arg.Any<CommandFlags>())
            .Returns(callInfo => Task.FromResult(Increment(callInfo)));
        return db;
    }
}
