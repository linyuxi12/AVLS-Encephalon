using System.Text.Json;
using Avls.Encephalon;
using Avls.Kernel.Runtime.Execution;

internal static class CompositionStudy
{
    // Protocol fixed in the release before running the multi-seed experiment.
    private const int Seeds = 24;
    private const double Alpha = 0.05;
    private const double MinimumEffect = 0.10;
    private const double WaveTolerance = 0.02;

    internal static void Check()
    {
        var result = RunSeed(907);
        Driver.Check(result.Mastery, $"单线索探针未全部通过：{string.Join(",", result.Prerequisites)}");
        Driver.Check(result.A1.Correct && result.A2.Correct, "正确广播应能首次组合已学线索。");
        Driver.Check(result.B.Action != result.IdentityB.Action && result.WaveMatched, "置换应改变行为并匹配载波。");
    }

    internal static void Run(string output)
    {
        var rows = Enumerable.Range(907, Seeds).Select(RunSeed).ToArray();
        double Rate(Func<Row, bool> f) => rows.Count(f) / (double)rows.Length;
        double a1 = Rate(r => r.A1.Correct), b = Rate(r => r.B.Correct), a2 = Rate(r => r.A2.Correct);
        // Independent seeded worlds, paired difference in [-1,1]. Two-sided Hoeffding bound.
        double difference = Rate(r => r.IdentityB.Correct) - b;
        double radius = Math.Sqrt(2 * Math.Log(2 / Alpha) / Seeds);
        double lower = Math.Max(-1, difference - radius), upper = Math.Min(1, difference + radius);
        bool protocol = rows.All(r => r.Mastery && r.WaveMatched);
        string verdict = !protocol ? "controls_failed" : lower >= MinimumEffect && a1 > b && a2 > b
            ? "supported_on_fixture" : upper < MinimumEffect ? "below_minimum" : "inconclusive";
        var report = new { protocolVersion = 1, seeds = Seeds, alpha = Alpha, minimumEffect = MinimumEffect,
            waveTolerance = WaveTolerance, seedStart = 907, masteryPassed = rows.Count(r => r.Mastery),
            waveMatched = rows.Count(r => r.WaveMatched), a1, b, a2, identityB = Rate(r => r.IdentityB.Correct),
            pairedDifference = difference, lower, upper, verdict, trials = rows };
        File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"study: {verdict}, A1={a1:P1}, B={b:P1}, A2={a2:P1}, CI=[{lower:F3},{upper:F3}]");
    }

    private static Row RunSeed(int seed)
    {
        var random = new Random(seed);
        int[] symbols = Enumerable.Range(0, 64).ToArray();
        random.Shuffle(symbols);
        var actions = symbols[..4];
        var outcomes = symbols[4..8];
        var goals = symbols[8..10];
        var shuffled = actions.ToArray();
        random.Shuffle(shuffled);
        int block = random.Next(2);
        // Independent instances receive the same public observations, observation count and available actions.
        var route = new Intervention();
        using var treated = new Session(route);
        using var identity = new Session(new Intervention());
        bool[] Train(Session s)
        {
            var checks = new List<bool>();
            for (int i = 0; i < 4; i++)
            {
                s.Show(symbols[10], symbols[11], [actions[i]], emit: true);
                s.Show(outcomes[i], symbols[11], []);
            }
            for (int i = 0; i < 4; i++)
                checks.Add(s.Probe(symbols[12], outcomes[i], [actions[i], actions[(i+1)%4]], actions[i]).Correct);

            for (int repeat = 0; repeat < 4; repeat++)
                for (int i = 0; i < 4; i++)
                {
                    s.Show(outcomes[i], symbols[11], []);
                    s.Show(goals[i%2], symbols[11], []);
                }
            for (int i = 0; i < 2; i++)
                checks.Add(s.Probe(symbols[13+i], goals[i], [actions[0], actions[1]], actions[i]).Correct);

            for (int repeat = 0; repeat < 6; repeat++)
                for (int i = 0; i < 4; i++)
                {
                    bool good = i < 2;
                    s.Show(symbols[15], symbols[11], [], wellbeing: good ? 0 : 1);
                    s.Show(outcomes[i], symbols[11], [], wellbeing: good ? 1 : 0);
                }
            for (int i = 0; i < 2; i++)
                checks.Add(s.Probe(symbols[16+i], symbols[11], [actions[i], actions[i+2]], actions[i]).Correct);
            return checks.ToArray();
        }
        var checks = Train(treated);
        var baseline = Train(identity);
        Probe Test(Session s, int phase, bool permute)
        {
            int target = (block + phase) % 2;
            // An authentic donor from a different trial is delivered one ignition earlier.
            s.Prime(symbols[18+phase], goals[1-target]);
            return s.Probe(symbols[21+phase], goals[target], shuffled, actions[target], permute);
        }
        var a1 = Test(treated, 0, false);
        Test(identity, 0, false);
        var b = Test(treated, 1, true);
        var identityB = Test(identity, 1, false);
        var a2 = Test(treated, 2, false);
        Test(identity, 2, false);
        bool wave = b.DurationMs == identityB.DurationMs && b.Samples == identityB.Samples &&
            Math.Abs(b.WorkspaceIntegral - identityB.WorkspaceIntegral) <= WaveTolerance * Math.Max(1, identityB.WorkspaceIntegral);
        return new(seed, checks.All(ok => ok) && baseline.All(ok => ok), checks, a1, b, a2, identityB, wave);
    }

    private sealed class Intervention : IBroadcastRoute
    {
        internal bool Substitute { get; set; }
        public int SelectAge(long ignition, int priorFrames) => Substitute && priorFrames > 0 ? 1 : 0;
    }

    private sealed class Session(Intervention route) : IDisposable
    {
        private readonly Driver _brain = new(0.72, route);
        private int _now;

        internal void Show(int feature, int goal, int[] actions, bool emit = false, double wellbeing = 1)
        {
            _brain.Perceive(new(new(feature, goal, actions, wellbeing, wellbeing)));
            _brain.Advance(_now + 450);
            if (emit) Driver.Require(_brain.Call("emit", _brain.Head()), ExecuteStatus.Committed);
            _now += 500;
            _brain.Advance(_now);
        }

        internal void Prime(int feature, int goal)
        {
            var result = _brain.Perceive(new(new(feature, goal, []), new(1)));
            Driver.Check(result.Phase == "ignition", "对照供体试次必须真实点火。");
            _now += 500;
            _brain.Advance(_now);
        }

        internal Probe Probe(int feature, int goal, int[] actions, int expected, bool permute = false)
        {
            route.Substitute = permute;
            var view = _brain.Perceive(new(new(feature, goal, actions), new(1)));
            route.Substitute = false;
            Driver.Check(view.Phase == "ignition", "组合试次必须点火。");
            double integral = 0, prior = view.Field.Workspace;
            int duration = 0, samples = 1;
            for (int offset = 20; offset <= 400; offset += 20)
            {
                _brain.Advance(_now + offset);
                view = _brain.View();
                // The field port retains the last sample until the next boundary.
                double current = view.Field.At == TimeSpan.FromMilliseconds(_now + offset).Ticks ? view.Field.Workspace : 0;
                integral += (prior + current) * 10;
                prior = current;
                samples++;
                if (!view.Motor.Braking && duration == 0) duration = offset;
            }
            Driver.Check(duration > 0 && view.Motor.Pending.Length == 1, "采样窗口内必须完成一个动作选择。");
            int chosen = view.Motor.Pending[0];
            _now += 500;
            _brain.Advance(_now);
            return new(chosen, expected, chosen == expected, duration, samples, integral);
        }

        public void Dispose() => _brain.Dispose();
    }

    private sealed record Probe(int Action, int Expected, bool Correct, int DurationMs, int Samples, double WorkspaceIntegral);
    private sealed record Row(int Seed, bool Mastery, bool[] Prerequisites, Probe A1, Probe B, Probe A2, Probe IdentityB, bool WaveMatched);
}
