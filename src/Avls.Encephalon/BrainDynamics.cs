// ============================================================================
// 模块分层：Life Core - Encephalon
// 文件职责：协调外感、缺拍、睡眠和广播事件，保持同一逻辑时刻的因果顺序。
// ============================================================================

namespace Avls.Encephalon;

internal sealed class BrainDynamics(EncephalonOptions options, IBroadcastRoute route)
{
    internal void Observe(BrainState state, SensoryFrame frame, long now, bool chooseOne = false, int? preferredAction = null)
    {
        var (body, memory, motor) = (state.Body, state.Memory, state.Motor);
        var relief = body.Sample(frame);
        if (chooseOne && motor.FeedbackAction is null && state.Sequence.Previous >= 0)
            memory.Graph.Learn(state.Sequence.Previous, frame.Feature, 0.25);
        if (motor.FeedbackCue is int prior && motor.FeedbackAction is int action)
        {
            if (motor.FeedbackFromPercept)
                memory.Consequences.Observe(action, frame.Feature);
            memory.Habits.Learn(prior, action, relief, 0.15 + 0.3 * Math.Abs(body.Dopamine));
            if (motor.FeedbackIgnition is long ordinal)
            {
                int index = memory.Episodes.FindIndex(e => e.Ignition == ordinal);
                if (index >= 0) memory.Episodes[index] = memory.Episodes[index] with { ObservedRelief = relief };
            }
            motor.FeedbackAction = null;
            motor.FeedbackIgnition = null;
        }
        memory.Valence[frame.Feature] += 0.25 * (relief - memory.Valence[frame.Feature]);
        var (cue, error) = state.Sequence.Encode(frame, now, options, memory.Graph.Predict(state.Sequence.Previous));
        var trace = state.Workspace.Slots.LastOrDefault(slot => slot.Payload.Phase == cue.Phase &&
            slot.Payload.Relation == cue.Relation && slot.Payload.Feature == cue.Feature);
        if (trace != null)
        {
            var facilitation = Math.Exp(-((double)now - trace.At) / options.BufferDecay.Ticks);
            error = Math.Max(frame.PredictionError, error - 0.3 * facilitation);
        }
        error += memory.Habits.Competition(cue.Feature, frame.Proposed);
        RouteInput(state, new GateInput(cue, error, frame.Proposed, ChooseOne: chooseOne, PreferredAction: preferredAction),
            now, canIncubate: true);
    }

    private void RouteInput(BrainState state, GateInput input, long now, bool canIncubate, bool preserveQueue = false)
    {
        var (ws, memory, body) = (state.Workspace, state.Memory, state.Body);
        var feature = input.Payload.Feature;
        if (ws.PulseAt is null) ws.Decay(now);
        double habituation = input.Proposal.Length == 0 ? 0 : Math.Max(0, input.ChooseOne
            ? input.Proposal.Max(action => memory.Habits.Score(feature, action))
            : memory.Habits.Score(feature, input.Proposal[0]));
        var (drive, threshold) = Thalamus.Evaluate(body, input.Error, memory.Valence[feature],
            feature == input.Payload.Goal, habituation, ws.Voltage, options);
        state.Field = new(now, Math.Abs(input.Error), drive, 0, 0);
        if (ws.PulseAt.HasValue)
        {
            ws.Waiting = input;
            return;
        }
        ws.Waiting = null;
        ws.IncubateAt = null;
        if (options.EnableWorkspace && drive >= threshold)
        {
            Ignite(state, input, now, drive, threshold);
            return;
        }
        memory.Graph.Spread(feature, 0.5 + body.Acetylcholine);
        var fast = input.Proposal.ToArray();
        if (input.ChooseOne)
        {
            int? chosen = ActionSelection.Choose(input, input.Payload, memory, null, broadcast: false);
            fast = chosen is int action ? [action] : [];
        }
        else if (fast.Length > 1)
        {
            var habit = fast.MaxBy(a => memory.Habits.Score(feature, a));
            if (memory.Habits.Score(feature, habit) > 0.1) fast = [habit];
        }
        if (!input.Omission && !preserveQueue) state.Motor.Replace(false, fast, feature, fromPercept: input.ChooseOne);
        if (canIncubate && options.EnableWorkspace && drive >= 0.75 * threshold)
        {
            ws.Waiting = input;
            ws.IncubateAt = BrainTime.After(now, Workspace.PulseTicks * 2);
        }
    }

