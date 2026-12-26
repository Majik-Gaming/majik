using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Mana;

/// <summary>A set of types of mana: the five colors and colorless (CR 106.1b).</summary>
[Flags]
internal enum ManaTypes : byte
{
    None = 0,
    White = 1,
    Blue = 2,
    Black = 4,
    Red = 8,
    Green = 16,
    Colorless = 32,
    Colors = White | Blue | Black | Red | Green,
}

/// <summary>
/// CR 106.7 — the one judge of the types of mana a permanent, or the lands in a scope, could
/// produce: what each mana ability the permanent has now would make if it resolved now,
/// whether or not it can be activated (a tapped permanent, an unpayable cost and an
/// activation restriction are not asked), with mana replacements applied and not committed.
/// A triggered mana ability of another permanent is not an ability of the land (CR 605.1b).
///
/// <para>Abilities that read what other lands could produce read each other, so the answer is
/// the least fixed point: every scope starts empty and is read again until nothing changes.
/// Sets only grow, so it ends, and lands that only look at each other produce nothing.</para>
/// </summary>
internal static class ManaCouldProduce
{
    private const int Scopes = 4; // the values of ReflectedLands
    private const int Classes = 3; // every land, the basic ones, the Gates
    private const int Types = 6;

    // What one seat's lands of one class make: the types made outright, then, for each scope
    // one of them reads and each type it reads there, what it makes when that type is there.
    private const int Summary = 1 + Scopes * Types;

    /// <summary>What <paramref name="permanent"/> could produce.</summary>
    public static ManaTypes Of(Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        if ((permanent.Controller ?? permanent.Owner) is not { Game: { } game } controller) return ManaTypes.None;
        var types = ManaTypes.None;
        foreach (var ability in EffectiveManaAbilities.For(permanent, game.Services.Effects, controller))
        {
            var made = ability is ManaAbility { Reflects: { } reflects }
                ? (Of(controller, reflects.Lands, reflects.ColorsOnly) & TypesOf(ability.ManaGenerated)) != 0
                : ability is not ManaAbility { ConditionIsOutput: true } gated || gated.OutputConditionHolds();
            if (made) types |= AfterReplacements(game, ability, permanent, controller);
        }

        return types;
    }

    /// <summary>What the lands of <paramref name="scope"/>, seen by <paramref name="you"/>,
    /// could produce; only the colors of it when <paramref name="colorsOnly"/>.</summary>
    public static ManaTypes Of(Player you, ReflectedLands scope, bool colorsOnly)
    {
        ArgumentNullException.ThrowIfNull(you);
        var types = Solve(you, scope, stopAt: ManaTypes.None, unavailable: null);
        return colorsOnly ? types & ManaTypes.Colors : types;
    }

    /// <summary>Whether <paramref name="type"/> is in what the lands of
    /// <paramref name="scope"/> could produce for <paramref name="you"/>, leaving out the
    /// permanents a payment in progress has already removed.</summary>
    internal static bool Has(Player you, ReflectedLands scope, ManaTypes type, IReadOnlySet<ICard>? unavailable) =>
        (Solve(you, scope, type, unavailable) & type) != 0;

    internal static ManaTypes TypesOf(ManaCost mana)
    {
        var types = ManaTypes.None;
        if (mana.White > 0) types |= ManaTypes.White;
        if (mana.Blue > 0) types |= ManaTypes.Blue;
        if (mana.Black > 0) types |= ManaTypes.Black;
        if (mana.Red > 0) types |= ManaTypes.Red;
        if (mana.Green > 0) types |= ManaTypes.Green;
        // A mana that is made is never generic: what is not colored is {C}.
        if (mana.Generic > 0) types |= ManaTypes.Colorless;
        return types;
    }

    private static ManaTypes Solve(Player you, ReflectedLands scope, ManaTypes stopAt, IReadOnlySet<ICard>? unavailable)
    {
        if (you.Game is not { } game) return ManaTypes.None;
        var seats = game.Players.Count;
        var search = new Search(game, stackalloc byte[seats * Scopes], stackalloc byte[seats * Classes * Summary],
            unavailable);
        return search.Solve(you, scope, stopAt);
    }

    // CR 614.1a, 616.1 — every order's result counts: any of them could be produced.
    private static ManaTypes AfterReplacements(Game.Game game, IManaAbility ability, Permanent source, Player controller)
    {
        var mana = DampingSphereCappedManaAbility.ApplyReplacement(ability, ability.ManaGenerated);
        if (mana.IsZero) return ManaTypes.None;
        if (!game.Services.Replacements.Has<ManaAddition>()) return TypesOf(mana);
        var types = ManaTypes.None;
        foreach (var outcome in ManaEventGraph.Outcomes(controller, source, mana, controller))
            types |= TypesOf(outcome.Final);
        return types;
    }

