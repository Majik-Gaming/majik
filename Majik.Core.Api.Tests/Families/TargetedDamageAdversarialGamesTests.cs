using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What can change between the cast of a fixed creature-damage spell (#6121) and its damage, on both routes that
/// resolve one of the standalone cards: a generated definition (Bathe in Dragonfire), and the damage template that the
/// three cards with a registered factory still resolve through until PR 4 of the item. Both have to answer the same
/// (CR 115.1a, 120.3e, 608.2b, 613.1d, 615, 616.1).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TargetedDamageAdversarialGamesTests
{
    public static TheoryData<string, int> Routes() => new()
    {
        { "Bathe in Dragonfire", 4 }, { "Bombard", 4 }, { "Flame Slash", 4 }, { "Scorching Shot", 5 },
    };

    [Theory]
    [MemberData(nameof(Routes))]
    public void TheCardsCoverBothRoutes(string name, int amount)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        if (name == "Bathe in Dragonfire")
        {
            card.Definition!.Faces[0].Spell!.Effect.Should().BeOfType<EffectDef.DealDamage>()
                .Which.Amount.Should().Be(new QuantityDef.Fixed(amount));
            return;
        }

        card.Definition.Should().BeNull("its factory still builds the card");
        new ScryfallCardFactory(EmbeddedCardRepository.Shared)
            .LookupSpellDefinitionWithSource(name, game.Alice, static raw => raw, game.Services.Stack, card).Source
            .Should().Be(ScryfallCardFactory.SpellDefinitionSource.Template);
    }

    private static async Task<Card> Cast(TestGame game, string name, object target)
    {
        var card = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName(name)!);
        (await game.CastAsync(game.Alice, card, target)).Should().BeTrue($"{name} is cast on a creature");
        return card;
    }

    private static Permanent AnimatedLand(TestGame game, int toughness)
    {
        var land = (Permanent)game.Place(game.Bob, "Island");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, land, CardSubtype.Shapeshifter, 2, toughness, grantsHaste: false);
        land.IsEffectivelyCreature().Should().BeTrue();
        return land;
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task AnAnimatedLand_IsACreature_AndIsDealtTheDamage(string name, int amount)
    {
        foreach (var survives in new[] { true, false })
        {
            using var game = new TestGame();
            var land = AnimatedLand(game, survives ? amount + 1 : amount);
            var hits = game.Record<DamageDealtEvent>();

            await Cast(game, name, land);
            await game.ResolveAsync();

            hits.Should().ContainSingle("a land that is also a creature is one (CR 205.1b, 613.1d)").Which.Amount.Should().Be(amount);
            land.Zone.Should().Be(survives ? ZoneType.Battlefield : ZoneType.Graveyard);
            if (survives) land.MarkedDamage.Should().Be(amount);
        }
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ATargetThatStopsBeingACreature_IsIllegal_AndTheSpellDoesNotResolve(string name, int amount)
    {
        using var game = new TestGame();
        var land = AnimatedLand(game, amount + 1);
        var hits = game.Record<DamageDealtEvent>();

        var card = await Cast(game, name, land);
        game.Services.Effects.Register(TypeEffects.NotACreature(land));
        land.IsEffectivelyCreature().Should().BeFalse();
        await game.ResolveAsync();

        hits.Should().BeEmpty("its only target is illegal (CR 608.2b)");
        land.MarkedDamage.Should().Be(0);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    public static TheoryData<string, int, string, bool> Keywords()
    {
        var data = new TheoryData<string, int, string, bool>();
        foreach (var row in Routes())
        {
            data.Add((string)row[0], (int)row[1], "protection from red", false);
            data.Add((string)row[0], (int)row[1], "protection from blue", true);
            data.Add((string)row[0], (int)row[1], "hexproof", false);
            data.Add((string)row[0], (int)row[1], "shroud", false);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Keywords))]
    public async Task AKeywordGainedInResponse_DecidesWhetherTheTargetIsStillLegal(string name, int amount, string keyword, bool legal)
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var shield = new PreventNextNDamageToCreatureShield(wall, 1);
        var hits = game.Record<DamageDealtEvent>();

        await Cast(game, name, wall);
        EffectDef.GrantKeywords.GrantTo(wall, keyword);
        if (!legal) game.Services.Replacements.Register(shield);
        await game.ResolveAsync();

        wall.MarkedDamage.Should().Be(legal ? amount : 0, $"{keyword} (CR 608.2b, 702.11b, 702.16b, 702.18a)");
        hits.Should().HaveCount(legal ? 1 : 0);
        shield.RemainingPool.Should().Be(1, "a spell that does not resolve uses no shield");
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ATargetThatChangesController_IsStillLegal(string name, int amount)
    {
        using var game = new TestGame(carol: new());
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");

        await Cast(game, name, wall);
        wall.SetController(game.Carol);
        await game.ResolveAsync();

        wall.MarkedDamage.Should().Be(amount, "the spell asks for a creature, not for whose it is (CR 608.2b)");
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task LethalDamageToAnIndestructibleCreature_IsMarked_AndDoesNotDestroyIt(string name, int amount)
    {
        using var game = new TestGame();
        var myr = (Permanent)game.Place(game.Bob, "Darksteel Myr");

        await Cast(game, name, myr);
        await game.ResolveAsync();

        (myr.Zone, myr.MarkedDamage).Should().Be((ZoneType.Battlefield, amount), "CR 702.12b, 120.3e");
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task PreventedDamage_IsNotDealt(string name, int amount)
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var shield = new PreventNextNDamageToCreatureShield(bears, amount + 2);
        game.Services.Replacements.Register(shield);
        var hits = game.Record<DamageDealtEvent>();

        var card = await Cast(game, name, bears);
        await game.ResolveAsync();

        hits.Should().BeEmpty("all of it is prevented (CR 615.1)");
        (bears.Zone, bears.MarkedDamage, shield.RemainingPool).Should().Be((ZoneType.Battlefield, 0, 2));
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task RedirectedDamage_GoesToTheNewRecipientOnly_AndItsProtectionPreventsIt(string name, int amount)
    {
        foreach (var isProtected in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            var wall = (Permanent)game.Place(game.Carol, "Wall of Stone");
            if (isProtected) EffectDef.GrantKeywords.GrantTo(wall, "protection from red");
            // No card of the pool redirects all damage yet: the replacement is registered as one would be.
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (intent, _) => ReferenceEquals(intent.TargetCreature, bears), (intent, _) => intent with { TargetCreature = wall }));
            var hits = game.Record<DamageDealtEvent>();

            await Cast(game, name, bears);
            await game.ResolveAsync();

            (bears.Zone, bears.MarkedDamage).Should().Be((ZoneType.Battlefield, 0), "CR 614.9");
            wall.MarkedDamage.Should().Be(isProtected ? 0 : amount, "protection prevents red damage it was never the target of (CR 702.16e)");
            hits.Select(hit => hit.TargetCard).Should().Equal(isProtected ? [] : [wall]);
        }
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task TheTargetsControllerOrdersPreventionAndDoubling(string name, int amount)
    {
        var marks = new List<int>();
        foreach (var pick in new[] { 0, 1 })
        {
            using var game = new TestGame();
            game.Place(game.Alice, "Furnace of Rath");
            var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
            EffectDef.GrantKeywords.GrantTo(wall, "indestructible"); // Scorching Shot's 8 is lethal to it
            game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(wall, 2));
            game.Script(game.Bob).QueueReplacementOrder(pick);

            await Cast(game, name, wall);
            await game.ResolveAsync();

            game.Script(game.Bob).ReplacementOrdersAsked.Should().ContainSingle("the affected object's controller chooses (CR 616.1)");
            game.Script(game.Alice).ReplacementOrdersAsked.Should().BeEmpty();
            marks.Add(wall.MarkedDamage);
        }
        marks.Should().BeEquivalentTo([(amount - 2) * 2, amount * 2 - 2]);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ACopyWithANewTarget_DamagesItsOwn_AndOutlivesTheOriginalsTarget(string name, int amount)
    {
        using var game = new TestGame(carol: new());
        var first = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var second = (Permanent)game.Place(game.Carol, "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();

        var card = await Cast(game, name, first);
        game.Script(game.Bob).QueueTargets([second]);
        await SpellCopier.PushCopyOfTopSpellAsync(game.Services.Stack, game.Services.Stack.Top!,
            AgentDecisions.Of(game.Script(game.Bob)), game.Context(game.Bob), game.Bob);
        game.Leave(first, ZoneType.Hand);
        await game.ResolveAsync();

        var hit = hits.Should().ContainSingle("only the copy has a legal target (CR 608.2b, 707.10c)").Subject;
        (hit.SourceCard, hit.TargetCard, hit.Amount).Should().Be((card, second, amount));
        second.MarkedDamage.Should().Be(amount);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }
}
