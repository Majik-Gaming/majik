using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Caustic Caterpillar, Seal of Cleansing, Strip Mine and Goblin Trashmaster on their generated definitions: what
/// their factories' tests showed beyond the family's per-card games (CR 602.2b, 605.1a, 608.2b, 613.4c).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("a target that left stays put and the sacrificed source stays sacrificed (CR 608.2b)")]
public sealed class ReplacedRemovalActivationCardsInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static ActivatedAbility Removal(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().Single(a => a.Definition is not null);

    // CR 608.2b, 601.2h: a target that left is not destroyed, and the sacrifice stays paid.
    [Theory]
    [InlineData("Caustic Caterpillar", "Glorious Anthem", "")]
    [InlineData("Seal of Cleansing", "Mind Stone", "")]
    [InlineData("Strip Mine", "Forest", "")]
    public async Task ATargetThatLeft_IsNotDestroyed_AndTheSourceStaysSacrificed(string name, string target, string mana)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = Put(game, game.Alice, name);
        var victim = Put(game, game.Bob, target);
        game.AddMana(game.Alice, name == "Caustic Caterpillar" ? "1G" : mana);
        (await game.ActivateAsync(game.Alice, Removal(source), victim)).Should().BeTrue();
        game.Leave(victim, ZoneType.Hand);
        await game.ResolveAsync();

        victim.Zone.Should().Be(ZoneType.Hand);
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 701.21a: the sacrifice paid as a cost is published, credited to the player who activated it.
    [Fact]
    public async Task CausticCaterpillar_PublishesTheSacrificeItPaid()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var caterpillar = Put(game, game.Alice, "Caustic Caterpillar");
        var anthem = Put(game, game.Bob, "Glorious Anthem");
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        game.AddMana(game.Alice, "1G");
        (await game.ActivateAsync(game.Alice, Removal(caterpillar), anthem)).Should().BeTrue();

        sacrificed.Should().ContainSingle().Which.Should().Match<PermanentSacrificedEvent>(e =>
            e.SacrificedCard == caterpillar && e.SacrificingPlayer == game.Alice && !e.WasToken);
    }

    // CR 601.2c, 601.2h, 608.2b: it is a land until it is sacrificed to pay, so it may be its own target; nothing else goes.
    [Fact]
    public async Task StripMine_MayTargetItself_AndThenDoesNothing()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var mine = Put(game, game.Alice, "Strip Mine");
        var forest = Put(game, game.Bob, "Forest");
        (await game.ActivateAsync(game.Alice, Removal(mine), mine)).Should().BeTrue();
        await game.ResolveAsync();

        mine.Zone.Should().Be(ZoneType.Graveyard);
        forest.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // CR 605.1a: Strip Mine still taps for colorless.
    [Fact]
    public async Task StripMine_TapsForColorless()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var mine = Put(game, game.Alice, "Strip Mine");
        var colorless = mine.Abilities.OfType<IManaAbility>().Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(mine, colorless))).Should().BeTrue();

        mine.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Colorless.Should().Be(1);
    }

    // CR 613.4c: the other Goblins of its controller get +1/+1, and only while it is there.
    [Fact]
    public void GoblinTrashmaster_GivesOtherGoblinsOfItsControllerPlusOne()
    {
        using var game = new TestGame();
        var master = Put(game, game.Alice, "Goblin Trashmaster");
        var mine = (Creature)Put(game, game.Alice, "Goblin Piker");
        var bear = (Creature)Put(game, game.Alice, "Grizzly Bears");
        var theirs = (Creature)Put(game, game.Bob, "Goblin Piker");

        ((Creature)master).GetEffectivePower().Should().Be(3);
        mine.GetEffectivePower().Should().Be(3);
        mine.GetEffectiveToughness().Should().Be(2);
        bear.GetEffectivePower().Should().Be(2);
        theirs.GetEffectivePower().Should().Be(2);
        game.Leave(master, ZoneType.Graveyard);
        mine.GetEffectivePower().Should().Be(2);
    }

    // CR 118.3, 701.21a: it is a Goblin itself, so alone it may sacrifice itself.
    [Fact]
    public async Task GoblinTrashmaster_AloneMaySacrificeItself()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var master = Put(game, game.Alice, "Goblin Trashmaster");
        var stone = Put(game, game.Bob, "Mind Stone");
        (await game.ActivateAsync(game.Alice, Removal(master), stone)).Should().BeTrue();
        await game.ResolveAsync();

        master.Zone.Should().Be(ZoneType.Graveyard);
        stone.Zone.Should().Be(ZoneType.Graveyard);
    }
}
