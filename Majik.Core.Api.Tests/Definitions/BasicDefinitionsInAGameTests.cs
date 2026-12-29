using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed class BasicDefinitionsInAGameTests
{
    public static TheoryData<string, string, int> Basics()
    {
        var rows = new TheoryData<string, string, int>();
        foreach (var (name, mana) in new[] { ("Plains", "W"), ("Island", "U"), ("Swamp", "B"),
            ("Mountain", "R"), ("Forest", "G"), ("Wastes", "C") })
        foreach (var seats in new[] { 2, 4 })
            rows.Add(name, mana, seats);
        return rows;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Basics))]
    public async Task ANamedBasicHasOneCanonicalDefinitionAndTapsForItsMana(string name, string mana, int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var direct = (Permanent)NamedCardFactory.Create(name, game.Alice);
        var withEffects = (Permanent)NamedCardFactory.Create(name, game.Alice, game.Services.Effects);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var withContext = (Permanent)NamedCardFactory.TryCreate(name, new CardBuildContext(game.Alice, row, game.Services))!;
        var land = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);

        foreach (var built in new[] { direct, withEffects, withContext, land })
        {
            built.Owner.Should().BeSameAs(game.Alice);
            built.Controller.Should().BeSameAs(game.Alice);
            built.HasSupertype(CardSupertype.Basic).Should().BeTrue();
            built.Subtypes.Should().Equal(name == "Wastes" ? [] : [Enum.Parse<CardSubtype>(name)]);
            built.Abilities.OfType<IManaAbility>().Should().ContainSingle()
                .Which.ManaGenerated.Should().Be(ManaCost.Parse(mana));
            built.PrintedBuild.Should().BeOfType<CardDefinition>();
        }
        GeneratedCardInventory.Entries.Should().ContainSingle(entry => entry.Name == name);

        game.SetTurn(game.Alice);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
        var ability = EffectiveManaAbilities.For(land, game.Services.Effects).Should().ContainSingle().Which;
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();
        ManaCost.FromPool(game.Alice.ManaPool.Counts).Should().Be(ManaCost.Parse(mana));
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeFalse();

        land.ChangeController(game.Bob);
        land.Untap();
        game.SetTurn(game.Bob);
        (await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();
        ManaCost.FromPool(game.Bob.ManaPool.Counts).Should().Be(ManaCost.Parse(mana));
        land.Owner.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public void ReversibleBasicsUseTheirCanonicalDefinitionInLibrary()
    {
        var repo = EmbeddedCardRepository.Shared;
        var names = Basics().Select(row => (string)row[0]).Where(name => name != "Wastes").Distinct().ToArray();
        using var game = new TestGame(alice: new(Deck: names.Select(name => $"{name} // {name}").ToArray()));
        var cards = game.Alice.Zones.Library.GetCards();

        cards.Select(card => card.Name).Should().Equal(names);
        foreach (var card in cards)
        {
            repo.GetByName($"{card.Name} // {card.Name}")!.CanonicalRow.Should().BeSameAs(repo.GetByName(card.Name));
            ((Card)card).Definition!.Name.Should().Be(card.Name);
            card.Abilities.OfType<IManaAbility>().Should().ContainSingle();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SettingAndAddingLandTypesChangesManaAndLeavesCopiedPrintAlone(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var urborg = await game.EnterAsync(game.Bob, "Urborg, Tomb of Yawgmoth");
        ManaOf(forest).Should().BeEquivalentTo(new[] { ManaCost.Parse("G"), ManaCost.Parse("B") });
        game.Leave(urborg, ZoneType.Exile);

        // CR 305.7, 707.2: the Aura changes this land, and the token gets the original land type.
        game.AddMana(game.Alice, "U");
        var aura = game.Place(game.Alice, "Sea's Claim", ZoneType.Hand);
        (await game.CastAsync(game.Alice, aura, forest)).Should().BeTrue();
        await game.ResolveAsync();
        ManaOf(forest).Should().Equal(ManaCost.Parse("U"));
        forest.Tap();
        var copy = TokenFactory.CreateCopies(forest, game.Bob).Should().ContainSingle().Which;

        copy.Controller.Should().BeSameAs(game.Bob);
        copy.IsTapped.Should().BeFalse();
        ManaOf(copy).Should().Equal(ManaCost.Parse("G"));
        game.SetTurn(game.Bob);
        var ability = EffectiveManaAbilities.For(copy, game.Services.Effects).Single();
        (await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(copy, ability))).Should().BeTrue();
        game.Bob.ManaPool.Green.Should().Be(1);
        game.Leave(copy, ZoneType.Exile);
        ManaOf(forest).Should().Equal(ManaCost.Parse("U"));
        game.Leave(aura, ZoneType.Graveyard);
        ManaOf(forest).Should().Equal(ManaCost.Parse("G"));

        IEnumerable<ManaCost> ManaOf(Permanent source) =>
            EffectiveManaAbilities.For(source, game.Services.Effects).Select(a => a.ManaGenerated);
    }
}
