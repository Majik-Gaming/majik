using System.Collections.Immutable;
using Majik.Core.Players;
using Majik.Core.Tokens;

namespace Majik.Core.Effects;

/// <summary>One kind and quantity within a creation, in printed order (CR 701.7a).</summary>
public readonly record struct TokenCreationPart(TokenFactory.TokenSpec Spec, int Count, bool EntersTapped = false);

/// <summary>One creation for one player (CR 701.7a, 614.16). The first kind and its quantity are inline,
/// so creating any number of just one kind needs no collection.</summary>
public sealed record TokenCreationIntent : IReplaceableEvent
{
    private sealed record Kinds(TokenFactory.TokenSpec First, ImmutableArray<TokenCreationPart> Rest);

    // A singleton holds its spec directly. Only a creation of several kinds needs a container.
    private object _kinds;

    public TokenCreationIntent(Player Controller, TokenFactory.TokenSpec Spec, int Count)
    {
        this.Controller = Controller;
        _kinds = Spec;
        this.Count = Count;
    }

    public Player Controller { get; init; }
    public int Count { get; init; }
    public TokenFactory.TokenSpec Spec
    {
        get => _kinds is Kinds kinds ? kinds.First : (TokenFactory.TokenSpec)_kinds;
        init => _kinds = _kinds is Kinds kinds ? kinds with { First = value } : value;
    }

    public void Deconstruct(out Player controller, out TokenFactory.TokenSpec spec, out int count) =>
        (controller, spec, count) = (Controller, Spec, Count);

    // CR 614.16: a resolving spell or ability, or a replacement that creates tokens.
    public bool ByEffect { get; init; } = true;
    public bool EntersTapped { get; init; }
    public ImmutableArray<TokenCreationPart> Additional
    {
        get => _kinds is Kinds kinds ? kinds.Rest : [];
        init => _kinds = value.IsDefaultOrEmpty ? Spec : new Kinds(Spec, value);
    }
    public int PartCount => 1 + Additional.Length;

    public int TotalCount
    {
        get
        {
            var count = Math.Max(0, Count);
            foreach (var part in Additional) count = checked(count + Math.Max(0, part.Count));
            return count;
        }
    }

    public TokenCreationPart PartAt(int index) => index == 0
        ? new(Spec, Count, EntersTapped)
        : Additional[index - 1];

    internal TokenCreationIntent Multiply(int factor)
    {
        if (Additional.IsEmpty) return this with { Count = checked(Count * factor), ByEffect = true };
        var parts = ImmutableArray.CreateBuilder<TokenCreationPart>(Additional.Length);
        foreach (var part in Additional) parts.Add(part with { Count = checked(part.Count * factor) });
        return this with { Count = checked(Count * factor), Additional = parts.MoveToImmutable(), ByEffect = true };
    }

    public bool Equals(TokenCreationIntent? other) =>
        ReferenceEquals(this, other) || other is not null && Controller == other.Controller && Spec == other.Spec
        && Count == other.Count && EntersTapped == other.EntersTapped && ByEffect == other.ByEffect
        && Additional.AsSpan().SequenceEqual(other.Additional.AsSpan());

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Controller);
        hash.Add(Spec);
        hash.Add(Count);
        hash.Add(EntersTapped);
        hash.Add(ByEffect);
        foreach (var part in Additional) hash.Add(part);
        return hash.ToHashCode();
    }

    // CR 616.1: different sequences of replacements can produce the same simultaneous entrants.
    internal object CompletedOutcome() => new Outcome(this);

    private sealed class Outcome(TokenCreationIntent intent) : IEquatable<Outcome>
    {
        private readonly Player _controller = intent.Controller;
        private readonly Dictionary<(TokenFactory.TokenSpec Spec, bool Tapped), int> _counts = Counts(intent);

        private static Dictionary<(TokenFactory.TokenSpec, bool), int> Counts(TokenCreationIntent intent)
        {
            var counts = new Dictionary<(TokenFactory.TokenSpec, bool), int>();
            for (var i = 0; i < intent.PartCount; i++)
            {
                var (spec, count, tapped) = intent.PartAt(i);
                if (count <= 0) continue;
                var key = (spec, tapped);
                counts[key] = checked(counts.GetValueOrDefault(key) + count);
            }
            return counts;
        }

        public bool Equals(Outcome? other) => other is not null && _controller == other._controller
            && _counts.Count == other._counts.Count
            && _counts.All(part => other._counts.GetValueOrDefault(part.Key) == part.Value);

        public override bool Equals(object? obj) => obj is Outcome other && Equals(other);

        public override int GetHashCode()
        {
            var parts = 0;
            foreach (var part in _counts) parts = unchecked(parts + part.GetHashCode());
            return HashCode.Combine(_controller, parts);
        }
    }

    Player? IReplaceableEvent.AffectedPlayer => Controller;

    string IReplaceableEvent.Outcome
    {
        get
        {
            if (!Additional.IsEmpty)
            {
                // Kinds with one name (two different Phyrexian Wurms) are counted together.
                var names = Enumerable.Range(0, PartCount).Select(PartAt).Where(part => part.Count > 0)
                    .GroupBy(part => TokenName(part.Spec), part => part.Count)
                    .Select(kind => (Name: kind.Key, Count: kind.Sum()))
                    .Select(kind => $"{kind.Count} {kind.Name}{(kind.Count == 1 ? "" : "s")}").ToArray();
                if (names.Length > 0) return $"{string.Join(" and ", names)} are created";
            }
            return Count > 0 ? $"{Count} {TokenName(Spec)}{(Count == 1 ? " is" : "s are")} created"
                : ((IReplaceableEvent)this).CancelledOutcome;
        }
    }

    string IReplaceableEvent.CancelledOutcome => Additional.IsEmpty ? $"no {TokenName(Spec)}s are created" : "no tokens are created";

    // CR 111.4 — an unstated name already ends in "Token", and a copy of such a token states it (CR 707.2).
    private static string TokenName(TokenFactory.TokenSpec spec) =>
        spec.Name.EndsWith("Token", StringComparison.Ordinal) ? spec.Name : $"{spec.Name} token";

    int IReplaceableEvent.Preference => TotalCount;
}
