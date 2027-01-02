using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.DeckCardBehaviour.BuildContextAurasInAGameTests;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5763 (step 5 of #4206) — Splinter Twin: the activated ability it grants is
/// registered through the card build context (CR 611.3a, 613.1f), so a game
/// gives it to the enchanted creature. The token it creates copies the
/// creature's copiable values, and not the granted ability (CR 707.2).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class SplinterTwinInAGameTests
{
    private const string Twin = "Splinter Twin";
    private const string Bears = "Grizzly Bears";

    private static async Task<Permanent> Cast(TestGame game, Permanent host)
    {
        var aura = (Permanent)game.Place(game.Alice, Twin, ZoneType.Hand);
        game.AddMana(game.Alice, "RRRR");
        (await game.CastAsync(game.Alice, aura, host)).Should().BeTrue("Splinter Twin is cast");
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(host);
        return aura;
    }

    private static ActivatedAbility? Granted(Permanent host) =>
        host.Abilities.OfType<ActivatedAbility>().SingleOrDefault();

    // What a client or a bot chooses from: the facade refuses an activation the
    // prompt does not list (#4940). The test driver does not (#5816).
    private static bool Offered(TestGame game, Player player, Permanent host) =>
        PriorityLegalActions.Build(game.Context(player), game.Services.Effects).ActivatableAbilities
            .Any(entry => entry.PermanentInstanceId == host.InstanceId);

    private static List<Permanent> Tokens(TestGame game) => game.Players
        .SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>().Where(p => p.IsToken).ToList();

    private static async Task<Permanent> Activate(TestGame game, Player player, Permanent host)
    {
        var before = Tokens(game);
        (await game.ActivateAsync(player, Granted(host)!)).Should().BeTrue($"{player.Name} activates {host.Name}");
        await game.ResolveAsync();
        return Tokens(game).Except(before).Should().ContainSingle().Subject;
    }

    private static void AssertCopyWithHasteAndNoGrant(Permanent token, Player controller)
    {
        token.Name.Should().Be(Bears);
        token.Controller.Should().BeSameAs(controller);
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((2, 2));
        token.HasEffectiveKeyword("Haste").Should().BeTrue("except it has haste (CR 707.9a)");
        token.Abilities.OfType<ActivatedAbility>().Should().BeEmpty("a granted ability is not copiable (CR 707.2)");
    }

    // ---- X1, E1, E2: cast at three seats ----

    [Fact]
    [Validates(Twin, 1)]
    [Validates(Twin, 2)]
    public async Task CastOnAnOpponentsCreature_ItsControllerMakesAHasteTokenThatIsExiledAtTheNextEndStep()
    {
        using var game = ThreeSeats();
        On(game, game.Bob, "Forest");
        var aura = (Permanent)game.Place(game.Alice, Twin, ZoneType.Hand);
        game.AddMana(game.Alice, "RRRR");
        (await game.CastAsync(game.Alice, aura)).Should().BeFalse("enchant creature: a land is no legal target");
        aura.Zone.Should().Be(ZoneType.Hand);
        var bobs = On(game, game.Bob, Bears);
        var carols = On(game, game.Carol, Bears);

        (await game.CastAsync(game.Alice, aura, bobs)).Should().BeTrue();
        await game.ResolveAsync();

        Granted(carols).Should().BeNull();
        Granted(bobs).Should().NotBeNull("the enchanted creature has the ability");
        Offered(game, game.Bob, bobs).Should().BeTrue();
        Offered(game, game.Alice, bobs).Should().BeFalse("it is Bob's creature (CR 602.2)");

        var token = await Activate(game, game.Bob, bobs);

        bobs.IsTapped.Should().BeTrue("{T} is the cost");
        AssertCopyWithHasteAndNoGrant(token, game.Bob);
        Tokens(game).Should().ContainSingle();

        await game.BeginStepAsync(StepStateType.End);

        token.Zone.Should().NotBe(ZoneType.Battlefield);
        Tokens(game).Should().BeEmpty();
        bobs.Zone.Should().Be(ZoneType.Battlefield, "only the token is exiled");
        Granted(bobs).Should().NotBeNull();
    }

    [Fact]
    public async Task TheTokenAttacksAtOnce_AndIsExiledAtTheEndStep()
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Alice, Bears);
        await Cast(game, bears);
        var exiled = game.Record<CardMovedEvent>();
        var token = await Activate(game, game.Alice, bears);
        game.Script(game.Alice).QueueAttackers(creatures => new CombatPlan(
            creatures.Where(c => c.IsToken).Select(c => new AttackerDeclaration(c, game.Bob)).ToList()));

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        game.Bob.LifeTotal.Should().Be(18, "haste lets the token attack the turn it enters (CR 702.10b)");
        exiled.Should().ContainSingle(m => m.Card == token && m.ToZone == ZoneType.Exile);
    }

    // ---- E3: activated during an end step (CR 513.2, 603.7) ----

    [Fact]
    public async Task ActivatedDuringAnEndStep_TheTokenIsExiledAtTheFollowingOne()
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Alice, Bears);
        await Cast(game, bears);
        await game.BeginStepAsync(StepStateType.End);

        var token = await Activate(game, game.Alice, bears);
        token.Zone.Should().Be(ZoneType.Battlefield, "this end step has already begun");

        await game.RunTurnAsync(game.Bob, turn: 2);

        Tokens(game).Should().BeEmpty();
    }

    // ---- E4: every token a doubler makes (CR 614.1, 616) ----

    [Fact]
    public async Task WithDoublingSeason_BothTokensAreExiled()
    {
        using var game = ThreeSeats();
        game.Enter(game.Alice, "Doubling Season");
        var bears = On(game, game.Alice, Bears);
        await Cast(game, bears);

        (await game.ActivateAsync(game.Alice, Granted(bears)!)).Should().BeTrue();
        await game.ResolveAsync();

        var tokens = Tokens(game);
        tokens.Should().HaveCount(2);
        foreach (var token in tokens) AssertCopyWithHasteAndNoGrant(token, game.Alice);

        await game.BeginStepAsync(StepStateType.End);

        Tokens(game).Should().BeEmpty();
    }

    // ---- E5: the Aura or the creature leaves with the ability on the stack (CR 113.7a, 608.2h) ----

    [Theory]
    [InlineData("aura destroyed")]
    [InlineData("aura bounced")]
    [InlineData("creature dies")]
    public async Task TheAuraOrTheCreatureLeavesWithTheAbilityOnTheStack_TheTokenIsStillMade(string what)
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Alice, Bears);
        var aura = await Cast(game, bears);
        (await game.ActivateAsync(game.Alice, Granted(bears)!)).Should().BeTrue();

        if (what == "creature dies") game.Leave(bears, ZoneType.Graveyard);
        else game.Leave(aura, what == "aura bounced" ? ZoneType.Hand : ZoneType.Graveyard);
        await game.ResolveAsync();

        var token = Tokens(game).Should().ContainSingle().Subject;
        AssertCopyWithHasteAndNoGrant(token, game.Alice);
        if (what == "creature dies") aura.Zone.Should().Be(ZoneType.Graveyard);

        await game.BeginStepAsync(StepStateType.End);

        Tokens(game).Should().BeEmpty();
    }

    // ---- X5, X6, E6: control changes (CR 109.5, 603.7d) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AfterAControlChange_OfTheCreatureOrTheAura_TheCreaturesControllerMakesAndOwnsTheToken(bool stealAura)
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Alice, Bears);
        var aura = await Cast(game, bears);

        (stealAura ? aura : bears).ChangeController(game.Carol);
        game.CheckStateBasedActions();
        var activator = stealAura ? game.Alice : game.Carol;
        bears.HasSummoningSickness = false; // Carol has had it since her turn began.

        Offered(game, activator, bears).Should().BeTrue();
        Offered(game, stealAura ? game.Carol : game.Alice, bears).Should().BeFalse("only the creature's controller (CR 602.2)");
        var token = await Activate(game, activator, bears);

        aura.AttachedTo.Should().BeSameAs(bears);
        AssertCopyWithHasteAndNoGrant(token, activator);
        game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().Should().ContainSingle()
            .Which.Controller.Should().BeSameAs(activator);

        await game.BeginStepAsync(StepStateType.End);

        Tokens(game).Should().BeEmpty();
    }

    [Fact]
    public async Task TheTokenIsExiled_WhoeverControlsItAtTheEndStep()
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Alice, Bears);
        await Cast(game, bears);
        var token = await Activate(game, game.Alice, bears);
        var moves = game.Record<CardMovedEvent>();

        token.ChangeController(game.Bob);
        game.CheckStateBasedActions();
        await game.BeginStepAsync(StepStateType.End);

        moves.Should().ContainSingle(m => m.Card == token && m.ToZone == ZoneType.Exile);
    }

    // ---- E7: a token that leaves cannot come back (CR 111.8, 603.7c) ----

    [Fact]
    public async Task TheTokenLeavesBeforeTheEndStep_NothingIsExiled()
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Alice, Bears);
        await Cast(game, bears);
        var token = await Activate(game, game.Alice, bears);
        game.Leave(token, ZoneType.Hand);
        await game.ResolveAsync();
        Tokens(game).Should().BeEmpty();
        var moves = game.Record<CardMovedEvent>();

        await game.BeginStepAsync(StepStateType.End);

        moves.Should().BeEmpty();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#3860")]
    public async Task TheTokenIsFlickered_ItDoesNotReturn()
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Alice, Bears);
        await Cast(game, bears);
        var token = await Activate(game, game.Alice, bears);
        var shift = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        (await game.CastAsync(game.Alice, shift, token)).Should().BeTrue();
        await game.ResolveAsync();

        Tokens(game).Should().BeEmpty("a token that left the battlefield does not return (CR 111.8)");
    }

    // ---- E8: the Twin combo (CR 603.6a) ----

    [Fact]
    public async Task OnPestermite_EachTokensEntersTriggerUntapsTheOriginal_AndEveryTokenIsExiled()
    {
        using var game = ThreeSeats();
        var mite = On(game, game.Alice, "Pestermite");
        await Cast(game, mite);

        for (var i = 0; i < 3; i++)
        {
            game.Script(game.Alice).QueueTargets([mite]);
            game.Script(game.Alice).QueueChoice(options => options.Where(option => Equals(option, "Untap")).ToArray());
            var token = await Activate(game, game.Alice, mite);
            mite.IsTapped.Should().BeFalse("the token's enters trigger untapped it");
            token.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
        }

        Tokens(game).Should().HaveCount(3);
        await game.BeginStepAsync(StepStateType.End);
        Tokens(game).Should().BeEmpty();
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#4196")]
    public async Task OnDeceiverExarch_EachTokensEntersTriggerUntapsTheOriginal_AndEveryTokenIsExiled()
    {
        using var game = ThreeSeats();
        var exarch = On(game, game.Alice, "Deceiver Exarch");
        await Cast(game, exarch);

        for (var i = 0; i < 3; i++)
        {
            game.Script(game.Alice).QueueTargets([exarch]);
            var token = await Activate(game, game.Alice, exarch);
            exarch.IsTapped.Should().BeFalse("the token's enters trigger untapped it");
            token.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
        }

        Tokens(game).Should().HaveCount(3);
        await game.BeginStepAsync(StepStateType.End);
        Tokens(game).Should().BeEmpty();
    }

    // ---- E9: the activating player leaves (CR 800.4a) ----

    [Fact]
    public async Task TheActivatingPlayerConcedesWithTheDelayedTriggerWaiting_NothingIsLeftAndTheGameGoesOn()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Twin], Battlefield: [Bears, "Mountain", "Mountain", "Mountain", "Mountain"]), new(), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Twin);
        var bears = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Bears);
        table.PreferTargets.Add(bears.InstanceId);
        var cast = false;
        var activated = false;
        var conceded = false;
        var delayedBefore = 0;

        await table.RunAsync(prompt =>
        {
            if (conceded || !table.AliceTurn || !table.IsMain || table.StackCount != 0) return null;
            if (!cast) { cast = true; return LiveTable.Cast(aura); }
            if (!activated && Granted(bears) is { } ability)
            {
                activated = true;
                return new ActivateAbilityCommand(bears.InstanceId, ability.Id);
            }
            if (activated && table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Any(p => p.IsToken))
            {
                delayedBefore = table.Facade.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().Count();
                conceded = true;
                _ = table.Facade.ConcedeAsync(table.Alice.Id);
            }
            return null;
        }, _ => null, maxTurns: 3);

        // The departure retires the open priority prompt, so the harness's pass to it is refused (CR 800.4).
        table.Problems.Where(p => !p.Contains("no pending prompt", StringComparison.Ordinal)).Should().BeEmpty();
        conceded.Should().BeTrue();
        delayedBefore.Should().Be(1);
        table.Facade.Seats.SelectMany(p => p.Zones.Battlefield.GetCards()).Should().NotContain(c => c.Name == Bears);
        table.Facade.LiveStack.Count.Should().Be(0);
    }

    // ---- X2: the Aura leaves and is cast again (CR 400.7) ----

    [Fact]
    public async Task TheAuraBounced_TheAbilityEnds_AndCastAgainOnlyTheSecondCreatureHasIt()
    {
        using var game = ThreeSeats();
        var first = On(game, game.Bob, Bears);
        var second = On(game, game.Carol, Bears);
        var effects = game.Services.Effects.EffectCount;
        var aura = await Cast(game, first);
        Offered(game, game.Bob, first).Should().BeTrue();

        game.Leave(aura, ZoneType.Hand);
        await game.ResolveAsync();

        Granted(first).Should().BeNull();
        Offered(game, game.Bob, first).Should().BeFalse("the creature has lost the ability");
        game.Services.Effects.EffectCount.Should().Be(effects);

        game.AddMana(game.Alice, "RRRR");
        (await game.CastAsync(game.Alice, aura, second)).Should().BeTrue();
        await game.ResolveAsync();

        Granted(first).Should().BeNull();
        Granted(second).Should().NotBeNull();
    }

    // ---- X3: the enchanted creature leaves and returns (CR 400.7, 704.5m) ----

    [Fact]
    public async Task TheCreatureLeavesAndReturns_TheAuraDiesAndTheNewObjectHasNoAbility()
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Bob, Bears);
        var aura = await Cast(game, bears);

        game.Leave(bears, ZoneType.Exile);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(bears, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        Granted(bears).Should().BeNull();
    }

    // ---- X4: no longer a creature (CR 704.5m) ----

    [Fact]
    public async Task OnAnAnimatedLand_TheTokenIsACopyOfTheLand_AndTheAuraFallsOffWhenItStopsBeingACreature()
    {
        using var game = ThreeSeats();
        var vault = On(game, game.Alice, "Mutavault");
        var animate = vault.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, animate)).Should().BeTrue();
        await game.ResolveAsync();
        var aura = await Cast(game, vault);
        var granted = vault.Abilities.OfType<ActivatedAbility>().Single(a => a.Id != animate.Id);

        (await game.ActivateAsync(game.Alice, granted)).Should().BeTrue();
        await game.ResolveAsync();

        var token = Tokens(game).Should().ContainSingle().Subject;
        token.Name.Should().Be("Mutavault");
        token.IsEffectivelyCreature().Should().BeFalse("the animation is no copiable value (CR 707.2)");
        token.HasEffectiveKeyword("Haste").Should().BeTrue();

        await game.RunTurnAsync(game.Alice, turn: 1); // the animation ends at cleanup (CR 514.2)
        game.CheckStateBasedActions();

        aura.Zone.Should().Be(ZoneType.Graveyard);
        vault.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which.Id.Should().Be(animate.Id);
        Tokens(game).Should().BeEmpty();
    }

    // ---- X7, E2: a copy of the enchanted creature ----

    [Fact]
    public async Task ATokenCopyOfTheEnchantedCreature_HasNotTheGrantedAbility()
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Bob, Bears);
        await Cast(game, bears);

        var token = await CopyToken(game, bears);

        token.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
        Granted(bears).Should().NotBeNull();
    }

    // ---- X8: copies of the Aura (CR 707.2) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheAura_GrantsItsOwnAbility_AndKeepsItWhenTheOriginalLeaves(bool copyEnchantment)
    {
        using var game = ThreeSeats();
        var first = On(game, game.Bob, Bears);
        var second = On(game, game.Carol, Bears);
        var original = await Cast(game, first);
        var effects = game.Services.Effects.EffectCount;

        Permanent copy;
        if (copyEnchantment)
        {
            copy = (Permanent)game.Place(game.Alice, "Copy Enchantment", ZoneType.Hand);
            game.Script(game.Alice).QueueFromPile(original);
            game.Script(game.Alice).QueueFromPile(second);
            game.AddMana(game.Alice, "2U");
            (await game.CastAsync(game.Alice, copy)).Should().BeTrue();
            await game.ResolveAsync();
        }
        else
        {
            game.Script(game.Alice).QueueFromPile(second);
            copy = await CopyToken(game, original);
            await game.ResolveAsync();
        }

        copy.AttachedTo.Should().BeSameAs(second);
        Granted(first).Should().NotBeNull();
        Granted(second).Should().NotBeNull();

        game.Leave(original, ZoneType.Exile);
        await game.ResolveAsync();

        Granted(first).Should().BeNull();
        var token = await Activate(game, game.Carol, second);
        AssertCopyWithHasteAndNoGrant(token, game.Carol);

        game.Leave(copy, ZoneType.Exile);
        await game.ResolveAsync();
        Granted(second).Should().BeNull();
        if (copyEnchantment) game.Services.Effects.EffectCount.Should().BeLessThanOrEqualTo(effects);
    }

    // ---- X9: a fork of the game ----

    [Fact]
    public async Task InAFork_TheAbilityFollowsTheForksAura_AndMakesTheForksToken()
    {
        using var game = ThreeSeats();
        var bears = On(game, game.Alice, Bears);
        var aura = await Cast(game, bears);

        var fork = GameStateCloner.Clone(game.Game.Players);
        var forkGame = fork.Players[0].Game!;
        var forkAura = (Permanent)fork.CardMap[aura.InstanceId];
        var forkBears = (Permanent)fork.CardMap[bears.InstanceId];
        using (forkGame.EnterScope())
        {
            var ability = Granted(forkBears)!;
            foreach (var effect in ability.Effects)
                await effect.ExecuteAsync(ResolutionContext.For(fork.Players[0], null, null, ability.ChosenTargets, default, source: forkBears));
            fork.Players[0].Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(p => p.IsToken);

            forkGame.Services.Zones.MoveCard(forkAura, ZoneType.Battlefield, ZoneType.Graveyard);
            forkGame.Services.Effects.SyncAbilityGrants();
            Granted(forkBears).Should().BeNull();
        }

        Tokens(game).Should().BeEmpty();
        Granted(bears).Should().NotBeNull();
    }

    // ---- X10: a player leaves (CR 800.4a) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlayerConcedesAtThreeSeats_TheAuraAndItsGrantAreGone(bool creatureOwnerLeaves)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Twin], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]),
            new(Battlefield: [Bears]), new());
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, Twin);
        var bears = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Bears);
        table.PreferTargets.Add(bears.InstanceId);
        var before = table.Facade.ContinuousEffects.EffectCount;
        var cast = false;
        var conceded = false;

        await table.RunAsync(prompt =>
        {
            if (conceded || !table.IsMain || table.StackCount != 0) return null;
            if (!cast && table.AliceTurn) { cast = true; return LiveTable.Cast(aura); }
            if (aura.AttachedTo == bears && Granted(bears) is not null)
            {
                conceded = true;
                _ = table.Facade.ConcedeAsync(creatureOwnerLeaves ? table.Bob.Id : table.Alice.Id);
            }
            return null;
        }, _ => null, maxTurns: 2);

        table.Problems.Where(p => !p.Contains("no pending prompt", StringComparison.Ordinal)).Should().BeEmpty();
        conceded.Should().BeTrue();
        table.Facade.ContinuousEffects.EffectCount.Should().Be(before);
        if (creatureOwnerLeaves) aura.Zone.Should().Be(ZoneType.Graveyard);
        else
        {
            table.Alice.Zones.Battlefield.GetCards().Should().NotContain(aura);
            using var scope = table.Facade.Game.EnterScope();
            Granted(bears).Should().BeNull();
        }
    }

    // ---- X11: one board wipe (CR 603.2c, 603.10a) ----

    [Fact]
    public async Task ABoardWipeOfTheHosts_PutsBothAurasInTheGraveyardAndLeavesNoGrant()
    {
        using var game = ThreeSeats();
        var bobs = On(game, game.Bob, Bears);
        var carols = On(game, game.Carol, Bears);
        var effects = game.Services.Effects.EffectCount;
        var triggers = game.Services.Triggers.RegisteredCount;
        var auras = new[] { await Cast(game, bobs), await Cast(game, carols) };
        var moves = game.Record<CardMovedEvent>();

        using (game.Game.EnterScope())
        using (game.Services.Zones.Simultaneously())
        {
            game.Services.Zones.MoveCard(bobs, ZoneType.Battlefield, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(carols, ZoneType.Battlefield, ZoneType.Graveyard);
        }
        await game.ResolveAsync();

        foreach (var aura in auras)
        {
            aura.Zone.Should().Be(ZoneType.Graveyard);
            moves.Should().ContainSingle(m => m.Card == aura);
        }
        Granted(bobs).Should().BeNull();
        Granted(carols).Should().BeNull();
        game.Services.Effects.EffectCount.Should().Be(effects);
        game.Services.Triggers.RegisteredCount.Should().Be(triggers);
    }

    // ---- save and replay ----

    [Fact]
    public async Task ASavedGameReplaysTheActivation_AndExilesTheTokenInBoth()
    {
        const int seed = 7;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Twin], Battlefield: [Bears, "Mountain", "Mountain", "Mountain", "Mountain"]), new()).Facade;

        using var original = Position();
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => originalPrompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 30, rng: new GameRandom(seed));
        var aura = (Permanent)original.Alice.Zones.Hand.GetCards().Single(c => c.Name == Twin);
        var bears = (Permanent)original.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == Bears);
        var cast = false;
        var activated = false;
        PromptDto prompt;
        while (true)
        {
            prompt = await Read(originalPrompts.Reader);
            original.GetState().TurnNumber.Should().Be(1, "Splinter Twin is cast and activated in the first turn");
            var mine = prompt.PlayerId == original.Alice.Id && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && original.LiveStack.Count == 0 && prompt.LegalActions is not null;
            if (mine && activated) break;
            GameCommand command;
            if (mine && !cast && prompt.LegalActions!.CastableCardIds.Contains(aura.InstanceId))
            {
                cast = true;
                command = LiveTable.Cast(aura);
            }
            else if (mine && cast && Granted(bears) is { } ability)
            {
                activated = true;
                command = new ActivateAbilityCommand(bears.InstanceId, ability.Id);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                command = new ChooseTargetsCommand([bears.InstanceId]);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) command = new ChooseManaCommand([]);
            else command = SnapshotReplayTests.NextCommand(original, prompt);
            await original.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        var snapshot = original.SaveSnapshot();
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var replayPrompt = await Read(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;

        Fingerprint(replay).Should().Be(Fingerprint(original));
        replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(p => p.IsToken);

        foreach (var (facade, reader, first) in new[]
                 { (original, originalPrompts.Reader, prompt), (replay, replayPrompts.Reader, replayPrompt) })
        {
            var next = first;
            while (facade.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Any(p => p.IsToken))
            {
                var command = next.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                    ? new DeclareAttackersCommand([])
                    : SnapshotReplayTests.NextCommand(facade, next);
                await facade.SubmitAsync(command with { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
                next = await Read(reader);
            }
        }
        Fingerprint(replay).Should().Be(Fingerprint(original));

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static string Fingerprint(GameFacade facade) => Regex.Replace(
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount), "#[0-9a-f]{6}", "");
    }

    // ---- performance bound: one registration an Aura, gone as it leaves ----

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void RegistrationsScaleWithTheNumberOfAuras(int copies)
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, Bears);
        var auras = Enumerable.Range(0, copies).Select(_ => game.Place(game.Alice, Twin, ZoneType.Hand)).ToArray();
        var services = game.Services;
        var effects = services.Effects.EffectCount;
        var handlers = ((EventBus)services.EventBus).HandlerCount;

        using var scope = game.Game.EnterScope();
        foreach (var aura in auras) services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        services.Effects.SyncAbilityGrants();
        services.Effects.EffectCount.Should().Be(effects + copies);
        bears.Abilities.OfType<ActivatedAbility>().Should().HaveCount(copies);

        foreach (var aura in auras) services.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Exile);
        services.Effects.SyncAbilityGrants();
        services.Effects.EffectCount.Should().Be(effects);
        bears.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
        ((EventBus)services.EventBus).HandlerCount.Should().Be(handlers);
    }
}
