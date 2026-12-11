// ============================================================================
// 模块分层：Life Core - Encephalon
// 文件职责：隔离可逆符号输出、已提交前缀和受权的一次性动作许可。
// ============================================================================

namespace Avls.Encephalon;

internal sealed class MotorState
{
    public long Stream { get; set; }
    public long Generation { get; set; }
    public long LastSerial { get; set; }
    public List<int> Pending { get; set; } = [];
    public List<int> Emitted { get; set; } = [];
    public CommitPermit? Permit { get; set; }
    public bool Braking { get; set; }
    public bool FromPercept { get; set; }
    public bool FeedbackFromPercept { get; set; }
    public int Cue { get; set; }
    public int? FeedbackCue { get; set; }
    public int? FeedbackAction { get; set; }
    public long? SourceIgnition { get; set; }
    public long? FeedbackIgnition { get; set; }

    internal MotorView View() => new(Generation, Braking, Pending.ToArray(), Emitted.ToArray(), Stream);

    internal void Replace(bool braking, IEnumerable<int> proposal, int cue, long? sourceIgnition = null, bool fromPercept = false)
    {
        Generation = checked(Generation + 1);
        Permit = null;
        Braking = braking;
        FromPercept = fromPercept;
        Cue = cue;
        SourceIgnition = sourceIgnition;
        Pending = proposal.ToList();
    }

    internal bool CanEmit(MotorRequest request) =>
        !Braking && Pending.Count > 0 && Emitted.Count < 64 &&
        request.Generation == Generation && request.Position == Emitted.Count && request.Action == Pending[0];

    internal void Emit(MotorRequest request)
    {
        Pending.RemoveAt(0);
        Emitted.Add(request.Action);
        FeedbackFromPercept = FromPercept;
        FeedbackCue = Cue;
        FeedbackAction = request.Action;
        FeedbackIgnition = SourceIgnition;
        Permit = null;
    }

    internal void BeginStream()
    {
        Stream = checked(Stream + 1);
        Emitted.Clear();
        Replace(false, [], Cue);
    }
}
