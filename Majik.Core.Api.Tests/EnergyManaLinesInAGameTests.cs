using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5754 (step 3 of #4074) — "{T}, Pay {E}: Add one mana of any color." on the
/// deck-built card (CR 107.14, 605.1a, 602.2b): Aether Hub, Servant of the
/// Conduit and Solar Transformer, each after its own entry trigger gave its
/// controller the energy (CR 603.6a).
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("energy spent on coloured mana, by the printed cards and by copies of them")]
public sealed class EnergyManaLinesInAGameTests
{
    private static readonly string[] Colors = ["W", "U", "B", "R", "G"];

    public static TheoryData<string> EachColor => new(Colors);

    [Theory]
    [MemberData(nameof(EachColor))]
    [Validates("Aether Hub", 1)]
    [Validates("Aether Hub", 3)]
    public Task AetherHub_EntersWithOneEnergy_AndPaysItForOneManaOfAnyColor(string color) =>
        EntersAndPays(new TestGame(new(Deck: ["Mountain"])), "Aether Hub", energy: 1, color);

    [Theory]
    [MemberData(nameof(EachColor))]
    [Validates("Servant of the Conduit", 1)]
    [Validates("Servant of the Conduit", 2)]
    public Task ServantOfTheConduit_EntersWithTwoEnergy_AndPaysOneOnceItCanTap(string color) =>
        EntersAndPays(new TestGame(new(Deck: ["Mountain"])), "Servant of the Conduit", energy: 2, color);

    [Theory]
    [MemberData(nameof(EachColor))]
    [Validates("Solar Transformer", 1)]
    [Validates("Solar Transformer", 2)]
    [Validates("Solar Transformer", 4)]
    public Task SolarTransformer_EntersTappedWithThreeEnergy_AndPaysOneOnceUntapped(string color) =>
        EntersAndPays(new TestGame(new(Deck: ["Mountain"])), "Solar Transformer", energy: 3, color);

