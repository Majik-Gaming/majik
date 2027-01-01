using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>"Creatures you control": the permanents the filter picks as the effect
    /// resolves, and no others; one that enters later is not affected (CR 611.2c).
    /// The filter is read from the characteristics view, so it holds no runtime-bound
    /// selector: a definition is data shared by every game.
    /// <para><paramref name="distributive"/> is how it is said, not what it picks: "each creature you control" for "creatures
    /// you control". <paramref name="sourceReference"/> is the spelling a group that names its own card uses for it
    /// ("this creature and each other creature with the same name as it").</para></summary>
    public sealed record Each : Affected
    {
        public Each(Selector filter, bool distributive = false, string? sourceReference = null)
        {
            ArgumentNullException.ThrowIfNull(filter);
            if (!filter.ReadsCharacteristicsView && filter is not TriggeringPlayerPermanentSelector)
                throw new ArgumentException(
                    "A definition holds a selector read from the characteristics view (Selector.Permanents, Source, AttachedTo): "
                    + "a runtime-bound selector is not data.", nameof(filter));
            Filter = filter;
            Distributive = distributive;
            SourceReference = sourceReference;
        }

        public Selector Filter { get; }

        /// <summary>The mana value the group's permanents are held to, beside <see cref="Filter"/>; null for any.</summary>
        public ManaValueBound? ManaValue { get; init; }

        /// <summary>"... defending player controls": only the permanents of the player the firing's attack was against
        /// (CR 508.5, 508.5a). With no such player, or one who has left, the group is empty (CR 800.4a).</summary>
        public bool OfDefendingPlayer { get; init; }

        /// <summary>Whether the group includes this permanent in the current position, of a spell <paramref name="caster"/> casts
        /// or an ability of <paramref name="source"/>. A bound of X is not known before the announcement, so it does not narrow
        /// the answer. A group of the defending player's needs <paramref name="defender"/>, and is empty without one.</summary>
        public bool Includes(Permanent permanent, Players.Player caster, Permanent? source = null, Players.Player? defender = null) =>
            Filter is not TriggeringPlayerPermanentSelector
            && (!OfDefendingPlayer || IsOfDefender(permanent, defender))
            && LiveDefinition.Picks(Filter, new LiveScope(source, caster, null), permanent)
            && (ManaValue?.Known(source) is not { } known || Within(permanent, known));

        /// <summary>Whether the group of <paramref name="waiting"/>, a spell or ability on the stack, includes this permanent. Its X
        /// is announced (CR 601.2b, 602.2b), and its source, which may have been the cost, is read as it last was (CR 113.7a,
        /// 608.2h).</summary>
        internal bool IncludesFor(IStackObject waiting, Permanent permanent)
        {
            if (Filter is TriggeringPlayerPermanentSelector eventGroup)
                return waiting is TriggeredAbility firing && eventGroup.Matches(permanent, firing.TriggeringPlayer);
            if (OfDefendingPlayer && !IsOfDefender(permanent, (waiting as TriggeredAbility)?.DefendingPlayer)) return false;
            var (source, named, x) = waiting switch
            {
                ActivatedAbility activation => (activation.Source as Permanent, activation.SourceObject, activation.AnnouncedX),
                TriggeredAbility trigger => (trigger.Source as Permanent, trigger.SourceObject, null),
                Spells.Spell spell => (null, (ObjectRef?)null, spell.ChosenX),
                _ => default,
            };
            return LiveDefinition.Picks(Filter, new LiveScope(source, waiting.Controller, null) { SourceObject = named }, permanent)
                && (ManaValue?.KnownOnTheStack(source, named, x) is not { } known || Within(permanent, known));
        }

        /// <summary>Whether the group of <paramref name="entrant"/>'s own ability would include it, asked before it enters.</summary>
        internal bool IncludesItsSource(Permanent entrant, Players.Player controller) =>
            !OfDefendingPlayer && Filter is ZoneSelector { Filter: var filter }
            && LiveDefinition.Matches(filter, new LiveScope(entrant, controller, null), entrant)
            && (ManaValue?.Value.Printed is not { } printed || Within(entrant, printed));

        /// <summary>Whether the group of a spell <paramref name="caster"/> would cast now has any permanent, at this
        /// <paramref name="x"/>.</summary>
        internal bool PicksAny(Players.Player caster, int x, Func<Permanent, bool>? also = null)
        {
            if (OfDefendingPlayer) return false;
            var scope = new LiveScope(null, caster, null);
            var bound = ManaValue is { } held ? held.Value.Printed ?? x : 0;
            foreach (var player in scope.Players)
                foreach (var card in player.Zones.Battlefield.CardsView)
                    if (card is Permanent permanent && LiveDefinition.Picks(Filter, scope, permanent)
                        && (ManaValue is null || Within(permanent, bound)) && (also is null || also(permanent)))
                        return true;
            return false;
        }

        private static bool IsOfDefender(Permanent permanent, Players.Player? defender) =>
            defender is { HasLost: false } && ReferenceEquals(permanent.Controller, defender);

        private bool Within(Permanent permanent, int bound) => ManaValue!.Admits(permanent.GetEffectiveManaValue(), bound);

        /// <summary>"Each ...": the subject is singular, and its verb is "gets", not "get".</summary>
        public bool Distributive { get; }

        /// <summary>The printed reference to the source, in a group that names it.</summary>
        public string? SourceReference { get; }

        internal override string? SelfWords =>
            SourceReference ?? (ManaValue?.Value as QuantityDef.SourceCounters)?.PrintedReference;

        internal override string? DeclarationWords(IRenderer renderer) => Distributive
            ? AffectedGroupFamily.PrintInstructionGroup(this)
            : Filter is ZoneSelector group ? AffectedGroupFamily.PrintDeclarationGroup(group.Filter) : null;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Filter is TriggeringPlayerPermanentSelector eventGroup)
                return writer.Using("Majik.Core.Targeting", writer.Using("Majik.Core.Cards.Types",
                    $"new Affected.Each(new TriggeringPlayerPermanentSelector(CardType.{eventGroup.Type}))"));
            if (Filter is not ZoneSelector { Zone: Zones.ZoneType.Battlefield, Filter: var held }
                || Filter != Selector.Permanents(held) || writer.Filter(held) is not { } filter) return null;
            var each = Distributive ? ", distributive: true" : "";
            var source = SourceReference is null ? "" : $", sourceReference: {writer.Self(SourceReference)}";
            var members = new List<string>(2);
            if (ManaValue is { } mana)
            {
                if (mana.SourceIn(writer) is not { } value) return null;
                members.Add($"ManaValue = {value}");
            }
            if (OfDefendingPlayer) members.Add("OfDefendingPlayer = true");
            var bound = members.Count == 0 ? "" : $" {{ {string.Join(", ", members)} }}";
            return writer.Using("Majik.Core.Targeting", $"new Affected.Each(Selector.Permanents({filter}){each}{source}){bound}");
        }

        // The selector already specifies whether a creature is required. A bare creature subtype
        // also describes kindred permanents (CR 109.2, 205.3m); a P/T change waits if necessary (CR 208.3a).
        internal override bool OnlyWhileACreature => false;

        internal override bool ReadsEntryHistory(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Filter is ZoneSelector { Filter.ReadsEntryHistory: true };

        internal override IEnumerable<Permanent> Foreseen(Abilities.ActivatedAbility activation, Game.GameContext game)
        {
            if (OfDefendingPlayer || game.Self.Game?.Services.Effects is not { } effects) return [];
            var source = activation.Source as Permanent;
            var scope = new LiveScope(source, game.Self, effects);
            var known = ManaValue?.Known(source);
            return game.AllPlayers.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Where(permanent => LiveDefinition.Picks(Filter, scope, permanent)
                    && (known is not { } number || Within(permanent, number)));
        }

        /// <remarks>Every group a definition picks is picked here, so phasing, when the engine has it, needs its one check here:
        /// a phased-out permanent is treated as though it does not exist (702.26b of the phasing rules; written without a
        /// citation marker so the rules map does not count phasing, which the engine does not model, as implemented).</remarks>
        internal override IReadOnlyList<object> Resolve(EffectContext context) => Resolve(context, context.Controller);

        internal IReadOnlyList<object> Resolve(EffectContext context, Players.Player relativeTo)
        {
            if (Filter is TriggeringPlayerPermanentSelector eventGroup)
                return eventGroup.ControlledPermanents(context.Resolution.TriggeringPlayer);
            // What the source was attached to when it has left is what "enchanted creature" names (CR 608.2h).
            // Which objects are affected is fixed now, once (CR 611.2c), from the characteristics they have now.
            var scope = context.PermanentScope with { You = relativeTo };
            var picked = scope.Players
                .SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Where(permanent => LiveDefinition.Picks(Filter, scope, permanent));
            if (OfDefendingPlayer)
            {
                var defender = context.Resolution.DefendingPlayer;
                picked = picked.Where(permanent => IsOfDefender(permanent, defender));
            }
            if (ManaValue is { } held)
            {
                var bound = held.Value.Evaluate(context);
                picked = picked.Where(permanent => Within(permanent, bound));
            }
            return [.. picked];
        }
    }
}
