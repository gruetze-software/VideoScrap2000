using System.Diagnostics;

namespace MovieScrap2000;

public sealed class TraceTiming : IDisposable
{
    private readonly string name;
    private readonly Stopwatch timer = Stopwatch.StartNew();
    public TraceTiming(string name)
    {
        this.name = name;
        Trace.WriteLine($"{name}: started.");
    }
    public void Dispose() => Trace.WriteLine($"{name}: finished in {timer.ElapsedMilliseconds} ms.");
}
