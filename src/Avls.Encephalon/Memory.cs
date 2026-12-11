// ============================================================================
// 模块分层：Life Core - Encephalon
// 文件职责：分离效价、程序、情景和稀疏语义记忆的读写规则。
// ============================================================================

using System.Numerics;

namespace Avls.Encephalon;

internal sealed class MemoryState
{
    public double[] Valence { get; set; } = new double[64];
    public HabitMemory Habits { get; set; } = new();
    public ActionConsequences Consequences { get; set; } = new();
    public SemanticGraph Graph { get; set; } = new();
    public List<Engram> Episodes { get; set; } = [];
}

internal sealed record Engram(BroadcastPayload Cue, int Action, double Value, double Error, long At,
    long Ignition, double? ObservedRelief = null);

internal static class Hippocampus
{
    internal static Engram? Recall(IEnumerable<Engram> episodes, BroadcastPayload cue) =>
        episodes.Select(e => (Trace: e, Score: (e.Cue.Feature == cue.Feature ? 3 : 0) +
            (e.Cue.Relation == cue.Relation ? 1 : 0) + (e.Cue.Goal == cue.Goal ? 2 : 0) +
            (e.Cue.Phase == cue.Phase ? 1 : 0)))
            .Where(x => x.Score >= 3).OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Trace.At).Select(x => x.Trace).FirstOrDefault();

    internal static void Imprint(List<Engram> episodes, Engram trace)
    {
        if (episodes.Count == 64) episodes.RemoveAt(0);
        episodes.Add(trace);
    }

    internal static void Replay(MemoryState memory, bool rem)
    {
        var traces = memory.Episodes.OrderByDescending(e => e.Error + Math.Abs(e.Value)).Take(8).ToArray();
        foreach (var trace in traces)
        {
            memory.Graph.Learn(trace.Cue.Feature, trace.Cue.Goal, 0.25);
            if (trace.Action >= 0 && trace.ObservedRelief is double relief)
                memory.Habits.Learn(trace.Cue.Feature, trace.Action, relief, 0.12);
        }
        if (rem && traces.Length > 1)
            memory.Graph.Learn(traces[0].Cue.Goal, traces[^1].Cue.Feature, 0.14);
        memory.Graph.Normalize();
    }
}

internal sealed class HabitMemory
{
    // 每个线索最多保留四条有真实动作反馈或重放支持的倾向。
    public Dictionary<int, Dictionary<int, double>> ByCue { get; set; } = [];

    internal void Learn(int cue, int action, double relief, double rate)
    {
        if (!ByCue.TryGetValue(cue, out var values)) ByCue[cue] = values = [];
        values.TryGetValue(action, out double prior);
        values[action] = prior + rate * (relief - prior);
        if (values.Count > 4) values.Remove(values.MinBy(p => Math.Abs(p.Value)).Key);
    }

    internal double Score(int cue, int action) =>
        ByCue.TryGetValue(cue, out var values) ? values.GetValueOrDefault(action) : 0;

    internal double Competition(int cue, IEnumerable<int> candidates)
    {
        var best = candidates.Distinct().Select(action => Score(cue, action))
            .Where(value => value > 0).OrderDescending().Take(2).ToArray();
        return best.Length == 2 ? Math.Max(0, best[1] - (best[0] - best[1])) : 0;
    }

    internal int Choose(int cue, IReadOnlyList<int> candidates, int? recalled, int? associated,
        double valence, Body body, long serial)
    {
        // 无已学偏好时保持底座首选。竞争相近时用可重放的扰动替代墙钟随机数。
        double ScoreAction(int action)
        {
            double bias = Score(cue, action) + (action == recalled ? 0.25 * (1 + valence) : 0) +
                (action == associated ? 0.2 * body.Serotonin : 0);
            uint bits = unchecked((uint)(serial * 2654435761L + action * 40503L));
            return bias + body.Norepinephrine * BitOperations.PopCount(bits) * 0.00001;
        }
        return candidates.MaxBy(ScoreAction);
    }
}

internal sealed class SemanticGraph
{
    public Dictionary<int, Dictionary<int, double>> Edges { get; set; } = [];
    public Dictionary<int, double> Frontier { get; set; } = [];
    public List<int> Refractory { get; set; } = [];

    internal double Strength(int from, int to) =>
        Edges.TryGetValue(from, out var links) ? links.GetValueOrDefault(to) : 0;

    internal int? Predict(int cue) =>
        Edges.TryGetValue(cue, out var links) && links.Count > 0 ? links.MaxBy(p => p.Value).Key : null;

    internal void Learn(int from, int to, double weight)
    {
        if (!Edges.TryGetValue(from, out var links)) Edges[from] = links = [];
        links[to] = Math.Min(1, links.GetValueOrDefault(to) + weight);
        if (links.Count > 8) links.Remove(links.MinBy(p => p.Value).Key);
    }

    internal int? Spread(int cue, double gain)
    {
        var candidates = new Dictionary<int, double> { [cue] = 1 };
        foreach (var (node, intensity) in Frontier)
        {
            if (!Edges.TryGetValue(node, out var links)) continue;
            foreach (var (target, weight) in links)
                if (!Refractory.Contains(target))
                    candidates[target] = candidates.GetValueOrDefault(target) + intensity * weight * gain;
        }
        Refractory = Frontier.Keys.ToList();
        double inhibition = Math.Max(1, candidates.Values.Sum() / 4);
        Frontier = candidates.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(7)
            .ToDictionary(p => p.Key, p => Math.Min(1, p.Value / inhibition));
        return Predict(cue);
    }

    internal void Normalize()
    {
        foreach (var links in Edges.Values)
        {
            double scale = 1 / Math.Max(1, links.Values.Sum());
            foreach (var target in links.Keys.ToArray())
            {
                double value = links[target] * scale * 0.95;
                if (value < 0.025) links.Remove(target);
                else links[target] = value;
            }
        }
    }
}
