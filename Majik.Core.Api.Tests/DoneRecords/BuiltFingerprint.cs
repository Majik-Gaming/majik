using System.Reflection;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>
/// What a game holds after it built one card from a given row of card data: every object reachable from the game, by
/// type, with its flags, numbers and enum values, and for an instant or sorcery the spell definition the game's resolver
/// gives. Two rows that build the same thing have the same fingerprint, so a printed line a row can lose without changing
/// it is a line the game does nothing with.
/// <para>Text is not part of it: a card keeps its printed text whether the engine reads it or not. An effect that reads
/// its line only as it resolves is read while the fingerprint is taken.</para>
/// <para>Two builds of one row share some objects with each other and with every other game of the process. None of
/// those may change once it is made, or the fingerprint depends on what another game did between the two builds
/// (<see cref="BuiltFingerprintTests"/>).</para>
/// </summary>
internal static class BuiltFingerprint
{
    /// <summary>A repository that answers one name with a changed row.</summary>
    private sealed class OneRow(CardEntity row) : ICardRepository
    {
        private readonly ICardRepository _pool = EmbeddedCardRepository.Shared;
        public CardEntity? GetByName(string name) => name == row.Name ? row : _pool.GetByName(name);
        public IReadOnlyList<CardEntity> Search(string? q, bool implementedOnly, int limit, IReadOnlyList<string>? colors = null,
            IReadOnlyList<string>? types = null, IReadOnlyList<int>? cmcBuckets = null) =>
            _pool.Search(q, implementedOnly, limit, colors, types, cmcBuckets);
        public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) => _pool.GetByNames(names);
        public bool IsImplemented(string name) => _pool.IsImplemented(name);
        public void SetImplemented(string name, bool value) => throw new NotSupportedException();
    }

    /// <summary>A copy of <paramref name="row"/> that prints <paramref name="oracle"/>.</summary>
    internal static CardEntity Printing(CardEntity row, string oracle, string? name = null)
    {
        var copy = (CardEntity)typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(row, null)!;
        // What the row read from its old text is read again.
        foreach (var field in typeof(CardEntity).GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
            if (field.Name is "_printedDefinition" or "_wouldDieClause") field.SetValue(copy, null);
            else if (field.Name is "_playable") field.SetValue(copy, 0);
        copy.OracleText = oracle;
        if (name is not null) copy.Name = name;
        return copy;
    }

    /// <summary>What reflection says of each type met, kept by the caller for the builds of one run.</summary>
    internal sealed class Types
    {
        internal Dictionary<Type, string> Names { get; } = [];
        internal Dictionary<Type, List<(FieldInfo Field, string Label)>> Fields { get; } = [];
    }

    internal static Dictionary<string, int> Of(CardEntity row, Types? types = null) => Take(row, types).Print;

    /// <summary>The fingerprint, and the objects it was taken from.</summary>
    internal static (Dictionary<string, int> Print, IReadOnlySet<object> Objects) Take(CardEntity row, Types? types = null)
    {
        var repo = new OneRow(row);
        var table = new List<SeatSetup> { new("a", [DeckCardShellBuilder.Build(row)]), new("b", Array.Empty<ICard>()) };
        using var facade = GameFacade.Create(new GameSetup(table, repo, new GameOptions { UnprovedCardsArePlayable = false }));
        var print = new Dictionary<string, int>(StringComparer.Ordinal);
        var roots = new Stack<object>();
        roots.Push(facade);
        if (row.TypeLine.Contains("Instant", StringComparison.Ordinal) || row.TypeLine.Contains("Sorcery", StringComparison.Ordinal))
        {
            var game = GameBuilder.BuildDetached("Caster");
            using var scope = game.EnterScope();
            var card = DeckCardShellBuilder.Build(row);
            card.SetOwner(game.Players[0]);
            card.SetController(game.Players[0]);
            var definition = SpellDefinitionResolverFactory.Create(repo, game.Services)!(card, game.Players[0], null);
            if (definition is null) print["no spell definition"] = 1;
            else roots.Push(definition);
        }
        return (print, Walk(roots, print, types ?? new Types()));
    }

    internal static bool Same(Dictionary<string, int> left, Dictionary<string, int> right) =>
        left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out var n) && n == entry.Value);

    /// <summary>
    /// The effects an ability reads from its line only as it resolves, read now: a part of the line no reader takes is
    /// then missing here, as it would be in the game. The two such effects keep the text and nothing built from it.
    /// </summary>
    private static IEnumerable<object> ReadAtResolution(object current)
    {
        var type = current.GetType();
        if (type.Name == "ControllersEffects" && type.DeclaringType == typeof(OracleTriggeredAbilityBinder))
        {
            var source = (ICard)Field(current, "source")!;
            var read = typeof(OracleTriggeredAbilityBinder).GetMethod("BuildEffects", BindingFlags.NonPublic | BindingFlags.Static)!;
            using var scope = source.Owner!.Game!.EnterScope();
            return ((IEnumerable<IEffect>)read.Invoke(null,
                [Field(current, "effectText"), source.Owner, source, Field(current, "allPlayers")])!).ToList();
        }
        if (current is PrintedEffectTextEffect)
        {
            var source = (ICard)Field(current, "_card")!;
            var bind = type.GetMethod("Bind", BindingFlags.NonPublic | BindingFlags.Static)!;
            var owner = source.Owner!;
            using var scope = owner.Game!.EnterScope();
            return bind.Invoke(null, [Field(current, "_text"), source, owner, owner.Game.Services]) is { } definition
                ? [definition] : ["unread"];
        }
        return [];
    }

    // A primary constructor's captured parameter is a field named "<name>P".
    private static object? Field(object of, string name) => of.GetType()
        .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
        .Single(f => f.Name == name || f.Name == $"<{name}>P").GetValue(of);

    // One word, or a keyword of two.
    private static bool IsShort(string word) =>
        !word.Contains(' ') || word.Equals("First strike", StringComparison.OrdinalIgnoreCase) || word.Equals("Double strike", StringComparison.OrdinalIgnoreCase);

    private static bool TemplateWords(string typeName, string words) =>
        typeName.StartsWith("Majik.Core.CardData.SpellTemplates.", StringComparison.Ordinal) && !words.EndsWith('.');

    private static HashSet<object> Walk(Stack<object> queue, Dictionary<string, int> print, Types types)
    {
        var (names, fieldsOf) = (types.Names, types.Fields);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Note(string entry) => print[entry] = print.GetValueOrDefault(entry) + 1;
        while (queue.Count > 0)
        {
            var current = queue.Pop();
            if (current is CardEntity) continue;
            var type = current.GetType();
            // A cost is its symbols, however many objects hold it: ManaCost.Parse gives every game of the process the same
            // object, which keeps the plain costs it can be paid as once a payment asks for them. So each use of it counts
            // ("{T}: Add {G}" is not hidden by another green ability), and nothing in it is walked.
            if (current is ManaCost amount)
            {
                Note($"{type.Name} {amount.ToBraceString()}, at least {amount.MinimumTotal}");
                continue;
            }
            if (current is ICardRepository or MemberInfo or Assembly or System.Random or string
                or Majik.Core.Definitions.CardDefinition or Majik.Core.Definitions.PrintedFace
                || !seen.Add(current)) continue;
            if (type.Namespace is { } space && (space.StartsWith("System.Threading", StringComparison.Ordinal)
                || space.StartsWith("Microsoft", StringComparison.Ordinal))) continue;
            if (!names.TryGetValue(type, out var typeName)) names[type] = typeName = type.ToString();
            // A colour in a list of colours, a type in a set of types: the value is what was bound.
            if (type.IsEnum)
            {
                Note($"{typeName}={current}");
                continue;
            }
            Note(typeName);
            // A request that is judged by its phrase: TargetCandidateService reads every word of it, which
            // TargetCandidateService.UnreadRestriction's guard holds.
            if (current is TargetRequest { ReadsItsPhrase: true } request) Note($"target: {request.Description}");
            // The printed reference is spelling data; its presence changes when the exiled cards return (CR 610.3).
            if (current is Majik.Core.Definitions.EffectDef.Exile { UntilSourceLeaves: not null })
                Note("exile duration: until the source leaves");
            foreach (var effect in ReadAtResolution(current)) queue.Push(effect);
            if (current is Array array)
            {
                if (!type.GetElementType()!.IsPrimitive)
                    foreach (var item in array)
                        if (item is string text) { if (text.Trim() is var word && IsShort(word)) Note($"{typeName}[]={word}"); }
                        else if (item is not null) queue.Push(item);
                continue;
            }
            if (current is Delegate function)
            {
                Note($"fn {function.Method.DeclaringType?.Name}.{function.Method.Name}");
                if (function.Target is not null) queue.Push(function.Target);
                continue;
            }
            if (!fieldsOf.TryGetValue(type, out var fields))
            {
                var found = new List<(FieldInfo, string)>();
                for (var at = type; at is not null && at != typeof(object); at = at.BaseType)
                    foreach (var field in at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (!field.FieldType.IsPrimitive || field.FieldType == typeof(bool) || field.FieldType == typeof(int) || field.FieldType == typeof(long))
                            found.Add((field, $"{typeName}.{field.Name}="));
                fieldsOf[type] = fields = found;
            }
            foreach (var (field, label) in fields)
            {
                if (field.GetValue(current) is not { } value) continue;
                var valueType = value.GetType();
                if (valueType.IsEnum || value is bool or int or long)
                {
                    // A pair ("two +1/+1 counters") is a System type that holds what was bound.
                    if (typeName.StartsWith("Majik", StringComparison.Ordinal) || typeName.StartsWith("System.ValueTuple", StringComparison.Ordinal)
                        || typeName.StartsWith("System.Collections.Generic.KeyValuePair", StringComparison.Ordinal)) Note($"{label}{value}");
                }
                // A word an effect holds (a token's subtype, a keyword) is part of what was bound. A sentence
                // is printed text, which a card keeps whether the engine reads it or not.
                else if (value is string text)
                {
                    // A spell template holds the few words it took ("green and white"), not the sentence.
                    if (text.Trim() is var word && (IsShort(word) || TemplateWords(typeName, word))) Note($"{label}{word}");
                }
                else if (!valueType.IsPrimitive && value is not Guid) queue.Push(value);
            }
        }
        return seen;
    }
}
