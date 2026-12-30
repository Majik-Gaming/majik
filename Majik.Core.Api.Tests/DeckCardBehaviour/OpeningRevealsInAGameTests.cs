using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class OpeningRevealsInAGameTests
{
    private const string Tangle = "Chancellor of the Tangle";
    private const string Forge = "Chancellor of the Forge";
    private const string Devourer = "Devourer of Destiny";

    // CR 103.6b. Two copies of the same Chancellor are independent yes/no questions.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyTheAcceptedChancellorRevealsAndAddsMana(int seats)
    {
        var hand = new Seat(Hand: [Tangle, Tangle, "Forest"]);
        var t = seats == 2 ? LiveTable.Create(new Seat(), hand)
            : LiveTable.Create(new Seat(), hand, new Seat(), new Seat());
        t.KeepOpeningHands = true;
        var asked = 0;
        var reveals = new List<CardRevealedEvent>();
        t.Facade.EventBus.Subscribe<CardRevealedEvent>(reveals.Add);
        t.Observe = prompt =>
        {
            if (prompt.YesNoView is not { } question) return;
            Assert.Equal(t.Bob.Id, prompt.PlayerId);
            Assert.Equal(Tangle, question.SourceCardName);
            t.YesNoAnswer = ++asked == 2;
        };
        // CR 500.2, 605.1b, 605.5a. This mana comes from a step trigger and must wait for priority.
        var stacked = false;
        var green = 0;
        await t.RunAsync(_ => null, _ =>
        {
            if (t.IsMain && t.StackCount == 1 && t.Bob.ManaPool.Green == 0) stacked = true;
            if (t.IsMain) green = Math.Max(green, t.Bob.ManaPool.Green);
            return null;
        }, firstPlayerSlot: 1);

        Assert.Empty(t.Problems);
        Assert.Equal(2, asked);
        Assert.Equal(Tangle, Assert.Single(reveals).Card.Name);
        Assert.True(stacked);
        Assert.Equal(1, green);
    }

    // CR 603.3b. The order in which cards were revealed does not fix the order of their triggers.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheRevealerCanOrderSimultaneousUpkeepTriggers(bool tokenFirst)
    {
        var t = LiveTable.Create(new Seat(Hand: [Devourer, Forge]), new Seat());
        t.KeepOpeningHands = true;
        var ordered = false;
        t.OrderAnswer = p =>
        {
            Assert.Equal(t.Alice.Id, p.PlayerId);
            ordered = true;
            return new OrderTriggersCommand(p.TriggerOptions!
                .OrderBy(o => (o.SourceName == Forge) == tokenFirst ? 1 : 0)
                .Select(o => o.TriggerId).ToList());
        };
        int? creaturesAtLook = null;
        t.LibraryPickAnswer = p =>
        {
            creaturesAtLook = t.Alice.Zones.Battlefield.Count;
            return new ChooseLibraryPickCommand(null);
        };

        await t.RunAsync(_ => null);

        Assert.Empty(t.Problems);
        Assert.True(ordered);
        Assert.Equal(tokenFirst ? 1 : 0, creaturesAtLook);
        Assert.Single(t.Alice.Zones.Battlefield.GetCards());
        Assert.Equal(4, t.Alice.Zones.Exile.Count);
    }

    // CR 603.7b, 400.7. After the reveal a different object may occupy the same card.
    [Theory]
    [InlineData(Devourer, StepStateType.Upkeep)]
    [InlineData(Forge, StepStateType.Upkeep)]
    [InlineData(Tangle, StepStateType.PostCombatMain)]
    public async Task ACopyRemembersTheRevealWhenTheSourceHasMoved(string name, StepStateType step)
    {
        var t = LiveTable.Create(new Seat(Hand: [name]), new Seat(Hand: ["Leyline of Sanctity"]));
        t.KeepOpeningHands = true;
        var card = t.In(t.Alice, ZoneType.Hand, name);
        Core.Simulation.SandboxGame? fork = null;
        t.Observe = p =>
        {
            if (p.YesNoView?.SourceCardName != "Leyline of Sanctity") return;
            fork = PutCountersCostInAGameTests.Fork(t.Facade.Game);
        };
        await t.RunAsync(_ => null, maxTurns: 0);
        Assert.Empty(t.Problems);
        Assert.NotNull(fork);
        Assert.Empty(fork.State.OccurrenceIssues);
        var you = fork.Game.Players[0];
        var source = fork.State.CardMap[card.InstanceId];
        Assert.NotSame(card, source);
        Assert.Equal(ZoneType.Hand, card.Zone);
        var viewer = fork.Game.Players[1];
        Assert.True(HandReveals.IsVisibleTo(source, viewer));
        using var scope = fork.Driver.Open();
        Assert.False(HandReveals.IsVisibleTo(source, viewer));
        fork.Game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Graveyard, you);
        fork.Driver.SetPosition(you, 1, StepStateType.Untap);
        fork.Driver.BeginStep(step);
        await fork.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Hand, card.Zone);
        if (name == Devourer) Assert.InRange(you.Zones.Exile.Count, 3, 4);
        if (name == Forge) Assert.Single(you.Zones.Battlefield.GetCards());
        if (name == Tangle) Assert.Equal(1, you.ManaPool.Green);
        fork.Driver.BeginStep(step);
        Assert.Empty(fork.Game.Services.Triggers.WaitingOrDelayed);
    }

    // CR 800.4a, 800.4f. Leaving interrupts the current question. Nobody answers for a departed
    // player, and a surviving player can finish without waiting for the old prompt to be answered.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ADepartureRetiresTheOpenQuestion(bool ordering, bool chooserLeaves)
    {
        const string leyline = "Leyline of Sanctity";
        LiveTable Start()
        {
            var table = LiveTable.Create(new Seat(Hand: [Forge]),
                new Seat(Hand: ordering ? [leyline, Devourer] : [leyline]), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        var t = Start();
        var revealer = t.Alice;
        var chooser = t.Bob;
        var revealed = t.In(revealer, ZoneType.Hand, Forge);
        var leaver = chooserLeaves ? chooser : revealer;
        var asks = 0;
        Task? departure = null;
        t.CancelPrompt = p =>
        {
            if (ordering ? p.ChoiceView?.Kind != "Order" : p.YesNoView?.SourceCardName != leyline) return false;
            Assert.Equal(chooser.Id, p.PlayerId);
            if (++asks == 1)
            {
                Assert.True(HandReveals.IsVisibleTo(revealed, chooser));
                departure = t.Facade.ConcedeAsync(leaver.Id);
                return true;
            }
            Assert.False(HandReveals.IsVisibleTo(revealed, chooser));
            return false;
        };

        await t.RunAsync(_ => null);

        Assert.Empty(t.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(leaver.HasLost);
        Assert.Equal(chooserLeaves ? 1 : 2, asks);
        Assert.Equal(chooserLeaves ? 1 : 0, revealer.Zones.Battlefield.Count);
        Assert.Equal(chooserLeaves ? 0 : 1, chooser.Zones.Battlefield.Count);
        Assert.Empty(t.Facade.Game.Services.Triggers.WaitingOrDelayed);

        using var replay = await GameFacade.FromSnapshot(t.Facade.SaveSnapshot(), () => Start().Facade)
            .WaitAsync(HangGuard.Bound);
        Assert.Equal(revealer.HasLost, replay.Alice.HasLost);
        Assert.Equal(chooser.HasLost, replay.Bob.HasLost);
        Assert.Equal(chooser.Zones.Exile.Count, replay.Bob.Zones.Exile.Count);
    }
}
