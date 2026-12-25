using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>An intervening "if" about the status of the ability's own source (CR 603.4), asked again as the ability
/// resolves: of the object that triggered while it is there, of its last known information once it has left (CR 113.7a,
/// 608.2h), never of the object the card is now (CR 400.7).</summary>
public sealed class SourceTappedConditionInAGameTests
{
    public enum Journey { Stayed, Untapped, Died, UntappedThenDied, ReturnedUntapped, ReturnedTapped, TakenTapped, TakenUntapped }

    /// <summary>Whether the source "was tapped": as it is, or as it last was.</summary>
    private static bool WasTapped(Journey journey) =>
        journey is Journey.Stayed or Journey.Died or Journey.ReturnedUntapped or Journey.ReturnedTapped or Journey.TakenTapped;

    public static TheoryData<int, Journey> Journeys
    {
        get
        {
            var data = new TheoryData<int, Journey>();
            foreach (var seats in new[] { 2, 4 })
            foreach (var journey in Enum.GetValues<Journey>())
                data.Add(seats, journey);
            return data;
        }
    }

    private static TestGame Table(int seats, bool playersGame) => new(alice: new(Deck: ["Island", "Island", "Island"]),
        bob: new(Deck: ["Island", "Island"]), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null,
        playersGame: playersGame);

