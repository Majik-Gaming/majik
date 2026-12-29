using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[WholeCards.OwnCardRows("Tracks payer and price after changes of control, copies, departures, forks, saves and replay.")]
public sealed class ObjectCostManaAfterControlChangeInAGameTests
{
    [Fact]
    [Validates("Phyrexian Altar", 1)]
    public async Task StolenAltar_OffersOnlyItsControllersCreature()
    {
        using var game = new TestGame(carol: new());
        var altar = (Permanent)game.Place(game.Alice, "Phyrexian Altar");
        var aliceCreature = game.Place(game.Alice, "Ornithopter");
        var carolCreature = game.Place(game.Carol, "Runeclaw Bear");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var other = game.Place(game.Bob, "Grizzly Bears");
        await TakeWithConscripts(game, game.Bob, altar);
        var asked = false;
        game.Script(game.Bob).QueueChoice(candidates =>
        {
            asked = true;
            Assert.Equal(2, candidates.Count);
            Assert.Contains(bears, candidates);
            Assert.Contains(other, candidates);
            return [bears];
        });

        Assert.True(await Use(game, game.Bob, altar, "R"));
        Assert.True(asked);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
        Assert.Contains(bears, game.Bob.Zones.Graveyard.GetCards());
        Assert.Equal(1, game.Bob.ManaPool.Red);
        Assert.True(game.Alice.ManaPool.IsEmpty && game.Carol.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Battlefield, aliceCreature.Zone);
        Assert.Equal(ZoneType.Battlefield, carolCreature.Zone);
    }

    [Fact]
    public async Task StolenAltar_RefusesActivationWithOnlyItsOwnersCreatures()
    {
        using var game = new TestGame(carol: new());
        var altar = (Permanent)game.Place(game.Alice, "Phyrexian Altar");
        var bears = game.Place(game.Alice, "Grizzly Bears");
        await TakeWithConscripts(game, game.Bob, altar);

        Assert.False(Mana(altar, "R").CanActivate());
        await Use(game, game.Bob, altar, "R");
        Assert.True(game.Bob.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Validates("Heritage Druid", 1)]
    public async Task StolenDruid_PaymentOffersOnlyItsControllersElves(bool bobHasElves)
    {
        using var game = new TestGame(carol: new());
        var druid = (Permanent)game.Place(game.Alice, "Heritage Druid");
        var aliceElves = PlaceElves(game, game.Alice, bobHasElves ? 2 : 3);
        var bobElves = PlaceElves(game, game.Bob, bobHasElves ? 2 : 0);
        var carolElf = (Permanent)game.Place(game.Carol, "Llanowar Elves");
        var spell = game.Place(game.Bob, "Llanowar Tribe", ZoneType.Hand);

        await CastAndResolve(game, game.Bob, "Malevolent Whispers", "3R", druid);
        Assert.Same(game.Bob, druid.Controller);
        var offered = new List<ManaAbilityOffer>();
        var asked = false;
        game.Script(game.Bob).QueueMana(request =>
        {
            asked = true;
            offered.AddRange(request.Abilities);
            return bobHasElves ? request.AnswerFrom([druid]) : PaymentAnswer.Proposed;
        });
        // Untapped Elvish Visionaries are the only possible fodder alongside the Druid.
        Assert.True(druid.HasSummoningSickness);
        Assert.Equal(bobHasElves, await game.CastAsync(game.Bob, spell));
        Assert.True(asked);
        if (!bobHasElves)
        {
            Assert.DoesNotContain(offered, a => a.Source == druid);
            Assert.Equal(ZoneType.Hand, spell.Zone);
            Assert.False(druid.IsTapped);
        }
        else
        {
            var source = Assert.Single(offered);
            Assert.Same(druid, source.Source);
            Assert.Equal(ZoneType.Stack, spell.Zone);
            Assert.All(bobElves.Append(druid), elf => Assert.True(elf.IsTapped));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, spell.Zone);
        }
        Assert.All(aliceElves.Append(carolElf), elf => Assert.False(elf.IsTapped));
        Assert.True(game.Bob.ManaPool.IsEmpty);
    }

