using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ReturnSpellEffectGame : TriggeredEffectGame
{
    private static readonly ConditionalWeakTable<TestGame, Spell> Targets = new();

    internal override string Id => "return-spell";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", ReturnSpellInstructionGame.Instruction);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == Example.Trigger && effect == Example.Effect ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var foe = game.Players.Last(player => player != you);
        var spell = CannotBeCounteredGames.Cast(game, foe,
            game.Place(foe, "Shock", ZoneType.Hand), "R", you).GetAwaiter().GetResult();
        Targets.Add(game, spell);
        game.Script(you).QueueTargets([spell]);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        Assert.Equal(1, firings);
        Assert.True(Targets.TryGetValue(game, out var target));
        Assert.Contains(target.Card, target.Card.Owner!.Zones.Hand.GetCards());
        Assert.Equal(was.Seats.Select(seat => seat.Life), now.Seats.Select(seat => seat.Life));
    }
}
