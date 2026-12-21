using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class GroupedDamageHandEntryInAGameTests
{
    internal const string Scourge = "Broodcaller Scourge";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = GroupedDamageHandEntryPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task AllReadingsPutOneCardAtTheCombinedBound(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task RemovingTheAbilityOrChangingTheSubtypeOrBoundBreaksTheGame(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        Assert.True(await runner.KillsLineRemoval(reading));
        var mutations = runner.Mutations(reading).Cast<LineReading>().ToArray();
        Assert.NotEmpty(mutations);
        foreach (var mutant in mutations)
            Assert.True(await runner.Kills(reading, mutant), mutant.Parameters);
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Fixture Source", "", 2, 6);
            if (frame is not null) definition.WithAbility(frame);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
            var line = TriggeredLineProof.Line(printed);
            const string lead = "Whenever one or more ";
            var subject = line[lead.Length..line.IndexOf(" deal combat damage", StringComparison.Ordinal)];
            var subtype = ((ObjectFilter.HasCardSubtype)PermanentPhrase.Read(subject, plural: true)!.Value.What).Subtype;
            return PlayToOnePlayer(game, game.Alice, game.Bob, source, subtype);
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            PlayToOnePlayer(game, table.You, table.Foe, table.Put(card), CardSubtype.Dragon);

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("Dragons", "Birds", StringComparison.Ordinal);
            yield return line.Replace("less than or equal to", "less than", StringComparison.Ordinal);
            yield return line.Replace("permanent card", "creature card", StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StrictCommanderCastsTheScourgeAndItsDragonCanPutALandWithoutPlayingIt(int seats)
    {
        const string commander = "Ghalta, Primal Hunger";
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Scourge], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Scourge, 1), new("Forest", 98)],
            [], GameFormat.Commander, repository, seats).Should().BeEmpty();

        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library, Commanders: [commander]),
            bob: new(Deck: ScenarioKit.Library, Commanders: ["Lathliss, Dragon Queen"]),
            carol: seats == 4 ? new(Deck: ScenarioKit.Library, Commanders: ["Tasigur, the Golden Fang"]) : null,
            dave: seats == 4 ? new(Deck: ScenarioKit.Library, Commanders: ["Aurelia, the Warleader"]) : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        var source = (Permanent)await ScenarioKit.Cast(game, you, Scourge, "5GG");
        await game.ResolveAsync();
        source.HasEffectiveKeyword("Flying").Should().BeTrue();
        var land = game.Place(you, "Forest", ZoneType.Hand);
        var other = game.Place(you, "Island", ZoneType.Hand);
        var target = game.Players[^1];
        game.Script(you).QueueFromHand(land);
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            land.Zone.Should().Be(ZoneType.Battlefield);
            other.Zone.Should().Be(ZoneType.Hand);
            return new PriorityAction.PlayLand(other);
        });
        await Attack(game, you, source, [new(source, target)], [(target, 5)]);

        land.Zone.Should().Be(ZoneType.Battlefield);
        other.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TwoDamagedPlayersHaveSeparateTotalsAndPrivateChoices()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Carol;
        var source = (Permanent)game.Place(you, Scourge);
        var first = Creature(game, you, "First dealer", 2, CardSubtype.Dragon);
        var second = Creature(game, you, "Second dealer", 2, CardSubtype.Dragon);
        var nonDragon = Creature(game, you, "Other attacker", 3, CardSubtype.Bear);
        var foreign = Creature(game, you, "Third dealer", 3, CardSubtype.Bear);
        game.Services.Effects.Register(TypeEffects.AddSubtype(foreign, CardSubtype.Dragon));
        var atFour = game.Place(you, "Hill Giant", ZoneType.Hand);
        var atThree = game.Place(you, "Sol Ring", ZoneType.Hand);
        var log = new DecisionLog();
        log.Attach(game.Game);
        for (var i = 0; i < 2; i++)
            game.Script(you).QueueFromHand(options => options.Contains(atFour) ? atFour : null);
        var groups = game.Record<CreaturesHitPlayer>();

        await Attack(game, you, source,
            [new(first, game.Alice), new(second, game.Alice), new(nonDragon, game.Alice), new(foreign, game.Bob)],
            [(game.Alice, 4), (game.Bob, 3)]);

        atFour.Zone.Should().Be(ZoneType.Battlefield);
        atThree.Zone.Should().Be(ZoneType.Hand);
        var choice = log.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>()
            .Where(decision => decision.Context.Reason == DecisionReason.FromHand).ToArray();
        choice.Should().HaveCount(2).And.OnlyContain(decision => decision.For == you && decision.Optional);
        choice.Should().ContainSingle(decision => decision.Options.Contains(atFour));
        choice.Should().OnlyContain(decision => decision.Options.Contains(atThree));
        game.Alice.LifeTotal.Should().Be(13);
        game.Bob.LifeTotal.Should().Be(17);
        groups.Should().HaveCount(2);
        var allSources = groups.Single(group => group.Damaged == game.Alice);
        allSources.Creatures.Should().BeEquivalentTo([first, second, nonDragon]);
        allSources.Hits.Select(hit => (hit.Source, hit.Amount))
            .Should().BeEquivalentTo([(first.Ref, 2), (second.Ref, 2), (nonDragon.Ref, 3)]);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task ControlAtDamageDeterminesWhoMayChooseEvenAfterTheSourceChangesHands() =>
        InVariant(Variant.ControlChange, moveSource: (game, source) =>
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob)));

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task ACopyUsesItsOwnControllerAndThePrintedSubtype() => InVariant(Variant.Copy);

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public Task TheSavedBoundSurvivesSourceAndAttackerDeparture() =>
        InVariant(Variant.Plain, moveSource: (game, source) => game.Leave(source, ZoneType.Exile), moveDealer: true);

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task PostPreventionDamageSetsTheCapAndCompletelyPreventedHitsDoNotFire()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Scourge);
        var dealer = Creature(game, you, "Replaced dealer", 4, CardSubtype.Dragon);
        var prevented = Creature(game, you, "Prevented dealer", 4, CardSubtype.Dragon);
        var nonDragon = Creature(game, you, "Unprevented dealer", 5, CardSubtype.Bear);
        var atTwo = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var atFour = game.Place(you, "Hill Giant", ZoneType.Hand);
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(2));
        var shield = (Permanent)game.Place(game.Carol, "Sol Ring");
        game.Services.Replacements.Register(new PreventAllDamageToPlayerShield(shield));
        game.Script(you).QueueFromHand(options =>
        {
            options.Should().Contain(atTwo).And.NotContain(atFour);
            return atTwo;
        });

        await Attack(game, you, source,
            [new(dealer, game.Bob), new(prevented, game.Carol), new(nonDragon, game.Bob)], [(game.Bob, 2)]);

        atTwo.Zone.Should().Be(ZoneType.Battlefield);
        atFour.Zone.Should().Be(ZoneType.Hand);
        game.Bob.LifeTotal.Should().Be(13);
        game.Carol.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData("Ensoul Artifact", false)]
    [InlineData("Grizzly Bears", true)]
    public async Task AFailedEntryLeavesTheChosenCardInHandWithoutAReveal(string name, bool replacement)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Scourge);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var before = ((Card)card).Ref;
        if (replacement)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, card) && move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Battlefield,
                (_, _) => null));
        game.Script(game.Alice).QueueFromHand(card);
        var moves = game.Record<CardMovedEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        await Attack(game, game.Alice, source, [new(source, game.Bob)], [(game.Bob, 5)]);

        card.Zone.Should().Be(ZoneType.Hand);
        ((Card)card).Ref.Should().Be(before);
        moves.Should().NotContain(move => ReferenceEquals(move.Card, card));
        reveals.Should().NotContain(reveal => ReferenceEquals(reveal.Card, card));
    }

    [Fact]
    public async Task AnotherPlayersDragonsAndNoncombatDamageDoNotTriggerTheScourge()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Scourge);
        using (game.Game.EnterScope())
            DamageFunnel.Deal(game.Bob, 3, source, events: game.Services.EventBus).Should().Be(3);
        game.Services.Triggers.PendingCount.Should().Be(0);
        var other = Creature(game, game.Bob, "Enemy Dragon", 3, CardSubtype.Dragon);
        await Attack(game, game.Bob, source, [new(other, game.Carol)], []);
        game.Carol.LifeTotal.Should().Be(17);
    }

    [Fact]
    public async Task EachHitCarriesTheSubtypeOfItsOwnDamageSourceEvenIfItChangesBeforeTheGroupCloses()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, Scourge);
        var dealer = Creature(game, game.Alice, "Lost Dragon type", 3, CardSubtype.Dragon);
        var other = Creature(game, game.Alice, "Gained Dragon type", 2, CardSubtype.Bear);
        var card = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(card);
        using (game.Game.EnterScope())
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Bob, 3, dealer, combat: true);
            DamageFunnel.Deal(game.Bob, 2, other, combat: true);
            game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(dealer));
            game.Services.Effects.Register(TypeEffects.AddSubtype(other, CardSubtype.Dragon));
            DamageFunnel.Deal(game.Bob, 1, other, combat: true);
        }
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Same(source, firing.Source);
        Assert.Equal(4, firing.TriggeringAmount);

        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForkAndItsChildResolveTheSamePrivateChoiceWithoutChangingTheOriginal(bool stacked)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Scourge);
        var card = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        using (game.Game.EnterScope())
            DamageFunnel.Deal(game.Players[3], 4, source, combat: true);
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var original = Assert.IsType<TriggeredAbility>(stacked
            ? game.Services.Stack.Top : Assert.Single(game.Services.Triggers.WaitingOrDelayed));

        var (fork, forkAgent) = Fork(game.Game);
        var (child, childAgent) = Fork(fork.Game);
        foreach (var (copy, agent) in new[] { (child, childAgent), (fork, forkAgent) })
        {
            Assert.True(copy.State.IsComplete);
            var firing = Assert.IsType<TriggeredAbility>(stacked
                ? copy.Game.Services.Stack.Top : Assert.Single(copy.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Equal((original.Id, original.SourceObject, 4), (firing.Id, firing.SourceObject, firing.TriggeringAmount!.Value));
            Assert.Same(copy.Game.Players[3], firing.TriggeringPlayer);
            var copiedCard = copy.State.CardMap[card.InstanceId];
            agent.QueueFromHand(copiedCard);
            using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(ZoneType.Battlefield, copiedCard.Zone);
            Assert.Equal(ZoneType.Hand, card.Zone);
        }

        game.Script(game.Alice).QueueFromHand(card);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, card.Zone);

        (SandboxGame Game, ScriptedAgent Agent) Fork(Majik.Core.Game.Game from)
        {
            ScriptedAgent? choosing = null;
            var copy = SandboxGame.From(from.Players, new GameRandom(19), player =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                if (player.Id == game.Alice.Id) choosing = script;
                return script;
            }, from.Services.Stack, from.Services.TurnState, EmbeddedCardRepository.Shared);
            return (copy, choosing!);
        }
    }

    private static async Task InVariant(Variant variant, Action<TestGame, Permanent>? moveSource = null, bool moveDealer = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(Scourge);
        await PlayToOnePlayer(game, table.You, table.Foe, source, CardSubtype.Dragon, moveSource, moveDealer);
    }

    private static async Task PlayToOnePlayer(TestGame game, Player you, Player foe, Permanent source, CardSubtype subtype,
        Action<TestGame, Permanent>? moveSource = null, bool moveDealer = false)
    {
        var first = Creature(game, you, "Earlier dealer", 3, subtype);
        var second = (Permanent)game.Place(you, "Universal Automaton");
        var nonmatching = Creature(game, you, "Unqualified dealer", 2, CardSubtype.Bear);
        var boundary = game.Place(you, "Hill Giant", ZoneType.Hand);
        var tooLarge = game.Place(you, "Spined Wurm", ZoneType.Hand);
        var instant = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        var expensiveX = game.Place(you, "Stonecoil Serpent", ZoneType.Hand);
        game.Script(you).QueueFromHand(options =>
        {
            options.Should().Contain(boundary).And.Contain(expensiveX);
            options.Should().NotContain(tooLarge).And.NotContain(instant);
            return boundary;
        });

        await Attack(game, you, source, [new(first, foe), new(second, foe), new(nonmatching, foe)], [(foe, 4)], () =>
        {
            moveSource?.Invoke(game, source);
            if (moveDealer)
            {
                var old = first.Ref;
                game.Leave(first, ZoneType.Exile);
                game.Place(you, first);
                first.Ref.Should().NotBe(old);
            }
        });

        boundary.Zone.Should().Be(ZoneType.Battlefield);
        boundary.Controller.Should().BeSameAs(you);
        tooLarge.Zone.Should().Be(ZoneType.Hand);
        instant.Zone.Should().Be(ZoneType.Hand);
        expensiveX.Zone.Should().Be(ZoneType.Hand);
        foe.LifeTotal.Should().Be(14);
    }

    private static Permanent Creature(TestGame game, Player you, string name, int power, CardSubtype subtype) =>
        (Permanent)game.Place(you, DefinitionBuild.Build(CardDefinition.Creature(name, "", power, 5).WithSubtype(subtype).Build(), you));

    private static async Task Attack(TestGame game, Player active, Permanent source, AttackerDeclaration[] attacks,
        (Player Damaged, int Amount)[] expected, Action? respond = null)
    {
        var you = source.Controller;
        var sourceRef = source.Ref;
        foreach (var attack in attacks) attack.Attacker.ClearSummoningSickness();
        game.Script(active).QueueAttackers(new CombatPlan(attacks));
        var sawCombat = false;
        game.Script(active).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            sawCombat = true;
            var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Where(firing => ReferenceEquals(firing.Source, source)).ToArray();
            firings.Select(firing => (firing.TriggeringPlayer, firing.TriggeringAmount))
                .Should().BeEquivalentTo(expected.Select(hit => ((Player?)hit.Damaged, (int?)hit.Amount)));
            foreach (var firing in firings)
            {
                firing.ControllerWhenTriggered.Should().BeSameAs(you);
                firing.SourceObject.Should().Be(sourceRef);
                firing.TargetRequests.Should().BeEmpty();
            }
            respond?.Invoke();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(active);
        sawCombat.Should().BeTrue();
    }
}
