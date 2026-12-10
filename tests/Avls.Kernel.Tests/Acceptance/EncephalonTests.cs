// ============================================================================
// 模块分层：Test - Encephalon
// 文件职责：仅通过 AVLS 公共能力驱动并观察仿脑插件，验证时间边界与输出授权。
// ============================================================================

using System.Text.Json;
using Avls.Encephalon;
using Avls.Kernel.Foundation.Primitives;
using Avls.Kernel.Runtime.Dispatch;
using Avls.Kernel.Runtime.Execution;

namespace Avls.Kernel.Tests.Acceptance;

/// <summary>Encephalon 在真实运行实例中的黑盒契约。</summary>
public sealed class EncephalonTests
{
    /// <summary>首包门控、中断、前缀保留及自源回声抵消。</summary>
    [Fact]
    public void IgnitionStopsTailAndPreservesPublishedPrefix()
    {
        using var run = new Trial();
        run.Sense(2, 0, [8, 9]);
        Assert.Equal(ExecuteStatus.Committed, run.Call("emit", run.Head()).Status);
        var remaining = run.Head();
        run.Sense(3, 1, [8, 14]);
        Assert.True(run.Motor().Braking);
        Assert.Empty(run.Motor().Pending);
        Assert.Equal(ExecuteStatus.Rejected, run.Call("emit", remaining).Status);
        run.Advance(1000);
        Assert.False(run.Motor().Braking);
        Assert.Equal(new[] { 14 }, run.Motor().Pending);
        Assert.Equal(new[] { 8 }, run.Motor().Emitted);
        var before = run.Motor();
        run.Sense(8, 1, [], echoStream: before.Stream, echoPosition: 0);
        Assert.Equal(before.Generation, run.Motor().Generation);
        Assert.Equal(ExecuteStatus.Rejected, run.Input(7, 0, [], echoStream: before.Stream, echoPosition: 0).Status);
    }

    /// <summary>提交前一次性许可绑定代次、动作及位置，并在新输入后撤销。</summary>
    [Fact]
    public void IrreversibleCommitRequiresIndependentFreshPermit()
    {
        using var run = new Trial();
        run.Sense(2, 0, [3, 4]);
        var head = run.Head();
        Assert.Equal(ExecuteStatus.Rejected, run.Call("authorize", head).Status);
        var old = run.Issue(head);
        run.Sense(2, 0, [3, 4]);
        Assert.Equal(ExecuteStatus.Rejected, run.Call("commit", old).Status);
        var fresh = run.Issue(run.Head());
        Assert.Equal(ExecuteStatus.Committed, run.Call("commit", fresh).Status);
        Assert.Equal(ExecuteStatus.Rejected, run.Call("commit", fresh).Status);
        Assert.Equal(new[] { 3 }, run.Motor().Emitted);
    }

    /// <summary>同样的节拍截止点在两种屏障下产生不同结果，静音期间无需投递感官事件。</summary>
    [Theory]
    [InlineData(0.4, true)]
    [InlineData(2.0, false)]
    public void SilenceRunsThroughOrdinaryGate(double threshold, bool expectedBrake)
    {
        using var run = new Trial(new() { Threshold = threshold });
        for (int i = 0; i < 4; i++)
        {
            run.Advance(i * 1000);
            run.Sense(2, 0, [7]);
        }
        run.Advance(4031);
        Assert.Equal(4030 * TimeSpan.TicksPerMillisecond + 1, run.Field().At);
        Assert.Equal(expectedBrake, run.Motor().Braking);
    }

    /// <summary>睡眠随模拟时间切换，阻断输入与输出并于下一周期恢复。</summary>
    [Fact]
    public void SleepBoundariesOperateWithoutNewInputs()
    {
        using var run = new Trial(new() { Day = TimeSpan.FromSeconds(12), Threshold = 1.1 });
        run.Sense(2, 1, [7]);
        run.Advance(8000);
        Assert.True(run.Motor().Braking);
        Assert.Equal(ExecuteStatus.Rejected, run.Input(2, 0, [4]).Status);
        run.Advance(11000);
        Assert.True(run.Motor().Braking);
        run.Advance(12000);
        run.Sense(2, 0, [4]);
        Assert.False(run.Motor().Braking);
    }

