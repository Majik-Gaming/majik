using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Layers;

/// <summary>
/// CR 611.2b, 613.6-613.8, 707.2, 708.2a, 800.4a — which removals a standing rule answers to, how long it stays
/// silent, and whose rule it is: the same answers <see cref="LostAbilitiesInAGameTests"/> proves for abilities.
/// </summary>
[Trait("NotAGuard", "plays games; it only reads the registration inventory of one of them")]
public sealed partial class LostRegistrationsInAGameTests
{
    private static readonly ObjectFilter OtherCreatures = ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other;

    private static void Register(TestGame game, ContinuousEffect effect)
    {
        using (game.Game.EnterScope()) game.Services.Effects.Register(effect);
    }

    private static void Counter(TestGame game, Permanent permanent, CounterType kind)
    {
        using (game.Game.EnterScope()) Majik.Core.Services.CountersService.Add(permanent, kind, 1);
    }

    private static bool FromHandOnly(TestGame game, Majik.Core.Players.Player player) =>
        Read(game, () => CastingRestrictions.MustCastFromHand(player));

    // CR 611.2b: the loss lasts as long as its source stays, and is over at once when it goes, between two
    // instructions of one resolution too: the read is made with nothing else in between.
    [Fact]
    public void ALossThatLastsWhileAnotherPermanentRemains_EndsAsThatOneLeaves()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        var keeper = Put(game, game.Bob, "Grizzly Bears");
        Assert.True(FromHandOnly(game, game.Bob));
        Register(game, AbilityEffects.LoseAllWhileRemains(magistrate, keeper));
        Assert.False(FromHandOnly(game, game.Bob));

