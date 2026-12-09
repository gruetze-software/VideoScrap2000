using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace VideoScrap2000;

internal sealed class DebugProtocol(int capacity = 2 * 1024 * 1024) : TraceListener
{
    internal static DebugProtocol Session { get; } = new();
    private readonly Queue<string> lines = new();
    private readonly object sync = new();
    private int length;
    public override bool IsThreadSafe => true;

    internal static void Start()
    {
        if (!Trace.Listeners.Contains(Session)) Trace.Listeners.Add(Session);
        Trace.WriteLine("[Diagnostics] Session started.");
    }

    public override void Write(string? message) => WriteLine(message);
    public override void WriteLine(string? message)
    {
        var text = Regex.Replace(message ?? "", @"(?i)(\bBearer\s+)[^\s&""']+", "$1[redacted]");
        text = Regex.Replace(text, @"(?i)(\b(?:api_key|apikey|access_token|token)\s*[=:]\s*)[^\s&""']+", "$1[redacted]");
        var line = $"[{DateTimeOffset.Now:O}] {text}\n";
        lock (sync)
        {
            if (line.Length > capacity) line = line[..capacity];
            lines.Enqueue(line);
            length += line.Length;
            while (length > capacity && lines.Count > 1) length -= lines.Dequeue().Length;
        }
    }

    internal string Snapshot()
    {
        var header = new StringBuilder()
            .AppendLine($"VideoScrap 2000 {typeof(DebugProtocol).Assembly.GetName().Version}")
            .AppendLine($"Build: {BuildInfo.Number}")
            .AppendLine($"Export: {DateTimeOffset.Now:O}")
            .AppendLine($"OS: {RuntimeInformation.OSDescription}; {RuntimeInformation.ProcessArchitecture}")
            .AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription}; processors: {Environment.ProcessorCount}")
            .AppendLine("Recent trace messages from the current session (bounded buffer).")
            .AppendLine();
        lock (sync) foreach (var line in lines) header.Append(line);
        return header.ToString();
    }

    internal async Task ExportAsync(Stream stream)
    {
        var snapshot = Snapshot();
        stream.SetLength(0);
        stream.Position = 0;
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
        await writer.WriteAsync(snapshot);
    }
}
