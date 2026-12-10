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

## 上游 AVLS Kernel R3.1

> 一个由外部驱动、具有唯一模拟时间、权威隔离状态、统一原子事务与受权公共能力契约的语义失明运行机器。

- **架构版本**：Kernel R3.1（核心程序集 `Avls.Kernel` 两层六职责 + 独立内核外并发有界宿主程序集 `Avls.Hosting`）
- **当前工程状态**：已完成 Kernel R3.1 全部生产模块（`Avls.Kernel` 六职责模块 + `Avls.Hosting` 独立宿主）、两大参考样例（`Avls.DeviceSimulation` 与 `Avls.LifeCorePrototype`）、七份八要素活体开发手册、总体架构文档与完整 ADR（D01–D10 & R31-D01–D11）；R2 旧代码与旧 L0–L3 文档已从活跃工作区移除（保留于 Git 历史以便回溯）。
- **技术栈基线**：`.NET 9.0 (net9.0)`（`global.json` 锁定 `9.0.100` / `latestFeature`）· `C# latest` · `Nullable=enable` · `TreatWarningsAsErrors=true` · `GenerateDocumentationFile=true`
- **开源协议**：[MIT License](./LICENSE)

---

## 1. Kernel R3.1 核心定位与双生产程序集边界

`Avls.Kernel` 保持**零 `ProjectReference`、零 `PackageReference`**（仅依赖 .NET BCL，含 `System.Text.Json`），`Avls.Hosting` 作为独立内核外宿主程序集**仅公开引用 `Avls.Kernel`**（零第三方包、零 `InternalsVisibleTo` 特权）。二者均保持**彻底语义失明**：不包含任何健康、工作、运动、经济、注意力、行为、感知、认知、记忆、资源账本或 LLM 厂商领域类型与规则。

```text
Application / Life Core / 业务插件 / 非人生领域模型 / 外部决策适配器（内核外）
        ↓ 受限发现与只读查询：RuntimeClient    ↓ 并发异步提交与推进：BoundedKernelHost
Avls.Hosting（独立内核外宿主程序集 · 仅公开引用 Avls.Kernel）
  └── BoundedKernelHost / BoundedKernelHostOptions
        • 物理有界队列 + O(1) 取消回收 + 单步后安全点优先接纳（R31-F02）
        • AdvanceToAsync 总步数/总提交双预算（1024 / 2048，R31-F03）+ 无死锁 CloseAsync
        ↓ 仅经排他窄驱动租约 KernelDriverLease（零内部可见性）
Avls.Kernel（核心零依赖程序集 · 仅依赖 .NET BCL · 彻底语义失明）
  ├── K1 Simulation Runtime
  │     ├── Runtime.Execution      装配冻结、单驱动步进、排他 KernelDriverLease、受限 RuntimeClient、R31-F04 重入投毒/竞态隔离
  │     ├── Runtime.Scheduling     全量边界规划、预测器所有者鉴权、跨所有者公开预测安全跳过（R31-D08）与正区间演化
  │     └── Runtime.Dispatch       CapabilityCatalog 显式导出、静态 Grant、动态可用性谓词、StructuredPayload/Schema/Codec 与一等公民只读查询
  └── K0 Atomic Foundation
        ├── Foundation.Transactions CommitRoot、无墓碑 PendingWorkIndex、Origin/Caller/Owner 执行帧、ICallbackScopeTracker 与最终约束
        ├── Foundation.State        Owner 写权威、AllowedReaders、Direct/Codec 双向隔离与不可变 StateSnapshot
        └── Foundation.Primitives   唯一模拟时间/区间、Revision、OwnerId、ExternalPrincipalId、CallerPrincipal、ExportId、QueryToken、WorkId
        ↓
.NET Base Class Library (BCL)
```

`Avls.Kernel` 内部严格遵循无环依赖 DAG（由 `ArchitectureBoundaryTests` 静态源码及反射双重门禁强制验证）：

1. `Foundation.Primitives` → 仅依赖 BCL
2. `Foundation.State` → `Foundation.Primitives`
3. `Foundation.Transactions` → `Foundation.Primitives`, `Foundation.State`
4. `Runtime.Dispatch` → `Foundation.Primitives`, `Foundation.State`, `Foundation.Transactions`
5. `Runtime.Scheduling` → `Foundation.Primitives`, `Foundation.State`, `Foundation.Transactions`, `Runtime.Dispatch`
6. `Runtime.Execution` → `Foundation.Primitives`, `Foundation.State`, `Foundation.Transactions`, `Runtime.Dispatch`, `Runtime.Scheduling`

---

## 2. 仓库目录结构

