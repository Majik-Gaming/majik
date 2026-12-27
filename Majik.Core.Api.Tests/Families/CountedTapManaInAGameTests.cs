using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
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
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedTapManaInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    public async Task TheWholeOutputIsOneColorAndResolvesImmediately(int seats, int count)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var source = Put(game, you);
        QueueAttacks(game, you, count);
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            var choices = source.Abilities.OfType<ManaAbility>().ToArray();
            Assert.Equal(new[] { count, count, count, count, count }, choices.Select(a => a.ManaGenerated.TotalValue));
            return new PriorityAction.ActivateManaAbility(source, choices.Single(a => a.ManaGenerated.Blue == count));
        });
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.True(source.IsTapped);
            Assert.Equal(ManaCounts.Of(ManaCost.OfColor(ManaColor.Blue, count)), you.ManaPool.Counts);
            Assert.True(game.Services.Stack.IsEmpty);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(source.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ZeroCanBeActivatedButCannotFundACast(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var source = Put(game, you);
        game.SetTurn(you);
        var mana = source.Abilities.OfType<ManaAbility>().First();
        Assert.True(mana.ManaGenerated.IsZero);
        Assert.True(ManaAbility.TapsForNothing(mana));
        Assert.False(CanPay(you, "{1}"));

        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, mana)));

        Assert.True(source.IsTapped);
        Assert.True(you.ManaPool.IsEmpty);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Fact]
    public async Task OneTapCannotSplitColorsOrPayTwiceAndTwoSourcesCanPayTogether()
    {
        using var game = Table(4);
        var you = game.Alice;
        var first = Put(game, you);
        var second = Put(game, you);
        QueueAttacks(game, you, 2);
        var spell = game.Place(you, (Permanent)DefinitionBuild.Build(
            CardDefinition.Artifact("Two-color fixture", "{W}{W}{U}{U}").Build(), you), ZoneType.Hand);
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            second.Tap();
            Assert.True(CanPay(you, "{W}{W}"));
            Assert.False(CanPay(you, "{W}{U}"));
            Assert.False(CanPay(you, "{W}{W}{W}"));
            second.Untap();
            Assert.True(CanPay(you, "{W}{W}{U}{U}"));
            Assert.False(first.IsTapped);
            Assert.True(you.ManaPool.IsEmpty);
            return new PriorityAction.CastSpell(spell, []);
        });
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.True(first.IsTapped);
            Assert.True(second.IsTapped);
            Assert.False(CanPay(you, "{1}"));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Battlefield, spell.Zone);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    public async Task ReplacedManaKeepsItsRestrictionAndDuration(int seats, int count)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var source = Put(game, you, new TapManaDef(default,
            SpendOnly: new SpendOnlyDef(CostSpellFilter.CreatureOfSubtype(CardSubtype.Elf)),
            Counted: new(new QuantityDef.OpponentsAttackedThisTurn(), ManaColor.Red, ManaDuration.Turn)));
        game.Services.Replacements.Register(new GreenAndDoubled(you));
        QueueAttacks(game, you, count);
        var elf = game.Place(you, "Elvish Mystic", ZoneType.Hand);
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.Equal(count, source.Abilities.OfType<ManaAbility>().Single().ManaGenerated.Red);
            Assert.False(CanPay(you, "{G}"));
            return new PriorityAction.CastSpell(elf, []);
        });
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.True(source.IsTapped);
            Assert.Equal(2 * count - 1, you.ManaPool.Total);
            Assert.All(you.ManaPool.Units, unit =>
            {
                Assert.Equal(ManaColor.Green, unit.Color);
                Assert.Equal(ManaDuration.Turn, unit.Lasts);
                Assert.NotNull(unit.Restriction);
            });
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.Equal(2 * count - 1, you.ManaPool.Total);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Battlefield, elf.Zone);
        Assert.True(you.ManaPool.IsEmpty);
    }

    [Fact]
    public async Task TheCurrentControllerUsesTheirOwnAttackHistory()
    {
        using var game = Table(4);
        var you = game.Alice;
        var source = Put(game, game.Bob);
        QueueAttacks(game, you, 2);
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.All(source.Abilities.OfType<ManaAbility>(), a => Assert.True(a.ManaGenerated.IsZero));
            game.Services.Effects.Register(ControlEffects.Gain(source, you));
            var ability = source.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated.Green == 2);
            return new PriorityAction.ActivateManaAbility(source, ability);
        });
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.Equal(2, you.ManaPool.Green);
            Assert.True(game.Bob.ManaPool.IsEmpty);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(source.IsTapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsFundACastOnlyAfterAttacking(bool shippedBot)
    {
        using var game = Table(2);
        var you = game.Alice;
        var source = Put(game, you);
        var elf = game.Place(you, "Elvish Mystic", ZoneType.Hand);
        ((Permanent)game.Place(you, "Grizzly Bears")).ClearSummoningSickness();
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.BeginningOfCombat)
            {
                Assert.False(source.IsTapped);
                Assert.Equal(ZoneType.Hand, elf.Zone);
            }
        });

        await game.RunTurnAsync(you);

        Assert.True(source.IsTapped);
        Assert.Equal(ZoneType.Battlefield, elf.Zone);
    }

    [Fact]
    public async Task FailedPaymentReversesTheCountedTapAndItsUnits()
    {
        using var game = Table(4);
        var you = game.Alice;
        var counted = Put(game, you, new TapManaDef(default,
            Counted: new(new QuantityDef.OpponentsAttackedThisTurn(), ManaColor.Blue, ManaDuration.Turn)));
        var legacy = game.Place(you, new Land("Legacy mana fixture"));
        // Simulate an existing opaque producer failing after the counted source has paid.
        legacy.AddAbility(new ManaAbility(legacy, you, () => ManaCost.Parse("{G}"), printedManaGenerated: ManaCost.Parse("{R}")));
        var spell = game.Place(you, (Permanent)DefinitionBuild.Build(
            CardDefinition.Artifact("Failed payment fixture", "{U}{U}{R}").Build(), you), ZoneType.Hand);
        QueueAttacks(game, you, 2);
        var made = new List<ManaCost>();
        game.Services.EventBus.Subscribe<ManaAbilityActivatedEvent>(e =>
        {
            if (e.Ability.Source == counted) made.Add(e.ManaGenerated);
        });
        var script = game.Script(you);
        script.QueueManaFrom(counted, legacy);
        script.QueuePriorityAt(StepStateType.PostCombatMain, _ => new PriorityAction.CastSpell(spell, []));
        script.QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.Equal(ManaCost.Parse("{U}{U}"), Assert.Single(made));
            Assert.False(counted.IsTapped);
            Assert.False(legacy.IsTapped);
            Assert.True(you.ManaPool.IsEmpty);
            Assert.True(game.Services.Stack.IsEmpty);
            Assert.Equal(ZoneType.Hand, spell.Zone);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Single(made);
        Assert.False(counted.IsTapped);
    }

    [Fact]
    public async Task AnOpponentWhoLeftAfterBeingAttackedStillCounts()
    {
        using var game = Table(4);
        var you = game.Alice;
        var source = Put(game, you);
        QueueAttacks(game, you, 2);
        Task? departure = null;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            departure = game.Game.ConcedeWhenNextChecked(game.Carol);
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.True(game.Carol.HasLost);
            var mana = source.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated.Red == 2);
            return new PriorityAction.ActivateManaAbility(source, mana);
        });

        await game.RunTurnAsync(you);

        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(source.IsTapped);
    }

    [Fact]
    public void UnsupportedCountsAndCompetingOutputsAreRefused()
    {
        using var game = Table(2);
        var counted = new CountedTapManaDef(new QuantityDef.OpponentsAttackedThisTurn());
        var unstable = Assert.Throws<InvalidOperationException>(() =>
            Put(game, game.Alice, new TapManaDef(default, Counted: counted with { Amount = new QuantityDef.HandSize() })));
        Assert.Contains("stable during payment", unstable.Message);
        Assert.Throws<InvalidOperationException>(() =>
            Put(game, game.Alice, new TapManaDef(Seq.Of("{G}"), Counted: counted)));
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(20, false)]
    [InlineData(20, true)]
    public void StableCountsHaveTheSameSearchStatesAndPlansAsFixedOutput(int sources, bool twoAbilities)
    {
        ((bool Pays, bool Impossible, long States, string Plan) Result, string Position, long Bytes)
            Measure(bool counted)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(49));
            using var game = Table(4);
            var you = game.Alice;
            game.SetTurn(you);
            game.Services.TurnState.RecordAttackerDeclared(you.Id, default, game.Bob.Id);
            game.Services.TurnState.RecordAttackerDeclared(you.Id, default, game.Carol.Id);
            var frame = counted ? null : new TapManaDef(Seq.Of("{W}{W}", "{U}{U}", "{B}{B}", "{R}{R}", "{G}{G}"));
            for (var i = 0; i < 2; i++)
            {
                if (!twoAbilities)
                {
                    Put(game, you, frame);
                    continue;
                }
                var builder = CardDefinition.Artifact(FixtureName, "{0}")
                    .WithAbility(new TapManaDef(Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}")))
                    .WithAbility(frame ?? new TapManaDef(default, Counted: new(new QuantityDef.OpponentsAttackedThisTurn())));
                game.Place(you, DefinitionBuild.Build(builder.Build(), you));
            }
            for (var i = 2; i < sources; i++)
                ((Permanent)game.Place(you, i % 2 == 0 ? "Forest" : "Lotus Guardian")).ClearSummoningSickness();

            var resolver = new ManaPaymentResolver(null, game.Services.EventBus);
            var payable = ManaCost.Parse("{W}{W}{U}{U}{G}");
            var impossible = ManaCost.Parse(new string('U', sources + 6));
            (bool Pays, bool Impossible, long States, string Plan) Sample()
            {
                ManaPaymentResolver.ResetSearchStates();
                var pays = resolver.TryAutoSelectSources(you, payable, out var plan);
                var cannotPay = !resolver.TryAutoSelectSources(you, impossible, out _);
                return (pays, cannotPay, ManaPaymentResolver.SearchStatesTotal,
                    string.Join("|", plan.Steps?.Select(a => a.ManaGenerated.ToBraceString()) ?? []));
            }

            string Position() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            var opening = Position();
            var result = Sample();
            for (var i = 0; i < 8; i++) Sample();
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 24; i++) Sample();
            var allocated = (GC.GetAllocatedBytesForCurrentThread() - bytes) / 24;
            Assert.Equal(opening, Position());
            return (result, opening, allocated);
        }

        var fixedResult = Measure(counted: false);
        var countedResult = Measure(counted: true);
        Assert.Equal(fixedResult.Position, countedResult.Position);
        Assert.True(fixedResult.Result.Pays);
        Assert.True(fixedResult.Result.Impossible);
        Assert.Equal(fixedResult.Result, countedResult.Result);
        Assert.InRange(countedResult.Result.States, 0, 1024);
        output.WriteLine($"{sources} sources, two abilities: {twoAbilities}, {countedResult.Result.States} states. Fixed and counted: "
            + $"{fixedResult.Bytes} / {countedResult.Bytes} B per sample.");
    }

    private static bool CanPay(Player player, string symbols) =>
        Payment.IsPayable(TotalCost.OfMana(ManaCost.Parse(symbols), ManaSpendContext.None), PaymentContext.For(player));

    private sealed class GreenAndDoubled(Player player) : IReplacementEffect<ManaAddition>
    {
        public bool OneShot => false;
        public object Tag => this;
        public bool Applies(ManaAddition intent, IReadOnlyList<object> history) => intent.Player == player;
        public ManaAddition Replace(ManaAddition intent, IReadOnlyList<object> history) =>
            intent with { Mana = ManaCost.OfColor(ManaColor.Green, 2 * intent.Mana.TotalValue) };
    }

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: ["Swamp", "Swamp", "Swamp", "Swamp"]);
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private const string FixtureName = "Counted mana fixture";

    private static Permanent Put(TestGame game, Player owner, TapManaDef? frame = null) =>
        game.Place(owner, (Permanent)DefinitionBuild.Build(Fixture(frame), owner));

    private static CardDefinition Fixture(TapManaDef? frame = null) =>
        CardDefinition.Artifact(FixtureName, "{0}")
            .WithAbility(frame ?? new TapManaDef(default, Counted: new(new QuantityDef.OpponentsAttackedThisTurn())))
            .Build();

    private static void QueueAttacks(TestGame game, Player you, int count)
    {
        var defenders = game.Players.Where(p => p != you).Take(count);
        var attacks = defenders.Select(p =>
        {
            var attacker = (Permanent)game.Place(you, "Grizzly Bears");
            attacker.ClearSummoningSickness();
            return new AttackerDeclaration(attacker, p);
        });
        game.Script(you).QueueAttackers(new CombatPlan([.. attacks]));
    }
}
