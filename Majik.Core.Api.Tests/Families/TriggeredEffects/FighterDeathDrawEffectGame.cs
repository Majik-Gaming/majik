using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class FighterDeathDrawEffectGame : TriggeredEffectGame
{
    internal override string Id => "fighter-death-draw";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", TargetedFightInstructionGame.FightAndWatch);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == Example.Trigger && effect == Example.Effect
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        TargetedFightInstructionGame.PlaceFighters(game, you, optional: true, lethal: true);

    internal override bool ChangesUnnamed(Permanent permanent) =>
        permanent.Name is "Fixture First Fighter" or "Fixture Second Fighter";

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        for (var seat = 0; seat < game.Players.Count; seat++)
        {
            var draws = game.Players[seat] == you ? 2 * firings : 0;
            Assert.Equal(was[seat].Life, now[seat].Life);
            Assert.Equal(was[seat].Hand.Count + draws, now[seat].Hand.Count);
            Assert.Equal(was[seat].Library - draws, now[seat].Library);
        }
        Assert.Equal(firings == 0,
            game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>().Any(ChangesUnnamed));
    }
}
