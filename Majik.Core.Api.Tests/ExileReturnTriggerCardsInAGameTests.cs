using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Every card the exile-and-return trigger row made playable, each printed line of it, at two and four seats. What must
/// happen is written out here from the printed card, apart from the engine's readers.
/// </summary>
[OwnCardRows("each whole card's result is written by hand here, from its printed text")]
public sealed class ExileReturnTriggerCardsInAGameTests
{
    private static TestGame Seats(int seats)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        return seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name, ZoneType.Battlefield);
        card.ClearSummoningSickness();
        return card;
    }

    // Casts a permanent for its whole mana cost and resolves it and what it triggers.
    private static async Task<Permanent> Cast(TestGame game, string name, string mana, params object[] targets)
    {
        var alice = game.Alice;
        var card = (Permanent)game.Place(alice, name, ZoneType.Hand);
        game.AddMana(alice, mana);
        foreach (var target in targets) game.Script(alice).QueueTargets(target is object[] none ? none : [target]);
        (await game.CastAsync(alice, card)).Should().BeTrue($"{name} is cast for its mana cost");
        alice.ManaPool.IsEmpty.Should().BeTrue("the whole mana cost is paid");
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
        return card;
    }

    private static async Task ToTheEndStep(TestGame game)
    {
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
    }

    private static void IsBack(Permanent card, ObjectRef before, Player controller)
    {
        card.Zone.Should().Be(ZoneType.Battlefield);
        card.Ref.Should().NotBe(before, "it is a new object (CR 400.7)");
        card.Controller.Should().BeSameAs(controller);
        card.IsTapped.Should().BeFalse();
        card.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    private static IEnumerable<ICard> LastOffered(TestGame game) =>
        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Cast<ICard>();

    private static bool Flies(Permanent card) => CombatAbilities.HasFlying((Creature)card);

    private static void Counter(TestGame game, Permanent card)
    {
        using var scope = game.Game.EnterScope();
        CountersService.Add(card, CounterType.PlusOnePlusOne, 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChiefKyle(int seats)
    {
        using var game = Seats(seats);
        var kyle = Put(game, game.Alice, "Chief Kyle, Transporter Tech");
        var bear = Put(game, game.Alice, "Grizzly Bears");
        var theirs = Put(game, game.Bob, "Hill Giant");
        Counter(game, bear);
        var before = bear.Ref;

        game.Script(game.Alice).QueueTargets([bear]);
        game.Enter(game.Alice, "Plains");
        await game.ResolveAsync();

        LastOffered(game).Should().BeEquivalentTo([bear], "another creature you control");
        bear.Zone.Should().Be(ZoneType.Exile);
        await ToTheEndStep(game);
        IsBack(bear, before, game.Alice);
        (kyle.Ref, theirs.Zone).Should().Be((kyle.Ref, ZoneType.Battlefield));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChiefKyle_AnOpponentsLandIsNoLandfall(int seats)
    {
        using var game = Seats(seats);
        Put(game, game.Alice, "Chief Kyle, Transporter Tech");
        var bear = Put(game, game.Alice, "Grizzly Bears");
        var before = bear.Ref;

        game.Enter(game.Bob, "Plains");
        await game.ResolveAsync();

        bear.Ref.Should().Be(before);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Skybind(int seats)
    {
        using var game = Seats(seats);
        var theirs = Put(game, game.Players[^1], "Hill Giant");
        Counter(game, theirs);
        var before = theirs.Ref;

        await Cast(game, "Skybind", "3WW", theirs);
        LastOffered(game).Should().BeEquivalentTo([theirs], "a nonenchantment permanent, and Skybind is one");
        theirs.Zone.Should().Be(ZoneType.Exile);
        await ToTheEndStep(game);
        IsBack(theirs, before, game.Players[^1]);

        var stone = Put(game, game.Alice, "Mind Stone");
        before = stone.Ref;
        game.Script(game.Alice).QueueTargets([stone]);
        game.Enter(game.Alice, "Glorious Anthem");
        await game.ResolveAsync();
        stone.Zone.Should().Be(ZoneType.Exile, "another enchantment you control entered");
        await ToTheEndStep(game);
        IsBack(stone, before, game.Alice);

        before = stone.Ref;
        game.Enter(game.Bob, "Glorious Anthem");
        await game.ResolveAsync();
        stone.Ref.Should().Be(before, "an opponent's enchantment is not watched");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GhostOfIllyria(int seats)
    {
        using var game = Seats(seats);
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        var stone = Put(game, game.Alice, "Mind Stone");
        Put(game, game.Alice, "Forest");
        Put(game, game.Bob, "Grizzly Bears");
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        var before = visionary.Ref;

        var ghost = await Cast(game, "Ghost of Illyria", "3W", visionary);

        Flies(ghost).Should().BeTrue();
        LastOffered(game).Should().BeEquivalentTo([visionary, stone], "another nonland permanent you control");
        visionary.Zone.Should().Be(ZoneType.Exile);
        await ToTheEndStep(game);
        IsBack(visionary, before, game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 1, "its enters ability triggered again");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GlimmerpointStag(int seats)
    {
        using var game = Seats(seats);
        var theirs = Put(game, game.Players[^1], "Glorious Anthem");
        var before = theirs.Ref;

        var stag = await Cast(game, "Glimmerpoint Stag", "2WW", theirs);

        ((Creature)stag).HasSummoningSickness.Should().BeTrue();
        CombatAbilities.HasVigilance((Creature)stag).Should().BeTrue();
        LastOffered(game).Should().NotContain(stag);
        theirs.Zone.Should().Be(ZoneType.Exile);
        await ToTheEndStep(game);
        IsBack(theirs, before, game.Players[^1]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GuardianOfGhirapur(int seats)
    {
        using var game = Seats(seats);
        var stone = Put(game, game.Alice, "Mind Stone");
        var bear = Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Alice, "Glorious Anthem");
        Put(game, game.Bob, "Mind Stone");
        var before = stone.Ref;

        var angel = await Cast(game, "Guardian of Ghirapur", "2W", stone);

        Flies(angel).Should().BeTrue();
        LastOffered(game).Should().BeEquivalentTo([stone, bear], "another creature or artifact you control");
        await ToTheEndStep(game);
        IsBack(stone, before, game.Alice);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IcewindStalwart(int seats)
    {
        using var game = Seats(seats);
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        Put(game, game.Alice, "Goblin Piker"); // a Goblin Warrior
        Put(game, game.Bob, "Grizzly Bears");
        Counter(game, visionary);
        var before = visionary.Ref;
        var hand = game.Alice.Zones.Hand.CardsView.Count;

        await Cast(game, "Icewind Stalwart", "3W", visionary);

        LastOffered(game).Should().BeEquivalentTo([visionary], "a non-Warrior creature you control");
        IsBack(visionary, before, game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SkyskipperDuo(int seats)
    {
        using var game = Seats(seats);
        var bear = Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Alice, "Mind Stone");
        var before = bear.Ref;

        var duo = await Cast(game, "Skyskipper Duo", "4U", bear);

        Flies(duo).Should().BeTrue();
        LastOffered(game).Should().BeEquivalentTo([bear]);
        await ToTheEndStep(game);
        IsBack(bear, before, game.Alice);

        // "Up to one": a second Duo takes none.
        before = bear.Ref;
        game.SetTurn(game.Alice, turn: 3);
        await Cast(game, "Skyskipper Duo", "4U", new object[] { Array.Empty<object>() });
        bear.Ref.Should().Be(before);
    }

    // Flash, crew 1 and flying beside the trigger.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ShieldFlyingCar(int seats)
    {
        using var game = Seats(seats);
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        var before = visionary.Ref;
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers, turn: 2);

        var car = await Cast(game, "S.H.I.E.L.D. Flying Car", "2U", visionary);

        visionary.Zone.Should().Be(ZoneType.Exile, "it was cast with flash on another player's turn");
        await ToTheEndStep(game);
        IsBack(visionary, before, game.Alice);

        game.SetTurn(game.Alice, turn: 3);
        var crew = car.Abilities.OfType<IActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, crew)).Should().BeTrue();
        await game.ResolveAsync();
        visionary.IsTapped.Should().BeTrue("tapping it is the crew cost");
        car.Should().BeAssignableTo<Permanent>();
        game.Services.Effects.EffectiveTypes(car).Should().Contain(CardType.Creature);
        game.Services.Effects.EffectiveKeywords(car).Should().Contain("Flying");
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task WispweaverAngel(int seats, bool accepts)
    {
        using var game = Seats(seats);
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        Put(game, game.Bob, "Grizzly Bears");
        var before = visionary.Ref;
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        game.Script(game.Alice).QueueYesNo(accepts);

        var angel = await Cast(game, "Wispweaver Angel", "4WW", visionary);

        Flies(angel).Should().BeTrue();
        LastOffered(game).Should().BeEquivalentTo([visionary]);
        if (accepts) IsBack(visionary, before, game.Alice);
        else visionary.Ref.Should().Be(before);
        game.Alice.Zones.Hand.CardsView.Count.Should().Be(hand + (accepts ? 1 : 0));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task FelidarGuardian(int seats, bool accepts)
    {
        using var game = Seats(seats);
        var land = Put(game, game.Alice, "Forest");
        Put(game, game.Bob, "Mind Stone");
        land.Tap();
        var before = land.Ref;
        game.Script(game.Alice).QueueYesNo(accepts);

        var cat = await Cast(game, "Felidar Guardian", "3W", land);

        ((Creature)cat).HasSummoningSickness.Should().BeTrue("it has no flash and no haste");
        LastOffered(game).Should().BeEquivalentTo([land], "another permanent you control");
        if (accepts) IsBack(land, before, game.Alice);
        else
        {
            land.Ref.Should().Be(before);
            land.IsTapped.Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Flickerwisp(int seats)
    {
        using var game = Seats(seats);
        // One of each permanent type, and a creature you control that its opponent owns (CR 108.3, 110.2a).
        var theirs = new[] { "Forest", "Grizzly Bears", "Short Sword", "Glorious Anthem" }
            .Select(name => Put(game, game.Players[^1], name)).ToArray();
        var stolen = Families.ScenarioKit.Steal(game, game.Players[^1], game.Alice, "Elvish Visionary");
        var walker = (Permanent)game.Place(game.Players[^1], "Jace Beleren");
        // The stolen creature's own entry is not what is tested here.
        await game.ResolveAsync();
        var before = stolen.Ref;

        var wisp = await Cast(game, "Flickerwisp", "1WW", stolen);

        Flies(wisp).Should().BeTrue();
        LastOffered(game).Should().BeEquivalentTo([.. theirs, stolen, walker], "another target permanent");
        stolen.Zone.Should().Be(ZoneType.Exile);
        await ToTheEndStep(game);
        IsBack(stolen, before, game.Players[^1]);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task RestorationAngel(int seats, bool accepts)
    {
        using var game = Seats(seats);
        var stolen = Families.ScenarioKit.Steal(game, game.Players[^1], game.Alice, "Elvish Visionary");
        Put(game, game.Alice, "Serra Angel");
        Put(game, game.Bob, "Grizzly Bears");
        var before = stolen.Ref;
        game.Script(game.Alice).QueueYesNo(accepts);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers, turn: 2);

        var angel = await Cast(game, "Restoration Angel", "3W", stolen);

        Flies(angel).Should().BeTrue();
        LastOffered(game).Should().BeEquivalentTo([stolen], "a non-Angel creature you control");
        if (accepts) IsBack(stolen, before, game.Alice);
        else stolen.Ref.Should().Be(before);
    }

    private static CombatPlan Attack(Permanent attacker, Player at) => new([new AttackerDeclaration(attacker, at)]);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GalepowderMage(int seats)
    {
        using var game = Seats(seats);
        var mage = Put(game, game.Alice, "Galepowder Mage");
        var theirs = Put(game, game.Players[^1], "Hill Giant");
        var before = theirs.Ref;
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(Attack(mage, game.Bob));
        game.Script(game.Alice).QueueTargets([theirs]);

        await game.RunTurnAsync(game.Alice);

        Flies(mage).Should().BeTrue();
        LastOffered(game).Should().NotContain(mage);
        IsBack(theirs, before, game.Players[^1]);
        game.Bob.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PhotonLadyOfLight(int seats)
    {
        using var game = Seats(seats);
        var photon = Put(game, game.Alice, "Photon, Lady of Light");
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        var before = visionary.Ref;
        var hand = game.Alice.Zones.Hand.CardsView.Count;
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(Attack(photon, game.Bob));
        game.Script(game.Alice).QueueTargets([visionary]);

        await game.RunTurnAsync(game.Alice);

        Flies(photon).Should().BeTrue();
        LastOffered(game).Should().BeEquivalentTo([visionary], "another creature you control");
        IsBack(visionary, before, game.Alice);
        game.Alice.Zones.Hand.CardsView.Count.Should().BeGreaterThan(hand, "its enters ability triggered again");
        game.Bob.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MeneldorSwiftSavior(int seats)
    {
        using var game = Seats(seats);
        var meneldor = Put(game, game.Alice, "Meneldor, Swift Savior");
        var lent = Families.ScenarioKit.Steal(game, game.Alice, game.Players[^1], "Grizzly Bears");
        Put(game, game.Bob, "Hill Giant");
        var borrowed = Families.ScenarioKit.Steal(game, game.Bob, game.Alice, "Hill Giant");
        var before = lent.Ref;
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(Attack(meneldor, game.Bob));
        game.Script(game.Alice).QueueTargets([lent]);

        await game.RunTurnAsync(game.Alice);

        Flies(meneldor).Should().BeTrue();
        LastOffered(game).Should().Contain(lent).And.Contain(meneldor).And.NotContain(borrowed,
            "a creature you own, not one you only control");
        IsBack(lent, before, game.Alice);
        game.Bob.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ConjurersCloset(int seats, bool accepts)
    {
        using var game = Seats(seats);
        Put(game, game.Alice, "Conjurer's Closet");
        var stolen = Families.ScenarioKit.Steal(game, game.Players[^1], game.Alice, "Elvish Visionary");
        Put(game, game.Bob, "Grizzly Bears");
        var before = stolen.Ref;
        game.Script(game.Alice).QueueTargets([stolen]);
        game.Script(game.Alice).QueueYesNo(accepts);
        game.SetTurn(game.Alice);

        await ToTheEndStep(game);

        LastOffered(game).Should().BeEquivalentTo([stolen]);
        if (accepts) IsBack(stolen, before, game.Alice);
        else stolen.Ref.Should().Be(before);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConjurersCloset_NotOnAnOpponentsEndStep(int seats)
    {
        using var game = Seats(seats);
        Put(game, game.Alice, "Conjurer's Closet");
        var bear = Put(game, game.Alice, "Grizzly Bears");
        var before = bear.Ref;
        game.SetTurn(game.Bob, turn: 2);

        await ToTheEndStep(game);

        bear.Ref.Should().Be(before);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TeleportationCircle(int seats)
    {
        using var game = Seats(seats);
        Put(game, game.Alice, "Teleportation Circle");
        var stone = Put(game, game.Alice, "Mind Stone");
        var bear = Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Bob, "Mind Stone");
        stone.Tap();
        var before = stone.Ref;
        game.Script(game.Alice).QueueTargets([stone]);
        game.SetTurn(game.Alice);

        await ToTheEndStep(game);

        LastOffered(game).Should().BeEquivalentTo([stone, bear], "an artifact or creature you control");
        IsBack(stone, before, game.Alice);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DisplacerKitten(int seats)
    {
        using var game = Seats(seats);
        var kitten = Put(game, game.Alice, "Displacer Kitten");
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        Put(game, game.Alice, "Forest");
        var before = visionary.Ref;

        await Cast(game, "Grizzly Bears", "1G");
        visionary.Ref.Should().Be(before, "a creature spell is not watched");

        game.Script(game.Alice).QueueTargets([visionary]);
        await Cast(game, "Mind Stone", "2");

        LastOffered(game).Should().Contain(visionary).And.Contain(kitten).And.NotContain(c => c.Name == "Forest");
        IsBack(visionary, before, game.Alice);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FlickeringHound(int seats)
    {
        using var game = Seats(seats);
        Put(game, game.Alice, "Flickering Hound");
        var visionary = Put(game, game.Alice, "Elvish Visionary");
        var before = visionary.Ref;

        await Cast(game, "Mind Stone", "2");
        visionary.Ref.Should().Be(before, "a noncreature spell is not watched");

        game.Script(game.Alice).QueueTargets([visionary]);
        await Cast(game, "Grizzly Bears", "1G");

        LastOffered(game).Should().NotContain(c => c.Name == "Flickering Hound" || c.Name == "Mind Stone");
        IsBack(visionary, before, game.Alice);
    }
}
