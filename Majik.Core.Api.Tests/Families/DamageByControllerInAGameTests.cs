using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Grothama's second line (CR 603.6c, 603.10a, 608.2h, 121.2c): each player draws by the damage that sources they
/// controlled dealt to the permanent this turn.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed partial class DamageByControllerInAGameTests
{
    private const string Grothama = "Grothama, All-Devouring";

    private const string TriggerFamily = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = LeavesDamageDrawPartition.Name;

    private static LineReading PrintedReading()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Grothama)!;
        return Assert.Single(PrintedLines.Of(card).Select(line => new TriggeredLineFamily().Read(card, line))
            .OfType<LineReading>());
    }

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(TriggerFamily, Scenario.Baseline, Partition = Partition)]
    public Task EachPlayerDrawsByThePrintedLine(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task TheProofRejectsOtherDrawersTurnsAndSources()
    {
        var reading = PrintedReading();
        var runner = ProofRunner.For(new TriggeredLineProof());
        var mutants = TriggeredPartitionGame.For(Partition)!.MutateReadings(reading).ToArray();
        Assert.NotEmpty(mutants);
        foreach (var changed in mutants) Assert.True(await runner.Kills(reading, changed), changed.Parameters);
    }

    private sealed class LeavesDamageDrawGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature(Grothama, "{3}{G}{G}", 10, 8);
            if (frame is not null) definition.WithAbility(frame);
            var witness = (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice);
            game.Place(game.Alice, witness);
            return Verify(game, witness);
        }

        internal override Task PlayCard(TestGame game, Table table, string card) => Verify(game, (Permanent)table.Put(card));

        private static async Task Verify(TestGame game, Permanent source)
        {
            foreach (var seat in game.Players)
                for (var i = 0; i < 6; i++) game.Place(seat, "Island", ZoneType.Library);
            var before = game.Players.Select(seat => seat.Zones.Hand.CardsView.Count).ToArray();
            Damage(game, source, 2, Bears(game, game.Players[0]));
            Damage(game, source, 3, Bears(game, game.Players[1]));
            game.Leave(source, ZoneType.Exile);
            await game.ResolveAsync();
            Assert.Equal([before[0] + 2, before[1] + 3, .. before.Skip(2)],
                game.Players.Select(seat => seat.Zones.Hand.CardsView.Count));
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("each player", "each opponent", StringComparison.Ordinal);
            yield return line.Replace("this turn", "last turn", StringComparison.Ordinal);
            yield return line.Replace("they controlled", "you controlled", StringComparison.Ordinal);
            yield return line.Replace("leaves the battlefield", "dies", StringComparison.Ordinal);
        }
    }

    private static TestSeat Stocked() => new(Deck: [.. Enumerable.Repeat("Island", 20)]);

    private static TestGame FourSeats() => new(Stocked(), Stocked(), Stocked(), dave: Stocked());

    // The card stays refused for its first line, so the witness is a definition with the printed second line only.
    private static Permanent Wurm(TestGame game, Player player)
    {
        var definition = CardDefinition.Creature(Grothama, "{3}{G}{G}", 10, 8)
            .WithAbility(TriggeredLineFamily.Frame(PrintedReading())!);
        var wurm = (Permanent)DefinitionBuild.Build(definition.Build(), player);
        game.Place(player, wurm);
        return wurm;
    }

    private static Permanent Bears(TestGame game, Player player) => (Permanent)game.Place(player, "Grizzly Bears");

    private static int[] Hands(TestGame game) => [.. game.Players.Select(seat => seat.Zones.Hand.CardsView.Count)];

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.ThreeSeats, Partition = Partition)]
    public async Task EachPlayerDrawsTheDamageTheirSourcesDealtToIt()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        DamageFunnel.Deal(wurm, 3, Bears(game, game.Players[0]));
        DamageFunnel.Deal(wurm, 2, Bears(game, game.Players[0]));
        DamageFunnel.Deal(wurm, 4, Bears(game, game.Players[1]));

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal([5, 4, 0, 0], Hands(game));
    }

    private static void Damage(TestGame game, Permanent wurm, int amount, Permanent source)
    {
        using var scope = game.Game.EnterScope();
        DamageFunnel.Deal(wurm, amount, source);
    }

    // CR 603.6c. "Leaves the battlefield" is a move to any zone.
    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Library)]
    public async Task AnyWayOfLeavingDrawsTheSame(ZoneType to)
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[0]);
        Damage(game, wurm, 3, Bears(game, game.Players[1]));
        var before = Hands(game);

        game.Leave(wurm, to);
        await game.ResolveAsync();

        var after = Hands(game);
        Assert.Equal(before[1] + 3, after[1]);
        Assert.Equal([before[2], before[3]], [after[2], after[3]]);
    }

    [Fact]
    public async Task AChangeOfControlIsNotLeaving()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[0]);
        Damage(game, wurm, 3, Bears(game, game.Players[1]));

        using (game.Game.EnterScope()) wurm.ChangeController(game.Players[2]);
        await game.ResolveAsync();

        Assert.Equal([0, 0, 0, 0], Hands(game));
    }

    // CR 608.2h. The controller as the damage was dealt.
    [Fact]
    public async Task ASourceThatChangesControllerAfterwardStillCountsForTheFirst()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        var source = Bears(game, game.Players[0]);
        Damage(game, wurm, 3, source);
        using (game.Game.EnterScope()) source.ChangeController(game.Players[1]);

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal([3, 0, 0, 0], Hands(game));
    }

    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.ControlChange, Partition = Partition)]
    public async Task ASourceControlledByAnotherThanItsOwnerCountsForItsController()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        var source = ControlledNotOwned.Put(game, game.Players[0], game.Players[1], "Grizzly Bears");
        Damage(game, wurm, 3, source);
        game.Leave(source, ZoneType.Graveyard);

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal([0, 3, 0, 0], Hands(game));
    }

    [Fact]
    public async Task ASpellThatDealtDamageCountsForItsCaster()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        var caster = game.Players[0];
        game.SetTurn(caster);
        var shock = game.Place(caster, "Shock", ZoneType.Hand);
        game.AddMana(caster, "R");
        Assert.True(await game.CastAsync(caster, shock, wurm));
        await game.ResolveAsync();

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal([2, 0, 0, 0], Hands(game));
    }

    // CR 615. Prevented damage was not dealt.
    [Fact]
    public async Task PreventedDamageIsNotCounted()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        var you = game.Players[2];
        game.SetTurn(you);
        var mother = (Permanent)game.Place(you, "Mother of Runes");
        Assert.True(await game.ActivateAsync(you, mother.Abilities.OfType<ActivatedAbility>().Single(), wurm));
        await game.ResolveAsync();
        Damage(game, wurm, 3, (Permanent)game.Place(game.Players[0], "Youthful Knight"));
        Damage(game, wurm, 1, Bears(game, game.Players[1]));

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal([0, 1, 0, 0], Hands(game));
    }

    // CR 614.1a. What the replacement made the damage is what was dealt.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Replacement, Partition = Partition)]
    public async Task DamageAReplacementAddsIsCounted()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        game.Place(game.Players[3], "Furnace of Rath");
        Damage(game, wurm, 3, Bears(game, game.Players[1]));

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal([0, 6, 0, 0], Hands(game));
    }

    // CR 120.3. Damage as -1/-1 counters is damage all the same.
    [Theory]
    [InlineData("Glistener Elf")]
    [InlineData("Kulrath Knight")]
    public async Task InfectAndWitherDamageIsCounted(string source)
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        Damage(game, wurm, 2, (Permanent)game.Place(game.Players[1], source));

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal([0, 2, 0, 0], Hands(game));
    }

    // CR 510.2, 510.4. Each blocker's damage in each combat damage step counts.
    [Fact]
    public async Task CombatDamageFromSeveralBlockersInBothDamageStepsCounts()
    {
        using var game = FourSeats();
        var active = game.Players[0];
        var defender = game.Players[1];
        var wurm = Wurm(game, active);
        var first = (Permanent)game.Place(defender, "Youthful Knight");
        var second = Bears(game, defender);
        game.Script(active).QueueAttackers(new CombatPlan([new AttackerDeclaration(wurm, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([new BlockerDeclaration(first, wurm), new BlockerDeclaration(second, wurm)]));
        await game.RunTurnAsync(active);
        var before = Hands(game);

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        var after = Hands(game);
        Assert.Equal(before[1] + 4, after[1]);
        Assert.Equal(before[0], after[0]);
    }

    [Fact]
    public async Task DamageOfAnEarlierTurnDoesNotCount()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        Damage(game, wurm, 3, Bears(game, game.Players[1]));
        await game.RunTurnAsync(game.Players[0]);
        var before = Hands(game);

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(before, Hands(game));
    }

    // CR 400.7. The returned permanent is a new object.
    [Fact]
    public async Task DamageToTheEarlierObjectDoesNotCountForTheReturnedOne()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        Damage(game, wurm, 3, Bears(game, game.Players[1]));
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(wurm, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(wurm, ZoneType.Exile, ZoneType.Battlefield, game.Players[2]);
        }
        await game.ResolveAsync();
        var before = Hands(game);
        Damage(game, wurm, 1, Bears(game, game.Players[0]));

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal([before[0] + 1, before[1], before[2], before[3]], Hands(game));
    }

    // CR 603.3a. The last controller puts the trigger on the stack; the damage dealt before the change counts.
    [Fact]
    public async Task DamageBeforeAChangeOfItsOwnControlStillCounts()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        Damage(game, wurm, 3, Bears(game, game.Players[1]));
        using (game.Game.EnterScope()) wurm.ChangeController(game.Players[3]);

        game.Leave(wurm, ZoneType.Graveyard);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Players[0]);
        Assert.Same(game.Players[3], Assert.Single(game.Services.Stack.GetAll()).Controller);
        await game.ResolveAsync();

        Assert.Equal([0, 3, 0, 0], Hands(game));
    }

    // CR 603.10a. Each looks back at its own damage.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TwoThatLeaveTogetherEachDrawTheirOwnDamage()
    {
        using var game = FourSeats();
        var one = Wurm(game, game.Players[2]);
        var two = Wurm(game, game.Players[3]);
        Damage(game, one, 3, Bears(game, game.Players[0]));
        Damage(game, two, 2, Bears(game, game.Players[1]));

        DiesDrawProof.Kill(game, one, two);
        await game.ResolveAsync();

        Assert.Equal([3, 2, 0, 0], Hands(game));
    }

    // CR 707.2.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Copy, Partition = Partition)]
    public async Task ACopyCountsTheDamageDealtToItself()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = Assert.Single(TokenFactory.CreateCopies(wurm, game.Players[3], zones: game.Services.Zones));
        Damage(game, wurm, 3, Bears(game, game.Players[0]));
        Damage(game, copy, 2, Bears(game, game.Players[1]));

        game.Leave(copy, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal([0, 2, 0, 0], Hands(game));
    }

    // CR 800.4a.
    [Fact]
    public async Task APlayerWhoHasLeftDrawsNothingAndTheOthersDraw()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        Damage(game, wurm, 3, Bears(game, game.Players[0]));
        Damage(game, wurm, 4, Bears(game, game.Players[1]));
        game.Leave(wurm, ZoneType.Graveyard);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Players[0]);

        _ = game.Game.ConcedeWhenNextChecked(game.Players[1]);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        Assert.True(game.Players[1].HasLost);
        Assert.Equal([3, 0, 0], game.Players.Where(seat => !seat.HasLost).Select(seat => seat.Zones.Hand.CardsView.Count));
    }

    // CR 121.2c, 704.5b. Every player draws before the state-based check.
    [Fact]
    public async Task APlayerWhoRunsOutDrawsWhatTheyCanAndLosesAfterEveryoneHasDrawn()
    {
        using var game = new TestGame(new(Deck: ["Island", "Island"]), Stocked(), Stocked(), dave: Stocked());
        game.SetTurn(game.Players[0]);
        var wurm = Wurm(game, game.Players[2]);
        var short_ = game.Players[0];
        Damage(game, wurm, 4, Bears(game, short_));
        Damage(game, wurm, 3, Bears(game, game.Players[1]));

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.True(short_.HasLost);
        Assert.Equal(3, game.Players.Single(seat => ReferenceEquals(seat, game.Bob)).Zones.Hand.CardsView.Count);
    }

    // CR 121.2, 614. Each card is drawn on its own, so a replacement of a draw from an empty library meets the third.
    [Fact]
    public async Task ADrawReplacementMeetsEachCardSeparately()
    {
        using var game = new TestGame(new(Deck: ["Island", "Island"]), Stocked(), Stocked(), dave: Stocked());
        var wurm = Wurm(game, game.Players[2]);
        var you = game.Players[0];
        game.Place(you, "Laboratory Maniac");
        Damage(game, wurm, 4, Bears(game, you));

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.False(you.HasLost);
        Assert.Equal(2, you.Zones.Hand.CardsView.Count);
        Assert.All(game.Players.Skip(1), seat => Assert.True(seat.HasLost));
    }

    // CR 603.10a, 613.1f. With no abilities as it last existed, nothing triggers.
    [Fact]
    public async Task WithNoAbilitiesItDrawsNothing()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        Damage(game, wurm, 3, Bears(game, game.Players[1]));
        await game.EnterAsync(game.Players[0], "Dress Down");
        await game.ResolveAsync();
        var before = Hands(game);

        game.Leave(wurm, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(before, Hands(game));
    }

    // The history a copied game carries names that game's players.
    [Fact]
    public async Task AForkDrawsForItsOwnPlayersAndLeavesTheGameAlone()
    {
        using var game = FourSeats();
        var wurm = Wurm(game, game.Players[2]);
        Damage(game, wurm, 3, Bears(game, game.Players[0]));
        Damage(game, wurm, 4, Bears(game, game.Players[1]));

        var fork = SandboxGame.From(game.Players, new GameRandom(17), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var forked = fork.Game.Players[2].Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == Grothama);
        using (fork.UncheckedDriver.Open())
        {
            fork.Game.Services.Zones.MoveCard(forked, ZoneType.Battlefield, ZoneType.Graveyard);
            await fork.UncheckedDriver.PriorityRoundAsync();
        }

        Assert.Equal([3, 4, 0, 0], fork.Game.Players.Select(seat => seat.Zones.Hand.CardsView.Count));
        Assert.Equal([0, 0, 0, 0], Hands(game));
        Assert.Equal(ZoneType.Battlefield, wurm.Zone);
    }
}
