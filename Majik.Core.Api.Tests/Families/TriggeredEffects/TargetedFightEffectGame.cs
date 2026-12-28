using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TargetedFightEffectGame : TriggeredEffectGame
{
    internal override string Id => "targeted-fight";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", TargetedFightInstructionGame.BoundedFight);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == "When ~ enters" && effect is TargetedFightInstructionGame.BoundedFight or TargetedFightInstructionGame.OptionalFight
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        TargetedFightInstructionGame.PlaceFighters(game, you, words.OwnWords == TargetedFightInstructionGame.OptionalFight);

    internal override bool ChangesUnnamed(Permanent permanent) =>
        permanent.Name is "Fixture First Fighter" or "Fixture Second Fighter";

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var fighters = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Where(ChangesUnnamed).ToArray();
        Assert.Equal(firings * 2, Assert.Single(fighters, creature => creature.Controller == you).MarkedDamage);
        Assert.Equal(firings, Assert.Single(fighters, creature => creature.Controller != you).MarkedDamage);
    }
}
