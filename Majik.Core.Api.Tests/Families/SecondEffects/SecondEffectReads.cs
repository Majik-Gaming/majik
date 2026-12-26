using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DoneRecords;
using Majik.Core.Api.Tests.DoneRecords.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal enum ReadTime { Unknown, Layers, Offer, Pay, Mana, Resolve, Event, LookBack, PreCheck, Expiry }

internal readonly record struct ReadKey(string Reader, string Role, string Property, ReadTime Time)
{
    public override string ToString() => $"{Role}/{Property}/{Time}";
}

internal readonly record struct LineSlot(string Card, int Line, int Face, LineSection Section, string Citation, string Path);
internal sealed record ReadSlot(LineSlot Line, ReadKey Key, object? Node, bool Playable, string? Exclusion = null);

internal static class SecondEffectReads
{
    internal const string Tron = nameof(TronLandHelper);
    private const string Named = "named proofs";
    private static readonly ConcurrentDictionary<Type, NodeWalk> NodeWalks = new();
    internal static IReadOnlyList<Type> TestTypes { get; } = typeof(SecondEffectReads).Assembly.GetTypes();

    internal static IReadOnlyList<ReadSlot> Catalog()
    {
        var repo = EmbeddedCardRepository.Shared;
        var slots = new List<ReadSlot>();
        foreach (var (name, record) in CardRecords.All.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (repo.GetByName(name) is not { IsAnotherPrinting: false } card || card.Name != name) continue;
            using var readings = LineReadingCache.Enter();
            // The published catalog counts complete, current records. Evidence also checks game admission.
            var playable = CardRecords.Judge(card, record) is null;
            var printed = PrintedLines.Of(card);
            foreach (var claim in record.Lines)
            foreach (var citation in claim.ProvedBy.DefaultIfEmpty(""))
            {
                var line = claim.Line >= 0 && claim.Line < printed.Count ? printed[claim.Line] : null;
                var location = new LineSlot(name, claim.Line, line is null ? -1 : ConstructedLines.FaceOf(card, line.Face),
                    line?.Section ?? default, citation, "");
                if (line is null || line.RecordText != claim.Text)
                    slots.Add(Unknown(location, ReaderName(citation), "stale occurrence", playable));
                else if (claim.Line == 0)
                    slots.Add(new(location, new("characteristics", "printed frame", "none", ReadTime.Unknown),
                        null, playable, "CR 109.3, 201–208 (printed frame)"));
                else
                    ReadCitation(card, line, location, playable, slots);
            }
        }
        return slots;
    }

    private static void ReadCitation(
        CardEntity card, PrintedLine line, LineSlot location, bool playable, List<ReadSlot> slots)
    {
        var citation = location.Citation;
        var reader = ReaderName(citation);
        if (reader == Named)
        {
            if (citation is
                nameof(EldraziTronLandsInAGameTests) + "." + nameof(EldraziTronLandsInAGameTests.UrzasMine_MakesTwoWithBothOtherTronLands_OneOtherwise)
                or nameof(EldraziTronLandsInAGameTests) + "." + nameof(EldraziTronLandsInAGameTests.UrzasPowerPlant_MakesTwoWithBothOtherTronLands_OneOtherwise)
                or nameof(EldraziTronLandsInAGameTests) + "." + nameof(EldraziTronLandsInAGameTests.UrzasTower_MakesThreeWithBothOtherTronLands_OneOtherwise)
                or nameof(EldraziTronLandsInAGameTests) + "." + nameof(EldraziTronLandsInAGameTests.Tron_TheThreeLandsAlone_PaySevenMana_AndTwoOfThemDoNot))
            {
                var mana = location with { Path = Tron };
                // CR 605.3b: the lands are read as the mana ability immediately resolves.
                slots.Add(new(mana, new(Tron, "operand/mana condition", "copy", ReadTime.Mana), Tron, playable));
                slots.Add(new(mana, new(Tron, "operand/mana condition", "Subtypes", ReadTime.Mana), Tron, playable));
            }
            else slots.Add(Unknown(location, Named, citation.Length == 0 ? "no citation" : citation, playable));
            return;
        }

        var matched = false;
        foreach (var family in ConstructedLines.CitationReaders[reader])
        {
            if (family.ReadCited(card, line, citation) is not { } reading) continue;
            matched = true;
            var (abilities, spell) = DefinitionGenerator.DefineReading(card, line, family, reading);
            var walker = new ReadWalker(location, family.Name, playable, slots);
            var refineEntry = (family.Name is "triggered" or "enters-tapped")
                && location.Face >= 0 && location.Face < card.Print.Faces.Count;
            for (var slot = 0; slot < abilities.Count; slot++)
            {
                var first = slots.Count;
                walker.Visit(abilities[slot], $"ability[{slot}]", "operand", ReadTime.Resolve);
                if (!refineEntry) continue;
                var end = slots.Count;
                for (var i = first; i < end; i++)
                {
                    var read = slots[i];
                    if (read is ({ Key.Reader: "triggered", Node: TriggerDef.EntersSelf }
                        or { Key.Reader: "enters-tapped", Node: EntersTappedDef }))
                        foreach (var entry in EntryAbilitySecondEffects.Refine(read, card.Print.Faces[location.Face].Printed))
                        {
                            slots.Insert(++i, entry);
                            end++;
                        }
                }
            }
            if (spell is not null)
                walker.Visit(spell, "spell", "operand", ReadTime.Resolve);
            if (abilities.Count == 0 && spell is null)
                slots.Add(Unknown(location, family.Name, "no typed definition", playable));
        }
        if (!matched) slots.Add(Unknown(location, reader, "citation no longer reads", playable));
    }

