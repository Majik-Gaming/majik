using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    public sealed partial record SpellCast
    {
        internal bool SaysBothColors { get; init; }

        internal override string? PrintedSourceReference =>
            (TargetsAtCast as AnnouncedTargetTest.Matching)?.Source?.PrintedReference
            ?? (ManaValue as ManaValueTest.EqualsCounters)?.PrintedReference;

        internal enum TargetCardinality
        {
            Any,
            OneOrMore,
            Only,
            OnlyASingle,
        }

        internal abstract record AnnouncedTargetTest
        {
            internal sealed record None : AnnouncedTargetTest;
            internal sealed record OneOrMoreWithCount : AnnouncedTargetTest;

            /// <summary>CR 115.9b–c, 601.2i, 603.2c: test a cast once against the current objects it targets.
            /// "Only" limits their distinct identities, including choices across several clauses.</summary>
            internal sealed record Matching(ObjectFilter? Permanent, TriggerPlayer? Player, TargetCardinality Cardinality,
                Affected.ThisObject? Source) : AnnouncedTargetTest
            {
                internal bool Matches(Spell spell, Permanent? source, Player you)
                {
                    var count = spell.ChosenTargets.Count;
                    if (count == 0) return false;
                    if (Cardinality is TargetCardinality.Only or TargetCardinality.OnlyASingle)
                    {
                        var first = spell.AnnouncedTargetAt(0);
                        for (var i = 1; i < count; i++)
                        {
                            var next = spell.AnnouncedTargetAt(i);
                            if (!SameIdentity(first, next)) return false;
                        }

                        return MatchesAnnounced(first, source, you);
                    }

                    for (var i = 0; i < count; i++)
                        if (MatchesAnnounced(spell.AnnouncedTargetAt(i), source, you)) return true;
                    return false;
                }

                private bool MatchesAnnounced(HeldTarget target, Permanent? source, Player you)
                {
                    if (Source is not null)
                        return source is { IsPresentOnBattlefield: true } && target.Object is { } reference
                            && TrackedObject.StillNames(source, reference);
                    return MatchesTarget(target.Chosen as Player ?? (object?)target.CurrentPermanent, source, you);
                }

                internal bool MatchesTarget(object? target, Permanent? source, Player you) => target switch
                {
                    Permanent { IsPresentOnBattlefield: true } permanent =>
                        (Source is not null && ReferenceEquals(source, permanent))
                        || (Permanent is { } filter && LiveDefinition.Matches(filter,
                            new LiveScope(source, you, permanent.ActiveEffects) { AtDeclaration = true }, permanent)),
                    Player { HasLost: false } player => Player switch
                    {
                        TriggerPlayer.You => ReferenceEquals(you, player),
                        TriggerPlayer.AnOpponent => !ReferenceEquals(you, player)
                            && you.Game?.AreOpponents(you.Id, player.Id) != false,
                        TriggerPlayer.APlayer => true,
                        _ => false,
                    },
                    _ => false,
                };

                private static bool SameIdentity(HeldTarget first, HeldTarget next) =>
                    first.Object is { } card ? next.Object == card
                    : first.StackObject is { } stack ? next.StackObject == stack
                    : ReferenceEquals(first.Chosen, next.Chosen);
            }
        }
    }
}
