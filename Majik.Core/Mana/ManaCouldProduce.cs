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
    private const int Scopes = 4;

    /// <summary>What <paramref name="permanent"/> could produce.</summary>
    public static ManaTypes Of(Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        if ((permanent.Controller ?? permanent.Owner)?.Game is not { } game) return ManaTypes.None;
        var search = new Search(game, stackalloc byte[game.Players.Count * Scopes], payer: null, unavailable: null);
        return search.Of(permanent);
    }

    /// <summary>What the lands of <paramref name="scope"/>, seen by <paramref name="you"/>,
    /// could produce; only the colors of it when <paramref name="colorsOnly"/>.</summary>
    public static ManaTypes Of(Player you, ReflectedLands scope, bool colorsOnly)
    {
        ArgumentNullException.ThrowIfNull(you);
        if (you.Game is not { } game) return ManaTypes.None;
        var search = new Search(game, stackalloc byte[game.Players.Count * Scopes], payer: null, unavailable: null);
        var types = search.Solve(you, scope, stopAt: ManaTypes.None);
        return colorsOnly ? types & ManaTypes.Colors : types;
    }

    /// <summary>Whether <paramref name="type"/> is in what the lands of
    /// <paramref name="scope"/> could produce for <paramref name="you"/>, leaving out the
    /// permanents a payment in progress has already removed.</summary>
    internal static bool Has(Player you, ReflectedLands scope, ManaTypes type, IReadOnlySet<ICard>? unavailable)
    {
        if (you.Game is not { } game) return false;
        var search = new Search(game, stackalloc byte[game.Players.Count * Scopes], payer: null, unavailable);
        return (search.Solve(you, scope, type) & type) != 0;
    }

    /// <summary>Whether what the lands of <paramref name="scope"/> could produce for
    /// <paramref name="you"/> depends on a land <paramref name="you"/> control, which your own
    /// payment can remove: an opponent's Exotic Orchard reads yours.</summary>
    internal static bool ReadsLandsOf(Player you, ReflectedLands scope)
    {
        if (you.Game is not { } game) return false;
        var search = new Search(game, stackalloc byte[game.Players.Count * Scopes], you, unavailable: null);
        search.Solve(you, scope, stopAt: ManaTypes.None);
        return search.ReadPayersLands;
    }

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

    // One question: values[seat * Scopes + scope] is what that seat's scope could produce so
    // far; _asked marks the ones the question needs.
    private ref struct Search(Game.Game game, Span<byte> values, Player? payer, IReadOnlySet<ICard>? unavailable)
    {
        private readonly Span<byte> _values = values;
        private ulong _asked;
        private bool _changed;

        public bool ReadPayersLands { get; private set; }

        public ManaTypes Solve(Player you, ReflectedLands scope, ManaTypes stopAt)
        {
            var wanted = Index(you, scope);
            if (wanted < 0) return ManaTypes.None;
            _asked = 1UL << wanted;
            do
            {
                _changed = false;
                Update();
            }
            while (_changed && (stopAt == ManaTypes.None || (_values[wanted] & (byte)stopAt) == 0));
            return (ManaTypes)_values[wanted];
        }

        public ManaTypes Of(Permanent permanent)
        {
            ManaTypes types;
            do
            {
                _changed = false;
                Update();
                types = Made(permanent);
            }
            while (_changed);
            return types;
        }

        private void Update()
        {
            // A question raised in this pass sets _changed, so it is answered in the next.
            for (var query = 0; query < _values.Length; query++)
            {
                if ((_asked & (1UL << query)) == 0) continue;
                var found = (byte)Union(game.Players[query / Scopes], (ReflectedLands)(query % Scopes));
                if (found == _values[query]) continue;
                _values[query] = found;
                _changed = true;
            }
        }

        private int Index(Player you, ReflectedLands scope)
        {
            var players = game.Players;
            for (var seat = 0; seat < players.Count; seat++)
                if (ReferenceEquals(players[seat], you)) return seat * Scopes + (int)scope;
            return -1;
        }

        // What another reflecting ability reads, as far as it is known now.
        private ManaTypes Read(Player you, ReflectedLands scope)
        {
            var query = Index(you, scope);
            if (query < 0) return ManaTypes.None;
            if ((_asked & (1UL << query)) == 0)
            {
                _asked |= 1UL << query;
                _changed = true;
            }

            return (ManaTypes)_values[query];
        }

        private ManaTypes Union(Player you, ReflectedLands scope)
        {
            var types = ManaTypes.None;
            var players = game.Players;
            for (var seat = 0; seat < players.Count; seat++)
            {
                var player = players[seat];
                var mine = ReferenceEquals(player, you);
                if (scope == ReflectedLands.OpponentControls
                        ? mine || !game.AreOpponents(you.Id, player.Id)
                        : !mine)
                    continue;
                var cards = player.Zones.Battlefield.CardsView;
                for (var i = 0; i < cards.Count; i++)
                {
                    if (cards[i] is not Permanent land || unavailable?.Contains(land) == true
                        || !CurrentTypes.HasType(land, CardType.Land))
                        continue;
                    if (scope == ReflectedLands.BasicYouControl && !land.HasEffectiveSupertype(CardSupertype.Basic))
                        continue;
                    if (scope == ReflectedLands.GateYouControl && !CurrentTypes.HasSubtype(land, CardSubtype.Gate))
                        continue;
                    if (ReferenceEquals(player, payer)) ReadPayersLands = true;
                    types |= Made(land);
                }
            }

            return types;
        }

        // What one permanent could produce, its reflecting abilities reading what is known now.
        private ManaTypes Made(Permanent permanent)
        {
            var controller = permanent.Controller ?? permanent.Owner;
            if (controller is null) return ManaTypes.None;
            var abilities = EffectiveManaAbilities.For(permanent, game.Services.Effects, controller);
            var types = ManaTypes.None;
            for (var i = 0; i < abilities.Count; i++)
            {
                var ability = abilities[i];
                var concrete = ability as ManaAbility;
                if (concrete is { Reflects: { } reflects })
                {
                    var read = Read(controller, reflects.Lands);
                    if (reflects.ColorsOnly) read &= ManaTypes.Colors;
                    if ((read & TypesOf(ability.ManaGenerated)) == 0) continue;
                }
                else if (concrete is { ConditionIsOutput: true } && !concrete.OutputConditionHolds())
                {
                    continue;
                }

                types |= AfterReplacements(ability, permanent, controller, ability.ManaGenerated);
            }

            return types;
        }

        // CR 614.1a, 616.1 — every order's result counts: any of them could be produced.
        private ManaTypes AfterReplacements(IManaAbility ability, Permanent source, Player controller, ManaCost mana)
        {
            mana = DampingSphereCappedManaAbility.ApplyReplacement(ability, mana);
            if (mana.IsZero) return ManaTypes.None;
            if (!game.Services.Replacements.Has<ManaAddition>()) return TypesOf(mana);
            var types = ManaTypes.None;
            foreach (var outcome in ManaEventGraph.Outcomes(controller, source, mana, controller))
                types |= TypesOf(outcome.Final);
            return types;
        }
    }
}
