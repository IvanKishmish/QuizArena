using FluentValidation;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QuizArena.Application.Benchmarking.H1;
using QuizArena.Application.Common.Behaviours;
using QuizArena.Application.Common.Interfaces;
using QuizArena.Application.Common.Interfaces.Leaderboard;
using QuizArena.Benchmarks.Fakes;
using QuizArena.Domain.Entities;
using QuizArena.Domain.Entities.Models;
using QuizArena.Domain.Enums;

namespace QuizArena.Benchmarks.Fixtures;

public sealed class BenchmarkFixture : IDisposable
{
    public Question Question { get; }
    public SubmitAnswerInput[] Inputs { get; }

    public IServiceProvider MediatorProvider { get; }
    public IServiceProvider MediatRProvider { get; }
    public IServiceProvider MediatRWithPipelineProvider { get; }
    public IServiceProvider ImmediateHandlersProvider { get; }

    // H1 "as-in-production": та сама AddMediator()-реєстрація, що і
    // MediatorProvider, але з LoggingBehaviour<,> зареєстрованим точно так,
    // як у справжньому DependencyInjection.cs (AddScoped IPipelineBehavior<,>).
    // Мета - показати не лише "медіатор проти медіатора", а "виграш
    // MediatorProvider - це виграш ізольованого dispatch-у, чи він
    // залишається й тоді, коли крізь handler реально йде pipeline-шар,
    // яким прод-код користується (логування команд)".
    public IServiceProvider MediatorWithPipelineProvider { get; }

    public BenchmarkFixture(int requestCount)
    {
        Question = Question.Create(new QuestionCreationParams(
            "2 + 2 = ?",
            QuestionType.SingleChoice,
            TimeLimitSeconds: 20,
            Points: 100,
            Options:
            [
                new AnswerOptionParams("3", false, 0),
                new AnswerOptionParams("4", true, 1),
                new AnswerOptionParams("5", false, 2),
                new AnswerOptionParams("22", false, 3)
            ])).Value;

        var quizSetId = Guid.CreateVersion7();
        var rooms = new Dictionary<string, GameRoom>(requestCount, StringComparer.Ordinal);
        Inputs = new SubmitAnswerInput[requestCount];
        for (var i = 0; i < requestCount; i++)
        {
            var roomCode = $"B{i:D4}";
            var roomResult = GameRoom.Create(new GameRoomCreationParams(roomCode, quizSetId, Guid.CreateVersion7()));
            var room = roomResult.Value;
            room.AddParticipant(Guid.CreateVersion7(), null, $"Player{i}");
            room.Start();
            room.NextQuestion();
            rooms.Add(roomCode, room);
            Inputs[i] = new SubmitAnswerInput(roomCode, room.Participants[0].Id, Question.Id, [1]);
        }

        ImmediateHandlersProvider = BuildProvider(services => services.AddQuizArenaBenchmarksHandlers(), rooms);

        MediatorWithPipelineProvider = BuildProvider(services =>
        {
            // NullLogger<> замість повного AddLogging()/Serilog - свідомо.
            // Мета цього провайдера - виміряти вартість САМОГО pipeline-шару
            // (виклик behaviour, обгортка delegate, доп. алокації), а не
            // I/O запису логів у конкретний sink - те, яке в проді залежить
            // від Serilog-конфігурації і було б окремою, набагато шумнішою
            // змінною, що затьмарить те, що тут насправді міряється.
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));

            // Порядок AddMediator() -> AddScoped(IPipelineBehavior<,>) навмисно
            // той самий, що і в справжньому DependencyInjection.cs - реєстрація
            // визначає порядок обгортання пайплайну, тож для чесного "as-in-production"
            // варіанта звіряємо не лише "що" зареєстровано, а й "у якому порядку".
            services.AddMediator(options =>
            {
                options.ServiceLifetime = ServiceLifetime.Scoped;
            });
            services.AddScoped(typeof(IPipelineBehavior<,>), typeof(LoggingBehaviour<,>));
        }, rooms);

        // Pass the same isolated room state to every registration so all variants
        // execute the same successful application path.
        MediatorProvider = BuildProvider(services => services.AddMediator(options =>
        {
            options.ServiceLifetime = ServiceLifetime.Scoped;
        }), rooms);
        MediatRProvider = BuildProvider(services => services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(typeof(BenchmarkFixture).Assembly);
        }), rooms);
        MediatRWithPipelineProvider = BuildProvider(services =>
        {
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddMediatR(cfg =>
            {
                cfg.RegisterServicesFromAssembly(typeof(BenchmarkFixture).Assembly);
                cfg.AddOpenBehavior(typeof(QuizArena.Benchmarks.Variants.UsingMediatR.MediatRLoggingBehavior<,>));
            });
        }, rooms);
    }

    private IServiceProvider BuildProvider(Action<IServiceCollection> registerMediator,
        IReadOnlyDictionary<string, GameRoom> rooms)
    {
        var services = new ServiceCollection();

        services.AddSingleton(Question);
        services.AddSingleton<IGameRoomStore>(new InMemoryGameRoomStoreFake(rooms));
        services.AddSingleton<IQuestionStore>(new InMemoryQuestionStoreFake(Question));
        services.AddSingleton<ILeaderboardStore, InMemoryLeaderboardStoreFake>();
        services.AddSingleton<IGameNotifier, NoOpGameNotifierFake>();
        services.AddSingleton<IValidator<SubmitAnswerInput>, SubmitAnswerInputValidator>();

        registerMediator(services);

        return services.BuildServiceProvider();
    }

    public void Dispose()
    {
        foreach (var provider in new[]
                 { MediatorProvider, MediatorWithPipelineProvider, MediatRProvider, MediatRWithPipelineProvider, ImmediateHandlersProvider })
            (provider as IDisposable)?.Dispose();
    }
}
