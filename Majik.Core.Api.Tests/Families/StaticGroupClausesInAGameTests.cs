using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticGroupClausesInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AllSliverCreaturesGetEachBonusWhileTheyAreSlivers(int seats)
    {
        using var game = Open(seats);
        var first = (Permanent)game.Place(game.Alice, "Sinew Sliver");
        var second = (Permanent)game.Place(game.Bob, "Sinew Sliver");

        (first.GetEffectivePower(), first.GetEffectiveToughness()).Should().Be((3, 3));
        (second.GetEffectivePower(), second.GetEffectiveToughness()).Should().Be((3, 3));

        // CR 205.1a, 611.3a: the new type line changes who receives the boost.
        game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(second));
        (first.GetEffectivePower(), first.GetEffectiveToughness()).Should().Be((3, 3));
        (second.GetEffectivePower(), second.GetEffectiveToughness()).Should().Be((1, 1));

        game.Services.Effects.ExpireEndOfTurn();
        (second.GetEffectivePower(), second.GetEffectiveToughness()).Should().Be((3, 3));
        var identity = first.Ref;
        PhaseGroups.Apply([first], []);
        (second.GetEffectivePower(), second.GetEffectiveToughness()).Should().Be((2, 2));
        PhaseGroups.Apply([], [first]);
        first.Ref.Should().Be(identity);
        (second.GetEffectivePower(), second.GetEffectiveToughness()).Should().Be((3, 3));

        ScenarioKit.Leave(game, first);
        (second.GetEffectivePower(), second.GetEffectiveToughness()).Should().Be((2, 2));
        game.MoveOntoBattlefield(game.Alice, first);
        first.Ref.Should().NotBe(identity);
        (second.GetEffectivePower(), second.GetEffectiveToughness()).Should().Be((3, 3));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void OneCreatureInThreeArmsGetsOneBonusFromEachSource(int seats)
    {
        using var game = Open(seats);
        var first = (Permanent)game.Place(game.Alice, "Lovisa Coldeyes");
        var creature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        foreach (var subtype in new[] { CardSubtype.Barbarian, CardSubtype.Warrior, CardSubtype.Berserker })
            game.Services.Effects.Register(TypeEffects.AddSubtype(creature, subtype));
        creature.GetEffectivePower().Should().Be(4);
        creature.HasEffectiveKeyword("Haste").Should().BeTrue();

        var second = TokenFactory.CreateCopies(first, game.Bob, 1, game.Services.Zones).Single();
        creature.GetEffectivePower().Should().Be(6);
        game.Services.Effects.Register(AbilityEffects.LoseAll(first));
        creature.GetEffectivePower().Should().Be(4);
        ScenarioKit.Leave(game, second);
        creature.GetEffectivePower().Should().Be(2);
        creature.HasEffectiveKeyword("Haste").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void JetmirCrossesAllThreeThresholdsInBothDirections(int seats)
    {
        using var game = Open(seats);
        var jetmir = (Permanent)game.Place(game.Alice, "Jetmir, Nexus of Revels");
        var creatures = new List<Permanent>();
        using var scope = game.Game.EnterScope();
        for (var count = 1; count <= 9; count++)
        {
            Check(count);
            if (count < 9) creatures.Add((Permanent)game.Place(game.Alice, "Grizzly Bears"));
        }
        game.Services.Effects.Invalidate();
        var previousCounts = game.Services.Effects.SharedCountsTaken;
        Check(9);
        game.Services.Effects.SharedCountsTaken.Should().Be(previousCounts + 1, "all three thresholds count the same group");
        for (var count = 8; count >= 1; count--)
        {
            ScenarioKit.Leave(game, creatures[count - 1]);
            Check(count);
        }

        void Check(int count)
        {
            jetmir.GetEffectivePower().Should().Be(5 + count / 3);
            jetmir.HasEffectiveKeyword("Vigilance").Should().Be(count >= 3);
            jetmir.HasEffectiveKeyword("Trample").Should().Be(count >= 6);
            jetmir.HasEffectiveKeyword("Double strike").Should().Be(count >= 9);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void FlyingGrantedInLayerSixQualifiesOpposingCreaturesInLayerSeven(int seats)
    {
        using var game = Open(seats);
        var source = (Permanent)game.Place(game.Alice, "Smog Elemental");
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opponents = game.Players.Skip(1).Select(player => (Permanent)game.Place(player, "Grizzly Bears")).ToArray();
        foreach (var creature in opponents.Prepend(ally))
            game.Services.Effects.Register(AbilityEffects.AnimatedKeyword(creature, "Flying", untilEndOfTurn: true));

        ally.GetEffectivePower().Should().Be(2);
        foreach (var opponent in opponents) opponent.GetEffectivePower().Should().Be(1);
        game.Services.Effects.ExpireEndOfTurn();
        foreach (var opponent in opponents) opponent.GetEffectivePower().Should().Be(2);

        game.Services.Effects.Register(AbilityEffects.AnimatedKeyword(ally, "Flying", untilEndOfTurn: true));
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        ally.GetEffectivePower().Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void APlusOneCounterGrantsTrampleOnlyWhileTheRecipientQualifies(int seats)
    {
        using var game = Open(seats);
        var source = (Permanent)game.Place(game.Alice, "Crowned Ceratok");
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        mine.Counters.Add(CounterType.Charge);
        mine.HasEffectiveKeyword("Trample").Should().BeFalse();
        theirs.Counters.Add(CounterType.PlusOnePlusOne);
        theirs.HasEffectiveKeyword("Trample").Should().BeFalse();
        mine.Counters.Add(CounterType.PlusOnePlusOne);
        mine.HasEffectiveKeyword("Trample").Should().BeTrue();
        mine.Counters.Remove(CounterType.PlusOnePlusOne);
        mine.HasEffectiveKeyword("Trample").Should().BeFalse();
        mine.Counters.Add(CounterType.PlusOnePlusOne);
        ScenarioKit.Leave(game, source);
        mine.HasEffectiveKeyword("Trample").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AControlledLandCreatureAndTheAdvocateEachGetOneBonusAtSixLands(int seats)
    {
        using var game = Open(seats);
        var advocate = (Creature)game.Place(game.Alice, "Sylvan Advocate");
        advocate.Name.Should().Be("Sylvan Advocate");
        advocate.ManaCost.Should().Be("{1}{G}");
        advocate.Controller.Should().BeSameAs(game.Alice);
        advocate.Owner.Should().BeSameAs(game.Alice);
        advocate.HasSubtype(CardSubtype.Elf).Should().BeTrue();
        advocate.HasSubtype(CardSubtype.Druid).Should().BeTrue();
        advocate.HasSubtype(CardSubtype.Ally).Should().BeTrue();
        advocate.HasEffectiveKeyword("Vigilance").Should().BeTrue();

        var land = (Permanent)game.Place(game.Alice, "Dryad Arbor");
        var ordinary = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opposingLand = (Permanent)game.Place(game.Bob, "Dryad Arbor");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest");
        advocate.GetEffectivePower().Should().Be(2);
        advocate.GetEffectiveToughness().Should().Be(3);
        land.GetEffectivePower().Should().Be(1);

        var sixth = (Permanent)game.Place(game.Alice, "Forest");
        advocate.GetEffectivePower().Should().Be(4);
        advocate.GetEffectiveToughness().Should().Be(5);
        land.GetEffectivePower().Should().Be(3);
        opposingLand.GetEffectivePower().Should().Be(1);
        ordinary.GetEffectivePower().Should().Be(2);

        // Explicitly naming the source and also making it a land still changes it only once (CR 613.6).
        game.Services.Effects.Register(TypeEffects.AddType(advocate, CardType.Land));
        advocate.GetEffectivePower().Should().Be(4);
        ScenarioKit.Leave(game, sixth);
        ScenarioKit.Leave(game, land);
        advocate.GetEffectivePower().Should().Be(2);
    }

    [Theory]
    [InlineData("All Sliver creatures get +1/+1.")]
    [InlineData("Each other creature you control that's a Fungus or Saproling gets +1/+1.")]
    [InlineData("Other Treefolk and Forests you control have indestructible.")]
    [InlineData("Other Heroes you control have trample.")]
    [InlineData("Other outlaws you control have vigilance and haste.")]
    [InlineData("Creatures you control that are Zombies and/or tokens get +1/+1 and have flying.")]
    [InlineData("During turns other than yours, creatures you control get -0/-2.")]
    [InlineData("Threshold — White creatures get an additional +1/+1 as long as there are seven or more cards in your graveyard.")]
    [InlineData("Test Ability — Creatures with flying your opponents control get -1/-0.")]
    public void AGroupClausePrintsBackAndRejectsARider(string text)
    {
        var family = new StaticBonusFamily();
        var card = Row(text);
        var reading = family.Read(card, text);
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(text);
        family.Uncite(family.Cite(reading!), card).Should().Be(reading);
        var rider = Row(text[..^1] + " for each spell on the stack.");
        var line = PrintedLines.Of(rider).Single(printed => printed.Number == 1);
        DefinitionGenerator.ReadPermanentLine(rider, line).Should().BeNull();

        static CardEntity Row(string words) => new()
        {
            Name = "Renamed group fixture",
            TypeLine = "Creature — Bear",
            OracleText = words,
        };
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void BothSidesLoseTheLastSliverBonusInTheCombatForecast(int seats)
    {
        using var game = Open(seats);
        var lord = (Permanent)game.Place(game.Alice, "Sinew Sliver");
        var ally = (Permanent)game.Place(game.Alice, "Horned Sliver");
        var opponent = (Permanent)game.Place(game.Bob, "Horned Sliver");
        game.Place(game.Bob, "Youthful Knight");
        lord.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        using var scope = game.Game.EnterScope();

        var projection = StaticCombatPolicy.For(game.Alice)!.After([lord, ally]);
        projection.Damage(ally).Should().Be(3);
        projection.Damage(opponent).Should().Be(3);
        var after = projection.Without(new HashSet<Permanent> { lord });
        after.Damage(ally).Should().Be(2);
        after.Damage(opponent).Should().Be(2);
        ally.GetEffectivePower().Should().Be(3);
        opponent.GetEffectivePower().Should().Be(3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheBossLetsItsNewMercenariesTapOnlyAtSorcerySpeed(int seats)
    {
        using var game = Open(seats);
        game.SetTurn(game.Alice);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var boss = (Permanent)game.Enter(game.Alice, "Hellspur Posse Boss");
        await game.ResolveAsync();

        boss.HasEffectiveKeyword("Haste").Should().BeFalse();
        target.HasEffectiveKeyword("Haste").Should().BeFalse();
        var mercenaries = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.Name == "Mercenary Token").ToArray();
        mercenaries.Should().HaveCount(2).And.OnlyContain(token => token.HasEffectiveKeyword("Haste"));
        var ability = mercenaries[0].Abilities.OfType<ActivatedAbility>().Single();

        game.SetTurn(game.Alice, StepStateType.BeginningOfCombat);
        Offered().Should().BeFalse();
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        Offered().Should().BeTrue();
        (await game.ActivateAsync(game.Alice, ability, target)).Should().BeTrue();
        mercenaries[0].IsTapped.Should().BeTrue();
        ScenarioKit.Leave(game, boss);
        mercenaries[1].HasEffectiveKeyword("Haste").Should().BeFalse();
        await game.ResolveAsync();
        (target.GetEffectivePower(), target.GetEffectiveToughness()).Should().Be((3, 2));

        bool Offered() => PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects)
            .ActivatableAbilities.Any(item => item.AbilityId == ability.Id);
    }

    private static TestGame Open(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return seats == 4 ? new TestGame(seat, seat, seat, dave: seat) : new TestGame(seat, seat);
    }
}
