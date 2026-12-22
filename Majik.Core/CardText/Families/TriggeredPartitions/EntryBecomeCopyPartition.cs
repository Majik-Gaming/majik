using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Targeting;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.5, 707.2, 707.9. "Whenever a [subtype] you control enters, you may have [this] become a copy of it until end
/// of turn, except ...": the source becomes a copy of the entrant, as it is or as it last was (CR 608.2h).</summary>
internal sealed partial class EntryBecomeCopyPartition : TriggeredLinePartition
{
    internal const string Name = "entry-become-copy";
    private const string Have = "have ";
    private const string Becomes = " become a copy of it until end of turn, except ";

    internal override string Id => Name;

    internal override bool RequiresCreature => true;

    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.BecomeCopyOfTriggeringPermanent;

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, What: ObjectFilter.HasCardSubtype, SaysWhen: false, Another: false, OrSelf: false,
            OneOrMore: false, IsLandfall: false, PrintedReference: null, Under: false,
        },
        Effect: EffectDef.BecomeCopyOfTriggeringPermanent { Except: not null },
        Optional: true, If: null, Word: null, Targets.Count: 0, FunctionsIn: Zones.ZoneType.Battlefield, RequiredAnchor: null,
    };

    /// <summary>The frame of "you may have ..." after the trigger's comma, or null; <paramref name="effect"/> starts at
    /// "have".</summary>
    internal static TriggeredAbilityDef? Read(TriggerDef trigger, string effect, CardEntity? card)
    {
        if (card is null || !effect.StartsWith(Have, StringComparison.Ordinal)) return null;
        var at = effect.IndexOf(Becomes, StringComparison.Ordinal);
        if (at <= Have.Length) return null;
        var reference = effect[Have.Length..at];
        var words = effect[(at + Becomes.Length)..];
        if (!SelfReference.IsWholeReference(reference, card) || NameStated(words, reference, card) is not { } name
            || CopyExceptionPhrase.Read(words, name) is not { } except) return null;
        var frame = new TriggeredAbilityDef(trigger, new EffectDef.BecomeCopyOfTriggeringPermanent(reference, except))
        {
            Optional = true,
        };
        return Matches(frame) ? frame : null;
    }

    internal static string? Render(TriggeredAbilityDef frame) =>
        Matches(frame) && frame.Effect is EffectDef.BecomeCopyOfTriggeringPermanent { Except: { } except } copy
        && CopyExceptionPhrase.Write(except, except.Name ?? copy.PrintedReference) is { } words
            ? Have + copy.PrintedReference + Becomes + words : null;

    // CR 201.5c, 707.9. The stated name is the card's own. A card that has only the words its line calls it by (a proof's
    // host) is read with a name those words shorten.
    private static string? NameStated(string words, string reference, CardEntity card)
    {
        if (card.Name != reference) return card.Name;
        return StatedName().Match(words) is { Success: true } stated
            && stated.Groups["name"].Value is var name && name.StartsWith(reference + ", ", StringComparison.Ordinal)
            ? name : card.Name;
    }

    [GeneratedRegex(@"\Aits name is (?<name>.+?)(?: and it's |\z)")]
    private static partial Regex StatedName();
}
