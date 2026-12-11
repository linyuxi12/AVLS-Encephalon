// ============================================================================
// 模块分层：Life Core - Encephalon
// 文件职责：向 AVLS 注册系统 A 的独立所有者、预测边界及最小授权端口。
// ============================================================================

using Avls.Kernel.Foundation.Primitives;
using Avls.Kernel.Foundation.State;
using Avls.Kernel.Foundation.Transactions;
using Avls.Kernel.Runtime.Dispatch;
using Avls.Kernel.Runtime.Execution;
using Avls.Kernel.Runtime.Scheduling;

namespace Avls.Encephalon;

/// <summary>宿主在 Build 前按角色分别授权的输入、可逆输出、不可逆许可和观测端口。</summary>
/// <param name="Sense">提交领域观察与待发符号。</param>
/// <param name="ReadMotor">只读的逻辑输出视图。</param>
/// <param name="ReadField">只读的表面电流采样。</param>
/// <param name="Emit">提交可逆流的队首。</param>
/// <param name="Authorize">签发单次动作许可，应授予独立授权主体。</param>
/// <param name="Commit">核销许可，宿主仅在成功提交后派发副作用。</param>
/// <param name="BeginStream">清理旧流，开启独立前缀。</param>
public sealed record EncephalonPorts(ExportId Sense, ExportId ReadMotor, ExportId ReadField,
    ExportId Emit, ExportId Authorize, ExportId Commit, ExportId BeginStream)
{
    /// <summary>一次提交完整感知并取得同一事务的脑响应。</summary>
    public ExportId Perceive { get; init; }
    /// <summary>只读整脑快照。</summary>
    public ExportId ReadBrain { get; init; }
}

/// <summary>为现有 AVLS 实例装配仿脑核心，全部可变状态归属于该实例的插件所有者。</summary>
public static class EncephalonPlugin
{
    /// <summary>注册一个实例，返回默认仅显式授权的端口。可选路由仅改变编码内容。</summary>
    /// <param name="builder">尚未冻结且未装配此插件的构建器。</param>
    /// <param name="options">动力学参数，省略时采用默认值。</param>
    /// <param name="broadcastRoute">可信的纯载荷选择策略，省略时恒等传递。</param>
    /// <returns>与本次装配绑定的公共导出标识。</returns>
    /// <exception cref="ArgumentOutOfRangeException">动力学参数超出界限。</exception>
    public static EncephalonPorts Install(KernelRuntimeBuilder builder, EncephalonOptions? options = null,
        IBroadcastRoute? broadcastRoute = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        options ??= new();
        options.Validate();
        var ns = new NamespaceId("life.encephalon");
        var owner = builder.RegisterOwner(ns, new SymbolName("brain"));
        var dynamics = new BrainDynamics(options, broadcastRoute ?? new IdentityRoute());
        var initial = new BrainState();
        initial.Sequence.Phases = Enumerable.Range(0, options.SequenceLength).Select(_ => new PhaseTrace()).ToArray();
        var key = builder.RegisterState(owner, new SymbolName("state"), initial, new JsonValueCodec<BrainState>());

        var tick = builder.RegisterTransaction<Unit>(owner, ns, new SymbolName("boundary"), (ctx, _) =>
        {
            var state = ctx.Read(key);
            state.Version = checked(state.Version + 1);
            dynamics.Boundary(state, ctx.Now.Ticks);
            ctx.Write(key, state);
        }, TransactionPermissions.Predictable);
        builder.RegisterPrediction(owner, (view, now, horizon) =>
        {
            var next = new LogicalInstant(dynamics.Next(view.Read(key), now.Ticks));
            return next > now && next <= horizon ? [PredictionCandidate.Create(next, tick, Unit.Value)] : [];
        });

        var ports = new BrainPorts(builder, owner, ns, key);
        var sense = ports.Command<SensoryFrame, Unit>("sense", "输入特征、内感和底座候选符号", Wire.Sensory,
            Wire.Empty, (ctx, state, f) =>
        {
            if (CircadianClock.At(ctx.Now.Ticks, options.Day.Ticks) != SleepPhase.Awake)
                ctx.Reject("ASLEEP", "Sensory input is gated during sleep.");
            if (f.EchoStream.HasValue || f.EchoPosition.HasValue)
            {
                if (f.EchoStream != state.Motor.Stream || f.EchoPosition is not int index ||
                    index < 0 || index >= state.Motor.Emitted.Count || state.Motor.Emitted[index] != f.Feature)
                    ctx.Reject("UNKNOWN_ECHO", "No matching emitted symbol.");
                return Unit.Value;
            }
            dynamics.Observe(state, f, ctx.Now.Ticks);
            return Unit.Value;
        });
        var motor = ports.Query("motor", "读取当前代次、待发动作和确切已提交前缀", Wire.Motor, (s, now) =>
            s.Motor.View() with { Braking = s.Motor.Braking || CircadianClock.At(now, options.Day.Ticks) != SleepPhase.Awake });
        var field = ports.Query("field", "读取最近一次模型局部场电流样本", Wire.Field, (s, _) => s.Field);

        var emit = ports.Command<MotorRequest, Unit>("emit", "逻辑提交一个可逆流符号", Wire.Request, Wire.Empty,
            (ctx, s, request) =>
            {
                Ready(ctx, s.Motor, request, options);
                s.Motor.Emit(request);
                return Unit.Value;
            });
        var authorize = ports.Command<MotorRequest, CommitPermit>("authorize", "签发独立的不可逆动作许可",
            Wire.Request, Wire.Permit, (ctx, s, request) =>
            {
                Ready(ctx, s.Motor, request, options);
                var ticket = new CommitPermit(checked(++s.Motor.LastSerial), request);
                s.Motor.Permit = ticket;
                return ticket;
            });
        var commit = ports.Command<CommitPermit, Unit>("commit", "同步核销许可并逻辑提交不可逆动作",
            Wire.Permit, Wire.Empty, (ctx, s, ticket) =>
            {
                if (s.Motor.Permit != ticket) ctx.Reject("INVALID_PERMIT", "Permit is absent, stale or consumed.");
                Ready(ctx, s.Motor, ticket.Request, options);
                s.Motor.Emit(ticket.Request);
                return Unit.Value;
            });
        var begin = ports.Command<Unit, Unit>("begin_stream", "关闭旧流并开启新的有界输出前缀",
            Wire.Empty, Wire.Empty, (ctx, s, _) =>
            {
                if (s.Motor.Braking || CircadianClock.At(ctx.Now.Ticks, options.Day.Ticks) != SleepPhase.Awake)
                    ctx.Reject("GATED", "Stream is locked.");
                s.Motor.BeginStream();
                s.Workspace.IncubateAt = null;
                s.Workspace.Waiting = null;
                return Unit.Value;
            });
        var unified = new IntegratedPerception(dynamics, options);
        return new(sense, motor, field, emit, authorize, commit, begin)
        {
            Perceive = ports.Command<BrainTurn, BrainView>("perceive", "提交整脑感知并取得本次响应",
                Wire.Turn, Wire.Brain, unified.Receive),
            ReadBrain = ports.Query("brain", "读取整脑相位、输出及表面电流", Wire.Brain, (s, now) => s.View(now, options))
        };
    }

    private static void Ready(TransactionContext ctx, MotorState motor, MotorRequest request, EncephalonOptions options)
    {
        if (CircadianClock.At(ctx.Now.Ticks, options.Day.Ticks) != SleepPhase.Awake || !motor.CanEmit(request))
            ctx.Reject("OUTPUT_GATED", "Output is locked, full or no longer matches the requested position.");
    }
}
