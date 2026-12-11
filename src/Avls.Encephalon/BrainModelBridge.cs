using System.Text.Json;
using Avls.Kernel.Runtime.Dispatch;
using Avls.Kernel.Runtime.Execution;

namespace Avls.Encephalon;

/// <summary>宿主拥有推理资源和外部 I/O。预测结果只能影响本次输入的误差与动作偏好。</summary>
public interface IBrainPredictor
{
    /// <summary>依据已提交的公开脑快照及当前感知进行预测。调用在 AVLS 事务外执行。</summary>
    ValueTask<BrainPrediction> PredictAsync(BrainPercept percept, BrainView before, CancellationToken cancellationToken);
}

/// <summary>把宿主预测器接到同一感知入口。宿主提供驱动方式，可使用现有的有界宿主队列。</summary>
public sealed class BrainModelBridge(RuntimeClient observer, IBrainPredictor predictor,
    Func<StructuredPayload, CancellationToken, ValueTask<StructuredExecuteReceipt>> submitPerception)
{
    /// <summary>冻结输入，在事务外预测，按版本提交。调用者检查回执以处理并发输入或睡眠。</summary>
    public async ValueTask<StructuredExecuteReceipt> PerceiveAsync(BrainPercept percept, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(percept);
        ArgumentNullException.ThrowIfNull(percept.AvailableActions);
        var input = percept with { AvailableActions = (int[])percept.AvailableActions.Clone() };
        var snapshot = observer.QueryExport("encephalon.brain", StructuredPayload.EmptyObject);
        if (snapshot.Status != QueryStatus.Succeeded || snapshot.Result is not { } payload)
            throw new InvalidOperationException($"Brain query failed: {snapshot.Status}.");
        using var json = JsonDocument.Parse(payload.RawJson);
        if (!Wire.Codec<BrainView>().TryDecode(json.RootElement, out var before, out var error))
            throw new InvalidOperationException(error);
        var prediction = await predictor.PredictAsync(input with { AvailableActions = (int[])input.AvailableActions.Clone() },
            before, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var turn = new BrainTurn(input, prediction, before.Version);
        return await submitPerception(Wire.Codec<BrainTurn>().Encode(turn), cancellationToken).ConfigureAwait(false);
    }
}
