using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class CatharCommandoTests
{
    private const string Name = CatharCommandoFactory.CardName;

    [Fact]
    public void NamedAndFactoryRoutesBuildTheSamePrintedCreature()
    {
        using var game = new TestGame();
        var named = NamedCardFactory.Create(Name, game.Alice).Should().BeOfType<Creature>().Which;
        var wrapper = CatharCommandoFactory.Create(game.Alice);
        wrapper.Definition.Should().BeSameAs(named.Definition);
        named.Name.Should().Be(Name);
        named.ManaCost.Should().Be("{1}{W}");
        named.HasType(CardType.Creature).Should().BeTrue();
        named.HasSubtype(CardSubtype.Human).Should().BeTrue();
        named.HasSubtype(CardSubtype.Soldier).Should().BeTrue();
        (named.Power, named.Toughness).Should().Be((3, 1));
        (named.Owner, named.Controller).Should().Be((game.Alice, game.Alice));
        named.Abilities.OfType<KeywordAbility>().Should().ContainSingle(keyword => keyword.Keyword == "Flash");

        var ability = Ability(named);
        var frame = ability.Definition.Should().BeOfType<ActivatedAbilityDef>().Which;
        frame.Costs.Should().Equal(new CostDef.Mana(CatharCommandoFactory.ActivationManaCost), CostDef.SacrificeSelf.ThisCreature);
        var target = ability.TargetRequests.Should().ContainSingle().Which;
        (target.MinTargets, target.MaxTargets).Should().Be((1, 1));
        target.Description.Should().Be("target artifact or enchantment");
    }

    [Theory]
    [InlineData("Lotus Petal")]
    [InlineData("Seal of Fire")]
    public async Task PaysTheSacrificeAndDestroysTheTargetOnlyOnResolution(string name)
    {
        using var game = new TestGame();
        var commando = (Creature)game.Place(game.Alice, Name);
        var target = game.Place(game.Bob, name);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.AddMana(game.Alice, "{1}");

        (await game.ActivateAsync(game.Alice, Ability(commando), target)).Should().BeTrue();

        commando.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        var sacrifice = sacrifices.Should().ContainSingle().Which;
        (sacrifice.SacrificedCard, sacrifice.SacrificingPlayer).Should().Be((commando, game.Alice));
        target.Zone.Should().Be(ZoneType.Battlefield);

        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task AnIllegalTargetDoesNotCostTheCreatureOrMana()
    {
        using var game = new TestGame();
        var commando = (Creature)game.Place(game.Alice, Name);
        game.Place(game.Bob, "Lotus Petal");
        var target = game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "{1}");

        (await game.ActivateAsync(game.Alice, Ability(commando), target)).Should().BeFalse();

        commando.Zone.Should().Be(ZoneType.Battlefield);
        target.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.ManaPool.Total.Should().Be(1);
    }

    [Fact]
    public async Task AnArtifactThatLeftDoesNotUndoThePaidSacrifice()
    {
        using var game = new TestGame();
        var commando = (Creature)game.Place(game.Alice, Name);
        var target = game.Place(game.Bob, "Lotus Petal");
        game.AddMana(game.Alice, "{1}");

        (await game.ActivateAsync(game.Alice, Ability(commando), target)).Should().BeTrue();
        game.Leave(target, ZoneType.Hand);
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Hand);
        commando.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static ActivatedAbility Ability(Permanent source) => source.Abilities.OfType<ActivatedAbility>().Single();
}
