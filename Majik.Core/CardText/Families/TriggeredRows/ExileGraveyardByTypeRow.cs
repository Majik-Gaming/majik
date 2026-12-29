using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"exile target card from a graveyard. If it was a [type] card, [instruction][. Otherwise, [instruction]]"
/// (CR 400.7, 608.2c, 608.2h): the type is read from the card as it was in the graveyard. The instructions are the
/// controller's own gain of life, draw, +1/+1 counter on the source and each opponent's loss, or two of them joined.</summary>
internal sealed class ExileGraveyardByTypeRow : TriggerInstructionRow
{
    private const string Start = "exile " + GraveyardTargetPhrase.AnyGraveyardWords + ". If it was a ";
    private const string Card = " card, ";
    private const string Otherwise = ". Otherwise, ";
    private const string You = "you ";

    internal override string Id => "exile-graveyard-by-type";

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ExileTargetThenByType),
        InstructionHost.Trigger | InstructionHost.Activation,
        ["exile target card "], RequiredText: ". If it was a ");

    internal override bool Records(EffectDef effect) => effect is EffectDef.ExileTargetThenByType;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.ExileTargetThenByType
    {
        Slot: >= 0,
        IfType: var yes,
        Otherwise: var no,
    } && IsFollowUp(yes) && (no is null || IsFollowUp(no));

    private static bool IsFollowUp(EffectDef effect) => effect is EffectDef.Instructions { Steps.Count: 2 } both
        ? IsStep(both.Steps[0]) && IsStep(both.Steps[1])
        : IsStep(effect);

    private static bool IsStep(EffectDef effect) => effect switch
    {
        EffectDef.GainLife { Who: null or Drawers.You, Amount: QuantityDef.Fixed { Value: > 0 } } => true,
        EffectDef.Draw { Count: QuantityDef.Fixed { Value: >= 1 and <= 3 } } => true,
        EffectDef.PutCounters { Who: Affected.ThisObject, Count: > 0 } put => put.Counter == CounterType.PlusOnePlusOne,
        EffectDef.LoseLife { Who: LifeLosers.EachOpponent, Amount: QuantityDef.Fixed { Value: > 0 } } => true,
        _ => false,
    };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && target == GraveyardTargetPhrase.AnyGraveyardCard;

    internal override int? TargetSlot(EffectDef effect) => (effect as EffectDef.ExileTargetThenByType)?.Slot;

    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.ExileTargetThenByType byType
        ? NeedsOfSteps(byType.IfType) | (byType.Otherwise is { } no ? NeedsOfSteps(no) : TriggerOffer.None)
        : TriggerOffer.None;

    private static TriggerOffer NeedsOfSteps(EffectDef effect) => effect is EffectDef.Instructions both
        ? NeedsOfStep(both.Steps[0]) | NeedsOfStep(both.Steps[1])
        : NeedsOfStep(effect);

    private static TriggerOffer NeedsOfStep(EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.ThisObject who } ? Changes(who) : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(Start, StringComparison.Ordinal)) return null;
        var rest = text[Start.Length..];
        var at = rest.IndexOf(Card, StringComparison.Ordinal);
        if (at < 0 || TypeOf(rest[..at]) is not { } type) return null;
        var branches = rest[(at + Card.Length)..].Split(Otherwise, 2);
        var before = session.Targets.Count;
        var slot = session.DeclareTarget(GraveyardTargetPhrase.AnyGraveyardCard);
        if (ReadFollowUp(branches[0], phrase, session) is { } yes
            && (branches.Length == 1 || ReadFollowUp(branches[1], phrase, session) is not null))
        {
            var no = branches.Length == 2 ? ReadFollowUp(branches[1], phrase, session) : null;
            return new EffectDef.ExileTargetThenByType(slot, type, yes, no);
        }

        // A refused line must leave the next reader's target slots alone.
        session.UseTargets(session.Targets.Take(before).ToArray());
        return null;
    }

    private static CardType? TypeOf(string word) =>
        word switch
        {
            "artifact" => CardType.Artifact,
            "creature" => CardType.Creature,
            "enchantment" => CardType.Enchantment,
            "land" => CardType.Land,
            _ => null,
        };

    private static EffectDef? ReadFollowUp(string words, Phrase phrase, Grammar.Session session)
    {
        // "you draw a card" names the controller, who does every instruction here (CR 109.5).
        var said = words.StartsWith(You + "draw ", StringComparison.Ordinal) ? words[You.Length..] : words;
        var inner = phrase with { Text = said, Referent = Referent.Source };
        var read = OrderedSteps.Read(inner, session, JoinedInstructionSteps.Trigger)
            ?? JoinedInstructionSteps.Trigger.Read(inner, session);
        return read is not null && IsFollowUp(read) ? read : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is not EffectDef.ExileTargetThenByType byType || !Matches(byType)
            || TypeWords(byType.Type) is not { } type || WordsOf(byType.IfType, renderer) is not { } yes) return null;
        var otherwise = "";
        if (byType.Otherwise is { } no)
        {
            if (WordsOf(no, renderer) is not { } words) return null;
            otherwise = Otherwise + words;
        }

        return Start + type + Card + yes + otherwise;
    }

    private static string? TypeWords(CardType type) => type switch
    {
        CardType.Artifact => "artifact",
        CardType.Creature => "creature",
        CardType.Enchantment => "enchantment",
        CardType.Land => "land",
        _ => null,
    };

    // "You draw a card": the frame words name the player after "Otherwise".
    private static string? WordsOf(EffectDef effect, IRenderer renderer)
    {
        if (effect is EffectDef.Instructions both)
            return OrderedSteps.Render(both, renderer, JoinedInstructionSteps.Trigger);
        var words = JoinedInstructionSteps.Trigger.Render(effect, renderer);
        return words is null ? null : effect is EffectDef.Draw ? You + words : words;
    }
}
