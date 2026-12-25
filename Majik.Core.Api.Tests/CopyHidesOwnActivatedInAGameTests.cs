using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>CR 707.2 — a permanent that is a copy has the abilities of what it copies and not its own, unless the effect
/// says "except it has this ability" (CR 707.9a).</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class CopyHidesOwnActivatedInAGameTests(ITestOutputHelper output)
{
    private const string Gardens = "The Mycosynth Gardens";
    private const string Stage = "Thespian's Stage";

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ["Island", "Island", "Island", "Island"]);
        return seats == 4 ? new TestGame(seat, seat, seat, dave: seat) : new TestGame(seat, seat);
    }

    private static ActivatedAbility[] Activated(ICard card) => [.. card.Abilities.OfType<ActivatedAbility>()];

    /// <summary>The playable card the defect was in: The Mycosynth Gardens as a Mind Stone.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheMycosynthGardensAsAMindStoneHasOnlyTheMindStonesAbilities(int seats)
    {
        using var game = Table(seats);
        var gardens = (Permanent)game.Place(game.Alice, Gardens);
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");
        var copying = Activated(gardens).Single();
        game.AddMana(game.Alice, "2");
        game.Script(game.Alice).QueueX(2);
        (await game.ActivateAsync(game.Alice, copying, stone)).Should().BeTrue();
        await game.ResolveAsync();

        game.Services.Effects.Compute(gardens).Name.Should().Be("Mind Stone");
        var draw = Activated(gardens).Should().ContainSingle("only the copied ability").Subject;
        draw.Should().NotBeSameAs(copying);
        EffectiveManaAbilities.For(gardens, game.Services.Effects, game.Alice).Select(a => a.ManaGenerated)
            .Should().Equal(ManaCost.Parse("C"));
        gardens.Untap();
        game.AddMana(game.Alice, "3");
        game.Script(game.Alice).QueueX(2);
        (await game.ActivateAsync(game.Alice, copying, stone)).Should().BeFalse("it no longer has that ability");

        // It leaves: the copy ends, and the card is itself again (CR 400.7).
        game.Leave(gardens, ZoneType.Graveyard);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(gardens, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
        Activated(gardens).Should().ContainSingle().Which.Should().BeSameAs(copying);
    }

    /// <summary>CR 514.2: its own come back as the "until end of turn" copy ends.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItsOwnAbilityComesBackAsTheCopyEnds(int seats)
    {
        using var game = Table(seats);
        var sorcerer = (Permanent)game.Place(game.Alice, "Prodigal Sorcerer");
        var ping = Activated(sorcerer).Single();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, sorcerer, bear, expiresAtEndOfTurn: true);
        Activated(sorcerer).Should().BeEmpty();

        await game.RunTurnAsync(game.Alice);

        Activated(sorcerer).Should().ContainSingle().Which.Should().BeSameAs(ping);
    }

    /// <summary>CR 113.7a: an ability already on the stack resolves though its source became a copy.</summary>
    [Fact]
    public async Task AnAbilityOnTheStackStillResolves()
    {
        using var game = Table(2);
        var sorcerer = (Permanent)game.Place(game.Alice, "Prodigal Sorcerer");
        sorcerer.ClearSummoningSickness();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        (await game.ActivateAsync(game.Alice, Activated(sorcerer).Single(), game.Bob)).Should().BeTrue();
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, sorcerer, bear, expiresAtEndOfTurn: true);
        var life = game.Bob.LifeTotal;

        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(life - 1);
    }

    /// <summary>CR 613.1: an ability another effect gives (layer 6) is there after the copy (layer 1).</summary>
    [Fact]
    public async Task AnAbilityAnotherEffectGivesStaysOnTheCopy()
    {
        using var game = Table(2);
        var sorcerer = (Permanent)game.Place(game.Alice, "Prodigal Sorcerer");
        var ping = Activated(sorcerer).Single();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "2UR");
        game.SetTurn(game.Alice);
        var twin = await ScenarioKit.Cast(game, game.Alice, "Splinter Twin", "2RR", sorcerer);
        await game.ResolveAsync();
        twin.Zone.Should().Be(ZoneType.Battlefield);
        Activated(sorcerer).Should().HaveCount(2, "its own and Splinter Twin's");

        using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, sorcerer, bear);

        Activated(sorcerer).Should().ContainSingle("Splinter Twin's").Which.Should().NotBeSameAs(ping);
    }

    /// <summary>"Except it has this ability" keeps exactly that ability, also as it copies again (CR 707.9a).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThespiansStageKeepsItsCopyAbilityAndNothingElseOfItsOwn(int seats)
    {
        using var game = Table(seats);
        var stage = (Permanent)game.Place(game.Alice, Stage);
        var copying = Activated(stage).Single();
        var mutavault = (Permanent)game.Place(game.Game.PlayersAsSetUp[seats - 1], "Mutavault");
        var forest = (Permanent)game.Place(game.Alice, "Forest");

        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, copying, mutavault)).Should().BeTrue();
        await game.ResolveAsync();

        game.Services.Effects.Compute(stage).Name.Should().Be("Mutavault");
        Activated(stage).Should().HaveCount(2).And.Contain(copying);

        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, copying, forest)).Should().BeTrue("it copies again with the ability it kept");
        await game.ResolveAsync();

        game.Services.Effects.Compute(stage).Name.Should().Be("Forest");
        Activated(stage).Should().ContainSingle().Which.Should().BeSameAs(copying);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkAndASavedGameOfTheCopyHaveTheSameAbilities(int seats)
    {
        using var game = Table(seats);
        var gardens = (Permanent)game.Place(game.Alice, Gardens);
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");
        game.AddMana(game.Alice, "2");
        game.Script(game.Alice).QueueX(2);
        (await game.ActivateAsync(game.Alice, Activated(gardens).Single(), stone)).Should().BeTrue();
        await game.ResolveAsync();

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var child = SandboxGame.From(fork.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, fork.Game.Services.TurnState, EmbeddedCardRepository.Shared);

        foreach (var sandbox in new[] { fork, child })
        {
            var there = (Permanent)sandbox.State.CardMap[sandbox == child
                ? fork.State.CardMap[gardens.InstanceId].InstanceId : gardens.InstanceId];
            Activated(there).Should().ContainSingle().Which.Costs.Should().HaveCount(Activated(gardens).Single().Costs.Count);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASavedGameReplaysToTheCopysAbilities(int seats)
    {
        var table = Position(seats);
        using var game = table.Facade;
        var gardens = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Gardens);
        var stone = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Mind Stone");
        var copying = Activated(gardens).Single();
        var sent = false;
        GameSnapshot? copied = null;
        table.PreferTargets.Add(stone.InstanceId);
        table.XAnswer = 2;
        await table.RunAsync(prompt =>
        {
            if (gardens.Abilities.OfType<ActivatedAbility>().Any(a => a.Id != copying.Id))
                copied ??= game.SaveSnapshot();
            if (sent || prompt.LegalActions?.ActivatableAbilities.Any(a => a.AbilityId == copying.Id) != true) return null;
            sent = true;
            return new ActivateAbilityCommand(gardens.InstanceId, copying.Id);
        });

        table.Problems.Should().BeEmpty();
        copied.Should().NotBeNull();
        LiveTable? rebuilt = null;
        Permanent? there = null;
        using var replay = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(copied!))!, () =>
            {
                rebuilt = Position(seats);
                there = (Permanent)rebuilt.In(rebuilt.Alice, ZoneType.Battlefield, Gardens);
                return rebuilt.Facade;
            }).WaitAsync(HangGuard.Bound);

        there!.Zone.Should().Be(ZoneType.Battlefield);
        there.Abilities.OfType<ActivatedAbility>().Should().ContainSingle("the Mind Stone's")
            .Which.Costs.Should().HaveCount(Activated(stone).Single().Costs.Count);

        static LiveTable Position(int seats)
        {
            var alice = new Seat(Battlefield: [Gardens, "Mind Stone", "Island", "Island", "Island"]);
            var other = new Seat(Battlefield: []);
            var table = seats == 4 ? LiveTable.Create(alice, other, other, other) : LiveTable.Create(alice, other);
            table.KeepOpeningHands = true;
            return table;
        }
    }

    /// <summary>The pool: every playable permanent with an activated or loyalty ability of its own, made a copy of a vanilla
    /// creature, is left with none of them.</summary>
    [Fact]
    public void NoPlayablePermanentKeepsAnOwnAbilityAsACopy()
    {
        var repository = EmbeddedCardRepository.Shared;
        using var game = Table(2);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        List<string> kept = [], skipped = [];
        var checkedCards = 0;
        foreach (var row in repository.Search(null, implementedOnly: false, limit: int.MaxValue))
        {
            if (row.TypeLine is not { } types || types.Contains("Instant", StringComparison.Ordinal)
                || types.Contains("Sorcery", StringComparison.Ordinal) || types.Contains("//", StringComparison.Ordinal)
                || !(row.OracleText ?? "").Contains(':') && !types.Contains("Planeswalker", StringComparison.Ordinal)
                || CardImplementation.RefusalOf(row.Name) is not null) continue;
            var permanent = game.Place(game.Alice, row.Name) as Permanent;
            if (permanent is null) continue;
            var own = permanent.Abilities.Where(a => a is IActivatedAbility or LoyaltyAbility).ToArray();
            if (own.Length > 0)
            {
                checkedCards++;
                using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, permanent, bear);
                if (permanent.Abilities.Any(own.Contains)) kept.Add(row.Name);
            }

            game.Leave(permanent, ZoneType.Exile);
        }

        output.WriteLine($"{checkedCards} playable permanents with an activated or loyalty ability checked");
        kept.Should().BeEmpty();
        checkedCards.Should().BeGreaterThan(500);
    }
}
