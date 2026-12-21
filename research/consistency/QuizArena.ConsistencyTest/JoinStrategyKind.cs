namespace QuizArena.ConsistencyTest;

public enum JoinStrategyKind
{
    Naive,
    PostgresOptimistic,
    RedisAtomicLua,
    ProductionHybrid
}