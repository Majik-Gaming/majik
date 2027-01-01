using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>X damage to each of a group: the engine bot's smallest X that trades best. The client's bot reads every X
/// sweep with its own search.</summary>
internal sealed class AnnouncedSweepX() : XChoice(25)
{
    internal override int? Choose(in XQuestion question) =>
        question.Activation is { Definition: ActivatedAbilityDef frame } activation
        && GroupDamageWorth.AnnouncedShapeOf(frame.Effect) is { } damage
            ? GroupDamageWorth.BestX(activation, question.Game, damage, question.Game.SuggestedActivationX ?? 0).X
            // A spell that reads X beside another amount in one sentence.
            : question is { Activation: null, Definition: { Effect: EffectDef.DealDamageTogether { ReadsAnnouncedX: true } } spell }
                ? SweepForecast.OfCast(spell, question.Game, question.Source, question.Alternative)?.Choice
                : null;
}
