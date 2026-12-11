// ============================================================================
// 模块分层：Life Core - Encephalon
// 文件职责：将领域消息映射为严格的公共 Schema、事务和只读查询。
// ============================================================================

using System.Text.Json;
using Avls.Kernel.Foundation.Primitives;
using Avls.Kernel.Foundation.State;
using Avls.Kernel.Foundation.Transactions;
using Avls.Kernel.Runtime.Dispatch;
using Avls.Kernel.Runtime.Execution;

namespace Avls.Encephalon;

internal sealed class BrainPorts(KernelRuntimeBuilder builder, OwnerId owner, NamespaceId ns, StateKey<BrainState> key)
{
    internal ExportId Command<T, R>(string name, string description, StructuredSchema input, StructuredSchema output,
        Func<TransactionContext, BrainState, T, R> handle)
    {
        var entry = builder.RegisterTool<T, R>(owner, ns, new SymbolName(name), (ctx, arg) =>
        {
            var state = ctx.Read(key);
            state.Version = checked(state.Version + 1);
            var result = handle(ctx, state, arg);
            ctx.Write(key, state);
            return result;
        }, TransactionPermissions.ExternalExecutable | TransactionPermissions.InternalInvokable,
            Definition(name, description, input, output), Wire.Codec<T>(), Wire.Codec<R>(),
            argsCodec: new JsonValueCodec<T>(), resultCodec: new JsonValueCodec<R>());
        return entry.ExportId;
    }

    internal ExportId Query<T>(string name, string description, StructuredSchema output, Func<BrainState, long, T> project) =>
        builder.RegisterQueryTool<Unit, T>(owner, ns, new SymbolName(name),
            (ctx, _) => project(ctx.Read(key), ctx.Now.Ticks), Definition(name, description, Wire.Empty, output),
            UnitStructuredCodec.Instance, Wire.Codec<T>(), resultCodec: new JsonValueCodec<T>()).ExportId;

    private static ExportRegistrationOptions Definition(string name, string description,
        StructuredSchema input, StructuredSchema output) => new()
    {
        PublicName = "encephalon." + name,
        Description = description,
        InputSchema = input,
        OutputSchema = output,
        Visibility = ExportVisibility.ExplicitGrantsOnly
    };
}

internal static class Wire
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly StructuredSchema Symbol = StructuredSchema.Integer(0, 63);
    private static readonly StructuredSchema Serial = StructuredSchema.Integer(0);
    private static readonly StructuredSchema Fraction = StructuredSchema.Number(0, 1);
    internal static readonly StructuredSchema Empty = StructuredSchema.EmptyObject();
    internal static readonly StructuredSchema Request = Object(("generation", Serial), ("action", Symbol),
        ("position", StructuredSchema.Integer(0, 63)));
    internal static readonly StructuredSchema Permit = Object(("serial", Serial), ("request", Request));
    internal static readonly StructuredSchema Motor = Object(("generation", Serial), ("braking", StructuredSchema.Boolean()),
        ("pending", StructuredSchema.Array(Symbol, 0, 16)), ("emitted", StructuredSchema.Array(Symbol, 0, 64)), ("stream", Serial));
    internal static readonly StructuredSchema Field = Object(("at", StructuredSchema.Integer()),
        ("sensory", StructuredSchema.Number()), ("thalamic", StructuredSchema.Number()),
        ("workspace", StructuredSchema.Number()), ("recall", StructuredSchema.Number()));
    internal static readonly StructuredSchema Brain = Object(("at", StructuredSchema.Integer()), ("version", Serial),
        ("phase", StructuredSchema.String(enumValues: ["awake", "ignition", "nrem", "rem"])), ("motor", Motor), ("field", Field));
    internal static readonly StructuredSchema Turn = StructuredSchema.Object([
        new("percept", Object(("feature", Symbol), ("goal", Symbol), ("availableActions", StructuredSchema.Array(Symbol, 0, 16)),
            ("energy", Fraction), ("safety", Fraction), ("fatigue", Fraction), ("focus", Fraction)), Required: true),
        new("prediction", StructuredSchema.Object([
            new("predictionError", Fraction, Required: true),
            new("preferredAction", StructuredSchema.Integer(0, 63, allowNull: true), Required: false)
        ], allowNull: true), Required: false),
        new("expectedVersion", StructuredSchema.Integer(0, allowNull: true), Required: false)
    ]);
    internal static readonly StructuredSchema Sensory = StructuredSchema.Object([
        new("feature", Symbol), new("goal", Symbol), new("proposed", StructuredSchema.Array(Symbol, 0, 16)),
        new("predictionError", Fraction), new("energy", Fraction), new("safety", Fraction),
        new("fatigue", Fraction), new("focus", Fraction),
        new("echoStream", StructuredSchema.Integer(0, allowNull: true), Required: false),
        new("echoPosition", StructuredSchema.Integer(0, 63, allowNull: true), Required: false)
    ]);

    private static StructuredSchema Object(params (string Name, StructuredSchema Value)[] entries) =>
        StructuredSchema.Object(entries.Select(e => new StructuredPropertySchema(e.Name, e.Value, Required: true)));

    internal static IStructuredCodec<T> Codec<T>() => new DelegateStructuredCodec<T>(
        element =>
        {
            try
            {
                var value = element.Deserialize<T>(Json);
                return value is null ? (false, default(T)!, "Expected a value.") : (true, value, string.Empty);
            }
            catch (JsonException e) { return (false, default(T)!, e.Message); }
        },
        value => StructuredPayload.FromJson(JsonSerializer.Serialize(value, Json)));
}
