using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using BlockKind = Majik.Core.Definitions.TriggerDef.BlockEventKind;

namespace Majik.Core.CardText.Families;

internal sealed class BlockChangeRow : WatchedTriggerEventRow<TriggerDef.BlockChange>
{
    internal const string Name = "block-change";
    internal override string Id => Name;
    internal override IEnumerable<TriggerDef> Examples =>
        [new TriggerDef.BlockChange(BlockKind.Blocks, ObjectFilter.Is(CardType.Creature))];

    internal override TriggerOffer Offers(TriggerDef trigger)
    {
        var block = (TriggerDef.BlockChange)trigger;
        var offers = TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.ObjectController
            | TriggerOffer.NewToken | TriggerOffer.Once;
        if (block.PrintedReference is null || block.PerPair)
            offers |= TriggerOffer.Object | TriggerOffer.BattlefieldCreature | TriggerOffer.WatchedSubject;
        if (block.Kind is BlockKind.BecomesBlocked or BlockKind.Unblocked)
            offers |= TriggerOffer.DefendingPlayer;
        return offers;
    }

    internal override bool AcceptsPair(TriggerDef trigger, EffectDef effect) => trigger switch
    {
        TriggerDef.BlockChange { Kind: BlockKind.AttacksOrBlocks, Host: { Attachment: Attachment.Enchanted } }
            when effect is EffectDef.SacrificeSource { AtEndOfCombat: false } => true,
        TriggerDef.BlockChange { Kind: BlockKind.AttacksOrBlocks } => effect is EffectDef.DealDamage or EffectDef.GainLife or EffectDef.LoseLife,
        // Two creatures stand in the sentence of a watched pair, and the ability holds one of them.
        TriggerDef.BlockChange { PerPair: true, PrintedReference: null } watched => watched.NamesPartner(effect) || !NamesACreature(effect),
        _ => true,
    };

    private static bool NamesACreature(EffectDef effect) => TriggerProduct.InstructionOf(effect) is not { } row
        || (row.Needs(effect) & (TriggerOffer.Object | TriggerOffer.BattlefieldCreature | TriggerOffer.WatchedSubject | TriggerOffer.ObjectController)) != 0;

    internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.BlockChange)trigger).PrintedReference;
    internal override string SourceReferenceParameter => nameof(TriggerDef.BlockChange.PrintedReference);

    protected override string? SourceIn(TriggerDef.BlockChange trigger, DefinitionSourceWriter writer)
    {
        if (writer.Filter(trigger.What) is not { } what) return null;
        var options = new List<string>();
        if (trigger.Host is { } host) options.Add($"Host = {host.SourceIn(writer)}");
        if (trigger.Opposite is { } filter)
        {
            if (writer.Filter(filter) is not { } opposite) return null;
            options.Add($"Opposite = {opposite}");
        }
        if (trigger.PerPair) options.Add("PerPair = true");
        if (trigger.Another) options.Add("Another = true");
        if (trigger.SaysWhen) options.Add("SaysWhen = true");
        var self = trigger.PrintedReference is { } printed ? $", PrintedReference: {writer.Self(printed)}" : "";
        var create = $"new TriggerDef.BlockChange(TriggerDef.BlockEventKind.{trigger.Kind}, {what}, TriggerPlayer.{trigger.Whose}{self})";
        return options.Count == 0 ? create : create + $" {{ {string.Join(", ", options)} }}";
    }
}

