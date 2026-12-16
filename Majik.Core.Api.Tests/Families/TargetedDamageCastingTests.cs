using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// What casting the fixed creature-damage spell asks of a seat, through the facade and the unmodified card route (#6121): ward
/// on its target, a cast that is not offered with no creature to aim at, and backing out of the target choice. Bathe in Dragonfire
/// is the card; its definition is the generated one the family writes, so these are the spell frame's casting rules, not a card's.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TargetedDamageCastingTests
{
    private static string[] Mountains(int count) => Enumerable.Repeat("Mountain", count).ToArray();

    private static bool Has(PromptDto prompt, string kind) => prompt.ExpectedKinds.Contains(kind);

    /// <summary>CR 702.21a: ward {2} on the creature triggers as the spell becomes its target, and the spell is countered unless the
    /// controller pays. Three Mountains pay for Bathe in Dragonfire and leave none; five leave the two the ward asks for.</summary>
    [Theory]
    [InlineData(3, false)]
    [InlineData(5, true)]
    public async Task WardOnTheTarget_CountersTheSpellUnlessItsCostIsPaid(int mountains, bool paid)
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Bathe in Dragonfire"], Battlefield: Mountains(mountains)),
            new Seat(Battlefield: ["Tolarian Terror"]));
        using var facade = t.Facade;
        var spell = t.In(t.Alice, ZoneType.Hand, "Bathe in Dragonfire");
        var terror = t.In(t.Bob, ZoneType.Battlefield, "Tolarian Terror");
        var hits = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
        t.PreferTargets.Add(terror.InstanceId);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(spell)));

        t.Problems.Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard, "it was countered or it resolved: either way it left the stack for its owner's graveyard");
        if (paid)
        {
            var hit = hits.Should().ContainSingle().Subject;
            (hit.SourceCard, hit.TargetCard, hit.Amount).Should().Be((spell, terror, 4));
        }
        else
        {
            hits.Should().BeEmpty("the ward cost was not paid, so the spell was countered (CR 702.21a)");
        }
    }

    /// <summary>CR 601.2c: a spell that needs a target cannot be cast with no legal one. Nothing is paid and nothing is cast.</summary>
    [Fact]
    public async Task WithNoCreatureToAimAt_TheSpellIsNotCast_AndNothingIsPaid()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Bathe in Dragonfire"], Battlefield: Mountains(3)), new Seat());
        using var facade = t.Facade;
        var spell = t.In(t.Alice, ZoneType.Hand, "Bathe in Dragonfire");
        var hits = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(hits.Add);

        await t.RunAsync(t.InMain(() => LiveTable.Cast(spell)));

        spell.Zone.Should().Be(ZoneType.Hand);
        facade.LiveStack.GetAll().Should().BeEmpty();
        t.Alice.Zones.Battlefield.GetCards().Cast<Permanent>().Should().OnlyContain(land => !land.IsTapped);
        hits.Should().BeEmpty();
    }

    [Theory]
    [InlineData("battle")]
    [InlineData("spell")]
    [InlineData("land")]
    [ExpectsRefusedAnswer(typeof(ChooseTargets))]
    public async Task ATargetThatIsNotACreatureIsRefusedBeforePayment(string kind)
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, kind == "spell" ? "Bombard" : "Bathe in Dragonfire", ZoneType.Hand);
        var wall = game.Place(game.Bob, "Wall of Stone");
        object illegal;
        if (kind == "spell")
        {
            // Use an instant so it can be offered while the other spell waits.
            var waiting = game.Place(game.Bob, "Bombard", ZoneType.Hand);
            game.AddMana(game.Bob, "{2}{R}");
            (await game.CastAsync(game.Bob, waiting, wall)).Should().BeTrue();
            illegal = game.Services.Stack.Top!;
        }
        else
            illegal = game.Place(game.Bob, kind == "battle" ? "Invasion of Gobakhan // Lightshield Array" : "Mountain");

        game.AddMana(game.Alice, "{2}{R}");
        var depth = game.Services.Stack.Count;
        SpellLines.WasRefused(game, spell, await game.CastAsync(game.Alice, spell, illegal),
            "the announced object is not a creature permanent (CR 115.1a, 601.2c)");
        game.Alice.ManaPool.Total.Should().Be(3);
        game.Services.Stack.Count.Should().Be(depth);
    }

    /// <summary>CR 601.2, 732.1: backing out at the target choice puts the card back in hand, spends no mana and deals no damage;
    /// the creature is untouched and the spell can be cast again afterwards.</summary>
    [Fact]
    public async Task BackingOutAtTheTargetChoice_RestoresTheHand_AndTheSpellCanBeCastAgain()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Bathe in Dragonfire"], Battlefield: Mountains(3)),
            new Seat(Battlefield: ["Wall of Stone"]));
        using var facade = t.Facade;
        var spell = t.In(t.Alice, ZoneType.Hand, "Bathe in Dragonfire");
        var wall = t.In(t.Bob, ZoneType.Battlefield, "Wall of Stone");
        var hits = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
        t.PreferTargets.Add(wall.InstanceId);
        var cancelled = 0;
        t.CancelAt = p => Has(p, nameof(ChooseTargetsCommand)) && cancelled++ == 0;

        await t.RunAsync(t.InMain(() => LiveTable.Cast(spell), () => LiveTable.Cast(spell)));

        t.Problems.Should().BeEmpty();
        t.Prompts.Should().Contain(p => Has(p, nameof(ChooseTargetsCommand)) && Has(p, nameof(CancelCastCommand)));
        cancelled.Should().BeGreaterThan(0, "the first target prompt was backed out of");
        var hit = hits.Should().ContainSingle("only the second cast resolved").Subject;
        (hit.SourceCard, hit.TargetCard, hit.Amount).Should().Be((spell, wall, 4));
        spell.Zone.Should().Be(ZoneType.Graveyard);
        t.Alice.Zones.Battlefield.GetCards().Cast<Permanent>().Count(land => land.IsTapped).Should().Be(3,
            "the first attempt's payment was rolled back, so the second paid the three once");
    }
}