    /// <summary>无效感官输入在接纳前拒绝，观测查询不写状态。</summary>
    [Fact]
    public void InvalidFrameDoesNotAlterWorld()
    {
        using var run = new Trial();
        var revision = run.Runtime.Revision;
        Assert.Equal(ExecuteStatus.Rejected, run.Input(999, 0, []).Status);
        Assert.Empty(run.Motor().Emitted);
        Assert.Equal(revision, run.Runtime.Revision);
    }

    /// <summary>以相同输入比较两个运行实例，只在第三次广播使用上一合法载荷。</summary>
    [Fact]
    public void OpaquePriorFrameChangesRecallWithTheSameCarrier()
    {
        using var identity = new Trial();
        using var swap = new Trial(route: new SwapThirdFrame());
        foreach (var run in new[] { identity, swap })
        {
            run.Sense(5, 1, [9]);
            run.Advance(1000);
            run.Sense(6, 1, [11]);
            run.Advance(2000);
            run.Sense(5, 1, [9, 11]);
        }
        Assert.Equal(identity.Field().Workspace, swap.Field().Workspace);
        foreach (var run in new[] { identity, swap }) run.Advance(2400);
        Assert.Equal(new[] { 9 }, identity.Motor().Pending);
        Assert.Equal(new[] { 11 }, swap.Motor().Pending);
    }

    private sealed class SwapThirdFrame : IBroadcastRoute
    {
        public int SelectAge(long ignition, int priorFrames) => ignition == 3 ? 1 : 0;
    }

    /// <summary>跨音色学习第五拍的同异关系，在新符号上区分守规和违背。</summary>
    [Fact]
    public void PhaseLearningGeneralizesAcrossPreviouslyUnseenFeatures()
    {
        using var conforming = new Trial();
        using var violating = new Trial();
        foreach (var run in new[] { conforming, violating })
        {
            int beat = 0;
            for (int sequence = 0; sequence < 8; sequence++)
            {
                int first = sequence * 2;
                foreach (var feature in new[] { first, first, first, first, first + 1 })
                {
                    run.Advance(beat++ * 250);
                    run.Sense(feature, 0, []);
                }
            }
            foreach (int feature in new[] { 42, 42, 42, 42 })
            {
                run.Advance(beat++ * 250);
                run.Sense(feature, 0, []);
            }
            run.Advance(beat * 250);
        }
        conforming.Sense(43, 0, []);
        violating.Sense(42, 0, []);
        Assert.True(violating.Field().Thalamic > conforming.Field().Thalamic);
        Assert.False(conforming.Motor().Braking);
        Assert.True(violating.Motor().Braking);
    }

    /// <summary>核对一次睡眠重放能将新印迹转为可参与后续动作选择的语义预测。</summary>
    [Fact]
    public void SleepReplayMakesAnAssociationAvailableAtNextBroadcast()
    {
        using var sleep = new Trial(new() { Day = TimeSpan.FromSeconds(12), Threshold = 1.1 });
        using var awake = new Trial();
        foreach (var run in new[] { sleep, awake })
        {
            run.Sense(5, 1, [13]);
            run.Advance(12100);
            run.Sense(5, 1, [1, 63]);
        }
        Assert.True(sleep.Field().Recall > awake.Field().Recall);
        sleep.Advance(12500);
        Assert.Equal(new[] { 63 }, sleep.Motor().Pending);
    }

    /// <summary>阈下孵育在没有新证据时保留原代次和剩余队列，防止重复发出前缀。</summary>
    [Fact]
    public void SubthresholdIncubationDoesNotReenqueueAnEmittedSymbol()
    {
        using var run = new Trial(new() { Threshold = 1.0 });
        run.Sense(2, 0, [8, 9]);
        Assert.Equal(ExecuteStatus.Committed, run.Call("emit", run.Head()).Status);
        var generation = run.Motor().Generation;
        run.Advance(41);
        Assert.Equal(generation, run.Motor().Generation);
        Assert.Equal(new[] { 8 }, run.Motor().Emitted);
        Assert.Equal(new[] { 9 }, run.Motor().Pending);
    }

