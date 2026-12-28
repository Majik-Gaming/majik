using System.Text.Json;
using System.Text.Json.Serialization;
using Majik.Core.Game;
using Majik.Core.CardData;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;

namespace Majik.Core.Api;

/// <summary>
/// Full save record — current state DTO plus the append-only action log AND
/// the deterministic-reconstruction inputs (<see cref="Replay"/>, RNG seed, seat ids and an
/// instance-id → card-name map). Sufficient to reconstitute a full game via
/// <see cref="GameFacade.FromSnapshot(GameSnapshot, Func{GameFacade}, Action{GameFacade}?, CancellationToken)"/>
/// (a private game from its setup instead): the game built again with a fresh logical clock and
/// fast-forwarded by re-applying every <see cref="LoggedCommand"/> through the submit path with event
/// fan-out suppressed.
///
/// <para>Host-only, and secret for a private game (<see cref="ReplayRecipe"/>). <see cref="SeatIds"/> identifies the original seats. Accepted card operands
/// carry the physical key and zone incarnation needed to select the same object from a fresh
/// prompt. Saves predating <see cref="InstanceKeys"/> use <see cref="InstanceNames"/>.</para>
/// </summary>
public sealed record GameSnapshot(
    GameStateDto State,
    IReadOnlyList<LoggedCommand> Log,
    // PLAN 08 / Phase 29.x — the seed of the source the driver ran on (#6381),
    // supplied by the caller or not. Re-applied to a fresh GameRandom in
    // FromSnapshot so shuffles / coin flips / dice replay identically. 0 is a
    // seed like any other; a private game has none and writes 0.
    int Seed = 0,
    // The player ids at capture time, in seat order. FromSnapshot rebinds each
    // logged command's PlayerId to the same seat of the rebuilt facade. Null
    // for a snapshot saved before seats were a list (see AliceId / BobId).
    [property: JsonConverter(typeof(SaveValueConverter<IReadOnlyList<Guid>?>))] IReadOnlyList<Guid>? SeatIds = null,
    // Map of every card instance id that appeared in the action log (in a
    // command's ids) → that card's name at capture time. FromSnapshot uses it
    // to translate id-bearing commands (PlayLand / Cast / DeclareAttackers /
    // target / mana picks …) onto the rebuilt facade's live cards by name +
    // position. Null/empty for legacy snapshots and id-free command logs.
    IReadOnlyDictionary<Guid, string>? InstanceNames = null,
    IReadOnlyDictionary<Guid, Majik.Core.Game.ReplayInstanceKey>? InstanceKeys = null,
    int? StartingSeat = null)
{
    private int? _savedSeed = Seed;

    [JsonConstructor]
    internal GameSnapshot() : this(null!, null!) => _savedSeed = null;

    [JsonConverter(typeof(SaveValueConverter<int>)), JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int Seed { get => _savedSeed.GetValueOrDefault(); init => _savedSeed = value; }

    [JsonConverter(typeof(SaveValueConverter<int?>)), JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int? StartingSeat { get; init; } = StartingSeat;

    internal int RequireReplayInputs(ReplayRecipe recipe)
    {
        recipe.RequireStartingSeat(StartingSeat);
        var seats = OriginalSeatIds;
        if (_savedSeed is null || recipe.Mode == ReplayRecipe.PrivateMode && Seed != 0
            || seats.Count != recipe.SeatCount || seats.Contains(Guid.Empty)
            || seats.Distinct().Count() != seats.Count || Log is null || State is null)
            throw new InvalidOperationException(DifferentVersionMessage);
        return StartingSeat!.Value;
    }

    /// <summary>What restores the game (#6381): set for a full game, and for a seeded game that has not started.
    /// A save without it, a single priority round's among them, is refused.</summary>
    public ReplayRecipe? Replay { get; init; }

    internal const string DifferentVersionMessage = "This save is from a different version of Majik. Start a new game.";

    /// <summary>Engine build recorded at capture. Missing on older saves.</summary>
    [JsonConverter(typeof(SaveValueConverter<string?>))]
    public string? EngineBuildId { get; init; }

    /// <summary>Compiler-assigned module IDs cover the rules, embedded card data and replay implementation.</summary>
    public static string CurrentEngineBuildId { get; } =
        $"{typeof(Majik.Core.Game.Game).Module.ModuleVersionId:N}/{typeof(GameFacade).Module.ModuleVersionId:N}/" +
        $"{CardDataResources.Assembly.ManifestModule.ModuleVersionId:N}";

    /// <summary>Read from a two-seat snapshot saved before <see cref="SeatIds"/>;
    /// never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Guid AliceId { get; init; }

    /// <summary>See <see cref="AliceId"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Guid BobId { get; init; }

    /// <summary>The ids in seat order, from whichever the snapshot carries;
    /// empty when it carries none.</summary>
    internal IReadOnlyList<Guid> OriginalSeatIds =>
        SeatIds ?? (AliceId == default && BobId == default ? [] : [AliceId, BobId]);
}

// The trusted save uses strict numbers even when a host uses the web JSON defaults. JSON errors can
// contain input paths or values. Reply with the same version refusal as for an invalid recipe.
internal sealed class SaveValueConverter<T> : JsonConverter<T>
{
    public override bool HandleNull => true;

    internal static T ReadValue(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(ref reader, ForRecipe(options))!;
        }
        catch (JsonException)
        {
            throw new InvalidOperationException(GameSnapshot.DifferentVersionMessage);
        }
    }

    internal static JsonSerializerOptions ForRecipe(JsonSerializerOptions options) =>
        options is { NumberHandling: JsonNumberHandling.Strict, AllowDuplicateProperties: false }
            ? options
            : new JsonSerializerOptions(options)
            {
                NumberHandling = JsonNumberHandling.Strict,
                AllowDuplicateProperties = false,
            };

    public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => ReadValue(ref reader, options);

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, ForRecipe(options));
}

