using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6121 step 2 — the one typed damage effect (<see cref="EffectDef.DealDamage"/>) as the spell ability of a built
/// instant that names a creature (CR 115.1, 120, 608.2b-c): "Test Bolt deals N damage to target creature." No pool card
/// is admitted by it yet; the cast, the target, the damage and the replacement step are the engine's, in real games.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DealDamageSpellInAGameTests
{
    private const string Name = "Test Bolt";

    private static SpellDef Spell(int amount) =>
        new(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)));

    private static Card InHandWithItsMana(TestGame game, Player owner, int amount)
    {
        var definition = CardDefinition.Instant(Name, "{2}{R}").WithSpell(Spell(amount)).Build();
        var card = game.Place(owner, (Card)DefinitionBuild.Build(definition, owner), ZoneType.Hand);
        game.AddMana(owner, "{2}{R}");
        return card;
    }

    private static async Task<Card> Cast(TestGame game, Player caster, int amount, object target)
    {
        var card = InHandWithItsMana(game, caster, amount);
        (await game.CastAsync(caster, card, target)).Should().BeTrue($"{Name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        return card;
    }

    [Fact]
    public async Task FourDamage_IsDealtOnceByTheSpell_ToTheCreatureOnly_AndAWallSurvivesWhereBearsDie()
    {
        foreach (var (victim, dies) in new[] { ("Wall of Stone", false), ("Grizzly Bears", true) })
        {
            using var game = new TestGame();
            var creature = (Permanent)game.Place(game.Bob, victim);
            var hits = game.Record<DamageDealtEvent>();

            var spell = await Cast(game, game.Alice, 4, creature);
            hits.Should().BeEmpty("nothing is dealt as the spell is cast");
            await game.ResolveAsync();

            var hit = hits.Should().ContainSingle(victim).Subject;
            (hit.SourceCard, hit.TargetCard, hit.Amount).Should().Be((spell, creature, 4));
            hit.DamageType.Should().Be(DamageType.Spell);
            creature.Zone.Should().Be(dies ? ZoneType.Graveyard : ZoneType.Battlefield);
            if (!dies) creature.MarkedDamage.Should().Be(4);
            spell.Zone.Should().Be(ZoneType.Graveyard);
            (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20, 20));
        }
    }

    [Fact]
    [ExpectsContainedFault] // the engine refuses the answer that names a player
    public async Task AnyCreatureIsOffered_OwnOrOpposingOrAnimated_AndNoPlayerIsAccepted()
    {
        using var game = new TestGame();
        var own = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Bob, "Grizzly Bears");
        var card = InHandWithItsMana(game, game.Alice, 4);
        var candidates = TargetEvaluator.Candidates(TargetSpec.CreaturePermanent, game.Context(game.Alice),
            new TargetChooser(game.Alice, card));

        candidates.Should().BeEquivalentTo([own, theirs], "creatures of any seat, no player (CR 115.4 is not this phrase)");

        (await game.CastAsync(game.Alice, card, game.Bob)).Should().BeFalse("a player is not a creature");
        card.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task TheOnlyTarget_LeavingAndReturningInResponse_IsANewObject_AndTheSpellDoesNotResolve()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var hits = game.Record<DamageDealtEvent>();
        var spell = await Cast(game, game.Alice, 4, bears);

        game.Leave(bears, ZoneType.Hand);
        game.Enter(game.Bob, bears);
        await game.ResolveAsync();

        hits.Should().BeEmpty("the creature that came back is not the one that was chosen (CR 400.7, 608.2b)");
        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.MarkedDamage.Should().Be(0);
        spell.Zone.Should().Be(ZoneType.Graveyard, "the spell is removed from the stack without resolving (CR 608.2b)");
    }

    [Fact]
    public async Task ThreeSeats_AHitOnOneOpponentsCreature_DamagesNothingElse()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), bob: new(Deck: ["Island"]), carol: new(Deck: ["Island"]));
        var bystander = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var target = (Permanent)game.Place(game.Carol, "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 4, target);
        await game.ResolveAsync();

        hits.Select(h => h.TargetCard).Should().Equal(target);
        (target.MarkedDamage, bystander.MarkedDamage).Should().Be((4, 0));
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal).Should().Be((20, 20, 20));
    }

    [Theory]
    [InlineData(0, 2)] // the shield first: 3 -> 1 -> 2
    [InlineData(1, 3)] // the doubler first: 3 -> 6 -> 3
    public async Task TwoReplacements_AreOrderedByTheCreaturesController_AndTheDamageIsDealtOnceAfterTheAnswer(int pick, int marked)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Furnace of Rath");
        game.Place(game.Bob, "Gisela, Blade of Goldnight");
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        game.Script(game.Bob).QueueReplacementOrder(pick);
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 3, wall);
        await game.ResolveAsync();

        game.Script(game.Bob).ReplacementOrdersAsked.Should().ContainSingle("the affected player is asked once (CR 616.1)");
        game.Script(game.Alice).ReplacementOrdersAsked.Should().BeEmpty();
        hits.Should().ContainSingle().Which.Amount.Should().Be(marked);
        wall.MarkedDamage.Should().Be(marked);
    }

    [Fact]
    public async Task ACopyUnderAnotherController_IsDamageFromItsOwnController_AndTheOriginalFromItsCaster()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), bob: new(Deck: ["Island"]), carol: new(Deck: ["Island"]));
        var first = (Permanent)game.Place(game.Carol, "Wall of Stone");
        var seen = new List<(int Amount, Player? Controller)>();
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (_, _) => true, (intent, _) => { seen.Add((intent.Amount, intent.SourceInfo?.Controller)); return intent; }, tag: "recorder"));

        var original = await Cast(game, game.Alice, 4, first);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        await game.ResolveAsync();

        seen.Should().Equal([(4, game.Bob), (4, game.Alice)], "the copy resolves first and is Bob's (CR 707.10), then the original is Alice's");
        first.Zone.Should().Be(ZoneType.Graveyard, "4 and 4 are lethal to an 0/8 (CR 704.5g)");
        original.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ShieldedRecipient_TakesNothing_AndNoEventIsPublished()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>((_, _) => true, (_, _) => null, tag: "prevent all"));
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, game.Alice, 4, bears);
        await game.ResolveAsync();

        hits.Should().BeEmpty();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.MarkedDamage.Should().Be(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task ZeroOrLessIsNoDamageAtAll(int amount)
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var hits = game.Record<DamageDealtEvent>();
        var definition = CardDefinition.Instant(Name, "{2}{R}")
            .WithSpell(new SpellDef(Seq.Of(TargetSpec.CreaturePermanent),
                new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)))).Build();
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{R}");

        (await game.CastAsync(game.Alice, card, bears)).Should().BeTrue();
        await game.ResolveAsync();

        hits.Should().BeEmpty();
        bears.MarkedDamage.Should().Be(0);
    }

    [Fact]
    public void TheRecord_RefusesASourceJoinedToItsTarget_ReadsTheBotAsBurn_AndComparesByValue()
    {
        var plain = new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(4));

        plain.Intent.Should().Be(BotIntent.Burn);
        plain.Should().Be(new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(4)));
        plain.Should().NotBe(new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(5)));
        plain.Should().NotBe(new EffectDef.DealDamage(new Affected.Target(1), new QuantityDef.Fixed(4)));
        ((Action)(() => new EffectDef.DealDamage(new Affected.Target(0, JoinedSource: new Affected.ThisObject()), new QuantityDef.Fixed(4))))
            .Should().Throw<ArgumentException>();
    }
}
