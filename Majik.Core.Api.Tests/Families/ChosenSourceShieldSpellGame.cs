using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ChosenSourceShieldSpellGame : BoardSpellGame
{
    internal override string Row => "chosen-source-shield";
    internal override string Words =>
        "the next time a source of your choice would deal damage to you this turn, prevent that damage";

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("to you", "to target creature", StringComparison.Ordinal),
        Words.Replace("to you", "to any target", StringComparison.Ordinal),
        Words + ". When damage is prevented this way, draw a card",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var gain = words.Contains("You gain life equal to the damage prevented", StringComparison.Ordinal);
        var returned = words.Contains("deals that much damage to that source's controller", StringComparison.Ordinal);
        var observation = new List<int>();
        var hits = casters.Select(caster =>
        {
            var opposing = game.Players.First(seat => seat != caster);
            var source = Put(game, opposing, "Hill Giant");
            game.Script(caster).QueueFromPile(source);
            return (Caster: caster, Opposing: opposing, Source: source, Other: Put(game, opposing, "Grizzly Bears"));
        }).ToArray();
        return new(() => string.Join(",", observation),
            string.Join(",", casters.SelectMany(_ => new[] { 2, 0, 3, gain ? 3 : 0, returned ? 3 : 0 })))
        {
            Then = () =>
            {
                using var scope = game.Game.EnterScope();
                foreach (var (caster, opposing, source, other) in hits)
                {
                    var before = caster.LifeTotal;
                    var opposingLife = opposing.LifeTotal;
                    observation.Add(DamageFunnel.Deal(caster, 2, other));
                    observation.Add(DamageFunnel.Deal(caster, 3, source));
                    observation.Add(DamageFunnel.Deal(caster, 3, source));
                    observation.Add(caster.LifeTotal - before + 5);
                    observation.Add(opposingLife - opposing.LifeTotal);
                }
                return Task.CompletedTask;
            },
        };
    }
}

[Trait("Category", "Guard")]
public sealed class ChosenSourceShieldSpellProofTests
{
    private const string Family = "line.spell-instruction";
    private const string Row = "chosen-source-shield";
    private static SpellRowGame Game => SpellRowGame.For(Row);

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task PreventsExactlyOneHitFromTheChosenSource() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(Majik.Core.CardText.Families.InstructionSpellFamily.FamilyName, $"{Row};{((BoardSpellGame)Game).Words}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task TheCasterUsesSomeoneElsesCard() => Game.PlayCard("Deflecting Palm", Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task TheLifeGainWorksAcrossSeats() => Game.PlayCard("Reverse Damage", Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task ACopyMakesItsOwnShield() => Game.PlayCard("Deflecting Palm", Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task ACounteredSpellCanBeCastAgain() => ((BoardSpellGame)Game).CounteredThenCastAgain("Deflecting Palm", Variant.Plain);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task TheShieldWorksWhenItsSpellIsExiled() =>
        ((BoardSpellGame)Game).Play("Deflecting Palm", Variant.Plain, 2, restInPeace: true);

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    public async Task TheAffectedPlayerPicksWhichPalmPreventsTheDamage(int seats, int answer)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var foe = game.Bob;
        var bolt = game.Place(foe, "Lightning Bolt", ZoneType.Hand);
        var first = game.Place(you, "Deflecting Palm", ZoneType.Hand);
        var second = game.Place(you, "Deflecting Palm", ZoneType.Hand);
        game.AddMana(foe, "R");
        game.AddMana(you, "RWRW");
        game.Script(you).QueueFromPile(bolt);
        game.Script(you).QueueFromPile(bolt);
        game.Script(you).QueueReplacementOrder(answer);
        var damage = game.Record<Majik.Core.Domain.DomainEvents.DamageDealtEvent>();

        Assert.True(await game.CastAsync(foe, bolt, you));
        Assert.True(await game.CastAsync(you, first));
        Assert.True(await game.CastAsync(you, second));
        await game.ResolveAsync();

        Assert.Equal(2, Assert.Single(game.Script(you).ReplacementOrdersAsked).Count);
        Assert.Same(answer == 0 ? second : first, Assert.Single(damage).SourceCard);
        Assert.Same(answer == 0 ? first : second, Assert.Single(game.Services.Replacements.Registered<DamageIntent>()
            .OfType<PreventNextDamageFromChosenSourceShield>()).Source);
        Assert.Equal((20, 17), (you.LifeTotal, foe.LifeTotal));
    }
}
