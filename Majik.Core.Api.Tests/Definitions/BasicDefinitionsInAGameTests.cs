using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed class BasicDefinitionsInAGameTests
{
    [Theory]
    [InlineData("Plains", "W")]
    [InlineData("Island", "U")]
    [InlineData("Swamp", "B")]
    [InlineData("Mountain", "R")]
    [InlineData("Forest", "G")]
    [InlineData("Wastes", "C")]
    public async Task ANamedBasicHasOneCanonicalDefinitionAndTapsForItsMana(string name, string mana)
    {
        using var game = new TestGame();
        var direct = (Permanent)NamedCardFactory.Create(name, game.Alice);
        var withEffects = (Permanent)NamedCardFactory.Create(name, game.Alice, game.Services.Effects);
        var land = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);

        foreach (var built in new[] { direct, withEffects, land })
        {
            built.Owner.Should().BeSameAs(game.Alice);
            built.Controller.Should().BeSameAs(game.Alice);
            built.HasSupertype(CardSupertype.Basic).Should().BeTrue();
            built.Abilities.OfType<IManaAbility>().Should().ContainSingle()
                .Which.ManaGenerated.Should().Be(ManaCost.Parse(mana));
        }
        GeneratedCardInventory.Entries.Should().ContainSingle(entry => entry.Name == name);

        game.SetTurn(game.Alice);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
        var ability = EffectiveManaAbilities.For(land, game.Services.Effects).Should().ContainSingle().Which;
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();
        ManaCost.FromPool(game.Alice.ManaPool.Counts).Should().Be(ManaCost.Parse(mana));
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeFalse();
        foreach (var built in new[] { direct, withEffects, land })
            built.PrintedBuild.Should().BeOfType<CardDefinition>();
    }
}
