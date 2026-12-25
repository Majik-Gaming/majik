using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Activated damage where the rules are easy to get wrong (CR 113.7a, 115.4, 302.6, 602.2b, 608.2b, 608.2h,
/// 615, 702.15b, 702.16b, 702.90b): a source that left, protection, an illegal target, X, prevention, repeated
/// activations, and a saved and a copied game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("sources that left, protection, illegal targets, X, prevention, a saved and a copied game")]
public sealed class TargetedDamageActivationAdversarialTests
{
    private const int Seed = 350978310;

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static ActivatedAbility Only(Permanent source) => source.Abilities.OfType<ActivatedAbility>()
        .Single(a => a.Definition is not null && a is not IManaAbility);

    private static Permanent Equip(TestGame game, Player player, string equipment, Permanent creature)
    {
        var worn = (Permanent)game.Place(player, equipment);
        worn.AttachTo(creature);
        return worn;
    }

    private static void Move(TestGame game, Permanent permanent, ZoneType to = ZoneType.Graveyard)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard((Card)permanent, ZoneType.Battlefield, to);
    }

    // CR 113.7a, 608.2h, 702.15b, 702.2b: a source sacrificed as the cost deals the damage as it last existed.
    [Fact]
    public async Task ASourceSacrificedAsACost_KeepsItsLifelinkAndDeathtouch()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var fanatic = Put(game, game.Alice, "Mogg Fanatic");
        Equip(game, game.Alice, "Basilisk Collar", fanatic);
        var giant = Put(game, game.Bob, "Hill Giant");
        var life = game.Alice.LifeTotal;

        (await game.ActivateAsync(game.Alice, Only(fanatic), giant)).Should().BeTrue();
        fanatic.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Graveyard, "one deathtouch damage destroys it");
        game.Alice.LifeTotal.Should().Be(life + 1, "it had lifelink as it left");
    }

    // CR 702.90b, 608.2h: infect follows the source as it last existed.
    [Fact]
    public async Task ASourceSacrificedAsACost_KeepsItsInfect()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var fanatic = Put(game, game.Alice, "Mogg Fanatic");
        Equip(game, game.Alice, "Phyresis", fanatic);
        var life = game.Bob.LifeTotal;

        (await game.ActivateAsync(game.Alice, Only(fanatic), game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(life);
        game.Bob.PoisonCounters.Should().Be(1);
    }

    // CR 608.2h, 702.90c: infect of a source that left puts counters on a creature.
    [Fact]
    public async Task ASourceThatLeftInResponse_KeepsItsInfectAgainstACreature()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var sorcerer = Put(game, game.Alice, "Prodigal Sorcerer");
        Equip(game, game.Alice, "Phyresis", sorcerer);
        var giant = Put(game, game.Bob, "Hill Giant");

        (await game.ActivateAsync(game.Alice, Only(sorcerer), giant)).Should().BeTrue();
        Move(game, sorcerer);
        await game.ResolveAsync();

        giant.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
        giant.MarkedDamage.Should().Be(0);
    }

    // CR 608.2h, 702.16e: protection reads the colour of a sacrificed source.
    [Fact]
    public async Task ASourceSacrificedAsACost_KeepsItsColour()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var fanatic = Put(game, game.Alice, "Mogg Fanatic");
        var keeper = Put(game, game.Bob, "Keeper of Kookus");

        (await game.ActivateAsync(game.Alice, Only(fanatic), keeper)).Should().BeTrue();
        fanatic.Zone.Should().Be(ZoneType.Graveyard);
        game.AddMana(game.Bob, "R");
        (await game.ActivateAsync(game.Bob, Only(keeper))).Should().BeTrue();
        await game.ResolveAsync();

        keeper.Zone.Should().Be(ZoneType.Battlefield);
        keeper.MarkedDamage.Should().Be(0);
    }

    // CR 903.10a: only combat damage by a commander counts, and an ability's is not (CR 120.2b).
    [Fact]
    public async Task ACommandersAbility_DealsNoCommanderDamage()
    {
        using var game = new TestGame(new TestSeat(Commanders: ["Jeska, Warrior Adept"]), new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            format: GameFormat.Commander);
        game.SetTurn(game.Alice);
        var jeska = (Permanent)game.Alice.Zones.Command.GetCards().Single(c => c.Name == "Jeska, Warrior Adept");
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard((Card)jeska, ZoneType.Command, ZoneType.Battlefield, game.Alice);
        jeska.ClearSummoningSickness();
        var life = game.Bob.LifeTotal;

        (await game.ActivateAsync(game.Alice, Only(jeska), game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(life - 1);
        game.Game.Commanders!.CountedPairs.Should().BeEmpty();
    }

    // CR 601.2g, 602.2b: a land that is tapped or sacrificed for the cost does not also pay its mana, and {S} is snow mana.
    [Theory]
    [InlineData("Blighted Gorge", 4, "Mountain", false)]
    [InlineData("Blighted Gorge", 5, "Mountain", true)]
    [InlineData("Mouth of Ronom", 5, "Mountain", false)]
    [InlineData("Mouth of Ronom", 5, "Snow-Covered Mountain", true)]
    public async Task ALandDoesNotPayForItself(string name, int lands, string last, bool activated)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var land = Put(game, game.Alice, name);
        for (var i = 1; i < lands; i++) game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, last);
        var elves = Put(game, game.Bob, "Llanowar Elves");

        (await game.ActivateAsync(game.Alice, Only(land), elves)).Should().Be(activated);
    }

    // CR 608.2h: what the source had as it last existed, not before.
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ASourceThatLeftInResponse_DealsWithWhatItHadAsItLeft(bool keptLifelink, int gained)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var sorcerer = Put(game, game.Alice, "Prodigal Sorcerer");
        var collar = Equip(game, game.Alice, "Basilisk Collar", sorcerer);
        var (own, theirs) = (game.Alice.LifeTotal, game.Bob.LifeTotal);

        (await game.ActivateAsync(game.Alice, Only(sorcerer), game.Bob)).Should().BeTrue();
        if (!keptLifelink) Move(game, collar);
        Move(game, sorcerer);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(theirs - 1, "the ability is on the stack on its own (CR 113.7a)");
        game.Alice.LifeTotal.Should().Be(own + gained);
    }

    // CR 113.7a, 702.15b: the ability stays its activator's; the source's controller as damage is dealt gains the life.
    [Fact]
    public async Task ASourceTakenInResponse_GainsLifeForItsNewController()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var sorcerer = Put(game, game.Alice, "Prodigal Sorcerer");
        Equip(game, game.Alice, "Basilisk Collar", sorcerer);
        var (own, theirs) = (game.Alice.LifeTotal, game.Bob.LifeTotal);

        (await game.ActivateAsync(game.Alice, Only(sorcerer), game.Bob)).Should().BeTrue();
        using (game.Game.EnterScope()) sorcerer.ChangeController(game.Bob);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(own);
        game.Bob.LifeTotal.Should().Be(theirs - 1 + 1);
    }

    // CR 302.6: a {T} cost is not paid the turn the creature enters; haste lifts it; a sacrifice needs no untapping.
    [Theory]
    [InlineData("Prodigal Sorcerer", false)]
    [InlineData("Fanatical Firebrand", true)]
    [InlineData("Mogg Fanatic", true)]
    public async Task SummoningSickness_StopsOnlyATapCostWithoutHaste(string name, bool offered)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = (Permanent)await game.EnterAsync(game.Alice, name);

        (await game.ActivateAsync(game.Alice, Only(source), game.Bob)).Should().Be(offered);
    }

    // CR 702.16b: protection from the source's colour makes it no legal target; gained later it stops the damage.
    [Fact]
    public async Task ProtectionFromTheSourcesColour_IsNotATarget()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var hellkite = Put(game, game.Alice, "Shivan Hellkite");
        var knight = Put(game, game.Bob, "Silver Knight");
        game.AddMana(game.Alice, "1R");

        (await game.ActivateAsync(game.Alice, Only(hellkite), game.Bob)).Should().BeTrue();

        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().Contain(hellkite).And.NotContain(knight);
    }

    [Fact]
    public async Task ProtectionGainedInResponse_StopsTheDamage()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var hellkite = Put(game, game.Alice, "Shivan Hellkite");
        var keeper = Put(game, game.Bob, "Keeper of Kookus");
        game.AddMana(game.Alice, "1R");

        (await game.ActivateAsync(game.Alice, Only(hellkite), keeper)).Should().BeTrue();
        game.AddMana(game.Bob, "R");
        (await game.ActivateAsync(game.Bob, Only(keeper))).Should().BeTrue();
        await game.ResolveAsync();

        keeper.MarkedDamage.Should().Be(0);
    }

    // CR 115.4, 120.3: "any target" offers exactly creatures, players, planeswalkers and battles.
    [Fact]
    public async Task AnyTarget_OffersBattlesPlaneswalkersPlayersAndCreatures_AndNothingElse()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var sorcerer = Put(game, game.Alice, "Prodigal Sorcerer");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var jace = (Permanent)await game.EnterAsync(game.Bob, "Jace Beleren");
        var battle = (Permanent)await game.EnterAsync(game.Alice, "Invasion of Zendikar // Awakened Skyclave");
        await game.ResolveAsync();
        game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Forest");
        var defense = battle.Counters.Count(CounterType.Defense);

        (await game.ActivateAsync(game.Alice, Only(sorcerer), battle)).Should().BeTrue();
        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should()
            .BeEquivalentTo(new object[] { game.Alice, game.Bob, sorcerer, bears, jace, battle });
        await game.ResolveAsync();

        battle.Counters.Count(CounterType.Defense).Should().Be(defense - 1);
    }

    // CR 115.4, 120.3c: damage to a planeswalker removes loyalty counters.
    [Fact]
    public async Task DamageToAPlaneswalker_RemovesLoyalty()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var seal = Put(game, game.Alice, "Seal of Fire");
        var jace = (Permanent)await game.EnterAsync(game.Bob, "Jace Beleren");
        await game.ResolveAsync();
        var loyalty = jace.Counters.Count(CounterType.Loyalty);

        (await game.ActivateAsync(game.Alice, Only(seal), jace)).Should().BeTrue();
        await game.ResolveAsync();

        jace.Counters.Count(CounterType.Loyalty).Should().Be(loyalty - 2);
    }

    // CR 602.2b, 608.2b: the sacrifice stays paid when the target is gone on resolution, and nothing is dealt.
    [Fact]
    public async Task ATargetGoneOnResolution_TakesNothing_AndTheSacrificeStaysPaid()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bombardment = Put(game, game.Alice, "Goblin Bombardment");
        var fodder = Put(game, game.Alice, "Llanowar Elves");
        var giant = Put(game, game.Bob, "Hill Giant");
        var hits = game.Record<DamageDealtEvent>();

        game.Script(game.Alice).QueueChoice(_ => [fodder]);
        (await game.ActivateAsync(game.Alice, Only(bombardment), giant)).Should().BeTrue();
        Move(game, giant, ZoneType.Hand);
        await game.ResolveAsync();

        fodder.Zone.Should().Be(ZoneType.Graveyard);
        hits.Should().BeEmpty();
    }

    // CR 701.21a, 602.2b: with no creature to sacrifice the ability is not activated.
    [Fact]
    public async Task WithNothingToSacrifice_NothingIsActivated()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bombardment = Put(game, game.Alice, "Goblin Bombardment");

        (await game.ActivateAsync(game.Alice, Only(bombardment), game.Bob)).Should().BeFalse();
    }

    // CR 601.2b, 107.3a, 120.8: X is announced, paid and dealt; X = 0 deals no damage.
    [Theory]
    [InlineData(3, "3R")]
    [InlineData(0, "R")]
    public async Task AnnouncedX_IsPaidAndDealt(int x, string mana)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var elemental = Put(game, game.Alice, "Cinder Elemental");
        var life = game.Bob.LifeTotal;
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueX(x);

        (await game.ActivateAsync(game.Alice, Only(elemental), game.Bob)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(life - x);
        hits.Should().HaveCount(x == 0 ? 0 : 1);
    }

    // CR 615.1: a prevention shield stops the damage.
    [Fact]
    public async Task PreventedDamage_IsNotDealt()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var sorcerer = Put(game, game.Alice, "Prodigal Sorcerer");
        var hound = Put(game, game.Bob, "Isamaru, Hound of Konda");
        var castle = Put(game, game.Bob, "Eiganjo Castle");
        game.AddMana(game.Bob, "W");

        (await game.ActivateAsync(game.Alice, Only(sorcerer), hound)).Should().BeTrue();
        (await game.ActivateAsync(game.Bob, castle.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility), hound)).Should().BeTrue();
        await game.ResolveAsync();

        hound.MarkedDamage.Should().Be(0);
    }

    // CR 602.2, 117.3c: the ability is activated again while it is on the stack, and each resolves.
    [Fact]
    public async Task ActivatedThreeTimesInResponseToItself_DealsThreeTimes()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var hellkite = Put(game, game.Alice, "Shivan Hellkite");
        var life = game.Bob.LifeTotal;
        game.AddMana(game.Alice, "3RRR");

        for (var i = 0; i < 3; i++)
            (await game.ActivateAsync(game.Alice, Only(hellkite), game.Bob)).Should().BeTrue();
        game.Services.Stack.GetAll().Should().HaveCount(3);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(life - 3);
    }

    // A copy of the game, which is what the bot searches in, activates on its own objects and shares nothing.
    [Fact]
    public async Task ACopiedGame_DealsTheDamageToItsOwnPlayer()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var sorcerer = Put(game, game.Alice, "Prodigal Sorcerer");
        var life = game.Bob.LifeTotal;

        var agent = new ScriptedAgent { PlainAnswers = true };
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => agent,
            liveStack: game.Services.Stack, liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
        var players = fork.State.Players;
        var theirs = players[0].Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Prodigal Sorcerer");
        using (fork.Driver.Open())
        {
            agent.QueueTargets([players[1]]);
            (await fork.Driver.ActAsync(players[0], new PriorityAction.ActivateAbility(Only(theirs), []))).Should().BeTrue();
            await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        }

        players[1].LifeTotal.Should().Be(life - 1);
        game.Bob.LifeTotal.Should().Be(life, "the copy shares nothing with the live game");
        (await game.ActivateAsync(game.Alice, Only(sorcerer), game.Bob)).Should().BeTrue();
    }

    private static GameFacade Position() => LiveTable.Create(new Seat(Battlefield: ["Goblin Bombardment", "Swamp", "Llanowar Elves"]),
        new Seat(Battlefield: ["Grizzly Bears"])).Facade;

    private static Permanent On(Player player, string name) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == name);

    // CR 601.2c, 734.1: the log saved at the target prompt, and with the ability on the stack, is played again to the
    // same damage.
    [Fact]
    public async Task SavedAtTheTargetPromptAndWithTheAbilityOnTheStack_ThenPlayedAgain()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var bombardment = On(live.Alice, "Goblin Bombardment");

        var prompt = await Next(prompts);
        while (!(prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.ActivatableAbilities
                     .Any(a => a.PermanentInstanceId == bombardment.InstanceId) == true))
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        var offer = prompt.LegalActions!.ActivatableAbilities.Single(a => a.PermanentInstanceId == bombardment.InstanceId);
        var asked = await Answer(live, prompts, prompt, new ActivateAbilityCommand(bombardment.InstanceId, offer.AbilityId));
        var atThePrompt = Save(live);
        var stacked = await Announce(live, prompts, asked);
        var onTheStack = Save(live);
        var expected = await Resolve(live, prompts, stacked);

        foreach (var (snapshot, announced) in new[] { (atThePrompt, false), (onTheStack, true) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var again = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(p => again.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var restored = await Next(again);
            while (again.Reader.TryRead(out var later)) restored = later;
            if (!announced) restored = await Announce(replay, again, restored);
            replay.LiveStack.Count.Should().Be(1);
            (await Resolve(replay, again, restored)).Should().Be(expected);
        }
    }

    private static async Task<PromptDto> Announce(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([On(game.Bob, "Grizzly Bears").InstanceId])
                : SnapshotReplayTests.NextCommand(game, prompt));
        return prompt;
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (!game.LiveStack.IsEmpty) prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());

        game.Alice.Zones.Graveyard.GetCards().Select(c => c.Name).Should().Equal("Llanowar Elves");
        On(game.Bob, "Grizzly Bears").MarkedDamage.Should().Be(1);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
