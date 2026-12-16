using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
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
public sealed record ReplayRecipe
{
    internal const int CurrentVersion = 1;

    /// <summary>An integer-seeded game: the seed is <see cref="GameSnapshot.Seed"/>.</summary>
    internal const string SeededMode = "seeded";

    /// <summary>A game built from a private root (<see cref="GameFacade.CreatePrivate(Func{GameSetup})"/>).</summary>
    internal const string PrivateMode = "private";

    [JsonInclude] internal int Version { get; init; }

    [JsonInclude] internal string? Mode { get; init; }

    /// <summary>The turn limit the game was started with.</summary>
    [JsonInclude] internal int MaxTurns { get; init; }

    /// <summary>Private: the 32-byte root, in base64.</summary>
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string? Root { get; init; }

    /// <summary>Private: <see cref="DigestOf"/> the setup the game was built from.</summary>
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string? Setup { get; init; }

    /// <summary>Seeded: the seed of the id source the game was built under, if it was built under one.</summary>
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal int? BuildIdSeed { get; init; }

    /// <summary>Seeded: where the run's id source stood at the start; null for a source that cannot be made
    /// again, whose game is restored by binding each command to the rebuilt objects.</summary>
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal IdCursor? RunIds { get; init; }

    public override string ToString() => nameof(ReplayRecipe);

    /// <summary>The recipe <paramref name="replay"/> if this engine can restore it, before any game is built.</summary>
    /// <exception cref="InvalidOperationException">It is absent, of an unknown kind or damaged.</exception>
    /// <exception cref="ArgumentException">It is the other kind of game's.</exception>
    internal static ReplayRecipe Require(ReplayRecipe? replay, string mode)
    {
        var sound = replay is { Version: CurrentVersion, MaxTurns: >= 0 } && replay.Mode switch
        {
            SeededMode => replay is { Root: null, Setup: null },
            PrivateMode => replay.RootBytes() is not null && !string.IsNullOrEmpty(replay.Setup),
            _ => false,
        };
        if (!sound) throw new InvalidOperationException(GameSnapshot.DifferentVersionMessage);
        if (replay!.Mode != mode)
            throw new ArgumentException(
                "A private game's save is restored from its setup, a seeded game's from a facade.", nameof(replay));
        return replay;
    }

    /// <summary>The root, or null if <see cref="Root"/> is not 32 bytes of base64.</summary>
    internal byte[]? RootBytes()
    {
        Span<byte> bytes = stackalloc byte[48];
        return Root is not null && Convert.TryFromBase64String(Root, bytes, out var length) && length == 32
            ? bytes[..length].ToArray()
            : null;
    }

    /// <summary>Everything of <paramref name="setup"/> that decides what is built: the format and its start,
    /// the seating choices, and each seat's name, life, deck in order, commanders and sideboard.</summary>
    internal static string DigestOf(GameSetup setup)
    {
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
        {
            var options = setup.Options;
            writer.Write(options.Format.ToString());
            writer.Write(options.StartRules?.ToString() ?? "");
            writer.Write(options.RouteThroughNamedFactories);
            writer.Write(setup.RandomizeSeating);
            foreach (var (seat, team) in (options.SeatTeams ?? Enumerable.Empty<KeyValuePair<int, int>>()).OrderBy(pair => pair.Key))
            {
                writer.Write(seat);
                writer.Write(team);
            }
            writer.Write(setup.Seats.Count);
            foreach (var seat in setup.Seats)
            {
                writer.Write(seat.Name);
                writer.Write(seat.Life?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "");
                writer.Write(seat.Deck.Count);
                foreach (var card in seat.Deck)
                {
                    writer.Write(card.Name);
                    writer.Write(seat.Commanders.Any(c => ReferenceEquals(c, card)));
                }
                writer.Write(seat.Sideboard?.Count ?? 0);
                foreach (var card in seat.Sideboard ?? []) writer.Write(card.Name);
            }
        }
        return Convert.ToBase64String(SHA256.HashData(bytes.ToArray()));
    }
}

/// <summary>A place in an integer-seeded game's id sequence.</summary>
internal sealed record IdCursor(int Seed, long Counter)
{
    /// <summary>Where <paramref name="source"/> stands; null if it cannot be made again.</summary>
    internal static IdCursor? Of(IDeterministicIdSource? source) =>
        source is DeterministicIdSource { LiveCursor: { } at } ? new(at.Seed, at.Counter) : null;

    internal DeterministicIdSource Source() => DeterministicIdSource.At(Seed, Counter);
}
