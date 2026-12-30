using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The whole spell with another effect in play: what changes the damage, the price or the right to cast.</summary>
public sealed partial class AnnouncedXHandCastInAGameTests
{
    // CR 107.3a, 614.1a. The limit is X, not the damage dealt or the counters put in its place.
    [Theory]
    [InlineData("Furnace of Rath", 2)]
    [InlineData("Furnace of Rath", 4)]
    [InlineData("Soul-Scar Mage", 2)]
    [InlineData("Soul-Scar Mage", 4)]
    public async Task ReplacedDamageDoesNotMoveTheLimit(string other, int seats)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, other);
        var target = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var within = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var offers = 0;
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            offers++;
            choices.Should().ContainSingle().Which.Should().BeSameAs(within);
            return within;
        });

        await Cast(game, target, 2);
        await game.ResolveAsync();

        offers.Should().Be(1);
        within.Zone.Should().Be(ZoneType.Battlefield);
        if (other == "Furnace of Rath") target.MarkedDamage.Should().Be(4);
        else target.GetEffectiveToughness().Should().Be(4);
    }

    // CR 118.9d, 601.2f. What makes spells cost more is paid for the free spell, or it isn't offered.
    [Theory]
    [InlineData("Trinisphere", 3, false)]
    [InlineData("Trinisphere", 3, true)]
    [InlineData("Damping Sphere", 1, false)]
    [InlineData("Damping Sphere", 1, true)]
    public async Task ATaxIsPaidForTheFreeSpell(string other, int price, bool canPay)
    {
        using var game = NewGame(4);
        var memnite = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        await Cast(game, game.Bob, 1);
        game.Place(game.Bob, other);
        game.AddMana(game.Alice, new string('C', canPay ? price : price - 1));
        var offered = false;
        game.Script(game.Alice).QueueFromHand(_ => { offered = true; return memnite; });

        await game.ResolveAsync();

        offered.Should().Be(canPay);
        memnite.Zone.Should().Be(canPay ? ZoneType.Battlefield : ZoneType.Hand);
        game.Alice.ManaPool.Total.Should().Be(canPay ? 0 : price - 1);
        game.Bob.LifeTotal.Should().Be(19);
    }

    // CR 101.2, 601.3. Nothing is offered under a ban, and the damage is still dealt.
    [Theory]
    [InlineData("Eidolon of Rhetoric", false)]
    [InlineData("Teferi, Time Raveler", false)]
    [InlineData("Voice of Victory", true)]
    [InlineData("Void Winnower", false)]
    public async Task ABanStopsTheFreeSpellOnly(string other, bool bobsTurn)
    {
        using var game = NewGame(4);
        game.SetTurn(bobsTurn ? game.Bob : game.Alice);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueFromHand(_ => throw new InvalidOperationException("Nothing may be offered."));

        await Cast(game, game.Carol, 3);
        game.Place(game.Bob, other);
        await game.ResolveAsync();

        game.Carol.LifeTotal.Should().Be(17);
        bears.Zone.Should().Be(ZoneType.Hand);
        casts.Should().ContainSingle();
    }

    // CR 601.3e. A ban on even mana values judges the proposed half: Tear (1) may be cast, Wear (2) may not, nor both (3 is
    // odd, but above X).
    [Fact]
    public async Task ABanByManaValueJudgesTheProposedHalf()
    {
        using var game = NewGame(2);
        var split = game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);
        var anthem = game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Mind Stone");
        var casts = game.Record<SpellCastEvent>();
        await Cast(game, game.Bob, 2);
        game.Place(game.Bob, "Void Winnower");
        game.Script(game.Alice).QueueFromHand(split);
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([anthem]);

        await ResolveTop(game, game.Alice);

        casts.Should().HaveCount(2);
        casts.Last().Spell.Card.Name.Should().Be("Tear");
        await game.ResolveAsync();
        anthem.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 702.102a-c, 202.3d. Both halves are cast from the hand together when their sum is within X.
    [Theory]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    public async Task AFusedSpellCountsBothHalves(int x, int ways)
    {
        using var game = NewGame(2);
        var split = game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);
        game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Mind Stone");
        var found = 0;
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            choices.Should().ContainSingle();
            found = Majik.Core.Game.Casting.ResolvingCasts.Ways(split, game.Alice,
                Majik.Core.Game.EffectCast.WithoutPaying(x + 1), game.Context(game.Alice), game.Services.Effects, out _).Count;
            return null;
        });

        await Cast(game, game.Bob, x);
        await game.ResolveAsync();

        found.Should().Be(ways);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFusedCastFromHandCanResolveBothHalvesWithoutMana(int seats)
    {
        using var game = NewGame(seats);
        var split = game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);
        var other = game.Players[^1];
        var artifact = game.Place(other, "Mind Stone");
        var enchantment = game.Place(other, "Glorious Anthem");
        var casts = game.Record<SpellCastEvent>();

        await Cast(game, game.Bob, 3);
        game.Script(game.Alice).QueueFromHand(split);
        game.Script(game.Alice).QueueMode(2);
        game.Script(game.Alice).QueueTargets([artifact]);
        game.Script(game.Alice).QueueTargets([enchantment]);
        await ResolveTop(game, game.Alice);

        var spell = (Majik.Core.Spells.Spell)casts.Last().Spell;
        spell.Card.Should().BeSameAs(split);
        spell.Card.Name.Should().Be("Wear // Tear");
        spell.ManaSpent.Total.Should().Be(0);
        await game.ResolveAsync();
        artifact.Zone.Should().Be(ZoneType.Graveyard);
        enchantment.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 603.3, 118.9. "If no mana was spent to cast it" sees the free spell and not the one that let it be cast.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ACounterForSpellsCastWithoutManaStopsOnlyTheFreeSpell(int seats, bool taxed)
    {
        using var game = NewGame(seats);
        game.Place(game.Bob, "Vexing Bauble");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        await Cast(game, game.Bob, 2);
        if (taxed)
        {
            game.Place(game.Bob, "Damping Sphere");
            game.AddMana(game.Alice, "C");
        }
        game.Script(game.Alice).QueueFromHand(bears);

        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
        bears.Zone.Should().Be(taxed ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    // CR 608.2n, 608.2b, 601.2c. The resolving spell is a legal target of a free counterspell, which then does nothing.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFreeCounterMayTargetTheResolvingSpell(int seats)
    {
        using var game = NewGame(seats);
        var counter = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        await Cast(game, game.Bob, 2);
        var resolving = game.Services.Stack.Top!;
        game.Script(game.Alice).QueueFromHand(counter);
        game.Script(game.Alice).QueueTargets([resolving]);

        await game.ResolveAsync();

        casts.Should().HaveCount(2);
        counter.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(18);
    }

    // CR 107.3b. A second one cast free has X = 0: no damage, and then only a spell with mana value 0.
    [Fact]
    public async Task ASecondOneCastFreeHasXZero()
    {
        using var game = NewGame(4);
        var second = game.Place(game.Alice, Name, ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var memnite = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        await Cast(game, game.Bob, 2);
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            choices.Should().BeEquivalentTo(new ICard[] { second, bears, memnite });
            return second;
        });
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            choices.Should().ContainSingle().Which.Should().BeSameAs(memnite);
            return memnite;
        });

        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
        memnite.Zone.Should().Be(ZoneType.Battlefield);
        bears.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 608.2c. The hand is read after the damage: a card that came with it is offered, one that left is not.
    [Fact]
    public async Task TheHandIsReadAfterTheDamage()
    {
        using var game = NewGame(2);
        var left = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        Card? came = null;
        await Cast(game, game.Bob, 2);
        game.Services.EventBus.Subscribe<LifeChangedEvent>(_ =>
        {
            if (came is not null) return;
            came = game.Place(game.Alice, "Memnite", ZoneType.Hand);
            game.Services.Zones.MoveCard(left, ZoneType.Hand, ZoneType.Graveyard, game.Alice);
        });
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            choices.Should().ContainSingle().Which.Should().BeSameAs(came);
            return came;
        });

        await game.ResolveAsync();

        came!.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 704.3, 104.3b. No state-based action comes between: a caster at 0 life still casts, and then loses.
    [Fact]
    public async Task ACasterAtZeroLifeIsStillOfferedTheSpell()
    {
        using var game = NewGame(4);
        game.Alice.LifeTotal = 2;
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueFromHand(bears);

        await Cast(game, game.Alice, 2);
        await game.ResolveAsync();

        casts.Should().HaveCount(2);
        game.Alice.HasLost.Should().BeTrue();
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }
}
