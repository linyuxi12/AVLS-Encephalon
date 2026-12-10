// ============================================================================
// 模块分层：Life Core - Encephalon
// 文件职责：维护关系预期、节拍估计和跨输入短时易化，独立计算丘脑门控。
// ============================================================================

namespace Avls.Encephalon;

internal sealed class PhaseTrace
{
    public int Feature { get; set; } = -1;
    public double FeatureWeight { get; set; }
    public double Same { get; set; }
    public double Different { get; set; }
    public long Updated { get; set; }
}

internal sealed class SequenceTrace
{
    public PhaseTrace[] Phases { get; set; } = [];
    public int Previous { get; set; } = -1;
    public int NextPhase { get; set; }
    public long? LastArrival { get; set; }
    public int Intervals { get; set; }
    public double Mean { get; set; }
    public double Variance { get; set; }
    public long? Deadline { get; set; }

    internal (BroadcastPayload Payload, double Error) Encode(SensoryFrame frame, long now, EncephalonOptions options,
        int? semanticPrediction)
    {
        var phase = Phases[NextPhase];
        var decay = Math.Exp(-((double)now - phase.Updated) / options.BufferDecay.Ticks);
        // 首次采样可以发生在负逻辑时间坐标。
        if (phase.Feature < 0) decay = 0;
        phase.FeatureWeight *= decay;
        phase.Same *= decay;
        phase.Different *= decay;
        int relation = Previous < 0 ? 0 : Math.Sign(frame.Feature - Previous) + 2;
        bool same = relation == 2;
        double total = phase.Same + phase.Different;
        double agreement = (same ? phase.Same : phase.Different) / (1 + total);
        double violation = (same ? phase.Different : phase.Same) / (1 + total);
        double mismatch = frame.Feature == phase.Feature ? 1 / (1 + phase.FeatureWeight) : 1;
        if (semanticPrediction == frame.Feature) mismatch *= 0.6;
        // 信号中独立给出的创新分量仍保留精度下界。
        double error = Math.Max(0, mismatch - agreement) + violation + frame.PredictionError;
        phase.Updated = now;
        phase.FeatureWeight = Math.Min(16, phase.Feature == frame.Feature ? phase.FeatureWeight + 1 : 1);
        phase.Feature = frame.Feature;
        if (Previous >= 0)
        {
            if (same) phase.Same = Math.Min(16, phase.Same + 1);
            else phase.Different = Math.Min(16, phase.Different + 1);
        }
        var payload = new BroadcastPayload(frame.Feature, relation, NextPhase, frame.Goal);
        UpdateBeat(now, options.OmissionTolerance.Ticks);
        Previous = frame.Feature;
        NextPhase = (NextPhase + 1) % Phases.Length;
        return (payload, error);
    }

    private void UpdateBeat(long now, long tolerance)
    {
        if (LastArrival is long last && now > last)
        {
            double gap = (double)now - last;
            if (Intervals == 0) Mean = gap;
            double delta = gap - Mean;
            Mean += 0.25 * delta;
            Variance = 0.75 * (Variance + 0.25 * delta * delta);
            Intervals = Math.Min(255, Intervals + 1);
        }
        LastArrival = now;
        Deadline = Intervals >= 2
            ? BrainTime.After(now, Mean + Math.Max(tolerance, 2 * Math.Sqrt(Variance)) + 1)
            : null;
    }

    internal void Sleep()
    {
        Deadline = null;
        LastArrival = null;
        Intervals = 0;
        Variance = 0;
        Previous = -1;
        NextPhase = 0;
    }
}

internal static class BrainTime
{
    internal static long After(long now, double ticks)
    {
        if (ticks >= long.MaxValue) return long.MaxValue;
        var delta = Math.Max(1L, (long)Math.Ceiling(ticks));
        return now > long.MaxValue - delta ? long.MaxValue : now + delta;
    }
}

internal static class Thalamus
{
    internal static (double Drive, double Threshold) Evaluate(Body body, double error, double valence,
        bool goalMatch, double habituation, double workspaceLoad, EncephalonOptions options)
    {
        double drive = (0.65 + body.Acetylcholine * 0.45) * error +
            (0.35 + 0.35 * body.Norepinephrine) * Math.Abs(valence) + (goalMatch ? 0.18 : 0) - habituation;
        double threshold = options.Threshold + 0.4 * body.Focus + 0.2 * workspaceLoad
            - 0.35 * body.Norepinephrine + 0.45 * body.Fatigue;
        return (Math.Max(0, drive), Math.Max(0.1, threshold));
    }
}
