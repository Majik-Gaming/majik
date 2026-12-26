using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Api;

/// <summary>
/// #6381 — what restores a saved full game, in <see cref="GameSnapshot.Replay"/>.
///
/// <para><b>Trusted host data.</b> A private game's recipe holds its secret root, which fixes every library
/// (CR 401.2): a save or a recipe is never sent to a seat or a spectator, never logged and never put in a
/// message. No public member reads its contents; only the serialized save carries them.</para>
/// </summary>
[DebuggerDisplay("ReplayRecipe")]
[JsonConverter(typeof(ReplayRecipe.Converter))]
public sealed record ReplayRecipe
{
    internal const int CurrentVersion = 1;
    internal const string SeededMode = "seeded";
    internal const string PrivateMode = "private";

    internal int Version { get; init; }
    internal string? Mode { get; init; }
    internal int MaxTurns { get; init; }
    internal int SeatCount { get; init; }
    internal string? Root { get; init; }
    internal string? Setup { get; init; }
    internal ulong? SetupEnd { get; init; }
    internal bool ScopedBuild { get; init; }
    /// <summary>Seeded: the source's position before constructing the setup shells, if scoped.</summary>
    internal IdCursor? BuildIds { get; init; }
    /// <summary>Seeded: the source's position when the game began.</summary>
    internal IdCursor? RunIds { get; init; }

    public override string ToString() => nameof(ReplayRecipe);

    internal static ReplayRecipe Require(ReplayRecipe? replay, string mode)
    {
        var sound = replay is { Version: CurrentVersion, MaxTurns: >= 0, SeatCount: >= GameFacade.MinSeats and <= GameFacade.MaxSeats }
            && replay.Mode switch
            {
                SeededMode => replay is { Root: null, Setup: null, SetupEnd: null, RunIds.IsValid: true }
                              && replay.ScopedBuild == (replay.BuildIds is not null)
                              && (replay.BuildIds?.IsValid ?? true),
                PrivateMode => replay is { ScopedBuild: false, BuildIds: null, RunIds: null } && replay.RootBytes() is not null
                               && TryDecode32(replay.Setup, stackalloc byte[32])
                               && replay.SetupEnd is { } end && end > (ulong)replay.SeatCount && end < ulong.MaxValue,
                _ => false,
            };
        if (!sound) throw new InvalidOperationException(GameSnapshot.DifferentVersionMessage);
        if (replay!.Mode != mode)
            throw new ArgumentException(
                "A private game's save is restored from its setup, a seeded game's from a facade.", nameof(replay));
        return replay;
    }

    internal void RequireStartingSeat(int? slot)
    {
        if (slot is not >= 0 || slot.Value >= SeatCount)
            throw new InvalidOperationException(GameSnapshot.DifferentVersionMessage);
    }

    internal byte[]? RootBytes()
    {
        Span<byte> bytes = stackalloc byte[32];
        return TryDecode32(Root, bytes) ? bytes.ToArray() : null;
    }

    private static bool TryDecode32(string? value, Span<byte> bytes)
    {
        Span<char> canonical = stackalloc char[44];
        return value is { Length: 44 } && Convert.TryFromBase64String(value, bytes, out var length) && length == bytes.Length
            && Convert.TryToBase64Chars(bytes, canonical, out _) && value.AsSpan().SequenceEqual(canonical);
    }

    // The wire shape enforces presence and types, including the nested cursors. Nullable fields
    // explicitly say which data is absent in each mode.
    internal sealed class Converter : JsonConverter<ReplayRecipe>
    {
        public override ReplayRecipe Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var data = SaveValueConverter<Fields>.ReadValue(ref reader, options);
            return new ReplayRecipe
            {
                Version = data.Version, Mode = data.Mode, MaxTurns = data.MaxTurns, SeatCount = data.SeatCount,
                Root = data.Root, Setup = data.Setup, SetupEnd = data.SetupEnd,
                ScopedBuild = data.ScopedBuild, BuildIds = data.BuildIds, RunIds = data.RunIds,
            };
        }

        public override void Write(Utf8JsonWriter writer, ReplayRecipe value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, new Fields(value.Version, value.Mode, value.MaxTurns, value.SeatCount,
                value.Root, value.Setup, value.SetupEnd, value.ScopedBuild, value.BuildIds, value.RunIds),
                SaveValueConverter<Fields>.ForRecipe(options));

