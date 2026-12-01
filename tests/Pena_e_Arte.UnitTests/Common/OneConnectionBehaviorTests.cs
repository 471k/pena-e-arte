using FluentAssertions;
using MediatR;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;

namespace Pena_e_Arte.UnitTests.Common;

public record MarkedQuery : IRequest<string>, IHoldsOneConnection;

public record UnmarkedQuery : IRequest<string>;

public class OneConnectionBehaviorTests
{
    [Fact]
    public async Task Marked_HoldsTheConnectionAroundTheHandler_AndReleasesItAfter()
    {
        RecordingScope scope = new();
        OneConnectionBehavior<MarkedQuery, string> behavior = new(scope);

        string result = await behavior.Handle(new MarkedQuery(), _ =>
        {
            scope.Events.Add("handler");
            return Task.FromResult("ok");
        }, CancellationToken.None);

        result.Should().Be("ok");
        scope.Events.Should().Equal("hold", "handler", "release");
    }

    [Fact]
    public async Task Marked_ReleasesTheConnection_WhenTheHandlerThrows()
    {
        RecordingScope scope = new();
        OneConnectionBehavior<MarkedQuery, string> behavior = new(scope);

        Func<Task> act = () => behavior.Handle(
            new MarkedQuery(), _ => throw new InvalidOperationException("boom"), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
        scope.Events.Should().Equal("hold", "release");
    }

    [Fact]
    public async Task Unmarked_PassesStraightThrough_WithoutTouchingTheConnection()
    {
        RecordingScope scope = new();
        OneConnectionBehavior<UnmarkedQuery, string> behavior = new(scope);

        string result = await behavior.Handle(new UnmarkedQuery(), _ => Task.FromResult("ok"), CancellationToken.None);

        result.Should().Be("ok");
        scope.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Marked_PassesTheCancellationTokenToTheHold()
    {
        RecordingScope scope = new();
        OneConnectionBehavior<MarkedQuery, string> behavior = new(scope);
        using CancellationTokenSource cts = new();

        await behavior.Handle(new MarkedQuery(), _ => Task.FromResult("ok"), cts.Token);

        scope.LastToken.Should().Be(cts.Token);
    }

    private sealed class RecordingScope : IAppDbConnectionScope
    {
        public List<string> Events { get; } = [];
        public CancellationToken LastToken { get; private set; }

        public Task<IAsyncDisposable> HoldOpenAsync(CancellationToken ct)
        {
            LastToken = ct;
            Events.Add("hold");
            return Task.FromResult<IAsyncDisposable>(new Release(Events));
        }

        private sealed class Release(List<string> events) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                events.Add("release");
                return ValueTask.CompletedTask;
            }
        }
    }
}
