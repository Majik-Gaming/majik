using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #5873 — CR 614.5, 615.5. A one-shot replacement ("the next time ...") has had its one opportunity once it
/// applies, so the bus uses it up BEFORE its <c>Replace</c> runs. What <c>Replace</c> then does (a rider that deals
/// damage, gains life, draws, moves a card) is a new event that the used-up effect no longer sees. Used up after
/// <c>Replace</c> (the old order), a rider that caused another event of the same kind met the same effect again and
/// recursed until the process died of a stack overflow.
/// <para>The same file holds the safety net: replacements that run inside each other more than
/// 64 deep are stopped as a fault of the game, not a dead process.</para>
/// </summary>
[Trait("Category", "Guard")]
public sealed class OneShotUsedUpBeforeItActsGuardTests : IDisposable
{
    private readonly TestGame _game = new(carol: new());
    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private ReplacementBus Bus => _game.Services.Replacements;

    public void Dispose() => _game.Dispose();

    /// <summary>A replacement of damage that does something besides rewriting it. Its preview, which the bus
    /// takes before a player orders several, changes nothing (<see cref="IReplacementEffect{TIntent}.Preview"/>).</summary>
    private sealed class Link(Func<DamageIntent, bool> applies, Func<DamageIntent, DamageIntent?> replace,
        bool oneShot, string tag, bool cancels) : IDamagePrevention
    {
        public bool OneShot => oneShot;
        public object? Tag => tag;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) => applies(intent);
        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) => replace(intent);
        public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) => cancels ? null : intent;
    }

    private ZoneMoveIntent Move() => new(
        _game.Place(Alice, "Grizzly Bears", ZoneType.Hand), ZoneType.Hand, ZoneType.Graveyard, Alice);

    public static TheoryData<string> Kinds() =>
        [nameof(DamageIntent), nameof(ZoneMoveIntent), nameof(LifeGainIntent), nameof(DrawCardIntent)];

    // The one rule, for every kind of event the bus carries.
    [Theory]
    [MemberData(nameof(Kinds))]
    public void ASynchronousOneShot_IsNoLongerRegisteredWhileItsReplaceRuns(string kind)
    {
        switch (kind)
        {
            case nameof(DamageIntent): SyncCase(new DamageIntent(Bob, 1, TargetPlayer: Alice)); break;
            case nameof(ZoneMoveIntent): SyncCase(Move()); break;
            case nameof(LifeGainIntent): SyncCase(new LifeGainIntent(Alice, 2)); break;
            default: SyncCase(new DrawCardIntent(Alice)); break;
        }
    }

    private void SyncCase<T>(T intent) where T : class
    {
        bool? registeredInside = null;
        LambdaReplacement<T>? effect = null;
        effect = new LambdaReplacement<T>((_, _) => true, (i, _) =>
        {
            registeredInside = Bus.Registered<T>().Contains(effect!);
            return i;
        }, oneShot: true);
        Bus.Register(effect);

        Bus.Apply(intent).Should().NotBeNull();

        registeredInside.Should().BeFalse("CR 614.5: it has had its one opportunity before it acts");
        Bus.Registered<T>().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AnAsynchronousOneShot_IsNoLongerRegisteredWhileItsReplaceAsyncRuns(string kind)
    {
        switch (kind)
        {
            case nameof(DamageIntent): await AsyncCase(new DamageIntent(Bob, 1, TargetPlayer: Alice)); break;
            case nameof(ZoneMoveIntent): await AsyncCase(Move()); break;
            case nameof(LifeGainIntent): await AsyncCase(new LifeGainIntent(Alice, 2)); break;
            default: await AsyncCase(new DrawCardIntent(Alice)); break;
        }
    }

    private async ValueTask AsyncCase<T>(T intent) where T : class
    {
        bool? registeredInside = null;
        LambdaReplacement<T>? effect = null;
        effect = new LambdaReplacement<T>((_, _) => true, (i, _) => i, (i, _, _) =>
        {
            registeredInside = Bus.Registered<T>().Contains(effect!);
            return new ValueTask<T?>(i);
        }, oneShot: true);
        Bus.Register(effect);

        (await Bus.ApplyAsync(intent, ResolutionContext.Legacy)).Should().NotBeNull();

        registeredInside.Should().BeFalse("CR 614.5: it has had its one opportunity before it acts");
        Bus.Registered<T>().Should().BeEmpty();
    }

    // The effect that is not one-shot is looked at again by every new event (CR 614.5 is per event).
    [Fact]
    public void ANonOneShotEffect_StaysRegistered_AndSeesTheNewEventsItCauses()
    {
        var seen = 0;
        var effect = new LambdaReplacement<LifeGainIntent>((i, _) => i.Amount > 0 && seen < 3, (i, _) =>
        {
            seen++;
            if (seen < 3) Bus.Apply(new LifeGainIntent(Alice, 1));
            return i;
        });
        Bus.Register(effect);

        Bus.Apply(new LifeGainIntent(Alice, 5));

        seen.Should().Be(3, "each of the events the effect caused was offered to it again");
        Bus.Registered<LifeGainIntent>().Should().ContainSingle();
    }

    // CR 614.5. Even the awaited path can recurse synchronously before the first suspension.
    [Fact]
    public async Task SynchronousNestingInsideReplaceAsyncIsBounded()
    {
        var calls = 0;
        var loop = new LambdaReplacement<LifeGainIntent>((_, _) => true, (i, _) => i,
            (i, _, context) => ++calls > 64 ? new ValueTask<LifeGainIntent?>(i) : Bus.ApplyAsync(i, context),
            tag: "nested life gain");
        Bus.Register(loop);

        var act = async () => await Bus.ApplyAsync(new LifeGainIntent(Alice, 1), ResolutionContext.Legacy);
        (await act.Should().ThrowAsync<ReplacementLoopException>()).WithMessage("*64*nested*LambdaReplacement*nested life gain*");
        calls.Should().Be(64);
    }

    // Independent of the production guard. A missing check must fail an assertion, never exhaust the stack.
    [Fact]
    public void AReplacementThatCausesItselfWithoutEnd_IsStoppedAsAFault_AndTheBusStillWorks()
    {
        var calls = 0;
        var loop = new Link(
            i => ReferenceEquals(i.TargetPlayer, Alice),
            i =>
            {
                if (++calls > 64) throw new InvalidOperationException("The replacement depth guard did not fire.");
                DamageFunnel.Deal(Alice, 1, Bob);
                return i;
            }, oneShot: false, "a replacement that causes itself", cancels: false);
        Bus.Register(loop);

        Action act = () => DamageFunnel.Deal(Alice, 1, Bob);

        act.Should().Throw<ReplacementLoopException>()
            .WithMessage("*64*nested*Link*");
        calls.Should().Be(64);
        Alice.LifeTotal.Should().Be(20, "no damage was dealt by the faulted event");
        Bus.Unregister(loop);
        Bus.Register(new Link(_ => true, i => i, oneShot: true, "after fault", cancels: false));
        DamageFunnel.Deal(Alice, 1, Bob).Should().Be(1, "the bus counts its nesting back down: it is not stuck");
        Alice.LifeTotal.Should().Be(19);
    }

    // CR 616.1f, 614.9. Redirection can make the other candidate ineligible without cancelling damage.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RedirectAndShield_OnlyTheChosenEffectIsSpent(bool redirectFirst)
    {
        var shield = new PreventNextDamageFromChosenSourceShield(Alice);
        var redirect = new LambdaReplacement<DamageIntent>((i, _) => i.TargetPlayer == Alice,
            (i, _) => i with { TargetPlayer = Bob }, oneShot: true);
        Bus.Register(shield);
        Bus.Register(redirect);
        var damage = new DamageIntent(Bob, 2, TargetPlayer: Alice);

        var result = Bus.ApplyInOrder(damage, redirectFirst ? [redirect, shield] : [shield, redirect]);

        if (redirectFirst) result!.TargetPlayer.Should().BeSameAs(Bob);
        else result.Should().BeNull();
        Bus.Registered<DamageIntent>().Should().ContainSingle().Which.Should().BeSameAs(redirectFirst ? shield : redirect);
        var next = Bus.Apply(damage);
        if (redirectFirst) next.Should().BeNull();
        else next!.TargetPlayer.Should().BeSameAs(Bob);
        Bus.Registered<DamageIntent>().Should().BeEmpty();
    }

    // CR 120.7, 702.16e, 616.1. The protected creature is itself the source (#6230).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelfDamage_TheControllerCanUseProtectionOrSpendTheShield(bool protectionFirst)
    {
        var knight = (Creature)_game.Place(Alice, "Silver Knight");
        _game.Services.Effects.Register(ColorEffects.BecomesColors(knight, [ManaColor.Red]));
        var shield = new Link(i => i.TargetCreature == knight, _ => null, oneShot: true, "shield", cancels: true);
        Bus.Register(shield);
        var asked = false;
        Bus.OrderChooser = (player, labels) =>
        {
            player.Should().BeSameAs(Alice);
            asked = true;
            return labels.ToList().FindIndex(label => label.Contains("Protection") == protectionFirst);
        };

        using (_game.Game.EnterScope()) DamageFunnel.Deal(knight, 2, knight).Should().Be(0);

        asked.Should().BeTrue();
        Bus.Registered<DamageIntent>().Contains(shield).Should().Be(protectionFirst);
        knight.Damage.Should().Be(0);
    }

    // A chain of one-shot effects, each causing the next: used up as they apply, put back when the fault ends it.
    [Fact]
    public void AChainDeeperThanTheLimit_IsAFault_AndTheEffectsItUsedUpAreRegisteredAgain()
    {
        const int depth = 70;
        var applied = 0;
        for (var i = 0; i < depth; i++)
        {
            var link = i;
            // One is eligible at a time: link i applies when i links have.
            Bus.Register(new Link(
                intent => ReferenceEquals(intent.TargetPlayer, Alice) && applied == link,
                intent =>
                {
                    applied++;
                    DamageFunnel.Deal(Alice, 1, Bob);
                    return intent;
                }, oneShot: true, $"link {i}", cancels: false));
        }

        Action act = () => DamageFunnel.Deal(Alice, 1, Bob);

        act.Should().Throw<ReplacementLoopException>();
        applied.Should().Be(64);
        Bus.Registered<DamageIntent>().Should().HaveCount(depth, "a fault undoes what it used up");
    }

    // The last permitted depth must succeed.
    [Fact]
    public void AChainOfExactly64Links_RunsToTheEnd_EachUsedOnce()
    {
        var order = new List<int>();
        for (var i = 0; i < 64; i++)
        {
            var link = i;
            Bus.Register(new Link(
                intent => ReferenceEquals(intent.TargetPlayer, Alice) && order.Count == link,
                intent =>
                {
                    order.Add(link);
                    if (link < 63) DamageFunnel.Deal(Alice, 1, Bob);
                    return null;
                }, oneShot: true, $"link {i}", cancels: true));
        }

        DamageFunnel.Deal(Alice, 1, Bob).Should().Be(0);

        order.Should().Equal(Enumerable.Range(0, 64));
        Bus.Registered<DamageIntent>().Should().BeEmpty();
    }

    // If its Replace does not finish, the effect was not used: it is registered where it was, as before.
    [Fact]
    public void ASynchronousOneShotWhoseReplaceThrows_IsRegisteredAgainWhereItWas()
    {
        var first = new LambdaReplacement<DamageIntent>((_, _) => false, (i, _) => i, tag: "first");
        var throwing = new LambdaReplacement<DamageIntent>((_, _) => true,
            (_, _) => throw new InvalidOperationException("boom"), oneShot: true, tag: "throws");
        var last = new LambdaReplacement<DamageIntent>((_, _) => false, (i, _) => i, tag: "last");
        Bus.Register(first);
        var owner = (Card)_game.Place(Alice, "Grizzly Bears");
        Bus.RegisterFor(owner, throwing);
        Bus.Register(last);
        var used = new List<ReplacementBus.Spent>();
        Bus.UsedSince = used;

        Action act = () => Bus.Apply(new DamageIntent(Bob, 1, TargetPlayer: Alice));

        act.Should().Throw<InvalidOperationException>().WithMessage("boom");
        Bus.Registered<DamageIntent>().Should().Equal(first, throwing, last);
        Bus.MadeFor(throwing).Should().BeSameAs(owner);
        used.Should().BeEmpty("a payment holds nothing that was never used");
        Bus.UsedSince = null;
    }

    [Fact]
    public async Task AnAsynchronousOneShotWhoseReplaceAsyncThrows_IsRegisteredAgainWhereItWas()
    {
        var first = new LambdaReplacement<DamageIntent>((_, _) => false, (i, _) => i, tag: "first");
        var throwing = new LambdaReplacement<DamageIntent>((_, _) => true, (i, _) => i,
            (_, _, _) => throw new InvalidOperationException("boom"), oneShot: true, tag: "throws");
        var awaited = new LambdaReplacement<DamageIntent>((_, _) => false, (i, _) => i,
            async (i, _, _) => { await Task.Yield(); throw new InvalidOperationException("later"); },
            oneShot: true, tag: "throws after an await");
        Bus.Register(first);
        Bus.Register(throwing);
        Bus.Register(awaited);

        var act = async () => await Bus.ApplyAsync(new DamageIntent(Bob, 1, TargetPlayer: Alice), ResolutionContext.Legacy);
        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("boom");
        Bus.Registered<DamageIntent>().Should().Equal(first, throwing, awaited);

        Bus.Unregister(throwing);
        var later = new LambdaReplacement<DamageIntent>((_, _) => true, (i, _) => i,
            async (i, _, _) => { await Task.Yield(); throw new InvalidOperationException("later"); },
            oneShot: true, tag: "throws after an await, applies");
        Bus.Unregister(awaited);
        Bus.Register(later);
        var again = async () => await Bus.ApplyAsync(new DamageIntent(Bob, 1, TargetPlayer: Alice), ResolutionContext.Legacy);
        (await again.Should().ThrowAsync<InvalidOperationException>()).WithMessage("later");
        Bus.Registered<DamageIntent>().Should().Equal(first, later);
    }

    // CR 734.1. A cost being paid holds what it used up, and takes it back.
    [Fact]
    public void AOneShotUsedWhileACostIsPaid_IsHeldByIt_AndTakenBackWhole()
    {
        var once = new LambdaReplacement<LifeGainIntent>((_, _) => true, (i, _) => i, oneShot: true);
        Bus.Register(once);
        var used = new List<ReplacementBus.Spent>();
        Bus.UsedSince = used;

        Bus.Apply(new LifeGainIntent(Alice, 1));

        used.Should().ContainSingle().Which.Effect.Should().BeSameAs(once);
        Bus.Registered<LifeGainIntent>().Should().BeEmpty();
        Bus.UsedSince = null;
        Bus.Resume(used[0]);
        Bus.Registered<LifeGainIntent>().Should().ContainSingle().Which.Should().BeSameAs(once);
    }

    // CR 903.9b path of a move that cannot ask: an effect that asks is not used up when it is not asked.
    [Fact]
    public void AOneShotThatAsksIsNotUsedUp_WhenAMoveThatCannotAskSkipsIt()
    {
        var asking = new LambdaReplacement<ZoneMoveIntent>((_, _) => true, (i, _) => i,
            (i, _, _) => new ValueTask<ZoneMoveIntent?>(i), oneShot: true, tag: "asks");
        Bus.Register(asking);
        var card = _game.Place(Alice, "Grizzly Bears", ZoneType.Hand);
        var skipped = new List<object>();

        Bus.ApplyWithoutChoices(new ZoneMoveIntent(card, ZoneType.Hand, ZoneType.Graveyard, Alice), skipped.Add);

        skipped.Should().ContainSingle();
        Bus.Registered<ZoneMoveIntent>().Should().ContainSingle("it was not asked, so it has not had its opportunity");
    }

    // CR 615.7. A finite shield accounts for points, even if the next instance shield
    // is also eligible. Only a point that gets through the pool can spend the latter.
    [Theory]
    [InlineData(1, 2, 0)]
    [InlineData(1, 4, 2)]
    [InlineData(5, 0, 2)]
    public void PointShieldKeepsItsBalanceAndOnlyExcessSpendsTheNextInstance(int first, int second, int excess)
    {
        var pool = new PreventNextNDamageToAnyTargetShield(3);
        var prevented = 0;
        var once = new PreventNextDamageFromChosenSourceShield(Alice, (amount, _) => prevented += amount);
        Bus.Register(once);
        Bus.Register(pool);
        DamageIntent? Apply(int amount) =>
            Bus.ApplyInOrder(new DamageIntent(Bob, amount, TargetPlayer: Alice), [pool, once]);

        Apply(first).Should().BeNull();
        pool.RemainingPool.Should().Be(Math.Max(0, 3 - first));
        if (second > 0)
        {
            Bus.Registered<DamageIntent>().Should().Contain(once);
            Apply(second).Should().BeNull();
        }
        pool.RemainingPool.Should().Be(0);
        prevented.Should().Be(excess);
        Bus.Registered<DamageIntent>().Contains(once).Should().Be(excess == 0);
    }

    // A once-per-source limit belongs to a lasting effect. Only its end-of-turn expiry removes it.
    [Fact]
    public void AShieldForEachSourceKeepsItsOtherUsesUntilCleanup()
    {
        var seen = new HashSet<object>();
        var effect = new PerSource(seen);
        Bus.Register(effect);
        var a = new DamageIntent(Bob, 1, TargetPlayer: Alice);
        var b = a with { Source = Alice };
        Bus.Apply(a).Should().BeNull();
        Bus.Apply(a).Should().BeSameAs(a);
        Bus.Apply(b).Should().BeNull();
        Bus.Registered<DamageIntent>().Should().Contain(effect);
        Bus.ExpireEndOfTurn();
        Bus.Registered<DamageIntent>().Should().BeEmpty();
    }

    private sealed class PerSource(HashSet<object> seen) : IDamagePrevention, IEndOfTurnExpirable
    {
        public bool OneShot => false;
        public object? Tag => this;
        public bool ExpiresAtEndOfTurn => true;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) => !seen.Contains(intent.Source);
        public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) => null;
        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history)
        {
            seen.Add(intent.Source);
            return null;
        }
    }

    // CR 609.7b, 615.9, 615.12. No prevention means the shield remains available.
    [Fact]
    public void UnpreventableDamageLeavesTheShieldForTheNextEvent()
    {
        var shield = new PreventNextDamageFromChosenSourceShield(Alice);
        Bus.Register(shield);
        var damage = new DamageIntent(Bob, 2, TargetPlayer: Alice);

        Bus.Apply(damage with { CantBePrevented = true })!.Amount.Should().Be(2);
        Bus.Registered<DamageIntent>().Should().Contain(shield);
        Bus.Apply(damage).Should().BeNull();
        Bus.Registered<DamageIntent>().Should().BeEmpty();
    }

    // CR 614.8, 701.19a. Only one shield replaces a destruction, leaving the other for a later event.
    [Fact]
    public void RegenerationSpendsOneShieldPerDestruction()
    {
        var target = (Creature)_game.Place(Alice, "Grizzly Bears");
        var first = new RegenerationShieldEffect(target);
        var second = new RegenerationShieldEffect(target);
        Bus.Register(first);
        Bus.Register(second);
        var destroy = new DestroyIntent(target);
        using var scope = _game.Game.EnterScope();

        Bus.ApplyInOrder(destroy, [second, first]).Should().BeNull();
        Bus.Registered<DestroyIntent>().Should().ContainSingle().Which.Should().BeSameAs(first);
        Bus.Apply(destroy).Should().BeNull();
        Bus.Apply(destroy).Should().BeSameAs(destroy);
    }
}
