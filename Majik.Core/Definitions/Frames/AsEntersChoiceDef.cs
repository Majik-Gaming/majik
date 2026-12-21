using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 614.12 — "As this creature enters, choose another creature you control": a
/// replacement effect that has the permanent make a choice as it enters, which a later
/// ability of the same object reads (<see cref="LinkDef.Chosen"/>, CR 607.2d). "Another"
/// is the filter's other-than-source term. It is the setter half of the pair rule. The
/// replacement it makes (<see cref="AsEntersChoiceReplacement"/>) asks the controller through the
/// existing pick-one decision. A choice of a creature offers what <see cref="Among"/> picks; a
/// choice of a card type ("choose artifact, creature, enchantment, instant, or sorcery") offers
/// the printed <see cref="CardTypes"/>. A creature type choice uses the shared creature type replacement (CR 205.3m).
/// </summary>
public sealed record AsEntersChoiceDef : FrameDef
{
    public AsEntersChoiceDef(ChoiceSlot slot, ObjectFilter among, string prompt)
    {
        ArgumentNullException.ThrowIfNull(among);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        Slot = slot;
        Among = among;
        Prompt = prompt;
    }

    /// <summary>A choice of one of the card types the line names (CR 205.2a).</summary>
    public AsEntersChoiceDef(Seq<CardType> cardTypes, string prompt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (cardTypes.Count == 0) throw new ArgumentException("A choice of a card type names its types.", nameof(cardTypes));
        Slot = ChoiceSlot.CardType;
        CardTypes = cardTypes;
        Prompt = prompt;
    }

    internal AsEntersChoiceDef()
    {
        Slot = ChoiceSlot.CreatureType;
        Prompt = "Choose a creature type.";
    }

    internal AsEntersChoiceDef(Seq<EntryAnchor> anchorWords, string prompt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        Slot = ChoiceSlot.AnchorWord;
        AnchorWords = anchorWords;
        Prompt = prompt;
    }

    public ChoiceSlot Slot { get; }

    /// <summary>The permanents a choice of a creature offers; null for another slot.</summary>
    public ObjectFilter? Among { get; }

    /// <summary>The types a choice of a card type offers; empty for another slot.</summary>
    public Seq<CardType> CardTypes { get; }

    internal Seq<EntryAnchor> AnchorWords { get; }

    public string Prompt { get; }

    internal override ChoiceSlot? Sets => Slot;

    internal override void Materialize(FrameBuildContext context)
    {
        if (Slot == ChoiceSlot.CreatureType && Among is null)
        {
            var services = context.Build.Services;
            context.Replace(new ChooseCreatureTypeReplacement(context.Card, new CreatureTypeChoice(context.Card),
                services.Players, againstOpponents: false, services.Zones)
            {
                SynchronousChoices = services.Replacements,
            });
            return;
        }

        // Fail closed for the slots that do not yet have a candidate source.
        if (Slot switch
            {
                ChoiceSlot.Creature => Among is null,
                ChoiceSlot.CardType => CardTypes.Count == 0,
                ChoiceSlot.AnchorWord => AnchorWords.Count == 0,
                _ => true,
            })
            throw new NotSupportedException($"{context.Card.Name}: an as-enters choice of {Slot} is not built yet.");
        context.Replace(new AsEntersChoiceReplacement((Cards.Card)context.Card, this, context.Build.Services.Zones, context.Build.Services.Replacements));
    }
}
