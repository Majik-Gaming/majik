using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>CR 607.5a. Acquiring a second copy of the same linked abilities does not repeat the
/// entry choice or give those abilities the original answer. Uncovering the original restores it.</summary>
[OwnCardRows("Tests the lifetime of choices across copy effects, including a cost, a mana restriction and a sacrificed source.")]
public sealed class CopiedEntryChoiceTests
{
    [Theory]
    [InlineData("Cloud Key", "Sol Ring")]
    [InlineData("Cavern of Souls", "Grizzly Bears")]
    public async Task ANewCopyCannotUseTheOldChoiceToPay(string name, string spell)
    {
        using var game = new TestGame();
        var player = game.Alice;
        game.Script(player).QueueChoice(options =>
            [name == "Cloud Key" ? CardType.Artifact : options.Single(option => option.ToString() == "Bear")]);
        var source = (Permanent)await game.EnterAsync(player, name);
        var donor = (Permanent)game.Place(game.Bob, name);
        var card = game.Place(player, spell, ZoneType.Hand);
        game.SetTurn(player);
        if (name == "Cavern of Souls") game.AddMana(player, "1");
        using var scope = game.Game.EnterScope();
        bool Offered() => PriorityLegalActions.Build(game.Context(player), game.Services.Effects)
            .CastableCardIds.Contains(card.InstanceId);

        Assert.True(Offered());
        var copy = CopyEffects.RegisterCopy(game.Services.Effects, source, donor);
        Assert.False(Offered());
        game.Services.Effects.Unregister(copy);
        Assert.True(Offered());
        Assert.True(await game.CastAsync(player, card));
    }

    [Theory]
    [InlineData("Plague Engineer", 1)]
    [InlineData("Caged Sun", 3)]
    public async Task ANewCopyDoesNotApplyTheOldStaticBonus(string name, int power)
    {
        using var game = new TestGame();
        var player = game.Alice;
        var bear = (Creature)game.Place(name == "Caged Sun" ? player : game.Bob, "Grizzly Bears");
        game.Script(player).QueueChoice(options =>
            [name == "Caged Sun" ? ManaColor.Green : options.Single(option => option.ToString() == "Bear")]);
        var source = (Permanent)await game.EnterAsync(player, name);
        var donor = (Permanent)game.Place(game.Bob, name);
        using var scope = game.Game.EnterScope();

        Assert.Equal(power, bear.GetEffectivePower());
        var copy = CopyEffects.RegisterCopy(game.Services.Effects, source, donor);
        Assert.Equal(2, bear.GetEffectivePower());
        game.Services.Effects.Unregister(copy);
        Assert.Equal(power, bear.GetEffectivePower());
    }

    [Fact]
    public async Task SacrificingACopyDoesNotProtectTheCreatureChosenByTheOriginal()
    {
        using var game = new TestGame();
        var player = game.Alice;
        var bear = (Creature)game.Place(player, "Grizzly Bears");
        game.Script(player).QueueChoice(_ => [bear]);
        var source = (Permanent)await game.EnterAsync(player, "Dauntless Bodyguard");
        var donor = (Permanent)game.Place(game.Bob, "Dauntless Bodyguard");
        game.SetTurn(player);
        using var scope = game.Game.EnterScope();
        CopyEffects.RegisterCopy(game.Services.Effects, source, donor);

        var ability = Assert.Single(source.EffectiveAbilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(player, ability));
        await game.ResolveAsync();
        Assert.False(bear.HasEffectiveKeyword("Indestructible"));
    }
}
