// ============================================================================
// 模块分层：Test - Encephalon 独立测试
// 文件职责：通过公开 AVLS 端口运行点火、静音缺拍和提交许可的烟雾测试。
// ============================================================================

using System.Text;
using System.Text.Json;
using Avls.Encephalon;
using Avls.Kernel.Foundation.Primitives;
using Avls.Kernel.Runtime.Dispatch;
using Avls.Kernel.Runtime.Execution;

Console.OutputEncoding = Encoding.UTF8;
var scenarios = new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase)
{
    ["braking"] = CheckBraking,
    ["omission"] = CheckOmission,
    ["permit"] = CheckPermit,
    ["whole-brain"] = IntegratedChecks.WholeBrain,
    ["sleep"] = IntegratedChecks.Sleep,
    ["model"] = IntegratedChecks.Model,
    ["sequence"] = IntegratedChecks.Sequence,
    ["stream"] = IntegratedChecks.Stream,
    ["composition"] = () => CompositionStudy.Check()
};

if (args.Length == 1 && scenarios.TryGetValue(args[0], out var scenario))
{
    scenario();
    Console.WriteLine($"PASS {args[0]}");
}
else if (args is ["study", var report])
{
    CompositionStudy.Run(report);
}
else if (args.Length == 0)
{
    foreach (var (name, run) in scenarios)
    {
        run();
        Console.WriteLine($"PASS {name}");
    }
}
else
{
    Console.Error.WriteLine("Usage: run-tests.cmd [braking|omission|permit|whole-brain|sleep|model|sequence|stream|composition|study <report.json>]");
    return 2;
}

return 0;

static void CheckBraking()
{
    using var brain = new Driver(1.1);
    brain.Sense(2, 0, [8, 9]);
    Driver.Require(brain.Call("emit", brain.Head()), ExecuteStatus.Committed);
    var oldHead = brain.Head();
    brain.Sense(3, 1, [8, 14]);
    var stopped = brain.Motor();
    Driver.Check(stopped.Braking && stopped.Pending.Length == 0 && stopped.Emitted.SequenceEqual([8]),
        "点火应清空待发队列并保留已提交前缀。");
    Driver.Require(brain.Call("emit", oldHead), ExecuteStatus.Rejected);
    brain.Advance(1000);
    var recovered = brain.Motor();
    Driver.Check(!recovered.Braking && recovered.Pending.SequenceEqual([14]) && recovered.Emitted.SequenceEqual([8]),
        "重新规划后应保留前缀 8，并等待提交动作 14。");
    Console.WriteLine($"点火后保留 [{string.Join(", ", recovered.Emitted)}]，新候选 [{string.Join(", ", recovered.Pending)}]");
}

static void CheckOmission()
{
    foreach (double threshold in new[] { 0.4, 2.0 })
    {
        using var brain = new Driver(threshold);
        for (int beat = 0; beat < 4; beat++)
        {
            brain.Advance(beat * 1000);
            brain.Sense(2, 0, [7]);
        }

        brain.Advance(4031);
        var field = brain.Read<FieldSample>("field");
        var motor = brain.Motor();
        Driver.Check(field.At == 4030 * TimeSpan.TicksPerMillisecond + 1 && motor.Braking == (threshold == 0.4),
            "静音缺拍应在预期边界触发，并遵循普通阈值门控。");
        Console.WriteLine(FormattableString.Invariant($"缺拍 {TimeSpan.FromTicks(field.At).TotalMilliseconds:F4} ms，阈值 {threshold}，急刹 {motor.Braking}"));
    }
}

static void CheckPermit()
{
    using var brain = new Driver(1.1);
    brain.Sense(2, 0, [3, 4]);
    var head = brain.Head();
    Driver.Require(brain.Call("authorize", head), ExecuteStatus.Rejected);
    var permit = brain.Call("authorize", head, authorize: true);
    Driver.Require(permit, ExecuteStatus.Committed);
    if (permit.Result is not { } ticket) throw new InvalidOperationException("许可回执缺少载荷。");
    Driver.Require(brain.Call("commit", ticket), ExecuteStatus.Committed);
    Driver.Require(brain.Call("commit", ticket), ExecuteStatus.Rejected);
    Driver.Check(brain.Motor().Emitted.SequenceEqual([3]), "许可只能提交一次。");
    Console.WriteLine("执行主体无法自行签发许可，已核销的许可重放被拒绝。");
}