    [Fact]
    public async Task UntilEndOfTurnControl_AltersWhichSeatCanActivateAgain()
    {
        using var game = new TestGame(carol: new());
        var druid = (Permanent)game.Place(game.Alice, "Heritage Druid");
        var aliceElves = PlaceElves(game, game.Alice, 3);
        var bobElves = PlaceElves(game, game.Bob, 2);
        await CastAndResolve(game, game.Bob, "Malevolent Whispers", "3R", druid);
        var spell = game.Place(game.Bob, "Llanowar Tribe", ZoneType.Hand);
        game.Script(game.Bob).QueueManaFrom(druid);
        Assert.True(await game.CastAsync(game.Bob, spell));
        await game.ResolveAsync();
        Assert.All(bobElves, elf => Assert.True(elf.IsTapped));

        await game.PlayOnAsync(game.Bob, 1, 1);
        Assert.Same(game.Alice, druid.Controller);
        Assert.Same(game.Alice, Mana(druid, "GGG").Controller);
        foreach (var elf in bobElves) elf.Untap();
        await Use(game, game.Bob, druid, "GGG");
        Assert.True(game.Bob.ManaPool.IsEmpty);
        Assert.All(bobElves, elf => Assert.False(elf.IsTapped));
        Assert.True(await Use(game, game.Alice, druid, "GGG"));
        Assert.Equal(3, game.Alice.ManaPool.Green);
        Assert.All(aliceElves, elf => Assert.True(elf.IsTapped));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotCastsBolt_BySacrificingItsOwnCreatureToStolenAltar(bool ownerHasCreature)
    {
        using var game = new TestGame(carol: new());
        var altar = (Permanent)game.Place(game.Alice, "Phyrexian Altar");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var ownerCreature = ownerHasCreature ? game.Place(game.Alice, "Darksteel Myr") : null;
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.Place(game.Bob, "Mountain", ZoneType.Library);
        await TakeWithConscripts(game, game.Bob, altar);
        game.SetAgent(game.Bob, new HeuristicBotAgent());
        using var faults = EngineDiagnostics.Collect();
        var refusals = new List<Majik.Core.Decisions.RefusedAnswer>();
        game.Services.Decisions.Refused += refusals.Add;

        await game.PlayOnAsync(game.Bob, 1, 1);

        Assert.Empty(faults.Faults);
        Assert.Empty(refusals);
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
        Assert.Equal(ZoneType.Graveyard, bears.Zone);
        if (ownerCreature is not null) Assert.Equal(ZoneType.Battlefield, ownerCreature.Zone);
    }

    [Fact]
    public async Task SculptingSteelCopy_PaysWithItsNewControllersCreature()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, "Phyrexian Altar");
        var bobCreature = game.Place(game.Bob, "Ornithopter");
        var carolCreature = game.Place(game.Carol, "Grizzly Bears");
        game.Script(game.Bob).QueueFromPile(original);
        var copy = (Permanent)await CastAndResolve(game, game.Bob, "Sculpting Steel", "3");
        await TakeWithConscripts(game, game.Carol, copy);

