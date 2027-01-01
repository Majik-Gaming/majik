using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[who] sacrifices [how many] [kind] of their choice[ with keyword]" in spells, triggers and activated abilities
/// (CR 101.4, 608.2b, 701.21a): each player, each other player, each opponent, a targeted player or opponent, and the
/// player a trigger's event names (its controller, the defending player, whoever dealt the damage or aimed).
/// A source that damages a player can also make its own controller sacrifice a land.
/// </summary>
internal sealed class PlayerSacrificesRow : TriggerInstructionRow
{
    private static readonly NamedPlayerWords Players = new("sacrifice", "sacrifices");
    private const string EachOther = "each other player sacrifices ";
    private const string Aimer = NamedPlayerWords.TargetingController + " sacrifices ";
    private const string Choice = " of their choice";
    private const string With = " with ";
    private const string Many = "that many ";
    private const string SacrificeLand = "sacrifice a land";

    internal override string Id => "player-sacrifices";

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.PlayerSacrifices),
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation,
        [.. Players.Prefixes.Where(prefix => !prefix.StartsWith("sacrifice ", StringComparison.Ordinal)), EachOther, Aimer],
        RequiredText: Choice);

    internal override bool Records(EffectDef effect) => effect is EffectDef.PlayerSacrifices;
    internal override bool ReservesLegacyRecords => false;

    internal override bool Matches(EffectDef effect) => TakesOwnLand(effect)
        || effect is EffectDef.PlayerSacrifices { Who: var who } sacrifice
            && who is not (Drawers.You or Drawers.YouAnd) && What(sacrifice) is not null;

    internal override bool MatchesExposed(EffectDef effect) => !TakesOwnLand(effect) && Matches(effect);

    private static bool TakesOwnLand(EffectDef effect) => effect is EffectDef.PlayerSacrifices
    {
        Who: Drawers.You, What: ObjectFilter.HasCardType { Type: CardType.Land }, Count: null, Also: null, AfterChoice: false,
    };

    internal override InstructionHost JoinedHosts => InstructionHost.Spell;
    internal override bool Joins(EffectDef effect) => false;
    // A spell's steps ask each row for its own words.
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        host == InstructionHost.Spell && phrase.Text.Contains(Choice, StringComparison.Ordinal)
            ? InstructionRows.Read(phrase, grammar, host, TriggerOffer.Source) : null;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition)
    {
        if (effect is not EffectDef.PlayerSacrifices sacrifice) return true;
        if (sacrifice.Who is Drawers.You)
            return trigger is TriggerDef.WatchedDamage { By.Kind: DamageSubjectKind.Self, Receiving: false, NamesPlayer: true };
        return sacrifice.Who is not Drawers.ObjectController || trigger is TriggerDef.ObjectEnters or TriggerDef.ObjectLeaves;
    }

    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.PlayerSacrifices { Who: Drawers.Target };

    internal override string OptionalWords(string words) => Players.Optional(words);

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.PlayerSacrifices { Who: Drawers.Target target } ? target.Slot : null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TargetSlot(effect) is not null ? targets is [var target] && LoseLifeEffectFamily.IsPlayer(target) : base.Takes(effect, targets);

    // "Its controller" needs only the object: its controller is whoever controls it as the ability resolves (CR 608.2h).
    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.PlayerSacrifices { Who: Drawers.ObjectController }
        ? TriggerOffer.Object
        : NamedPlayerWords.Needs((effect as EffectDef.PlayerSacrifices)?.Who) | effect.EventAmountNeeds;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        Read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, session);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!phrase.AsStep && text == SacrificeLand)
            return new EffectDef.PlayerSacrifices(new Drawers.You(), ObjectFilter.Is(CardType.Land));
        if (!text.Contains(Choice, StringComparison.Ordinal) || Subject(text, session.Targets.Count) is not { } subject) return null;
        var rest = text[subject.Offset..];
        var at = rest.IndexOf(Choice, StringComparison.Ordinal);
        if (at < 0 || Counted(rest[..at], phrase.EventAmount) is not { } counted) return null;
        var (count, what, also) = counted;
        var tail = rest[(at + Choice.Length)..];
        if (tail.Length > 0)
        {
            if (also is not null || !tail.StartsWith(With, StringComparison.Ordinal)
                || Keyword(tail[With.Length..]) is not { } keyword) return null;
            what &= keyword;
        }
        var effect = new EffectDef.PlayerSacrifices(subject.Who, what, count, also, AfterChoice: tail.Length > 0);
        if (subject.Target is { } target) session.DeclareTarget(target);
        return effect;
    }

    internal static EffectDef.PlayerSacrifices? ReadGroup(string text) =>
        text.StartsWith("each ", StringComparison.Ordinal) && text.Contains(Choice, StringComparison.Ordinal)
        && new PlayerSacrificesRow().Read(new Phrase(text), Grammar.Engine.Start(null)) is EffectDef.PlayerSacrifices
            { Who: Drawers.Each or Drawers.EachOtherPlayer, Count: null or QuantityDef.Fixed } read
            ? read : null;

    internal static string? PrintGroup(EffectDef.PlayerSacrifices sacrifice)
    {
        var subject = sacrifice.Who switch
        {
            Drawers.EachOtherPlayer => EachOther,
            Drawers.Each { Group: DamagedPlayers.Each } => "each player sacrifices ",
            Drawers.Each => "each opponent sacrifices ",
            _ => null,
        };
        return subject is not null && What(sacrifice) is { } words ? subject + words : null;
    }

    private static (Drawers Who, TargetSpec? Target, int Offset)? Subject(string text, int targets)
    {
        if (text.StartsWith(EachOther, StringComparison.Ordinal)) return (new Drawers.EachOtherPlayer(), null, EachOther.Length);
        if (text.StartsWith(Aimer, StringComparison.Ordinal))
            return targets == 0 ? (new Drawers.TriggeringPlayer(EventPlayerWording.TargetingController), null, Aimer.Length) : null;
        return Players.Read(text, targets) is { Who: not Drawers.You } read ? read : null;
    }

    // The keywords a permanent noun takes, from the reader of nouns.
    private static ObjectFilter? Keyword(string word) =>
        PermanentNounFamily.ReadWords("a creature with " + word) is ObjectFilter.And { B: ObjectFilter.WithKeyword keyword }
            ? keyword : null;

    // "a creature", "two lands", "X creatures", "that many permanents", "an artifact creature and a nonartifact creature".
    private static (QuantityDef? Count, ObjectFilter What, ObjectFilter? Also)? Counted(string words, TriggerAmountKind eventAmount)
    {
        var and = words.IndexOf(" and a", StringComparison.Ordinal);
        if (and >= 0)
        {
            if (One(words[..and]) is not { } first || One(words[(and + " and ".Length)..]) is not { } second) return null;
            return (null, first, second);
        }
        if (One(words) is { } single) return (null, single, null);
        var (count, noun) = words.StartsWith(Many, StringComparison.Ordinal)
            ? (QuantityDef.TriggeringEventAmount.DamageOf(eventAmount), words[Many.Length..])
            : words.IndexOf(' ') is var space and > 0 ? (Number(words[..space]), words[(space + 1)..]) : (null, words);
        return count is not null && SacrificeNounWords.Read(noun, plural: true) is { } what ? (count, what, null) : null;
    }

    private static ObjectFilter? One(string words)
    {
        var space = words.IndexOf(' ');
        if (space < 0 || words[..space] is not ("a" or "an")) return null;
        var noun = words[(space + 1)..];
        return words[..space] == SliceInfo.Article(noun) ? SacrificeNounWords.Read(noun, plural: false) : null;
    }

    private static QuantityDef? Number(string word) => word == "X" ? QuantityDef.AnnouncedX
        : CardCount.Read(word + " cards", extended: true) is { } count && count > 1 ? QuantityDef.Of(count) : null;

    // The words between the verb and "of their choice", or null where this row writes none.
    private static string? What(EffectDef.PlayerSacrifices sacrifice)
    {
        var (what, keyword) = sacrifice is { AfterChoice: true, What: ObjectFilter.And { B: ObjectFilter.WithKeyword with } kinds }
            ? (kinds.A, With + with.Keyword) : (sacrifice.What, "");
        if (sacrifice.AfterChoice && keyword.Length == 0) return null;
        if (sacrifice.Also is { } also)
            return sacrifice.Count is null && keyword.Length == 0 && Article(what) is { } first && Article(also) is { } second
                ? $"{first} and {second}{Choice}" : null;
        string? words;
        if (sacrifice.Count is null) words = Article(what);
        else
        {
            var count = sacrifice.Count.SacrificeCountWords;
            words = count is not null && SacrificeNounWords.Print(what, plural: true) is { } noun ? $"{count} {noun}" : null;
        }
        return words is null ? null : words + Choice + keyword;

        static string? Article(ObjectFilter kind) => SacrificeNounWords.Print(kind, plural: false) is { } noun
            ? $"{SliceInfo.Article(noun)} {noun}" : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (TakesOwnLand(effect)) return SacrificeLand;
        if (!Matches(effect) || effect is not EffectDef.PlayerSacrifices sacrifice || What(sacrifice) is not { } words) return null;
        var head = sacrifice.Who switch
        {
            Drawers.EachOtherPlayer => EachOther,
            Drawers.TriggeringPlayer { Wording: EventPlayerWording.TargetingController } => Aimer,
            var who => Players.Render(who, renderer),
        };
        return head is null ? null : head + words;
    }
}
