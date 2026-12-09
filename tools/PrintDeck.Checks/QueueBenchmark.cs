using System.Diagnostics;
using PrintDeck.Core.Workshop;

internal static class QueueBenchmark
{
    public static void Run()
    {
        var spools = Enumerable.Range(0, 5_000)
            .Select(i => new FilamentSpool(Guid.NewGuid(), $"Spool {i}", "PLA", "#2864D7", "", 1000, 1000, 20, 100)).ToArray();
        var prints = Enumerable.Range(0, 20_000)
            .Select(i => new PlannedPrint(Guid.NewGuid(), $"Print {i}", spools[i % spools.Length].Id, "PLA", 25, 1)).ToArray();
        var data = new WorkshopData { Spools = spools, Prints = prints };
        _ = QueueEntry.Build(data);
        var timings = new List<double>();
        for (var pass = 0; pass < 5; pass++)
        {
            var timer = Stopwatch.StartNew();
            var queue = QueueEntry.Build(data);
            timer.Stop();
            if (queue.Count != prints.Length || queue[^1].GramsAfter != 900)
                throw new InvalidOperationException("Benchmark produced incorrect reservations.");
            timings.Add(timer.Elapsed.TotalMilliseconds);
        }
        timings.Sort();
        Console.WriteLine($"Queue benchmark: {spools.Length:N0} spools, {prints.Length:N0} plans, median {timings[2]:F2} ms (5 runs).");
    }
}
