using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>CR 121.6, 614.5–6, 616.1. A battlefield ability that substitutes an instruction for
/// each eligible draw. The drawer chooses whether to replace it before seeing any card.
/// The instruction uses this ability's controller as "you" and the drawer as "that player".</summary>
/// <param name="Whose">Which players' draws qualify, relative to the source's current controller.</param>
/// <param name="Instead">The instruction that replaces one draw, including any choices it makes.</param>
/// <param name="May">The question on an optional replacement. Null means the replacement is mandatory.</param>
/// <param name="While">An additional condition of the ability's source or controller.</param>
public sealed record DrawReplacementDef(TriggerPlayer Whose, EffectDef Instead, string? May = null, ConditionDef? While = null)
    : FrameDef
{
    /// <summary>The shared prompt when an optional replacement offers a choice of what to reveal.</summary>
    public const string RevealOrDrawQuestion = "Draw a card or reveal until a card of the chosen kind?";

    internal override string? SourceIn(DefinitionSourceWriter writer)
    {
        if (Instead.SourceIn(writer) is not { } instruction) return null;
        var args = May switch
        {
            null => "",
            RevealOrDrawQuestion => ", May: DrawReplacementDef.RevealOrDrawQuestion",
            _ => ", May: " + DefinitionLiterals.Literal(May),
        };
        if (While is { } condition)
        {
            if (writer.Condition(condition) is not { } written) return null;
            args += ", While: " + written;
        }
        return $"new DrawReplacementDef(TriggerPlayer.{Whose}, {instruction}{args})";
    }

    internal override void Materialize(FrameBuildContext context)
    {
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new Replacement((Permanent)context.Card, ability, this));
    }

    private sealed class Replacement(Permanent source, IAbility ability, DrawReplacementDef definition)
        : IReplacementEffect<DrawCardIntent>, IReplacementSource, ISavesFromEmptyLibrary
    {
        public ICard Source => source;
        public bool OneShot => false;
        // CR 400.7, 614.5: a source that leaves and comes back supplies a new instance of the effect.
        public object Tag => (this, source.Ref);
        public bool RequiresChoice => definition.May is not null;

        public bool Applies(DrawCardIntent intent, IReadOnlyList<object> history) => AppliesTo(intent.Player);

        private bool AppliesTo(Player drawer) =>
            !drawer.HasLost && source.IsPresentOnBattlefield && source.HasAttachedAbility(ability)
            && source.Controller is { HasLost: false } controller
            && (definition.Whose switch
            {
                TriggerPlayer.You => ReferenceEquals(controller, drawer),
                TriggerPlayer.AnOpponent => ContextOpponents.AreOpposed(controller, drawer),
                TriggerPlayer.APlayer => true,
                _ => false,
            })
            && definition.While?.Holds(source, controller) != false;

        public bool Saves(Player player) =>
            AppliesTo(player) && DrawReplacementJudge.SavesFromEmptyLibrary(definition.Instead, source, source.Controller!, player);

        public DrawCardIntent Replace(DrawCardIntent intent, IReadOnlyList<object> history) => intent;

        public DrawCardIntent? Preview(DrawCardIntent intent, IReadOnlyList<object> history) =>
            RequiresChoice ? intent : null;

        public async ValueTask<DrawCardIntent?> ReplaceAsync(
            DrawCardIntent intent, IReadOnlyList<object> history, ResolutionContext context)
        {
            var drawer = intent.Player;
            var controller = source.Controller!;
            if (definition.May is { } question)
            {
                if (context.DecisionsOf(drawer) is not { } decisions) return intent;
                var sourceObject = source.Ref;
                bool StillApplies() => source.Ref == sourceObject && source.Controller == controller && AppliesTo(drawer);
                var offer = new DecisionContext(DecisionReason.May, question)
                {
                    View = context.Game?.AsSeenBy(drawer),
                    SourceName = source.Name,
                    Origin = ChoiceOrigin.Rule,
                    Intent = DrawReplacementJudge.Intent(definition.Instead, source, controller, drawer),
                };
                // CR 121.6b, 614.6: decide whether to replace and what to reveal before seeing any card.
                if (definition.Instead is EffectDef.RevealToMatch { Match: RevealMatch.ChosenKind } reveal)
                {
                    var selected = await LibraryRevealUntil.ChooseInsteadOfDrawAsync(drawer, decisions,
                        offer, StillApplies, context.Ct).ConfigureAwait(false);
                    if (drawer.HasLost) return null;
                    if (selected is not { } kind || !StillApplies()) return intent;
                    var revealing = new EffectContext(context.ForDrawReplacement(controller, source, drawer), source);
                    await reveal.ResolveChosenKind(revealing, kind).ConfigureAwait(false);
                    return null;
                }
                var prompt = new YesNo(drawer, offer)
                {
                    RebuildAfterDeparture = original => StillApplies() ? original : null,
                };
                var accepted = await decisions.Ask(prompt, context.Ct).ConfigureAwait(false);
                if (drawer.HasLost) return null;
                if (!accepted || !StillApplies()) return intent;
            }

            var replacement = new EffectContext(context.ForDrawReplacement(controller, source, drawer), source).WithChosenPlayer(drawer);
            await definition.Instead.Resolve(replacement).ConfigureAwait(false);
            return null;
        }
    }
}
