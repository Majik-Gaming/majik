using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[who] sacrifices [how many] [kind] of their choice" seen from the words alone (CR 101.4, 701.21a): every seat
/// is given permanents of the kind and chooses those over anything else of its own, and afterwards each named player has
/// that many fewer each time and nobody else any fewer.</summary>
internal sealed partial record SacrificeInstructionGame(string Who, int Count, string Kind)
{
    private const int Given = 8;

    [GeneratedRegex(@"^(?:you may have )?(target opponent|target player|each player|each opponent|each other player|that player|defending player|its controller|that creature's controller) sacrifices? (a|an|two|three) ([A-Za-z, -]+?) of their choice$", RegexOptions.IgnoreCase)]
    private static partial Regex Printed();

    internal static SacrificeInstructionGame? Read(string words)
    {
        var match = Printed().Match(words);
        if (!match.Success) return null;
        var count = match.Groups[2].Value.ToLowerInvariant() switch { "two" => 2, "three" => 3, _ => 1 };
        return new(match.Groups[1].Value.ToLowerInvariant(), count, match.Groups[3].Value);
    }

    internal const string EntryFodder = "Runeclaw Bear";

    // CR 701.21a: an entering permanent can be chosen for its own trigger.
    internal static IEnumerable<string> FodderForEntry(string name, int entrants = 1) =>
        NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Abilities.OfType<TriggeredAbilityDef>()
            .Where(frame => frame.When is TriggerDef.EntersSelf)
            .Select(frame => frame.Effect)
            .OfType<EffectDef.PlayerSacrifices>()
            .Where(effect => effect.Who is Drawers.Each { Group: DamagedPlayers.Each })
            .SelectMany(effect => Enumerable.Repeat(EntryFodder,
                (effect.Count is QuantityDef.Fixed count ? count.Value : 1) * entrants)) ?? [];

    /// <summary>A card of the kind the words name, under a name no event's own game puts out.</summary>
    internal static string Fodder(string kind) =>
        kind.Contains("Swamp", StringComparison.Ordinal) ? "Swamp"
        : kind.Contains("nonland", StringComparison.Ordinal) ? "Mind Stone"
        : kind == "land" ? "Snow-Covered Forest"
        : kind.Contains("land", StringComparison.Ordinal) ? "Darksteel Citadel"
        : kind.Contains("creature", StringComparison.Ordinal) ? "Runeclaw Bear"
        : kind.Contains("enchantment", StringComparison.Ordinal) ? "Rhystic Study" : "Mind Stone";

    /// <summary>Puts <paramref name="copies"/> permanents of the kind before <paramref name="seat"/>, which gives those
    /// up first: tokens of the card where the words name a token (CR 111.1).</summary>
    internal static void Feed(TestGame game, Player seat, string kind, int copies, int each)
    {
        var fodder = Fodder(kind);
        if (kind != "creature" && !kind.Contains(" token", StringComparison.Ordinal))
            for (var i = 0; i < copies; i++) game.Place(seat, fodder);
        else
        {
            var model = (Permanent)game.Place(seat, fodder, ZoneType.Exile);
            using var scope = game.Game.EnterScope();
            TokenFactory.CreateCopies(model, seat, copies, game.Services.Zones);
        }
        // Prefer an excluded permanent if a competing reading offers it (CR 701.21a).
        IReadOnlyList<Permanent> decoys = [];
        if (kind.Contains("nontoken creature", StringComparison.Ordinal))
        {
            var model = (Permanent)game.Place(seat, "Memnite", ZoneType.Exile);
            using var scope = game.Game.EnterScope();
            decoys = TokenFactory.CreateCopies(model, seat, 1, game.Services.Zones);
        }
        else if (kind.Contains("nonbasic land", StringComparison.Ordinal))
            decoys = [(Permanent)game.Place(seat, "Snow-Covered Forest")];
        for (var i = 0; i < copies; i++)
            game.Script(seat).QueueChoice(options =>
                [.. options.OrderByDescending(option => option is Permanent permanent && decoys.Contains(permanent))
                    .ThenByDescending(option => option is ICard card && card.Name == fodder).Take(each)]);
    }

    internal bool Names(Player seat, Player you, Player? named) => Who switch
    {
        "each player" => true,
        "each opponent" or "each other player" => seat != you,
        _ => seat == named,
    };

    internal Action<int> Watch(TestGame game, Player you, Player? named)
    {
        var fodder = Fodder(Kind);
        foreach (var seat in game.Players) Feed(game, seat, Kind, Given, Count);
        var before = game.Players.Select(seat => (Seat: seat, Held: Held(seat, fodder))).ToArray();
        return times => Assert.All(before, entry => Assert.Equal(
            Math.Max(0, entry.Held - (Names(entry.Seat, you, named) ? times * Count : 0)), Held(entry.Seat, fodder)));
    }

    private static int Held(Player seat, string fodder) =>
        seat.Zones.Battlefield.CardsView.Count(card => card.Name == fodder);
}
