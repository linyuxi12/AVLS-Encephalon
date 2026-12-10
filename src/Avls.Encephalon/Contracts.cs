// ============================================================================
// 模块分层：Life Core - Encephalon
// 文件职责：定义宿主、轻量预测底座和观测器之间的值契约。
// ============================================================================

namespace Avls.Encephalon;

/// <summary>一次外感及内感采样。符号、目标与候选动作均取 0–63，内感与误差取 0–1。</summary>
/// <param name="Feature">外感编码中的活跃位置。</param>
/// <param name="Goal">当前目标编码中的活跃位置。</param>
/// <param name="Proposed">尚未提交的候选符号，长度最多 16，首项为底座首选。</param>
/// <param name="PredictionError">底座提交的归一化创新量。</param>
/// <param name="Energy">当前能量充足程度。</param>
/// <param name="Safety">当前安全程度。</param>
/// <param name="Fatigue">疲劳负荷。</param>
/// <param name="Focus">当前任务的专注负载。</param>
/// <param name="EchoStream">自源回声所对应的流，与 EchoPosition 成对提供。</param>
/// <param name="EchoPosition">已提交前缀中的零基位置，插件核对特征后抵消回声。</param>
public sealed record SensoryFrame(int Feature, int Goal, int[] Proposed, double PredictionError,
    double Energy, double Safety, double Fatigue, double Focus, long? EchoStream = null, int? EchoPosition = null);

/// <summary>固定宽度广播帧。每个整数代表独立稀疏编码区的一枚活跃位，发送时刻与载荷分离。</summary>
/// <param name="Feature">特征符号。</param>
/// <param name="Relation">首个样本为 0，下降、相同、上升分别为 1、2、3。</param>
/// <param name="Phase">当前相位槽，从 0 开始。</param>
/// <param name="Goal">目标符号。</param>
public readonly record struct BroadcastPayload(int Feature, int Relation, int Phase, int Goal);

/// <summary>装配时注入的纯路由策略，仅按序号选取不透明的真实帧。</summary>
public interface IBroadcastRoute
{
    /// <summary>返回零选择当前帧，1 至 priorFrames 分别选择最近至最早的原始帧。</summary>
    /// <param name="ignition">当前逻辑实例从 1 开始的点火序号。</param>
    /// <param name="priorFrames">草稿中可选的已生成历史帧数。</param>
    /// <returns>要发送的合法帧的回溯距离。越界将导致事务回滚。</returns>
    int SelectAge(long ignition, int priorFrames);
}

/// <summary>公开的局部电流幅值，单位为归一化模型单位。</summary>
/// <param name="At">采样时刻，单位为 AVLS 逻辑 ticks。</param>
/// <param name="Sensory">感官误差输入幅值。</param>
/// <param name="Thalamic">丘脑门控驱动。</param>
/// <param name="Workspace">点火驱动或维持阶段兴奋与抑制电流的绝对值之和。</param>
/// <param name="Recall">广播时四块检索贡献的聚合读数。</param>
public readonly record struct FieldSample(long At, double Sensory, double Thalamic, double Workspace, double Recall);

/// <summary>输出端可见的待发布动作、已提交前缀及当前决策代次。</summary>
/// <param name="Generation">用于过期检查的单调决策代次。</param>
/// <param name="Braking">当前是否阻断对外提交。</param>
/// <param name="Pending">等待提交的有序符号。</param>
/// <param name="Emitted">本流中已完成逻辑提交的确切前缀。</param>
/// <param name="Stream">当前输出流身份。</param>
public sealed record MotorView(long Generation, bool Braking, int[] Pending, int[] Emitted, long Stream);

/// <summary>动作提交请求绑定决策代次、队首符号和已提交位置，防止重复或过期调用。</summary>
/// <param name="Generation">构造请求时观察到的代次。</param>
/// <param name="Action">要提交的队首符号。</param>
/// <param name="Position">当前流下一次提交位置。</param>
public readonly record struct MotorRequest(long Generation, int Action, int Position);

/// <summary>受权主体为不可逆动作签发的一次性逻辑提交许可。</summary>
/// <param name="Serial">签发时分配的实例内序号。</param>
/// <param name="Request">许可绑定的动作及提交位置。</param>
public readonly record struct CommitPermit(long Serial, MotorRequest Request);

/// <summary>可复现实验的模型参数。时间使用 AVLS 模拟 ticks。</summary>
public sealed record EncephalonOptions
{
    /// <summary>短时工作空间槽数上限。</summary>
    public int Slots { get; init; } = 4;
    /// <summary>短时序列相位数。</summary>
    public int SequenceLength { get; init; } = 5;
    /// <summary>静默痕迹的衰减时间常数。</summary>
    public TimeSpan BufferDecay { get; init; } = TimeSpan.FromMinutes(2);
    /// <summary>缺拍预期最小宽限。</summary>
    public TimeSpan OmissionTolerance { get; init; } = TimeSpan.FromMilliseconds(30);
    /// <summary>门控基础阈值。</summary>
    public double Threshold { get; init; } = 0.82;
    /// <summary>模型日起点为逻辑时刻零，清醒、NREM、REM 分别占三分之二、四分之一和十二分之一。</summary>
    public TimeSpan Day { get; init; } = TimeSpan.FromHours(24);
    /// <summary>禁用广播可单独运行皮层下快路。</summary>
    public bool EnableWorkspace { get; init; } = true;

    internal void Validate()
    {
        if (Slots is < 1 or > 7 || SequenceLength is < 2 or > 32 ||
            BufferDecay <= TimeSpan.Zero || OmissionTolerance <= TimeSpan.Zero ||
            Day < TimeSpan.FromSeconds(1) || Day > TimeSpan.FromDays(365) ||
            !double.IsFinite(Threshold) || Threshold <= 0 || Threshold > 4)
            throw new ArgumentOutOfRangeException(nameof(EncephalonOptions), "Invalid Encephalon model bounds.");
    }
}
