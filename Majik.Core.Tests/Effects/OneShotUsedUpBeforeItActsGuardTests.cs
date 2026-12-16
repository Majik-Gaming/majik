using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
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
/// <see cref="ReplacementBus.MaxNestedReplacements"/> deep are stopped as a fault of the game, not a dead process.</para>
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
        bool oneShot, string tag, bool cancels) : IReplacementEffect<DamageIntent>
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

    // A rider that repeats the same event with no end: a fault, named and contained, not a dead process.
    [Fact]
    public void AReplacementThatCausesItselfWithoutEnd_IsStoppedAsAFault_AndTheBusStillWorks()
    {
        var loop = new Link(
            i => ReferenceEquals(i.TargetPlayer, Alice),
            i =>
            {
                DamageFunnel.Deal(Alice, 1, Bob);
                return i;
            }, oneShot: false, "a replacement that causes itself", cancels: false);
        Bus.Register(loop);

        Action act = () => DamageFunnel.Deal(Alice, 1, Bob);

        act.Should().Throw<ReplacementLoopException>()
            .WithMessage($"*{ReplacementBus.MaxNestedReplacements}*nested*Link*");
        Alice.LifeTotal.Should().Be(20, "no damage was dealt by the faulted event");
        Bus.Unregister(loop);
        DamageFunnel.Deal(Alice, 1, Bob).Should().Be(1, "the bus counts its nesting back down: it is not stuck");
        Alice.LifeTotal.Should().Be(19);
    }

    // A chain of one-shot effects, each causing the next: used up as they apply, put back when the fault ends it.
    [Fact]
    public void AChainDeeperThanTheLimit_IsAFault_AndTheEffectsItUsedUpAreRegisteredAgain()
    {
        var depth = ReplacementBus.MaxNestedReplacements + 6;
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
        applied.Should().Be(ReplacementBus.MaxNestedReplacements);
        Bus.Registered<DamageIntent>().Should().HaveCount(depth, "a fault undoes what it used up");
    }

    // A real chain of a few links is not a fault.
    [Fact]
    public void AChainOfSomeLinks_RunsToTheEnd_EachUsedOnce()
    {
        var order = new List<int>();
        for (var i = 0; i < 10; i++)
        {
            var link = i;
            Bus.Register(new Link(
                intent => ReferenceEquals(intent.TargetPlayer, Alice) && order.Count == link,
                intent =>
                {
                    order.Add(link);
                    if (link < 9) DamageFunnel.Deal(Alice, 1, Bob);
                    return null;
                }, oneShot: true, $"link {i}", cancels: true));
        }

        DamageFunnel.Deal(Alice, 1, Bob).Should().Be(0);

        order.Should().Equal(Enumerable.Range(0, 10));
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
        Bus.Register(throwing);
        Bus.Register(last);
        var used = new List<ReplacementBus.Spent>();
        Bus.UsedSince = used;

        Action act = () => Bus.Apply(new DamageIntent(Bob, 1, TargetPlayer: Alice));

        act.Should().Throw<InvalidOperationException>().WithMessage("boom");
        Bus.Registered<DamageIntent>().Should().Equal(first, throwing, last);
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

    // CR 732.1. A cost being paid holds what it used up, and takes it back.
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
}