/// <summary>CR 509.3a-g. The presence of an opposite noun selects a pair, unless “one or more” asks for a group.</summary>
public sealed class BlockChangeTriggerFamily : INodeFamily<TriggerDef.BlockChange>
{
    private const string Whenever = "Whenever ";
    private const string When = "When ";
    private const string Group = "one or more ";
    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);
    private static readonly ObjectFilter BlueOrBlack = Creature & (ObjectFilter.Is(ManaColor.Blue) | ObjectFilter.Is(ManaColor.Black));
    private static readonly ObjectFilter BlackOrRed = Creature & (ObjectFilter.Is(ManaColor.Black) | ObjectFilter.Is(ManaColor.Red));

    public string Id => "trigger.block-change";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.BlockChange);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 509.3", "CR 509.4");

    public TriggerDef.BlockChange? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text.AsSpan();
        var saysWhen = text.StartsWith(When, StringComparison.Ordinal);
        if (!saysWhen && !text.StartsWith(Whenever, StringComparison.Ordinal)) return null;
        text = text[(saysWhen ? When.Length : Whenever.Length)..];
        var index = text.IndexOf(" block", StringComparison.Ordinal);
        var becomes = text.IndexOf(" becomes blocked", StringComparison.Ordinal);
        var attacks = text.IndexOf(" attacks", StringComparison.Ordinal);
        if (attacks >= 0 && (index < 0 || attacks < index)) index = attacks;
        if (becomes >= 0 && (index < 0 || becomes < index)) index = becomes;
        if (index <= 0 || ReadVerb(text[index..], out var opposite) is not { } kind) return null;
        var noun = text[..index].ToString();
        var self = noun != WholeLineFamily.OwnName && SelfReference.IsWholeReference(noun, phrase.Card);
        // The older self rows retain their existing card definitions and proofs (CR 509.3a-b).
        if (self && (kind == BlockKind.AttacksOrBlocks || kind == BlockKind.Blocks
            && (opposite.SequenceEqual("a creature") || saysWhen && opposite.IsEmpty))) return null;
        TriggerDef.BlockChange? read = self ? new(kind, Creature) { PrintedReference = noun }
            : noun is "enchanted creature" or "equipped creature"
                && grammar.Read<Affected.AttachedHost>(NodeKind.Filter, phrase with { Text = noun }) is { } host
                ? new(kind, Creature) { Host = host }
            : PermanentPhrase.Read(noun, phrase.Card, either: true, atAttack: true) is { } subject && IsCombatant(subject.What)
                ? new(kind, subject.What, subject.Whose) { Another = subject.Another } : null;
        if (read is null) return null;
        if (!opposite.IsEmpty)
        {
            var group = opposite.StartsWith(Group, StringComparison.Ordinal);
            var nounWords = (group ? opposite[Group.Length..] : opposite).ToString();
            var qualified = nounWords switch
            {
                "blue and/or black creatures" when group => new PermanentPhrase(BlueOrBlack, TriggerPlayer.APlayer, false),
                "a black or red creature" when !group => new PermanentPhrase(BlackOrRed, TriggerPlayer.APlayer, false),
                _ => PermanentPhrase.Read(nounWords, phrase.Card, plural: group, either: true, atAttack: true),
            };
            if (qualified is not { Whose: TriggerPlayer.APlayer, Another: false } other || !IsCombatant(other.What)) return null;
            read = read with { Opposite = other.What, PerPair = !group };
        }
        return read with { SaysWhen = saysWhen };
    }

    private static TriggerDef.BlockEventKind? ReadVerb(ReadOnlySpan<char> text, out ReadOnlySpan<char> opposite)
    {
        opposite = default;
        if (text.SequenceEqual(" attacks and isn't blocked")) return BlockKind.Unblocked;
        if (text.SequenceEqual(" attacks or blocks")) return BlockKind.AttacksOrBlocks;
        if (text.SequenceEqual(" blocks or becomes blocked")) return BlockKind.Either;
        if (text.SequenceEqual(" becomes blocked")) return BlockKind.BecomesBlocked;
        if (text.SequenceEqual(" blocks")) return BlockKind.Blocks;
        if (text.StartsWith(" blocks or becomes blocked by ", StringComparison.Ordinal))
        {
            opposite = text[" blocks or becomes blocked by ".Length..];
            return opposite.IsEmpty ? null : BlockKind.Either;
        }
        if (text.StartsWith(" becomes blocked by ", StringComparison.Ordinal))
        {
            opposite = text[" becomes blocked by ".Length..];
            return opposite.IsEmpty ? null : BlockKind.BecomesBlocked;
        }
        if (!text.StartsWith(" blocks ", StringComparison.Ordinal)) return null;
        opposite = text[" blocks ".Length..];
        return opposite.IsEmpty ? null : BlockKind.Blocks;
    }

    private static bool IsCombatant(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature } => true,
        ObjectFilter.And(var a, var b) => IsCombatant(a) || IsCombatant(b),
        ObjectFilter.Or(var a, var b) => IsCombatant(a) && IsCombatant(b),
        _ => ObjectAttacksTriggerFamily.IsCreatureSubtype(filter),
    };

    internal static string Body(TriggerDef.BlockChange node)
    {
        var noun = node.PrintedReference ?? (node.Host is { } host ? host.Attachment switch
        {
            Attachment.Enchanted => "enchanted creature",
            Attachment.Equipped => "equipped creature",
            _ => null,
        } : PermanentPhrase.Print(new(node.What, node.Whose, node.Another), either: true, atAttack: true));
        var verb = node.Kind switch
        {
            BlockKind.Blocks => " blocks",
            BlockKind.BecomesBlocked => " becomes blocked",
            BlockKind.Either => " blocks or becomes blocked",
            BlockKind.AttacksOrBlocks => " attacks or blocks",
            BlockKind.Unblocked => " attacks and isn't blocked",
            _ => throw new ArgumentOutOfRangeException(nameof(node)),
        };
        if (noun is null) throw new InvalidOperationException("The block event has no printed subject.");
        if (node.Opposite is null) return noun + verb;
        var opposite = !node.PerPair && node.Opposite == BlueOrBlack ? "blue and/or black creatures"
            : node.PerPair && node.Opposite == BlackOrRed ? "a black or red creature"
            : PermanentPhrase.Print(new(node.Opposite, TriggerPlayer.APlayer, false), plural: !node.PerPair, either: true, atAttack: true)
                ?? throw new InvalidOperationException("The block event has no printed opposite creature.");
        return noun + verb + (node.Kind == BlockKind.Blocks ? " " : " by ") + (node.PerPair ? "" : Group) + opposite;
    }

    public string Render(TriggerDef.BlockChange node, IRenderer renderer) => (node.SaysWhen ? When : Whenever) + Body(node);
}
