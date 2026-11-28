namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>A clock the test moves by hand, for code that takes a TimeProvider.</summary>
public sealed class TestClock(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow() => UtcNow;
}
