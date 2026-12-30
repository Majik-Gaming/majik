using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Definitions.Metadata;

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
    private const string CreatureTypePrompt = "Choose a creature type.";
    private const string CardNamePrompt = "Choose a card name.";
    private const string ColorPrompt = "Choose a color.";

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

    /// <summary>"Choose a color": one of the five colors (CR 105.4).</summary>
    public static AsEntersChoiceDef OfColor() => new(ChoiceSlot.Color);

    /// <summary>"Choose a card name" uses the shared catalog prompt (CR 201.4).</summary>
    public static AsEntersChoiceDef OfCardName() => new(ChoiceSlot.CardName);

    private AsEntersChoiceDef(ChoiceSlot slot)
    {
        Slot = slot;
        Prompt = slot == ChoiceSlot.CardName ? CardNamePrompt : ColorPrompt;
    }

    internal AsEntersChoiceDef()
    {
        Slot = ChoiceSlot.CreatureType;
        Prompt = CreatureTypePrompt;
    }

    internal AsEntersChoiceDef(Seq<EntryAnchor> anchorWords, string prompt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        Slot = ChoiceSlot.AnchorWord;
        AnchorWords = anchorWords;
        Prompt = prompt;
    }

    // The creature-type slot recovers its one fixed prompt. Other slots carry their own prompt.
    [DefinitionConstructor]
    private static AsEntersChoiceDef FromDefinition(ChoiceSlot slot, string? prompt = null, ObjectFilter? among = null,
        Seq<CardType> cardTypes = default, Seq<EntryAnchor> anchorWords = default, bool againstOpponents = false) => slot switch
        {
            ChoiceSlot.CreatureType when among is null && cardTypes.Count == 0 && anchorWords.Count == 0
                && (prompt is null || prompt == CreatureTypePrompt) => new() { AgainstOpponents = againstOpponents },
            ChoiceSlot.Color when among is null && cardTypes.Count == 0 && anchorWords.Count == 0
                && (prompt is null || prompt == ColorPrompt) => OfColor(),
            ChoiceSlot.CardName when among is null && cardTypes.Count == 0 && anchorWords.Count == 0
                && (prompt is null || prompt == CardNamePrompt) => OfCardName(),
            ChoiceSlot.CardType when among is null && anchorWords.Count == 0 => new(cardTypes, prompt!),
            ChoiceSlot.AnchorWord when among is null && cardTypes.Count == 0 => new(anchorWords, prompt!),
            _ when among is not null && cardTypes.Count == 0 && anchorWords.Count == 0 => new(slot, among, prompt!),
            _ => throw new ArgumentException("The choices and prompt must match the choice slot.", nameof(slot)),
        };

    public ChoiceSlot Slot { get; }

    /// <summary>A creature type the card's other line hurts: the bots rank the opponents' types first.</summary>
    public bool AgainstOpponents { get; init; }

    /// <summary>The penalty also applies to the chooser's own creatures.</summary>
    public bool HurtsOwnCreatures { get; init; }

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
                services.Players, AgainstOpponents, services.Zones)
            {
                SynchronousChoices = services.Replacements,
                RankPublicTypes = true,
                HurtsOwnCreatures = HurtsOwnCreatures,
            });
            return;
        }

        if (Slot == ChoiceSlot.Color)
        {
            context.Replace(new ChooseColorReplacement(context.Card, CardData.ColorChoice.Declare(context.Card))
            {
                SynchronousChoices = context.Build.Services.Replacements,
            });
            return;
        }

        if (Slot == ChoiceSlot.CardName && Among is null)
        {
            var services = context.Build.Services;
            context.Replace(new CardData.ChooseCardNameReplacement(context.Card, new CardData.ChosenCardName(context.Card),
                nonlandOnly: false, lookAtAnOpponentsHand: false, services.Players, services.Zones)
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
