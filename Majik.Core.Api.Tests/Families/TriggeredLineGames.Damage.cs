using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[source] deals N damage to [recipient]" (CR 115.4, 120.3, 603.3d): the targets offered are compared with what
/// the printed words name, one of them is chosen, and <c>Compare</c> reads it.</summary>
internal static partial class TriggeredLineGames
{
    private const int Walkers = 12;

    private static readonly ConditionalWeakTable<TestGame, object> Struck = [];
    private static readonly ConditionalWeakTable<TestGame, object> Walked = [];

    private static object? StruckBy(TestGame game, Player you, TriggeredWords words) => words.Dealt!.Value.To switch
    {
        "you" => you,
        "them" => game.Players.Last(seat => seat != you),
        "that player" when words.Trigger is EachPlayerStepEventGame.Draw or EachPlayerStepEventGame.End =>
            game.Players.Last(seat => seat != you),
        // The player who controlled what left; else the one this turn's attack or hit is against, the other seat of these games.
        "that player" or "defending player" => Struck.TryGetValue(game, out var named) ? named : Foe(game, you),
        _ => Struck.TryGetValue(game, out var chosen) ? chosen : null,
    };

    private static Player Foe(TestGame game, Player you) => game.Players.First(seat => seat != you);

    internal static void AimDamage(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var to = words.Dealt!.Value.To;
        if (to is "you" or "them" or "that player" or "defending player") return;
        if (!Walked.TryGetValue(game, out _))
        {
            Walked.Add(game, game);
            foreach (var seat in game.Players)
            {
                var walker = (Permanent)game.Place(seat, "Chandra Nalaar");
                using var scope = game.Game.EnterScope();
                walker.Counters.Add(CounterType.Loyalty, Walkers);
                // No printed amount kills it, so each amount reads differently.
                if (seat != you)
                    game.Place(seat, (Card)DefinitionBuild.Build(
                        CardDefinition.Creature("Fixture Colossus", "", 1, 40).Build(), seat));
                if (to.Contains("tapped", StringComparison.Ordinal))
                    foreach (var creature in seat.Zones.Battlefield.GetCards().OfType<Permanent>()
                        .Where(p => p.HasType(CardType.Creature) && seat != you && !p.IsTapped).ToList())
                        creature.Tap();
                if (seat != you && to.Contains("tapped", StringComparison.Ordinal))
                    game.Place(seat, "Grizzly Bears"); // untapped, so "tapped" has one to leave out
            }
        }

        var wrong = Offers.GetOrCreateValue(game);
        game.Script(you).OtherTargets = request =>
        {
            var board = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>()).ToList();
            var walkers = board.Where(p => p.HasType(CardType.Planeswalker));
            var others = game.Players.Where(seat => seat != you);
            IEnumerable<object> expected = to switch
            {
                "any target" => [.. game.Players, .. board.Where(p => p.IsEffectivelyCreature()
                    || p.HasType(CardType.Planeswalker) || p.HasType(CardType.Battle))],
                "target player" => game.Players,
                "target opponent" => others,
                "target player or planeswalker" => [.. game.Players, .. walkers],
                "target opponent or planeswalker" => [.. others, .. walkers],
                _ => board.Where(p => Picks(TargetNoun(to).Filter, p, source(), you, [])),
            };
            var offered = request.LegalCandidates.ToHashSet(ReferenceEqualityComparer.Instance);
            if (!offered.SetEquals(expected))
                wrong.Add($"'{to}' offered {offered.Count} and can target exactly {expected.Count()}");
            var foe = Foe(game, you);
            var chosen = offered.Contains(foe) ? (object)foe
                : request.LegalCandidates.OfType<Permanent>()
                    .OrderByDescending(p => ReferenceEquals(p.Controller, foe))
                    .ThenByDescending(p => p.HasType(CardType.Creature) ? p.GetEffectiveToughness() : 0)
                    .First();
            Struck.AddOrUpdate(game, chosen);
            return [chosen];
        };
    }
}
