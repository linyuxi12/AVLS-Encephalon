# AVLS-Encephalon

`Avls.Encephalon` 是基于 AVLS Kernel R3.1 的仿脑认知插件。它把外感、内感和候选动作转成可受权提交的输出，用模拟时间驱动预测、缺拍检测、点火和睡眠重放。插件只引用 `Avls.Kernel`，可独立装配，也可装入 `LifeCorePrototype`。本版提供确定性的离散模型和实验观测接口，系统 B 的独立实验及系统 C 的真实模型适配仍待接入。

## 开发与验证

在仓库根目录使用 [.NET 9 SDK](./global.json)。

```powershell
dotnet build Avls.sln -c Release
dotnet test Avls.sln -c Release --no-build --filter FullyQualifiedName~Encephalon
```

- 插件入口 `EncephalonPlugin.Install()` 负责注册所有者、隔离状态、预测边界和公开端口。修改门控规则看 `PredictiveGate.cs`，修改记忆规则看 `Memory.cs`，修改输出状态看 `MotorState.cs`。对外消息与权限通过 `Contracts.cs` 和 `BrainPorts.cs` 定义。[插件源码](./src/Avls.Encephalon)
- 通过 AVLS 公开端口验证行为，例如静音缺拍、历史载荷置换、急刹保留已提交前缀和过期许可拒绝。模拟延时由 `AdvanceTo()` 推进，宿主以回执为准。[验收测试](./tests/Avls.Kernel.Tests/Acceptance/EncephalonTests.cs)

## 接入 AVLS 应用

让 .NET 9 宿主项目通过 `ProjectReference` 引用 [`Avls.Encephalon.csproj`](./src/Avls.Encephalon/Avls.Encephalon.csproj)。下面的代码可放入宿主的 `Program.cs`，装配插件、输入一帧并读取输出视图。

```csharp
using System;
using Avls.Encephalon;
using Avls.Kernel.Foundation.Primitives;
using Avls.Kernel.Runtime.Dispatch;
using Avls.Kernel.Runtime.Execution;

var builder = new KernelRuntimeBuilder();
var inputOwner = builder.RegisterExternalPrincipal(new NamespaceId("app"), new SymbolName("input"));
var ports = EncephalonPlugin.Install(builder);
builder.GrantAccess(ports.Sense, inputOwner, CapabilityAccessModes.Execute);
builder.GrantAccess(ports.ReadMotor, inputOwner, CapabilityAccessModes.Query);

using var runtime = builder.Build();
var client = runtime.CreateClient(inputOwner);
var input = StructuredPayload.FromJson("""
    {"feature":5,"goal":7,"proposed":[9,11],"predictionError":1,
     "energy":1,"safety":1,"fatigue":0,"focus":0}
    """);
var sensed = runtime.ExecuteExport(client, ports.Sense, input);
if (sensed.Status != ExecuteStatus.Committed)
    throw new InvalidOperationException($"Input failed: {sensed.Status}.");

var advanced = runtime.AdvanceTo(runtime.Now + TimeSpan.FromSeconds(1));
if (advanced.StopReason != ExecutionStopReason.Completed)
    throw new InvalidOperationException($"Advance stopped: {advanced.StopReason}.");

var motor = client.QueryExport(ports.ReadMotor, StructuredPayload.EmptyObject);
if (motor.Status != QueryStatus.Succeeded)
    throw new InvalidOperationException($"Query failed: {motor.Status}.");
Console.WriteLine(motor.Result?.RawJson);
```

- **接入 Life Core**：在 `LifeCorePrototypeFactory.Create(pluginInstallers: …)` 的回调里调用 `EncephalonPlugin.Install(builder)`，在 `Build()` 前用 `GrantAccess` 配置调用身份。由宿主把 LC 的领域刺激和动作候选映射成 `SensoryFrame`。并发宿主可用 `BoundedKernelHost` 提交命令和推进时间。[Life Core 共装配用例](./tests/Avls.Kernel.Tests/Acceptance/EncephalonTests.cs#L190)
- **接出动作**：通过 `encephalon.motor` 读取当前 `generation`、`pending` 与 `emitted`。可逆符号经 `emit` 提交。不可逆动作由独立主体经 `authorize` 签发一次性许可，执行主体经 `commit` 核销，宿主只在成功回执后执行外部副作用。[端口、权限与实验接口](./docs/dev/encephalon.md)

## 来源与许可

插件基于 [carbonbromine/AVLS](https://github.com/carbonbromine/AVLS) 的 Kernel R3.1，采用 [MIT 许可证](./LICENSE)。
