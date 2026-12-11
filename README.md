# AVLS-Encephalon

AVLS-Encephalon 是 AVLS Life Core 的整脑认知插件。宿主提交一次感知，提供当前特征、目标、可用动作和内感。插件在同一个 AVLS 事务中协调预测、情绪、记忆和动作选择，并返回脑相位、待发动作、已提交前缀和最近的场电流。

**当前版本为 1.0.0，适用于 .NET 9 和 AVLS Kernel R3.1。** [下载发行包](https://github.com/linyuxi12/AVLS-Encephalon/releases/download/v1.0.0/AVLS-Encephalon-1.0.0.zip) · [SHA-256 校验文件](https://github.com/linyuxi12/AVLS-Encephalon/releases/download/v1.0.0/AVLS-Encephalon-1.0.0.zip.sha256)

## 接入现有 AVLS 宿主

1. 解压发行包，在宿主项目中引用 `plugin/Avls.Encephalon.dll`。部署时使用宿主已有的 `Avls.Kernel.dll`。包内 `tools/verify/` 的依赖供独立验证程序使用。
2. 在现有 `pluginInstallers` 回调中调用一次 `Install`，按调用主体授予端口权限。时间推进、调度和提交继续由原 AVLS 核心循环负责。

```csharp
var ports = EncephalonPlugin.Install(builder);
builder.GrantAccess(ports.Perceive, contracts.HostPrincipal, CapabilityAccessModes.Execute);
builder.GrantAccess(ports.ReadBrain, contracts.HostPrincipal, CapabilityAccessModes.Query);
```

3. 通过宿主的 `SubmitExecuteExportAsync` 向 `encephalon.perceive` 提交一次观察。下面的输入允许插件从动作 7 和 12 中选择一个。特征、目标和动作使用 0–63 的符号，内感使用 0–1 的数值。

```json
{"percept":{"feature":5,"goal":63,"availableActions":[7,12],"energy":1,"safety":1,"fatigue":0,"focus":0}}
```

成功回执中的 `phase` 是当前脑相位。`motor.braking` 为真时，由宿主继续推进模拟时间，然后查询 `encephalon.brain`。当队列出现候选动作后，可逆输出通过 `emit` 提交。不可逆动作由独立授权主体签发一次性许可，再由执行主体通过 `commit` 核销。宿主根据成功回执派发外部动作。[Life Core 完整示例](samples/LifeCore/Program.cs)

## 插件内部如何协作

符合预期的输入可以走习惯快路。预测误差或冲突破过动态阈值时，工作空间触发点火，暂缓未发输出，将当前线索广播给效价、语义、情景和程序记忆。点火恢复后，动作选择器结合记忆与目标给出候选。睡眠期间，插件重放部分经历并巩固关联。

整脑对外使用一个程序集和一个装配入口。感知接入、脑内动力学、记忆、动作仲裁和输出提交各自负责自己的状态变更。宿主可通过 `IBrainPredictor` 接入异步模型，预测在 AVLS 事务外执行，回包按脑状态版本校验。[接口与行为契约](docs/dev/encephalon.md)

## 运行验证

解压发行包后，使用 .NET 9 Runtime 执行契约测试，或重新生成逐种子的组合实验报告。

```sh
dotnet tools/verify/Encephalon.Smoke.dll
dotnet tools/verify/Encephalon.Smoke.dll study composition-local.json
```

1.0.0 的受控实验使用 24 个种子。在该离散四选一任务中，正确广播、定向置换和恢复广播的首次正确率分别为 100%、0%、100%。这组测量覆盖协议定义的任务和载波检查。真实大模型的同预算基线仍待实测。[实验协议](docs/composition-study.md) · [逐种子结果](https://github.com/linyuxi12/AVLS-Encephalon/releases/download/v1.0.0/AVLS-Encephalon-1.0.0.study.json)

## 从源码构建

需要 .NET 9 SDK。项目中的 Kernel 源码是独立构建和测试所用的兼容快照。插件源码位于 `src/Avls.Encephalon/`，不依赖第三方 NuGet 包。

```sh
dotnet run --project test/Encephalon.Smoke -c Release
```

Windows 可直接运行 `run-tests.cmd`。安装 PowerShell 7 后，执行 `pwsh -File ./publish.ps1` 即可在 `dist/` 生成 ZIP、SHA-256 和实验报告。解压后的 `SHA256SUMS` 列出包内各文件的摘要。

## 许可

插件及随附的 AVLS Kernel 源码沿用 [MIT 许可证](LICENSE)。上游项目为 [carbonbromine/AVLS](https://github.com/carbonbromine/AVLS)。
