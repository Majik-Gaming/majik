using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BecomesUntappedInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static int Tokens(Player player) => player.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken);

    // CR 502.4, 503.1a, 603.3b: six untaps and two Orbs are twelve abilities, each controller orders their own together with
    // the upkeep's, and Wake Thrasher counts its own untap.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UntapStepAbilitiesWaitForTheUpkeepAndAreOrderedWithItsOwn(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        Put(game, you, "Mesmeric Orb");
        Put(game, game.Bob, "Mesmeric Orb");
        Put(game, you, "Phyrexian Arena");
        var thrasher = (Creature)Put(game, you, "Wake Thrasher");
        Permanent[] tapped = [thrasher, .. Enumerable.Range(0, 5).Select(_ => Put(game, you, "Forest"))];
        foreach (var seat in game.Players) Library(game, seat, 40);
        using (game.Game.EnterScope())
            foreach (var permanent in tapped) Assert.True(Fx.Tap(permanent, you));
        string[] ordered = [];
        game.Script(you).QueueTriggerOrder(mine =>
        {
            ordered = [.. mine.Select(ability => ((ICard)ability.Source!).Name)];
            return mine;
        });
        var power = 0;
        game.Script(you).QueuePriorityAt(StepStateType.Draw, _ =>
        {
            power = thrasher.Power;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(6, ordered.Count(name => name == "Mesmeric Orb"));
        Assert.Equal(6, ordered.Count(name => name == "Wake Thrasher"));
        Assert.Single(ordered, name => name == "Phyrexian Arena");
        Assert.Equal(7, power);
        Assert.Equal(12, you.Zones.Graveyard.CardsView.Count);
        Assert.All(game.Players.Where(seat => seat != you), seat => Assert.Empty(seat.Zones.Graveyard.CardsView));
    }

    // CR 608.2h: the controller the permanent has, or had as it left.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheOrbMillsTheLastControllerOfAStolenOrDepartedPermanent(bool stolen, bool left)
    {
        using var game = Seats(4);
        Put(game, game.Alice, "Mesmeric Orb");
        var bear = Put(game, game.Bob, "Grizzly Bears");
        foreach (var seat in game.Players) Library(game, seat, 5);
        if (stolen)
            using (game.Game.EnterScope()) bear.ChangeController(game.Carol);

        TapThenUntap(game, game.Alice, bear);
        if (left) game.Leave(bear, ZoneType.Graveyard);
        await game.ResolveAsync();

        var miller = stolen ? game.Carol : game.Bob;
        Assert.All(game.Players, seat => Assert.Equal(seat == miller ? 4 : 5, seat.Zones.Library.CardsView.Count));
    }

    // CR 603.2e, 502.1, 502.3: a permanent that enters, phases in or stays tapped through the untap step is no event.
    [Fact]
    public async Task AnEntryAPhasingInAndAPermanentThatDoesNotUntapAreNoEvent()
    {
        using var game = Seats(2);
        var you = game.Alice;
        Put(game, you, "Mesmeric Orb");
        foreach (var seat in game.Players) Library(game, seat, 20);
        var held = Put(game, you, "Grizzly Bears");
        var aura = Put(game, game.Bob, "Claustrophobia");
        var phased = Put(game, you, "Oreskos Sun Guide");
        using (game.Game.EnterScope())
        {
            Assert.True(Fx.Tap(held, you));
            aura.AttachTo(held);
        }

        game.AddMana(you, "{1}{U}");
        var ripple = game.Place(you, "Reality Ripple", ZoneType.Hand);
        Assert.True(await game.CastAsync(you, ripple, phased));
        await game.ResolveAsync();
        Assert.False(phased.IsPresentOnBattlefield);
        game.Enter(you, "Grizzly Bears");

        await game.RunTurnAsync(you);

        Assert.True(phased.IsPresentOnBattlefield);
        Assert.True(held.IsTapped);
        Assert.Equal(20, you.LifeTotal);
        Assert.Same(ripple, Assert.Single(you.Zones.Graveyard.CardsView));
    }

    // CR 508.1f, 603.2e: an attack taps, and a spell untaps in the same combat.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AttackersTriggerAsTheyTapAndAsASpellUntapsThem(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players.Last();
        var guide = Put(game, you, "Oreskos Sun Guide");
        var leopard = Put(game, you, "Rescue Leopard");
        foreach (var seat in game.Players) Library(game, seat, 20);
        for (var i = 0; i < 4; i++) Put(game, you, "Forest");
        game.Place(you, "Island", ZoneType.Hand);
        var vitalize = game.Place(you, "Vitalize", ZoneType.Hand);
        game.Script(you).QueueAttackers(new CombatPlan([new(guide, foe), new(leopard, foe)]));
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueFromHand(hand => hand.First(card => card.Name == "Island"));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ => new PriorityAction.CastSpell(vitalize, []));

        await game.RunTurnAsync(you);

        Assert.Equal(22, you.LifeTotal);
        Assert.Equal(14, foe.LifeTotal);
        Assert.Single(you.Zones.Graveyard.CardsView, card => card.Name == "Island");
        // The turn's draw and the Leopard's.
        Assert.Equal(18, you.Zones.Library.CardsView.Count);
    }

    // CR 603.3a: the player who controlled the source as it triggered keeps the ability.
    [Fact]
    public async Task ASourceStolenAfterItsUntapStillServesItsFormerController()
    {
        using var game = Seats(4);
        var you = game.Alice;
        var seer = Put(game, you, "Pain Seer");
        foreach (var seat in game.Players) game.Place(seat, "Grizzly Bears", ZoneType.Library);

        TapThenUntap(game, you, seer);
        using (game.Game.EnterScope()) seer.ChangeController(game.Carol);
        await game.ResolveAsync();

        Assert.Equal(18, you.LifeTotal);
        Assert.Single(you.Zones.Hand.CardsView);
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Empty(game.Carol.Zones.Hand.CardsView);
    }

    // CR 608.2b, 608.2c, 704.5d, 903.9a: a token and a commander are exiled before they go elsewhere, so the Gold comes. A
    // target that left, or that left and came back as another object (CR 400.7), is not exiled by it.
    [Theory]
    [InlineData("token", true)]
    [InlineData("commander", true)]
    [InlineData("gone", false)]
    [InlineData("back", false)]
    public async Task MacarsGoldFollowsTheExileOfWhatItAimedAt(string aimedAt, bool gold)
    {
        TestSeat Seat() => new(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(Seat(), Seat(), Seat(), format: GameFormat.Commander);
        var (you, foe) = (game.Alice, game.Bob);
        var macar = Put(game, you, "King Macar, the Gold-Cursed");
        Permanent aim;
        if (aimedAt == "token")
        {
            var schoolmaster = Put(game, foe, "Stonybrook Schoolmaster");
            game.Script(foe).QueueYesNo(true);
            using (game.Game.EnterScope()) Assert.True(Fx.Tap(schoolmaster, you));
            await game.ResolveAsync();
            aim = foe.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.IsToken);
        }
        else if (aimedAt == "commander")
        {
            aim = (Permanent)game.CommandersOf(foe)[0];
            game.MoveOntoBattlefield(foe, aim);
            game.Script(foe).QueueYesNo(true);
        }
        else aim = Put(game, foe, "Grizzly Bears");

        game.Script(you).QueueTargets([aim]);
        game.Script(you).QueueYesNo(true);
        TapThenUntap(game, you, macar);
        if (!gold)
            game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.Leave(aim, ZoneType.Graveyard);
                if (aimedAt == "back") game.MoveOntoBattlefield(foe, aim);
                return PriorityAction.Pass;
            });
        await game.ResolveAsync();

        Assert.Equal(gold ? 1 : 0, Named(you, "Gold Token"));
        Assert.Equal(aimedAt == "back", foe.Zones.Battlefield.CardsView.Contains(aim));
        if (aimedAt == "commander") Assert.Equal(ZoneType.Command, aim.Zone);
    }

    // CR 608.2c, 614.6: an exile that is replaced by another move did not happen, so nothing follows.
    [Fact]
    public async Task MacarMakesNoGoldWhenTheExileIsReplaced()
    {
        using var game = Seats(2);
        var you = game.Alice;
        var macar = Put(game, you, "King Macar, the Gold-Cursed");
        var bear = Put(game, game.Bob, "Grizzly Bears");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, bear) && intent.ToZone == ZoneType.Exile,
            (intent, _) => intent with { ToZone = ZoneType.Hand }));
        game.Script(you).QueueTargets([bear]);
        game.Script(you).QueueYesNo(true);

        TapThenUntap(game, you, macar);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, bear.Zone);
        Assert.Equal(0, Named(you, "Gold Token"));
    }

    // CR 118.3, 702.35a: an empty hand has nothing to pay, and a card discarded with madness was discarded.
    [Theory]
    [InlineData(null, 3)]
    [InlineData("Fiery Temper", 2)]
    public async Task OnlyADiscardDrawsAndMadnessIsOne(string? inHand, int library)
    {
        using var game = Seats(2);
        var you = game.Alice;
        var leopard = Put(game, you, "Rescue Leopard");
        Library(game, you, 3);
        if (inHand is not null)
        {
            game.Place(you, inHand, ZoneType.Hand);
            game.Script(you).QueueYesNo(true);
            game.Script(you).QueueYesNo(false);
        }

        using (game.Game.EnterScope()) Assert.True(Fx.Tap(leopard, game.Bob));
        await game.ResolveAsync();

        Assert.Equal(library, you.Zones.Library.CardsView.Count);
        Assert.Equal(3 - library, you.Zones.Hand.CardsView.Count);
    }

    // CR 118.12, 503.1a: each offer of the untap step is paid in the upkeep, from the lands that untapped with it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryOfferOfTheUntapStepIsPaidInTheUpkeep(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        foreach (var name in new[] { "God-Favored General", "Key to the City", "Satyr Nyx-Smith", "Aerie Worshippers", "Forlorn Pseudamma" })
            Put(game, you, name);
        for (var i = 0; i < 9; i++)
            foreach (var land in new[] { "Plains", "Mountain", "Island", "Swamp" }) Put(game, you, land);
        foreach (var seat in game.Players) Library(game, seat, 20);
        using (game.Game.EnterScope())
            foreach (var permanent in you.Zones.Battlefield.CardsView.OfType<Permanent>().ToList()) Assert.True(Fx.Tap(permanent, you));
        for (var i = 0; i < 5; i++) game.Script(you).QueueYesNo(true);

        await game.RunTurnAsync(you);

        Assert.Equal((2, 1, 1, 1), (Named(you, "Soldier Token"), Named(you, "Elemental Token"), Named(you, "Bird Token"), Named(you, "Zombie Token")));
        Assert.Equal(18, you.Zones.Library.CardsView.Count);
    }

    // CR 702.122a, 107.5, 603.3b: a tap that pays a price is a tap, and the ability waits until the price is paid.
    [Theory]
    [InlineData("Opposition")]
    [InlineData("Smuggler's Copter")]
    [InlineData("Springleaf Drum")]
    public async Task ATapThatPaysAPriceTriggersOnce(string payee)
    {
        using var game = Seats(4);
        var you = game.Alice;
        var schoolmaster = Put(game, you, "Stonybrook Schoolmaster");
        var source = Put(game, you, payee);
        game.Script(you).QueueYesNo(true);
        if (payee == "Springleaf Drum")
        {
            game.AddMana(you, "{G}");
            game.Script(you).QueueMana(PaymentAnswer.Proposed);
            Assert.True(await game.CastAsync(you, game.Place(you, "Grizzly Bears", ZoneType.Hand)));
        }
        else
        {
            object[] targets = payee == "Opposition" ? [game.Place(game.Bob, "Forest")] : [];
            Assert.True(await game.ActivateAsync(you, source.Abilities.OfType<IActivatedAbility>().Single(), targets));
        }

        await game.ResolveAsync();

        Assert.True(schoolmaster.IsTapped);
        Assert.Equal(1, Tokens(you));
    }
}
