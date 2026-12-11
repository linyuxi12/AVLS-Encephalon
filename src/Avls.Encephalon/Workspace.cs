// ============================================================================
// 模块分层：Life Core - Encephalon
// 文件职责：维护点火载波、静默痕迹输入与固定宽度广播，限制工作空间与等待队列。
// ============================================================================

namespace Avls.Encephalon;

internal sealed record GateInput(BroadcastPayload Payload, double Error, int[] Proposal, bool Omission = false,
    bool ChooseOne = false, int? PreferredAction = null);
internal sealed record WorkspaceSlot(BroadcastPayload Payload, long At, int? PrefixTail);

internal sealed class Workspace
{
    internal const long PulseTicks = TimeSpan.TicksPerMillisecond * 20;
    public double Voltage { get; set; }
    public double Inhibition { get; set; }
    public long Ignitions { get; set; }
    public long? PulseAt { get; set; }
    public long LastPulse { get; set; }
    public int? ControlledAction { get; set; }
    public int ControlledCue { get; set; }
    public bool ControlledFromPercept { get; set; }
    public List<WorkspaceSlot> Slots { get; set; } = [];
    public List<BroadcastPayload> FrameHistory { get; set; } = [];
    public GateInput? Waiting { get; set; }
    public long? IncubateAt { get; set; }

    internal void Decay(long now)
    {
        var elapsed = Math.Max(0, ((double)now - LastPulse) / TimeSpan.TicksPerSecond);
        Voltage *= Math.Exp(-elapsed / 0.045);
        Inhibition *= Math.Exp(-elapsed / 0.24);
        LastPulse = now;
    }

    internal void Start(long now, double drive, double threshold)
    {
        Ignitions = checked(Ignitions + 1);
        Voltage = Math.Max(1, drive / threshold);
        PulseAt = BrainTime.After(now, PulseTicks);
        LastPulse = now;
    }

    internal bool Step(long now, out double current)
    {
        // 快速再入兴奋与慢抑制共同决定剩余广播时间，信息载荷不进入载波方程。
        double feedback = 0.65 / (1 + Math.Exp(-8 * (Voltage - 0.55)));
        Inhibition = 0.95 * Inhibition + 0.14 * Voltage;
        current = feedback + 0.35 * Inhibition;
        Voltage = Math.Max(0, 0.65 * Voltage + feedback - 0.35 * Inhibition);
        LastPulse = now;
        bool active = Voltage >= 0.5;
        PulseAt = active ? BrainTime.After(now, PulseTicks) : null;
        return active;
    }
}

internal sealed class IdentityRoute : IBroadcastRoute
{
    public int SelectAge(long ignition, int priorFrames) => 0;
}
