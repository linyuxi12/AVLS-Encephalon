# AVLS-Encephalon

AVLS-Encephalon 是运行在 AVLS Life Core 中的整脑认知插件。这个项目用可重复的实验研究一个问题。**如果一个角色分别学会了动作的后果、通往目标的线索，以及哪些经历会改善自身状态，它能否在第一次遇到新情境时把这些经验用在一起？**

宿主提供角色此刻感知到的特征、目标、可用动作和身体状态。熟悉的情境可以直接调用习惯。意外、风险或相互竞争的习惯可能触发一次“点火”，让多类记忆围绕同一条线索重新选择动作。在这里，“脑区”和“点火”都是离散软件模型中可以运行、观察和干预的机制。

**当前版本为 1.0.0，适用于 .NET 9 和 AVLS Kernel R3.1。** [下载发行包](https://github.com/linyuxi12/AVLS-Encephalon/releases/download/v1.0.0/AVLS-Encephalon-1.0.0.zip) · [SHA-256 校验文件](https://github.com/linyuxi12/AVLS-Encephalon/releases/download/v1.0.0/AVLS-Encephalon-1.0.0.zip.sha256)

## 一次感知如何变成动作

宿主示例中，一个正在工作的角色随模拟时间推进进入重伤状态。**重伤、工作进度和待处理的认知请求都由原有 Life Core 产生**。接入代码读取已经发生的刺激，把严重度映射为预测误差和安全感变化，并让角色在确认已收到刺激（`ack`）和暂停工作（`pause:work`）之间选择。插件选出动作后，宿主把它交回原认知请求，重复交付也只生效一次。[可运行的 Life Core 场景](samples/LifeCore/Program.cs)

```mermaid
flowchart TD
    H["Life Core 提交感知、内感与可用动作"] --> P["比较当前特征、序列关系与已有预期"]
    P --> G{"显著性达到当前阈值？"}
    G -->|否| F["按习惯和动作偏好选择"]
    G -->|是| W["工作空间点火，暂停未发输出"]
    W --> M["广播当前线索，检索记忆并重新选择"]
    F --> Q["候选动作进入待发队列"]
    M -->|点火恢复| Q
    Q --> C["宿主按输出类型提交并执行"]
    C -->|后续观察提供动作反馈| H
```

**预测与门控。** 插件同时学习“这一拍常出现哪个符号”和“它与上一拍是相同还是变化”。因此，一段节律可以换一组新符号，仍然保留可识别的关系。某一拍迟迟未到时，内部时钟也会生成缺拍误差。门控再结合目标匹配、线索效价、习惯强度、专注和疲劳决定是否点火。同一次缺拍，在不同阈值下可以只留下局部活动，也可以打断当前输出。[预测与门控实现](src/Avls.Encephalon/PredictiveGate.cs)

**点火与急刹。** 点火时，工作空间广播特征、相邻关系、序列相位和目标四个字段。快反馈让活动维持一段模拟时间，较慢的抑制使它回落。其间，已经提交的输出仍是角色经历过的事实。仓库的急刹测试先排入 `[8, 9]` 并发出 `8`。新刺激到来后，旧的 `9` 失效。恢复时，前缀仍是 `[8]`，新候选是 `[14]`。宿主可以据此接着输出。[急刹测试](test/Encephalon.Smoke/Program.cs)

## 一段经历怎样影响下一次选择

同一个动作可以通往当前目标，却有过令人不适的后果。工作空间点火后，选择器会同时考虑这个矛盾的两面。几类记忆各自保留选择所需的一部分信息。

- **效价记忆**保存某条线索过去伴随的内感变化。能量或安全感回升、疲劳减轻，会改变该线索下次参与评分的方式。
- **语义记忆**通过稀疏图学习观察之间的关联。当一个动作有多个可能后果时，选择器按经验权重综合各后果与当前目标的关联，以及这些后果的效价。
- **情景记忆**记录一次点火时的线索、选择、误差和时刻。下次先按特征、关系、相位和目标检索旧经历，再写入本次印迹。目标吻合的相似经历可以影响当前选择。
- **程序记忆**学习某个情境下曾带来改善的动作。一次候选动作只有实际提交、随后又收到观察，才有可用于学习的动作反馈。积累下来的习惯可以直接参与清醒时的快速选择。

清醒期间，短时工作空间默认有 4 个槽位，海马保留最近 64 次点火。进入 NREM 时，插件从经历中选取误差较大或效价较强的印迹，强化语义关联，并用已有反馈巩固习惯。REM 还会在选中的不同印迹间建立关联。睡眠切换、缺拍截止和点火恢复都由 AVLS 逻辑时钟驱动。宿主推进时间，即使没有新输入，角色也会经历这些变化。[记忆与重放](src/Avls.Encephalon/Memory.cs) · [动作后果与选择](src/Avls.Encephalon/ActionConsequences.cs)

## 广播的内容怎样接受检验

一次点火可以产生相似的场电流，却向记忆传去不同的目标。为了测出**广播内容对行为的作用**，实验先让插件分开学习动作的后果、后果与目标的关联，以及后果带来的内感变化。通过 8 道单线索检查题后，插件才第一次在新情境中面对完整的四选一。

每个种子运行两个输入相同的实例。实验实例依次使用当前广播、换用前一试次的合法广播、再恢复当前广播。被换入的试次带有相反目标，广播格式和候选动作都有效。配对实例全程使用当前广播。裁判读取点火恢复后的首个候选动作，并核对点火时程与工作空间电流积分。

**在 v1.0.0 的 24 个种子中，首次选择正确的次数依次为 24/24、0/24、24/24。** 置换阶段的配对实例仍为 24/24。以种子 907 为例，正确目标对应动作 `36`。置换实例选了 `60`，配对实例选了 `36`。两者都在 160 模拟毫秒结束点火，21 个采样点得到相同的载波积分。这使读者可以分别追踪“活动持续了多久”和“角色用了哪条信息”。

结果适用于上述离散任务和定向置换。完整 CPU 开销、真实大模型的同预算对照，以及规则持续漂移时的泛化能力，仍需另外测量。[实验协议与统计判据](docs/composition-study.md) · [逐种子原始结果](https://github.com/linyuxi12/AVLS-Encephalon/releases/download/v1.0.0/AVLS-Encephalon-1.0.0.study.json)

## 接入现有 AVLS 宿主

解压发行包，在宿主项目中引用 `plugin/Avls.Encephalon.dll`。各脑区共享一个插件实例的状态和一次事务提交边界。AVLS 原有核心循环继续负责时间推进、调度和事务，宿主继续加载自己的 `Avls.Kernel.dll`。包内 `tools/verify/` 带有独立验证程序所需的依赖。

**装配与授权。** 在宿主现有的 `pluginInstallers` 回调中装配一次。下面两项授权足以提交感知并查询脑状态。动作执行和许可签发可分别授予不同主体。

```csharp
var ports = EncephalonPlugin.Install(builder);
builder.GrantAccess(ports.Perceive, contracts.HostPrincipal, CapabilityAccessModes.Execute);
builder.GrantAccess(ports.ReadBrain, contracts.HostPrincipal, CapabilityAccessModes.Query);
```

**提交第一帧。** 用宿主的 `SubmitExecuteExportAsync` 向 `encephalon.perceive` 发送以下 JSON。特征、目标和动作使用宿主定义的 0–63 符号，内感值在 0–1 之间。`availableActions` 是至多 16 个互异动作的集合，传入空数组表示这次只观察。

```json
{
  "percept": {
    "feature": 5, "goal": 63, "availableActions": [7, 12],
    "energy": 1, "safety": 1, "fatigue": 0, "focus": 0
  }
}
```

**读取响应并提交动作。** 先检查 AVLS 回执是否成功。返回的 `BrainView` 包含 `phase`、`version`、`motor` 和 `field`。当 `phase` 为 `ignition` 且 `motor.braking` 为真时，继续推进模拟时间，通过 `encephalon.brain` 读取恢复后的状态。正常清醒相位为 `awake`，睡眠相位为 `nrem` 或 `rem`。场电流的 `field.at` 标记最近一次采样时刻，可能早于查询时刻。

- 可逆符号通过 `encephalon.emit` 提交，请求绑定当前代次、队首动作和前缀位置。已有的有序符号流也可以继续使用 `encephalon.sense` 入口。
- 不可逆动作先由独立主体通过 `encephalon.authorize` 签发一次性许可，执行主体通过 `encephalon.commit` 核销。宿主取得成功回执后再派发外部动作，并用自己的幂等键处理重复交付。

**接入外部预测器。** 内建预测和记忆足以运行上述流程。需要模型参与时，宿主实现 `IBrainPredictor`，并通过 `BrainModelBridge` 在 AVLS 事务外推理。模型读取公开快照和当前感知，返回预测误差及可选的动作偏好。回包绑定推理开始时的脑版本。如果期间已有新感知、脑状态切换或动作提交，插件会以 `STALE_PERCEPTION` 拒绝旧回包。[完整接口契约](docs/dev/encephalon.md) · [模型桥实现](src/Avls.Encephalon/BrainModelBridge.cs)

## 本地运行与复现

解压发行包后，用 .NET 9 Runtime 即可运行。第一条命令单独演示前面提到的急刹，第二条运行全部 9 项契约测试，第三条重新生成 24 个种子的实验记录。

```sh
dotnet tools/verify/Encephalon.Smoke.dll braking
dotnet tools/verify/Encephalon.Smoke.dll
dotnet tools/verify/Encephalon.Smoke.dll study composition-local.json
```

从源码运行需要 .NET 9 SDK。在仓库根目录执行以下命令，Windows 也可直接运行 `run-tests.cmd`。

```sh
dotnet run --project test/Encephalon.Smoke -c Release
```

用 PowerShell 7 执行 `pwsh -File ./publish.ps1` 可在 `dist/` 生成 ZIP、SHA-256 校验文件和逐种子报告。源码中的 `src/Avls.Kernel/` 是独立构建用的兼容快照。阅读插件实现可从装配入口开始，再沿一次观察追踪脑状态和运动输出。[装配入口](src/Avls.Encephalon/EncephalonPlugin.cs) · [脑内动力学](src/Avls.Encephalon/BrainDynamics.cs) · [输出状态](src/Avls.Encephalon/MotorState.cs)

## 许可

插件及随附的 AVLS Kernel 源码沿用 [MIT 许可证](LICENSE)。上游项目为 [carbonbromine/AVLS](https://github.com/carbonbromine/AVLS)。
