using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>Guardian Idol's mana and enters-tapped setup, with its animation installed by the printed activation binder.</summary>
[CardName("Guardian Idol")]
public static class GuardianIdolFactory
{
    public const string CardName = "Guardian Idol";
    public const string Slug = "guardian-idol";
    public const string AnimateCost = "{2}";
    public const int AnimatedPower = 2;
    public const int AnimatedToughness = 2;

    public static Artifact Create(Player owner) => Create(owner, effects: null, replacements: null);

    public static Artifact Create(Player owner, ContinuousEffectsService? effects, ReplacementBus? replacements)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var idol = (Artifact)CardDefinitionFactory.Build(definition, owner);
        if (effects is not null) idol.ActiveEffects = effects;
        replacements?.Register(new EntersTappedReplacement(idol));

        var row = EmbeddedCardRepository.Shared.GetByName(CardName)!;
        var line = PrintedLines.Of(row).Single(paragraph => ArtifactAnimationFamily.Candidate(paragraph.Text));
        if (!OracleActivatedAbilityBinder.BindArtifactAnimation(idol, row, owner, line.Text))
            throw new InvalidOperationException($"{CardName}: cannot bind its printed animation.");
        return idol;
    }
}
