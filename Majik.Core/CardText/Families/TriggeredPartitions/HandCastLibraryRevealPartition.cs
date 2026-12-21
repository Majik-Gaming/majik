using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 601.2a, 608.2g, 701.20. A hand cast supplies one frozen spell mana value to the public library reveal.</summary>
internal sealed class HandCastLibraryRevealPartition : TriggeredLinePartition
{
    internal const string Name = "hand-cast-library-reveal";

    private const string Text = "Whenever you cast a spell from your hand, reveal the top X cards of your library, "
        + "where X is that spell's mana value. You may cast a spell with mana value X or less from among cards "
        + "revealed this way without paying its mana cost. Put the rest on the bottom of your library in a random order.";

    internal override string Id => Name;
    internal override bool Owns(TriggeredAbilityDef frame) => frame.When is TriggerDef.SpellCastFromHand
        || frame.Effect is EffectDef.RevealCastByTriggerManaValue;
    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    private static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.SpellCastFromHand, Effect: EffectDef.RevealCastByTriggerManaValue,
        Targets.Count: 0, Word: null, If: null, Optional: false, RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield,
    };

    internal static TriggeredAbilityDef? Read(string text) => text == Text
        ? new(new TriggerDef.SpellCastFromHand(), new EffectDef.RevealCastByTriggerManaValue()) : null;

    internal static string? Render(TriggeredAbilityDef frame) => Matches(frame) ? Text : null;
}
