using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The defined destroy spells (#6427) with the cases the family's matrix does not reach: ownership, regeneration, exile
/// replacement, a target that is a new object, copies, forks, a departing seat, replay and a full board.
/// </summary>
public sealed class DestroyTargetSpellsInAGameTests
{
    private const string Siege = "Invasion of Gobakhan // Lightshield Array";

    public static TheoryData<string, string> Defined => new()
    {
        { "Bilbo's Deadly Slice", "Grizzly Bears" }, { "Desert Twister", "Lotus Petal" }, { "Ice Storm", "Forest" },
        { "Lava Flow", "Grizzly Bears" }, { "Sinkhole", "Forest" }, { "Verdigris", "Lotus Petal" },
        { "Winter's Grasp", "Forest" },
    };

    private static Card InHand(TestGame game, string name) =>
        SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName(name)!);

    [Theory]
    [MemberData(nameof(Defined))]
    public void TheCardIsPlayableAtTwoAndThreeSeats(string name, string target)
    {
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([name], repo, seats: 2).Should().BeEmpty();
        CardPlayability.RefusedIn([name], repo, seats: 3).Should().BeEmpty($"{name} destroys a {target} at a table of three too");
    }

    [Theory]
    [MemberData(nameof(Defined))]
    public async Task AStolenPermanent_GoesToItsOwnersGraveyard(string name, string target)
    {
        using var game = new TestGame(carol: new());
        var card = InHand(game, name);
        card.Definition.Should().NotBeNull($"{name} has a definition");
        var permanent = (Permanent)game.Place(game.Bob, target);
        (await game.CastAsync(game.Alice, card, permanent)).Should().BeTrue();
        permanent.ChangeController(game.Carol);
        await game.ResolveAsync();

        permanent.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(permanent, "CR 701.8a: its owner's graveyard");
        game.Carol.Zones.Graveyard.GetCards().Should().NotContain(permanent);
        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("the printed cost is paid");
    }

    [Theory]
    [MemberData(nameof(Defined))]
    public async Task ARegenerationShield_ReplacesTheDestruction(string name, string target)
    {
        using var game = new TestGame();
        var card = InHand(game, name);
        var permanent = (Permanent)game.Place(game.Bob, target);
        permanent.AddRegenerationShield();

        (await game.CastAsync(game.Alice, card, permanent)).Should().BeTrue();
        await game.ResolveAsync();

        permanent.Zone.Should().Be(ZoneType.Battlefield, "CR 701.19a");
        permanent.IsTapped.Should().BeTrue();
        permanent.RegenerationShieldCount.Should().Be(0);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [MemberData(nameof(Defined))]
    public async Task RestInPeace_ExilesTheDestroyedPermanentInstead(string name, string target)
    {
        using var game = new TestGame();
        var card = InHand(game, name);
        await game.EnterAsync(game.Bob, "Rest in Peace");
        await game.ResolveAsync();
        var permanent = (Permanent)game.Place(game.Bob, target);

        (await game.CastAsync(game.Alice, card, permanent)).Should().BeTrue();
        await game.ResolveAsync();

        permanent.Zone.Should().Be(ZoneType.Exile, "CR 614.1");
        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [MemberData(nameof(Defined))]
    public async Task ATargetThatBlinked_IsANewObject_AndStays(string name, string target)
    {
        using var game = new TestGame();
        var card = InHand(game, name);
        var permanent = (Permanent)game.Place(game.Bob, target);
        var incarnation = permanent.Ref;

        (await game.CastAsync(game.Alice, card, permanent)).Should().BeTrue();
        game.Leave(permanent, ZoneType.Exile);
        game.Enter(game.Bob, permanent);
        await game.ResolveAsync();

        permanent.Ref.Should().NotBe(incarnation, "CR 400.7");
        permanent.Zone.Should().Be(ZoneType.Battlefield, "CR 608.2b: the spell has no legal target");
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task ACreatureSpellIsNotACreaturePermanent()
    {
        using var game = new TestGame();
        var card = InHand(game, "Bilbo's Deadly Slice");
        game.Place(game.Bob, "Wall of Stone");
        var spell = game.PushSpell(game.Bob, game.Game.CreateCard(game.Bob, "Grizzly Bears"));
        SpellLines.WasRefused(game, card, await game.CastAsync(game.Alice, card, spell), "CR 110.1, 115.1a");
    }

    [Theory]
    [InlineData("Bilbo's Deadly Slice", ZoneType.Battlefield)]
    [InlineData("Lava Flow", ZoneType.Graveyard)]
    public async Task ATargetThatStopsBeingACreature_IsRecheckedAsALand(string name, ZoneType expected)
    {
        using var game = new TestGame();
        var card = InHand(game, name);
        var land = (Permanent)game.Place(game.Bob, "Island");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, land, CardSubtype.Shapeshifter, 2, 2, grantsHaste: false);
        (await game.CastAsync(game.Alice, card, land)).Should().BeTrue();
        game.Services.Effects.Register(TypeEffects.NotACreature(land));
        land.IsEffectivelyCreature().Should().BeFalse();
        await game.ResolveAsync();
        land.Zone.Should().Be(expected, "CR 608.2b uses the current types");
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ACopy_DestroysItsOwnTarget_AndTheOriginalItsOwn()
    {
        using var game = new TestGame(carol: new());
        var card = InHand(game, "Sinkhole");
        var first = (Permanent)game.Place(game.Bob, "Forest");
        var second = (Permanent)game.Place(game.Carol, "Forest");
        var reverberate = game.Place(game.Carol, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Carol, "RR");

        (await game.CastAsync(game.Alice, card, first)).Should().BeTrue();
        (await game.CastAsync(game.Carol, reverberate, game.Services.Stack.Top!, second)).Should().BeTrue();
        await game.ResolveAsync();

        (first.Zone, second.Zone).Should().Be((ZoneType.Graveyard, ZoneType.Graveyard), "CR 707.10");
    }

    [Fact]
    public async Task Forks_ResolveInTheirOwnGames_AndLeaveTheParent()
    {
        using var game = new TestGame(carol: new());
        var card = InHand(game, "Desert Twister");
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        (await game.CastAsync(game.Alice, card, wall)).Should().BeTrue();

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();
        nested.State.CardMap[wall.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        fork.State.CardMap[wall.InstanceId].Zone.Should().Be(ZoneType.Battlefield);
        wall.Zone.Should().Be(ZoneType.Battlefield);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        fork.State.CardMap[wall.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        wall.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.Count.Should().Be(1);
        await game.ResolveAsync();
        wall.Zone.Should().Be(ZoneType.Graveyard);

        static SandboxGame Fork(Majik.Core.Game.Game parent)
        {
            var fork = SandboxGame.From(parent.Players, new GameRandom(6427), _ => new ScriptedAgent { PlainAnswers = true },
                parent.Services.Stack, parent.Services.TurnState, EmbeddedCardRepository.Shared);
            fork.State.IsComplete.Should().BeTrue();
            return fork;
        }
    }

    [Fact]
    public async Task ASeatDepartingWhileTheTargetIsChosen_LeavesTheOffer_AndTheGameReplays()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Lava Flow"], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain"]),
            new Seat(Battlefield: ["Wall of Stone"]), new Seat(Battlefield: ["Wall of Stone"]));

        var table = Position();
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, "Lava Flow");
        var survivor = table.In(table.Bob, ZoneType.Battlefield, "Wall of Stone");
        var leaving = table.In(table.Carol, ZoneType.Battlefield, "Wall of Stone");
        table.PreferTargets.Add(survivor.InstanceId);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || !prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return false;
            departure = game.ConcedeAsync(table.Carol.Id);
            return true;
        };
        GameSnapshot? saved = null;
        table.Observe = prompt =>
        {
            if (card.Zone == ZoneType.Graveyard && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                saved ??= game.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)));

        table.Problems.Should().BeEmpty();
        departure.Should().NotBeNull();
        await departure!;
        var offers = table.Prompts.Where(p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))).ToArray();
        offers.Should().HaveCount(2);
        offers[0].Candidates.Should().Contain(c => c.InstanceId == leaving.InstanceId);
        offers[1].Candidates.Should().NotContain(c => c.InstanceId == leaving.InstanceId);
        survivor.Zone.Should().Be(ZoneType.Graveyard);
        saved.Should().NotBeNull();
        using var restored = await GameFacade.FromSnapshot(saved!, () => Position().Facade).WaitAsync(HangGuard.Bound);
        restored.Bob.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.Name == "Wall of Stone");
        restored.Alice.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.Name == "Lava Flow");
        restored.Seats[2].HasLost.Should().BeTrue();
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public async Task DesertTwister_OffersEveryPermanentOnce_AndDestroysOneOfThem(int count)
    {
        using var game = new TestGame();
        var card = InHand(game, "Desert Twister");
        var names = new[] { "Grizzly Bears", "Lotus Petal", "Forest", "Seal of Fire" };
        var board = Enumerable.Range(0, count - 1)
            .Select(i => (Permanent)game.Place(i % 2 == 0 ? game.Bob : game.Alice, names[i % names.Length])).ToList();
        game.Script(game.Bob).QueueChoice(_ => [game.Alice]);
        var battle = (Permanent)await game.EnterAsync(game.Bob, Siege);
        board.Add(battle);

        (await game.CastAsync(game.Alice, card, battle)).Should().BeTrue();
        var request = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
        // By identity: an equivalence comparison would walk each card's whole object graph.
        request.LegalCandidates.Should().HaveCount(board.Count);
        request.LegalCandidates.ToHashSet(ReferenceEqualityComparer.Instance).SetEquals(board).Should().BeTrue();
        await game.ResolveAsync();

        battle.Zone.Should().Be(ZoneType.Graveyard);
        board.Where(p => p != battle).Should().OnlyContain(p => p.Zone == ZoneType.Battlefield);
    }
}
