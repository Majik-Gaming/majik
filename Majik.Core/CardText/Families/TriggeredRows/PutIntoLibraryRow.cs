using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>One library placement instruction in spells, triggers and activations (CR 400.3, 401.7, 608.2b).</summary>
internal sealed class PutIntoLibraryRow : TriggerInstructionRow
{
    internal const string Partition = "put-into-library";
    private const string Put = "put ";
    private const string Shuffle = "shuffle ";
    private const string Owners = "its owner's library";
    private const string Yours = "your library";
    private const string Beneath = " just beneath the top X cards of that library";
    private const string Binding = ", where X is ";
    private const string OrdinalEnd = " from the top";

    internal static bool MayBindX(string words) =>
        words.Contains(Beneath + Binding, StringComparison.Ordinal);

    internal static bool BindsX(EffectDef effect) => effect is EffectDef.PutIntoLibrary
        { Where: { Position: LibraryPosition.Beneath, Depth: { } depth } } && CountQuantityFamily.IsCounted(depth);

    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.PutIntoLibrary),
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation, [Put, Shuffle], RequiredText: " library");

    internal override bool Records(EffectDef effect) => effect is EffectDef.PutIntoLibrary;
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override bool Joins(EffectDef effect) => false;
    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["shuffle enchanted ", "put enchanted "];
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.PutIntoLibrary { Who: Affected.AttachedHost };
    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.PutIntoLibrary;
    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.PutIntoLibrary { Who: Affected.Target target } ? target.Slot : null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => TargetSlot(effect) is null
        ? targets.Count == 0
        : targets is [{ Filter: ZoneSelector { Zone: ZoneType.Battlefield or ZoneType.Graveyard }, Max: 1 }]
            && !targets[0].EachOpponent && targets[0].Rules is { ControlledByRequest: null, DistinctFromRequest: null };

    internal override TriggerOffer Needs(EffectDef effect)
    {
        if (effect is EffectDef.PutIntoLibrary { Who: Affected.AttachedHost }) return TriggerOffer.Host;
        if (effect is not EffectDef.PutIntoLibrary { Who: Affected.ThisObject self } move) return TriggerOffer.None;
        return move.DepartedSource ? Named(self.PrintedReference, TriggerOffer.Source) : Changes(self);
    }

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.PutIntoLibrary { DepartedSource: true } || trigger is TriggerDef.DiesSelf;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.Contains(" library", StringComparison.Ordinal)) return null;
        var text = char.IsUpper(phrase.Text[0]) ? SliceInfo.Lower(phrase.Text) : phrase.Text;
        var shuffle = text.StartsWith(Shuffle, StringComparison.Ordinal);
        if (!shuffle && !text.StartsWith(Put, StringComparison.Ordinal)) return null;

        var library = text.LastIndexOf(Owners, StringComparison.Ordinal);
        var yours = library < 0;
        if (yours) library = text.LastIndexOf(Yours, StringComparison.Ordinal);
        if (library < 0) return null;
        var ownerWords = yours ? Yours : Owners;
        var from = shuffle ? Shuffle.Length : Put.Length;
        var before = text[..library];
        var after = text[(library + ownerWords.Length)..];
        var placement = ReadPlacement(before, after, shuffle, phrase, session);
        if (placement is not { } read || library <= from + read.Connector.Length) return null;
        var (where, connector) = read;
        var subject = phrase.Text[from..(library - connector.Length)];
        if (ReadTarget(subject, phrase, session, where, yours) is { } spec)
            return new EffectDef.PutIntoLibrary(new Affected.Target(session.DeclareTarget(spec)), where)
            {
                SaysYourLibrary = yours,
            };

        if (!yours && AffectedAttachedFamily.ReadForSource(session, phrase, subject) is { } host)
            return new EffectDef.PutIntoLibrary(host, where);

        if (yours || subject == "it" && phrase.Referent is not (Referent.Source or Referent.DepartedSource)
            || subject != "it" && !SelfReference.IsWholeReference(subject, phrase.Card)) return null;
        return new EffectDef.PutIntoLibrary(new Affected.ThisObject(subject), where)
        {
            DepartedSource = phrase.Referent == Referent.DepartedSource,
        };
    }

    private static TargetSpec? ReadTarget(string subject, Phrase phrase, Grammar.Session session,
        LibraryPlace where, bool yours)
    {
        if (subject.EndsWith(" graveyard", StringComparison.Ordinal))
        {
            var owned = subject.EndsWith(" from your graveyard", StringComparison.Ordinal);
            // The established reader keeps the existing top/bottom of your library claims.
            if (yours && !owned) return null;
            if (yours && (where.Position is LibraryPosition.Top or LibraryPosition.Bottom)
                && GraveyardTargetPhrase.Read(subject, phrase) is not null) return null;
            return owned ? GraveyardTargetPhrase.Read(subject, phrase) ?? GraveyardTargetPhrase.ReadForLibrary(subject, phrase)
                : GraveyardTargetPhrase.ReadForLibrary(subject, phrase);
        }

        const string own = " you own";
        var ownedPermanent = subject.EndsWith(own, StringComparison.Ordinal);
        if (yours != ownedPermanent) return null;
        var noun = ownedPermanent ? subject[..^own.Length] : subject;
        if (session.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = noun }) is not
            { Filter: ZoneSelector { Zone: ZoneType.Battlefield } zone, Max: 1 } spec) return null;
        if (ownedPermanent)
            spec = spec with { Filter = Selector.Permanents(zone.Filter & ObjectFilter.OwnedByYou), Description = subject };
        return spec;
    }

    private static readonly string[] Ordinals = ["first", "second", "third", "fourth"];

    private static (LibraryPlace Place, string Connector)? ReadPlacement(string before, string after, bool shuffle,
        Phrase phrase, IGrammar grammar)
    {
        if (shuffle) return after == "" && before.EndsWith(" into ", StringComparison.Ordinal)
            ? (new(LibraryPosition.Shuffled), " into ") : null;
        if (after == "")
        {
            const string top = " on top of ";
            const string bottom = " on the bottom of ";
            const string choose = " on your choice of the top or bottom of ";
            if (before.EndsWith(top, StringComparison.Ordinal)) return (LibraryPlace.Top, top);
            if (before.EndsWith(bottom, StringComparison.Ordinal)) return (LibraryPlace.Bottom, bottom);
            if (before.EndsWith(choose, StringComparison.Ordinal)) return (new(LibraryPosition.ChooseEnd), choose);
            return null;
        }
        if (!before.EndsWith(" into ", StringComparison.Ordinal)) return null;
        if (after.EndsWith(OrdinalEnd, StringComparison.Ordinal) && after[0] == ' ')
        {
            var ordinal = Array.IndexOf(Ordinals, after[1..^OrdinalEnd.Length]);
            return ordinal > 0 ? (new(LibraryPosition.Ordinal, new QuantityDef.Fixed(ordinal + 1)), " into ") : null;
        }
        if (after == Beneath && phrase.Card?.ManaCost?.Contains("{X}", StringComparison.Ordinal) == true)
            return (new(LibraryPosition.Beneath, QuantityDef.AnnouncedX), " into ");
        if (after.StartsWith(Beneath + Binding, StringComparison.Ordinal)
            && grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = after[(Beneath.Length + Binding.Length)..] })
                is { } depth && CountQuantityFamily.IsCounted(depth))
            return (new(LibraryPosition.Beneath, depth), " into ");
        return null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.PutIntoLibrary move ? Print(move, renderer) : null;

    internal static string? Print(EffectDef.PutIntoLibrary move, IRenderer renderer)
    {
        var target = move.Who as Affected.Target;
        var spec = target is null ? null : renderer.Target(target.Slot);
        var subject = spec is { Filter: ZoneSelector { Zone: ZoneType.Graveyard } }
            ? GraveyardTargetPhrase.PrintForLibrary(spec)
            : spec?.Description ?? (move.Who as Affected.ThisObject)?.PrintedReference
                ?? (move.Who is Affected.AttachedHost attached ? renderer.Render(NodeKind.Filter, attached) : null);
        if (subject is null) return null;
        var library = move.SaysYourLibrary ? Yours : Owners;
        var position = move.Where.Position switch
        {
            LibraryPosition.Top => $" on top of {library}",
            LibraryPosition.Bottom => $" on the bottom of {library}",
            LibraryPosition.ChooseEnd => $" on your choice of the top or bottom of {library}",
            LibraryPosition.Shuffled => $" into {library}",
            LibraryPosition.Ordinal when move.Where.Depth is QuantityDef.Fixed { Value: > 1 and <= 4 } count =>
                $" into {library} {Ordinals[count.Value - 1]}{OrdinalEnd}",
            LibraryPosition.Beneath when move.Where.Depth == QuantityDef.AnnouncedX => $" into {library}{Beneath}",
            LibraryPosition.Beneath when move.Where.Depth is { } depth && CountQuantityFamily.IsCounted(depth) =>
                $" into {library}{Beneath}{Binding}{CountQuantityFamily.CountedWords(depth)}",
            _ => null,
        };
        return position is null ? null : (move.Where.Position == LibraryPosition.Shuffled ? Shuffle : Put) + subject + position;
    }
}