    private static async Task Cast(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, spell, targets), name);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
    }

    private static async Task StackTriggers(TestGame game) =>
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(
            game.Alice, game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context()));

    private static async Task<TriggeredAbility> BeginWithTheTriggerWaiting(TestGame game, StepStateType step)
    {
        game.SetTurn(game.Alice, step);
        game.Services.Triggers.EvaluateTriggers(new StepStartedEvent(step, game.Alice));
        await StackTriggers(game);
        return Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
    }

    private static async Task Respond(TestGame game, Permanent source, Journey journey, string removal = "Murder")
    {
        var original = source.Ref;
        if (journey == Journey.Untapped) source.Untap();
        if (journey == Journey.UntappedThenDied) source.Untap();
        if (journey is Journey.Died or Journey.UntappedThenDied)
        {
            await Cast(game, game.Bob, removal, "4BB", source);
            Assert.Equal(ZoneType.Graveyard, source.Zone);
        }
        if (journey is Journey.ReturnedUntapped or Journey.ReturnedTapped)
        {
            await Cast(game, game.Alice, "Cloudshift", "W", source);
            Assert.NotEqual(original, source.Ref);
            if (journey == Journey.ReturnedTapped) source.Tap();
        }
        if (journey is Journey.TakenTapped or Journey.TakenUntapped)
        {
            await TakeControl(game, source);
            Assert.Same(game.Bob, source.Controller);
            if (journey == Journey.TakenTapped) source.Tap();
        }
    }

    // Act of Treason's own bound spell, put on the stack over the waiting trigger (a sorcery is not castable then). It
    // untaps what it takes, so the tapped journey taps it again.
    private static async Task TakeControl(TestGame game, Permanent source)
    {
        var treason = game.Place(game.Bob, "Act of Treason", ZoneType.Hand);
        var context = game.Context(game.Bob);
        var definition = context.SpellDefinitions!(treason, game.Bob)!;
        IReadOnlyList<IReadOnlyList<object>> targets = [[source]];
        var effects = definition.EffectFactory(new ChosenSpellParams(
            null, null, targets, PaymentPlan.Empty, AllPlayers: game.Players, Caster: game.Bob));
        var spell = game.PushSpell(game.Bob, treason, effects.ToArray());
        spell.AnnouncedTargets = targets;
        spell.RetargetRequests = definition.TargetRequests;
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
    }

    private static void AcceptOnce(TestGame game) => game.Script(game.Alice).QueueYesNo(true);

    private static (TestGame Game, Permanent Loner) Loner(int seats)
    {
        var game = Table(seats, playersGame: true);
        var loner = (Permanent)game.Place(game.Alice, "Cynical Loner");
        loner.Tap();
        return (game, loner);
    }

    private static int Searched(Player player) =>
        player.Zones.Graveyard.GetCards().Count(c => c.Name == "Island");

    [Theory]
    [MemberData(nameof(Journeys))]
    public async Task CynicalLonerSearchesIfItWasTapped(int seats, Journey journey)
    {
        var (game, loner) = Loner(seats);
        using var _ = game;
        var original = loner.Ref;
        var trigger = await BeginWithTheTriggerWaiting(game, StepStateType.PostCombatMain);
        Assert.Equal(original, trigger.SourceObject);
        await Respond(game, loner, journey);
        AcceptOnce(game);
        await game.ResolveAsync();

        Assert.Equal(WasTapped(journey) ? 1 : 0, Searched(game.Alice));
        Assert.Equal(WasTapped(journey) ? 2 : 3, game.Alice.Zones.Library.GetCards().Count());
    }

    // CR 400.7, 603.4: untapped as it left, so the tapped object the card is now does not answer for it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALonerThatLeftUntappedGivesNoSearchThoughItIsBackAndTapped(int seats)
    {
        var (game, loner) = Loner(seats);
        using var _ = game;
        await BeginWithTheTriggerWaiting(game, StepStateType.PostCombatMain);
        loner.Untap();
        await Cast(game, game.Alice, "Cloudshift", "W", loner);
        loner.Tap();
        AcceptOnce(game);
        await game.ResolveAsync();
        Assert.Equal(0, Searched(game.Alice));
    }

    // The same condition on the other cards that print it. They are refused until their lines are proved.
    [Theory]
    [MemberData(nameof(Journeys))]
    public async Task KonaPutsAPermanentIfItWasTapped(int seats, Journey journey)
    {
        using var game = Table(seats, playersGame: false);
        var kona = (Permanent)game.Place(game.Alice, "Kona, Rescue Beastie");
        kona.Tap();
        var held = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        await BeginWithTheTriggerWaiting(game, StepStateType.PostCombatMain);
        await Respond(game, kona, journey);
        AcceptOnce(game);
        await game.ResolveAsync();
        Assert.Equal(WasTapped(journey) ? ZoneType.Battlefield : ZoneType.Hand, held.Zone);
    }

    [Theory]
    [InlineData(2, Journey.Stayed)]
    [InlineData(2, Journey.Untapped)]
    [InlineData(2, Journey.Died)]
    [InlineData(2, Journey.UntappedThenDied)]
    [InlineData(4, Journey.Stayed)]
    [InlineData(4, Journey.Untapped)]
    [InlineData(4, Journey.Died)]
    [InlineData(4, Journey.UntappedThenDied)]
    public async Task HowlingMineDrawsIfItWasUntapped(int seats, Journey journey)
    {
        using var game = Table(seats, playersGame: false);
        var mine = (Permanent)game.Place(game.Alice, "Howling Mine");
        await BeginWithTheTriggerWaiting(game, StepStateType.Draw);
        // The journeys are written for a tapped source; here the "if" wants it untapped.
        if (journey is Journey.Untapped or Journey.UntappedThenDied) mine.Tap();
        if (journey is Journey.Died or Journey.UntappedThenDied)
            await Cast(game, game.Bob, "Naturalize", "1G", mine);
        await game.ResolveAsync();
        var drawn = journey is Journey.Stayed or Journey.Died;
        Assert.Equal(drawn ? 1 : 0, game.Alice.Zones.Hand.GetCards().Count());
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task GenesisChamberMakesAMyrIfItWasUntapped(int seats, bool tappedInResponse, bool destroyed)
    {
        using var game = Table(seats, playersGame: false);
        var chamber = (Permanent)game.Place(game.Alice, "Genesis Chamber");
        game.Enter(game.Alice, "Grizzly Bears");
        await StackTriggers(game);
        Assert.Single(game.Services.Stack.GetAll());
        if (tappedInResponse) chamber.Tap();
        if (destroyed) await Cast(game, game.Bob, "Naturalize", "1G", chamber);
        await game.ResolveAsync();
        Assert.Equal(tappedInResponse ? 0 : 1,
            game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name.StartsWith("Myr", StringComparison.Ordinal)));
    }

    // CR 400.7, 702.30a: the returned permanent is a new object; the old firing neither asks for it nor sacrifices it,
    // and it owes echo at the next upkeep.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheOldEchoFiringLeavesTheReturnedPermanentAlone(int seats)
    {
        using var game = Table(seats, playersGame: false);
        var marshal = (Permanent)game.Place(game.Alice, "Mogg War Marshal");
        await BeginWithTheTriggerWaiting(game, StepStateType.Upkeep);
        await Cast(game, game.Alice, "Cloudshift", "W", marshal);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, marshal.Zone);

        await BeginWithTheTriggerWaiting(game, StepStateType.Upkeep);
        game.Script(game.Alice).QueueYesNo(false);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, marshal.Zone);
    }
}