    private static async Task EntersAndPays(TestGame game, string name, int energy, string color)
    {
        using var _ = game;
        var card = (Permanent)await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        Assert.Equal(energy, game.Alice.EnergyCounters);
        Assert.Equal(name == "Solar Transformer", card.IsTapped);
        var ability = Paid(card, color);

        // CR 302.6 — a creature that just came under control can't pay {T};
        // CR 602.2b — nor can a tapped artifact. Nothing is charged.
        if (name != "Aether Hub")
        {
            var tapped = card.IsTapped;
            await Activate(game, game.Alice, card, ability);
            AssertNothingPaid(game.Alice, card, energy, tapped);
            await game.RunTurnAsync(game.Alice, 3);
            game.SetTurn(game.Alice, turn: 3);
        }

        await Activate(game, game.Alice, card, ability);

        Assert.Equal(ManaCounts.Of(ManaCost.Parse(color)), game.Alice.ManaPool.Counts);
        Assert.Equal(energy - 1, game.Alice.EnergyCounters);
        Assert.True(card.IsTapped);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.Empty(game.Services.Stack.GetAll()); // CR 605.3b — no response window
        Assert.Equal(0, game.Bob.EnergyCounters);
        Assert.True(game.Bob.ManaPool.IsEmpty);

        // Tapped, it pays nothing more.
        await Activate(game, game.Alice, card, ability);
        Assert.Equal(energy - 1, game.Alice.EnergyCounters);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse(color)), game.Alice.ManaPool.Counts);
    }

    [Theory]
    [InlineData("Aether Hub", 1, true)]
    [InlineData("Aether Hub", 1, false)]
    [InlineData("Servant of the Conduit", 2, true)]
    [InlineData("Servant of the Conduit", 2, false)]
    [InlineData("Solar Transformer", 3, true)]
    [InlineData("Solar Transformer", 3, false)]
    [Validates("Aether Hub", 1)]
    [Validates("Servant of the Conduit", 1)]
    [Validates("Solar Transformer", 2)]
    public async Task TheEntryEnergy_GoesToWhoEntered_AfterTheSourceLeftOrChangedControl(string name, int energy, bool leaves)
    {
        using var game = new TestGame(carol: new());
        var card = (Permanent)await game.EnterAsync(game.Alice, name);
        Assert.Equal(0, game.Alice.EnergyCounters); // the trigger waits

        if (leaves) game.Leave(card, ZoneType.Graveyard); // CR 113.7a
        else card.ChangeController(game.Bob);             // CR 603.3a
        await game.ResolveAsync();
        Assert.Equal(new[] { energy, 0, 0 }, game.Players.Select(p => p.EnergyCounters));

        if (!leaves)
        {
            // Its new controller has no energy to pay with (CR 602.2b).
            var tapped = card.IsTapped;
            await Activate(game, game.Bob, card, Paid(card, "G"));
            AssertNothingPaid(game.Bob, card, energy: 0, tapped);
        }

        // The energy is the player's, not the source's (CR 107.14, 122.1).
        var hub = (Permanent)game.Place(game.Alice, "Aether Hub");
        await Activate(game, game.Alice, hub, Paid(hub, "G"));
        Assert.Equal(new[] { energy - 1, 0, 0 }, game.Players.Select(p => p.EnergyCounters));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("G")), game.Alice.ManaPool.Counts);
    }

    [Fact]
    [Validates("Servant of the Conduit", 2)]
    public async Task AServantThatChangedControl_CannotTapUntilItsNewControllersTurn()
    {
        using var game = new TestGame(carol: new());
        var servant = (Permanent)game.Place(game.Bob, "Servant of the Conduit");
        game.Alice.GainEnergy(1);
        var ability = Paid(servant, "G");

        servant.ChangeController(game.Alice);
        await Activate(game, game.Alice, servant, ability); // CR 302.6

        AssertNothingPaid(game.Alice, servant, energy: 1, tapped: false);
    }

    [Theory]
    [InlineData("Aether Hub", true)]
    [InlineData("Servant of the Conduit", false)]
    [InlineData("Solar Transformer", true)]
    [Validates("Aether Hub", 3)]
    [Validates("Servant of the Conduit", 2)]
    [Validates("Solar Transformer", 3)]
    [Validates("Solar Transformer", 4)]
    public async Task WithoutEnergy_OnlyTheFreeLineMakesMana(string name, bool hasColorless)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name);
        var paid = card.Abilities.OfType<ManaAbility>().Where(a => a.ExtraCost is not null).ToArray();
        Assert.Equal(Colors.Select(ManaCost.Parse), paid.Select(a => a.ManaGenerated));
        Assert.All(paid, a => Assert.Equal((1, true), (a.ExtraCost!.Energy, a.TapsAsCost)));

        foreach (var ability in paid)
        {
            Assert.False(ability.CanActivate());
            await Activate(game, game.Alice, card, ability);
            AssertNothingPaid(game.Alice, card, energy: 0, tapped: false);
        }

        var free = card.Abilities.OfType<ManaAbility>().Where(a => a.ExtraCost is null).ToArray();
        if (!hasColorless)
        {
            Assert.Empty(free);
            return;
        }

        var colorless = Assert.Single(free);
        Assert.Equal(ManaCost.Parse("C"), colorless.ManaGenerated);
        await Activate(game, game.Alice, card, colorless);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("C")), game.Alice.ManaPool.Counts);
        Assert.Equal(0, game.Alice.EnergyCounters);
        Assert.True(card.IsTapped);
    }

    [Theory]
    [InlineData("Llanowar Elves", 1, true, 0)]     // {G}: the energy pays for the coloured mana.
    [InlineData("Sol Ring", 1, true, 1)]           // {1}: {C} is free, the energy is kept.
    [InlineData("Llanowar Elves", 0, false, 0)]    // No energy: no coloured mana.
    [Validates("Aether Hub", 2)]
    [Validates("Aether Hub", 3)]
    public async Task PayingForASpell_SpendsEnergyOnlyForColoredMana(string spell, int energy, bool cast, int left)
    {
        using var game = new TestGame();
        var hub = (Permanent)game.Place(game.Alice, "Aether Hub");
        game.Alice.GainEnergy(energy);
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        Paid(hub, "G"); // the choice to spend energy is there; auto-pay takes the free mana first

        Assert.Equal(cast, await game.CastAsync(game.Alice, card));

        Assert.Equal(cast ? ZoneType.Stack : ZoneType.Hand, card.Zone);
        Assert.Equal(cast, hub.IsTapped);
        Assert.Equal(left, game.Alice.EnergyCounters);
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    [Fact]
    [Validates("Aether Hub", 3)]
    public async Task TwoHubs_CannotPayTheSameEnergyTwice()
    {
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Alice, "Aether Hub");
        var second = (Permanent)game.Place(game.Alice, "Aether Hub");
        game.Alice.GainEnergy(1);
        var tusker = game.Place(game.Alice, "Kalonian Tusker", ZoneType.Hand); // {G}{G}

        Assert.False(await game.CastAsync(game.Alice, tusker));
        Assert.Equal((1, false, false), (game.Alice.EnergyCounters, first.IsTapped, second.IsTapped));
        Assert.True(game.Alice.ManaPool.IsEmpty);

        await Activate(game, game.Alice, first, Paid(first, "G"));
        var after = Paid(second, "G");
        Assert.False(after.CanActivate());
        await Activate(game, game.Alice, second, after);

        Assert.Equal((0, true, false), (game.Alice.EnergyCounters, first.IsTapped, second.IsTapped));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("G")), game.Alice.ManaPool.Counts);
    }

    [Fact]
    [Validates("Aether Hub", 3)]
    public async Task AHubThatChangedControl_AtFourSeats_PaysWithItsNewControllersEnergy()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var hub = (Permanent)game.Place(game.Bob, "Aether Hub");
        foreach (var player in game.Players) player.GainEnergy(2);
        var ability = Paid(hub, "U");

        hub.ChangeController(game.Carol);
        await Activate(game, game.Bob, hub, ability);
        Assert.False(hub.IsTapped);
        await Activate(game, game.Carol, hub, ability);

        Assert.Same(game.Carol, ability.Controller);
        Assert.Equal(new[] { 2, 2, 1, 2 }, game.Players.Select(p => p.EnergyCounters));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("U")), game.Carol.ManaPool.Counts);
        Assert.All(new[] { game.Alice, game.Bob, game.Players[3] }, p => Assert.True(p.ManaPool.IsEmpty));
        Assert.True(hub.IsTapped);
    }

    [Theory]
    [InlineData("Sculpting Steel", "Solar Transformer", 3)]
    [InlineData("Clone", "Servant of the Conduit", 2)]
    [Validates("Solar Transformer", 4)]
    [Validates("Servant of the Conduit", 2)]
    public async Task ACopyThatEnters_GetsItsOwnEnergy_AndPaysWithIt(string copier, string original, int energy)
    {
        using var game = new TestGame(new(Deck: ["Mountain"]), carol: new());
        var donor = (Permanent)game.Place(game.Bob, original);
        game.Script(game.Alice).QueueFromPile(donor);
        var copy = (Permanent)await game.EnterAsync(game.Alice, copier);
        await game.ResolveAsync();
        Assert.Equal(original, copy.GetEffectiveName());
        // The donor was placed, so only the copy's own entry trigger gives energy (CR 707.2, 603.6a).
        Assert.Equal((energy, 0), (game.Alice.EnergyCounters, game.Bob.EnergyCounters));
        await game.RunTurnAsync(game.Alice, 3);
        game.SetTurn(game.Alice, turn: 3);

        await Activate(game, game.Alice, copy, Paid(copy, "R"));

        Assert.Equal(energy - 1, game.Alice.EnergyCounters);
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("R")), game.Alice.ManaPool.Counts);
        Assert.Equal((true, false), (copy.IsTapped, donor.IsTapped));
        Assert.True(game.Bob.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData("Aether Hub")]
    [InlineData("Solar Transformer")]
    [Validates("Aether Hub", 3)]
    [Validates("Solar Transformer", 4)]
    public async Task APermanentThatBecomesACopy_HasTheAbilityAsItsOwn(string original)
    {
        using var game = new TestGame(carol: new());
        var donor = (Permanent)game.Place(game.Bob, original);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, bears, donor, expiresAtEndOfTurn: true);
        game.Alice.GainEnergy(1);
        game.Bob.GainEnergy(1);
        var ability = Paid(bears, "B");
        Assert.Same(bears, ability.Source);

        await Activate(game, game.Alice, bears, ability);

        Assert.Equal((0, 1), (game.Alice.EnergyCounters, game.Bob.EnergyCounters));
        Assert.Equal((true, false), (bears.IsTapped, donor.IsTapped));
        Assert.Equal(ManaCounts.Of(ManaCost.Parse("B")), game.Alice.ManaPool.Counts);
    }

    [Fact]
    [Validates("Aether Hub", 3)]
    public void AForkPaysWithItsOwnEnergy_AndLeavesTheLiveGameAlone()
    {
        using var game = new TestGame(carol: new());
        var hub = (Permanent)game.Place(game.Alice, "Aether Hub");
        game.Alice.GainEnergy(1);

        var fork = GameStateCloner.Clone(game.Players);
        var forkedHub = (Permanent)fork.CardMap[hub.InstanceId];
        var forkedAlice = fork.PlayerFor(game.Alice);
        using (forkedAlice.Game!.EnterScope())
            Paid(forkedHub, "W").Activate();

        Assert.Equal((0, true), (forkedAlice.EnergyCounters, forkedHub.IsTapped));
        Assert.Equal((1, false), (game.Alice.EnergyCounters, hub.IsTapped));
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    private static ManaAbility Paid(Permanent card, string color) =>
        Assert.Single(card.Abilities.OfType<ManaAbility>(),
            a => a.ExtraCost is { Energy: 1 } && a.ManaGenerated == ManaCost.Parse(color));

    private static Task<bool> Activate(TestGame game, Player player, Permanent source, ManaAbility ability) =>
        game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, ability));

    private static void AssertNothingPaid(Player player, Permanent card, int energy, bool tapped)
    {
        Assert.Equal(energy, player.EnergyCounters);
        Assert.Equal(tapped, card.IsTapped);
        Assert.True(player.ManaPool.IsEmpty);
    }
}
