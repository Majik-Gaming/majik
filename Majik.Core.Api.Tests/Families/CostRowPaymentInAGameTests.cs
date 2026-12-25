using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Costs that tap, sacrifice or return chosen permanents, paid beside mana made in the same activation, backed out
/// of, saved and copied (CR 601.2g-h, 602.2b, 732.1).</summary>
[Trait("NotAGuard", "games of the cost rows; reads the family's lines for its fixtures only")]
[OwnCardRows("one permanent making the mana and then paying the cost, and an activation backed out of, saved or copied at each prompt")]
public sealed class CostRowPaymentInAGameTests
{
    private static TestGame Seats(int seats)
    {
        var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        return game;
    }

    private static Permanent Put(TestGame game, string name)
    {
        var permanent = (Permanent)game.Place(game.Alice, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    // A permanent printing exactly this line, built by the family that reads it.
    private static Permanent Printing(string line, Player owner)
    {
        var card = new CardEntity { Name = "Cost Fixture", Layout = "normal", TypeLine = "Artifact", ManaCost = "{2}", OracleText = line };
        var family = new SimpleActivationFamily();
        return (Permanent)DefinitionBuild.Build(CardDefinition.Artifact("Cost Fixture", "{2}")
            .WithAbility(family.Define(family.Read(card, line)!)!.Value.Single()).Build(), owner);
    }

    private static ActivatedAbility Ability(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandTappedForTheMana_IsThenReturned(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Shock", ZoneType.Hand);
        var soramaro = Put(game, "Soramaro, First to Dream");
        var lands = Enumerable.Range(0, 4).Select(_ => Put(game, "Forest")).ToArray();

        (await game.ActivateAsync(game.Alice, Ability(soramaro))).Should().BeTrue("the mana is made before the land is returned (CR 601.2g-h)");

        lands.Count(land => land.Zone == ZoneType.Hand).Should().Be(1);
        lands.Count(land => land.Zone == ZoneType.Battlefield && land.IsTapped).Should().Be(3);
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        soramaro.GetEffectivePower().Should().Be(3, "Shock, the land and the drawn card");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnArtifactThatMadeTheMana_IsThenSacrificed_AndOneSacrificedForMana_IsNotNeeded(int seats)
    {
        const string line = "{1}, Sacrifice two artifacts: Draw a card.";
        using var game = Seats(seats);
        var source = game.Place(game.Alice, Printing(line, game.Alice));
        var stone = Put(game, "Mind Stone");

        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue("a tapped artifact can still be sacrificed (CR 601.2h)");
        (source.Zone, stone.Zone).Should().Be((ZoneType.Graveyard, ZoneType.Graveyard));

        var second = game.Place(game.Alice, Printing(line, game.Alice));
        var (petal, thopter) = (Put(game, "Lotus Petal"), Put(game, "Ornithopter"));
        game.Script(game.Alice).QueueManaFrom(petal);
        (await game.ActivateAsync(game.Alice, Ability(second))).Should().BeTrue("the Petal makes the mana and the other two are the cost");
        new[] { second, petal, thopter }.Should().OnlyContain(p => p.Zone == ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureTappedForTheMana_IsNotTheOneTapped(int seats)
    {
        using var game = Seats(seats);
        var gardens = Put(game, "Volrath's Gardens");
        var (elf, forest) = (Put(game, "Llanowar Elves"), Put(game, "Forest"));

        (await game.ActivateAsync(game.Alice, Ability(gardens))).Should().BeFalse("the Elves cannot be tapped twice (CR 118.3)");
        (elf.IsTapped, forest.IsTapped, game.Alice.ManaPool.Total).Should().Be((false, false, 0));

        var bears = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        (await game.ActivateAsync(game.Alice, Ability(gardens))).Should().BeTrue("a creature that just arrived may be tapped (CR 302.6)");
        new[] { elf, forest, bears }.Should().OnlyContain(p => p.IsTapped);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
    }

    [Theory]
    [InlineData("Tradewind Rider", "Grizzly Bears", 2)]
    [InlineData("Keeper of the Nine Gales", "Storm Crow", 4)]
    public async Task TheSourceTappedByItsOwnSymbol_IsNotOneOfTheTwo_AndMustNotBeNew(string name, string other, int seats)
    {
        using var game = Seats(seats);
        var source = Put(game, name);
        var target = (Permanent)game.Place(game.Bob, "Forest");
        var first = (Permanent)game.Enter(game.Alice, other);
        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeFalse("the source pays {T} (CR 118.3)");
        (source.IsTapped, first.IsTapped).Should().Be((false, false));
        game.Script(game.Alice).DiscardQueuedAnswers();

        var second = (Permanent)game.Enter(game.Alice, other);
        var arrived = (Permanent)game.Enter(game.Alice, name);
        (await game.ActivateAsync(game.Alice, Ability(arrived), target)).Should().BeFalse("{T} needs a creature that is not new (CR 302.6)");
        game.Script(game.Alice).DiscardQueuedAnswers();
        game.Leave(arrived, ZoneType.Exile);

        (await game.ActivateAsync(game.Alice, Ability(source), target)).Should().BeTrue();
        new[] { source, first, second }.Should().OnlyContain(p => p.IsTapped);
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheTargetReturnedAsTheCost_AndPlayedAgain_IsAnotherObject(int seats)
    {
        using var game = Seats(seats);
        var source = Put(game, "Floodbringer");
        var (first, second, forest) = (Put(game, "Island"), Put(game, "Island"), Put(game, "Forest"));
        game.Script(game.Alice).QueueManaFrom(first, second);
        game.Script(game.Alice).QueueChoice(offered => [offered.Single(land => ReferenceEquals(land, forest))]);

        (await game.ActivateAsync(game.Alice, Ability(source), forest)).Should().BeTrue("targets are chosen before costs are paid (CR 601.2c, 601.2h)");
        forest.Zone.Should().Be(ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, forest);
        await game.ResolveAsync();

        forest.IsTapped.Should().BeFalse("CR 400.7");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheTargetSacrificedAsTheCost_LeavesNothingToDo(int seats)
    {
        using var game = Seats(seats);
        var source = game.Place(game.Alice, Printing("Sacrifice two creatures: Return target creature to its owner's hand.", game.Alice));
        var (first, second) = (Put(game, "Grizzly Bears"), Put(game, "Hill Giant"));

        (await game.ActivateAsync(game.Alice, Ability(source), first)).Should().BeTrue("the target is chosen first (CR 601.2c, 601.2h)");
        await game.ResolveAsync();

        (first.Zone, second.Zone).Should().Be((ZoneType.Graveyard, ZoneType.Graveyard), "CR 608.2b");
        game.Services.Stack.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASourceSacrificedForItsDamage_DealsItAsItLastWas(int seats)
    {
        using var game = Seats(seats);
        var pyromancer = Put(game, "Dismissive Pyromancer");
        for (var i = 0; i < 3; i++) Put(game, "Mountain");
        ((Artifact)Put(game, "Basilisk Collar")).AttachTo(pyromancer);
        var wurm = (Permanent)game.Place(game.Bob, "Craw Wurm");

        (await game.ActivateAsync(game.Alice, pyromancer.Abilities.OfType<ActivatedAbility>().Last(), wurm)).Should().BeTrue();
        pyromancer.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        wurm.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(24, "it had lifelink as it left (CR 113.7a, 702.15c)");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LandsOfOtherPlayers_AreReturnedToTheirOwners(int seats)
    {
        using var game = Seats(seats);
        var shoreline = Put(game, "Flooded Shoreline");
        var last = game.Players.Single(p => p.Name == (seats == 2 ? "Bob" : "Dave"));
        var lands = new[] { (Permanent)game.Place(game.Bob, "Island"), (Permanent)game.Place(last, "Island") };
        foreach (var land in lands) land.ChangeController(game.Alice);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        (await game.ActivateAsync(game.Alice, Ability(shoreline), target)).Should().BeTrue();

        game.Alice.Zones.Hand.Count.Should().Be(0);
        foreach (var land in lands) land.Owner!.Zones.Hand.GetCards().Should().Contain(land, "CR 108.3, 400.3");
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACommanderSacrificedAsTheCost_IsPutIntoTheGraveyard_ThenMayMove(bool commandZone)
    {
        const string name = "Isamaru, Hound of Konda";
        var table = LiveTable.CreateCommander(new Seat(Battlefield: ["Memnite"]), name, new Seat(), "Ragavan, Nimble Pilferer");
        var commander = table.Alice.Zones.Command.GetCards().Single();
        table.Facade.Place(table.Alice, commander, ZoneType.Battlefield);
        var source = Printing("Sacrifice two creatures: Draw a card.", table.Alice);
        table.PlaceBuilt(table.Alice, source);
        table.YesNoAnswer = commandZone;

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)));

        table.Problems.Should().BeEmpty();
        lock (table.Prompts) table.Prompts.Count(p => p.YesNoView is not null).Should().Be(1, "CR 903.9a, 704.6d");
        commander.Zone.Should().Be(commandZone ? ZoneType.Command : ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACommanderReturnedAsTheCost_ItsOwnerChoosesWhereItGoes(bool commandZone)
    {
        const string name = "Isamaru, Hound of Konda";
        var table = LiveTable.CreateCommander(new Seat(), name, new Seat(), "Ragavan, Nimble Pilferer");
        var commander = table.Alice.Zones.Command.GetCards().Single();
        table.Facade.Place(table.Alice, commander, ZoneType.Battlefield);
        var source = Printing("Return a creature you control to its owner's hand: Draw a card.", table.Alice);
        table.PlaceBuilt(table.Alice, source);
        table.YesNoAnswer = commandZone;

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)));

        table.Problems.Should().BeEmpty();
        lock (table.Prompts) table.Prompts.Count(p => p.YesNoView is not null).Should().Be(1, "CR 903.9b");
        commander.Zone.Should().Be(commandZone ? ZoneType.Command : ZoneType.Hand);
    }

    private static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);

    /// <summary>A source, what stands beside it, the hand and how many prompts can be backed out of.</summary>
    public static TheoryData<string, string[], string[], int> Positions() => new()
    {
        { "Soratami Mirror-Mage", ["Island", "Island", "Island", "Island"], ["Shock"], 3 },
        { "Shimmer Dragon", ["Mind Stone", "Ornithopter", "Ornithopter"], [], 1 },
        { "Tradewind Rider", ["Ornithopter", "Ornithopter", "Ornithopter"], [], 2 },
        { "Peace of Mind", ["Plains"], ["Shock", "Grizzly Bears"], 2 },
    };

    private static LiveTable Position(string source, string[] board, string[] hand) =>
        LiveTable.Create(new Seat(Hand: hand, Battlefield: [source, .. board]), new Seat(Battlefield: ["Grizzly Bears", "Forest"]));

    /// <summary>CR 732.1: backed out of at any prompt, the game is what it was.</summary>
    [Theory]
    [MemberData(nameof(Positions))]
    public async Task BackingOutAtEachPrompt_RestoresTheGame(string source, string[] board, string[] hand, int prompts)
    {
        for (var at = 0; at < prompts; at++)
        {
            var table = Position(source, board, hand);
            table.KeepOpeningHands = true;
            using var live = table.Facade;
            var permanent = (Permanent)table.In(table.Alice, ZoneType.Battlefield, source);
            string? before = null, after = null;
            var (seen, cancelled) = (0, false);
            table.CancelAt = _ => before is not null && !cancelled && (cancelled = seen++ == at);
            table.Observe = p =>
            {
                if (cancelled && p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) after ??= Print(live);
            };

            await table.RunAsync(table.InMain(() =>
            {
                before = Print(live);
                return new ActivateAbilityCommand(permanent.InstanceId, Ability(permanent).Id);
            }));

            table.Problems.Should().BeEmpty();
            cancelled.Should().BeTrue($"prompt {at} can be backed out of");
            after.Should().Be(before, $"prompt {at} was backed out of");
        }
    }

    [Theory]
    [MemberData(nameof(Positions))]
    public async Task ASaveMadeAtTheCostChoice_ResumesToTheSameGame(string source, string[] board, string[] hand, int prompts)
    {
        const int seed = 7042;
        prompts.Should().BePositive();
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position(source, board, hand);
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var permanent = (Permanent)table.In(table.Alice, ZoneType.Battlefield, source);
        GameSnapshot? saved = null;
        string? atSave = null, paid = null;
        ChoiceCommand? choice = null;
        table.ChoiceAnswer = p =>
        {
            if (saved is not null) return null;
            // The last ones offered, so that a payment which picks for the player shows.
            choice = new ChoiceCommand(p.ChoiceView!.Kind, [.. (p.ChoiceOptions?.Select(o => o.Id)
                ?? p.Candidates!.Select(c => c.InstanceId)).Reverse().Take(p.ChoiceView.Min)]);
            atSave = Print(live);
            saved = live.SaveSnapshot();
            return choice;
        };
        table.Observe = p =>
        {
            if (saved is not null && p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) paid ??= Print(live);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(permanent.InstanceId, Ability(permanent).Id)));
        table.Problems.Should().BeEmpty();
        paid.Should().NotBeNull().And.NotBe(atSave);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var asked = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position(source, board, hand).Facade,
            facade => facade.SubscribePrompts(p => asked.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        Print(restored).Should().Be(atSave);
        while (true)
        {
            var prompt = await asked.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (asked.Reader.TryRead(out var later)) prompt = later;
            if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;
            await restored.SubmitAsync(choice! with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        Print(restored).Should().Be(paid);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyMadeAtTheCostChoice_AndOnePaidInACopy_LeaveTheGameAlone(int seats)
    {
        using var game = Seats(seats);
        var mage = Put(game, "Soratami Mirror-Mage");
        var lands = Enumerable.Range(0, 4).Select(_ => Put(game, "Island")).ToArray();
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        string State() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        var agents = new List<ScriptedAgent>();
        var before = State();
        var copy = Copy();
        var seat = copy.State.PlayerFor(game.Alice);
        using (copy.Driver.Open())
        {
            var copied = seat.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == mage.Name);
            agents[0].QueueTargets([copy.State.PlayerFor(game.Bob).Zones.Battlefield.GetCards().Single()]);
            (await copy.Driver.ActAsync(seat, new PriorityAction.ActivateAbility(Ability(copied), []))).Should().BeTrue();
        }

        seat.Zones.Hand.Count.Should().Be(3);
        State().Should().Be(before);

        var asked = false;
        game.Script(game.Alice).QueueChoice(offered =>
        {
            var paying = State();
            Copy().State.PlayerFor(game.Alice).Zones.Battlefield.GetCards().OfType<Land>().Should().HaveCount(4);
            State().Should().Be(paying);
            asked = true;
            return [.. offered.Reverse().Take(3)];
        });
        (await game.ActivateAsync(game.Alice, Ability(mage), target)).Should().BeTrue();
        asked.Should().BeTrue();
        lands.Count(land => land.Zone == ZoneType.Hand).Should().Be(3);

        SandboxGame Copy() => SandboxGame.From(game.Players, new GameRandom(1), _ => { agents.Add(new() { PlainAnswers = true }); return agents[^1]; },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
    }
}
