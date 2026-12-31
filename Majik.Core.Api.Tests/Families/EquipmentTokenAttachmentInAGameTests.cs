using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;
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

    // CR 608.2c-d, 704.3. A keyword and a price ask the same player, and nothing checks the tokens before the move.
    [Theory]
    [InlineData("Vulshok Splitter", "3/1")]
    [InlineData("Batterskull", "3/3")]
    [InlineData("Elven Bow", "1/2")]
    [InlineData("Valkyrie's Sword", "5/4")]
    public async Task TheAbilitysControllerArmsOneOfTwoTokensWithAStolenEquipment(string name, string armed)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Parallel Lives");
        game.Place(game.Bob, "Night of Souls' Betrayal");
        var equipment = await EnterAndWait(game, name);
        equipment.ChangeController(game.Carol);
        game.AddMana(game.Alice, "4W");
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = static _ => true;
        ICard? chosen = null;
        game.Script(game.Alice).QueueFromBattlefield(tokens =>
        {
            Assert.Equal(2, tokens.Count);
            return chosen = tokens[1];
        });

        await game.ResolveAsync();

        var bearer = Assert.IsAssignableFrom<Permanent>(chosen);
        Assert.Same(bearer, equipment.AttachedTo);
        Assert.Same(game.Alice, bearer.Controller);
        Assert.Same(game.Carol, equipment.Controller);
        Assert.Equal(armed, $"{bearer.GetEffectivePower()}/{bearer.GetEffectiveToughness()}");
    }

    // CR 400.7, 702.26d, 800.4a. Whatever changes while the choice is open is seen before the move.
    [Theory]
    [InlineData("the Equipment phases out")]
    [InlineData("the Equipment leaves")]
    [InlineData("the token phases out")]
    [InlineData("the token leaves")]
    [InlineData("the token gains protection")]
    [InlineData("the chooser leaves the game")]
    public async Task NothingIsAttachedWhenTheChoiceCanNoLongerBeMet(string change)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Parallel Lives");
        var equipment = await EnterAndWait(game, "Ancestral Blade");
        Permanent? chosen = null;
        Task? departure = null;
        game.Script(game.Alice).QueueFromBattlefield(tokens =>
        {
            chosen = (Permanent)tokens[1];
            switch (change)
            {
                case "the Equipment phases out": PhaseGroups.Apply([equipment], []); break;
                case "the Equipment leaves": game.Leave(equipment, ZoneType.Hand); break;
                case "the token phases out": PhaseGroups.Apply([chosen], []); break;
                case "the token leaves": game.Leave(chosen, ZoneType.Exile); break;
                case "the token gains protection": chosen.AddAbility(new ProtectionAbility("artifacts")); break;
                default: departure = game.Game.ConcedeWhenNextChecked(game.Alice); break;
            }
            return chosen;
        });

        await game.ResolveAsync();
        if (departure is not null) await departure.WaitAsync(HangGuard.Bound);

        Assert.NotNull(chosen);
        Assert.Null(equipment.AttachedTo);
        Assert.Empty(chosen.Attachments);
    }

    [Fact]
    public void OnlyTheCreatingInstructionNamesItsToken()
    {
        var toTarget = new EffectDef.AttachSource("this Equipment", new Affected.Target(0));
        Assert.Throws<ArgumentException>(() => new EffectDef.CreateCreatureTokens(new QuantityDef.Fixed(1), 1, 1, Seq.Of(ManaColor.White), Seq.Of(CardSubtype.Soldier), default) { Attachment = toTarget });
        var alone = new Affected.CreatedToken(Affected.TokenAttachWording.Then);
        Assert.Throws<InvalidOperationException>(() => alone.Resolve(null!));
    }

    private static async Task<Permanent> EnterAndWait(TestGame game, string name)
    {
        var equipment = (Permanent)await game.EnterAsync(game.Alice, name);
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context()));
        return equipment;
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
