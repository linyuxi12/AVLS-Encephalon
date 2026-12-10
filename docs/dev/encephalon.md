# Encephalon 核心插件

`Avls.Encephalon` 将 Encephalon v0.3 的系统 A 装配在 AVLS Kernel R3.1 上。输入是离散特征、目标、候选输出及归一化内感，输出是决策代次、待发符号和提交回执。这是用于检验设计的简化离散动力学模型。主张中的首次跨块组合优势需要用独立实验数据判定。

## 装配和调用

引用 `src/Avls.Encephalon/Avls.Encephalon.csproj`。在 `Build()` 前调用 `Install`，按实际职责授权。以下示例能向新实例提交一帧并查询电机状态。

```csharp
using Avls.Encephalon;
using Avls.Kernel.Foundation.Primitives;
using Avls.Kernel.Runtime.Dispatch;
using Avls.Kernel.Runtime.Execution;

var builder = new KernelRuntimeBuilder();
var actor = builder.RegisterExternalPrincipal(new NamespaceId("app"), new SymbolName("agent"));
var ports = EncephalonPlugin.Install(builder);
builder.GrantAccess(ports.Sense, actor, CapabilityAccessModes.Execute);
builder.GrantAccess(ports.ReadMotor, actor, CapabilityAccessModes.Query);
using var runtime = builder.Build();
var client = runtime.CreateClient(actor);
var input = StructuredPayload.FromJson("""
    {"feature":5,"goal":7,"proposed":[9,11],"predictionError":1,
     "energy":1,"safety":1,"fatigue":0,"focus":0}
    """);
var sensed = runtime.ExecuteExport(client, ports.Sense, input);
var progress = runtime.AdvanceTo(runtime.Now + TimeSpan.FromSeconds(1));
var motor = client.QueryExport(ports.ReadMotor, StructuredPayload.EmptyObject);
```

实际调用方检查 `sensed.Status`、`progress.StopReason` 和 `motor.Status`。已有 Life Core 原型可以在 `pluginInstallers` 的 `(builder, contracts)` 回调中装配同一插件，并给适配器授予所需端口权限。重伤刺激、活动容量和动作的领域映射由装配方决定，例如把已观察到的不适编码成外感帧。插件独立于示例的 Health、Attention 和 Behavior 类型。使用有界宿主时通过其提交和推进方法驱动同一运行实例。

## 状态、时间及依赖

每次装配注册一个 `life.encephalon` 所有者。学习统计、节拍截止、记忆、广播记录、前缀与许可一起写入 AVLS 的隔离状态。事务失败由内核回滚。组件仅在处理当前草稿时更新自己的领域数据。时间来自 `ctx.Now`；已学习的缺拍、载波脉冲、孵育到期和睡眠相位由 `RegisterPrediction` 报给边界规划器。宿主推进模拟时间即可触发这些过程，包括完全静音的区间。

| 设计部位 | 当前实现与交互 |
| --- | --- |
| M1 下丘脑与起搏 | 能量、安全和疲劳的偏离产生效价变化。输入间隔的移动均值与方差决定缺拍截止，生成独立的误差输入，仍需经过同一门控。 |
| M2 预测编码 | 同时编码离散特征和相邻变化方向；按相位学习同异统计。近期同相位的关系预期、已点火的短时痕迹和长期语义预测参与抵消。 |
| M3 丘脑与 M4 调质 | 比较误差、效价、目标相似度、习惯强度和动态屏障。四个标量分别参与学习、显著性和决策偏置。 |
| M4 情绪、M5 语义、M6 情景、M7 程序记忆 | 四块消费同一帧，分别提供效价、语义预测、历史情景和习惯评分。先检索旧经历，再写一次当前印迹。睡眠按误差与效价选择有界重放，NREM 巩固，REM 额外连接远距线索。 |
| M7 工作空间、基底节和小脑 | 快路可放行候选流，点火时锁存、刹停未发队列。慢抑制终止载波后释放选中的动作。前缀位置和自源回声标记支持重规划与感知抵消。 |

每路特征使用 64 个符号中的一个活跃位。广播由特征、关系、学习相位和目标四个独立字段组成。工作空间最多 7 槽；图的活跃前沿最多 7 个节点，每个节点最多 8 条出边；海马保留最近 64 次点火。JSON 状态隔离会复制整个有界模型。图传播局部有界，整个 AVLS 事务仍承担序列化开销。节拍容差、短时衰减、阈值、序列长度和模型日长度都是可调模型参数。默认 20 毫秒载波步长属于模拟时间，实际延迟需要单独测量。

## 输出与系统 C 接口

`encephalon.sense` 接收特征、外部预测误差和候选符号队列。底座先提交输入，随后通过 `encephalon.motor` 读取门控结果。正确的输出顺序如下。

1. **可逆符号**由受权调用者向 `encephalon.emit` 提交 `generation`、`action` 和 `position`。成功后该符号进入本流前缀。新决策会撤销旧代次。输入可附上 `echoStream`、`echoPosition` 并匹配确切前缀符号，以标识自源回声。
2. **不可逆动作**由独立策略主体决定是否调用 `encephalon.authorize`。执行主体把返回的许可交给 `encephalon.commit`，在提交点复核代次、动作、位置和刹车状态。一次成功消费后重放会被拒绝。宿主只使用这条端口的成功回执触发真实副作用，并负责实际执行的幂等与故障恢复。`emit` 回执仅用于可逆流。
3. 每个流最多保留 64 个已提交符号。宿主保存已确认输出后显式调用 `encephalon.begin_stream` 开始新流。点火期间保留当前流的准确前缀。AVLS 记录逻辑提交，宿主拥有网络发送、持久化与外部设备事务边界。

## 实验接缝和验证范围

`IBroadcastRoute.SelectAge` 是纯路由函数。默认返回 0，外部夹具可按预设试次选择前 64 个真实帧之一。夹具只得到点火序号与可用帧数。选择以 AVLS 草稿为准，编码格式、位数和时刻由核心控制。外部观察者通过 `encephalon.field` 读取最近一次输入或内部边界的四个聚合电流量。采集时逐次驱动 `Step` 并在边界读取；一次长距离 `AdvanceTo` 后只能读到末次样本。

验收测试使用真实 AVLS 运行实例和受权公共端口，覆盖快路、点火急刹、记忆载荷替换、静音缺拍、睡眠相位与单次提交许可。独立系统 B 的盲测、预注册统计门槛、完整波形/预算等效性和 Stage 3 真实模型基线属于后续实验。`Scripted` 输出和归一化电流均不能单独判定行为主张成立。

```powershell
dotnet test tests/Avls.Kernel.Tests -c Release --filter FullyQualifiedName~Encephalon
```
