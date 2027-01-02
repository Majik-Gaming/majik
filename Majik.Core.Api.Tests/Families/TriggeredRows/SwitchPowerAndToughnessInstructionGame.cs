using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SwitchPowerAndToughnessInstructionGame : TriggerInstructionGame
{
    private const string Source = "you may switch this creature's power and toughness until end of turn";
    private const string Attacker = "switch its power and toughness until end of turn";
    private const string Single = "switch target creature's power and toughness until end of turn";
    private const string Several = "switch the power and toughness of each of any number of target creatures until end of turn";

    private readonly PerGame<Permanent[]> _targets = new();

    internal override string Id => SwitchPowerAndToughnessRow.Partition;
    internal override IReadOnlyList<string> Words => [Source, Attacker, Single, Several];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        at is WatchedEntryEventGame && words == Source ? ["Whenever a land you control enters"]
            : base.HeadsFor(at, words).Where(head => (head, words) is
                ("Whenever you cast an instant or sorcery spell", Source)
                    or ("Whenever this creature attacks", Attacker)
                    or ("When this creature enters", Single)
                    or ("At the beginning of combat on your turn", Several));

    internal static Permanent[] Stock(TestGame game)
    {
        var witnesses = game.Players.Select(seat => (Permanent)game.Place(seat, "Storm Crow")).ToArray();
        game.Place(game.Players[0], "Horned Turtle");
        game.Place(game.Players[^1], "Forest");
        return witnesses;
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var witnesses = Stock(game);
        var targets = words == Single ? [witnesses[^1]] : words == Several ? [witnesses[0], witnesses[^1]] : new[] { source };
        _targets[game] = targets;
        if (words is Single or Several)
            game.Script(you).OtherTargets = request =>
            {
                Assert.All(targets, target => Assert.Contains(target, request.LegalCandidates));
                return targets;
            };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var targets = _targets[game];
        var incarnations = targets.Select(target => target.Ref).ToArray();
        var board = WatchBoard(game, targets.Contains);
        int RegisteredSwitches() => game.Services.Effects.EffectsWithoutSnapshots.Count(effect => effect.Layer == Layer.PT_Switch);
        var before = RegisteredSwitches();
        return times =>
        {
            board(times);
            // Two actual switches restore the original pair. Count them so doing nothing fails this game.
            var kept = targets.Where((target, i) => target.IsPresentOnBattlefield && target.Ref == incarnations[i]).Count();
            Assert.Equal(before + times * kept, RegisteredSwitches());
        };
    }

    internal static Action<int> WatchBoard(TestGame game, Func<Permanent, bool> affects)
    {
        var board = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Select(card => (Card: card, card.Ref, Power: card.GetEffectivePower(), Toughness: card.GetEffectiveToughness(),
                Affected: affects(card))).ToArray();
        return times =>
        {
            foreach (var entry in board)
            {
                if (entry.Ref != entry.Card.Ref || !entry.Card.IsPresentOnBattlefield) continue;
                var expected = entry.Affected && times % 2 == 1 ? (entry.Toughness, entry.Power) : (entry.Power, entry.Toughness);
                Assert.Equal(expected, (entry.Card.GetEffectivePower(), entry.Card.GetEffectiveToughness()));
            }
        };
    }
}
