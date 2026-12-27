using System.Collections.Immutable;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class PerOpponentRemovalInAGameTests
{
    internal const string Partition = "per-opponent-removal";
    internal const string Words = "For each opponent, destroy up to one target artifact or enchantment that player controls.";

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EachOpponentOffersTheirOwnOptionalTarget(bool chooseBob, bool chooseCarol)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var own = game.Place(game.Alice, "Mind Stone");
        var stone = game.Place(game.Bob, "Mind Stone");
        var thopter = game.Place(game.Bob, "Ornithopter");
        var anthem = game.Place(game.Carol, "Glorious Anthem");
        game.Place(game.Carol, "Grizzly Bears");
        var spell = Fixture(game);
        var offers = new List<IReadOnlyList<object>>();
        game.Script(game.Alice).OtherTargets = request =>
        {
            request.MinTargets.Should().Be(0);
            request.MaxTargets.Should().Be(1);
            offers.Add(request.LegalCandidates);
            if (request.LegalCandidates.Contains(stone)) return chooseBob ? [stone] : [];
            return chooseCarol ? [anthem] : [];
        };

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        offers.Should().HaveCount(2);
        offers[0].Should().BeEquivalentTo(new object[] { stone, thopter });
        offers[1].Should().Equal(anthem);
        await game.ResolveAsync();
        stone.Zone.Should().Be(chooseBob ? ZoneType.Graveyard : ZoneType.Battlefield);
        anthem.Zone.Should().Be(chooseCarol ? ZoneType.Graveyard : ZoneType.Battlefield);
        own.Zone.Should().Be(ZoneType.Battlefield);
        thopter.Zone.Should().Be(ZoneType.Battlefield);
    }


    [Fact, ProvesFamily("line.spell-instruction", Scenario.ControlChange, Partition = Partition)]
    public async Task ChangingControllerToAnotherOpponentMakesOnlyThatTargetIllegal()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var borrowed = (Card)game.Place(game.Alice, "Mind Stone");
        var anthem = game.Place(game.Carol, "Glorious Anthem");
        using (game.Game.EnterScope()) borrowed.ChangeController(game.Bob);
        var spell = Fixture(game);
        game.Script(game.Alice).QueueTargets([borrowed]);
        game.Script(game.Alice).QueueTargets([anthem]);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        using (game.Game.EnterScope())
        {
            borrowed.ChangeController(game.Carol);
            var onStack = (Spell)game.Services.Stack.Top!;
            onStack.TryRedirectTarget(1, borrowed).Should().BeFalse("one target word cannot name the same object twice");
        }
        await game.ResolveAsync();

        borrowed.Zone.Should().Be(ZoneType.Battlefield);
        anthem.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact, ProvesFamily("line.spell-instruction", Scenario.ThreeSeats, Partition = Partition)]
    public async Task TeammatesAreExcludedAndTwoTypesDoNotDuplicateOnePermanent()
    {
        using var game = Seats(teams: true);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Mind Stone");
        game.Place(game.Bob, "Ornithopter");
        var bident = game.Place(game.Carol, "Bident of Thassa");
        int prompts = 0;
        game.Script(game.Alice).OtherTargets = request =>
        {
            prompts++;
            request.LegalCandidates.Should().Equal(bident);
            return [bident];
        };

        (await game.CastAsync(game.Alice, Fixture(game))).Should().BeTrue();
        prompts.Should().Be(1);
        await game.ResolveAsync();
        bident.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task IllegalScriptedAnswerReversesTheCast(bool wrongSeat)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var stone = game.Place(game.Bob, "Mind Stone");
        var thopter = game.Place(game.Bob, "Ornithopter");
        var anthem = game.Place(game.Carol, "Glorious Anthem");
        var spell = Fixture(game);
        game.Script(game.Alice).OtherTargets = _ => wrongSeat ? [anthem] : [stone, thopter];

        (await game.CastAsync(game.Alice, spell)).Should().BeFalse();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task ArtifactCreaturesDieTogetherEvenWhenAThirdTargetRegenerates()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var coating = game.Place(game.Alice, "Liquimetal Coating");
        var otherCoating = game.Place(game.Alice, "Liquimetal Coating");
        var artist = game.Place(game.Bob, "Blood Artist");
        var otherArtist = game.Place(game.Carol, "Blood Artist");
        var regenerator = (Permanent)game.Place(game.Players[3], "Ornithopter");
        regenerator.AddRegenerationShield();
        (await game.ActivateAsync(game.Alice, coating.Abilities.OfType<IActivatedAbility>().Single(), artist)).Should().BeTrue();
        (await game.ActivateAsync(game.Alice, otherCoating.Abilities.OfType<IActivatedAbility>().Single(), otherArtist)).Should().BeTrue();
        await game.ResolveAsync();

        foreach (var player in new[] { game.Bob, game.Carol })
            for (var i = 0; i < 2; i++) game.Script(player).QueueTargets([game.Alice]);
        game.Script(game.Alice).QueueTargets([artist]);
        game.Script(game.Alice).QueueTargets([otherArtist]);
        game.Script(game.Alice).QueueTargets([regenerator]);
        (await game.CastAsync(game.Alice, Fixture(game))).Should().BeTrue();
        await game.ResolveAsync();
        await game.ResolveAsync();

        artist.Zone.Should().Be(ZoneType.Graveyard);
        otherArtist.Zone.Should().Be(ZoneType.Graveyard);
        regenerator.Zone.Should().Be(ZoneType.Battlefield);
        regenerator.IsTapped.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(16, "each Blood Artist sees both deaths");
    }

    [Fact, ProvesFamily("line.spell-instruction", Scenario.Copy, Partition = Partition)]
    public async Task ACopyCanRetargetOnlyTheSeatsThatChoseATarget()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var original = game.Place(game.Bob, "Mind Stone");
        var replacement = game.Place(game.Bob, "Ornithopter");
        var omitted = game.Place(game.Carol, "Glorious Anthem");
        game.Script(game.Alice).QueueTargets([original]);
        game.Script(game.Alice).QueueTargets([]);
        (await game.CastAsync(game.Alice, Fixture(game))).Should().BeTrue();
        var first = (Spell)game.Services.Stack.Top!;

        var copySpell = game.Place(game.Players[3], ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Players[3], "RR");
        game.Script(game.Players[3]).QueueTargets([first]);
        var retargetOffers = 0;
        game.Script(game.Players[3]).OtherTargets = request =>
        {
            request.CopyRetarget.Should().NotBeNull();
            request.LegalCandidates.Should().Contain(replacement).And.NotContain(omitted);
            retargetOffers++;
            return [replacement];
        };
        (await game.CastAsync(game.Players[3], copySpell)).Should().BeTrue();
        await game.ResolveAsync();

        retargetOffers.Should().Be(1);
        original.Zone.Should().Be(ZoneType.Graveyard);
        replacement.Zone.Should().Be(ZoneType.Graveyard);
        omitted.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOpponentsCopyNamesThatOpponentsOpponents(bool chooseNew)
    {
        // CR 109.5, 707.10c: Bob is no opponent of himself, and Alice is one of his.
        using var game = Seats();
        game.SetTurn(game.Alice);
        var alices = game.Place(game.Alice, "Mind Stone");
        var bobs = game.Place(game.Bob, "Mind Stone");
        var bobsOther = game.Place(game.Bob, "Ornithopter");
        var carols = game.Place(game.Carol, "Glorious Anthem");
        var carolsOther = game.Place(game.Carol, "Mind Stone");
        (await game.CastAsync(game.Alice, Fixture(game), bobs, carols)).Should().BeTrue();
        var first = (Spell)game.Services.Stack.Top!;
        var copySpell = game.Place(game.Bob, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        game.Script(game.Bob).QueueTargets([first]);
        var offers = new List<IReadOnlyList<object>>();
        game.Script(game.Bob).OtherTargets = request =>
        {
            offers.Add(request.LegalCandidates);
            return !chooseNew ? [] : request.LegalCandidates.Contains(alices) ? [alices] : [carolsOther];
        };
        (await game.CastAsync(game.Bob, copySpell)).Should().BeTrue();
        ICard[] board = [alices, bobs, bobsOther, carols, carolsOther];
        var afterCopy = Array.Empty<ZoneType>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ =>
        {
            if (offers.Count > 0 && ReferenceEquals(game.Services.Stack.Top, first)) afterCopy = [.. board.Select(card => card.Zone)];
        });
        await game.ResolveAsync();

        offers.Should().HaveCount(2);
        offers[0].Should().Equal(alices);
        offers[1].Should().BeEquivalentTo(new object[] { carols, carolsOther });
        afterCopy.Should().Equal(chooseNew
            ? [ZoneType.Graveyard, ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Graveyard]
            : [ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Graveyard, ZoneType.Battlefield],
            "the copy's position for Bob is Alice's now, so Bob's own permanent is illegal for it (CR 608.2b)");
        bobs.Zone.Should().Be(ZoneType.Graveyard, "the original still names Alice's opponents");
        bobsOther.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EitherBotTurnsItsCopyAgainstTheCaster(bool clientBot)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var cheap = game.Place(game.Alice, "Ornithopter");
        var alices = game.Place(game.Alice, "Mind Stone");
        var bobs = game.Place(game.Bob, "Mind Stone");
        var bobsOther = game.Place(game.Bob, "Glorious Anthem");
        (await game.CastAsync(game.Alice, Fixture(game), bobs)).Should().BeTrue();
        var first = (Spell)game.Services.Stack.Top!;
        SpellCopyPolicy.Worthwhile(first, StackTargetOperations.Copy, game.Context(game.Bob)).Should().BeTrue();
        game.SetAgent(game.Bob, clientBot ? BotSeat.Create(game.Bob, "Midrange", seed: 1) : new HeuristicBotAgent());
        var copySpell = game.Place(game.Bob, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        (await game.ActAsync(game.Bob, new PriorityAction.CastSpell(copySpell, []))).Should().BeTrue();
        await game.ResolveAsync();

        alices.Zone.Should().Be(ZoneType.Graveyard);
        cheap.Zone.Should().Be(ZoneType.Battlefield);
        bobsOther.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ATargetWhosePlayerLeavesBeforeItResolvesIsTheOnlyOneLost()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var bobs = game.Place(game.Bob, "Mind Stone");
        var carols = game.Place(game.Carol, "Glorious Anthem");
        var daves = game.Place(game.Players[3], "Mind Stone");
        (await game.CastAsync(game.Alice, Fixture(game), bobs, carols, daves)).Should().BeTrue();
        using (game.Game.EnterScope()) _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();

        game.Bob.IsInGame.Should().BeFalse();
        carols.Zone.Should().Be(ZoneType.Graveyard);
        daves.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithNothingToNameItAsksNothingAndNoBotWantsToCastIt(bool indestructible)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var own = game.Place(game.Alice, "Mind Stone");
        if (indestructible) game.Place(game.Bob, "Darksteel Ingot");
        var spell = Fixture(game);
        var context = game.Context(game.Alice);
        var definition = context.SpellDefinitions!(spell, game.Alice)!;
        CastJudge.OnlyReachesTheWrongSide(definition, spell, context).Should().BeTrue();
        foreach (IPlayerAgent bot in new IPlayerAgent[] { new HeuristicBotAgent(), BotSeat.Create(game.Alice, "Midrange", seed: 1) })
            (await bot.ChoosePriorityActionAsync(context)).Should().NotBeOfType<PriorityAction.CastSpell>();
        if (indestructible) return;

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Graveyard);
        own.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact, ProvesFamily("line.spell-instruction", Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheSpellFizzlesIfItsOnlyTargetBlinks()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        var stone = game.Place(game.Bob, "Mind Stone");
        var spell = Fixture(game);
        game.Script(game.Alice).QueueTargets([stone]);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(stone, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(stone, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }
        var countered = game.Record<SpellCounteredEvent>();
        await game.ResolveAsync();

        countered.Should().ContainSingle().Which.Reason.Should().Be(SpellCounterReason.AllTargetsIllegal);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        stone.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task HexproofIsExcludedAndIndestructibleCanStillBeChosen()
    {
        using var game = Seats();
        var boots = game.Place(game.Bob, "Swiftfoot Boots");
        var thopter = game.Place(game.Bob, "Ornithopter");
        var ingot = game.Place(game.Bob, "Darksteel Ingot");
        var anthem = game.Place(game.Carol, "Glorious Anthem");
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "C");
        (await game.ActivateAsync(game.Bob, boots.Abilities.OfType<IActivatedAbility>().Single(), thopter)).Should().BeTrue();
        await game.ResolveAsync();

        game.SetTurn(game.Alice);
        game.Script(game.Alice).OtherTargets = request =>
        {
            if (request.LegalCandidates.Contains(ingot))
            {
                request.LegalCandidates.Should().BeEquivalentTo(new object[] { boots, ingot });
                return [ingot];
            }
            request.LegalCandidates.Should().Equal(anthem);
            return [anthem];
        };
        (await game.CastAsync(game.Alice, Fixture(game))).Should().BeTrue();
        await game.ResolveAsync();

        ingot.Zone.Should().Be(ZoneType.Battlefield);
        thopter.Zone.Should().Be(ZoneType.Battlefield);
        anthem.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact, ProvesFamily("line.spell-instruction", Scenario.Replacement, Partition = Partition)]
    public async Task EachAffectedControllerChoosesAReplacementInTheSameBatch()
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Rest in Peace");
        var stone = game.Place(game.Bob, "Mind Stone");
        var anthem = game.Place(game.Carol, "Glorious Anthem");
        game.Services.Replacements.Register<ZoneMoveIntent>(new ReturnInstead(stone));
        game.Services.Replacements.Register<ZoneMoveIntent>(new ReturnInstead(anthem));
        game.Script(game.Alice).QueueTargets([stone]);
        game.Script(game.Alice).QueueTargets([anthem]);
        game.Script(game.Bob).QueueReplacementOrder(0);
        game.Script(game.Carol).QueueReplacementOrder(1);
        (await game.CastAsync(game.Alice, Fixture(game))).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Bob).ReplacementOrdersAsked.Should().ContainSingle();
        game.Script(game.Carol).ReplacementOrdersAsked.Should().ContainSingle();
        new[] { stone.Zone, anthem.Zone }.Should().BeEquivalentTo(new[] { ZoneType.Exile, ZoneType.Hand });
    }

    private sealed class ReturnInstead(ICard permanent) : IReplacementEffect<ZoneMoveIntent>
    {
        public bool OneShot => true;
        public object Tag => this;

        public bool Applies(ZoneMoveIntent move, IReadOnlyList<object> history) =>
            ReferenceEquals(move.Card, permanent) && move is { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Graveyard };

        public ZoneMoveIntent Preview(ZoneMoveIntent move, IReadOnlyList<object> history) => move with { ToZone = ZoneType.Hand };

        public ZoneMoveIntent Replace(ZoneMoveIntent move, IReadOnlyList<object> history) => Preview(move, history);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFullBoardGivesEitherBotOneUsefulPickPerOpponent(bool clientBot)
    {
        using var game = Seats();
        game.SetTurn(game.Alice);
        foreach (var player in game.Players)
            for (var i = 0; i < 99; i++)
                game.Place(player, "Ornithopter");
        var stones = game.Players.Select(player => game.Place(player, "Mind Stone")).ToArray();
        game.SetAgent(game.Alice, clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        (await game.CastAsync(game.Alice, Fixture(game))).Should().BeTrue();
        var cast = (Spell)game.Services.Stack.Top!;
        cast.ChosenTargets.Should().Equal(stones.Skip(1).Cast<object>());
        await game.ResolveAsync();
        stones[0].Zone.Should().Be(ZoneType.Battlefield);
        stones.Skip(1).Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);
    }

    internal static TestGame Seats(bool teams = false) =>
        new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
            new TestSeat(Deck: ScenarioKit.Library), dave: new TestSeat(Deck: ScenarioKit.Library),
            seatTeams: teams ? ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1) : null);

    internal static Card Fixture(TestGame game) =>
        (Card)game.Place(game.Alice, DefinitionBuild.Build(Definition("Removal Fixture"), game.Alice), ZoneType.Hand);

    internal static CardDefinition Definition(string name, string manaCost = "{0}")
    {
        var wave = EmbeddedCardRepository.Shared.GetByName("Dismantling Wave")!;
        var family = new InstructionSpellFamily();
        var reading = family.Read(wave, Words);
        reading.Should().NotBeNull("the first line of Dismantling Wave is an instruction row");
        var spell = family.DefineSpell(reading!);
        spell.Should().NotBeNull();
        return CardDefinition.Sorcery(name, manaCost)
            .Spell(targets => targets.Target(spell!.Targets[0]), spell!.Effect).Build();
    }
}