    private void Ignite(BrainState state, GateInput input, long now, double drive, double threshold)
    {
        var (ws, memory, motor) = (state.Workspace, state.Memory, state.Motor);
        motor.Replace(true, [], input.Payload.Feature);
        ws.Start(now, drive, threshold);
        int age = route.SelectAge(ws.Ignitions, ws.FrameHistory.Count);
        if (age < 0 || age > ws.FrameHistory.Count)
            throw new InvalidOperationException("Broadcast route selected an unavailable frame.");
        var cue = age == 0 ? input.Payload : ws.FrameHistory[^age];
        if (ws.FrameHistory.Count == 64) ws.FrameHistory.RemoveAt(0);
        ws.FrameHistory.Add(input.Payload);

        // 四块读取同一份路由后的编码；先检索旧印迹，随后才写入此次经历。
        double valence = memory.Valence[cue.Feature];
        int? semantic = memory.Graph.Spread(cue.Feature, 1 + state.Body.Acetylcholine);
        var episode = Hippocampus.Recall(memory.Episodes, cue);
        int? tail = motor.Emitted.Count > 0 ? motor.Emitted[^1] : null;
        ws.Slots.Add(new(cue, now, tail));
        if (ws.Slots.Count > options.Slots) ws.Slots.RemoveAt(0);
        var choices = input.Proposal.Distinct().ToList();
        // 校准器将已提交前缀带入重规划。若有其他候选，避免把截断位置的符号再发一次。
        if (!input.ChooseOne && choices.Count > 1 && tail.HasValue) choices.Remove(tail.Value);
        ws.ControlledFromPercept = input.ChooseOne;
        ws.ControlledAction = input.ChooseOne ? ActionSelection.Choose(input, cue, memory, episode, broadcast: true) :
            choices.Count == 0 ? null :
            memory.Habits.Choose(cue.Feature, choices, episode?.Action, semantic, valence, state.Body, ws.Ignitions);
        ws.ControlledCue = cue.Feature;
        Hippocampus.Imprint(memory.Episodes, new(cue, ws.ControlledAction ?? -1, valence, input.Error, now, ws.Ignitions));
        state.Field = new(now, input.Error, drive, drive, Math.Abs(valence) +
            (semantic.HasValue ? 1 : 0) + (episode is null ? 0 : 1) + Math.Abs(memory.Habits.Score(cue.Feature, ws.ControlledAction ?? -1)));
    }

    internal long Next(BrainState s, long now)
    {
        long next = CircadianClock.Next(now, options.Day.Ticks);
        foreach (var time in new[] { s.Sequence.Deadline, s.Workspace.PulseAt, s.Workspace.IncubateAt })
            if (time.HasValue && time > now) next = Math.Min(next, time.Value);
        return next;
    }

    internal void Boundary(BrainState s, long now)
    {
        var ws = s.Workspace;
        var phase = CircadianClock.At(now, options.Day.Ticks);
        if (phase != SleepPhase.Awake || (now % options.Day.Ticks == 0))
        {
            s.Sequence.Sleep();
            ws.PulseAt = ws.IncubateAt = null;
            ws.Waiting = null;
            ws.Slots.Clear();
            ws.ControlledAction = null;
            ws.Decay(now);
            s.Motor.Replace(phase != SleepPhase.Awake, [], s.Motor.Cue);
            if (phase != SleepPhase.Awake)
            {
                Hippocampus.Replay(s.Memory, phase == SleepPhase.Rem);
                s.Body.Norepinephrine = 0;
                s.Body.Acetylcholine = phase == SleepPhase.Rem ? 1 : 0.2;
            }
            s.Field = new(now, 0, 0, 0, 0);
            return;
        }
        if (ws.PulseAt == now)
        {
            bool active = ws.Step(now, out var current);
            s.Field = new(now, 0, 0, current, 0);
            if (!active)
            {
                s.Motor.Replace(false, ws.ControlledAction is int action ? [action] : [], ws.ControlledCue, ws.Ignitions,
                    ws.ControlledFromPercept);
                if (ws.Waiting is { } waiting) RouteInput(s, waiting, now, true);
            }
        }
        if (ws.IncubateAt == now && ws.Waiting is { } pending)
        {
            ws.IncubateAt = null;
            var association = s.Memory.Graph.Predict(pending.Payload.Feature);
            double gain = association == pending.Payload.Goal ? 0.3 : 0;
            // 孵育期间已经放行的符号不能重新排队。若本次破门只从仍未提交的候选中重规划。
            // 感知入口的数组是可选动作集合。快路尚未提交时，孵育可重新比较全部选择。
            var remaining = pending.Omission || (pending.ChooseOne && s.Motor.Pending.Count > 0)
                ? pending.Proposal : s.Motor.Pending.ToArray();
            RouteInput(s, pending with { Error = pending.Error + gain, Proposal = remaining }, now,
                canIncubate: false, preserveQueue: true);
        }
        if (s.Sequence.Deadline == now)
        {
            s.Sequence.Deadline = null;
            var phaseTrace = s.Sequence.Phases[s.Sequence.NextPhase];
            int expected = phaseTrace.Feature >= 0 ? phaseTrace.Feature : s.Sequence.Previous;
            var cue = new BroadcastPayload(expected, 0, s.Sequence.NextPhase, s.Motor.Cue);
            RouteInput(s, new(cue, Math.Min(1.3, 0.55 + s.Sequence.Intervals * 0.12), [], Omission: true), now, false);
        }
    }
}
