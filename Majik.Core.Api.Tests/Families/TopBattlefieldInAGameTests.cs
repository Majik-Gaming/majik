using Majik.Bot;
using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Events;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Library entry beside a replacement, an entry choice, or a second effect, and choices made by both bots.")]
public sealed class TopBattlefieldInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CollectedCompanyPutsBothCreaturesOntoTheBattlefieldTogether(int seats)
    {
        using var game = new TestGame(new(Deck: ["Centaur Courser", "Centaur Courser", "Hill Giant",
            "Forest", "Mountain", "Island"]), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var moves = game.Record<CardMovedEvent>();
        var enteredWithTheOther = new List<bool>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield)
                enteredWithTheOther.Add(player.Zones.Battlefield.CardsView.Count(card => card.Name == "Centaur Courser") == 2);
        });
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN
            ? request.Candidates.OfType<ICard>().Where(card => card.Name == "Centaur Courser").ToArray() : null;

        await ScenarioKit.Cast(game, player, "Collected Company", "{3}{G}");
        await game.ResolveAsync();

        var entries = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield).ToArray();
        enteredWithTheOther.Should().Equal(true, true);
        entries.Should().HaveCount(2);
        entries[0].Simultaneous.Should().NotBeNull().And.BeSameAs(entries[1].Simultaneous);
        var pick = decisions.Entries.Select(entry => entry.Decision).OfType<ChooseSome<ICard>>().Should().ContainSingle().Subject;
        pick.Options.Select(card => card.Name).Should().Equal("Centaur Courser", "Centaur Courser");
        pick.Shown.Should().HaveCount(6);
        player.Zones.Library.CardsView.Select(card => card.Name).Should().BeEquivalentTo(
            ["Hill Giant", "Forest", "Mountain", "Island"]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GenesisWaveUsesAnnouncedXAndLeavesRedirectedCardsWhereTheyWent(int seats)
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Centaur Courser", "Hill Giant", "Forest", "Mountain"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var prefix = player.Zones.Library.CardsView.Take(4).ToArray();
        var spell = game.Place(player, "Genesis Wave", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.ToZone == ZoneType.Battlefield && move.Card == prefix[0],
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN
            ? request.Candidates.OfType<ICard>().Take(2).ToArray() : null;
        var moves = game.Record<CardMovedEvent>();

        await ScenarioKit.CastForX(game, player, spell, 4, "{4}{G}{G}{G}");
        await game.ResolveAsync();

        prefix.Select(card => card.Zone).Should().Equal(ZoneType.Exile, ZoneType.Battlefield, ZoneType.Graveyard, ZoneType.Graveyard);
        var entry = moves.Single(move => move.ArrivedCard == prefix[1]);
        var rest = moves.Single(move => move.ArrivedCard == prefix[2]);
        rest.Simultaneous.Should().NotBeSameAs(entry.Simultaneous);
        player.Zones.Library.CardsView.Select(card => card.Name).Should().Equal("Mountain");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GenesisUltimatumKeepsAnAuraWithoutAHostPrivateAndTakesTheRestTogether(int seats)
    {
        using var game = new TestGame(new(Deck: ["Pacifism", "Grizzly Bears", "Forest", "Shock", "Opt"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var all = player.Zones.Library.CardsView.ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        var moves = game.Record<CardMovedEvent>();
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN
            ? request.Candidates.OfType<ICard>().ToArray() : null;

        var spell = await ScenarioKit.Cast(game, player, "Genesis Ultimatum", "{G}{G}{U}{U}{U}{R}{R}");
        await game.ResolveAsync();

        all.Select(card => card.Zone).Should().Equal(ZoneType.Hand, ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Hand, ZoneType.Hand);
        moves.Where(move => move.FromZone == ZoneType.Library).Should()
            .OnlyContain(move => ReferenceEquals(move.Simultaneous, moves.First(m => m.FromZone == ZoneType.Library).Simultaneous));
        reveals.Should().NotContain(reveal => reveal.From == ZoneType.Library && reveal.Viewers == null);
        spell.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MuxusCastsAndAttacksWithTheGoblinsFromHisEntry(int seats)
    {
        using var game = new TestGame(new(Deck: ["Goblin Piker", "Goblin Piker", "Grizzly Bears",
            "Island", "Shock", "Forest", "Mountain", "Swamp"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var moves = game.Record<CardMovedEvent>();
        var muxus = (Permanent)await ScenarioKit.Cast(game, player, "Muxus, Goblin Grandee", "{4}{R}{R}");
        await game.ResolveAsync();
        var goblins = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield).ToArray();
        goblins.Select(move => move.ArrivedCard.Name).Should().Equal("Goblin Piker", "Goblin Piker");
        goblins[0].Simultaneous.Should().NotBeNull().And.BeSameAs(goblins[1].Simultaneous);
        muxus.HasEffectiveKeyword("Haste").Should().BeFalse();

        var damage = game.Record<CombatDamageDealtEvent>();
        game.Script(player).QueueAttackers(new CombatPlan([new AttackerDeclaration(muxus, game.Bob)]));
        await game.RunTurnAsync(player);
        damage.Single(hit => hit.Source == muxus).Amount.Should().Be(6);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KamahlsVowRequiresALegendaryCreatureOrPlaneswalker(int seats)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Grizzly Bears", "Island", "Shock"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var spell = game.Place(player, "Kamahl's Druidic Vow", ZoneType.Hand);
        game.Place(player, "Pendelhaven");
        game.Place(game.Bob, "Isamaru, Hound of Konda");
        game.AddMana(player, "{2}{G}{G}");

        (await game.CastAsync(player, spell)).Should().BeFalse();
        spell.Zone.Should().Be(ZoneType.Hand);

        game.Place(player, "Isamaru, Hound of Konda");
        game.Script(player).QueueX(2);
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN
            ? request.Candidates.ToArray() : null;
        (await game.CastAsync(player, spell)).Should().BeTrue();
        await game.ResolveAsync();

        player.Zones.Battlefield.CardsView.Should().Contain(card => card.Name == "Forest");
        player.Zones.Graveyard.CardsView.Should().Contain(card => card.Name == "Grizzly Bears");
        player.Zones.Library.CardsView.Select(card => card.Name).Should().Equal("Island", "Shock");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChocoCountsOnlyDeclaredBirdsAndItsLandsTriggerLandfall(int seats)
    {
        using var game = new TestGame(new(Deck: ["Swamp", "Forest", "Island", "Shock", "Mountain"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var choco = (Permanent)await ScenarioKit.Cast(game, player, "Choco, Seeker of Paradise", "{1}{G}{W}{U}");
        await game.ResolveAsync();
        var crows = new[] { (Permanent)game.Place(player, "Storm Crow"), (Permanent)game.Place(player, "Storm Crow") };
        var bear = (Permanent)game.Place(player, "Grizzly Bears");
        var moves = game.Record<CardMovedEvent>();
        var damage = game.Record<CombatDamageDealtEvent>();
        game.Script(player).QueueLibraryPick(options => options.Single(card => card.Name == "Shock"));
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN
            ? request.Candidates.ToArray() : null;
        game.Script(player).QueueAttackers(new CombatPlan(
        [
            new AttackerDeclaration(choco, game.Bob), new AttackerDeclaration(crows[0], seats == 4 ? game.Carol : game.Bob),
            new AttackerDeclaration(crows[1], game.Bob), new AttackerDeclaration(bear, game.Bob),
        ]));

        await game.RunTurnAsync(player);

        var entries = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield).ToArray();
        entries.Select(move => move.ArrivedCard.Name).Should().Equal("Forest", "Island");
        entries[0].Simultaneous.Should().NotBeNull().And.BeSameAs(entries[1].Simultaneous);
        entries.Select(move => (Permanent)move.ArrivedCard).Should().OnlyContain(land => land.IsTapped);
        player.Zones.Hand.CardsView.Should().Contain(card => card.Name == "Shock");
        player.Zones.Library.CardsView.Select(card => card.Name).Should().Equal("Mountain");
        damage.Single(hit => hit.Source == choco).Amount.Should().Be(5);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task JetsEntrantJoinsCombatWithoutBeingDeclared(int seats)
    {
        using var game = new TestGame(new(Deck: ["Swamp", "Grizzly Bears", "Opt", "Forest", "Mountain", "Island", "Shock"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var jet = (Permanent)await ScenarioKit.Cast(game, player, "Jet, Rebel Leader", "{3}{W}");
        await game.ResolveAsync();
        var defender = seats == 4 ? game.Carol : game.Bob;
        var declarations = game.Record<CreatureAttacksEvent>();
        var damage = game.Record<CombatDamageDealtEvent>();
        game.Script(player).QueueAttackers(new CombatPlan([new AttackerDeclaration(jet, game.Bob)]));
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN
            ? request.Candidates.ToArray() : request.Candidates.Contains(defender) ? [defender] : null;

        await game.RunTurnAsync(player);

        var entrant = player.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == "Grizzly Bears");
        entrant.IsTapped.Should().BeTrue();
        declarations.Select(declaration => declaration.Attacker).Should().Equal(jet);
        damage.Single(hit => hit.Source == entrant).TargetInstanceId.Should().Be(defender.Id);
    }


    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLibraryChoiceValidatesTheSumAcrossTheChosenCards(int seats)
    {
        using var game = new TestGame(new(Deck: ["Hill Giant", "Centaur Courser", "Grizzly Bears", "Island"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        var effect = TopBattlefieldPhrase.Read("Look at the top four cards of your library. Put up to two creature cards with total mana value 6 or less from among them onto the battlefield and the rest on the bottom of your library in a random order", default);
        effect.Should().NotBeNull();
        var definition = CardDefinition.Sorcery("Total Mana Fixture", "{G}").Spell(static _ => { }, effect!).Build();
        var spell = game.Place(player, DefinitionBuild.Build(definition, player), ZoneType.Hand);
        game.AddMana(player, "{G}");
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN
            ? request.Candidates.Where(card => ((ICard)card).Name != "Centaur Courser").ToArray() : null;

        (await game.CastAsync(player, spell)).Should().BeTrue();
        await game.ResolveAsync();

        var pick = decisions.Entries.Select(entry => entry.Decision).OfType<ChooseSome<ICard>>().Should().ContainSingle().Subject;
        pick.Options.Select(card => card.Name).Should().Equal("Hill Giant", "Centaur Courser", "Grizzly Bears");
        pick.Check(pick.Options.Take(2).ToArray()).IsLegal.Should().BeFalse();
        pick.Check(pick.Options.Where(card => card.Name != "Centaur Courser").ToArray()).IsLegal.Should().BeTrue();
        player.Zones.Battlefield.CardsView.Select(card => card.Name).Should().Equal("Hill Giant", "Grizzly Bears");
    }


    [Theory]
    [InlineData("Branching Timeline", "{6}{G}{G}", 0)]
    [InlineData("Genesis Ultimatum", "{G}{G}{U}{U}{U}{R}{R}", 0)]
    [InlineData("Genesis Wave", "{3}{G}{G}{G}", 3)]
    [InlineData("Storm the Festival", "{3}{G}{G}{G}", 0)]
    [InlineData("United Battlefront", "{3}{W}", 0)]
    public async Task EachLibraryRouteThatCanFindAReadAheadSagaAsksForItsChapter(string name, string cost, int x)
    {
        using var game = new TestGame(new(Deck: ["Founding the Third Path", "Shock", "Opt", "Brainstorm", "Naturalize"]));
        var player = game.Alice;
        game.Place(player, "Forest");
        var saga = (Permanent)player.Zones.Library.CardsView[0];
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        game.Script(player).QueueMode(1);
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN
            ? request.Candidates.ToArray() : null;

        if (x > 0) await ScenarioKit.CastForX(game, player, game.Place(player, name, ZoneType.Hand), x, cost);
        else await ScenarioKit.Cast(game, player, name, cost);
        await game.ResolveAsync();

        decisions.Entries.Should().Contain(entry => entry.Decision.Context.Reason == DecisionReason.ReadAhead);
        saga.Zone.Should().Be(ZoneType.Battlefield);
        saga.SagaState!.LoreCounters.Should().Be(2);
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsHoldCompanyForTheEndStepAndSkipALegendTheyControl(bool client)
    {
        using var game = new TestGame(new(Deck: ["Isamaru, Hound of Konda", "Centaur Courser",
            "Grizzly Bears", "Hill Giant", "Forest", "Island", "Mountain", "Plains"]));
        var player = game.Alice;
        var company = game.Place(player, "Collected Company", ZoneType.Hand);
        game.Place(player, "Isamaru, Hound of Konda");
        for (var i = 0; i < 4; i++) game.Place(player, "Forest");
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        game.SetAgent(player, client
            ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 37))
            : new HeuristicBotAgent());
        var moves = game.Record<CardMovedEvent>();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);

        await game.ResolveAsync();
        company.Zone.Should().Be(ZoneType.Hand);
        await game.BeginStepAsync(StepStateType.End);

        company.Zone.Should().Be(ZoneType.Graveyard);
        decisions.Entries.Select(entry => entry.Decision).OfType<ChooseSome<ICard>>().Single().Context.View!.Self
            .Should().BeSameAs(player);
        moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield)
            .Select(move => move.ArrivedCard.Name).Should().Equal("Centaur Courser", "Grizzly Bears");
    }


    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WaveKeepsAProhibitedCreatureInTheRemainder(int seats)
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Forest", "Shock", "Island"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        await ScenarioKit.PutReplacement(game, game.Bob, "Grafdigger's Cage");
        var spell = game.Place(player, "Genesis Wave", ZoneType.Hand);
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN
            ? request.Candidates.ToArray() : null;

        await ScenarioKit.CastForX(game, player, spell, 3, "{3}{G}{G}{G}");
        await game.ResolveAsync();

        var pick = decisions.Entries.Select(entry => entry.Decision).OfType<ChooseSome<ICard>>().Should().ContainSingle().Subject;
        pick.Shown!.Select(card => card.Name).Should().Equal("Grizzly Bears", "Forest", "Shock");
        pick.Options.Select(card => card.Name).Should().Equal("Forest");
        player.Zones.Battlefield.CardsView.Select(card => card.Name).Should().Equal("Forest");
        player.Zones.Graveyard.CardsView.Should().Contain(card => card.Name == "Grizzly Bears");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DecliningPlanarGenesisLandOffersACardToHand(int seats)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Opt", "Centaur Courser", "Mountain", "Island"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var player = game.Alice;
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN ? [] : null;
        game.Script(player).QueueLibraryPick(options => options.Single(card => card.Name == "Opt"));

        await ScenarioKit.Cast(game, player, "Planar Genesis", "{G}{U}");
        await game.ResolveAsync();

        player.Zones.Battlefield.CardsView.Should().BeEmpty();
        player.Zones.Hand.CardsView.Select(card => card.Name).Should().Equal("Opt");
        player.Zones.Library.CardsView.Select(card => card.Name).Should().BeEquivalentTo(
            ["Island", "Forest", "Centaur Courser", "Mountain"]);
        player.Zones.Library.CardsView[0].Name.Should().Be("Island");
    }

}
