using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Pena_e_Arte.API.Middleware;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Pena_e_Arte.IntegrationTests.Middleware;

// These tests swap the GLOBAL Log.Logger, so a test class running in parallel can log into the capturing sink while
// it is installed (seen in the nightly clock sweep on 30 Nov and 1 Dec 2026: "expected a single item"). Each test
// therefore asserts on its own message only, and the sink accepts writes from any thread.
public class RequestIdMiddlewareTests
{
    private sealed class CapturingSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();
        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);

        public List<LogEvent> WithMessage(string text) =>
            _events.Where(e => e.MessageTemplate.Text == text).ToList();
    }

    [Fact]
    public async Task InvokeAsync_PushesRequestIdOntoLogContext_VisibleToDownstreamLogCalls()
    {
        CapturingSink sink = new();
        Logger scopedLogger = new LoggerConfiguration().Enrich.FromLogContext().WriteTo.Sink(sink).CreateLogger();
        ILogger previous = Log.Logger;
        Log.Logger = scopedLogger;

        try
        {
            DefaultHttpContext context = new() { TraceIdentifier = "trace-abc-123" };

            RequestIdMiddleware middleware = new(_ =>
            {
                Log.Information("inside pipeline");
                return Task.CompletedTask;
            });

            await middleware.InvokeAsync(context);
        }
        finally
        {
            Log.Logger = previous;
            scopedLogger.Dispose();
        }

        List<LogEvent> events = sink.WithMessage("inside pipeline");
        events.Should().ContainSingle();
        events[0].Properties.Should().ContainKey("request_id");
        events[0].Properties["request_id"].ToString().Should().Contain("trace-abc-123");
    }

    [Fact]
    public async Task InvokeAsync_LogContextScopeDisposedAfterRequest_DoesNotLeakToLaterLogs()
    {
        CapturingSink sink = new();
        Logger scopedLogger = new LoggerConfiguration().Enrich.FromLogContext().WriteTo.Sink(sink).CreateLogger();
        ILogger previous = Log.Logger;
        Log.Logger = scopedLogger;

        try
        {
            DefaultHttpContext context = new() { TraceIdentifier = "trace-xyz" };
            RequestIdMiddleware middleware = new(_ => Task.CompletedTask);
            await middleware.InvokeAsync(context);

            Log.Information("after pipeline");
        }
        finally
        {
            Log.Logger = previous;
            scopedLogger.Dispose();
        }

        List<LogEvent> events = sink.WithMessage("after pipeline");
        events.Should().ContainSingle();
        events[0].Properties.Should().NotContainKey("request_id");
    }

    [Fact]
    public async Task InvokeAsync_CallsNext()
    {
        bool called = false;
        RequestIdMiddleware middleware = new(_ => { called = true; return Task.CompletedTask; });

        await middleware.InvokeAsync(new DefaultHttpContext());

        called.Should().BeTrue();
    }
}