public sealed record LoggedCommand(DateTime At,
    [property: JsonConverter(typeof(LoggedCommandConverter))] GameCommand Command, IReadOnlyList<ReplayOperand>? Operands = null,
    ReplayOffer? OfferedChoice = null, IReadOnlyList<ReplayReference>? References = null)
{
    /// <summary>Host-only trigger identities, in the order the player submitted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ReplayTriggerEntry>? TriggerEntries { get; init; }
}

/// <summary>Host log only. Never a wire command or an answer to a prompt.</summary>
public sealed record LoggedDeparture(DepartureInput Input) : GameCommand;

// Only the two log properties opt in. Ordinary commands keep the wire
// polymorphism and caller options, including the original "$type" tag.
internal sealed class LoggedCommandConverter : JsonConverter<GameCommand>
{
    public override GameCommand Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var probe = reader;
        if (probe.TokenType != JsonTokenType.StartObject || !probe.Read()
            || probe.TokenType != JsonTokenType.PropertyName || !probe.ValueTextEquals("$departure"))
            return JsonSerializer.Deserialize<GameCommand>(ref reader, options)!;

        reader = probe;
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new JsonException();
        var input = JsonSerializer.Deserialize<DepartureInput>(ref reader, options);
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndObject) throw new JsonException();
        return new LoggedDeparture(input);
    }

    public override void Write(Utf8JsonWriter writer, GameCommand value, JsonSerializerOptions options)
    {
        if (value is not LoggedDeparture marker)
        {
            JsonSerializer.Serialize(writer, value, options);
            return;
        }
        writer.WriteStartObject();
        writer.WritePropertyName("$departure");
        JsonSerializer.Serialize(writer, marker.Input, options);
        writer.WriteEndObject();
    }
}

/// <summary>An accepted non-card operand and its ordinal among equivalent offers on that source.</summary>
public sealed record ReplayReference(string Field, int Position, string Kind, Majik.Core.Game.ReplayInstanceKey? Source,
    int? Incarnation, int Ordinal);

/// <summary>The meaning of an accepted option. The rebuilt prompt supplies the current wire ID.</summary>
public sealed record ReplayOffer(string Kind, int? Ordinal, string? Cost = null, string? Zone = null);

/// <summary>One firing, identified by its card source, inherent rule, or exact wire ID.
/// For a combat damage firing the source key and incarnation identify the damaging object.</summary>
public sealed record ReplayTriggerEntry(Majik.Core.Game.ReplayInstanceKey? Source, int? Incarnation, int? CreationSlot,
    int Occurrence, Guid? ExactId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? InherentKind = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ControllerSeat = null);

/// <summary>Trusted binding captured for a card operand of an accepted command.</summary>
public sealed record ReplayOperand(string Field, int Position, Majik.Core.Game.ReplayInstanceKey Key, int ZoneChangeCount,
    int? AbilityIndex = null);
