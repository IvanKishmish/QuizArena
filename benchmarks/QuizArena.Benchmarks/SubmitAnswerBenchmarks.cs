using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.DependencyInjection;
using QuizArena.Application.Benchmarking.H1;
using QuizArena.Benchmarks.Fixtures;
using QuizArena.Benchmarks.Variants.UsingImmediateHandlers;
using QuizArena.Benchmarks.Variants.UsingMediatR;

namespace QuizArena.Benchmarks;

[MemoryDiagnoser(displayGenColumns: true)]
[Orderer(BenchmarkDotNet.Order.SummaryOrderPolicy.FastestToSlowest)]
[RankColumn]
public class SubmitAnswerBenchmarks
{
    [Params(1, 50, 200, 500, 1000)]
    public int ConcurrentRequests { get; set; }

    private BenchmarkFixture _fixture = null!;
    private Mediator.IMediator _mediator = null!;
    private Mediator.IMediator _mediatorWithPipeline = null!;
    private MediatR.ISender _mediatR = null!;
    private MediatR.ISender _mediatRWithPipeline = null!;
    private SubmitAnswerImmediateHandler.Handler _immediateHandler = null!;

    [IterationSetup]
    public void Setup()
    {
        (_fixture as IDisposable)?.Dispose();
        _fixture = new BenchmarkFixture(ConcurrentRequests);
        _mediator = _fixture.MediatorProvider.GetRequiredService<Mediator.IMediator>();
        _mediatorWithPipeline = _fixture.MediatorWithPipelineProvider.GetRequiredService<Mediator.IMediator>();
        _mediatR = _fixture.MediatRProvider.GetRequiredService<MediatR.ISender>();
        _mediatRWithPipeline = _fixture.MediatRWithPipelineProvider.GetRequiredService<MediatR.ISender>();
        _immediateHandler = _fixture.ImmediateHandlersProvider
            .GetRequiredService<SubmitAnswerImmediateHandler.Handler>();
    }

    [GlobalCleanup]
    public void Cleanup() => (_fixture as IDisposable)?.Dispose();

    [Benchmark(Baseline = true)]
    public async Task MediatR()
    {
        var inputs = _fixture.Inputs;
        var tasks = new Task[ConcurrentRequests];
        for (var i = 0; i < ConcurrentRequests; i++)
            tasks[i] = _mediatR.Send(new SubmitAnswerMediatRCommand(inputs[i]));
        await Task.WhenAll(tasks);
    }

    [Benchmark]
    public async Task Mediator()
    {
        var inputs = _fixture.Inputs;
        var tasks = new ValueTask<ErrorOr.ErrorOr<int>>[ConcurrentRequests];
        for (var i = 0; i < ConcurrentRequests; i++)
            tasks[i] = _mediator.Send(new SubmitAnswerMediatorCommand(inputs[i]));
        foreach (var t in tasks)
            await t;
    }
    
    [Benchmark]
    public async Task ImmediateHandlers()
    {
        var inputs = _fixture.Inputs;
        var tasks = new Task[ConcurrentRequests];
        for (var i = 0; i < ConcurrentRequests; i++)
            tasks[i] = _immediateHandler.HandleAsync(inputs[i], CancellationToken.None).AsTask();
        await Task.WhenAll(tasks);
    }
    
    [Benchmark]
    public async Task MediatRWithPipeline()
    {
        var inputs = _fixture.Inputs;
        var tasks = new Task[ConcurrentRequests];
        for (var i = 0; i < ConcurrentRequests; i++)
            tasks[i] = _mediatRWithPipeline.Send(new SubmitAnswerMediatRCommand(inputs[i]));
        await Task.WhenAll(tasks);
    }
    
    [Benchmark]
    public async Task MediatorWithPipeline()
    {
        var inputs = _fixture.Inputs;
        var tasks = new ValueTask<ErrorOr.ErrorOr<int>>[ConcurrentRequests];
        for (var i = 0; i < ConcurrentRequests; i++)
            tasks[i] = _mediatorWithPipeline.Send(new SubmitAnswerMediatorCommand(inputs[i]));
        foreach (var t in tasks)
            await t;
    }
    
}
