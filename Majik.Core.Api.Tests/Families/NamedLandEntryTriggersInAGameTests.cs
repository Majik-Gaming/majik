using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class NamedLandEntryTriggersInAGameTests
{
    [Theory]
    [InlineData(2, 6, false)]
    [InlineData(2, 7, false)]
    [InlineData(4, 7, false)]
    [InlineData(4, 7, true)]
    public async Task Emeria_ChecksItsControllersPlainsAtUpkeepAndResolution(int seats, int plains, bool loseAPlain)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, "Emeria, the Sky Ruin");
        game.Place(game.Bob, "Plains");
        var controlled = Enumerable.Range(0, plains).Select(_ => game.Place(game.Alice, "Temple Garden")).ToArray();
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        game.Place(game.Alice, "Shock", ZoneType.Graveyard);
        game.Script(game.Alice).QueueTargets([own]);
        game.Script(game.Alice).QueueYesNo(true);
        if (loseAPlain)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                Assert.IsAssignableFrom<TriggeredAbility>(game.Services.Stack.Top);
                game.Leave(controlled[0], ZoneType.Exile);
                return PriorityAction.Pass;
            });

        await game.BeginStepAsync(StepStateType.Upkeep);

        if (plains == 7)
            Assert.Same(own, Assert.Single(Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates));
        else Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(plains == 7 && !loseAPlain ? ZoneType.Battlefield : ZoneType.Graveyard, own.Zone);
    }

    [Theory]
    [InlineData(2, 2, false)]
    [InlineData(2, 3, false)]
    [InlineData(4, 3, true)]
    public async Task IdyllicGrange_UsesThreeOtherPlainsAndChecksTheTargetAgain(int seats, int plains, bool leaves)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Bob, "Plains");
        for (var i = 0; i < plains; i++) game.Place(game.Alice, "Temple Garden");
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueTargets([creature]);

        var land = (Permanent)game.Enter(game.Alice, "Idyllic Grange");
        Assert.Equal(plains < 3, land.IsTapped);
        if (plains >= 3)
        {
            using var scope = game.Game.EnterScope();
            Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context()));
            Assert.Same(creature, Assert.Single(Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates));
            if (leaves) game.Leave(creature, ZoneType.Exile);
        }
        await game.ResolveAsync();

        Assert.Equal(plains >= 3 && !leaves ? 1 : 0, creature.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    [InlineData(4, 2)]
    [InlineData(4, 3)]
    public async Task DwarvenMine_CreatesARedDwarfOnlyIfItEntersUntapped(int seats, int mountains)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Bob, "Mountain");
        for (var i = 0; i < mountains; i++) game.Place(game.Alice, "Stomping Ground");

        var mine = (Permanent)game.Enter(game.Alice, "Dwarven Mine");
        Assert.Equal(mountains < 3, mine.IsTapped);
        Assert.Single(mine.Abilities.OfType<ManaAbility>());
        Assert.Equal(mountains < 3 ? 0 : 1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        var dwarves = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Where(card => card.IsToken);
        if (mountains < 3)
        {
            Assert.Empty(dwarves);
            return;
        }
        var dwarf = Assert.Single(dwarves);
        Assert.Equal((1, 1), (dwarf.Power, dwarf.Toughness));
        Assert.True(dwarf.HasSubtype(CardSubtype.Dwarf));
        Assert.Equal(Majik.Core.ValueObjects.ManaColor.Red, Assert.Single(dwarf.GetEffectiveColors()));
    }

    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(2, 3, true)]
    [InlineData(4, 2, true)]
    [InlineData(4, 3, true)]
    [InlineData(4, 3, false)]
    public async Task WitchsCottage_OffersOnlyACreatureCardFromItsControllersGraveyard(int seats, int swamps, bool take)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Bob, "Swamp");
        for (var i = 0; i < swamps; i++) game.Place(game.Alice, "Watery Grave");
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var other = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, "Shock", ZoneType.Graveyard);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.Script(game.Alice).QueueTargets([own]);
        game.Script(game.Alice).QueueYesNo(take);

        var cottage = (Permanent)game.Enter(game.Alice, "Witch's Cottage");
        Assert.Equal(swamps < 3, cottage.IsTapped);
        Assert.Single(cottage.Abilities.OfType<ManaAbility>());
        var trigger = Assert.Single(cottage.Abilities.OfType<TriggeredAbility>());
        var request = Assert.Single(trigger.TargetRequests);
        Assert.Same(own, Assert.Single(request.CandidatesIn(game.Context(game.Alice))));
        Assert.Equal(swamps < 3 ? 0 : 1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        if (swamps >= 3 && take) Assert.Same(own, game.Alice.Zones.Library.GetCards().First());
        else Assert.Equal(ZoneType.Graveyard, own.Zone);
        Assert.Equal(ZoneType.Graveyard, other.Zone);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task FieldOfTheDead_CountsDifferentNamesAtEntryAndResolution(int seats, bool loseAName)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var field = (Permanent)game.Enter(game.Alice, "Field of the Dead");
        Assert.True(field.IsTapped);
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Grizzly Bears");
        var forest = game.Place(game.Alice, "Forest");

        var duplicate = game.Enter(game.Alice, "Forest");
        game.Enter(game.Bob, "Wastes");
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        game.Enter(game.Alice, "Wastes");
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        game.Enter(game.Bob, "Darksteel Citadel");
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        if (loseAName)
        {
            game.Leave(forest, ZoneType.Exile);
            game.Leave(duplicate, ZoneType.Exile);
        }
        await game.ResolveAsync();
        Assert.Single(field.Abilities.OfType<ManaAbility>());
        Assert.Equal(loseAName ? 0 : 1, game.Alice.Zones.Battlefield.GetCards()
            .Count(card => card is Creature { IsToken: true, Name: "Zombie Token" }));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FieldOfTheDead_SeesItsOwnEntryEvenIfItHasLostTheLandType(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        foreach (var land in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes", "Darksteel Citadel" })
            game.Place(game.Alice, land);

        var field = (Permanent)game.Place(game.Alice, "Field of the Dead", ZoneType.Hand);
        var source = (Permanent)game.Place(game.Bob, "Sol Ring");
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Named("Field of the Dead")),
                new LayerPart.Type(TypeChange.Remove(types: [CardType.Land]))),
            Layer.Type, source));
        game.MoveOntoBattlefield(game.Alice, field);
        Assert.False(CurrentCharacteristics.HasType(field, CardType.Land));
        await game.ResolveAsync();

        Assert.Single(game.Alice.Zones.Battlefield.GetCards(), card => card is Permanent { IsToken: true, Name: "Zombie Token" });
    }
}
