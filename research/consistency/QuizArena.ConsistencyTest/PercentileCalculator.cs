namespace QuizArena.ConsistencyTest;

// Той самий підхід до лінійної інтерполяції персентиля, що й у
// benchmarks/QuizArena.Benchmarks/Reporting/PercentileColumn.cs з H1 -
// але без прив'язки до BenchmarkDotNet: тут вимірюється не мікросекундна
// latency коду, а мілісекундна latency мережевого/БД виклику через звичайний
// Stopwatch, тож досить власного простого підрахунку.
public static class PercentileCalculator
{
    public static double Calculate(IReadOnlyList<double> valuesMs, int percentile)
    {
        if (valuesMs.Count == 0)
            return double.NaN;

        var sorted = valuesMs.OrderBy(v => v).ToArray();

        if (sorted.Length == 1)
            return sorted[0];

        var rank = percentile / 100.0 * (sorted.Length - 1);
        var lowerIndex = (int)Math.Floor(rank);
        var upperIndex = (int)Math.Ceiling(rank);

        if (lowerIndex == upperIndex)
            return sorted[lowerIndex];

        var fraction = rank - lowerIndex;
        return sorted[lowerIndex] + (sorted[upperIndex] - sorted[lowerIndex]) * fraction;
    }
}
