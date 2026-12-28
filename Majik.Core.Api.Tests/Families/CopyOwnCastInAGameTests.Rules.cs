using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CopyOwnCastInAGameTests
{
    // CR 400.7, 608.2h: each trigger names its own cast, though both spells were the same card.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACardCastAgainWhileTheFirstTriggerWaitsIsCopiedAsEachCastWas(int seats)
    {
        using var game = NewGame(seats);
        var card = Give(game, CardDefinition.Creature(Fixture, "{X}{R}", 2, 3).WithKeyword("Flash"));
        var copies = game.Record<SpellCopiedEvent>();
        var first = await CastForX(3);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        await ScenarioKit.Cast(game, game.Bob, "Reprieve", "1W", first);
        await ResolveTop(game);
        Assert.Equal(ZoneType.Hand, card.Zone);
        Assert.Empty(copies);

        await CastForX(1);
        await game.ResolveAsync();

        Assert.Equal(new int?[] { 1, 3 }, copies.Select(copy => ((Spell)copy.Spell).ChosenX));
        Assert.Equal(2, Tokens(game.Alice, card.Name).Length);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Equal(2, game.Alice.SpellsCastThisTurn);

        async Task<Spell> CastForX(int x)
        {
            game.AddMana(game.Alice, x + "R");
            game.Script(game.Alice).QueueX(x);
            Assert.True(await game.CastAsync(game.Alice, card));
            return Assert.IsType<Spell>(game.Services.Stack.Top);
        }
    }

    // CR 704.5e, 707.10a: a countered copy is no card, so no graveyard gets one.
    [Theory]
    [InlineData(2, "Counterspell", "UU")]
    [InlineData(4, "Dissipate", "1UU")]
    [InlineData(2, "Reprieve", "1W")]
    public async Task ACopyThatLeavesTheStackLeavesNothingBehind(int seats, string answer, string mana)
    {
        using var game = NewGame(seats);
        var original = Give(game, CardDefinition.Artifact(Fixture, "{1}"));
        await SelfCastEventGame.Cast(game, game.Alice, original);
        await AnnounceThenResolveTrigger(game);
        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        await ScenarioKit.Cast(game, game.Bob, answer, mana, copy);
        await game.ResolveAsync();

        Assert.Same(original, Assert.Single(game.Alice.Zones.Battlefield.CardsView));
        foreach (var player in game.Players)
            foreach (var zone in new[] { ZoneType.Graveyard, ZoneType.Exile, ZoneType.Hand })
                Assert.DoesNotContain(player.Zones.GetZone(zone).CardsView, card => card.Name == original.Name);
    }

    // CR 603.2, 707.10: a copied spell was not cast, so its own ability stays silent when it is copied once more.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnotherPlayersCopyOfTheCopyIsTheirsAndMakesNoThird(int seats)
    {
        using var game = NewGame(seats);
        var original = Give(game, CardDefinition.Artifact(Fixture, "{1}"));
        var copies = game.Record<SpellCopiedEvent>();
        await SelfCastEventGame.Cast(game, game.Alice, original);
        await AnnounceThenResolveTrigger(game);
        var copier = game.Players[^1];
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, copier);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.Equal(2, copies.Count);
        Assert.Single(Tokens(game.Alice, original.Name));
        Assert.Same(copier, Assert.Single(Tokens(copier, original.Name)).Owner);
    }

    // CR 113.6k, 601.2i: from the graveyard it is cast as from the hand; put onto the battlefield it is not cast.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    public async Task OnlyACastFromTheGraveyardMakesACopy(int seats, bool cast)
    {
        using var game = NewGame(seats);
        var card = Give(game, CardDefinition.Artifact(Fixture, "{1}"), zone: ZoneType.Graveyard);
        var copies = game.Record<SpellCopiedEvent>();
        game.SetTurn(game.Alice);
        if (cast)
        {
            game.Place(game.Alice, "Lurrus of the Dream-Den");
            game.AddMana(game.Alice, "1");
            var offer = Assert.Single(OfferedPriorityActions.For(game.Context(game.Alice), game.Services.Effects)
                .OfType<PriorityAction.CastSpell>(), action => action.Card == card);
            Assert.True(await game.ActAsync(game.Alice, offer));
        }
        else
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
        }
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Equal(cast ? 1 : 0, copies.Count);
        Assert.Equal(cast ? 1 : 0, Tokens(game.Alice, card.Name).Length);
    }

    // CR 708.2, 708.4: a spell cast face down has no abilities, so nothing says "copy it".
    [Fact]
    public async Task AFaceDownCastHasNoTrigger()
    {
        using var game = NewGame(2);
        var card = Give(game, CardDefinition.Creature(Fixture, "{5}", 2, 3)
            .WithAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{0}"))));
        var copies = game.Record<SpellCopiedEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3");
        var offer = Assert.Single(OfferedPriorityActions.For(game.Context(game.Alice), game.Services.Effects)
            .OfType<PriorityAction.CastSpell>(), action => action.AlternativeCost is FaceDownCastCost);
        Assert.True(await game.ActAsync(game.Alice, offer));
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.Empty(copies);
        Assert.Same(card, Assert.Single(game.Alice.Zones.Battlefield.CardsView));
    }

    // CR 608.2h, 707.10: a fork of a fork keeps the trigger, then the copy, and shares nothing with the game it came from.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AForkResolvesTheWaitingTriggerOrTheCopyByItself(int seats, bool copied)
    {
        using var game = NewGame(seats);
        var original = Give(game, CardDefinition.Creature(Fixture, "{1}", 2, 3));
        var spell = await SelfCastEventGame.Cast(game, game.Alice, original);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        if (copied) await ResolveTop(game);
        else
        {
            await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
            await ResolveTop(game);
        }

        var fork = PutCountersCostInAGameTests.Fork(PutCountersCostInAGameTests.Fork(game.Game).Game);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Single(Tokens(fork.Game.Players[0], original.Name));
        Assert.Empty(Tokens(game.Alice, original.Name));

        await game.ResolveAsync();
        Assert.Single(Tokens(game.Alice, original.Name));
        Assert.Equal(copied ? ZoneType.Battlefield : ZoneType.Graveyard, original.Zone);
    }
}
