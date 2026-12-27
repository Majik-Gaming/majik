using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LesserSharedTypeCastInAGameTests
{
    internal const string Head = "Whenever you cast your first instant or sorcery spell each turn";
    internal const string Instruction = "you may cast a spell with lesser mana value that shares a card type with it from your hand without paying its mana cost. If you don't, create First Mate Ragavan, a legendary 2/1 red Monkey Pirate creature token. It gains haste until end of turn";
    internal const string Baral = "Baral and Kari Zev";
    internal const string Token = "First Mate Ragavan";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DecliningTheOnlyCheaperSharedTypeCreatesThePrintedToken(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(game.Bob);
        await Cast(game, game.Bob, "Lightning Strike", you);
        await game.ResolveAsync();
        game.Place(you, Baral);
        var cheap = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        var equal = game.Place(you, "Cancel", ZoneType.Hand);
        var wrongType = game.Place(you, "Lava Spike", ZoneType.Hand);
        var offers = 0;
        game.Script(you).QueueFromHand(cards =>
        {
            Assert.Same(cheap, Assert.Single(cards));
            offers++;
            return null;
        });

        await Cast(game, you, "Beast Within", game.Place(game.Bob, "Forest"));
        await game.ResolveAsync();

        Assert.Equal(1, offers);
        Assert.All(new[] { cheap, equal, wrongType }, card => Assert.Equal(ZoneType.Hand, card.Zone));
        var token = Assert.IsAssignableFrom<Permanent>(Assert.Single(you.Zones.Battlefield.CardsView, card => card.Name == Token));
        Assert.True(token.HasEffectiveSupertype(CardSupertype.Legendary));
        Assert.True(token.HasSubtype(CardSubtype.Monkey));
        Assert.True(token.HasSubtype(CardSubtype.Pirate));
        Assert.Equal(2, token.GetEffectivePower());
        Assert.Equal(1, token.GetEffectiveToughness());
        Assert.True(CombatAbilities.HasHaste(token));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task ACompletedFreeCastCountsEvenWhenBothSpellsAreCountered(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Baral));
        Assert.True(CombatAbilities.HasFirstStrike(source));
        Assert.True(CombatAbilities.HasMenace(source));
        var bolt = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        await Cast(game, you, "Beast Within", game.Place(game.Bob, "Forest"));
        var original = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(you);
        await Cast(game, game.Bob, "Counterspell", original);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.Leave(source, ZoneType.Exile);

        game.Script(you).QueueFromHand(cards => Assert.Single(cards));
        game.Script(you).QueueTargets([game.Bob]);
        using (game.Game.EnterScope())
        {
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(you));
            Assert.Equal(ZoneType.Graveyard, original.Card.Zone);
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(you));
        }
        var freeSpell = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
        Assert.Same(bolt, freeSpell.Card);
        await Cast(game, game.Bob, "Counterspell", freeSpell);
        await game.ResolveAsync();

        Assert.Single(casts, cast => ReferenceEquals(cast.Spell.Card, bolt));
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(2, game.Services.TurnState.InstantOrSorcerySpellsCastByPlayer(you));
        Assert.DoesNotContain(you.Zones.Battlefield.CardsView, card => card.Name == Token);
        Assert.DoesNotContain(game.Bob.Zones.Battlefield.CardsView, card => card.Name == Token);
    }

    [Fact]
    [SecondEffectCase]
    public async Task ReplacingTheHandObjectBeforeTheAnswerMakesTheToken()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Baral);
        var bolt = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        var original = bolt.Ref;
        game.Script(you).QueueFromHand(cards =>
        {
            Assert.Same(bolt, Assert.Single(cards));
            game.Services.Zones.MoveCard(bolt, ZoneType.Hand, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(bolt, ZoneType.Graveyard, ZoneType.Hand);
            return bolt;
        });
        await Cast(game, you, "Beast Within", game.Place(game.Bob, "Forest"));
        await game.ResolveAsync();

        Assert.NotEqual(original, bolt.Ref);
        Assert.Equal(ZoneType.Hand, bolt.Zone);
        Assert.Single(you.Zones.Battlefield.CardsView, card => card.Name == Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoFiringsMakeFreshOffersAfterTheHandChanges(bool copy)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, Baral);
        if (!copy)
        {
            var second = CardDefinition.Creature("Fixture cast listener", "", 2, 4)
                .WithAbility(TriggerProductGame.Frame(Head, Instruction)).Build();
            game.Place(you, DefinitionBuild.Build(second, you));
        }
        var bolt = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        game.Script(you).QueueFromHand(cards => Assert.Single(cards));
        await Cast(game, you, "Beast Within", game.Place(game.Bob, "Forest"));
        if (copy)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Triggers.PutPendingTriggersOnStack(you);
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>(),
                candidate => candidate.Object is TriggeredAbility);
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, you, game.Services.EventBus);
        }
        game.Script(you).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Single(you.Zones.Battlefield.CardsView, card => card.Name == Token);
        Assert.Equal(2, game.Services.TurnState.InstantOrSorcerySpellsCastByPlayer(you));
    }

    [Fact]
    public async Task AnEarlierInstantCountsEvenIfTheSourceEnteredLater()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        await Cast(game, you, "Lightning Strike", game.Bob);
        await game.ResolveAsync();
        game.Place(you, Baral);
        await Cast(game, you, "Beast Within", game.Place(game.Bob, "Forest"));
        await game.ResolveAsync();

        Assert.DoesNotContain(you.Zones.Battlefield.CardsView, card => card.Name == Token);
    }

    private static async Task<Card> Cast(TestGame game, Player caster, string name, params object[] targets)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, card.ManaCost);
        Assert.True(await game.CastAsync(caster, card, targets), name);
        return card;
    }
}
