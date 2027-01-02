using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Seeded four-player games show both bots voluntarily playing the returns.")]
public sealed partial class ReturnTargetsAndGroupsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScapegoatStillPaysItsSacrificeWithNoTargets(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var scapegoat = PlaceSpell(game, "Scapegoat");
        var sacrifice = ScenarioKit.SupplyPrintedCastCosts(game, you, EmbeddedCardRepository.Shared.GetByName("Scapegoat")!);
        Assert.NotNull(sacrifice);
        var spare = game.Place(you, "Grizzly Bears");
        game.AddMana(you, "W");
        game.Script(you).QueueTargets([]);

        Assert.True(await game.CastAsync(you, scapegoat));
        var request = Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Equal(0, request.MinTargets);
        Assert.Equal(ZoneType.Graveyard, sacrifice.Zone);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, spare.Zone);
        Assert.Equal(ZoneType.Graveyard, scapegoat.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GeyserReturnsTheSurvivingTargetToItsOwner(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var owner = game.Players[^1];
        var spell = PlaceSpell(game, "Quicksilver Geyser");
        var stolen = (Permanent)game.Place(owner, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, you));
        var gone = game.Place(owner, "Darksteel Relic");
        var land = game.Place(owner, "Forest");
        game.AddMana(you, "UCCCC");
        game.Script(you).QueueTargets([stolen, gone]);

        Assert.True(await game.CastAsync(you, spell));
        var request = Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Equal(0, request.MinTargets);
        Assert.Equal(2, request.MaxTargets);
        Assert.DoesNotContain(land, request.LegalCandidates);

        game.Leave(gone, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Contains(stolen, owner.Zones.Hand.GetCards());
        Assert.Equal(ZoneType.Exile, gone.Zone);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }

    [Fact]
    public async Task ADepartingOwnerCannotTakeTheOtherTargetWithThem()
    {
        using var game = Table(3);
        var you = game.Alice;
        var departure = game.Carol;
        var spell = PlaceSpell(game, "Quicksilver Geyser");
        var leaving = game.Place(departure, "Grizzly Bears");
        var staying = game.Place(game.Bob, "Hill Giant");
        Task? concession = null;
        game.Script(you).OtherTargets = request =>
        {
            Assert.Contains(staying, request.LegalCandidates);
            if (concession is null)
            {
                Assert.Contains(leaving, request.LegalCandidates);
                concession = game.Game.ConcedeWhenNextChecked(departure);
            }
            return [staying];
        };
        game.AddMana(you, "UCCCC");

        Assert.True(await game.CastAsync(you, spell));
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        await game.ResolveAsync();

        Assert.True(departure.HasLost);
        Assert.Equal(ZoneType.Hand, staying.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EddyCanChooseACreatureLandInBothSlotsAndMovesItOnce(int seats)
    {
        using var game = Table(seats);
        var creatureLand = game.Place(game.Bob, "Dryad Arbor");
        var spell = PlaceSpell(game, "Churning Eddy");
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(game.Alice, "CCCU");

        Assert.True(await game.CastAsync(game.Alice, spell, creatureLand, creatureLand));
        Assert.Equal(2, game.Script(game.Alice).TargetRequestsSeen.Count);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, creatureLand.Zone);
        Assert.Single(moves, move => move.Card == creatureLand && move.ToZone == ZoneType.Hand);
    }

    [Theory]
    [InlineData("target left")]
    [InlineData("target blinked")]
    [InlineData("source left")]
    [InlineData("source blinked")]
    [InlineData("self")]
    public async Task TheMentorReturnsOnlyTheOriginalObjects(string change)
    {
        using var game = Table(4);
        var you = game.Alice;
        var mentor = (Permanent)game.Place(you, "Wizard Mentor");
        var target = change == "self" ? mentor : (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (target != mentor) game.Services.Effects.Register(ControlEffects.Gain(target, you));
        var moves = game.Record<CardMovedEvent>();
        var ability = Assert.Single(mentor.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(you, ability, target));
        switch (change)
        {
            case "target left":
                game.Leave(target, ZoneType.Exile);
                break;
            case "target blinked":
                game.Leave(target, ZoneType.Exile);
                game.MoveOntoBattlefield(game.Bob, target);
                break;
            case "source left":
                game.Leave(mentor, ZoneType.Exile);
                break;
            case "source blinked":
                game.Leave(mentor, ZoneType.Exile);
                game.MoveOntoBattlefield(you, mentor);
                break;
        }

        await game.ResolveAsync();

        Assert.Equal(change switch
        {
            "self" => ZoneType.Hand,
            "source left" => ZoneType.Exile,
            _ => ZoneType.Battlefield
        }, mentor.Zone);
        Assert.Equal(change switch
        {
            "target left" => ZoneType.Exile,
            "target blinked" => ZoneType.Battlefield,
            _ => ZoneType.Hand
        }, target.Zone);
        if (change == "self")
            Assert.Single(moves, move => move.Card == mentor && move.ToZone == ZoneType.Hand);
    }

    [Fact]
    public async Task ChangingControlInvalidatesOnlyTheAffectedSlotInTheOriginalAndItsFork()
    {
        using var game = Table(4);
        var you = game.Alice;
        var ally = (Permanent)game.Place(you, "Grizzly Bears");
        var foe = game.Place(game.Bob, "Hill Giant");
        var spell = PlaceSpell(game, "Peel from Reality");
        game.AddMana(you, "CU");
        Assert.True(await game.CastAsync(you, spell, ally, foe));
        using (game.Game.EnterScope()) ally.ChangeController(game.Bob);
        var fork = SandboxGame.From(game.Players, new GameRandom(352984824),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
            EmbeddedCardRepository.Shared);

        await game.ResolveAsync();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Assert.Equal(ZoneType.Battlefield, ally.Zone);
        Assert.Equal(ZoneType.Hand, foe.Zone);
        Assert.Contains(fork.State.PlayerFor(game.Bob).Zones.Battlefield.CardsView, card => card.InstanceId == ally.InstanceId);
        Assert.Contains(fork.State.PlayerFor(game.Bob).Zones.Hand.CardsView, card => card.InstanceId == foe.InstanceId);
    }

    private static TestGame Table(int seats)
    {
        var game = new TestGame(carol: seats >= 3 ? new() : null, dave: seats == 4 ? new() : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static ICard PlaceSpell(TestGame game, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var made = DefinitionGenerator.Generate(row);
        Assert.True(made.Card is not null, $"{name} must be read: {string.Join("; ", made.Refusals)}");
        return game.Place(game.Alice, DefinitionBuild.Build(made.Card!.Definition, game.Alice), ZoneType.Hand);
    }
}
