using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>
/// What one call of the definition generator has already read of a card. Every family reads every line, so the card is
/// cut into lines and a line's self-references are marked hundreds of times over; inside <see cref="Enter"/> each is
/// done once. It is this thread's, lasts only as long as the scope, and holds nothing outside one: the game path never
/// opens one. A card is not changed while it is generated.
/// </summary>
internal static class LineReadingCache
{
    [ThreadStatic] private static Scope? _current;

    internal static Scope? Current => _current;

    internal static Scope Enter() => _current = new Scope(_current);

    internal sealed class Scope(Scope? outer) : IDisposable
    {
        internal Dictionary<CardEntity, PrintedLines.Source> Lines { get; } = [];
        internal Dictionary<(CardEntity Card, string Line), string> Marked { get; } = [];

        /// <summary>A line without its reminder text (<see cref="LineText.Bare"/>).</summary>
        internal Dictionary<string, string> Bare { get; } = new(StringComparer.Ordinal);

        /// <summary>The names a card calls itself by and the nouns after "this" (<see cref="SelfReference"/>).</summary>
        internal Dictionary<CardEntity, (string Name, bool Shortened)[]> Names { get; } = [];
        internal Dictionary<CardEntity, string[]> Nouns { get; } = [];

        /// <summary>What a reader read of a phrase in a session with no target yet (<see cref="Grammar.Session.Once"/>).</summary>
        internal Dictionary<(Grammar, object Reader, NodeKind, Phrase), (object? Node, Targeting.TargetSpec[] Declared)> Read { get; } = [];

        /// <summary>The one card a citation's words stand for, so a line read back on it is read once
        /// (<see cref="Families.TriggeredLineFamily.Host"/>).</summary>
        internal Dictionary<string, CardEntity> Hosts { get; } = new(StringComparer.Ordinal);

        /// <summary>The spell the line families make of one paragraph of a card alone
        /// (<see cref="Families.SpellStepReader.Claim"/>).</summary>
        internal Dictionary<(CardEntity Card, string Words), Definitions.SpellDef?> Claims { get; } = [];

        /// <summary>The spell one mode's words make of a face of a card (<see cref="Families.OneLineSpell"/>).</summary>
        internal Dictionary<(string Name, string Type, string? Cost, string Words), (WholeLineFamily Family, LineReading Reading, Definitions.SpellDef Spell)?>
            OneLines { get; } = [];

        /// <summary>Each quoted token line read against the same bearer, including rejected readings.</summary>
        internal Dictionary<(string Text, Seq<CardSubtype> Subtypes, string? Name, CardType? ExtraType, bool Legendary, TokenQuoteJoin Join),
            QuotedAbilityDef?>? TokenQuotes { get; set; }

        /// <summary>A modal line's spell after its modes and generated form have been checked.</summary>
        internal Dictionary<LineReading, Definitions.SpellDef?>? ModalDefinitions { get; set; }

        public void Dispose() => _current = outer;
    }
}
