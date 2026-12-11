using System.Text.Json;
using Avls.Encephalon;
using Avls.Hosting;
using Avls.Kernel.Foundation.Primitives;
using Avls.Kernel.Runtime.Dispatch;
using Avls.Kernel.Runtime.Execution;
using Avls.LifeCorePrototype;

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
StructuredPayload Encode<T>(T value) => StructuredPayload.FromJson(JsonSerializer.Serialize(value, json));
void Check(bool ok, string reason)
{
    if (!ok) throw new InvalidOperationException(reason);
}

ExternalPrincipalId authority = default;
using var baseline = LifeCorePrototypeFactory.Create();
using var world = LifeCorePrototypeFactory.Create(pluginInstallers: [(builder, contracts) =>
{
    var ports = EncephalonPlugin.Install(builder);
    authority = builder.RegisterExternalPrincipal(new NamespaceId("sample.brain"), new SymbolName("authority"));
    builder.GrantAccess(ports.Perceive, contracts.HostPrincipal, CapabilityAccessModes.Execute);
    builder.GrantAccess(ports.ReadBrain, contracts.HostPrincipal, CapabilityAccessModes.Query);
    builder.GrantAccess(ports.Commit, contracts.HostPrincipal, CapabilityAccessModes.Execute);
    builder.GrantAccess(ports.Authorize, authority, CapabilityAccessModes.Execute);
}]);
var issuer = world.Runtime.CreateClient(authority);
var start = world.Runtime.Now;
using var host = new BoundedKernelHost(world.Runtime, autoDrive: true);
var due = start + TimeSpan.FromMinutes(50);
Check(baseline.Runtime.AdvanceTo(due).StopReason == ExecutionStopReason.Completed, "Baseline advance failed.");
Check((await host.AdvanceToAsync(due)).StopReason == ExecutionStopReason.Completed, "Host advance failed.");
var before = baseline.Runtime.GetSnapshot();
var snapshot = host.GetSnapshot();
var injury = snapshot.Read(world.HealthKey);
var request = snapshot.Read(world.CognitionKey).Requests.Single(r => r.Status == CognitiveRequestStatus.Pending);
Check(injury.IsSeverelyInjured && before.Read(baseline.HealthKey) == injury, "Health trajectory changed.");
Check(snapshot.Read(world.BehaviorKey).Activities["work"] == before.Read(baseline.BehaviorKey).Activities["work"] &&
    snapshot.Read(world.AttentionKey).EffectiveCapacity == before.Read(baseline.AttentionKey).EffectiveCapacity &&
    before.Read(baseline.CognitionKey).Requests.Contains(request), "Life Core activity, capacity or wake-up changed.");

var stimulus = snapshot.Read(world.PerceptionKey).Stimuli.Last();
var turn = new BrainTurn(new BrainPercept(5, 63, [11, 17], Safety: 1 - stimulus.Severity),
    new BrainPrediction(stimulus.Severity));
var sensed = await host.SubmitExecuteExportAsync(world.HostClient, "encephalon.perceive", Encode(turn));
Check(sensed.Status == ExecuteStatus.Committed, "Perception failed.");
var response = JsonSerializer.Deserialize<BrainView>(sensed.Result!.RawJson, json)!;
Check(response.Phase == "ignition" && response.Motor.Braking, "Injury stimulus must interrupt output.");
Check((await host.AdvanceToAsync(due + TimeSpan.FromSeconds(1))).StopReason == ExecutionStopReason.Completed, "Ignition stalled.");
var read = world.HostClient.QueryExport("encephalon.brain", StructuredPayload.EmptyObject);
var motor = JsonSerializer.Deserialize<BrainView>(read.Result!.RawJson, json)!.Motor;
var head = new MotorRequest(motor.Generation, motor.Pending.Single(), motor.Emitted.Length);
var grant = await host.SubmitExecuteExportAsync(issuer, "encephalon.authorize", Encode(head));
Check(grant.Status == ExecuteStatus.Committed, "Authority rejected the selected action.");
var commit = await host.SubmitExecuteExportAsync(world.HostClient, "encephalon.commit", grant.Result!);
Check(commit.Status == ExecuteStatus.Committed, "Motor commit failed.");
string intent = head.Action switch { 11 => "ack", 17 => "pause:work", _ => throw new InvalidOperationException("Unknown action.") };
var reply = new CognitiveResponseArgs(request.RequestId, request.Generation, $"brain-{motor.Stream}-{head.Generation}-{head.Position}", intent);
var applied = await host.SubmitExecuteAsync(world.HostClient, world.HandleCognitiveResponseTx, reply);
Check(applied.Status == ExecuteStatus.Committed && applied.Result == "applied:" + intent, "Life Core rejected the response.");
var duplicate = await host.SubmitExecuteAsync(world.HostClient, world.HandleCognitiveResponseTx, reply);
Check(duplicate.Result == "duplicate-idempotent", "Repeated delivery changed the domain twice.");
Console.WriteLine($"PASS Life Core: injury -> request {request.RequestId} -> ignition -> authorized {intent} -> idempotent receipt.");
await host.CloseAsync();