        Assert.True(await Use(game, game.Carol, copy, "R"));
        Assert.Equal(1, game.Carol.ManaPool.Red);
        Assert.Equal(ZoneType.Graveyard, carolCreature.Zone);
        Assert.Equal(ZoneType.Battlefield, bobCreature.Zone);
        Assert.Same(game.Alice, original.Controller);
    }

    [Fact]
    public async Task CloneOfDruid_PaysWithItsNewControllersElves()
    {
        using var game = new TestGame(carol: new());
        var original = (Permanent)game.Place(game.Alice, "Heritage Druid");
        var bobElves = PlaceElves(game, game.Bob, 2);
        var carolElves = PlaceElves(game, game.Carol, 2);
        game.Script(game.Bob).QueueFromPile(original);
        var copy = (Permanent)await CastAndResolve(game, game.Bob, "Clone", "3U");
        await CastAndResolve(game, game.Carol, "Malevolent Whispers", "3R", copy);

        Assert.True(await Use(game, game.Carol, copy, "GGG"));
        Assert.Equal(3, game.Carol.ManaPool.Green);
        Assert.All(carolElves.Append(copy), elf => Assert.True(elf.IsTapped));
        Assert.All(bobElves.Append(original), elf => Assert.False(elf.IsTapped));
    }

    [Theory]
    [InlineData("Springleaf Drum")]
    [InlineData("Holdout Settlement")]
    [Validates("Springleaf Drum", 1)]
    [Validates("Holdout Settlement", 2)]
    public async Task StolenTapSource_CanTapASummoningSickCreature(string name)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        var aliceCreature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var bobCreature = (Permanent)game.Enter(game.Bob, "Grizzly Bears");
        await TakeWithConscripts(game, game.Bob, source);
        Assert.True(bobCreature.HasSummoningSickness);

        Assert.True(await Use(game, game.Bob, source, "R"));
        Assert.True(source.IsTapped);
        Assert.True(bobCreature.IsTapped);
        Assert.False(aliceCreature.IsTapped);
        Assert.Equal(1, game.Bob.ManaPool.Red);
    }

    [Fact]
    [Validates("Gilded Goose", 4)]
    public async Task StolenGoose_FundsRebirthWithOneFood_AndAnotherFoodPaysTheSpellCost()
    {
        using var game = new TestGame(carol: new());
        var goose = (Permanent)game.Place(game.Alice, "Gilded Goose");
        var carolFood = game.Place(game.Carol, TokenFactory.CreateFood(game.Carol));
        var foodForMana = game.Place(game.Bob, TokenFactory.CreateFood(game.Bob));
        var foodForSpell = game.Place(game.Bob, TokenFactory.CreateFood(game.Bob));
        var rebirth = game.Place(game.Bob, "Kuldotha Rebirth", ZoneType.Hand);
        await CastAndResolve(game, game.Bob, "Malevolent Whispers", "3R", goose);
        game.Script(game.Bob).QueueManaFrom(goose);
        game.Script(game.Bob).QueueChoice(candidates =>
        {
            Assert.Contains(foodForMana, candidates);
            Assert.Contains(foodForSpell, candidates);
            Assert.DoesNotContain(carolFood, candidates);
            return [foodForMana];
        });
        game.Script(game.Bob).QueueChoice(candidates =>
        {
            Assert.Same(foodForSpell, Assert.Single(candidates));
            return [foodForSpell];
        });

        Assert.True(await game.CastAsync(game.Bob, rebirth));
        Assert.True(goose.IsTapped);
        Assert.NotEqual(ZoneType.Battlefield, foodForMana.Zone);
        Assert.NotEqual(ZoneType.Battlefield, foodForSpell.Zone);
        Assert.Equal(ZoneType.Battlefield, carolFood.Zone);
        await game.ResolveAsync();
        Assert.Equal(3, game.Bob.Zones.Battlefield.GetCards().Count(c => c.Name == "Goblin Token"));
    }

    [Fact]
    public async Task ForkedAltar_SacrificesOnlyInTheFork()
    {
        using var game = new TestGame(carol: new());
        var altar = (Permanent)game.Place(game.Alice, "Phyrexian Altar");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        await TakeWithConscripts(game, game.Bob, altar);
        var fork = SandboxGame.From(game.Players, new GameRandom(9), _ => new ScriptedAgent { PlainAnswers = true });
        var bob = fork.State.PlayerFor(game.Bob);
        var source = (Permanent)fork.State.CardMap[altar.InstanceId];
        var ability = Mana(source, "R");
        Assert.NotSame(((ManaAbility)Mana(altar, "R")).ExtraCost!.Component, ((ManaAbility)ability).ExtraCost!.Component);
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(bob, 1, StepStateType.PreCombatMain);
            Assert.True(await fork.Driver.ActAsync(bob, new PriorityAction.ActivateManaAbility(source, ability)));
        }

        Assert.Contains(fork.State.CardMap[bears.InstanceId], bob.Zones.Graveyard.GetCards());
        Assert.Equal(1, bob.ManaPool.Red);
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.True(game.Bob.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData("Skirk Prospector", "Mogg Fanatic", "R")]
    [InlineData("Urza, Lord High Artificer", "Ornithopter", "U")]
    [InlineData("Phyrexian Tower", "Grizzly Bears", "BB")]
    [Validates("Skirk Prospector", 1)]
    [Validates("Urza, Lord High Artificer", 2)]
    [Validates("Phyrexian Tower", 2)]
    public async Task StolenManaSource_PaysWithItsControllersPermanent(string name, string fodder, string mana)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name);
        var aliceFodder = (Permanent)game.Place(game.Alice, fodder);
        var bobFodder = (Permanent)game.Place(game.Bob, fodder);
        await TakeWithConscripts(game, game.Bob, source);
        game.Script(game.Bob).QueueChoice(candidates =>
        {
            Assert.Contains(bobFodder, candidates);
            Assert.DoesNotContain(aliceFodder, candidates);
            return [bobFodder];
        });

        Assert.True(await Use(game, game.Bob, source, mana));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse(mana)), game.Bob.ManaPool.Counts);
        Assert.Equal(ZoneType.Battlefield, aliceFodder.Zone);
        Assert.False(aliceFodder.IsTapped);
        if (name.StartsWith("Urza", StringComparison.Ordinal))
            Assert.True(bobFodder.IsTapped);
        else
            Assert.Equal(ZoneType.Graveyard, bobFodder.Zone);
        Assert.Equal(name == "Phyrexian Tower", source.IsTapped);
    }

    [Fact]
    public async Task StolenAtog_SacrificesItsControllersArtifact()
    {
        using var game = new TestGame(carol: new());
        var atog = (Permanent)game.Place(game.Alice, "Atog");
        var aliceArtifact = game.Place(game.Alice, "Ornithopter");
        var bobArtifact = game.Place(game.Bob, "Ornithopter");
        await CastAndResolve(game, game.Bob, "Malevolent Whispers", "3R", atog);

        Assert.True(await game.ActivateAsync(game.Bob, Assert.Single(atog.EffectiveAbilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bobArtifact.Zone);
        Assert.Equal(ZoneType.Battlefield, aliceArtifact.Zone);
        Assert.Equal(5, atog.GetEffectivePower()); // Malevolent Whispers and Atog each give +2 power.
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AltarFollowsTheRulesWhenItsOwnerOrControllerConcedes(bool ownerLeaves)
    {
        var table = AltarTable();
        using var facade = table.Facade;
        var altar = table.In(table.Alice, ZoneType.Battlefield, "Phyrexian Altar");
        var bolt = table.In(table.Bob, ZoneType.Hand, "Lightning Bolt");
        var aliceBears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var (prompts, subscription) = Observe(facade);
        using var unsubscribe = subscription;
        var priority = await StealThroughFacade(table, altar, prompts);
        Assert.Equal(table.Bob.Id, priority.PlayerId);

        var departing = ownerLeaves ? table.Alice : table.Bob;
        await facade.ConcedeAsync(departing.Id).WaitAsync(HangGuard.Bound);
        Assert.True(departing.HasLost);
        if (ownerLeaves)
        {
            Assert.DoesNotContain(altar, table.Bob.Zones.Battlefield.GetCards());
            Assert.NotEqual(ZoneType.Battlefield, altar.Zone);
            await PassUntil(facade, prompts, p => p.PlayerId == table.Bob.Id && p.LegalActions is not null);
            await Send(facade, table.Bob, LiveTable.Cast(bolt));
            var targets = await NextAfter(prompts, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
            Assert.Equal(table.Bob.Id, targets.PlayerId);
            await Send(facade, table.Bob, new ChooseTargetsCommand([table.Carol.Id]));
            var payment = await NextAfter(prompts, p => p.ManaPayment is not null);
            Assert.Equal(table.Bob.Id, payment.PlayerId);
            Assert.NotEmpty(payment.ManaPayment!.PayableSources!);
            Assert.DoesNotContain(payment.ManaPayment.PayableSources!, s => s.PermanentId == altar.InstanceId);
            await Send(facade, table.Bob, new ChooseManaCommand([]));
            Assert.Equal(ZoneType.Stack, bolt.Zone);
        }
        else
        {
            Assert.Same(table.Alice, altar.Controller);
            await PassUntil(facade, prompts, p => p.PlayerId == table.Alice.Id && p.LegalActions is not null);
            await Send(facade, table.Alice, new ActivateManaAbilityCommand(altar.InstanceId, "R"));
            var choice = await NextAfter(prompts, p => p.ChoiceView is not null);
            Assert.Equal(table.Alice.Id, choice.PlayerId);
            await Send(facade, table.Alice, new ChoiceCommand(choice.ChoiceView!.Kind, [aliceBears.InstanceId]));
            Assert.Equal(ZoneType.Graveyard, aliceBears.Zone);
            Assert.Equal(1, table.Alice.ManaPool.Red);
        }
    }

    [Fact]
    public async Task SavedAndReplayedAltar_StillUsesTheControllerForItsNextActivation()
    {
        var table = AltarTable();
        using var facade = table.Facade;
        var altar = table.In(table.Alice, ZoneType.Battlefield, "Phyrexian Altar");
        var bears = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var (prompts, subscription) = Observe(facade);
        using var unsubscribe = subscription;
        await StealThroughFacade(table, altar, prompts);
        await PayWithAltar(facade, prompts, table.Bob, altar, bears);

        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!,
            () => AltarTable().Facade).WaitAsync(HangGuard.Bound);
        var bob = replay.Seats[1];
        Assert.Contains(bob.Zones.Graveyard.GetCards(), c => c.Name == "Grizzly Bears");
        Assert.Equal(1, bob.ManaPool.Red);
        var stolen = Assert.Single(bob.Zones.Battlefield.GetCards(), c => c.Name == "Phyrexian Altar");
        Assert.Same(replay.Seats[0], stolen.Owner);
        var conscripts = Assert.Single(bob.Zones.Battlefield.GetCards(), c => c.Name == "Zealous Conscripts");
        var (replayPrompts, replaySubscription) = Observe(replay);
        using var unsubscribeReplay = replaySubscription;
        await PayWithAltar(replay, replayPrompts, bob, stolen, conscripts);
        Assert.Equal(2, bob.ManaPool.Red);
        Assert.Contains(bob.Zones.Graveyard.GetCards(), c => c.Name == "Zealous Conscripts");
        Assert.Contains(replay.Seats[0].Zones.Battlefield.GetCards(), c => c.Name == "Grizzly Bears");
    }

    private static LiveTable AltarTable() => LiveTable.Create(
        new Seat(Battlefield: ["Phyrexian Altar", "Grizzly Bears", "Ornithopter"]),
        new Seat(Hand: ["Zealous Conscripts", "Lightning Bolt"], Battlefield:
            ["Grizzly Bears", "Ornithopter", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain"]),
        new Seat(Battlefield: ["Grizzly Bears"]));

    private static async Task<PromptDto> StealThroughFacade(LiveTable table, ICard target, ChannelReader<PromptDto> prompts)
    {
        var facade = table.Facade;
        await facade.StartFullGameAsync(firstPlayerSlot: 1, rng: new GameRandom(19)).WaitAsync(HangGuard.Bound);
        await PassUntil(facade, prompts, p => p.LegalActions is not null && p.PlayerId == table.Bob.Id && facade.CurrentPhase == StepStateType.PreCombatMain);
        await Send(facade, table.Bob, LiveTable.Cast(table.In(table.Bob, ZoneType.Hand, "Zealous Conscripts")));
        await NextAfter(prompts, p => p.ManaPayment is not null);
        await Send(facade, table.Bob, new ChooseManaCommand([]));
        var trigger = await PassUntil(facade, prompts, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        Assert.Equal(table.Bob.Id, trigger.PlayerId);
        await Send(facade, table.Bob, new ChooseTargetsCommand([target.InstanceId]));
        return await PassUntil(facade, prompts, p => target.Controller == table.Bob && p.PlayerId == table.Bob.Id);
    }

    private static async Task PayWithAltar(GameFacade facade, ChannelReader<PromptDto> prompts, Player payer, ICard altar, ICard fodder)
    {
        await Send(facade, payer, new ActivateManaAbilityCommand(altar.InstanceId, "R"));
        var choice = await NextAfter(prompts, p => p.ChoiceView is not null);
        Assert.Equal(payer.Id, choice.PlayerId);
        Assert.Contains(choice.Candidates!, c => c.InstanceId == fodder.InstanceId);
        Assert.All(choice.Candidates!, c => Assert.Contains(payer.Zones.Battlefield.GetCards(), p => p.InstanceId == c.InstanceId));
        await Send(facade, payer, new ChoiceCommand(choice.ChoiceView!.Kind, [fodder.InstanceId]));
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
    }

    private static (ChannelReader<PromptDto>, IDisposable) Observe(GameFacade facade)
    {
        var channel = Channel.CreateUnbounded<PromptDto>();
        return (channel.Reader, facade.SubscribePrompts(p => channel.Writer.TryWrite(p)));
    }

    private static Task Send(GameFacade facade, Player payer, GameCommand command) =>
        facade.SubmitAsync(command with { PlayerId = payer.Id }).WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> NextAfter(ChannelReader<PromptDto> prompts, Func<PromptDto, bool> condition)
    {
        using var timeout = new CancellationTokenSource(HangGuard.Bound);
        while (true)
        {
            var prompt = await prompts.ReadAsync(timeout.Token);
            if (condition(prompt)) return prompt;
        }
    }

    private static async Task<PromptDto> PassUntil(GameFacade facade, ChannelReader<PromptDto> prompts, Func<PromptDto, bool> condition)
    {
        using var timeout = new CancellationTokenSource(HangGuard.Bound);
        while (true)
        {
            var prompt = await prompts.ReadAsync(timeout.Token);
            if (condition(prompt)) return prompt;
            GameCommand answer = prompt.ExpectedKinds.Contains(nameof(MulliganCommand))
                ? new MulliganCommand(true)
                : new PassPriorityCommand();
            await facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(timeout.Token);
        }
    }

    private static Permanent[] PlaceElves(TestGame game, Player player, int number) =>
        Enumerable.Range(0, number).Select(_ => (Permanent)game.Place(player, "Elvish Visionary")).ToArray();

    private static Task<bool> Use(TestGame game, Player player, Permanent source, string mana) =>
        game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, Mana(source, mana)));

    private static IManaAbility Mana(Permanent source, string mana) =>
        Assert.Single(source.EffectiveAbilities.OfType<IManaAbility>(), a => a.ManaGenerated == ManaCost.Parse(mana));

    private static async Task<Card> CastAndResolve(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        game.SetTurn(player);
        var spell = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        Assert.True(await game.CastAsync(player, spell, targets));
        await game.ResolveAsync();
        return spell;
    }

    private static async Task TakeWithConscripts(TestGame game, Player player, Permanent target)
    {
        game.Script(player).QueueTargets([target]);
        var conscripts = await CastAndResolve(game, player, "Zealous Conscripts", "4R");
        Assert.Same(player, target.Controller);
        // Remove the Conscripts so it cannot pay the sacrifice or tap cost under test.
        game.Leave(conscripts, ZoneType.Exile);
        Assert.Same(player, target.Controller);
    }
}