        [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
        private sealed record Fields(
            [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] int Version,
            [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Mode,
            [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] int MaxTurns,
            [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] int SeatCount,
            [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Root,
            [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Setup,
            [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] ulong? SetupEnd,
            [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] bool ScopedBuild,
            [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] IdCursor? BuildIds,
            [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] IdCursor? RunIds)
        {
            public override string ToString() => nameof(Fields);
        }
    }

    /// <summary>The setup inputs and ordered shell identities, before the builder gets to change either.</summary>
    internal static string DigestOf(GameSetup setup, ulong constructionCursor)
    {
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
        {
            var options = setup.Options;
            var start = options.StartRules ?? StartRules.For(setup.Seats.Count);
            writer.Write((int)options.Format);
            writer.Write(start.StartingPlayerSkipsFirstDraw);
            writer.Write(start.FreeMulligans);
            writer.Write(options.RouteThroughNamedFactories);
            writer.Write(options.UnprovedCardsArePlayable);
            writer.Write(options.LandsBuiltFromText.Count);
            foreach (var land in options.LandsBuiltFromText.Order(StringComparer.Ordinal)) writer.Write(land);
            writer.Write(setup.RandomizeSeating);
            writer.Write(setup.Cards is not null);
            writer.Write(options.SeatTeams?.Count ?? 0);
            foreach (var (seat, team) in (options.SeatTeams ?? Enumerable.Empty<KeyValuePair<int, int>>()).OrderBy(pair => pair.Key))
            {
                writer.Write(seat);
                writer.Write(team);
            }
            writer.Write(constructionCursor);
            writer.Write(setup.Seats.Count);
            foreach (var seat in setup.Seats)
            {
                writer.Write(seat.Name);
                writer.Write(seat.Life.HasValue);
                if (seat.Life is { } life) writer.Write(life);
                writer.Write(seat.Deck.Count);
                foreach (var card in seat.Deck)
                {
                    WriteShell(writer, card);
                    writer.Write(seat.Commanders.Any(c => ReferenceEquals(c, card)));
                }
                writer.Write(seat.Sideboard?.Count ?? 0);
                foreach (var card in seat.Sideboard ?? []) WriteShell(writer, card);
            }
        }
        return Convert.ToBase64String(SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)));
    }

    private static void WriteShell(BinaryWriter writer, ICard card)
    {
        Span<byte> id = stackalloc byte[16];
        card.InstanceId.TryWriteBytes(id);
        writer.Write(id);
        writer.Write(card.Name);
        writer.Write(card.ManaCost);
        writer.Write(card.GetType().FullName!);
        var types = CurrentCharacteristics.Types(card);
        writer.Write(types.Count);
        foreach (var type in types) writer.Write((int)type);
        writer.Write(card.Supertypes.Count);
        foreach (var type in card.Supertypes) writer.Write((int)type);
        var subtypes = CurrentCharacteristics.Subtypes(card);
        writer.Write(subtypes.Count);
        foreach (var type in subtypes) writer.Write((int)type);
        var body = (card as Permanent)?.PrintedPowerToughness;
        writer.Write(body.HasValue);
        if (body is { } stats)
        {
            writer.Write(stats.Power);
            writer.Write(stats.Toughness);
        }
        writer.Write(BuiltCard.AsPlaneswalker(card)?.StartingLoyalty ?? 0);
        writer.Write((card as Battle)?.StartingDefense ?? 0);
        var physical = card as Card;
        writer.Write(physical?.IsDevoid ?? false);
        writer.Write(physical?.ColorIndicator?.Count ?? 0);
        foreach (var color in physical?.ColorIndicator ?? []) writer.Write((int)color);
        writer.Write(physical?.PrintedDefinition?.DefinitionKey ?? "");
    }

    // The engine build identifies the embedded definitions. An arbitrary host repository or a
    // shell carrying its own executable behavior has no corresponding identity in this recipe.
    internal static bool CanFingerprint(GameSetup setup, IEnumerable<ICard> shells) =>
        setup.Cards is null or EmbeddedCardRepository { UsesSharedSeed: true }
        && setup.Clock is null or LogicalClock { Now: 0 }
        && setup.SeatingSeed is null && shells.All(IsFreshEngineShell);

    private static bool IsFreshEngineShell(ICard shell)
    {
        if (shell is not Card card || shell.GetType().Assembly != typeof(Card).Assembly
            || shell.Abilities.Count != 0 || shell.Zone != Zones.ZoneType.Library || shell.Owner is not null)
            return false;

        if (card.PrintedDefinition is not { } print) return true;
        var row = EmbeddedCardRepository.Shared.GetByName(print.Name);
        return (row?.CanonicalRow ?? row)?.Print == print;
    }
}

/// <summary>A place in an integer-seeded game's id sequence.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record IdCursor(
    [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] int Seed,
    [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] long Counter)
{
    internal bool IsValid => Counter is >= 0 and < long.MaxValue;

    /// <summary>Whether a run from here mints ids again that the build up to <paramref name="built"/> gave its
    /// players and cards: an object made in play would share its id with one of them.</summary>
    internal bool Repeats(IdCursor? built) => built is not null && Seed == built.Seed && Counter < built.Counter;

    internal static IdCursor? Of(IDeterministicIdSource? source) =>
        source is DeterministicIdSource { LiveCursor: { } at } ? new(at.Seed, at.Counter) : null;

    internal DeterministicIdSource Source() => DeterministicIdSource.At(Seed, Counter);
}
