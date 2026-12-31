using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The words of one new effect as the whole-card games of a triggered line must play them. A slice adds one in a file of
/// its own in this folder, found by reflection, so that two slices never edit the same lines (project item
/// 355260242). It is asked only for words the games do not read already, and two that read the same words are refused.
/// </summary>
internal abstract class TriggeredEffectGame : ITriggeredPartition
{
    internal static IReadOnlyList<TriggeredEffectGame> All { get; } = TriggeredLinePartition.Discover<TriggeredEffectGame>();

    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    /// <summary>A line these words are read from, such as "When ~ enters" and the effect's words.</summary>
    internal abstract (string Trigger, string Effect) Example { get; }

    /// <summary>The words of <paramref name="effect"/> after <paramref name="trigger"/>, with <c>Own = this</c> and what
    /// they target in <c>Subject</c> ("~" when they target nothing); null when they are another effect's.</summary>
    internal abstract TriggeredWords? Read(string trigger, string effect);

    /// <summary>Puts out what the words act on beside the board and queues the choices, before the source's event.
    /// <paramref name="source"/> is the source once it is there.</summary>
    internal virtual void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) { }

    /// <summary>Puts what the words change into the state they change it from, before the ability resolves.</summary>
    internal virtual void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) { }

    /// <summary>Looks at the board each time the games do: the last look before <see cref="Check"/> is the board as the
    /// ability left it, which may be gone by then ("until end of turn").</summary>
    internal virtual void Observe(TestGame game) { }
    internal virtual void Observe(TestGame game, Snapshot seats) => Observe(game);

    internal virtual int DrawsFor(TriggeredWords words) => 0;

    /// <summary>The damage one firing deals to each seat, or null when the words deal none that this effect tells from lost life.</summary>
    internal virtual int[]? DamageTo(TestGame game, Player you, TriggeredWords words) => null;

    /// <summary>Whether a permanent the words do not name changes by what they do all the same; <see cref="Check"/> or this
    /// method asserts what it is then.</summary>
    internal virtual bool ChangesUnnamed(Permanent permanent) => false;

    internal virtual (int Power, int Toughness) UnnamedStatChange(Permanent permanent, Player you,
        IReadOnlyCollection<Permanent> named, int firings) => default;

    /// <summary>Whether the words target what <c>Subject</c> names, so that the games ask the offer and answer with it.</summary>
    internal virtual bool Aims => false;

    /// <summary>No seat's life or hand changed.</summary>
    private protected static void SameSeats(Snapshot was, Snapshot now)
    {
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Xunit.Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
            Xunit.Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }

    /// <summary>Asserts what these firings changed: every seat of <paramref name="now"/> against <paramref name="was"/>,
    /// and the <paramref name="named"/> permanents. The games assert that every other permanent is as it was.</summary>
    internal abstract void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings);

    internal static TriggeredWords? Reading(string trigger, string effect, IEnumerable<TriggeredEffectGame>? among = null)
    {
        var read = (among ?? All).Select(game => (game.Id, Words: game.Read(trigger, effect)))
            .Where(found => found.Words is not null).ToList();
        return read.Count > 1
            ? throw new InvalidOperationException($"'{effect}' is read by {string.Join(" and ", read.Select(found => found.Id))}.")
            : read.FirstOrDefault().Words;
    }
}

internal sealed partial record TriggeredWords
{
    /// <summary>The effect of a slice's own file, which checks what these words did.</summary>
    public TriggeredEffectGame? Own { get; init; }

    /// <summary>The effect's words, where <see cref="Own"/> reads them again as it arranges.</summary>
    public string? OwnWords { get; init; }

    public bool DeclinesTopTake { get; init; }

    /// <summary>Whether the own words untap, and how many lands they may untap.</summary>
    public bool Untaps { get; init; }
    public int Lands { get; init; }
}
