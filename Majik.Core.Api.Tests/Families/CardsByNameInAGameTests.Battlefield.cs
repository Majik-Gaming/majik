using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CardsByNameInAGameTests
{
    [Theory]
    [Validates("Pack Mastiff", 1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePackBoostCountsControlledCreaturesWithTheCurrentName(int seats)
    {
        const string name = "Pack Mastiff";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var opponent = game.Players[^1];
        var source = (Permanent)game.Place(you, name);
        var stolen = (Permanent)game.Place(opponent, name);
        var foreign = (Permanent)game.Place(opponent, name);
        var similar = (Permanent)game.Place(you, DefinitionBuild.Build(
            CardDefinition.Creature(name + " Witness", "", 2, 2).Build(), you));
        var noncreature = (Permanent)game.Place(you, DefinitionBuild.Build(CardDefinition.Artifact(name, "").Build(), you));
        var power = source.GetEffectivePower();
        game.AddMana(you, "1R");
        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        stolen.ChangeController(you);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = Assert.Single(TokenFactory.CreateCopies(foreign, you, 1, game.Services.Zones));
        await game.ResolveAsync();

        Assert.Equal(power + 1, source.GetEffectivePower());
        Assert.Equal(power + 1, stolen.GetEffectivePower());
        Assert.True(CardNames.Has(copy, name));
        Assert.Equal(power + 1, copy.GetEffectivePower());
        Assert.Equal(power, foreign.GetEffectivePower());
        Assert.Equal(2, similar.GetEffectivePower());
        Assert.Equal(0, noncreature.GetEffectivePower());
        // CR 611.2c: who is boosted is settled as the ability resolves.
        var late = (Permanent)await game.EnterAsync(you, name);
        Assert.Equal(power, late.GetEffectivePower());
    }

    [Theory]
    [Validates("Bogbrew Witch", 1)]
    [InlineData(2, "Festering Newt")]
    [InlineData(4, "Bubbling Cauldron")]
    public async Task WitchOffersBothExactNamesAndPutsTheChoiceInTapped(int seats, string selected)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Bogbrew Witch");
        source.ClearSummoningSickness();
        var newt = game.Place(you, DefinitionBuild.Build(CardDefinition.Creature("Festering Newt", "", 1, 1).Build(), you),
            ZoneType.Library);
        var cauldron = game.Place(you, "Bubbling Cauldron", ZoneType.Library);
        var similar = game.Place(you, DefinitionBuild.Build(CardDefinition.Artifact("Bubbling Cauldron Witness", "").Build(), you),
            ZoneType.Library);
        var chosen = selected == newt.Name ? newt : cauldron;
        var revealed = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.AddMana(you, "2");
        game.Script(you).QueueLibraryPick(cards =>
        {
            Assert.Equal(new[] { cauldron.Name, newt.Name }, cards.Select(card => card.Name).Order(StringComparer.Ordinal));
            return chosen;
        });

        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.True(source.IsTapped);
        Assert.True(Assert.IsAssignableFrom<Permanent>(chosen).IsTapped);
        Assert.Equal(ZoneType.Battlefield, chosen.Zone);
        Assert.Equal(ZoneType.Library, (selected == newt.Name ? cauldron : newt).Zone);
        Assert.Equal(ZoneType.Library, similar.Zone);
        Assert.Empty(revealed);
        Assert.Same(you, Assert.Single(shuffles).Player);
    }

    [Theory]
    [Validates("Demigod of Revenge", 1)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task TheCastTriggerCanReturnItsOwnCounteredSpellIfStillWaiting(int seats, bool counterBeforeTrigger)
    {
        const string name = "Demigod of Revenge";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var opponent = game.Players[^1];
        var buried = game.Place(you, name, ZoneType.Graveyard);
        var opposing = game.Place(opponent, name, ZoneType.Graveyard);
        var cast = game.Place(you, name, ZoneType.Hand);
        var counter = game.Place(opponent, "Counterspell", ZoneType.Hand);
        game.AddMana(you, "BBBBB");
        game.AddMana(opponent, "UU");
        Assert.True(await game.CastAsync(you, cast));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        if (!counterBeforeTrigger)
        {
            using var scope = game.Game.EnterScope();
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(you));
            Assert.Equal(ZoneType.Battlefield, buried.Zone);
        }
        var pending = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single(spell => spell.Card == cast);
        Assert.True(await game.CastAsync(opponent, counter, pending));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, buried.Zone);
        Assert.Equal(counterBeforeTrigger ? ZoneType.Battlefield : ZoneType.Graveyard, cast.Zone);
        Assert.Equal(ZoneType.Graveyard, opposing.Zone);
    }
}
