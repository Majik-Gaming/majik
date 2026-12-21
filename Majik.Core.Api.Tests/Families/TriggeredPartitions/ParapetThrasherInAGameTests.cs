using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays all three modes of the grouped Dragon trigger on its deck-built source.</summary>
public sealed class ParapetThrasherInAGameTests
{
    private const string Name = "Parapet Thrasher";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = GroupedOpponentModalPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingDestroysTheCapturedPlayersArtifactAndExilesOneCard(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [Validates(Name, 0)]
    [Validates(Name, 1)]
    [Validates(Name, 2, 1)]
    public async Task ADeckBuiltThrasherFliesAndGroupsItsDragonsByDamagedOpponent(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var source = game.Place(you, Name, ZoneType.Hand);
        source.Name.Should().Be(Name);
        source.ManaCost.Should().Be("{2}{R}{R}");
        game.SetTurn(you);
        game.AddMana(you, "2RR");
        (await game.CastAsync(you, source)).Should().BeTrue();
        await game.ResolveAsync();
        var thrasher = (Permanent)source;
        thrasher.Zone.Should().Be(ZoneType.Battlefield);
        thrasher.PrintedPowerToughness.Should().Be((4, 3));
        thrasher.HasEffectiveKeyword("Flying").Should().BeTrue();
        var ground = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var otherDragon = Creature(game, you, CardSubtype.Dragon);
        var bear = Creature(game, you, CardSubtype.Bear);
        var ring = game.Place(game.Carol, "Sol Ring");
        var otherRing = game.Place(game.Bob, "Sol Ring");
        var script = game.Script(you);
        script.QueueMode(0);
        script.QueueTargets([ring]);
        script.QueueAttackers(new CombatPlan([new(thrasher, game.Carol), new(otherDragon, game.Carol), new(bear, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, context =>
        {
            BlockLegality.CanBlock(ground, thrasher, out _, game.Services.Effects).Should().BeFalse();
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
            trigger.TriggeringPlayer.Should().BeSameAs(game.Carol);
            trigger.TriggeringAmount.Should().Be(6);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        script.TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().Equal(ring);
        ring.Zone.Should().Be(ZoneType.Graveyard);
        otherRing.Zone.Should().Be(ZoneType.Battlefield);
        game.Carol.LifeTotal.Should().Be(14);
        game.Bob.LifeTotal.Should().Be(18);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [Validates(Name, 2, 2)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition, Wording = "an opponent")]
    public async Task WithNoLegalArtifactTheDamageModeDealsFourToTheOtherOpponentsTogether(int seats)
    {
        using var game = NewGame(seats);
        var thrasher = (Permanent)game.Place(game.Alice, Name);
        var hitter = Creature(game, game.Alice, CardSubtype.Dragon);
        game.Place(game.Bob, "Sol Ring");
        game.Place(game.Carol, "Grizzly Bears");
        var log = new DecisionLog();
        log.Attach(game.Game);
        var totalsAtHit = new List<int[]>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(hit =>
        {
            if (hit.SourceCard == thrasher) totalsAtHit.Add(game.Players.Select(player => player.LifeTotal).ToArray());
        });

        game.Script(game.Alice).QueueMode(1);
        Hit(game, (hitter, game.Carol));
        await game.ResolveAsync();

        var offer = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOption>());
        offer.Unavailable!.Select(reason => reason is null).Should().Equal(false, true, true);
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
        var expected = seats == 3 ? new[] { 20, 16, 18 } : [20, 16, 18, 16];
        game.Players.Select(player => player.LifeTotal).Should().Equal(expected);
        totalsAtHit.Should().HaveCount(seats - 2).And.OnlyContain(totals => totals.SequenceEqual(expected));
    }

    [Theory]
    [InlineData(3, "Mountain", true)]
    [InlineData(4, "Goblin Piker", true)]
    [InlineData(4, "Mountain", false)]
    [Validates(Name, 2, 3)]
    public async Task ExileGrantsOnlyNormalPlayOfTheTopCardThroughTheTurn(int seats, string topName, bool play)
    {
        using var game = NewGame(seats, topName);
        var you = game.Alice;
        var thrasher = (Permanent)game.Place(you, Name);
        var library = you.Zones.Library.GetCards().Cast<Card>().ToArray();
        var top = library[0];
        var otherLand = game.Place(you, "Island", ZoneType.Hand);
        game.SetTurn(you, StepStateType.CombatDamage);
        game.Script(you).QueueMode(2);
        Hit(game, (thrasher, game.Bob));
        await game.ResolveAsync();

        top.Zone.Should().Be(ZoneType.Exile);
        top.RuntimeExileCastAllowedCaster.Should().BeSameAs(you);
        you.Zones.Library.GetCards().Should().Equal(library.Skip(1));
        if (topName == "Mountain")
        {
            var land = new PriorityAction.PlayLand(top);
            (await game.ActAsync(you, land)).Should().BeFalse();
            await game.BeginStepAsync(StepStateType.PostCombatMain);
            if (play)
            {
                (await game.ActAsync(you, land)).Should().BeTrue();
            }
            else
            {
                (await game.ActAsync(you, new PriorityAction.PlayLand(otherLand))).Should().BeTrue();
                (await game.ActAsync(you, land)).Should().BeFalse();
                await game.BeginStepAsync(StepStateType.Cleanup);
                top.Zone.Should().Be(ZoneType.Exile);
                top.RuntimeExileLandPlayAllowedPlayer.Should().BeNull();
                top.RuntimeExileCastAllowedCaster.Should().BeNull();
                game.SetTurn(you, turn: 2);
                (await game.ActAsync(you, land)).Should().BeFalse();
            }
        }
        else
        {
            var cast = new PriorityAction.CastSpell(top, [], AlternativeCost:
                new ExileCastAlternativeCost("from exile", top.RuntimeExileCastCost!));
            game.AddMana(you, "1R");
            (await game.ActAsync(you, cast)).Should().BeFalse();
            await game.BeginStepAsync(StepStateType.PostCombatMain);
            (await game.ActAsync(you, cast)).Should().BeFalse();
            game.AddMana(you, "1R");
            (await game.ActAsync(you, cast)).Should().BeTrue();
            await game.ResolveAsync();
        }
        if (play) top.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task SimultaneousHitsUseIndependentRecipientsAndShareOnlyTheSourceModeHistory(int seats)
    {
        using var game = NewGame(seats);
        var source = (Permanent)game.Place(game.Alice, Name);
        var second = Creature(game, game.Alice, CardSubtype.Dragon);
        var outsider = Creature(game, game.Bob, CardSubtype.Dragon);
        var ring = game.Place(game.Bob, "Sol Ring");
        var decoy = game.Place(game.Carol, "Sol Ring");
        var top = game.Alice.Zones.Library.GetCards().First();
        var script = game.Script(game.Alice);
        var attacks = new List<(Permanent, Player)>
            { (source, game.Bob), (second, game.Bob), (second, game.Carol), (outsider, game.Carol) };
        if (seats == 4) attacks.Add((source, game.Players[3]));
        Hit(game, [.. attacks]);
        var waiting = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        waiting.Select(firing => (firing.TriggeringPlayer, firing.TriggeringAmount)).Should().BeEquivalentTo(seats == 4
            ? new (Player?, int?)[] { (game.Bob, 6), (game.Carol, 2), (game.Players[3], 4) }
            : [(game.Bob, 6), (game.Carol, 2)]);
        script.QueueTriggerOrder(waiting.OrderBy(firing => game.Players.ToList().IndexOf(firing.TriggeringPlayer!)).ToArray());
        script.QueueMode(0);
        script.QueueTargets([ring]);
        script.QueueMode(1);
        if (seats == 4) script.QueueMode(2);
        await game.ResolveAsync();

        ring.Zone.Should().Be(ZoneType.Graveyard);
        decoy.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.LifeTotal.Should().Be(10);
        game.Carol.LifeTotal.Should().Be(16);
        if (seats == 4) game.Players[3].LifeTotal.Should().Be(12);
        else
        {
            Hit(game, (source, game.Carol));
            await game.ResolveAsync();
        }
        top.Zone.Should().Be(ZoneType.Exile);

        var next = game.Alice.Zones.Library.GetCards().First();
        Hit(game, (source, game.Carol));
        await game.ResolveAsync();
        next.Zone.Should().Be(ZoneType.Library);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.SetTurn(game.Alice, turn: 2);
        script.QueueMode(0);
        script.QueueTargets([decoy]);
        Hit(game, (source, game.Carol));
        await game.ResolveAsync();
        decoy.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task AtTwoSeatsChoosingDamageUsesTheModeEvenWithNoOtherOpponent()
    {
        using var game = NewGame(2);
        var source = (Permanent)game.Place(game.Alice, Name);
        var script = game.Script(game.Alice);
        script.QueueMode(1);
        Hit(game, (source, game.Bob));
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(16);
        game.Alice.LifeTotal.Should().Be(20);
        var top = game.Alice.Zones.Library.GetCards().First();
        Hit(game, (source, game.Bob));
        await game.ResolveAsync();
        top.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATargetThatChangesControllerOrIncarnationIsIllegalAndItsModeStaysUsed(bool blink)
    {
        using var game = NewGame(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var artifact = (Permanent)game.Place(game.Bob, "Sol Ring");
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueTargets([artifact]);
        Hit(game, (source, game.Bob));
        await Announce(game);
        if (blink)
        {
            game.Leave(artifact, ZoneType.Exile);
            game.Services.Zones.MoveCard(artifact, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }
        else
        {
            game.Services.Effects.Register(ControlEffects.Gain(artifact, game.Carol));
        }
        await game.ResolveAsync();
        artifact.Zone.Should().Be(ZoneType.Battlefield);

        var newTarget = game.Place(game.Bob, "Sol Ring");
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(game.Alice).QueueMode(2);
        Hit(game, (source, game.Bob));
        await game.ResolveAsync();
        var offer = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOption>());
        offer.Unavailable![0].Should().Contain("chosen this turn");
        newTarget.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task ControlChangeKeepsTheFiringControllerAndTheObjectsModeHistory()
    {
        using var game = NewGame(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var you = game.Alice;
        var newController = game.Players[3];
        game.Script(you).QueueMode(1);
        Hit(game, (source, game.Bob));
        await Announce(game);
        game.Services.Effects.Register(ControlEffects.Gain(source, newController));
        await game.ResolveAsync();

        game.Players.Select(seat => seat.LifeTotal).Should().Equal(20, 16, 16, 16);
        var top = newController.Zones.Library.GetCards().First();
        Hit(game, (source, you));
        await game.ResolveAsync();
        top.Zone.Should().Be(ZoneType.Exile);
        game.Players.Select(seat => seat.LifeTotal).Should().Equal(16, 16, 16, 16);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ANewIncarnationCanUseTheSameModeWhileTheOldFiringStillResolves()
    {
        using var game = NewGame(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var old = source.Ref;
        game.Script(game.Alice).QueueMode(1);
        Hit(game, (source, game.Bob));
        await Announce(game);
        game.Leave(source, ZoneType.Exile);
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        source.Ref.Should().NotBe(old);
        game.Script(game.Alice).QueueMode(1);
        Hit(game, (source, game.Carol));
        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();

        game.Players.Select(seat => seat.LifeTotal).Should().Equal(20, 12, 12, 12);
        hits.Where(hit => hit.ExplicitSource?.Object == old).Select(hit => hit.TargetPlayer)
            .Should().BeEquivalentTo([game.Carol, game.Players[3]]);
        hits.Where(hit => hit.SourceCard == source && hit.ExplicitSource?.Object != old).Select(hit => hit.TargetPlayer)
            .Should().BeEquivalentTo([game.Bob, game.Players[3]]);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyHasItsOwnModeHistoryAndCopiedFiringsKeepTheCapturedOpponentInAFork()
    {
        using var game = NewGame(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var token = Assert.Single(TokenFactory.CreateCopies(source, game.Alice));
        var hitter = Creature(game, game.Alice, CardSubtype.Dragon);
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueMode(1);
        Hit(game, (hitter, game.Bob));
        await Announce(game);
        var stack = game.Services.Stack;
        var entries = stack.TargetableEntries().OfType<StackEntry>().ToArray();
        entries.Select(entry => StackEntry.SourceObjectOf(entry)).Should().BeEquivalentTo([source.Ref, token.Ref]);
        var copy = OntoTheStack.CopyTriggeredMode(stack, entries[0], game.Carol, game.Services.EventBus);
        copy.TriggeringPlayer.Should().BeSameAs(game.Bob);

        var fork = SandboxGame.From(game.Players, new GameRandom(71), _ => new ScriptedAgent { PlainAnswers = true },
            stack, game.Services.TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        var forkCopy = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        forkCopy.TriggeringPlayer.Should().BeSameAs(fork.Game.Players[1]);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        fork.Game.Players.Select(seat => seat.LifeTotal).Should().Equal(16, 18, 12, 8);
        game.Players.Select(seat => seat.LifeTotal).Should().Equal(20, 18, 20, 20);
        await game.ResolveAsync();
        game.Players.Select(seat => seat.LifeTotal).Should().Equal(16, 18, 12, 8);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task DamageStillUsesTheCapturedExclusionAfterConcessionAndRespectsPrevention()
    {
        using var game = NewGame(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        game.Services.Replacements.Register(new PreventAllDamageToYouAndYourPermanentsShield(game.Carol));
        game.Script(game.Alice).QueueMode(1);
        Hit(game, (source, game.Bob));
        await Announce(game);
        _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();

        game.Bob.HasLost.Should().BeTrue();
        game.Bob.LifeTotal.Should().Be(16);
        game.Carol.LifeTotal.Should().Be(20);
        game.Players[3].LifeTotal.Should().Be(16);
    }

    private static TestGame NewGame(int seats, string top = "Mountain")
    {
        var seat = new TestSeat(Deck: [top, "Plains", "Forest"]);
        return new(seat, seat, seats >= 3 ? seat : null, dave: seats >= 4 ? seat : null);
    }

    private static Permanent Creature(TestGame game, Player controller, CardSubtype subtype)
    {
        var definition = CardDefinition.Creature($"Fixture {subtype}", "", 2, 5).WithSubtype(subtype).Build();
        return (Permanent)game.Place(controller, DefinitionBuild.Build(definition, controller));
    }

    private static void Hit(TestGame game, params (Permanent Dragon, Player Recipient)[] attacks)
    {
        using var scope = game.Game.EnterScope();
        using (DamageFunnel.Simultaneously())
            foreach (var (source, recipient) in attacks)
                DamageFunnel.Deal(recipient, source.GetEffectivePower(), source, combat: true);
    }

    private static async Task Announce(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
    }

    private sealed class GroupedOpponentModalGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Fixture Dragon", "", 2, 5).WithSubtype(CardSubtype.Dragon);
            if (frame is not null) definition.WithAbility(frame);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
            return DestroyAndExile(game, source, game.Bob);
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            DestroyAndExile(game, table.Put(card), game.Players.First(player => player != table.You));

        private static async Task DestroyAndExile(TestGame game, Permanent source, Player recipient)
        {
            var controller = source.Controller!;
            var artifact = game.Place(recipient, "Sol Ring");
            game.Place(controller, "Mountain", ZoneType.Library);
            var top = controller.Zones.Library.GetCards().First();
            var script = game.Script(controller);
            script.QueueMode(0);
            script.QueueTargets([artifact]);
            Hit(game, (source, recipient));
            await game.ResolveAsync();
            artifact.Zone.Should().Be(ZoneType.Graveyard);

            script.QueueMode(2);
            Hit(game, (source, recipient));
            await game.ResolveAsync();
            top.Zone.Should().Be(ZoneType.Exile);
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("an opponent", "a player", StringComparison.Ordinal);
            yield return line.Replace("Dragons", "Dinosaurs", StringComparison.Ordinal);
            yield return line.Replace("combat damage", "damage", StringComparison.Ordinal);
            yield return line.Replace(" that hasn't been chosen this turn", "", StringComparison.Ordinal);
            yield return line.Replace("target artifact", "target permanent", StringComparison.Ordinal);
            yield return line.Replace("that opponent controls", "an opponent controls", StringComparison.Ordinal);
            yield return line.Replace("4 damage", "3 damage", StringComparison.Ordinal);
            yield return line.Replace("each other opponent", "each opponent", StringComparison.Ordinal);
            yield return line.Replace("play it this turn", "play it next turn", StringComparison.Ordinal);
            var parts = line.Split(" • ");
            yield return string.Join(" • ", parts[0], parts[2], parts[1], parts[3]);
        }
    }
}
