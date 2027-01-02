using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Counters;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the counted row, on every event of the product. Each seat has its own number of Gates and of
/// Shrines, which no event makes or destroys, so the number is the same at each resolution, and a count of every player's,
/// or of another player's, shows (CR 109.5). Creatures, and a source that is left out of them, are the whole-card games'
/// (<see cref="CountedAmountEffectGame"/>).</summary>
internal sealed class CountedInstructionGame : TriggerInstructionGame
{
    private const string SourcePower = "you gain life equal to its power";
    private const string SourcePowerLoss = "target player loses life equal to its power";
    internal static bool ReadsSourcePower(string words) => words is SourcePower or SourcePowerLoss;
    private readonly PerGame<IReadOnlyList<CardMovedEvent>> _moves = new();

    private const string TheirLoss = "each opponent loses life equal to the life they lost this turn";

    internal override string Id => "counted";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is PlayerDrawsEventGame && words.StartsWith("draw ", StringComparison.Ordinal) ? PlayerDrawsEventGame.DrawAgain(head) : null;

    internal override IReadOnlyList<string> Words =>
    [
        "draw a card for each Gate you control",
        "you gain 2 life for each Shrine you control",
        "each opponent loses life equal to the number of Gates you control",
        "you lose 1 life for each Shrine you control",
    ];

    internal override void ArrangeFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (at is SelfDeathEventGame && ReadsSourcePower(words))
            source.Counters.Add(CounterType.PlusOnePlusOne, 2);
        Arrange(game, you, source, head, words);
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == TheirLoss)
        {
            using var scope = game.Game.EnterScope();
            for (var i = 0; i < game.Players.Count; i++)
                Fx.LoseLife(game.Players[i], i + 1);
            return;
        }
        if (!Words.Contains(words, StringComparer.Ordinal) && CountedWords.Of(words) is { } count)
        {
            count.Arrange(game);
            if (count.ReadsSourceBody)
            {
                if (source.IsPresentOnBattlefield) ObjectAmountWitness.SeparateBody(game, source);
                _moves[game] = game.Record<CardMovedEvent>();
            }
            if (count.TargetsPlayer)
            {
                var target = InstructionGame.Opponent(game, you);
                game.Script(you).OtherTargets = request =>
                {
                    Assert.True(request.LegalCandidates.OfType<Player>().ToHashSet().SetEquals(
                        game.Players.Where(seat => seat.IsInGame
                            && (!count.TargetsOpponent || game.Game.AreOpponents(you.Id, seat.Id)))));
                    return [target];
                };
            }
            if (words.StartsWith("draw ", StringComparison.Ordinal))
                for (var i = 0; i < 24; i++) game.Place(you, "Island", ZoneType.Library);
            return;
        }
        var seats = game.Players.ToList();
        foreach (var seat in seats)
        {
            for (var i = 0; i <= seats.IndexOf(seat); i++)
            {
                Put(game, seat, CardDefinition.Land("Fixture Gate").WithSubtype(CardSubtype.Gate).Build());
                Put(game, seat, CardDefinition.Enchantment("Fixture Shrine", "").WithSubtype(CardSubtype.Shrine).Build());
            }

            for (var i = 0; i < 24; i++) game.Place(seat, "Island", ZoneType.Library);
        }
    }

    private static void Put(TestGame game, Player seat, CardDefinition definition) =>
        game.Place(seat, (Card)DefinitionBuild.Build(definition, seat));

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (words == TheirLoss)
        {
            var beforeLoss = game.Players.Select(p => (Player: p, p.LifeTotal, p.LifeLostThisTurn)).ToArray();
            return times =>
            {
                foreach (var (player, life, lost) in beforeLoss)
                    Assert.Equal(life - (player == you ? 0 : lost * ((1 << times) - 1)), player.LifeTotal);
            };
        }
        if (!Words.Contains(words, StringComparer.Ordinal) && CountedWords.Of(words) is { } count)
        {
            var amount = count.ReadsSourceBody && !source.IsPresentOnBattlefield
                && _moves[game].LastOrDefault(move => ReferenceEquals(move.Card, source)
                    && move.FromZone == ZoneType.Battlefield)?.Departed is { } last
                ? count.Body(last.Power, last.Toughness)
                : count.Count(game, you, source);
            var change = count.Does(amount);
            var target = count.TargetsPlayer ? InstructionGame.Opponent(game, you) : null;
            var beforeCount = game.Players.Select(seat => (seat, Hand: seat.Zones.Hand.Count, seat.LifeTotal)).ToArray();
            return times =>
            {
                foreach (var (seat, hand, life) in beforeCount)
                {
                    Assert.Equal(hand + (seat == you ? times * change.Drawn : 0), seat.Zones.Hand.Count);
                    Assert.Equal(life + times * count.LifeChange(game, you, seat, target, change), seat.LifeTotal);
                }
            };
        }
        var mine = game.Players.ToList().IndexOf(you) + 1;
        var before = game.Players.Select(seat => (seat, Hand: seat.Zones.Hand.GetCards().Count(), seat.LifeTotal)).ToArray();
        return times =>
        {
            foreach (var (seat, hand, life) in before)
            {
                var yours = seat == you;
                var drawn = yours && words.StartsWith("draw ", StringComparison.Ordinal) ? mine : 0;
                var gained = words.StartsWith("you gain ", StringComparison.Ordinal) ? yours ? 2 * mine : 0
                    : words.StartsWith("you lose ", StringComparison.Ordinal) ? yours ? -mine : 0
                    : words.StartsWith("each opponent loses ", StringComparison.Ordinal) && !yours ? -mine : 0;
                Assert.Equal((hand + times * drawn, life + times * gained), (seat.Zones.Hand.GetCards().Count(), seat.LifeTotal));
            }
        };
    }
}
