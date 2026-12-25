using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jint;
using Jint.Runtime;

namespace OldPlayer.Core.Plugins;

/// <summary>
/// Runs one main.js on a thread of its own. Scripts reach nothing but the function <paramref name="host"/>: no files, no
/// .NET, no other plugin. A script that computes for too long or grows too large is ended for good.
/// </summary>
internal sealed class PluginScript : IDisposable
{
    private const int LongestQueue = 100;
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(5);
    private const long MostMemory = 256 << 20; // allocated within one call, not held

    private readonly BlockingCollection<Action> _work = new(LongestQueue);
    private readonly CancellationTokenSource _closing = new();
    private readonly Budget _budget;
    private readonly Action<string, bool> _failed;
    private Engine? _engine;
    private volatile string _now = "";

    /// <summary>What the script has been asked to do and is doing at this moment.</summary>
    public string Now => _now;
    /// <summary>main.js has run to its end.</summary>
    public bool Ready { get; private set; }

    /// <summary>Counts the time a script computes, not the time it waits for the network.</summary>
    private sealed class Budget(TimeSpan longest, CancellationToken closing) : Constraint
    {
        private readonly Stopwatch _clock = new();
        public override void Reset() => _clock.Restart();
        public override void Check()
        {
            closing.ThrowIfCancellationRequested();
            if (_clock.Elapsed > longest) throw new TimeoutException(Tr("脚本运行太久，已停止", "The script ran for too long and was stopped"));
        }
        public T Pause<T>(Func<T> act) { _clock.Stop(); try { return act(); } finally { _clock.Start(); } }
    }

    /// <param name="host">Name and JSON in, plain value out. A <see cref="PluginException"/> becomes an error in the script.</param>
    /// <param name="failed">What went wrong, and whether the script has ended because of it.</param>
    public PluginScript(string id, string prelude, string code, Func<string, JsonNode?, CancellationToken, JsonNode?> host, Action<JsonNode> started, Action<string, bool> failed)
    {
        _failed = failed;
        _budget = new Budget(Longest, _closing.Token);
        // The interpreter uses the stack for calls inside the script; the limits below stay well within this one.
        new Thread(Run, 16 << 20) { IsBackground = true, Name = "plugin " + id }.Start();
        _work.Add(() =>
        {
            _engine = new Engine(o => o.LimitRecursion(400).LimitMemory(MostMemory).Constraint(_budget));
            _engine.SetValue("__host", new Func<string, string, string>((name, json) => _budget.Pause(() =>
            {
                try { return new JsonObject { ["value"] = host(name, JsonNode.Parse(json), _closing.Token) }.ToJsonString(); }
                catch (PluginException e) { return new JsonObject { ["error"] = e.Message }.ToJsonString(); }
            })));
            _engine.Execute(prelude, "plugin-api.js");
            _engine.Execute(code, "main.js");
            started(Call("describe", null)!);
            Ready = true;
        });
    }

    private void Run()
    {
        try
        {
            foreach (var act in _work.GetConsumingEnumerable(_closing.Token))
                try { act(); }
                catch (JavaScriptException e) when (_engine != null) { End($"{e.Error}\n{e.JavaScriptStackTrace}".Trim()); return; } // only main.js itself gets here; see __dispatch
                catch (Exception e) when (e is not OperationCanceledException || !_closing.IsCancellationRequested) { End(e.Message); return; }
        }
        catch (OperationCanceledException) { }
        finally { _engine?.Dispose(); }
    }

    private void End(string why)
    {
        _work.CompleteAdding();
        _closing.Cancel(); // frees those who wait for an answer
        _failed(why, true);
    }

    private JsonNode? Call(string name, JsonNode? data)
    {
        _now = name;
        try { _engine!.Execute($"__dispatch({JsonSerializer.Serialize(name)}, {data?.ToJsonString() ?? "null"})"); }
        finally { _now = ""; }
        var answer = JsonNode.Parse(_engine.Evaluate("__answer()").AsString())!;
        if (answer["error"] is { } error) { _failed(error.GetValue<string>(), false); return null; }
        return answer["value"]?.DeepClone();
    }

    /// <summary>Forgets the call when the script has ended or is hopelessly behind.</summary>
    public void Tell(string name, JsonNode data) { try { _work.TryAdd(() => Call(name, data)); } catch (InvalidOperationException) { } }

    /// <summary>Null when the script has no answer, failed or ended.</summary>
    public async Task<JsonNode?> AskAsync(string name, JsonNode data, CancellationToken cancel)
    {
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { if (!_work.TryAdd(() => { if (!cancel.IsCancellationRequested) answer.TrySetResult(Call(name, data)); })) return null; }
        catch (InvalidOperationException) { return null; }
        using var a = _closing.Token.Register(() => answer.TrySetResult(null));
        using var b = cancel.Register(() => answer.TrySetCanceled(cancel));
        return await answer.Task;
    }

    public void Dispose()
    {
        _work.CompleteAdding();
        _closing.Cancel();
    }
}