        using (game.Game.EnterScope())
        {
            keeper.Controller!.Zones.Battlefield.RemoveCard(keeper);
            keeper.Owner!.Zones.Graveyard.AddCard(keeper);
            Assert.True(CastingRestrictions.MustCastFromHand(game.Bob));
        }
    }

    // CR 613.8a: a takes b's abilities, so b's effect does not exist and does not take the Magistrate's.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARemovalWhoseOwnAbilityIsTaken_SilencesNothing(bool olderFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var a = Put(game, game.Alice, "Llanowar Elves");
        var b = Put(game, game.Alice, "Elvish Mystic");
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        if (!olderFirst) (a, b) = (b, a);
        Counter(game, b, CounterType.Charge);
        Counter(game, magistrate, CounterType.PlusOnePlusOne);
        Register(game, AbilityEffects.PermanentsLoseAll(b, ObjectFilter.HasCounters(CounterType.PlusOnePlusOne)));
        Assert.False(FromHandOnly(game, game.Bob));

        Register(game, AbilityEffects.PermanentsLoseAll(a, ObjectFilter.HasCounters(CounterType.Charge)));
        Assert.True(FromHandOnly(game, game.Bob));

        var lose = Lose(game, a);
        Assert.False(FromHandOnly(game, game.Bob), "nothing takes b's ability now");
        End(game, lose);
        Assert.True(FromHandOnly(game, game.Bob));
    }

    // CR 613.8b: each would take the other's ability, so the earlier timestamp applies and the later does nothing.
    // The Magistrate that is the later source is silent; the earlier one, whose own effect spares it, is not.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OfTwoMagistratesThatTakeEachOthersAbilities_TheEarlierStillRestricts(bool registeredInOrder)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var first = Put(game, game.Alice, "Drannith Magistrate");
        var second = Put(game, game.Bob, "Drannith Magistrate");
        foreach (var source in registeredInOrder ? new[] { first, second } : [second, first])
            Register(game, AbilityEffects.PermanentsLoseAll(source, OtherCreatures));

        Assert.True(FromHandOnly(game, game.Bob), "Alice's is the earlier");
        Assert.False(FromHandOnly(game, game.Alice));
    }

    // CR 613.6: an effect that takes its own source's abilities goes on, and its source says nothing else.
    [Fact]
    public void ARemovalThatTakesItsOwnSourcesAbilities_SilencesItsRuleToo()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        Register(game, AbilityEffects.PermanentsLoseAll(magistrate, ObjectFilter.Is(CardType.Creature)));
        Assert.False(FromHandOnly(game, game.Bob));
    }

    // CR 613.1d, 613.8: the group a removal takes is worked out from the type layers, which the read asks for.
    [Fact]
    public void ARemovalThatPicksBySupertype_FollowsTheSupertypeAsItChanges()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = Put(game, game.Alice, "Glorious Anthem");
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        Register(game, AbilityEffects.PermanentsLoseAll(source,
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardSupertype.Legendary)));
        Assert.True(FromHandOnly(game, game.Bob));

        var legend = TypeEffects.GrantSupertype(magistrate, CardSupertype.Legendary);
        Register(game, legend);
        Assert.False(FromHandOnly(game, game.Bob));
        End(game, legend);
        Assert.True(FromHandOnly(game, game.Bob));

        Register(game, TypeEffects.GrantSupertype(magistrate, CardSupertype.Legendary));
        Register(game, TypeEffects.NotACreature(magistrate));
        Assert.True(FromHandOnly(game, game.Bob), "it is no creature now");
    }

    // CR 707.2, 613.1a: losing abilities is not copied, and a permanent that became a copy has its own rule.
    [Theory]
    [InlineData("Drannith Magistrate")]
    [InlineData("Void Winnower")]
    public void APermanentThatBecameACopy_RestrictsWhileItHasTheAbility(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var donor = Put(game, game.Alice, name);
        var copy = Put(game, game.Alice, "Grizzly Bears");
        bool Restricted() => Read(game, () => name == "Void Winnower"
            ? CastingRestrictions.CannotCastEvenManaValueSpell(game.Bob)
            : CastingRestrictions.MustCastFromHand(game.Bob));
        var donorLoses = Lose(game, donor);
        Assert.False(Restricted());
        using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, copy, donor);
        Assert.True(Restricted(), "the copy has the ability");

        var copyLoses = Lose(game, copy);
        Assert.False(Restricted());
        End(game, donorLoses);
        Assert.True(Restricted());
        game.Leave(donor, ZoneType.Graveyard);
        Assert.False(Restricted());
        End(game, copyLoses);
        Assert.True(Restricted());
    }

    // CR 708.2a, 708.8: turned down and up again while it has no abilities, it says nothing until it has them back.
    [Fact]
    public void AMagistrateTurnedFaceDownAndUpWhileBlank_StaysSilent()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        var lose = Lose(game, magistrate);
        using (game.Game.EnterScope()) magistrate.MarkFaceDown();
        Assert.False(FromHandOnly(game, game.Bob));
        using (game.Game.EnterScope()) magistrate.TurnFaceUp();
        Assert.False(FromHandOnly(game, game.Bob));
        End(game, lose);
        Assert.True(FromHandOnly(game, game.Bob));
    }

    // CR 611.2c: what sets a registration off is not the permanent's ability: an effect another handler makes as
    // the Bridge's own effect arrives keeps its own duration.
    [Fact]
    public async Task AnEffectMadeAsAStandingOneArrives_IsNotThatPermanentsAbility()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var made = false;
        game.Services.EventBus.Subscribe<Majik.Core.Events.ContinuousEffectAddedEvent>(e =>
        {
            if (made) return;
            made = true;
            game.Services.Effects.Register(RuleEffects.Cant(CombatRestriction.CannotBlock, bears));
        });
        var bridge = (Permanent)await game.EnterAsync(game.Alice, "Ensnaring Bridge");
        Assert.True(made);

        Lose(game, bridge);
        Assert.True(Read(game, () => game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotBlock)));
    }

    // CR 800.4a: Alice leaves with the Magistrate, blank and under Bob's control or not; no rule of it is left for
    // the two who play on, and a rule Bob's own card makes is untouched.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WhenItsOwnerConcedes_ABlankMagistrateLeavesNoRuleBehind(bool stolen, bool lossEndsFirst)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Bob);
        var magistrate = Put(game, game.Alice, "Drannith Magistrate");
        var teeg = Put(game, game.Bob, "Gaddock Teeg");
        var id = magistrate.InstanceId;
        if (stolen) Register(game, ControlEffects.Gain(magistrate, game.Bob));
        var lose = Lose(game, magistrate);
        Assert.False(FromHandOnly(game, game.Carol));
        if (lossEndsFirst)
        {
            End(game, lose);
            Assert.True(FromHandOnly(game, game.Carol));
        }

        var conceded = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await conceded;

        Assert.True(game.Alice.HasLost);
        Assert.False(FromHandOnly(game, game.Bob));
        Assert.False(FromHandOnly(game, game.Carol));
        Assert.DoesNotContain(RegistrationInventory.Registries(game.Services), line => line.Contains($"card:{id}"));
        Assert.True(Read(game, CastingRestrictions.IsNoncreatureXCostBlocked));
        var blank = Lose(game, teeg);
        Assert.False(Read(game, CastingRestrictions.IsNoncreatureXCostBlocked));
        End(game, blank);
        Assert.True(Read(game, CastingRestrictions.IsNoncreatureXCostBlocked));
    }
}
