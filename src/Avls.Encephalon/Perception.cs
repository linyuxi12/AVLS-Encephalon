namespace Avls.Encephalon;

/// <summary>在一个逻辑时刻感知到的特征、目标、可用动作集合和内感。空动作集合表示只观察。</summary>
public sealed record BrainPercept(int Feature, int Goal, int[] AvailableActions,
    double Energy = 1, double Safety = 1, double Fatigue = 0, double Focus = 0);

/// <summary>外部预测器提供的创新量与可选动作偏好。所有输出仍由整脑仲裁。</summary>
public sealed record BrainPrediction(double PredictionError, int? PreferredAction = null);

/// <summary>完整感知事务。异步模型可绑定发起预测时读到的脑状态版本。</summary>
public sealed record BrainTurn(BrainPercept Percept, BrainPrediction? Prediction = null, long? ExpectedVersion = null);

/// <summary>在同一个 AVLS 快照上观察的整脑相位、运动端和最近场电流。时间以逻辑 ticks 计。</summary>
public sealed record BrainView(long At, long Version, string Phase, MotorView Motor, FieldSample Field);
