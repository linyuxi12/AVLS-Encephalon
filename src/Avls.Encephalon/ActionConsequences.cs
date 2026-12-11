namespace Avls.Encephalon;

/// <summary>根据已提交动作及随后观察到的结果学习；每个动作最多保留八个结果。</summary>
internal sealed class ActionConsequences
{
    public Dictionary<int, Dictionary<int, double>> Outcomes { get; set; } = [];

    internal void Observe(int action, int feature)
    {
        if (!Outcomes.TryGetValue(action, out var weights))
            Outcomes[action] = weights = [];
        foreach (int outcome in weights.Keys.ToArray())
            weights[outcome] *= 0.8;
        weights[feature] = weights.GetValueOrDefault(feature) + 1;
        if (weights.Count > 8)
            weights.Remove(weights.MinBy(pair => pair.Value).Key);
    }

    internal double ExpectedValue(int action, int goal, MemoryState memory)
    {
        if (!Outcomes.TryGetValue(action, out var weights)) return 0;
        double total = weights.Values.Sum();
        double value = 0;
        foreach (var (outcome, weight) in weights)
        {
            double relevance = outcome == goal ? 1 : memory.Graph.Strength(outcome, goal);
            value += weight * (relevance + memory.Valence[outcome]);
        }
        return value / total;
    }
}

/// <summary>可用动作是集合。程序快路使用习惯，点火时再结合语义后果、效价和情景经历。</summary>
internal static class ActionSelection
{
    internal static int? Choose(GateInput input, BroadcastPayload cue, MemoryState memory, Engram? episode, bool broadcast)
    {
        int? best = null;
        double bestScore = double.NegativeInfinity;
        foreach (int action in input.Proposal)
        {
            double score = memory.Habits.Score(cue.Feature, action);
            if (input.PreferredAction == action) score += 0.08;
            if (broadcast)
            {
                score += memory.Consequences.ExpectedValue(action, cue.Goal, memory);
                if (episode?.Action == action && episode.Cue.Goal == cue.Goal)
                    score += 0.1 * (1 + episode.Value);
            }
            if (score > bestScore || (score == bestScore && action < best))
            {
                best = action;
                bestScore = score;
            }
        }
        return best;
    }
}
