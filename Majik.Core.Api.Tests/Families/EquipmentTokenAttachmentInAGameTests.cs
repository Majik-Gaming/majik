using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[OwnCardRows("Declining the token's payment offer does not proceed to mana payment or token creation (CR 118.12).")]
public sealed class EquipmentTokenAttachmentInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenDoublerOffersOnlyTheSoldiersJustCreated(bool stolen)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var old = (Permanent)game.Place(game.Alice, "Loyal Cathar");
        game.Place(game.Alice, "Parallel Lives");
        game.Place(game.Bob, "Night of Souls' Betrayal");
        var moves = game.Record<CardMovedEvent>();
        var equipment = (Permanent)await game.EnterAsync(game.Alice, "Ancestral Blade");
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context()));
        if (stolen) equipment.ChangeController(game.Carol);
        ICard? chosen = null;
        game.Script(game.Alice).QueueFromBattlefield(candidates =>
        {
            Assert.Equal(2, candidates.Count);
            Assert.DoesNotContain(old, candidates);
            return chosen = candidates[^1];
        });
        await game.ResolveAsync();

        var entrants = moves.Where(move => move.ToZone == ZoneType.Battlefield)
            .Select(move => move.Card).OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(2, entrants.Length);
        Assert.All(entrants, token =>
        {
            Assert.True(token.HasSubtype(CardSubtype.Soldier));
            Assert.Same(game.Alice, token.Owner);
            if (token.IsPresentOnBattlefield) Assert.Same(game.Alice, token.Controller);
        });
        Assert.NotNull(chosen);
        Assert.Same(chosen, equipment.AttachedTo);
        Assert.Same(stolen ? game.Carol : game.Alice, equipment.Controller);
        Assert.Same(chosen, Assert.Single(entrants, token => token.IsPresentOnBattlefield));
        Assert.Single(moves, move => move.ToZone == ZoneType.Graveyard && entrants.Contains(move.Card));
        Assert.Empty(old.Attachments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplacementCanChangeTheEntrantOrPreventIt(bool prevent)
    {
        using var game = new TestGame();
        var old = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var equipment = (Permanent)await game.EnterAsync(game.Alice, "Ancestral Blade");
        equipment.AttachTo(old);
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>((_, _) => true,
            (intent, _) => prevent ? null : intent with
            {
                Spec = intent.Spec with { Named = "Replacement Token", Subtypes = [CardSubtype.Bear] },
                Controller = game.Bob,
            }, oneShot: true));
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        var entrants = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true });
        if (prevent)
        {
            Assert.Empty(entrants);
            Assert.Same(old, equipment.AttachedTo);
        }
        else
        {
            var replacement = Assert.IsAssignableFrom<Permanent>(Assert.Single(entrants).Card);
            Assert.Equal("Replacement Token", replacement.Name);
            Assert.True(replacement.HasSubtype(CardSubtype.Bear));
            Assert.Same(game.Bob, replacement.Owner);
            Assert.Same(replacement, equipment.AttachedTo);
        }
    }

    [Fact]
    public async Task ATriggerCopyCreatesForItsControllerAndTheOriginalFiringSurvivesABlink()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var equipment = (Permanent)await game.EnterAsync(game.Alice, "Ancestral Blade");
        var copier = game.Players[3];
        var stack = game.Services.Stack;
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, Assert.Single(stack.TargetableEntries().OfType<StackEntry>()), copier,
            game.Services.EventBus));

        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(copier));
        var copyBearer = Assert.IsAssignableFrom<Permanent>(equipment.AttachedTo);
        Assert.Same(copier, copyBearer.Owner);

        game.Leave(equipment, ZoneType.Exile);
        var mark = game.Services.Triggers.PendingCount;
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(equipment, ZoneType.Exile, ZoneType.Battlefield, game.Carol);
        game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(mark));
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        var originalBearer = Assert.IsAssignableFrom<Permanent>(Assert.Single(moves, move =>
            move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }).Card);
        Assert.Same(game.Alice, originalBearer.Owner);
        Assert.Null(equipment.AttachedTo);
    }

    [Theory]
    [InlineData("Draugr's Helm")]
    [InlineData("Dwarven Hammer")]
    [InlineData("Elven Bow")]
    [InlineData("Valkyrie's Sword")]
    public async Task DecliningThePaymentCreatesNoToken(string name)
    {
        using var game = Table.New(atLeast: 4);
        var reading = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(name)
            .Single(line => EquipmentTokenInstructionGame.Plays(TriggeredLineFamily.Frame(line.Reading))).Reading;
        Assert.True(await EquipmentTokenInstructionGame.PlayCard(game, Table.Of(game), name, reading, accept: false));
        Assert.Empty(game.Script(game.Alice).PaymentsAsked);
    }
}
