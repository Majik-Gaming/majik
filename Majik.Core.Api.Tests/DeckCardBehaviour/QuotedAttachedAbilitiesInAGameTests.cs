using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.DeckCardBehaviour.BuildContextAurasInAGameTests;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// An Equipment or Aura whose printed line gives the attached permanent a quoted ability (CR 301.5, 303.4, 611.3a,
/// 613.1f). The ability's "this creature" is the permanent that has it and its "you" is that permanent's controller
/// (CR 109.5, 201.5).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class QuotedAttachedAbilitiesInAGameTests
{
    private const string Kaldra = "Kaldra Compleat";

    private const string Twin = "Splinter Twin";

    private static TestGame Table(int seats, string card = Kaldra) =>
        new(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null,
            definitions: new Dictionary<string, CardDefinition> { [card] = Printed(card) });

    private static CardDefinition Printed(string name)
    {
        var result = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
        return result.Card?.Definition ?? throw new InvalidOperationException(string.Join("; ", result.Refusals));
    }

    private static Permanent Germ(TestGame game)
    {
        var germ = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
        germ.HasSummoningSickness = false;
        return germ;
    }

    private static async Task<(Permanent Kaldra, Permanent Germ)> EnterKaldra(TestGame game)
    {
        var card = (Permanent)await game.EnterAsync(game.Alice, Kaldra);
        await game.ResolveAsync();
        return (card, Germ(game));
    }

    private static async Task Attack(TestGame game, Permanent attacker, params Permanent[] blockers)
    {
        game.Script(game.Alice).QueueAttackers(_ => new CombatPlan([new AttackerDeclaration((Creature)attacker, game.Bob)]));
        if (blockers.Length > 0)
            game.Script(game.Bob).QueueBlockers(new BlockPlan(
                [.. blockers.Select(b => new BlockerDeclaration((Creature)b, (Creature)attacker))]));
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KaldraCompleat_ExilesTheCreatureItDamaged(int seats)
    {
        using var game = Table(seats);
        var (_, germ) = await EnterKaldra(game);
        var dreadmaw = On(game, game.Bob, "Colossal Dreadmaw");

        await Attack(game, germ, dreadmaw);

        dreadmaw.Zone.Should().Be(ZoneType.Exile, "5 damage does not destroy a 6/6, and the trigger exiles it");
        germ.Zone.Should().Be(ZoneType.Battlefield, "first strike killed nothing before the trigger took the blocker");
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task KaldraCompleat_ExilesAnIndestructibleCreature()
    {
        using var game = Table(2);
        var (_, germ) = await EnterKaldra(game);
        var colossus = On(game, game.Bob, "Darksteel Colossus");

        await Attack(game, germ, colossus);

        colossus.Zone.Should().Be(ZoneType.Exile, "indestructible does not stop exile (CR 702.12b)");
    }

    [Fact]
    public async Task KaldraCompleat_TwoCreaturesDamagedAtOnce_BothAreExiled()
    {
        using var game = Table(2);
        var (_, germ) = await EnterKaldra(game);
        var first = On(game, game.Bob, "Wall of Omens");
        var second = On(game, game.Bob, "Wall of Omens");
        game.Script(game.Alice).QueueCombatDamage(2, 3, 0);

        await Attack(game, germ, first, second);

        (first.Zone, second.Zone).Should().Be((ZoneType.Exile, ZoneType.Exile));
    }

    [Fact]
    public async Task KaldraCompleat_ACreatureThatDiedOfTheDamage_StaysInTheGraveyard()
    {
        using var game = Table(2);
        var (_, germ) = await EnterKaldra(game);
        var bears = On(game, game.Bob, "Grizzly Bears");

        await Attack(game, germ, bears);

        bears.Zone.Should().Be(ZoneType.Graveyard, "the card there is a new object (CR 400.7)");
    }

    [Fact]
    public async Task KaldraCompleat_TheKeywordsAndTheTriggerAreTheEquippedCreaturesAndEndWithIt()
    {
        using var game = Table(2);
        var (card, germ) = await EnterKaldra(game);
        var bears = On(game, game.Alice, "Grizzly Bears");

        (bears.HasEffectiveKeyword("First strike"), bears.HasEffectiveKeyword("Trample"),
            bears.HasEffectiveKeyword("Haste"), bears.HasEffectiveKeyword("Indestructible")).Should().Be((false, false, false, false));
        bears.Abilities.OfType<ITriggeredAbility>().Should().BeEmpty();

        game.AddMana(game.Alice, "GGGGGGG");
        var equip = card.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, equip, bears)).Should().BeTrue();
        await game.ResolveAsync();

        (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((7, 7));
        (bears.HasEffectiveKeyword("First strike"), bears.HasEffectiveKeyword("Trample"),
            bears.HasEffectiveKeyword("Haste"), bears.HasEffectiveKeyword("Indestructible")).Should().Be((true, true, true, true));
        bears.Abilities.OfType<ITriggeredAbility>().Should().ContainSingle();
        germ.Abilities.OfType<ITriggeredAbility>().Should().BeEmpty("the Germ no longer has the Equipment");
        germ.Zone.Should().NotBe(ZoneType.Battlefield, "a 0/0 Germ dies (CR 704.5f)");

        game.Leave(card, ZoneType.Graveyard);
        game.CheckStateBasedActions();

        bears.Abilities.OfType<ITriggeredAbility>().Should().BeEmpty("the grant ends with its source (CR 611.3a)");
        bears.HasEffectiveKeyword("Indestructible").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SplinterTwin_TheCreaturesControllerMakesAHasteCopyThatIsExiledAtTheNextEndStep(int seats)
    {
        using var game = Table(seats, Twin);
        var bears = On(game, game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, Twin, ZoneType.Hand);
        game.AddMana(game.Alice, "RRRR");
        (await game.CastAsync(game.Alice, aura, bears)).Should().BeTrue();
        await game.ResolveAsync();

        var ability = bears.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;
        ability.Label.Should().Be("{T}: Create a token that's a copy of this creature, except it has haste. "
            + "Exile that token at the beginning of the next end step.");
        (await game.ActivateAsync(game.Bob, ability)).Should().BeTrue("it is Bob's creature (CR 602.2)");
        await game.ResolveAsync();

        var token = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
        token.HasEffectiveKeyword("Haste").Should().BeTrue("except it has haste (CR 707.9a)");
        token.Abilities.OfType<ActivatedAbility>().Should().BeEmpty("a granted ability is not copiable (CR 707.2)");
        bears.IsTapped.Should().BeTrue("{T} is the cost");

        await game.BeginStepAsync(StepStateType.End);

        token.Zone.Should().NotBe(ZoneType.Battlefield, "the delayed trigger exiles it (CR 603.7)");
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SplinterTwin_TheAbilityOnTheStackStillCopiesWhenItsSourceOrTheAuraHasLeft(bool creatureLeaves)
    {
        using var game = Table(2, Twin);
        var bears = On(game, game.Alice, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, Twin, ZoneType.Hand);
        game.AddMana(game.Alice, "RRRR");
        (await game.CastAsync(game.Alice, aura, bears)).Should().BeTrue();
        await game.ResolveAsync();
        var ability = bears.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();

        game.Leave(creatureLeaves ? bears : aura, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
        token.Name.Should().Be("Grizzly Bears", "the source's last known values are copied (CR 608.2h, 113.7a)");
        token.HasEffectiveKeyword("Haste").Should().BeTrue();
    }
}
