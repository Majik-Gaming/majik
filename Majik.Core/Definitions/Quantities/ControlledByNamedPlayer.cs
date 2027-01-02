using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    internal enum CountedPlayer
    {
        ThatPlayer,
        ThatOpponent,
        AttackedPlayer,
        TurnPlayer,
        They,
    }

    /// <summary>The permanents the player named by the event controls when the instruction is applied (CR 608.2h, 800.4i).</summary>
    internal sealed record ControlledByNamedPlayer(Quantity Permanents, CountedPlayer Who) : QuantityDef
    {
        internal override int Evaluate(EffectContext context) =>
            Measure(context.Source, context.Resolution.SourceObject, context.Resolution.TriggeringPlayer);

        internal int Measure(Permanent? source, ObjectRef? sourceObject, Player? named)
        {
            if (named is null) return 0;
            if (!named.HasLost) return LiveDefinition.Evaluate(Permanents, new LiveScope(source, named, source?.ActiveEffects));
            return named.Memory.BattlefieldOf(named.Ref) is { } last
                ? Permanents.Evaluate(new EffectScope(last, sourceObject ?? default, named.Ref), sourceObject ?? default) : 0;
        }

        internal override int? ForecastFromFiring(Abilities.TriggeredAbility firing) =>
            Measure(firing.Source as Permanent, firing.SourceObject, firing.TriggeringPlayer);

        internal override string? CountedNoun(bool plural) => NamedPlayerCountWords.Print(this, plural);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            QuantitySource.Write(Permanents, writer) is { } quantity
                ? writer.Using("Majik.Core.Layers", $"new QuantityDef.ControlledByNamedPlayer({quantity}, QuantityDef.CountedPlayer.{Who})")
                : null;
    }
}
