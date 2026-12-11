using Avls.Kernel.Foundation.Transactions;

namespace Avls.Encephalon;

internal sealed class IntegratedPerception(BrainDynamics dynamics, EncephalonOptions options)
{
    internal BrainView Receive(TransactionContext ctx, BrainState state, BrainTurn turn)
    {
        long now = ctx.Now.Ticks;
        if (turn.ExpectedVersion is long version && version != state.Version - 1)
            ctx.Reject("STALE_PERCEPTION", "The brain changed while this prediction was pending.");
        if (CircadianClock.At(now, options.Day.Ticks) != SleepPhase.Awake)
            ctx.Reject("ASLEEP", "Sensory input is gated during sleep.");

        var percept = turn.Percept;
        var available = percept.AvailableActions;
        if (available.Distinct().Count() != available.Length)
            ctx.Reject("DUPLICATE_ACTION", "Available actions must be distinct.");
        int? preferred = turn.Prediction?.PreferredAction;
        if (preferred is int action && !available.Contains(action))
            ctx.Reject("UNAVAILABLE_ACTION", "The predicted action is unavailable.");

        var frame = new SensoryFrame(percept.Feature, percept.Goal, available,
            turn.Prediction?.PredictionError ?? 0, percept.Energy, percept.Safety, percept.Fatigue, percept.Focus);
        dynamics.Observe(state, frame, now, chooseOne: true, preferredAction: preferred);
        return state.View(now, options);
    }
}
