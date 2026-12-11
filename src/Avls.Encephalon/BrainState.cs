// ============================================================================
// 模块分层：Life Core - Encephalon
// 文件职责：聚合单次原子提交的各脑区状态，所有可变数据由 AVLS codec 隔离。
// ============================================================================

namespace Avls.Encephalon;

internal sealed class BrainState
{
    public long Version { get; set; }
    public SequenceTrace Sequence { get; set; } = new();
    public MemoryState Memory { get; set; } = new();
    public Workspace Workspace { get; set; } = new();
    public MotorState Motor { get; set; } = new();
    public Body Body { get; set; } = new();
    public FieldSample Field { get; set; }

    internal BrainView View(long now, EncephalonOptions options)
    {
        var phase = CircadianClock.At(now, options.Day.Ticks);
        string name = phase switch
        {
            SleepPhase.Nrem => "nrem",
            SleepPhase.Rem => "rem",
            _ => Workspace.PulseAt.HasValue ? "ignition" : "awake"
        };
        return new(now, Version, name, Motor.View() with { Braking = Motor.Braking || phase != SleepPhase.Awake }, Field);
    }
}

internal sealed class Body
{
    public double Energy { get; set; } = 1;
    public double Safety { get; set; } = 1;
    public double Fatigue { get; set; }
    public double Focus { get; set; }
    public double Dopamine { get; set; }
    public double Norepinephrine { get; set; }
    public double Acetylcholine { get; set; } = 0.5;
    public double Serotonin { get; set; } = 0.5;

    internal double Sample(SensoryFrame frame)
    {
        double oldDeficit = Deficit(Energy, Safety, Fatigue);
        double relief = oldDeficit - Deficit(frame.Energy, frame.Safety, frame.Fatigue);
        Energy = frame.Energy;
        Safety = frame.Safety;
        Focus = frame.Focus;
        Fatigue = frame.Fatigue;
        Dopamine = Math.Clamp(0.7 * Dopamine + 0.3 * relief, -1, 1);
        Norepinephrine = 0.6 * Norepinephrine + 0.4 * Math.Max(1 - Safety, frame.PredictionError);
        Acetylcholine = 0.4 + 0.6 * Focus;
        Serotonin = (Safety + Energy) / 2;
        return relief;
    }

    private static double Deficit(double energy, double safety, double fatigue) =>
        (1 - energy + 2 * (1 - safety) + fatigue) / 4;
}

internal enum SleepPhase { Awake, Nrem, Rem }

internal static class CircadianClock
{
    internal static SleepPhase At(long now, long day)
    {
        long offset = ((now % day) + day) % day;
        if (offset < day * 2 / 3) return SleepPhase.Awake;
        return offset < day * 11 / 12 ? SleepPhase.Nrem : SleepPhase.Rem;
    }

    internal static long Next(long now, long day)
    {
        long phaseOffset = ((now % day) + day) % day;
        long offset = At(now, day) switch
        {
            SleepPhase.Awake => day * 2 / 3,
            SleepPhase.Nrem => day * 11 / 12,
            _ => day
        };
        long gap = offset - phaseOffset;
        return now > long.MaxValue - gap ? long.MaxValue : now + gap;
    }
}
