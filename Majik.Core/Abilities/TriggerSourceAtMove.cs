using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>The source and controller at the event, read before the move for look-back abilities (CR 603.3a, 603.10a).</summary>
internal readonly record struct TriggerSourceAtMove(ObjectRef? Object, Player? Controller, Layers.DurationHistory? History);

/// <summary>CR 603.3a, 603.4. What matched at trigger time, retained until publication.</summary>
internal readonly record struct TriggerMatch(ITriggeredAbility Ability, Events.GameEvent Event,
    TriggerFiring Values, TriggerSourceAtMove Source, Cards.ObjectState? TurnLedger, int Occurrences, int AdditionalFirings);
