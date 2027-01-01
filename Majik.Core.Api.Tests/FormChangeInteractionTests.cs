using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class FormChangeInteractionTests
{
    // CR 205.1a, 208.3
    [Fact]
    public async Task RevertingRemovesEvenTheTypesAndSubtypesGainedAfterWaking()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, "Opal Acrolith");
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "1G");
        Assert.True(await game.CastAsync(game.Bob, game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand)));
        await game.ResolveAsync();
        game.Services.Effects.Register(TypeEffects.AddType(card, CardType.Kindred));
        game.Services.Effects.Register(TypeEffects.AddType(card, CardType.Artifact));
        game.Services.Effects.Register(TypeEffects.AddSubtype(card, CardSubtype.Treasure));
        Assert.Contains(CardSubtype.Treasure, CurrentCharacteristics.Subtypes(card));
        Assert.True(await game.ActivateAsync(game.Alice, card.Abilities.OfType<IActivatedAbility>().Single()));
        await game.ResolveAsync();
        Assert.Equal([CardType.Enchantment], CurrentCharacteristics.Types(card));
        Assert.Empty(CurrentCharacteristics.Subtypes(card));
        Assert.Null(StateSnapshotter.SnapshotCard(card).Power);
    }

    // CR 603.8
    [Fact]
    public async Task LowLifeTriggersOnlyOnceUntilCounteredThenImmediatelyAgain()
    {
        using var game = new TestGame(new(), new(7), new(), dave: new());
        var card = (Permanent)game.Place(game.Alice, "Lurking Jackals");
        game.SetTurn(game.Bob);
        game.Services.Triggers.EvaluateStateChangeTriggers();
        game.Services.Triggers.EvaluateStateChangeTriggers();
        var original = Assert.Single(game.Services.Triggers.QueuedSince(0));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Triggers.EvaluateStateChangeTriggers();
        Assert.Empty(game.Services.Triggers.QueuedSince(0));
        game.AddMana(game.Bob, "U");
        Assert.True(await game.CastAsync(game.Bob, game.Place(game.Bob, "Stifle", ZoneType.Hand), original));
        await game.ResolveAsync();
        Assert.True(card.IsEffectivelyCreature());
    }

    // CR 603.8
    [Fact]
    public async Task AnEmptyHandDuringResolutionIsEnough()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(seat, seat);
        foreach (var p in game.Players) game.Place(p, "Forest", ZoneType.Hand);
        var card = (Permanent)game.Place(game.Alice, "Veiled Crocodile");
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "1R");
        Assert.True(await game.CastAsync(game.Bob, game.Place(game.Bob, "Dangerous Wager", ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.Equal(2, game.Bob.Zones.Hand.Count);
        Assert.True(card.IsEffectivelyCreature());
    }

    [Theory]
    [InlineData("Veiled Serpent", "Island")]
    [InlineData("Veiled Apparition", "upkeep")]
    public async Task TheSnapshotShowsTheGrantedWordsAndAbilityLossRemovesTheRestriction(string name, string words)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "G");
        Assert.True(await game.CastAsync(game.Bob, game.Place(game.Bob, "Fog", ZoneType.Hand)));
        await game.ResolveAsync();
        game.SetTurn(game.Alice, turn: 2);
        var dto = StateSnapshotter.SnapshotCard(card);
        if (name == "Veiled Serpent")
            Assert.DoesNotContain(card, CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects));
        game.Services.Effects.Register(AbilityEffects.LoseAll(card));
        Assert.Contains(card, CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects));
        Assert.Contains(words, string.Join("|", dto.Abilities.Select(a => a.Text ?? a.Description)));
    }

    // CR 800.4a, 603.8. The departed seat no longer counts as a player with an empty hand.
    [Fact]
    public async Task OnlyRemainingPlayersCanWakeTheCrocodile()
    {
        using var game = new TestGame(new(), new(), new(), dave: new());
        game.Bob.HasLost = true;
        foreach (var player in game.Players.Where(player => player != game.Bob))
            game.Place(player, "Wastes", ZoneType.Hand);
        var card = (Permanent)game.Place(game.Alice, "Veiled Crocodile");
        var last = game.Players.Last();
        game.SetTurn(last);
        await game.ResolveAsync();
        Assert.False(card.IsEffectivelyCreature());
        Assert.True(await game.ActAsync(last, new PriorityAction.PlayLand(Assert.Single(last.Zones.Hand.CardsView))));
        await game.ResolveAsync();
        Assert.True(card.IsEffectivelyCreature());
    }
}