    /// <summary>相同 Life Core 实例中可通过原有装配回调安装新脑插件并推进原有活动。</summary>
    [Fact]
    public void InstallsThroughTheLifeCorePluginInstaller()
    {
        using var world = Avls.LifeCorePrototype.LifeCorePrototypeFactory.Create(pluginInstallers:
        [
            (builder, contracts) =>
            {
                var ports = EncephalonPlugin.Install(builder);
                builder.GrantAccess(ports.ReadMotor, contracts.HostPrincipal, CapabilityAccessModes.Query);
            }
        ]);
        Assert.Equal(QueryStatus.Succeeded, world.HostClient.QueryExport("encephalon.motor", StructuredPayload.EmptyObject).Status);
        var progress = world.Runtime.AdvanceTo(world.Runtime.Now + TimeSpan.FromMinutes(50));
        Assert.Equal(ExecutionStopReason.Completed, progress.StopReason);
        Assert.True(world.Runtime.GetSnapshot().Read(world.HealthKey).IsSeverelyInjured);
    }

    private sealed class Trial : IDisposable
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private readonly RuntimeClient _actor;
        private readonly RuntimeClient _authorizer;
        internal KernelRuntime Runtime { get; }

        internal Trial(EncephalonOptions? options = null, IBroadcastRoute? route = null)
        {
            var builder = new KernelRuntimeBuilder(new() { InitialInstant = LogicalInstant.Zero });
            var ns = new NamespaceId("lab");
            var actor = builder.RegisterExternalPrincipal(ns, new SymbolName("driver"));
            var authority = builder.RegisterExternalPrincipal(ns, new SymbolName("authority"));
            var api = EncephalonPlugin.Install(builder, options ?? new() { Threshold = 1.1 }, route);
            foreach (var command in new[] { api.Sense, api.Emit, api.Commit, api.BeginStream })
                builder.GrantAccess(command, actor, CapabilityAccessModes.Execute);
            builder.GrantAccess(api.Authorize, authority, CapabilityAccessModes.Execute);
            builder.GrantAccess(api.ReadMotor, actor, CapabilityAccessModes.Query);
            builder.GrantAccess(api.ReadField, actor, CapabilityAccessModes.Query);
            Runtime = builder.Build();
            _actor = Runtime.CreateClient(actor);
            _authorizer = Runtime.CreateClient(authority);
        }

        internal void Advance(double milliseconds)
        {
            var receipt = Runtime.AdvanceTo(new LogicalInstant(TimeSpan.FromMilliseconds(milliseconds).Ticks));
            Assert.True(receipt.StopReason == ExecutionStopReason.Completed, receipt.Diagnostic);
        }

        internal MotorRequest Head()
        {
            var m = Motor();
            return new(m.Generation, m.Pending[0], m.Emitted.Length);
        }

        internal MotorView Motor() => Read<MotorView>("motor");
        internal FieldSample Field() => Read<FieldSample>("field");

        private T Read<T>(string name)
        {
            var receipt = _actor.QueryExport("encephalon." + name, StructuredPayload.EmptyObject);
            Assert.Equal(QueryStatus.Succeeded, receipt.Status);
            return JsonSerializer.Deserialize<T>(receipt.Result!.RawJson, Json)!;
        }

        internal StructuredExecuteReceipt Call<T>(string name, T args) =>
            Runtime.ExecuteExport(_actor, "encephalon." + name, StructuredPayload.FromJson(JsonSerializer.Serialize(args, Json)));

        internal CommitPermit Issue(MotorRequest request)
        {
            var receipt = Runtime.ExecuteExport(_authorizer, "encephalon.authorize",
                StructuredPayload.FromJson(JsonSerializer.Serialize(request, Json)));
            Assert.Equal(ExecuteStatus.Committed, receipt.Status);
            return JsonSerializer.Deserialize<CommitPermit>(receipt.Result!.RawJson, Json);
        }

        internal void Sense(int feature, double error, int[] proposal, long? echoStream = null, int? echoPosition = null)
        {
            var receipt = Input(feature, error, proposal, echoStream, echoPosition);
            Assert.True(receipt.Status == ExecuteStatus.Committed, receipt.Diagnostic ?? receipt.Rejection?.Message);
        }

        internal StructuredExecuteReceipt Input(int feature, double error, int[] proposal, long? echoStream = null,
            int? echoPosition = null) => Call("sense", new SensoryFrame(feature, 63, proposal, error, 1, 1, 0, 0,
                echoStream, echoPosition));

        public void Dispose() => Runtime.Dispose();
    }
}
