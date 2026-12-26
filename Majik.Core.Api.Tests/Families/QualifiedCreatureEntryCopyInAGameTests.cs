using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(QualifiedCreatureEntryCopyFamily.FamilyName)]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class QualifiedCreatureEntryCopyInAGameTests
{
    private const string Frostkite = "Deceptive Frostkite";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static TheoryData<string> Cards() => FamilyRegistry.Reader<QualifiedCreatureEntryCopyFamily>().Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task CopiesAControlledCreatureAtTheThresholdWithBothPrintedExceptions(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            var extra = seats == 4 ? new TestSeat() : null;
            using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
            var caster = game.Players[^1];
            game.SetTurn(caster);

            var eligible = ScenarioKit.Steal(game, game.Alice, caster, "Grizzly Bears");
            eligible.Counters.Add(CounterType.PlusOnePlusOne, 2);
            eligible.Tap();
            var tooSmall = (Permanent)game.Place(caster, "Hill Giant");
            var opponent = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            opponent.Counters.Add(CounterType.PlusOnePlusOne, 3);
            eligible.GetEffectivePower().Should().Be(4);
            tooSmall.GetEffectivePower().Should().Be(3);
            opponent.GetEffectivePower().Should().Be(5);
            var asks = 0;
            game.Script(caster).QueueFromPile(offered =>
            {
                asks++;
                offered.Should().Equal(eligible);
                return eligible;
            });

            var copy = (Permanent)await ScenarioKit.Cast(game, caster, name, "UU");
            await game.ResolveAsync();

            asks.Should().Be(1);
            copy.Controller.Should().BeSameAs(caster);
            copy.Zone.Should().Be(ZoneType.Battlefield);
            CopiedBear(copy);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntersAsPrintedIfThereIsNoCandidateOrTheControllerDeclines(bool hasCandidate)
    {
        using var game = new TestGame();
        var donor = (Permanent)game.Place(game.Alice, "Hill Giant");
        if (hasCandidate) donor.Counters.Add(CounterType.PlusOnePlusOne);
        var asks = 0;
        game.Script(game.Alice).QueueFromPile(offered =>
        {
            asks++;
            offered.Should().Equal(donor);
            return null;
        });

        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, Frostkite, "UU");
        await game.ResolveAsync();

        asks.Should().Be(hasCandidate ? 1 : 0);
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.GetEffectiveName().Should().Be(Frostkite);
        source.GetEffectivePower().Should().Be(1);
        source.GetEffectiveToughness().Should().Be(1);
        CurrentCharacteristics.Subtypes(source).Should().Equal(CardSubtype.Dragon);
        source.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    [Fact]
    public async Task CanCopyAnAnimatedLandAndTakesOnlyItsCopiableTypesAndTheLegalException()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Mutavault");
        // Counters alone add no power to the unanimated land.
        land.Counters.Add(CounterType.PlusOnePlusOne, 2);
        game.AddMana(game.Alice, "1");
        var animate = land.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        (await game.ActivateAsync(game.Alice, animate)).Should().BeTrue();
        await game.ResolveAsync();
        land.GetEffectivePower().Should().Be(4);
        CurrentCharacteristics.HasType(land, CardType.Creature).Should().BeTrue();
        game.Script(game.Alice).QueueFromPile(land);

        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, Frostkite, "UU");
        await game.ResolveAsync();

        copy.Zone.Should().Be(ZoneType.Battlefield);
        copy.GetEffectiveName().Should().Be("Mutavault");
        CurrentCharacteristics.HasType(copy, CardType.Land).Should().BeTrue();
        CurrentCharacteristics.HasType(copy, CardType.Creature).Should().BeFalse();
        CurrentCharacteristics.Subtypes(copy).Should().NotContain(CardSubtype.Dragon);
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Fact]
    public async Task CopyingAPrintedFrostkiteOffersItsQualifiedChoiceAndCarriesTheExceptionsForward()
    {
        using var game = new TestGame();
        var printed = (Permanent)await game.EnterAsync(game.Alice, Frostkite);
        printed.GetEffectiveName().Should().Be(Frostkite);
        var donor = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        donor.Counters.Add(CounterType.PlusOnePlusOne, 2);
        game.Script(game.Alice).QueueFromPile(printed);
        var qualifiedAsks = 0;
        game.Script(game.Alice).QueueFromPile(offered =>
        {
            qualifiedAsks++;
            offered.Should().Equal(donor);
            return donor;
        });

        var clone = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        await game.ResolveAsync();

        qualifiedAsks.Should().Be(1);
        clone.Zone.Should().Be(ZoneType.Battlefield);
        CopiedBear(clone);

        game.Script(game.Alice).QueueFromPile(clone);
        var second = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Clone", "3U");
        await game.ResolveAsync();
        second.Zone.Should().Be(ZoneType.Battlefield);
        CopiedBear(second);
    }

    [Fact]
    public async Task AnEntryCopyInAStackedForkUsesItsOwnCandidateAndLeavesTheLiveSpellAlone()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var donor = (Permanent)game.Place(caster, "Grizzly Bears");
        donor.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var card = await ScenarioKit.Cast(game, caster, Frostkite, "UU");
        game.Script(caster).QueueFromPile(_ => null);

        var agents = new Dictionary<Player, ScriptedAgent>();
        var fork = SandboxGame.From(game.Players, new GameRandom(1),
            seat => agents[seat] = new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            var seat = fork.State.PlayerFor(caster);
            var forkedDonor = fork.State.CardMap[donor.InstanceId];
            var forkedCard = (Permanent)fork.State.CardMap[card.InstanceId];
            var asks = 0;
            fork.Driver.SetPosition(seat, 1, StepStateType.PreCombatMain);
            agents[seat].QueueFromPile(offered =>
            {
                asks++;
                offered.Should().Equal(forkedDonor);
                return forkedDonor;
            });

            await fork.Driver.PriorityRoundAsync();

            asks.Should().Be(1);
            forkedCard.Zone.Should().Be(ZoneType.Battlefield);
            CopiedBear(forkedCard);
            card.Zone.Should().Be(ZoneType.Stack);
        }

        await game.ResolveAsync();
        var live = (Permanent)card;
        live.Zone.Should().Be(ZoneType.Battlefield);
        live.GetEffectiveName().Should().Be(Frostkite);
        live.GetEffectivePower().Should().Be(1);
    }

    private static void CopiedBear(Permanent copy)
    {
        copy.GetEffectiveName().Should().Be("Grizzly Bears");
        copy.GetEffectivePower().Should().Be(2);
        copy.GetEffectiveToughness().Should().Be(2);
        copy.IsTapped.Should().BeFalse();
        copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        CurrentCharacteristics.Subtypes(copy).Should().BeEquivalentTo([CardSubtype.Bear, CardSubtype.Dragon]);
        copy.HasEffectiveKeyword("Flying").Should().BeTrue();
    }
}
