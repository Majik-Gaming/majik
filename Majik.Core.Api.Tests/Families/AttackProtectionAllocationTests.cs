using System.Collections;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackProtectionAllocationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void AGroupRestrictionExaminesEachPairOnceAndAnEmptyRegistryAllocatesNothing(int size)
    {
        using var game = new TestGame(carol: new(), dave: new(), erin: new(), seed: 37);
        var effects = game.Services.Effects;
        var attackers = Enumerable.Range(0, size).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        var defenders = new CountedDefenders(game.Players.Where(player => player != game.Bob));
        var fingerprint = Fingerprint();

        var (empty, emptyReads) = Measure(4);
        var emptyBytes = empty.RequireClean();
        Assert.Equal(0, emptyBytes);
        Assert.Equal(0, emptyReads);
        Assert.Equal(fingerprint, Fingerprint());

        var effect = RuleEffects.ForbidsAttackFor(Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            null, game.Alice, AttackedKinds.Player, DurationDef.UntilYourNextTurn);
        effects.Register(effect);
        var (restricted, protectedReads) = Measure(3);
        Assert.Equal(size * 4, protectedReads);
        var protectedBytes = restricted.AtMost(size * 128L);

        effects.Unregister(effect);
        var (removed, removedReads) = Measure(4);
        Assert.Equal(0, removed.RequireClean());
        Assert.Equal(0, removedReads);
        Assert.Equal(fingerprint, Fingerprint());
        output.WriteLine($"Attackers {size}, empty {emptyBytes} B / {emptyReads} pairs, restricted {protectedBytes} B / {protectedReads} pairs.");

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        void Run(int count)
        {
            foreach (var attacker in attackers)
                if (CombatDeclarationRules.DefendersFor(attacker, defenders, effects).Count != count)
                    throw new InvalidOperationException("Unexpected number of defenders.");
        }

        // The reads are those of the last pass: each pass starts its own count.
        (AllocationMeasurement.Samples Bytes, int Reads) Measure(int count)
        {
            var bytes = AllocationMeasurement.MeasureBytes(() => Run(count), () => defenders.Reads = 0);
            return (bytes, defenders.Reads);
        }
    }

    private sealed class CountedDefenders(IEnumerable<Player> players) : IReadOnlyList<object>
    {
        private readonly object[] _players = [.. players];
        internal int Reads { get; set; }
        public int Count => _players.Length;
        public object this[int index] { get { Reads++; return _players[index]; } }
        public IEnumerator<object> GetEnumerator() => ((IEnumerable<object>)_players).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _players.GetEnumerator();
    }
}
