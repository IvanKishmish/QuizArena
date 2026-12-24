namespace QuizArena.ConsistencyTest.Strategies;

// Спільний контракт для трьох механізмів захисту від конкурентного доступу -
// той самий підхід, що й у H1: три незалежні реалізації однієї бізнес-задачі
// за спільним інтерфейсом, а не гілки if/else всередині однієї функції.
public interface IJoinStrategy
{
    JoinStrategyKind Kind { get; }

    // Скидає стан ресурсу (лічильник зайнятих місць) до 0 і виставляє нову
    // місткість. Викликається перед КОЖНИМ прогоном - інакше прогони впливають
    // один на одного (методологічний урок з H2 про незакритий стан між прогонами).
    Task ResetAsync(int availableSlots, CancellationToken ct = default);

    // Одна спроба зайняти місце. true - встиг, false - місць немає або програв
    // гонку (конфлікт версій у PostgresOptimistic).
    Task<bool> TryJoinAsync(CancellationToken ct = default);
}