```text
AIVirtualLifeSystem/
├── .github/workflows/build-and-test.yml      # R3.1 CI：.NET 9 零警告构建、全量测试、双样例运行与双程序集依赖门禁
├── Avls.sln                                  # 包含 Avls.Kernel、Avls.Hosting、Avls.Kernel.Tests 及两大参考样例工程
├── Directory.Build.props                     # 全局构建约束（net9.0、Nullable、WarningsAsErrors、XML 文档）
├── global.json                               # 锁定 .NET 9 SDK（9.0.100, rollForward: latestFeature）
├── LICENSE                                   # MIT 开源许可证
├── README.md                                 # 仓库入口说明（本文档）
├── docs/
│   ├── README.md                             # R3.1 文档总索引
│   ├── architecture/
│   │   ├── kernel_r3_architecture.md         # R3.1 双程序集架构、统一能力导出/鉴权/查询、6 阶段 Step 与迁移指南
│   │   └── adr_r3_decisions.md               # D01–D10 基线决策、R31-D01–D11 硬化决策与 R2 删除记录
│   └── dev/
│       ├── coding_and_comment_standards.md   # R3.1 中文注释、七份八要素活体手册与零警告门禁规范（v0.4）
│       ├── primitives_dev_doc.md             # Foundation.Primitives 模块手册
│       ├── state_dev_doc.md                  # Foundation.State 模块手册
│       ├── transactions_dev_doc.md           # Foundation.Transactions 模块手册
│       ├── dispatch_dev_doc.md               # Runtime.Dispatch 模块手册
│       ├── scheduling_dev_doc.md             # Runtime.Scheduling 模块手册
│       ├── execution_dev_doc.md              # Runtime.Execution 模块手册
│       ├── hosting_dev_doc.md                # Avls.Hosting 独立有界宿主模块手册（NEW）
│       ├── r3_1_execution_report.md          # Kernel R3.1 研发与验收执行报告
│       └── r3_execution_report.md            # Kernel R3 基线验收报告留档
├── src/
│   ├── Avls.Kernel/                          # 核心零依赖生产程序集（零 ProjectReference / 零 PackageReference）
│   │   ├── Properties/AssemblyInfo.cs
│   │   ├── Foundation/
│   │   │   ├── Primitives/                   # K0 基础值、唯一时间、外部主体与导出/查询原语（13 个 .cs 文件）
│   │   │   ├── State/                        # K0 权威变量管理与双向隔离（6 个 .cs 文件）
│   │   │   └── Transactions/                 # K0 统一原子提交根、三身份帧与回调追踪接口（8 个 .cs 文件）
│   │   └── Runtime/
│   │       ├── Dispatch/                     # K1 统一能力目录、结构化契约、查询与分派（8 个 .cs 文件）
│   │       ├── Scheduling/                   # K1 全量边界规划、所有者鉴权与演化调度（3 个 .cs 文件）
│   │       └── Execution/                    # K1 单驱动运行时、排他租约与受限客户端（8 个 .cs 文件）
│   └── Avls.Hosting/                         # 独立内核外有界宿主程序集（仅引用 Avls.Kernel，2 个 .cs 文件）
│       ├── BoundedKernelHost.cs
│       └── BoundedKernelHostOptions.cs
├── samples/
│   ├── Avls.DeviceSimulation/                # 非人生工业设备控制参考样例（仅引用 Avls.Kernel）
│   └── Avls.LifeCorePrototype/               # 最小 Life Core 原型参考样例（引用 Avls.Kernel + Avls.Hosting）
└── tests/
    └── Avls.Kernel.Tests/                    # R3 / R3.1 xUnit 验收测试集（Foundation / Runtime / Acceptance）
```

---

## 3. 构建、测试与运行参考应用

环境要求：`.NET 9.0 SDK`（由 [`global.json`](./global.json) 锁定）。在仓库根目录执行：

```bash
dotnet restore Avls.sln
dotnet build Avls.sln -c Release --no-restore -warnaserror
dotnet test Avls.sln -c Release --no-build --no-restore --logger "console;verbosity=normal"
dotnet run --project samples/Avls.DeviceSimulation/Avls.DeviceSimulation.csproj -c Release --no-build --no-restore
dotnet run --project samples/Avls.LifeCorePrototype/Avls.LifeCorePrototype.csproj -c Release --no-build --no-restore
```

查看解决方案工程与双生产程序集依赖清单：

```bash
dotnet sln Avls.sln list
dotnet msbuild src/Avls.Kernel/Avls.Kernel.csproj -nologo -p:Configuration=Release -getItem:Compile -getItem:ProjectReference -getItem:PackageReference
dotnet msbuild src/Avls.Hosting/Avls.Hosting.csproj -nologo -p:Configuration=Release -getItem:Compile -getItem:ProjectReference -getItem:PackageReference
```

---

## 4. 文档导航

- [Encephalon 核心插件](docs/dev/encephalon.md) · 装配、输出授权与实验接口
- **文档总索引**：[docs/README.md](./docs/README.md)
- **R3.1 核心架构规格**：[docs/architecture/kernel_r3_architecture.md](./docs/architecture/kernel_r3_architecture.md)
- **R3 / R3.1 架构决策记录（ADR）**：[docs/architecture/adr_r3_decisions.md](./docs/architecture/adr_r3_decisions.md)
- **工程研发与中文注释规范（v0.4）**：[docs/dev/coding_and_comment_standards.md](./docs/dev/coding_and_comment_standards.md)
- **R3.1 执行验收报告**：[docs/dev/r3_1_execution_report.md](./docs/dev/r3_1_execution_report.md)（[R3 基线留档](./docs/dev/r3_execution_report.md)）
- **七份模块活体开发手册**：[Primitives](./docs/dev/primitives_dev_doc.md) · [State](./docs/dev/state_dev_doc.md) · [Transactions](./docs/dev/transactions_dev_doc.md) · [Dispatch](./docs/dev/dispatch_dev_doc.md) · [Scheduling](./docs/dev/scheduling_dev_doc.md) · [Execution](./docs/dev/execution_dev_doc.md) · [Hosting](./docs/dev/hosting_dev_doc.md)

---

## 5. 开源许可证

本项目采用 [MIT License](./LICENSE) 授权开源。Copyright (c) 2026 carbonbromine.
