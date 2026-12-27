using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Cards.Types;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "{1}, {T}: Add two mana in any combination of colors. Spend this mana only to cast Dragon spells or activate
/// abilities of Dragons." (CR 106.4, 106.6, 605.1a): the fifteen results, what the mana pays for, and what it never
/// pays for.
/// </summary>
public sealed class OrbOfDragonkindManaInAGameTests
{
    private const string Orb = "Orb of Dragonkind";

    private static readonly string[] Pairs =
        ["WW", "WU", "WB", "WR", "WG", "UU", "UB", "UR", "UG", "BB", "BR", "BG", "RR", "RG", "GG"];

    [Fact]
    public async Task EveryPairOfColours_IsOfferedOnce_AndMadeByOneActivation()
    {
        using (var look = new TestGame())
        {
            var abilities = PlaceOrb(look, look.Alice).Abilities.OfType<ManaAbility>().ToList();
            abilities.Select(a => a.ManaGenerated).Should().BeEquivalentTo(Pairs.Select(Mana));
        }

        foreach (var pair in Pairs)
        {
            using var game = new TestGame();
            var orb = PlaceOrb(game, game.Alice);
            await Tap(game, game.Alice, orb, pair);
            game.Alice.ManaPool.Total.Should().Be(2, pair);
            game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(Mana(pair), false), pair);
            game.Alice.ManaPool.Units.Should().OnlyContain(u => u.Restriction != null && u.Source == orb.Ref);
            orb.IsTapped.Should().BeTrue();
        }
    }

    [Fact]
    public async Task TheTwoMana_MayPayTwoDifferentCosts()
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var dragon = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        await Tap(game, game.Alice, orb, "RR");

        (await game.ActivateAsync(game.Alice, Ability(dragon))).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(1);
        await game.ResolveAsync();
        (await game.ActivateAsync(game.Alice, Ability(dragon))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        dragon.GetEffectivePower().Should().Be(7);
    }

    [Theory]
    [InlineData("Dragon Hatchling", "RR", true)]
    [InlineData("Nameless Inversion", "BB", true)]
    [InlineData("Grizzly Bears", "GG", false)]
    public async Task PaysADragonSpell_AndNoOtherSpell(string name, string pair, bool pays)
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        await Tap(game, game.Alice, orb, pair);

        var cast = await game.CastAsync(game.Alice, card, name == "Nameless Inversion" ? [target] : []);

        cast.Should().Be(pays, name);
        game.Alice.ManaPool.Total.Should().Be(pays ? 0 : 2);
    }

    [Theory]
    [InlineData("Shivan Dragon", "RR", true)]
    [InlineData("Frozen Shade", "BB", false)]
    public async Task PaysAnAbilityOfADragonPermanent_AndNoOtherCreaturesAbility(string name, string pair, bool pays)
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var source = (Permanent)game.Place(game.Alice, name);
        await Tap(game, game.Alice, orb, pair);

        (await game.ActivateAsync(game.Alice, Ability(source))).Should().Be(pays);

        game.Alice.ManaPool.Total.Should().Be(pays ? 1 : 2);
    }

    // CR 109.2 - "abilities of Dragons" are abilities of permanents: a Dragon card's plainscycling and eternalize are not.
    [Theory]
    [InlineData(ZoneType.Hand, "WW", "")]
    [InlineData(ZoneType.Graveyard, "WW", "CC")]
    public async Task DoesNotPayAnAbilityOfADragonCard_OutsideTheBattlefield(ZoneType zone, string pair, string other)
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var dragon = game.Place(game.Alice, "Timeless Dragon", zone);
        game.Place(game.Alice, "Plains", ZoneType.Library);
        game.SetTurn(game.Alice);
        await Tap(game, game.Alice, orb, pair);
        if (other.Length > 0) game.AddMana(game.Alice, other);
        var ability = dragon.Abilities.OfType<ActivatedAbility>().Single(a => ActivationZone.Of(a) == zone);
        bool Offered() => PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects)
            .ActivatableAbilities.Any(a => a.PermanentInstanceId == dragon.InstanceId);

        Offered().Should().BeFalse("only restricted mana could complete the cost");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        dragon.Zone.Should().Be(zone);
        game.Alice.ManaPool.Total.Should().Be(pair.Length + other.Length);

        // The same ability with as much unrestricted mana: the restriction is what refused it.
        game.AddMana(game.Alice, "WW");
        Offered().Should().BeTrue();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
    }

    [Fact]
    public async Task PaysAChangeling_WhichIsADragonSpellInEveryZone()
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var card = game.Place(game.Alice, "Changeling Outcast", ZoneType.Hand);
        await Tap(game, game.Alice, orb, "BB");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue("changeling works in every zone (CR 702.73a)");
        game.Alice.ManaPool.Total.Should().Be(1);
    }

    // Haven's mana pays a Dragon creature spell but no noncreature one and no ability; the Orb's pays all three.
    [Fact]
    public void BesideOtherSources_GroupingTheSearch_ChangesNoAnswer()
    {
        var random = new System.Random(6865);
        string[] pool = [Orb, Orb, "Haven of the Spirit Dragon", "Prismatic Lens", "Mountain", "Swamp", "Eldrazi Temple"];
        string[] costs = ["{R}", "{B}{B}", "{2}{R}{R}", "{W}{U}{B}{R}{G}", "{4}{R}", "{3}{B}", "{1}{G}{U}"];
        var payable = 0;
        var disagreements = new List<string>();
        for (var board = 0; board < 120; board++)
        {
            using var game = new TestGame();
            var names = Enumerable.Range(0, random.Next(2, 6)).Select(_ => pool[random.Next(pool.Length)]).ToList();
            foreach (var name in names) game.Place(game.Alice, name);
            var creature = (Card)game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
            var noncreature = (Card)game.Place(game.Alice, "Nameless Inversion", ZoneType.Hand);
            var onBattlefield = (Card)game.Place(game.Alice, "Shivan Dragon");
            var other = (Card)game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
            game.SetTurn(game.Alice);
            using var scope = game.Game.EnterScope();
            var cost = costs[random.Next(costs.Length)];
            foreach (var (what, card, spend) in new[]
                     {
                         ("creature", creature, ManaSpendContext.ForProspectiveCast(creature, game.Alice)),
                         ("noncreature", noncreature, ManaSpendContext.ForProspectiveCast(noncreature, game.Alice)),
                         ("ability", onBattlefield, ManaSpendContext.ForAbilityCost(onBattlefield)),
                         ("other", other, ManaSpendContext.ForProspectiveCast(other, game.Alice)),
                     })
            {
                bool Ask() => new ManaAvailability(new PaymentContext(game.Alice, game.Services.Effects))
                    .CanPayWithAnySource(ManaCost.Parse(cost), spend, card) == ManaAffordability.Payable;
                var grouped = Ask();
                bool alone;
                using (ManaPaymentResolver.WithoutGrouping()) alone = Ask();
                if (grouped) payable++;
                if (grouped != alone)
                    disagreements.Add($"{what} {cost} [{string.Join(", ", names)}]: grouped {grouped}, each source {alone}");
            }
        }

        disagreements.Should().BeEmpty();
        payable.Should().BeInRange(60, 420, "the seeds cover both answers");
    }

    [Fact]
    public async Task AWardCost_IsNotADragonSpellOrAbility()
    {
        using var game = new TestGame();
        var first = PlaceOrb(game, game.Alice);
        var second = PlaceOrb(game, game.Alice);
        var warded = (Permanent)game.Place(game.Bob, "Hulking Raptor");
        var card = game.Place(game.Alice, "Nameless Inversion", ZoneType.Hand);
        await Tap(game, game.Alice, first, "BB");
        await Tap(game, game.Alice, second, "BB");
        (await game.CastAsync(game.Alice, card, warded)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(2);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
        warded.GetEffectivePower().Should().Be(5, "the ward trigger counters it: only restricted mana is left (CR 702.21a)");
    }

    [Fact]
    public async Task DoesNotPayAFaceDownCast()
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var card = game.Place(game.Alice, "Ironfist Crusher", ZoneType.Hand);
        await Tap(game, game.Alice, orb, "BB");
        game.AddMana(game.Alice, "C");
        var faceDown = FaceDownCastCost.Of(card);
        faceDown.Should().NotBeNull();

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: faceDown))).Should().BeFalse();

        game.Alice.ManaPool.Total.Should().Be(3);
    }

    [Fact]
    public async Task PaysAnAdditionalCost_OfADragonSpell()
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var card = game.Place(game.Alice, "Verix Bladewing", ZoneType.Hand);
        await Tap(game, game.Alice, orb, "RR");
        game.AddMana(game.Alice, "CCCCC");

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AdditionalCosts: [new KickerAdditionalCost(card, ManaCost.Parse("{3}"))]))).Should().BeTrue();

        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task PaysAnAlternativeCost_OfADragonSpell()
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var card = (Card)game.Place(game.Alice, "Nameless Inversion", ZoneType.Graveyard);
        game.SetTurn(game.Alice);
        card.GrantRuntimeGraveyardCast();
        await Tap(game, game.Alice, orb, "BB");
        game.Script(game.Alice).QueueTargets([target]);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, game.Context().TurnNumber)
            .Single(permitted => permitted.Card == card).Cost;

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [target], AlternativeCost: way))).Should()
            .BeTrue(string.Join("; ", game.Script(game.Alice).ActionsReversed));

        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task APermanentThatBecomesADragon_HasADragonsAbility_OnlyWhileItIsOne()
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var shade = (Permanent)game.Place(game.Alice, "Frozen Shade");
        await Tap(game, game.Alice, orb, "BB");

        (await game.ActivateAsync(game.Alice, Ability(shade))).Should().BeFalse("a Shade is not a Dragon");
        var grant = MakeDragon(game, shade);
        (await game.ActivateAsync(game.Alice, Ability(shade))).Should().BeTrue();
        await game.ResolveAsync();
        using (game.Game.EnterScope()) game.Services.Effects.Unregister(grant);

        (await game.ActivateAsync(game.Alice, Ability(shade))).Should().BeFalse("it is no longer a Dragon");
        game.Alice.ManaPool.Total.Should().Be(1);
    }

    [Fact]
    public async Task ASourceSacrificedForManaDuringTheActivation_IsJudgedAsItLastExisted()
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var dummy = (Permanent)game.Place(game.Alice, "Jousting Dummy");
        MakeDragon(game, dummy);
        await Tap(game, game.Alice, orb, "BB");
        // {3}: the two restricted mana are not enough, so the altar takes the source as the cost is paid.
        game.Script(game.Alice).QueueManaFrom(altar);

        (await game.ActivateAsync(game.Alice, Ability(dummy))).Should().BeTrue(
            string.Join("; ", game.Script(game.Alice).ActionsReversed));

        dummy.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue(
            "the ability is one of a Dragon (CR 608.2h), so the restricted mana pays two of the three");
    }

    // The units a plan names are spent without being asked again, so the read of a departed source is proved here at the
    // spend itself, where the engine asks when it has to choose other units (CR 113.7a, 608.2h).
    [Theory]
    [InlineData(null)]
    [InlineData("{T}: Add {R}. Spend this mana only to activate abilities of Dragons.")]
    [InlineData("{T}: Add {R}. Spend this mana only to activate abilities of Dragon sources.")]
    public void ADepartedSource_IsReadAsItLastWas_NotAsTheCardInTheGraveyard(string? printed)
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        var restriction = printed is null ? Makes(orb, "RR").SpendRestriction!
            : PrintedSpendRestriction.Parse(printed, orb)!.Restriction;
        var madeDragon = (Permanent)game.Place(game.Alice, "Jousting Dummy");
        MakeDragon(game, madeDragon);
        var noLongerDragon = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(noLongerDragon));
        var ofDummy = ManaSpendContext.ForAbilityCost(madeDragon);
        var ofDragon = ManaSpendContext.ForAbilityCost(noLongerDragon);
        ofDummy.Permits(restriction).Should().BeTrue();
        ofDragon.Permits(restriction).Should().BeFalse();

        foreach (var permanent in new[] { madeDragon, noLongerDragon })
            game.Services.Zones.MoveCard(permanent, ZoneType.Battlefield, ZoneType.Graveyard);

        madeDragon.Zone.Should().Be(ZoneType.Graveyard);
        ofDummy.Permits(restriction).Should().BeTrue("it was a Dragon as it left");
        ofDragon.Permits(restriction).Should().BeFalse("it was no Dragon as it left, whatever the card in the graveyard is");
    }

    [Fact]
    public async Task OneOrbsMana_DoesNotPayTheOthersPrice()
    {
        using var game = new TestGame();
        var first = PlaceOrb(game, game.Alice);
        var second = PlaceOrb(game, game.Alice);
        await Tap(game, game.Alice, first, "RR");

        (await game.ActAsync(game.Alice,
            new PriorityAction.ActivateManaAbility(second, Makes(second, "RR")))).Should().BeFalse();

        second.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(2);
    }

    [Fact]
    public async Task UnspentMana_EmptiesAtTheEndOfTheStep()
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        game.SetTurn(game.Alice);
        await Tap(game, game.Alice, orb, "RG");

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task AtFourSeats_ANewControllerWhoLeaves_TakesTheManaWithThem()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var orb = ScenarioKit.Steal(game, game.Alice, game.Carol, Orb);
        game.SetTurn(game.Carol);
        await Tap(game, game.Carol, orb, "RR");
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        game.Carol.ManaPool.Total.Should().Be(2);

        using (game.Game.EnterScope()) game.Carol.LoseLife(game.Carol.LifeTotal);
        game.CheckStateBasedActions();

        game.Carol.HasLost.Should().BeTrue();
        orb.Controller.Should().Be(game.Alice, "control effects of a player who leaves end (CR 800.4a)");
        foreach (var other in game.Players.Where(p => p != game.Carol)) other.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void TheOffer_ListsADragonSpellTheOrbCompletes_AndNoOtherSpellOfTheSameCost()
    {
        using var game = new TestGame();
        PlaceOrb(game, game.Alice);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        var dragon = game.Place(game.Alice, "Verix Bladewing", ZoneType.Hand);
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.SetTurn(game.Alice);

        var offered = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects).CastableCardIds;

        offered.Should().Contain(dragon.InstanceId).And.NotContain(giant.InstanceId);
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 3)]
    [InlineData(3, 4)]
    public async Task TheLargestXOfADragonWithX_IsOffered_AndCanBeCast_AndOneMoreCannot(int orbs, int lands)
    {
        // Each Orb takes one mana and makes two: lands + orbs mana in all, one of it the {R}.
        var largest = lands + orbs - 1;
        foreach (var x in new[] { largest, largest + 1 })
        {
            using var game = new TestGame();
            for (var i = 0; i < orbs; i++) PlaceOrb(game, game.Alice);
            for (var i = 0; i < lands; i++) game.Place(game.Alice, "Mountain");
            var card = (Card)game.Place(game.Alice, "Shivan Devastator", ZoneType.Hand);
            game.SetTurn(game.Alice);
            var mana = new ManaAvailability(new PaymentContext(game.Alice, game.Services.Effects));
            var spend = ManaSpendContext.ForProspectiveCast(card, game.Alice);

            CostReduction.LargestAffordableX(card, game.Alice, game.Players,
                total => mana.CanPayWithAnySource(total, spend, card) == ManaAffordability.Payable, upTo: mana.Potential,
                activePlayer: game.Alice).Should().Be(largest);
            game.Script(game.Alice).QueueX(x);
            (await game.CastAsync(game.Alice, card)).Should().Be(x == largest, $"X = {x}");
        }
    }

    [Theory]
    [InlineData(1, 8)]
    [InlineData(3, 12)]
    [InlineData(5, 20)]
    public void ThePaymentSearch_StaysWithinItsBound_BesideSeveralOrbs(int orbs, int lands)
    {
        using var game = new TestGame();
        for (var i = 0; i < orbs; i++) PlaceOrb(game, game.Alice);
        for (var i = 0; i < lands; i++) game.Place(game.Alice, "Mountain");
        var xDragon = (Card)game.Place(game.Alice, "Shivan Devastator", ZoneType.Hand);
        var fiveColour = (Card)game.Place(game.Alice, "Scion of the Ur-Dragon", ZoneType.Hand);
        game.SetTurn(game.Alice);
        var mana = new ManaAvailability(new PaymentContext(game.Alice, game.Services.Effects));
        var measured = new List<string>();

        // The most that can be paid, one more (the search has to exhaust), and the five colours.
        foreach (var (card, cost, payable) in new[]
                 {
                     (xDragon, $"{{{lands + orbs - 1}}}{{R}}", true),
                     (xDragon, $"{{{lands + orbs}}}{{R}}", false),
                     (fiveColour, "{W}{U}{B}{R}{G}", orbs >= 2),
                 })
        {
            ManaPaymentResolver.ResetSearchStates();
            mana.CanPayWithAnySource(ManaCost.Parse(cost), ManaSpendContext.ForProspectiveCast(card, game.Alice), card)
                .Should().Be(payable ? ManaAffordability.Payable : ManaAffordability.Impossible, cost);
            measured.Add($"{cost}: {ManaPaymentResolver.SearchStatesTotal}");
            ManaPaymentResolver.SearchStatesTotal.Should().BeLessThanOrEqualTo(2_000, string.Join("; ", measured));
        }

        Console.WriteLine($"{orbs} Orbs, {lands} lands: {string.Join("; ", measured)}");
    }

    [Fact]
    public async Task AForkWithRestrictedManaInThePool_ReachesTheSameFingerprint_AndStillRestrictsIt()
    {
        using var game = new TestGame();
        var orb = PlaceOrb(game, game.Alice);
        game.SetTurn(game.Alice);
        await Tap(game, game.Alice, orb, "RG");

        var copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent(), game.Services.Stack,
            game.Services.TurnState, EmbeddedCardRepository.Shared);

        StateFingerprint.Of(copy.State.Players, null, 0).Should()
            .Be(StateFingerprint.Of(game.Players, null, 0));
        var unit = copy.State.Players[0].ManaPool.Units.Should().HaveCount(2).And.Subject.First();
        using var scope = copy.Game.EnterScope();
        var dragon = (Card)copy.Game.CreateCard(copy.State.Players[0], "Shivan Dragon");
        var bears = (Card)copy.Game.CreateCard(copy.State.Players[0], "Grizzly Bears");
        unit.CanSpendOn(ManaSpendContext.ForProspectiveCast(dragon, copy.State.Players[0])).Should().BeTrue();
        unit.CanSpendOn(ManaSpendContext.ForProspectiveCast(bears, copy.State.Players[0])).Should().BeFalse();
    }

    [Fact]
    public async Task AReplayedSave_HoldsTheSameRestrictedMana()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(11));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var orb = live.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == Orb).InstanceId;
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(11));
        var pending = await Next(prompts);
        var mountain = live.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == "Mountain").InstanceId;
        var step = 0;
        while (live.Alice.ManaPool.Total < 2 || !pending.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
        {
            GameCommand command;
            if (step < 2 && pending.LegalActions is not null && pending.PlayerId == live.Alice.Id)
                command = step++ == 0
                    ? new ActivateManaAbilityCommand(mountain, "R")
                    : new ActivateManaAbilityCommand(orb, "U");
            else if (pending.ChoiceOptions is { } options)
                command = new ChoiceCommand(pending.ChoiceView!.Kind,
                    [options.First(o => o.Label.Contains("add {W}{U}")).Id]);
            else if (pending.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else
                command = SnapshotReplayTests.NextCommand(live, pending);
            pending = await Answer(live, prompts, pending, command);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(11));
        using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);

        replay.Alice.ManaPool.Units.Select(u => (u.Color, u.Restriction))
            .Should().Equal(live.Alice.ManaPool.Units.Select(u => (u.Color, u.Restriction)));
        replay.Alice.ManaPool.Units.Should().HaveCount(2).And.OnlyContain(u => u.Restriction != null);
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Battlefield: [Orb, "Mountain"], Library: ["Island", "Island", "Island"]),
        new Seat(Library: ["Island", "Island", "Island"])).Facade;

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt,
        GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }

    private static DefinedEffect MakeDragon(TestGame game, Permanent permanent)
    {
        using var scope = game.Game.EnterScope();
        var grant = TypeEffects.AddSubtype(permanent, CardSubtype.Dragon, tracking: ObjectTracking.None);
        game.Services.Effects.Register(grant);
        return grant;
    }

    private static ManaCost Mana(string pair) => ManaCost.Parse(string.Concat(pair.Select(c => $"{{{c}}}")));

    private static Permanent PlaceOrb(TestGame game, Player player) => (Permanent)game.Place(player, Orb);

    private static ManaAbility Makes(Permanent orb, string pair) =>
        orb.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == Mana(pair));

    private static ActivatedAbility Ability(Permanent source) => source.Abilities.OfType<ActivatedAbility>().First();

    private static async Task Tap(TestGame game, Player player, Permanent orb, string pair, bool price = true)
    {
        if (price) game.AddMana(player, "C");
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(orb, Makes(orb, pair)))).Should().BeTrue();
    }
}
