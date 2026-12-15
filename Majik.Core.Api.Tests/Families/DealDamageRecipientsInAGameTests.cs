using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6121 — what the one typed damage effect does to each recipient "any target" offers (CR 115.4, 120.3), in real games:
/// a player loses life (a), a planeswalker loses loyalty (c), a creature has the damage marked (e), a battle loses
/// defense (h), and a creature that is also a planeswalker takes both, as one event whatever replaces it (CR 120.3c,
/// 120.3e). The spell is a built instant, so no pool card is admitted by it.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DealDamageRecipientsInAGameTests
{
    private const string Name = "Test Bolt";
    private const string Walker = "Karn, the Great Creator";
    private const string Siege = "Invasion of Gobakhan // Lightshield Array";

    private static async Task<Card> Cast(TestGame game, Player caster, int amount, object target)
    {
        var definition = CardDefinition.Instant(Name, "{2}{R}")
            .WithSpell(new SpellDef(Seq.Of(TargetSpec.AnyTarget()),
                new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)))).Build();
        var card = game.Place(caster, (Card)DefinitionBuild.Build(definition, caster), ZoneType.Hand);
        game.AddMana(caster, "{2}{R}");
        (await game.CastAsync(caster, card, target)).Should().BeTrue($"{Name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        return card;
    }

    [Fact]
    public async Task APlayer_LosesThatMuchLife_AndNothingElseIsDamaged()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), bob: new(Deck: ["Island"]), carol: new(Deck: ["Island"]));
        var bystander = (Permanent)game.Place(game.Carol, "Wall of Stone");
        var walker = (Planeswalker)game.Place(game.Carol, Walker);
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 3, game.Bob);
        await game.ResolveAsync();

        hits.Should().ContainSingle().Which.TargetPlayer.Should().BeSameAs(game.Bob);
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal).Should().Be((20, 17, 20), "CR 120.3a");
        (bystander.MarkedDamage, walker.Loyalty).Should().Be((0, 5));
    }

    [Fact]
    public async Task APlaneswalker_LosesThatMuchLoyalty_AndItsControllerLosesNoLife()
    {
        using var game = new TestGame();
        var walker = (Planeswalker)game.Place(game.Bob, Walker);
        var before = walker.Loyalty;
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 3, walker);
        await game.ResolveAsync();

        hits.Should().ContainSingle().Which.TargetCard.Should().BeSameAs(walker);
        walker.Loyalty.Should().Be(before - 3, "CR 120.3c");
        walker.MarkedDamage.Should().Be(0, "a planeswalker that is no creature has no damage marked");
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task ABattle_LosesThatMuchDefense_AndNothingIsMarkedOnIt()
    {
        using var game = new TestGame();
        var battle = (Permanent)game.Place(game.Bob, Siege);
        var before = battle.Counters.Count(CounterType.Defense);
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 2, battle);
        await game.ResolveAsync();

        hits.Should().ContainSingle().Which.TargetCard.Should().BeSameAs(battle);
        battle.Counters.Count(CounterType.Defense).Should().Be(before - 2, "CR 120.3h");
        battle.MarkedDamage.Should().Be(0);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task ACreatureThatIsAlsoAPlaneswalker_LosesLoyaltyAndIsMarked_InOneEvent()
    {
        using var game = new TestGame();
        // A creature (with hexproof, so its controller aims at it) on its controller's turn while it has a loyalty counter.
        var kaito = (Planeswalker)game.Place(game.Alice, "Kaito, Bane of Nightmares");
        kaito.IsEffectivelyCreature().Should().BeTrue();
        var before = kaito.Loyalty;
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 3, kaito);
        await game.ResolveAsync();

        hits.Should().ContainSingle("one damage event for the one permanent (CR 120.3)").Which.Amount.Should().Be(3);
        (kaito.Loyalty, kaito.MarkedDamage).Should().Be((before - 3, 3), "both results (CR 120.3c, 120.3e)");
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task APreventionOfDamageToPlaneswalkers_StopsBothResultsOfACreaturePlaneswalker()
    {
        using var game = new TestGame();
        var kaito = (Planeswalker)game.Place(game.Alice, "Kaito, Bane of Nightmares");
        var before = kaito.Loyalty;
        var asked = new List<DamageIntent>();
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (i, _) => { asked.Add(i); return i.TargetPlaneswalker is not null; }, (_, _) => null, tag: "prevent to planeswalkers"));
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 3, kaito);
        await game.ResolveAsync();

        asked.Should().ContainSingle("one intent for the permanent");
        hits.Should().BeEmpty();
        (kaito.Loyalty, kaito.MarkedDamage).Should().Be((before, 0), "all of it is prevented, the loyalty as the marks (CR 615.1)");
    }

    [Fact]
    public async Task APreventionOfDamageToCreatures_StopsBothResultsOfACreaturePlaneswalkerToo()
    {
        using var game = new TestGame();
        var kaito = (Planeswalker)game.Place(game.Alice, "Kaito, Bane of Nightmares");
        var before = kaito.Loyalty;
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (i, _) => i.TargetCreature is not null, (_, _) => null, tag: "prevent to creatures"));

        await Cast(game, game.Alice, 3, kaito);
        await game.ResolveAsync();

        (kaito.Loyalty, kaito.MarkedDamage).Should().Be((before, 0));
    }
}
