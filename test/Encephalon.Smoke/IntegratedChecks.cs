using Avls.Encephalon;
using Avls.Kernel.Runtime.Dispatch;
using Avls.Kernel.Runtime.Execution;

internal static class IntegratedChecks
{
    internal static void WholeBrain()
    {
        using var brain = new Driver(1.1);
        var input = new BrainPercept(5, 63, [12, 7]);
        var answer = brain.Perceive(new(input));
        Driver.Check(answer.Phase == "awake" && answer.Motor.Pending.SequenceEqual([7]), "动作集合须选出一个可提交动作。");
        Driver.Require(brain.Call("emit", brain.Head()), ExecuteStatus.Committed);
        var locked = brain.Perceive(new(input with { Feature = 6 }, new(1)));
        Driver.Check(locked.Phase == "ignition" && locked.Motor.Braking && locked.Motor.Emitted.SequenceEqual([7]),
            "同一整脑响应应保留已发前缀并锁定新输出。");
        var revision = locked.Version;
        Driver.Require(brain.Call("perceive", new BrainTurn(input, ExpectedVersion: revision - 1)), ExecuteStatus.Rejected);
        Driver.Require(brain.Call("perceive", new BrainTurn(input, new(0, 9))), ExecuteStatus.Rejected);
        Driver.Require(brain.Call("perceive", new BrainTurn(input with { AvailableActions = [7, 7] })), ExecuteStatus.Rejected);
        Driver.Check(brain.View().Version == revision, "拒绝应原子回滚整脑状态。");
        brain.Advance(450);
        Driver.Check(!brain.View().Motor.Braking && brain.Head().Position == 1, "点火结束后继续同一流。");
        brain.Perceive(new(new(2, 60, [])));
        Driver.Check(brain.Motor().Pending.Length == 0, "被动观察不应自行提出外部动作。");
    }

    internal static void Sleep()
    {
        using var sleep = new Driver(1.1, day: TimeSpan.FromSeconds(12));
        using var awake = new Driver(1.1);
        foreach (var brain in new[] { sleep, awake }) brain.Sense(5, 1, [13]);
        sleep.Advance(8000);
        Driver.Check(sleep.View().Phase == "nrem" && sleep.Motor().Braking, "应进入 NREM。");
        Driver.Require(sleep.Call("perceive", new BrainTurn(new(5, 63, [1]))), ExecuteStatus.Rejected);
        sleep.Advance(11000);
        Driver.Check(sleep.View().Phase == "rem", "应进入 REM。");
        foreach (var brain in new[] { sleep, awake })
        {
            brain.Advance(12100);
            brain.Sense(5, 1, [1, 63]);
        }
        Driver.Check(sleep.View().Field.Recall > awake.View().Field.Recall, "离线重放应改变清醒后检索。");
        sleep.Advance(12500);
        Driver.Check(sleep.Head().Action == 63, "产出的语义联想应参与动作仲裁。");
    }

    internal static void Sequence()
    {
        using var same = new Driver(1.1);
        using var different = new Driver(1.1);
        foreach (var brain in new[] { same, different })
        {
            int beat = 0;
            for (int pair = 0; pair < 8; pair++)
            {
                int tone = 2 * pair;
                foreach (int feature in new[] { tone, tone, tone, tone, tone + 1 })
                {
                    brain.Advance(beat++ * 250);
                    brain.Sense(feature, 0, []);
                }
            }
            for (int i = 0; i < 4; i++)
            {
                brain.Advance(beat++ * 250);
                brain.Sense(42, 0, []);
            }
            brain.Advance(beat * 250);
        }
        same.Sense(42, 0, []);
        different.Sense(43, 0, []);
        Driver.Check(same.View().Field.Thalamic > different.View().Field.Thalamic &&
            same.View().Phase == "ignition" && different.View().Phase == "awake", "新音色应泛化最后一拍的关系规律。");
    }

    internal static void Stream()
    {
        using var brain = new Driver(1.1);
        brain.Sense(2, 0, [8, 9]);
        Driver.Require(brain.Call("emit", brain.Head()), ExecuteStatus.Committed);
        var old = brain.Head();
        var before = brain.Motor();
        var echo = new SensoryFrame(8, 63, [], 1, 1, 1, 0, 0, before.Stream, 0);
        Driver.Require(brain.Call("sense", echo), ExecuteStatus.Committed);
        Driver.Check(brain.Motor().Generation == before.Generation, "自源回声不应重启决策。");
        Driver.Require(brain.Call("sense", echo with { Feature = 7 }), ExecuteStatus.Rejected);
        Driver.Require(brain.Call("begin_stream", StructuredPayload.EmptyObject), ExecuteStatus.Committed);
        Driver.Require(brain.Call("emit", old), ExecuteStatus.Rejected);
        Driver.Require(brain.Call("sense", echo), ExecuteStatus.Rejected);
        Driver.Check(brain.Motor().Emitted.Length == 0 && brain.Motor().Stream == before.Stream + 1, "新流应独立保存前缀。");
    }

    internal static void Model() => CheckModelAsync().GetAwaiter().GetResult();

    private static async Task CheckModelAsync()
    {
        using var brain = new Driver(1.1);
        var percept = new BrainPercept(5, 63, [2, 7]);
        ValueTask<StructuredExecuteReceipt> Submit(StructuredPayload input, CancellationToken token) =>
            ValueTask.FromResult(brain.Call("perceive", input));
        var ready = new BrainModelBridge(brain.Observer, new Predictor(() => { }), Submit);
        Driver.Require(await ready.PerceiveAsync(percept), ExecuteStatus.Committed);
        Driver.Check(brain.Head().Action == 7, "宿主模型偏好应进入同一决策通道。");
        var stale = new BrainModelBridge(brain.Observer, new Predictor(() => brain.Sense(4, 0, [9])), Submit);
        var rejected = await stale.PerceiveAsync(percept);
        Driver.Check(rejected.Status == ExecuteStatus.Rejected && rejected.Rejection?.Code == "STALE_PERCEPTION",
            "新的感知应使在途预测过期。");
        long before = brain.View().Version;
        try
        {
            await ready.PerceiveAsync(percept, new CancellationToken(true));
            throw new InvalidOperationException("取消必须在提交前生效。");
        }
        catch (OperationCanceledException) { }
        Driver.Check(brain.View().Version == before, "取消不能提交任何动作。");
    }

    private sealed class Predictor(Action whileComputing) : IBrainPredictor
    {
        public ValueTask<BrainPrediction> PredictAsync(BrainPercept percept, BrainView before, CancellationToken token)
        {
            whileComputing();
            percept.AvailableActions[0] = 33;
            return ValueTask.FromResult(new BrainPrediction(0, 7));
        }
    }
}
