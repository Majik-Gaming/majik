using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// "Doesn't untap during its controller's / your next untap step" (CR 502.3, 611.2b) as the shared instruction of a spell, a
/// trigger, an activation and a mana ability, at two and four seats: whose step counts after a change of control, a new object
/// (CR 400.7), two effects on one object, a copy of the spell and of the land, and a fork of the game.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class NextUntapStepFromAbilitiesInAGameTests
{
    private static TestGame Table(int seats)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Island", 20)]);
        var game = new TestGame(alice: Seat(), bob: Seat(), carol: seats == 4 ? Seat() : null, dave: seats == 4 ? Seat() : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static Permanent Put(TestGame game, Player player, string name, bool tapped = false)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        if (tapped)
        {
            using var scope = game.Game.EnterScope();
            Fx.Tap(permanent, player);
        }
        return permanent;
    }

    private static void GiveControl(TestGame game, Permanent permanent, Player to)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(ControlEffects.Gain(permanent, to));
        Assert.Same(to, permanent.Controller);
    }

    private static async Task Cast(TestGame game, string name, string mana, params Permanent[] targets)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueTargets([.. targets]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
    }

    private static ManaAbility Colored(Permanent land, string mana) =>
        land.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated.ToBraceString() == mana);

    private static Task TapFor(TestGame game, Player player, Permanent land, string mana) =>
        game.ActAsync(player, new PriorityAction.ActivateManaAbility(land, Colored(land, mana)));

    // "Its controller's": the step of whoever controls it then, for a spell and for an activation, with or without the tap.
    [Theory]
    [InlineData(2, "Crippling Chill")]
    [InlineData(4, "Crippling Chill")]
    [InlineData(2, "Barl's Cage")]
    [InlineData(4, "Barl's Cage")]
    public async Task Rule502_3_ItsControllersStepFollowsAChangeOfControl(int seats, string card)
    {
        using var game = Table(seats);
        var bears = Put(game, game.Bob, "Grizzly Bears", tapped: card == "Barl's Cage");
        if (card == "Barl's Cage")
        {
            var cage = Put(game, game.Alice, card);
            game.AddMana(game.Alice, "3");
            Assert.True(await game.ActivateAsync(game.Alice, cage.Abilities.OfType<IActivatedAbility>().Single(), bears));
        }
        else await Cast(game, card, "2U", bears);
        await game.ResolveAsync();
        Assert.True(bears.IsTapped);
        GiveControl(game, bears, game.Alice);

        await game.RunTurnAsync(game.Bob, 2);
        Assert.True(bears.IsTapped);
        await game.RunTurnAsync(game.Alice, 1 + seats);
        Assert.True(bears.IsTapped, "its new controller's next untap step");
        await game.RunTurnAsync(game.Alice, 1 + 2 * seats);
        Assert.False(bears.IsTapped);
    }

    // CR 118.12, 502.3, 701.26a: the same payment buys the tap and the missed untap.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task QuietContemplationTapsAndHoldsOnlyWhenPaid(int seats, bool pay)
    {
        using var game = Table(seats);
        Put(game, game.Alice, "Quiet Contemplation");
        var island = Put(game, game.Alice, "Island");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Mox Amber", ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, spell));
        game.Script(game.Alice).QueueTargets([bears]);
        game.Script(game.Alice).QueueYesNo(pay);
        await game.ResolveAsync();
        Assert.Equal(pay, island.IsTapped);
        Assert.Equal(pay, bears.IsTapped);
        if (!pay) bears.Tap();
        await game.RunTurnAsync(game.Bob, 2);
        Assert.Equal(pay, bears.IsTapped);
        await game.RunTurnAsync(game.Bob, 2 + seats);
        Assert.False(bears.IsTapped);
    }

    // CR 109.5: "your next untap step" is the step of the player who activated it, whoever controls the land then.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule109_5_ALandGivenAwayUntapsInItsNewControllersStep(int seats)
    {
        using var game = Table(seats);
        var marsh = Put(game, game.Alice, "Cinder Marsh");
        await TapFor(game, game.Alice, marsh, "{B}");
        GiveControl(game, marsh, game.Bob);

        await game.RunTurnAsync(game.Bob, 2);

        Assert.False(marsh.IsTapped);
    }

    // CR 502.3: the restriction does not stop an untap by an effect, and waits for the step however the land was tapped.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule502_3_ALandUntappedByAnEffectIsHeldWhenItIsTappedAgain_AndTwoUsesEndTogether(int seats)
    {
        foreach (var second in new[] { "{C}", "{R}" })
        {
            using var game = Table(seats);
            var marsh = Put(game, game.Alice, "Cinder Marsh");
            await TapFor(game, game.Alice, marsh, "{B}");
            using (game.Game.EnterScope()) Fx.Untap(marsh);
            Assert.False(marsh.IsTapped);
            await TapFor(game, game.Alice, marsh, second);
            Assert.True(marsh.IsTapped);

            await game.RunTurnAsync(game.Alice, 1 + seats);
            Assert.True(marsh.IsTapped);
            await game.RunTurnAsync(game.Alice, 1 + 2 * seats);
            Assert.False(marsh.IsTapped, "both name the same step");
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule502_3_TwoSpellsOnOneCreatureEndInTheSameStep(int seats)
    {
        using var game = Table(seats);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        await Cast(game, "Take into Custody", "U", bears);
        await game.ResolveAsync();
        await Cast(game, "Take into Custody", "U", bears);
        await game.ResolveAsync();

        await game.RunTurnAsync(game.Bob, 2);
        Assert.True(bears.IsTapped);
        await game.RunTurnAsync(game.Bob, 2 + seats);
        Assert.False(bears.IsTapped);
    }

    // CR 400.7, 608.2b: blinked in response, the creature the trigger or the spell named is gone.
    [Theory]
    [InlineData(2, "Frost Trickster")]
    [InlineData(4, "Frost Trickster")]
    [InlineData(2, "Frost Breath")]
    [InlineData(4, "Frost Breath")]
    public async Task Rule400_7_ATargetBlinkedInResponseIsNeitherTappedNorHeld(int seats, string card)
    {
        using var game = Table(seats);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var other = Put(game, game.Bob, "Hill Giant");
        game.Place(game.Bob, "Plains");
        var shift = game.Place(game.Bob, "Cloudshift", ZoneType.Hand);
        game.Script(game.Bob).QueuePriority(new PriorityAction.CastSpell(shift, []));
        game.Script(game.Bob).QueueTargets([bears]);
        if (card == "Frost Breath") await Cast(game, card, "2U", bears, other);
        else
        {
            game.Script(game.Alice).QueueTargets([bears]);
            await game.EnterAsync(game.Alice, card);
        }
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, shift.Zone);
        using var scope = game.Game.EnterScope();
        Assert.Equal((ZoneType.Battlefield, false), (bears.Zone, bears.IsTapped));
        Assert.False(UntapStepRestrictions.ShouldSkipUntap(bears, game.Bob));
        // The target that is still there is held (CR 608.2b).
        var both = card == "Frost Breath";
        Assert.Equal((both, both), (other.IsTapped, UntapStepRestrictions.ShouldSkipUntap(other, game.Bob)));
    }

    // CR 400.7: "it" is the creature that attacked, not the card that came back.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule400_7_ApesBlinkedWithTheirTriggerOnTheStackAreNotHeld(int seats)
    {
        foreach (var blinks in new[] { true, false })
        {
            using var game = Table(seats);
            var apes = Put(game, game.Alice, "Apes of Rath");
            var shift = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
            game.Place(game.Alice, "Plains");
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(apes, game.Bob)]));
            // Turn 1 has no draw. The only priority taken is the one with the trigger waiting.
            if (blinks)
            {
                game.Script(game.Alice).OtherTargets = _ => [apes];
                game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.AttackersDeclaredEvent>(_ =>
                    game.Script(game.Alice).QueuePriority(new PriorityAction.CastSpell(shift, [])));
            }

            await game.RunTurnAsync(game.Alice, 1);

            Assert.Equal(blinks ? ZoneType.Graveyard : ZoneType.Hand, shift.Zone);
            using var scope = game.Game.EnterScope();
            Assert.Equal((!blinks, !blinks), (apes.IsTapped, UntapStepRestrictions.ShouldSkipUntap(apes, game.Alice)));
        }
    }

    // CR 502.3: "doesn't untap" of an untapped creature taps nothing, and holds it if it is tapped before that step.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule502_3_AnUntappedCreatureIsHeldOnlyIfItIsTappedBeforeTheStep(int seats)
    {
        foreach (var tapsLater in new[] { true, false })
        {
            using var game = Table(seats);
            var bears = Put(game, game.Bob, "Grizzly Bears");
            game.Script(game.Alice).QueueTargets([bears]);
            var cascade = (Permanent)await game.EnterAsync(game.Alice, "Skyline Cascade");
            await game.ResolveAsync();
            Assert.True(cascade.IsTapped);
            Assert.False(bears.IsTapped);
            if (tapsLater)
                using (game.Game.EnterScope()) Fx.Tap(bears, game.Bob);

            await game.RunTurnAsync(game.Bob, 2);

            Assert.Equal(tapsLater, bears.IsTapped);
        }
    }

    // CR 707.10, 707.2: a copy of the spell holds its own target, and a copy of the land has the ability for its controller.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule707_ACopyOfTheSpellHoldsItsNewTarget(int seats)
    {
        using var game = Table(seats);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var giant = Put(game, game.Players[^1], "Hill Giant");
        await Cast(game, "Take into Custody", "U", bears);
        var twin = game.Place(game.Alice, "Twincast", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        game.Script(game.Alice).QueueTargets([game.Services.Stack.GetAll().Single()]);
        game.Script(game.Alice).OtherTargets = _ => [giant];
        game.Script(game.Alice).QueueYesNo(true);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(twin, [])));
        await game.ResolveAsync();

        Assert.Equal((true, true), (bears.IsTapped, giant.IsTapped));
        for (var turn = 2; turn <= seats; turn++) await game.RunTurnAsync(game.Players[turn - 1], turn);
        Assert.Equal((true, true), (bears.IsTapped, giant.IsTapped));
        for (var turn = 1; turn <= seats; turn++) await game.RunTurnAsync(game.Players[turn - 1], turn + seats);
        Assert.Equal((false, false), (bears.IsTapped, giant.IsTapped));
    }

    // The bots look ahead in a fork: what was made before it and what is made in it hold the same permanents there, and
    // nothing done in the fork reaches the game.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkHoldsWhatTheGameHolds_AndItsOwn(int seats)
    {
        using var game = Table(seats);
        var held = Put(game, game.Alice, "Cinder Marsh");
        var free = Put(game, game.Alice, "Mogg Hollows");
        await TapFor(game, game.Alice, held, "{B}");

        var fork = SandboxGame.From(game.Players, new GameRandom(502), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            var (first, second) = ((Permanent)fork.State.CardMap[held.InstanceId], (Permanent)fork.State.CardMap[free.InstanceId]);
            Colored(second, "{G}").Activate();
            Assert.True(second.IsTapped);
            await fork.Driver.RunTurnAsync(alice, 1 + seats);
            Assert.Equal((true, true), (first.IsTapped, second.IsTapped));
            await fork.Driver.RunTurnAsync(alice, 1 + 2 * seats);
            Assert.Equal((false, false), (first.IsTapped, second.IsTapped));
        }

        Assert.False(free.IsTapped);
        await TapFor(game, game.Alice, free, "{C}");
        await game.RunTurnAsync(game.Alice, 1 + seats);
        Assert.Equal((true, false), (held.IsTapped, free.IsTapped));
    }

    // CR 605.3: paid by auto-pay, the colourless mana and the basic lands are taken before a held land.
    [Theory]
    [InlineData("Swamp|Cinder Marsh|Island", false)]
    [InlineData("Cinder Marsh|Island|Swamp", false)]
    [InlineData("Cinder Marsh|Swamp", false)]
    [InlineData("Cinder Marsh|Island", true)]
    public async Task Rule605_3_AutoPayHoldsALandOnlyWhenNothingElsePaysTheColor(string lands, bool heldAfter)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Walking Corpse"], Battlefield: lands.Split('|')), new Seat());
        var corpse = table.In(table.Alice, ZoneType.Hand, "Walking Corpse");
        await table.RunAsync(table.InMain(() => LiveTable.Cast(corpse), () => null));

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Battlefield, corpse.Zone);
        using var scope = table.Facade.Game.EnterScope();
        var marsh = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Cinder Marsh");
        Assert.Equal(heldAfter, UntapStepRestrictions.ShouldSkipUntap(marsh, table.Alice));
    }
}
