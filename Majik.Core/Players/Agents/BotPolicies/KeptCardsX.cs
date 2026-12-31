using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>"Look at twice X cards … put X of them into your hand": the largest payable X that costs the caster at most half
/// of its life and half of its library (CR 107.3a, 601.2b, 704.5a-b). It is the X <see cref="HoldEmptyKeptCards"/> judges
/// the cast with.</summary>
internal sealed class KeptCardsX() : XChoice(13, 13)
{
    internal override int? Choose(in XQuestion question) => question.Activation is { } activation
        ? TopSelection.ActivationX(question.Game, activation)
        : question.Definition is { Effect: { } effect } spell && LookOf(effect) is { ReadsAnnouncedX: true }
            ? WorthwhileX(question.Game, question.Source, spell, question.Alternative, null) : null;

    internal static int WorthwhileX(GameContext game, ICard card, SpellDefinition spell, IAlternativeCost? alternative,
        IReadOnlyList<IAdditionalCost>? additional)
    {
        var self = game.Self;
        return AimedByXPolicy.FindX(game, card, spell, alternative, additional, fixedX: null, x =>
        {
            var probe = new LibraryTakeProbe(self, card, x, game, []);
            return -2 * spell.Effect!.LifeChange(probe, self) <= self.LifeTotal
                && 2 * spell.Effect.CardsTakenFromLibrary(probe, self) <= self.Zones.Library.Count;
        }) ?? 0;
    }

    internal static EffectDef.LookAssignments? LookOf(EffectDef? effect) => effect as EffectDef.LookAssignments
        ?? (effect as EffectDef.Sequence)?.Steps.OfType<EffectDef.LookAssignments>().FirstOrDefault();
}