    private static string ReaderName(string citation)
    {
        if (!citation.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal)) return Named;
        var open = citation.IndexOf('(');
        return open < 0 ? citation : citation[CardRecords.FamilyProofPrefix.Length..open];
    }

    internal static IReadOnlyList<ReadSlot> Walk(object definition, LineSlot line, string reader, bool playable)
    {
        var walker = new ReadWalker(line, reader, playable, []);
        walker.Visit(definition, line.Path, "operand", ReadTime.Resolve);
        return walker.Slots;
    }

    internal sealed class ReadWalker(LineSlot line, string reader, bool playable, List<ReadSlot> slots)
    {
        internal List<ReadSlot> Slots { get; } = slots;
        internal string Reader => reader;
        internal bool Playable => playable;

        internal void Visit(object node, string path, string role, ReadTime time, ObjectFilter? expression = null)
        {
            var type = node.GetType();
            var walk = NodeWalks.GetOrAdd(type, DescribeNode);
            var location = line with { Path = path };
            var start = Slots.Count;
            expression ??= node as ObjectFilter;
            var read = new ReadContext(this, node, location, role, time, expression);
            if (walk.Reader is { } classification)
            {
                if (classification.Read(node, ref read) == ReadFlow.Stop) return;
            }
            else if (node is TriggerDef)
            {
                // Unclassified triggers name the subject; their children cannot classify the triggering event.
                read.Uncovered("subject/" + type.Name);
                return;
            }
            else if (node is CostDef)
                read.EnterCost();
            else if (node is ConditionDef)
                read.Role += "/condition";

            role = read.Role;
            time = read.Time;
            foreach (var property in walk.Children)
            {
                if (property.GetValue(node) is not { } child) continue;
                var next = path + "." + property.Name;
                if (child is IEnumerable items)
                {
                    var i = 0;
                    foreach (var item in items) Visit(item!, $"{next}[{i++}]", role, time, expression);
                }
                else if (read.ReadChild?.Invoke(property.Name, child, read) != true)
                    Visit(child, next, role, time, expression);
            }

            // An operation that holds nothing but fixed values still does something with them (a discover, a free
            // cast up to a mana value): it is unclassified, and its values being fixed does not exclude it.
            // A selector or filter that picks by identity alone is excluded for that, not unclassified.
            if (Slots.Count != start)
            {
                if (node is Selector or ObjectFilter) return;
                for (var i = start; i < Slots.Count; i++)
                    if (Slots[i].Exclusion is null) return;
            }
            read.Uncovered(role + "/" + type.Name);
        }
    }

    private readonly record struct NodeWalk(SecondEffectRead? Reader, PropertyInfo[] Children);

    private static NodeWalk DescribeNode(Type type) =>
        new(SecondEffectReadRegistry.All.GetValueOrDefault(type), ChildProperties(type));

    // Traverse the immutable operation data, including the element types of definition sequences.
    private static PropertyInfo[] ChildProperties(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.GetIndexParameters().Length == 0 && IsOperation(p.PropertyType)).ToArray();

    private static bool IsOperation(Type type) =>
        typeof(IDefinitionData).IsAssignableFrom(type) || typeof(Selector).IsAssignableFrom(type)
        || typeof(ObjectFilter).IsAssignableFrom(type) || typeof(CostAmount).IsAssignableFrom(type)
        || typeof(CostSpellFilter).IsAssignableFrom(type) || typeof(LayerPart).IsAssignableFrom(type)
        || typeof(Quantity).IsAssignableFrom(type) || typeof(PtFormula).IsAssignableFrom(type)
        || typeof(DurationDef).IsAssignableFrom(type) || typeof(Delegate).IsAssignableFrom(type)
        || type == typeof(DurationCondition) || type == typeof(ContinuousEffectDef) || type == typeof(TargetSpec)
        || type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Seq<>)
            || type.GetGenericTypeDefinition() == typeof(System.Collections.Immutable.ImmutableArray<>))
            && IsOperation(type.GetGenericArguments()[0]);

    internal static ReadSlot Unknown(LineSlot line, string reader, string role, bool playable) =>
        new(line, new(reader, role, "uncovered", ReadTime.Unknown), null, playable);
}
