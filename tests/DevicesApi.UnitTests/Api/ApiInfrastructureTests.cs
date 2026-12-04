using System.Diagnostics;
using System.Diagnostics.Metrics;
using DevicesApi.Api;
using DevicesApi.Api.ErrorHandling;
using DevicesApi.Api.Hosting;
using DevicesApi.Application.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenTelemetry.Trace;

namespace DevicesApi.UnitTests.Api;

public class ApiInfrastructureTests
{
    private static (GlobalExceptionHandler Handler, CapturingProblemDetailsService Problems, ApiMetrics Metrics) CreateHandler()
    {
        var problems = new CapturingProblemDetailsService();
        var metrics = new ApiMetrics(new SimpleMeterFactory());
        var handler = new GlobalExceptionHandler(problems, metrics, NullLogger<GlobalExceptionHandler>.Instance);
        return (handler, problems, metrics);
    }

    [Fact]
    public async Task Client_cancellation_sets_499_and_writes_no_problem_details()
    {
        var (handler, problems, _) = CreateHandler();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var context = new DefaultHttpContext { RequestAborted = cts.Token };

        var handled = await handler.TryHandleAsync(context, new OperationCanceledException(), CancellationToken.None);

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(GlobalExceptionHandler.ClientClosedRequest);
        problems.LastWritten.ShouldBeNull();
    }

    [Fact]
    public async Task Internal_cancellation_is_returned_as_opaque_500()
    {
        var (handler, problems, _) = CreateHandler();
        var context = new DefaultHttpContext();

        var handled = await handler.TryHandleAsync(context, new OperationCanceledException("internal timeout"), CancellationToken.None);

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        problems.LastWritten.ShouldNotBeNull();
        problems.LastWritten.ProblemDetails.Title.ShouldBe("An unexpected error occurred.");
        problems.LastWritten.ProblemDetails.Detail.ShouldBeNull();
    }

    [Fact]
    public async Task Concurrency_conflict_maps_to_409_and_records_metric()
    {
        var (handler, problems, _) = CreateHandler();
        var context = new DefaultHttpContext();

        var conflictCount = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == ApiMetrics.MeterName && instrument.Name == "devices.concurrency_conflicts")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => conflictCount += value);
        listener.Start();

        var handled = await handler.TryHandleAsync(context, new ConcurrencyConflictException(), CancellationToken.None);

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        problems.LastWritten.ShouldNotBeNull();
        problems.LastWritten.ProblemDetails.Title.ShouldBe("Concurrent modification.");
        problems.LastWritten.ProblemDetails.Detail!.ShouldContain("If-Match");
        problems.LastWritten.ProblemDetails.Extensions.ContainsKey("rule").ShouldBeFalse();
        conflictCount.ShouldBe(1);
    }

    [Fact]
    public async Task Shutdown_health_check_turns_unhealthy_when_host_is_stopping()
    {
        using var stopping = new CancellationTokenSource();
        var lifetime = Substitute.For<IHostApplicationLifetime>();
        lifetime.ApplicationStopping.Returns(stopping.Token);
        var check = new ShutdownHealthCheck(lifetime);
        var context = new HealthCheckContext();

        (await check.CheckHealthAsync(context)).Status.ShouldBe(HealthStatus.Healthy);

        stopping.Cancel();

        var after = await check.CheckHealthAsync(context);
        after.Status.ShouldBe(HealthStatus.Unhealthy);
        after.Description.ShouldBe("Shutting down.");
    }

    [Fact]
    public void Background_database_sampler_drops_root_and_unrecorded_local_client_spans()
    {
        var sampler = new DropBackgroundDatabaseRootsSampler();
        var traceId = ActivityTraceId.CreateRandom();
        var spanId = ActivitySpanId.CreateRandom();

        var rootClient = new SamplingParameters(default, traceId, "SELECT", ActivityKind.Client);
        var healthChild = new SamplingParameters(
            new ActivityContext(traceId, spanId, ActivityTraceFlags.None, isRemote: false),
            traceId,
            "SELECT",
            ActivityKind.Client);
        var recordedChild = new SamplingParameters(
            new ActivityContext(traceId, spanId, ActivityTraceFlags.Recorded, isRemote: false),
            traceId,
            "SELECT",
            ActivityKind.Client);
        var remoteChild = new SamplingParameters(
            new ActivityContext(traceId, spanId, ActivityTraceFlags.None, isRemote: true),
            traceId,
            "SELECT",
            ActivityKind.Client);
        var serverSpan = new SamplingParameters(default, traceId, "GET /api/v1/devices", ActivityKind.Server);

        sampler.ShouldSample(rootClient).Decision.ShouldBe(SamplingDecision.Drop);
        sampler.ShouldSample(healthChild).Decision.ShouldBe(SamplingDecision.Drop);
        sampler.ShouldSample(recordedChild).Decision.ShouldBe(SamplingDecision.RecordAndSample);
        sampler.ShouldSample(remoteChild).Decision.ShouldBe(SamplingDecision.RecordAndSample);
        sampler.ShouldSample(serverSpan).Decision.ShouldBe(SamplingDecision.RecordAndSample);
    }

    private sealed class CapturingProblemDetailsService : IProblemDetailsService
    {
        public ProblemDetailsContext? LastWritten { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            LastWritten = context;
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            LastWritten = context;
            return ValueTask.FromResult(true);
        }
    }

    private sealed class SimpleMeterFactory : IMeterFactory
    {
        private readonly List<Meter> _meters = [];

        public Meter Create(MeterOptions options)
        {
            var meter = new Meter(options);
            _meters.Add(meter);
            return meter;
        }

        public void Dispose()
        {
            foreach (var meter in _meters)
            {
                meter.Dispose();
            }
        }
    }
}