internal sealed class Driver : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly KernelRuntime _runtime;
    private readonly RuntimeClient _actor;
    private readonly RuntimeClient _authority;

    internal RuntimeClient Observer => _actor;

    internal Driver(double threshold, IBroadcastRoute? route = null, TimeSpan? day = null)
    {
        var builder = new KernelRuntimeBuilder(new() { InitialInstant = LogicalInstant.Zero });
        var ns = new NamespaceId("smoke");
        var actor = builder.RegisterExternalPrincipal(ns, new SymbolName("actor"));
        var authority = builder.RegisterExternalPrincipal(ns, new SymbolName("authority"));
        var ports = EncephalonPlugin.Install(builder, new() { Threshold = threshold, Day = day ?? TimeSpan.FromHours(24) }, route);
        builder.GrantAccess(ports.Perceive, actor, CapabilityAccessModes.Execute);
        builder.GrantAccess(ports.ReadBrain, actor, CapabilityAccessModes.Query);
        builder.GrantAccess(ports.BeginStream, actor, CapabilityAccessModes.Execute);
        builder.GrantAccess(ports.Sense, actor, CapabilityAccessModes.Execute);
        builder.GrantAccess(ports.Emit, actor, CapabilityAccessModes.Execute);
        builder.GrantAccess(ports.Commit, actor, CapabilityAccessModes.Execute);
        builder.GrantAccess(ports.Authorize, authority, CapabilityAccessModes.Execute);
        builder.GrantAccess(ports.ReadMotor, actor, CapabilityAccessModes.Query);
        builder.GrantAccess(ports.ReadField, actor, CapabilityAccessModes.Query);
        _runtime = builder.Build();
        _actor = _runtime.CreateClient(actor);
        _authority = _runtime.CreateClient(authority);
    }

    internal void Sense(int feature, double error, int[] proposal) =>
        Require(Call("sense", new SensoryFrame(feature, 63, proposal, error, 1, 1, 0, 0)), ExecuteStatus.Committed);

    internal void Advance(int milliseconds)
    {
        var receipt = _runtime.AdvanceTo(new LogicalInstant(TimeSpan.FromMilliseconds(milliseconds).Ticks));
        Check(receipt.StopReason == ExecutionStopReason.Completed, $"推进失败 {receipt.StopReason} {receipt.Diagnostic}");
    }

    internal StructuredExecuteReceipt Call<T>(string name, T input, bool authorize = false)
    {
        var payload = input is StructuredPayload encoded
            ? encoded
            : StructuredPayload.FromJson(JsonSerializer.Serialize(input, Json));
        return _runtime.ExecuteExport(authorize ? _authority : _actor, $"encephalon.{name}", payload);
    }

    internal BrainView View() => Read<BrainView>("brain");

    internal BrainView Perceive(BrainTurn turn)
    {
        var receipt = Call("perceive", turn);
        Require(receipt, ExecuteStatus.Committed);
        return JsonSerializer.Deserialize<BrainView>(receipt.Result!.RawJson, Json)!;
    }

    internal MotorView Motor() => Read<MotorView>("motor");

    internal MotorRequest Head()
    {
        var view = Motor();
        if (view.Pending.Length == 0) throw new InvalidOperationException("待发队列为空。");
        return new(view.Generation, view.Pending[0], view.Emitted.Length);
    }

    internal T Read<T>(string name)
    {
        var receipt = _actor.QueryExport($"encephalon.{name}", StructuredPayload.EmptyObject);
        if (receipt.Status != QueryStatus.Succeeded || receipt.Result is not { } result)
            throw new InvalidOperationException($"查询 {name} 失败 {receipt.Status}。");
        return JsonSerializer.Deserialize<T>(result.RawJson, Json)
            ?? throw new InvalidOperationException($"查询 {name} 返回空值。");
    }

    internal static void Require(StructuredExecuteReceipt receipt, ExecuteStatus expected) =>
        Check(receipt.Status == expected, $"期望 {expected}，收到 {receipt.Status} {receipt.Rejection?.Code} {receipt.Diagnostic}。");

    internal static void Check(bool condition, string diagnostic)
    {
        if (!condition) throw new InvalidOperationException(diagnostic);
    }

    public void Dispose() => _runtime.Dispose();
}
