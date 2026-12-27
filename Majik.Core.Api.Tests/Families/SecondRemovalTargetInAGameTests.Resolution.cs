using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SecondRemovalTargetInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [SecondEffectCase]
    public async Task TheSecondChoiceFollowsTheFirstDepartureAndBothRingsTrigger(int seats, bool accept)
    {
        using var game = Table(seats);
        game.SetTurn(game.Bob);
        var heldFirst = game.Place(game.Alice, "Grizzly Bears");
        var heldSecond = game.Place(game.Alice, "Runeclaw Bear");
        var first = game.Place(game.Bob, "Oblivion Ring", ZoneType.Hand);
        var second = game.Place(game.Bob, "Oblivion Ring", ZoneType.Hand);
        foreach (var (ring, creature) in new[] { (first, heldFirst), (second, heldSecond) })
        {
            game.AddMana(game.Bob, "WCC");
            game.Script(game.Bob).QueueTargets([creature]);
            Assert.True(await game.CastAsync(game.Bob, ring));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Exile, creature.Zone);
        }

        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        var spell = PutDust(game);
        var moves = game.Record<CardMovedEvent>();
        var asked = 0;
        game.Script(game.Alice).OtherOptionalAnswer = () =>
        {
            asked++;
            Assert.Equal(ZoneType.Exile, first.Zone);
            Assert.Equal(ZoneType.Battlefield, second.Zone);
            Assert.Equal(ZoneType.Exile, heldFirst.Zone);
            Assert.Equal(ZoneType.Exile, heldSecond.Zone);
            return accept;
        };
        Assert.True(await game.CastAsync(game.Alice, spell, first, second));
        game.SetTurn(game.Bob, StepStateType.End);
        await game.ResolveAsync();

        Assert.Equal(1, asked);
        Assert.Equal(ZoneType.Battlefield, heldFirst.Zone);
        Assert.Equal(accept ? ZoneType.Battlefield : ZoneType.Exile, heldSecond.Zone);
        Assert.Equal(accept ? new Card[] { first, second } : [first],
            moves.Where(move => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Exile).Select(move => move.Card));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OneArtifactIsEnough(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var first = game.Place(game.Bob, "Bident of Thassa");
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueueTargets([]);
        Assert.True(await game.CastAsync(game.Alice, PutDust(game)));
        Assert.Single(Assert.IsType<Spell>(game.Services.Stack.Top).ChosenTargets);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, first.Zone);
    }

    [Theory]
    [InlineData("Hexproof", true, false)]
    [InlineData("Hexproof", false, true)]
    [InlineData("Protection from white", true, false)]
    [InlineData("Protection from white", false, true)]
    [InlineData("Hexproof", true, true)]
    public async Task TheOrdinaryRecheckHandlesEachSlotIndependently(string keyword, bool stopFirst, bool stopSecond)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var first = (Permanent)game.Place(game.Bob, "Ornithopter");
        var second = (Permanent)game.Place(game.Bob, "Ornithopter");
        Assert.True(await game.CastAsync(game.Alice, PutDust(game), first, second));

        if (keyword == "Protection from white")
        {
            var mother = (Permanent)game.Place(game.Bob, "Mother of Runes");
            mother.ClearSummoningSickness();
            Assert.True(await game.ActivateAsync(game.Bob, mother.Abilities.OfType<IActivatedAbility>().Single(),
                stopFirst ? first : second));
        }
        else
        {
            using var scope = game.Game.EnterScope();
            if (stopFirst) first.AddAbility(new KeywordAbility(keyword, first, game.Bob));
            if (stopSecond) second.AddAbility(new KeywordAbility(keyword, second, game.Bob));
        }

        var asked = 0;
        game.Script(game.Alice).OtherOptionalAnswer = () => { asked++; return true; };
        var countered = game.Record<SpellCounteredEvent>();
        await game.ResolveAsync();

        Assert.Equal(stopFirst && stopSecond ? 1 : 0, countered.Count);
        Assert.Equal(stopSecond ? 0 : 1, asked);
        Assert.Equal(stopFirst ? ZoneType.Battlefield : ZoneType.Exile, first.Zone);
        Assert.Equal(stopSecond ? ZoneType.Battlefield : ZoneType.Exile, second.Zone);
    }

    [Fact]
    public async Task ACopyCanChangeBothTargetsAndExilesOnlyItsFirst()
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var first = game.Place(game.Bob, "Bident of Thassa");
        var second = game.Place(game.Bob, "Mind Stone");
        var copyFirst = game.Place(game.Carol, "Ornithopter");
        var copySecond = game.Place(game.Carol, "Glorious Anthem");
        Assert.True(await game.CastAsync(game.Alice, PutDust(game), first, second));
        var onStack = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.False(onStack.TryRedirectTarget(0, second));
        Assert.False(onStack.TryRedirectTarget(1, first));

        var twin = game.Place(game.Alice, "Twincast", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        game.Script(game.Alice).QueueTargets([onStack]);
        game.Script(game.Alice).QueueTargets([copyFirst]);
        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.DoesNotContain(copyFirst, request.LegalCandidates);
            return [copySecond];
        };
        game.Script(game.Alice).QueueYesNo(true);
        Assert.True(await game.CastAsync(game.Alice, twin));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, copyFirst.Zone);
        Assert.Equal(ZoneType.Battlefield, copySecond.Zone);
        Assert.Equal(ZoneType.Exile, first.Zone);
        Assert.Equal(ZoneType.Exile, second.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily("line.spell-instruction", Scenario.Replacement, Partition = "second-removal-target")]
    public async Task RelicCrushDestroysBothWhileRestInPeaceStillApplies(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Bob, StepStateType.End);
        var rest = game.Place(game.Bob, "Rest in Peace");
        var stone = game.Place(game.Bob, "Mind Stone");
        var spell = game.Place(game.Alice, Crush, ZoneType.Hand);
        game.AddMana(game.Alice, "GCCCC");
        Assert.True(await game.CastAsync(game.Alice, spell, rest, stone));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, rest.Zone);
        Assert.Equal(ZoneType.Exile, stone.Zone);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public async Task EitherBotTakesOnlyUsefulTargets(bool clientBot, bool main, bool twoOpposing)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice, main ? StepStateType.PreCombatMain : StepStateType.End);
        var first = game.Place(game.Bob, "Bident of Thassa");
        var second = game.Place(twoOpposing ? game.Carol : game.Alice, "Mind Stone");
        var own = game.Place(game.Alice, "Glorious Anthem");
        for (var i = 0; i < 97; i++) game.Place(game.Alice, "Ornithopter");
        game.SetAgent(game.Alice, clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        Assert.True(await game.CastAsync(game.Alice, PutDust(game)));
        Assert.Equal(main && twoOpposing ? 2 : 1, Assert.IsType<Spell>(game.Services.Stack.Top).ChosenTargets.Count);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, first.Zone);
        Assert.Equal(main && twoOpposing ? ZoneType.Exile : ZoneType.Battlefield, second.Zone);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
    }

    private static Card PutDust(TestGame game)
    {
        var card = game.Place(game.Alice, Dust, ZoneType.Hand);
        game.AddMana(game.Alice, "WWCC");
        return card;
    }
}
