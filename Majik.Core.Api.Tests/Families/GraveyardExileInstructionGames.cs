using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GraveyardExileInstructionGames
{
    private static TestGame GameFor(int seats, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = GeneratedCardInventory.HandWrittenTypeFor(name) is null
            ? DefinitionGenerator.Generate(row) : DefinitionGenerator.GenerateReplacing(row);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        using var table = TestGame.AtLeastSeats(seats);
        return new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = result.Card!.Definition });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CryptExilesTheChosenPlayersCurrentGraveyard(int seats)
    {
        const string name = "Tormod's Crypt";
        using var game = GameFor(seats, name);
        var crypt = (Permanent)game.Place(game.Alice, name);
        var other = game.Place(game.Players.Last(), "Grizzly Bears", ZoneType.Graveyard);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(crypt.Abilities.OfType<ActivatedAbility>()), game.Alice));
        Assert.Equal(ZoneType.Graveyard, crypt.Zone);
        var late = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, crypt.Zone);
        Assert.Equal(ZoneType.Exile, late.Zone);
        Assert.Equal(ZoneType.Graveyard, other.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task AWholeGraveyardMovesAsOneBatch(int count)
    {
        const string name = "Tormod's Crypt";
        using var game = GameFor(4, name);
        var crypt = (Permanent)game.Place(game.Alice, name);
        var owner = game.Players.Last();
        game.Place(owner, "Insidious Roots");
        for (var i = 0; i < count; i++) game.Place(owner, "Grizzly Bears", ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(crypt.Abilities.OfType<ActivatedAbility>()), owner));
        await game.ResolveAsync();

        Assert.Empty(owner.Zones.Graveyard.CardsView);
        Assert.Equal(count, moves.Count(move => move.FromZone == ZoneType.Graveyard && move.ToZone == ZoneType.Exile));
        Assert.Equal(count == 0 ? 0 : 1, owner.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RatsFeastExilesExactlyTheAnnouncedNumberFromOneGraveyard(int seats)
    {
        const string name = "Rats' Feast";
        using var game = GameFor(seats, name);
        var feast = game.Place(game.Alice, name, ZoneType.Hand);
        var first = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var second = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var other = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "2B");
        game.Script(game.Alice).QueueX(2);

        game.Script(game.Alice).QueueTargets([first, second]);
        Assert.True(await game.CastAsync(game.Alice, feast));
        Assert.DoesNotContain(other, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        game.Services.Zones.MoveCard(first, ZoneType.Graveyard, ZoneType.Hand, game.Bob);
        game.Services.Zones.MoveCard(first, ZoneType.Hand, ZoneType.Graveyard, game.Bob);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Exile, second.Zone);
        Assert.Equal(ZoneType.Graveyard, other.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ExpectsContainedFault]
    public async Task DecomposeRejectsTwoDifferentGraveyards(int seats)
    {
        const string name = "Decompose";
        using var game = GameFor(seats, name);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var first = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var second = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "2B");

        game.Script(game.Alice).QueueTargets([first, second]);
        Assert.False(await game.CastAsync(game.Alice, spell));
        Assert.Equal(ZoneType.Hand, spell.Zone);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
    }

    [Fact]
    public async Task DecomposeCanChangeBothTargetsButMustKeepThemInOneGraveyard()
    {
        const string name = "Decompose";
        using var game = GameFor(4, name);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var first = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var second = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var third = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
        var fourth = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Alice).QueueTargets([first, second]);
        game.AddMana(game.Alice, "1B");
        Assert.True(await game.CastAsync(game.Alice, spell));

        var change = new TargetChange(game.Services.Stack.Top!, game.Context(game.Alice));
        Assert.False(change.TryApply([null, fourth]));
        Assert.True(change.TryApply([third, fourth]));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(ZoneType.Exile, third.Zone);
        Assert.Equal(ZoneType.Exile, fourth.Zone);
    }

    /// <summary>CR 508.5, 508.5a: each attacker has its own defending player, a planeswalker's controller included, and keeps it
    /// when it leaves combat before the trigger's target is chosen.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task EachAttackerNamesOnlyItsOwnDefendingPlayersGraveyard(bool planeswalker, bool leaves)
    {
        using var game = new TestGame(carol: new(), dave: new());
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        var attackers = new[] { game.Bob, game.Carol }.Select(defender =>
        {
            var attacker = (Creature)game.Place(game.Alice, "Graven Abomination");
            attacker.ClearSummoningSickness();
            var attacked = planeswalker ? (object)(Planeswalker)game.Place(defender, "Liliana of the Veil") : defender;
            return new AttackerDeclaration(attacker, attacked);
        }).ToArray();
        var cards = game.Players.Select(player => game.Place(player, "Grizzly Bears", ZoneType.Graveyard)).ToArray();
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attackers));
        var offered = new List<object>();
        game.Script(game.Alice).OtherTargets = request =>
        {
            offered.Add(Assert.Single(request.LegalCandidates));
            return [request.LegalCandidates[0]];
        };
        if (leaves)
            game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                foreach (var attack in attackers)
                    if (attack.Attacker is Permanent { IsPresentOnBattlefield: true } attacker) game.Leave(attacker, ZoneType.Graveyard);
                return PriorityAction.Pass;
            });

        await game.RunTurnAsync(game.Alice);

        Assert.Equivalent(new[] { cards[1], cards[2] }, offered, strict: true);
        Assert.Equal([ZoneType.Graveyard, ZoneType.Exile, ZoneType.Exile, ZoneType.Graveyard], cards.Select(card => card.Zone));
    }

    /// <summary>CR 707.10c, 115.7d: "your graveyard" of a copy is its new controller's. They change the target they can, and
    /// the one they keep is illegal; the original is untouched.</summary>
    [Fact]
    public async Task ACopyOfAYourGraveyardSpellChangesOnlyTheTargetsItsControllerHas()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var spell = game.Place(game.Alice, "Dead Revels", ZoneType.Hand);
        var twincast = game.Place(game.Bob, "Twincast", ZoneType.Hand);
        var first = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var second = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var bobs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Alice).QueueTargets([first, second]);
        game.AddMana(game.Alice, "3B");
        game.AddMana(game.Bob, "UU");
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.True(await game.CastAsync(game.Bob, twincast, game.Services.Stack.Top!));
        game.Script(game.Bob).OtherTargets = request => request.LegalCandidates.Take(1).ToArray();

        await game.ResolveAsync();

        Assert.Equal((ZoneType.Hand, ZoneType.Hand, ZoneType.Hand), (bobs.Zone, first.Zone, second.Zone));
        Assert.All(game.Script(game.Alice).TargetRequestsSeen, request => Assert.False(request.SameGraveyard));
    }

    [Theory]
    [InlineData("an opponent's graveyard")]
    [InlineData("a graveyard")]
    [ExpectsContainedFault]
    public async Task OneGraveyardCannotTakeTargetsFromTwoOpponents(string graveyard)
    {
        using var game = new TestGame(carol: new TestSeat());
        var grammar = Grammar.Engine.Start();
        var effect = Assert.IsType<EffectDef.ExileFromGraveyards>(InstructionRows.Read(
            new Phrase($"exile up to three target cards from {graveyard}"), grammar,
            InstructionHost.Spell, TriggerOffer.None));
        var definition = CardDefinition.Instant("Graveyard Exile Fixture", "{B}")
            .WithSpell(new SpellDef(Seq.Of(grammar.Targets.ToArray()), effect)).Build();
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var first = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var second = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Alice).QueueTargets([first, second]);
        game.AddMana(game.Alice, "B");

        Assert.False(await game.CastAsync(game.Alice, spell));
        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.True(request.SameGraveyard);
        Assert.Equivalent(new[] { first, second }, request.LegalCandidates, strict: true);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BogEntersTappedAndExilesTheChosenGraveyard(int seats)
    {
        const string name = "Bojuka Bog";
        using var game = GameFor(seats, name);
        var bog = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var chosen = game.Players.Last();
        var theirCard = game.Place(chosen, "Grizzly Bears", ZoneType.Graveyard);
        var ourCard = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Alice).QueueTargets([chosen]);
        game.MoveOntoBattlefield(game.Alice, bog);
        await game.ResolveAsync();

        Assert.True(bog.IsTapped);
        Assert.Equal(ZoneType.Exile, theirCard.Zone);
        Assert.Equal(ZoneType.Graveyard, ourCard.Zone);
        Assert.Equal(Majik.Core.ValueObjects.ManaCost.Parse("{B}"), Assert.Single(bog.Abilities.OfType<ManaAbility>()).ManaGenerated);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UnearthedHarvesterCanAttackAndExileBeforeTheEndStep(int seats)
    {
        const string name = "Ashnod's Harvester";
        using var game = GameFor(seats, name);
        var harvester = (Creature)game.Place(game.Alice, name, ZoneType.Graveyard);
        var foe = game.Players.Last();
        var target = game.Place(foe, "Grizzly Bears", ZoneType.Graveyard);
        var unearth = Assert.Single(harvester.Abilities.OfType<ActivatedAbility>());
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1B");
        Assert.True(await game.ActivateAsync(game.Alice, unearth));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, harvester.Zone);
        Assert.True(Majik.Core.Combat.CombatAbilities.HasHaste(harvester));

        game.Place(game.Alice, "Island", ZoneType.Library);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(harvester, foe)]));
        script.QueueTargets([target]);
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Equal(ZoneType.Exile, harvester.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SpellbombCanExileAnEmptyGraveyardAndItsDrawIsOptional(int seats, bool pay)
    {
        const string name = "Nihil Spellbomb";
        using var game = GameFor(seats, name);
        var bomb = (Permanent)game.Place(game.Alice, name);
        var chosen = game.Players.Last();
        var drawn = game.Place(game.Alice, "Island", ZoneType.Library);
        game.AddMana(game.Alice, "B");
        game.Script(game.Alice).QueueYesNo(pay);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(bomb.Abilities.OfType<ActivatedAbility>()), chosen));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, bomb.Zone);
        Assert.Equal(pay ? ZoneType.Hand : ZoneType.Library, drawn.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CrystalDrawsAfterExilingAnyNumberOfGraveyards(int seats, bool pick)
    {
        const string name = "Stonespeaker Crystal";
        using var game = GameFor(seats, name);
        var crystal = (Permanent)game.Place(game.Alice, name);
        var opposingCard = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var chosen = game.Players.Last();
        var ownCard = game.Place(game.Alice, "Island", ZoneType.Graveyard);
        var drawn = game.Place(game.Alice, "Swamp", ZoneType.Library);
        game.Script(game.Alice).QueueTargets(pick ? [game.Alice, chosen] : []);
        game.AddMana(game.Alice, "2");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(crystal.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, drawn.Zone);
        Assert.Equal(pick ? ZoneType.Exile : ZoneType.Graveyard, crystal.Zone);
        Assert.Equal(pick ? ZoneType.Exile : ZoneType.Graveyard, ownCard.Zone);
        Assert.Equal(pick && chosen == game.Bob ? ZoneType.Exile : ZoneType.Graveyard, opposingCard.Zone);
    }

    [Fact]
    public async Task BothBotsChooseTheGraveyardThatContainsAReusableCard()
    {
        const int seed = 41;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Swamp", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck);
        var players = game.Players;
        var near = game.Place(players[1], "Grizzly Bears", ZoneType.Graveyard);
        game.Place(players[2], "Grizzly Bears", ZoneType.Graveyard);
        game.Place(players[2], "Hill Giant", ZoneType.Graveyard);
        var threat = game.Place(players[3], "Deep Analysis", ZoneType.Graveyard);
        for (var i = 0; i < 2; i++)
        {
            var player = i == 0 ? game.Alice : game.Bob;
            game.SetAgent(player, i == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            if (i > 0) threat = game.Place(players[3], "Deep Analysis", ZoneType.Graveyard);
            var bog = game.Place(player, "Bojuka Bog", ZoneType.Hand);
            game.MoveOntoBattlefield(player, bog);
            await game.ResolveAsync().WaitAsync(HangGuard.Bound);
            Assert.Equal(ZoneType.Exile, threat.Zone);
            Assert.Equal(ZoneType.Graveyard, near.Zone);
        }

        game.SetAgent(game.Carol, new HeuristicBotAgent());
        game.SetAgent(players[3], new HeuristicBotAgent());
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrawDependsOnTargetLegalityAndSurvivesAReplacement(bool leaves)
    {
        const string name = "Cremate";
        using var game = GameFor(4, name);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var target = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var drawn = game.Place(game.Alice, "Island", ZoneType.Library);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == target && move.FromZone == ZoneType.Graveyard && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Hand }));
        game.AddMana(game.Alice, "B");

        Assert.True(await game.CastAsync(game.Alice, spell, target));
        if (leaves) game.Services.Zones.MoveCard(target, ZoneType.Graveyard, ZoneType.Hand, game.Bob);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, target.Zone);
        Assert.Equal(leaves ? ZoneType.Library : ZoneType.Hand, drawn.Zone);
    }

    [Fact]
    public async Task FacadeDistinguishesIdenticalCardsInDifferentGraveyards()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Cremate"], Battlefield: ["Swamp"], Graveyard: ["Grizzly Bears"]),
            new Seat(Graveyard: ["Grizzly Bears"]));
        using var facade = table.Facade;
        var caster = table.Alice;
        var other = table.Bob;
        var crem = table.In(caster, ZoneType.Hand, "Cremate");
        var mine = table.In(caster, ZoneType.Graveyard, "Grizzly Bears");
        var theirs = table.In(other, ZoneType.Graveyard, "Grizzly Bears");
        var asked = false;
        table.TargetAnswer = prompt =>
        {
            var offered = Assert.IsAssignableFrom<IEnumerable<Majik.Core.Api.Dtos.CardSnapshotDto>>(prompt.Candidates)
                .Where(card => card.Name == "Grizzly Bears").ToArray();
            Assert.Equal(2, offered.Length);
            Assert.Contains(offered, card => card.InstanceId == mine.InstanceId && card.OwnerId == caster.Id);
            Assert.Contains(offered, card => card.InstanceId == theirs.InstanceId && card.OwnerId == other.Id);
            asked = true;
            return new ChooseTargetsCommand([theirs.InstanceId]);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(crem))).WaitAsync(HangGuard.Bound);
        Assert.True(asked);
        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, mine.Zone);
        Assert.Equal(ZoneType.Exile, theirs.Zone);
    }

    [Fact]
    public async Task FacadeKeepsThePromptOpenAfterTargetsFromDifferentGraveyards()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Decompose"], Battlefield: ["Swamp", "Swamp"], Graveyard: ["Grizzly Bears"]),
            new Seat(Graveyard: ["Grizzly Bears"]));
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Decompose");
        var mine = table.In(table.Alice, ZoneType.Graveyard, "Grizzly Bears");
        var theirs = table.In(table.Bob, ZoneType.Graveyard, "Grizzly Bears");
        table.PreferTargets.Add(theirs.InstanceId);
        table.TargetAnswer = prompt =>
        {
            Assert.True(prompt.TargetsView?.SameGraveyard);
            return new ChooseTargetsCommand([mine.InstanceId, theirs.InstanceId]);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell))).WaitAsync(HangGuard.Bound);

        Assert.Contains("single graveyard", Assert.Single(table.Problems));
        Assert.Equal(ZoneType.Graveyard, mine.Zone);
        Assert.Equal(ZoneType.Exile, theirs.Zone);
    }
}
