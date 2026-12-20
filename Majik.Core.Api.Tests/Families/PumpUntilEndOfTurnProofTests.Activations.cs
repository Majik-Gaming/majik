using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PumpUntilEndOfTurnProofTests
{
    private const string Team = PumpUntilEndOfTurnFamily.Team;
    private const string LimitedSelf = PumpUntilEndOfTurnFamily.LimitedSelf;
    private const string FixedSelfPower = PumpUntilEndOfTurnFamily.FixedSelfPower;
    private const string FixedSelfToughness = PumpUntilEndOfTurnFamily.FixedSelfToughness;
    private const string Hellkite = "Steel Hellkite";
    private const string Parapet = "Parapet Watchers";
    private const string Standard = "Leonin Sun Standard";
    private const string Rootwalla = "Rootwalla";
    private const string Blazing = "Blazing Rootwalla";

    private static readonly string[] ExpectedTeam =
    [
        "Akroan Phalanx", "Ambush Paratrooper", "Charismatic Vanguard", "Cliffside Lookout", "Dawnwing Marshal",
        "Dual-Sun Adepts", "Lavafume Invoker", Standard, "Sea Gate Banneret", "Timid Shieldbearer", "Warren Elder", "Water Tribe Captain",
    ];

    private static readonly string[] ExpectedLimited =
    [
        "Boreal Centaur", "Darkthicket Wolf", "Frilled Oculus", "Frilled Sandwalla", "Frostwalla", "Ghor-Clan Bloodscale",
        "Knight of the Skyward Eye", "Kraven's Cats", "Mindful Biomancer", Rootwalla, "Setessan Griffin", "Snarling Wolf",
        "Twinblade Slasher", "Viashino Slaughtermaster",
    ];

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Team)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = LimitedSelf)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = FixedSelfPower)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = FixedSelfToughness)]
    public Task StolenSourcesStillUseTheRightObjectAndController() => SweepActivations(Variant.ControlChange);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Team)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = LimitedSelf)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = FixedSelfPower)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = FixedSelfToughness)]
    public Task ThirdSeatCanActivateItsOwnAbilities() => SweepActivations(Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Team)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = LimitedSelf)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = FixedSelfPower)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = FixedSelfToughness)]
    public Task TokenCopiesHaveTheirOwnActivations() => SweepActivations(Variant.Copy);

    private async Task SweepActivations(Variant variant)
    {
        var proof = new PumpUntilEndOfTurnProof();
        foreach (var partition in new[] { Team, LimitedSelf, FixedSelfPower, FixedSelfToughness })
            await proof.Sweep(partition, variant, (name, v) => PlayActivation(name, v, partition), output,
                (name, v) => PlayActivation(name, v, partition, omitLine: true));
    }

    private static async Task PlayActivation(string name, Variant variant, string partition, bool omitLine = false)
    {
        var readings = Reader.LinesOf(name).Select(line => line.Reading)
            .Where(reading => PumpUntilEndOfTurnProof.Partition(reading) == partition).GroupBy(reading => reading).ToArray();
        readings.Should().NotBeEmpty();
        foreach (var reading in readings)
        {
            var count = reading.Count();
            for (var occurrence = 0; occurrence < count; occurrence++)
                await PlayActivation(name, variant, partition, reading.Key, occurrence, count, omitLine);
        }
    }

    private static async Task PlayActivation(string name, Variant variant, string partition, LineReading reading,
        int occurrence, int count, bool omitLine)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(name);
        var limited = partition == LimitedSelf;
        var self = partition != Team;
        var repeated = PumpUntilEndOfTurnFamily.IsUnrestrictedSelf(partition);
        var ally = game.Place(table.You, "Hill Giant");
        var opponent = game.Place(table.Foe, "Grizzly Bears");
        var affected = self ? source : (Permanent)ally;
        var (p, t) = Stats(affected);
        var (power, toughness) = PumpUntilEndOfTurnProof.Amounts(reading);
        var abilities = PumpAbilities(source, reading);
        abilities.Should().HaveCount(count);
        var ability = abilities[occurrence];
        ability.OnceEachTurn.Should().Be(limited);
        if (omitLine) source.RemoveAbility(ability);
        var before = Snapshot.Of(game);
        await PayAndActivate(game, table.You, ability, reading);
        Stats(affected).Should().Be((p, t));
        game.Services.Stack.Count.Should().Be(1);
        // CR 602.5b: spent as it is activated, so also in response to itself, and still after it resolves.
        if (limited) await RefusesAnotherUse(game, table.You, ability, reading);
        if (repeated)
        {
            await PayAndActivate(game, table.You, ability, reading);
            game.Services.Stack.Count.Should().Be(2);
        }
        await game.ResolveAsync();
        var uses = repeated ? 2 : 1;
        Stats(affected).Should().Be((p + uses * power, t + uses * toughness));
        if (limited) await RefusesAnotherUse(game, table.You, ability, reading);
        Stats((Permanent)opponent).Should().Be((2, 2));
        if (self) Stats((Permanent)ally).Should().Be((3, 3));
        if (variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 0, 1);
        // CR 514.2: the fixed self pump also expires on an opponent's turn.
        await game.RunTurnAsync(repeated ? table.Foe : table.Active);
        Stats(affected).Should().Be((p, t));
    }

    private static async Task RefusesAnotherUse(TestGame game, Player player, ActivatedAbility ability, LineReading reading)
    {
        var stack = game.Services.Stack.Count;
        var units = ManaPayment.Pay(reading.Parameters.Split(';')[3], 0, 0).Units;
        ManaPayment.Add(game, player, units);
        var mana = player.ManaPool.Total;
        (await game.ActivateAsync(player, ability)).Should().BeFalse();
        player.ManaPool.Total.Should().Be(mana).And.BePositive();
        game.Services.Stack.Count.Should().Be(stack);
        player.EmptyManaPool();
    }

    // CR 602.5b: once belongs to the object and the successful activation, including one later countered.
    [Fact]
    public async Task ControlChangeAndCounteringLeaveTheOnceLimitSpent()
    {
        using var game = Table.New(Variant.ThreeSeats);
        var source = (Permanent)game.Place(game.Alice, Rootwalla);
        var reading = Reading(Rootwalla);
        var ability = PumpAbility(source, reading);
        await PayAndActivate(game, game.Alice, source, reading);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        game.AddMana(game.Carol, "1G");
        (await game.ActivateAsync(game.Carol, ability)).Should().BeFalse();
        game.Carol.ManaPool.Total.Should().Be(2);
        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Stats(source).Should().Be((2, 2));
        (await game.ActivateAsync(game.Carol, ability)).Should().BeFalse();
        game.Carol.ManaPool.Total.Should().Be(2);
        game.Carol.EmptyManaPool();
        game.SetTurn(game.Bob, turn: 2);
        await PayAndActivate(game, game.Carol, source, reading);
        await game.ResolveAsync();
        Stats(source).Should().Be((4, 4));
    }

    [Theory]
    [InlineData("Boreal Centaur")]
    [InlineData("Frostwalla")]
    [InlineData("Stalking Drone")]
    public async Task WrongManaConsumesNeitherManaNorTheUse(string name)
    {
        using var game = Table.New();
        var reading = Reading(name);
        var source = (Creature)game.Place(game.Alice, name);
        var cost = reading.Parameters.Split(';')[3];
        await SelfPtTradeProofTests.RefusesOtherMana(game, game.Alice, source, PumpAbility(source, reading), cost,
            ManaPayment.Pay(cost, 0, 0).Units);
        await PayAndActivate(game, game.Alice, source, reading);
        await game.ResolveAsync();
        PumpAbility(source, reading).IsUsedUpOnTurn(1).Should().BeTrue();
    }

    [Theory]
    [InlineData(Blazing, false)]
    [InlineData(Blazing, true)]
    [InlineData(Hellkite, false)]
    [InlineData(Hellkite, true)]
    [InlineData(Parapet, false)]
    [InlineData(Parapet, true)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = LimitedSelf)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = LimitedSelf)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = FixedSelfPower)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = FixedSelfPower)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = FixedSelfToughness)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = FixedSelfToughness)]
    public async Task TheReturningCreatureIsANewObject(string name, bool redirect)
    {
        using var game = Table.New();
        var card = (Permanent)game.Place(game.Alice, name);
        var reading = Reading(name);
        var original = card.Ref;
        var (power, toughness) = Stats(card);
        var (boostPower, boostToughness) = PumpUntilEndOfTurnProof.Amounts(reading);
        await PayAndActivate(game, game.Alice, card, reading);
        game.Leave(card, ZoneType.Exile);
        if (redirect)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => intent.Card == card && intent.ToZone == ZoneType.Battlefield,
                (intent, _) => intent with { ToZone = ZoneType.Graveyard }, oneShot: true));
        game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();
        card.Zone.Should().Be(redirect ? ZoneType.Graveyard : ZoneType.Battlefield);
        card.Ref.Should().NotBe(original);
        Stats(card).Should().Be((power, toughness));
        if (redirect) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Battlefield);
        card.Zone.Should().Be(ZoneType.Battlefield);
        await PayAndActivate(game, game.Alice, card, reading);
        await game.ResolveAsync();
        Stats(card).Should().Be((power + boostPower, toughness + boostToughness));
    }

    [Fact]
    [Validates(Blazing, 2)]
    public async Task BlazingRootwallaCanStillBeCastForMadnessZero()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var rootwalla = game.Place(game.Alice, Blazing, ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(rootwalla);
        await game.EnterAsync(game.Alice, "Fear of Missing Out");
        await game.ResolveAsync();
        rootwalla.Zone.Should().Be(ZoneType.Exile);
        rootwalla.RuntimeExileCastIsMadness.Should().BeTrue();
        var cost = rootwalla.RuntimeExileCastCost!;
        cost.ToBraceString().Should().Be("{0}");
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(rootwalla, [],
            AlternativeCost: new ExileCastAlternativeCost("Madness", cost))))
            .Should().BeTrue();
        await game.ResolveAsync();
        rootwalla.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 109.5, 113.7a, 400.7, 611.2c: choose the affected objects once, as the ability resolves.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Team)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Team)]
    public async Task TeamWithoutItsSourceKeepsExactlyTheCreaturesItsActivatorControlledOnResolution()
    {
        using var game = Table.New(Variant.ThreeSeats);
        var source = (Permanent)game.Place(game.Carol, Standard);
        var stolen = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var lost = (Permanent)game.Place(game.Carol, "Hill Giant");
        var redirected = (Permanent)game.Place(game.Carol, "Grizzly Bears", ZoneType.Hand);
        var land = (Permanent)game.Place(game.Carol, "Mutavault");
        game.AddMana(game.Carol, "1");
        (await game.ActivateAsync(game.Carol, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        await PayAndActivate(game, game.Carol, source, Reading(Standard));
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Carol));
        game.Services.Effects.Register(ControlEffects.Gain(lost, game.Bob));
        EffectDef.GrantKeywords.GrantTo(stolen, "shroud");
        var early = await game.EnterAsync(game.Carol, "Hill Giant");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.Card == redirected && intent.ToZone == ZoneType.Battlefield,
            (intent, _) => intent with { ToZone = ZoneType.Exile }, oneShot: true));
        game.Services.Zones.MoveCard(redirected, ZoneType.Hand, ZoneType.Battlefield);
        redirected.Zone.Should().Be(ZoneType.Exile);
        game.Leave(source, ZoneType.Exile);
        var before = Snapshot.Of(game);
        ((Creature)early).Power.Should().Be(3);
        await game.ResolveAsync();
        Stats(stolen).Should().Be((3, 3));
        Stats(lost).Should().Be((3, 3));
        Stats(land).Should().Be((3, 3));
        Stats((Permanent)early).Should().Be((4, 4));
        ScenarioKit.Unchanged(before, Snapshot.Of(game), 0, 1);
        var late = await game.EnterAsync(game.Carol, "Grizzly Bears");
        ((Creature)late).Power.Should().Be(2);
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        Stats(stolen).Should().Be((3, 3));
        game.Leave(stolen, ZoneType.Exile);
        game.Services.Zones.MoveCard(stolen, ZoneType.Exile, ZoneType.Battlefield);
        Stats(stolen).Should().Be((2, 2));
        game.Services.Zones.MoveCard(redirected, ZoneType.Exile, ZoneType.Battlefield);
        Stats(redirected).Should().Be((2, 2));
    }

    [Theory]
    [InlineData(Standard)]
    [InlineData(Rootwalla)]
    [InlineData(Hellkite)]
    [InlineData(Parapet)]
    public async Task CopyingTheActivationNeverPaysOrUsesAnActivation(string name)
    {
        using var game = Table.New(Variant.ThreeSeats);
        game.SetTurn(game.Bob);
        var source = (Permanent)game.Place(game.Alice, name);
        var aliceBear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var carolBear = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var (p, t) = Stats(source);
        var reading = Reading(name);
        var (power, toughness) = PumpUntilEndOfTurnProof.Amounts(reading);
        var partition = PumpUntilEndOfTurnProof.Partition(reading);
        var self = partition != Team;
        await PayAndActivate(game, game.Alice, source, reading);
        var stack = game.Services.Stack;
        OntoTheStack.CopyActivation(stack, (StackActivation)stack.Top!, game.Carol, game.Services.EventBus);
        await game.ResolveAsync();
        game.Carol.ManaPool.Total.Should().Be(0);
        Stats(aliceBear).Should().Be(self ? (2, 2) : (3, 3));
        Stats(carolBear).Should().Be(self ? (2, 2) : (3, 3));
        if (!self) return;
        Stats(source).Should().Be((p + 2 * power, t + 2 * toughness));
        var ability = PumpAbility(source, reading);
        ability.IsUsedUpOnTurn(1).Should().Be(partition == LimitedSelf);
        if (partition == LimitedSelf) source.TimesActivatedOnTurn(ability.Label!, 1).Should().Be(1);
        var token = TokenFactory.CreateCopies(source, game.Alice, 1, game.Services.Zones).Single();
        var clone = (Permanent)await ScenarioKit.Cast(game, game.Bob, "Clone", "3U");
        game.Script(game.Bob).QueueTargets([source]);
        await game.ResolveAsync();
        foreach (var copy in new[] { token, clone })
        {
            Stats(copy).Should().Be((p, t));
            await PayAndActivate(game, copy.Controller!, copy, reading);
        }
        await game.ResolveAsync();
        Stats(token).Should().Be((p + power, t + toughness));
        Stats(clone).Should().Be((p + power, t + toughness));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(64)]
    public async Task TwoTeamActivationsApplyOncePerEligibleCreatureAndExpireTogether(int size)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Standard);
        var reading = Reading(Standard);
        var army = Enumerable.Range(0, size).Select(i =>
        {
            var owned = game.Players[i % 3];
            var bear = (Permanent)game.Place(owned, "Grizzly Bears");
            if (owned != game.Alice) game.Services.Effects.Register(ControlEffects.Gain(bear, game.Alice));
            return bear;
        }).ToArray();
        var prior = game.Services.Effects.RegisteredEffects.Count;
        await PayAndActivate(game, game.Alice, source, reading);
        await PayAndActivate(game, game.Alice, source, reading);
        army.Select(Stats).Should().Equal(Enumerable.Repeat((2, 2), size));
        await game.ResolveAsync();
        army.Select(Stats).Should().Equal(Enumerable.Repeat((4, 4), size));
        game.Services.Effects.RegisteredEffects.Should().HaveCount(prior + 2 * size);
        await game.RunTurnAsync(game.Alice);
        game.Services.Effects.RegisteredEffects.Should().HaveCount(prior);
        army.Select(Stats).Should().Equal(Enumerable.Repeat((2, 2), size));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForksKeepTheLimitAndResolveOrExpireIndependently(bool resolved)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var card = (Permanent)game.Place(game.Alice, Rootwalla);
        var reading = Reading(Rootwalla);
        await PayAndActivate(game, game.Alice, card, reading);
        if (resolved) await game.ResolveAsync();
        var fork = SandboxGame.From(game.Players, new GameRandom(6003), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        var copied = (Permanent)fork.State.CardMap[card.InstanceId];
        PumpAbility(copied, reading).IsUsedUpOnTurn(1).Should().BeTrue();
        if (!resolved)
        {
            // #5533: the fork identifies a pending activation it cannot restore.
            var issue = fork.State.StackCopyIssues.Should().ContainSingle().Which;
            issue.Reasons.Should().Be(StackCopyReason.UnsupportedActivation);
            issue.EntryId.Should().Be(game.Services.Stack.TopEntryId!.Value);
            Assert.Throws<IncompleteStackCopyException>(() => fork.Driver);
            Stats(copied).Should().Be((2, 2));
            game.Services.Stack.Count.Should().Be(1);
            await game.ResolveAsync();
            Stats(card).Should().Be((4, 4));
            Stats(copied).Should().Be((2, 2));
            return;
        }
        fork.State.StackCopyIssues.Should().BeEmpty();
        using (fork.Driver.Open())
        {
            await fork.Driver.PriorityRoundAsync();
            Stats(copied).Should().Be((4, 4));
            await fork.Driver.RunTurnAsync(fork.State.Players[1], 2);
        }
        Stats(copied).Should().Be((2, 2));
        PumpAbility(copied, reading).IsUsedUpOnTurn(2).Should().BeFalse();
        Stats(card).Should().Be((4, 4));
        PumpAbility(card, reading).IsUsedUpOnTurn(1).Should().BeTrue();
        game.Services.Stack.Count.Should().Be(0);
    }

    [Fact]
    public async Task RemovingAnAbilityControllerEndsThatActivationWithoutChangingOtherSeats()
    {
        using var game = Table.New(Variant.ThreeSeats);
        var source = (Permanent)game.Place(game.Alice, Standard);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        await PayAndActivate(game, game.Carol, source, Reading(Standard));
        var before = Snapshot.Of(game);
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        game.Carol.HasLost.Should().BeTrue();
        game.Services.Stack.Count.Should().Be(0);
        Stats(bear).Should().Be((2, 2));
        source.Controller.Should().BeSameAs(game.Alice);
        ScenarioKit.Unchanged(before, Snapshot.Of(game), 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavingAndReplayingTheActivationPreservesTheTurnLedger(bool pending)
    {
        const int seed = 6003;
        static LiveTable Position() => LiveTable.Create(new Seat(Battlefield: [Rootwalla, "Forest", "Forest"]), new Seat());
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var card = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Rootwalla);
        var reading = Reading(Rootwalla);
        GameSnapshot? saved = null;
        string? atSave = null;
        string? afterCleanup = null;
        table.Observe = prompt =>
        {
            if (live.CurrentTurn == 2)
            {
                afterCleanup ??= StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
                return;
            }
            if (saved is not null || prompt.PlayerId != table.Alice.Id || !table.IsMain
                || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || table.StackCount != (pending ? 1 : 0) || !PumpAbility(card, reading).IsUsedUpOnTurn(1)) return;
            atSave = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
            saved = live.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(card.InstanceId, PumpAbility(card, reading).Id)), maxTurns: 2);
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        afterCleanup.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount).Should().Be(atSave);
        var rebuilt = restored.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == Rootwalla);
        PumpAbility(rebuilt, reading).IsUsedUpOnTurn(1).Should().BeTrue();
        Stats(rebuilt).Should().Be(pending ? (2, 2) : (4, 4));
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        while (restored.CurrentTurn == 1)
        {
            var command = prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand([]) : SnapshotReplayTests.NextCommand(restored, prompt);
            await restored.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (restored.CurrentTurn == 1 && restored.LiveStack.Count == 0)
                Stats(rebuilt).Should().Be((4, 4));
        }
        Stats(rebuilt).Should().Be((2, 2));
        PumpAbility(rebuilt, reading).IsUsedUpOnTurn(2).Should().BeFalse();
        StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount).Should().Be(afterCleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedHybridToughnessPumpsCanSaveTheCreatureFromLethalDamage(bool repeat)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        game.SetTurn(game.Bob);
        var card = (Permanent)game.Place(game.Alice, Parapet);
        var ability = PumpAbility(card, Reading(Parapet));
        Stats(card).Should().Be((2, 2));
        await ScenarioKit.Cast(game, game.Carol, "Lightning Bolt", "R", card);

        game.AddMana(game.Alice, "{W}");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        if (repeat)
        {
            game.AddMana(game.Alice, "{U}");
            (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
            game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        }
        await game.ResolveAsync();

        card.Zone.Should().Be(repeat ? ZoneType.Battlefield : ZoneType.Graveyard);
        if (repeat)
        {
            Stats(card).Should().Be((2, 4));
            await game.RunTurnAsync(game.Bob);
            card.Zone.Should().Be(ZoneType.Battlefield);
            Stats(card).Should().Be((2, 2));
        }
    }

    private static LineReading Reading(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        return PrintedLines.Of(row).Select(l => Reader.Read(row, l.RecordText)).OfType<LineReading>().Single();
    }

    internal static (int, int) Stats(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());

    internal static ActivatedAbility PumpAbility(Permanent source, LineReading reading)
        => PumpAbilities(source, reading).Should().ContainSingle().Which;

    internal static ActivatedAbility[] PumpAbilities(Permanent source, LineReading reading)
    {
        var frame = (ActivatedAbilityDef)Reader.Define(reading)!.Value.Single();
        var line = Reader.TryRender(reading)!;
        var label = reading.Rest is { } face ? line[(face.Length + 2)..] : line;
        var abilities = source.Abilities.OfType<ActivatedAbility>().Where(ability => ability.Definition is ActivatedAbilityDef installed
            && (installed with { SourceParagraph = null }) == frame && ability.Label == label).ToArray();
        abilities.Should().OnlyContain(ability => ability.TargetRequests.Count == frame.Targets.Count);
        return abilities;
    }

    private static Task PayAndActivate(TestGame game, Player player, Permanent source, LineReading reading) =>
        PayAndActivate(game, player, PumpAbility(source, reading), reading);

    private static async Task PayAndActivate(TestGame game, Player player, ActivatedAbility ability, LineReading reading)
    {
        ManaPayment.Add(game, player, ManaPayment.Pay(reading.Parameters.Split(';')[3], 0, 0).Units);
        (await game.ActivateAsync(player, ability)).Should().BeTrue();
        player.ManaPool.Total.Should().Be(0);
    }
}