    // One question. Each seat's lands are looked at once, into its summaries; the fixed point
    // is then found over bit masks alone. _values[seat * Scopes + scope] is what that seat's
    // scope could produce so far; _asked marks the ones the question needs.
    private ref struct Search(Game.Game game, Span<byte> values, Span<byte> summaries, IReadOnlySet<ICard>? unavailable)
    {
        private readonly Span<byte> _values = values;
        private readonly Span<byte> _summaries = summaries;
        private ulong _asked;
        private uint _scanned;
        private bool _grew;

        public ManaTypes Solve(Player you, ReflectedLands scope, ManaTypes stopAt)
        {
            var wanted = -1;
            for (var seat = 0; seat < game.Players.Count; seat++)
                if (ReferenceEquals(game.Players[seat], you)) wanted = seat * Scopes + (int)scope;
            if (wanted < 0) return ManaTypes.None;
            _asked = 1UL << wanted;
            bool changed;
            do
            {
                changed = false;
                _grew = false;
                for (var query = 0; query < _values.Length; query++)
                {
                    if ((_asked & (1UL << query)) == 0) continue;
                    var found = Answer(query, query == wanted ? stopAt : ManaTypes.None);
                    if (query == wanted && (found & (byte)stopAt) != 0) return (ManaTypes)found;
                    if (found == _values[query]) continue;
                    _values[query] = found;
                    changed = true;
                }
            }
            while (changed || _grew);

            return (ManaTypes)_values[wanted];
        }

        private byte Answer(int query, ManaTypes stopAt)
        {
            var mine = query / Scopes;
            var you = game.Players[mine];
            var scope = (ReflectedLands)(query % Scopes);
            var lands = scope switch { ReflectedLands.BasicYouControl => 1, ReflectedLands.GateYouControl => 2, _ => 0 };
            var found = 0;
            for (var seat = 0; seat < game.Players.Count; seat++)
            {
                if (scope == ReflectedLands.OpponentControls
                        ? seat == mine || !game.AreOpponents(you.Id, game.Players[seat].Id)
                        : seat != mine)
                    continue;
                if ((_scanned & (1u << seat)) == 0 && Scan(seat, lands, stopAt)) return (byte)stopAt;
                var summary = _summaries.Slice((seat * Classes + lands) * Summary, Summary);
                found |= summary[0];
                for (var read = 0; read < Scopes; read++)
                {
                    int there = _values[seat * Scopes + read];
                    for (var type = 0; there != 0; type++, there >>= 1)
                        if ((there & 1) != 0) found |= summary[1 + read * Types + type];
                }
            }

            return (byte)found;
        }

        // Sums up a seat's lands. True, leaving the summary unfinished, when a land of the
        // class asked for makes a type of stopAt outright: the question is answered.
        private bool Scan(int seat, int wantedLands, ManaTypes stopAt)
        {
            var player = game.Players[seat];
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Permanent land || unavailable?.Contains(land) == true
                    || !CurrentCharacteristics.HasType(land, CardType.Land))
                    continue;
                // Bit n: the land is of class n.
                var classes = 1
                    | (land.HasEffectiveSupertype(CardSupertype.Basic) ? 2 : 0)
                    | (CurrentCharacteristics.HasSubtype(land, CardSubtype.Gate) ? 4 : 0);
                var controller = land.Controller ?? player;
                var abilities = EffectiveManaAbilities.For(land, game.Services.Effects, controller);
                for (var a = 0; a < abilities.Count; a++)
                {
                    var ability = abilities[a];
                    var concrete = ability as ManaAbility;
                    if (concrete is { Reflects: { } reflects })
                    {
                        var query = seat * Scopes + (int)reflects.Lands;
                        if ((_asked & (1UL << query)) == 0)
                        {
                            _asked |= 1UL << query;
                            _grew = true;
                        }

                        var reads = TypesOf(ability.ManaGenerated);
                        if (reflects.ColorsOnly) reads &= ManaTypes.Colors;
                        var makes = AfterReplacements(game, ability, land, controller);
                        for (var type = 0; type < Types; type++)
                            if (((int)reads & (1 << type)) != 0) Add(seat, classes, 1 + (int)reflects.Lands * Types + type, makes);
                    }
                    else if (concrete is not { ConditionIsOutput: true } || concrete.OutputConditionHolds())
                    {
                        var makes = AfterReplacements(game, ability, land, controller);
                        if ((classes & (1 << wantedLands)) != 0 && (makes & stopAt) != 0) return true;
                        Add(seat, classes, 0, makes);
                    }
                }
            }

            _scanned |= 1u << seat;
            return false;
        }

        private readonly void Add(int seat, int classes, int slot, ManaTypes types)
        {
            for (var lands = 0; lands < Classes; lands++)
                if ((classes & (1 << lands)) != 0) _summaries[(seat * Classes + lands) * Summary + slot] |= (byte)types;
        }
    }
}
