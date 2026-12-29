using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupHitJoinedInAGameTests
{
    private const string Janeway = "Captain Janeway, Endgame";
    private const string Tactics = "Invasion Tactics";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DrawAndCreateOncePerDamagedPlayer(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, Janeway);
        var first = Officer(game, "First officer");
        var second = Officer(game, "Second officer");
        var attacks = new List<AttackerDeclaration> { new(first, game.Bob), new(second, game.Bob) };
        if (seats == 4) attacks.Add(new(Officer(game, "Third officer"), game.Carol));
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attacks));

        await game.RunTurnAsync(game.Alice);

        var expected = seats == 4 ? 2 : 1;
        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(expected + 1, game.Alice.Zones.Hand.GetCards().Count());
        var tokens = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(expected, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal("Officer Token", token.Name);
            Assert.Equal(1, token.GetEffectivePower());
            Assert.Equal(1, token.GetEffectiveToughness());
            Assert.True(CurrentCharacteristics.HasSubtype(token, CardSubtype.Officer));
            Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(token));
        });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSourceCanPayItsOwnTapCost(int seats)
    {
        using var game = Seats(seats);
        var janeway = (Permanent)game.Place(game.Alice, Janeway);
        var foe = game.Players[^1];
        var blocker = (Permanent)game.Place(foe, "Grizzly Bears");
        Assert.True(BlockLegality.CanBlock(blocker, janeway, null));
        game.AddMana(game.Alice, "{2}");
        game.Script(game.Alice).QueueChoice(_ => [janeway]);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(janeway.Abilities.OfType<ActivatedAbility>())));
        Assert.True(janeway.IsTapped);
        await game.ResolveAsync();
        Assert.False(BlockLegality.CanBlock(blocker, janeway, null));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ANewCreatureCanPayButCannotUndoADeclaredBlock(int seats)
    {
        using var game = Seats(seats);
        var janeway = (Permanent)game.Place(game.Alice, Janeway);
        var tapper = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var foe = game.Players[^1];
        var blocker = (Permanent)game.Place(foe, "Grizzly Bears");
        var ability = Assert.Single(janeway.Abilities.OfType<ActivatedAbility>());
        janeway.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(janeway, foe)]));
        game.Script(foe).QueueBlockers(new BlockPlan([new(blocker, janeway)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(game.Alice, "{2}");
            game.Script(game.Alice).QueueChoice(_ => [tapper]);
            return new PriorityAction.ActivateAbility(ability, []);
        });
        var restrictionApplied = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            restrictionApplied = game.Services.Effects.HasRestriction(janeway, CombatRestriction.CannotBeBlocked);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(tapper.IsTapped);
        Assert.True(restrictionApplied);
        Assert.Equal(20, foe.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, blocker.Zone);
        Assert.Single(game.Alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASourceMarkerAndPredefinedTokenUseTheSameJoinedInstruction(int seats)
    {
        using var game = Seats(seats);
        var frame = TriggeredLineFamily.PrintedFrame("Sierra, Nuka's Biggest Fan", 1).Value;
        var source = (Permanent)game.Place(game.Alice,
            DefinitionBuild.Build(CardDefinition.Creature("Sierra", "", 2, 4).WithAbility(frame).Build(), game.Alice));
        var officer = Officer(game, "Raider");
        var foe = game.Players[^1];
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(officer, foe)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(1, source.Counters.Count(CounterType.Quest));
        Assert.Single(game.Alice.Zones.Battlefield.GetCards(), card => card is Permanent { IsToken: true, Name: "Food Token" });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task InvasionTacticsBoostsTheTeamThenDrawsOnlyForAllies(int seats)
    {
        using var game = Seats(seats);
        var first = Officer(game, "New ally", CardSubtype.Human);
        var second = Officer(game, "Second ally", CardSubtype.Ally);
        var other = Officer(game, "Unaligned officer");
        game.Services.Effects.Register(TypeEffects.AddSubtype(first, CardSubtype.Ally));
        await game.EnterAsync(game.Alice, Tactics);
        await game.ResolveAsync();
        Assert.All(new[] { first, second, other }, creature => Assert.Equal((4, 4),
            (creature.GetEffectivePower(), creature.GetEffectiveToughness())));
        var foe = game.Players[^1];
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, foe), new(second, game.Bob), new(other, foe)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(seats == 4 ? 16 : 8, game.Bob.LifeTotal);
        if (seats == 4) Assert.Equal(12, foe.LifeTotal);
        Assert.Equal(seats == 4 ? 3 : 2, game.Alice.Zones.Hand.GetCards().Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WellspringScriesAndStoresOilForItsPaidDraw(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var wellspring = (Permanent)game.Place(you, "Norn's Wellspring");
        var draw = Assert.Single(wellspring.Abilities.OfType<ActivatedAbility>());
        var library = you.Zones.Library.GetCards().ToArray();
        game.AddMana(you, "{1}");
        Assert.False(await game.ActivateAsync(you, draw));
        for (var i = 0; i < 2; i++)
        {
            var creature = Officer(game, $"Fixture creature {i}");
            game.Script(you).QueueScryDecision(new([library[i]], []));
            game.Leave(creature, ZoneType.Graveyard);
            await game.ResolveAsync();
            Assert.Equal(i + 1, wellspring.Counters.Count(CounterType.Oil));
            Assert.Same(library[i + 1], you.Zones.Library.GetCards().First());
        }

        Assert.True(await game.ActivateAsync(you, draw));
        await game.ResolveAsync();
        Assert.True(wellspring.IsTapped);
        Assert.Equal(0, wellspring.Counters.Count(CounterType.Oil));
        Assert.Same(library[2], Assert.Single(you.Zones.Hand.GetCards()));
    }

    private static TestGame Seats(int seats) =>
        new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
            carol: seats == 4 ? new(Deck: ScenarioKit.Library) : null, dave: seats == 4 ? new(Deck: ScenarioKit.Library) : null);

    private static Permanent Officer(TestGame game, string name, CardSubtype subtype = CardSubtype.Officer)
    {
        var definition = CardDefinition.Creature(name, "", 2, 2).WithSubtype(subtype).Build();
        var officer = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Battlefield);
        officer.ClearSummoningSickness();
        return officer;
    }
}
