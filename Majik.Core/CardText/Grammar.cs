using System.Reflection;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// The one grammar (line-shape proof design 6): the registered node families, asked for a phrase of a kind. A family
/// reads a whole phrase or nothing; a phrase two families read to different nodes is a conflict, never "the first
/// of several" (4.4). One <see cref="Session"/> reads or renders one ability and keeps its targets.
/// </summary>
public sealed class Grammar
{
    private readonly IReadOnlyList<Entry> _entries;

    public Grammar(IEnumerable<INodeFamily> families) =>
        _entries = [.. families.Select(f => new Entry(f))];

    /// <summary>The families of the engine's own assembly.</summary>
    public static Grammar Engine { get; } = new(NodeFamilyRegistry.Discover(typeof(Grammar).Assembly));

    public IReadOnlyList<INodeFamily> Families => [.. _entries.Select(e => e.Family)];

    public Session Start(CardEntity? card = null) => new(this, card);

    /// <summary>A printed line read whole into an ability, or null. Its leaves retain their printed self-references.</summary>
    public TNode? ReadLine<TNode>(string line, CardEntity card, out Session session)
        where TNode : notnull, IEquatable<TNode>
    {
        session = Start(card);
        return session.Read<TNode>(NodeKind.Ability, new Phrase(line, card));
    }

    internal TNode? ReadLine<TNode>(PrintedLine line, CardEntity card, out Session session)
        where TNode : notnull, IEquatable<TNode>
    {
        var face = line.Face is null ? card : LineText.FaceEntity(card, line.Face);
        session = Start(face);
        return face is not null ? session.ReadOccurrence<TNode>(line, card) : default;
    }

    /// <summary>Read ability syntax with a host for self-reference. The caller owns the enclosing rule.</summary>
    internal TNode? ReadAbilitySyntax<TNode>(string text, CardEntity? host, out Session session)
        where TNode : notnull, IEquatable<TNode>
    {
        session = Start(host);
        return session.ReadCore<TNode>(NodeKind.Ability, new Phrase(text, host));
    }

    internal ActivatedAbilityDef? ReadClassOrCaseActivation(PrintedLine line, CardEntity face)
    {
        if (!PrintedLines.Contains(face, line) || line.Face is not null
            || line.IsGrouped || line.Context != PrintedParagraphContext.None) return null;
        var body = line.Section switch
        {
            { Kind: SectionKind.None } => line.Text,
            { Kind: SectionKind.ClassLevel } => line.Text,
            { Kind: SectionKind.Case, Label: "Solved" } => line.Text["Solved — ".Length..],
            _ => null,
        };
        return body is null ? null : ReadAbilitySyntax<ActivatedAbilityDef>(body, face, out _);
    }

    private sealed class Entry
    {
        private readonly Func<Phrase, IGrammar, object?> _read;
        private readonly Func<object, IRenderer, string> _render;

        public Entry(INodeFamily family)
        {
            Family = family;
            var contract = family.GetType().GetInterfaces()
                .Single(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(INodeFamily<>));
            var read = contract.GetMethod("Read")!;
            var render = contract.GetMethod("Render")!;
            _read = (phrase, grammar) => read.Invoke(family, [phrase, grammar]);
            _render = (node, renderer) => (string)render.Invoke(family, [node, renderer])!;
        }

        public INodeFamily Family { get; }

        // Asked of every family for every phrase: no closure is made for a call.
        public object? Read(Phrase phrase, IGrammar grammar)
        {
            try { return _read(phrase, grammar); }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        public string Render(object node, IRenderer renderer) => Unwrap(() => _render(node, renderer))!;

        // A family's own exception, not the reflection wrapper's.
        private static T Unwrap<T>(Func<T> call)
        {
            try { return call(); }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }
    }

    /// <summary>Two families read one phrase to different nodes.</summary>
    public sealed class ConflictException(string phrase, IReadOnlyList<string> families)
        : InvalidOperationException($"\"{phrase}\" is read to different nodes by {string.Join(" and ", families)}.");

    /// <summary>One ability being read or rendered: its targets and its card.</summary>
    public sealed class Session : IGrammar, IRenderer
    {
        private readonly Grammar _grammar;
        private readonly List<TargetSpec> _targets = [];

        internal Session(Grammar grammar, CardEntity? card)
        {
            _grammar = grammar;
            Card = card;
        }

        public CardEntity? Card { get; }

        public IReadOnlyList<TargetSpec> Targets => _targets;

        public TNode? Read<TNode>(NodeKind kind, Phrase phrase)
            where TNode : notnull, IEquatable<TNode>
        {
            phrase = phrase with { Card = phrase.Card ?? Card };
            if (kind == NodeKind.Ability && phrase.Card is { } card)
                return LineText.UnconditionalParagraph(card, LineText.Bare(phrase.Text),
                    includeModal: typeof(TNode) == typeof(LineReading), includeAnchored: typeof(TNode) == typeof(LineReading))
                    is { } printed
                    ? ReadOccurrence<TNode>(printed, card) : default;
            return ReadCore<TNode>(kind, phrase);
        }

        internal TNode? ReadOccurrence<TNode>(PrintedLine line, CardEntity card)
            where TNode : notnull, IEquatable<TNode>
        {
            if (!PrintedLines.Contains(card, line)) return default;
            if (typeof(TNode) == typeof(LineReading))
                return LineText.IsUnconditional(line) || LineText.IsUnconditionalModal(line) || LineText.IsUnconditionalAnchoredChoice(line)
                    ? ReadCore<TNode>(NodeKind.Ability, new Phrase(line.RecordText, card) { Occurrence = line }) : default;
            if (!LineText.IsUnconditional(line)) return default;
            var face = line.Face is null ? card : LineText.FaceEntity(card, line.Face);
            return face is null ? default : ReadCore<TNode>(NodeKind.Ability, new Phrase(line.Text, face));
        }

        internal TNode? ReadCore<TNode>(NodeKind kind, Phrase phrase)
            where TNode : notnull, IEquatable<TNode> =>
            Once(typeof(TNode), kind, phrase, static (session, kind, phrase) => session.AskFamilies<TNode>(kind, phrase));

        // The generator asks one card for one phrase many times over (each event of the trigger product adds askers).
        // A session with no target yet reads a phrase the same way every time, so inside a LineReadingCache scope each
        // reader reads it once a card; its refusal is held too.
        internal TNode? Once<TNode>(object reader, NodeKind kind, Phrase phrase, Func<Session, NodeKind, Phrase, TNode?> read)
        {
            if (_targets.Count != 0 || LineReadingCache.Current is not { } cache) return read(this, kind, phrase);
            var key = (_grammar, reader, kind, phrase);
            if (cache.Read.TryGetValue(key, out var held))
            {
                _targets.AddRange(held.Declared);
                return held.Node is TNode same ? same : default;
            }

            var node = read(this, kind, phrase);
            // What a refusal left declared is no reading's: nothing of it is held.
            cache.Read[key] = (node, node is null || _targets.Count == 0 ? [] : [.. _targets]);
            return node;
        }

        private TNode? AskFamilies<TNode>(NodeKind kind, Phrase phrase)
            where TNode : notnull, IEquatable<TNode>
        {
            var found = new List<(string Family, TNode Node, List<TargetSpec> Declared)>();
            var mark = _targets.Count;
            foreach (var entry in _grammar._entries.Where(e => e.Family.Kind == kind && typeof(TNode).IsAssignableFrom(e.Family.NodeType)))
            {
                var node = entry.Read(phrase, this);
                // A trial declares no target for good: what the family that read declared is kept and declared again below.
                if (node is TNode read) found.Add((entry.Family.Id, read, _targets.GetRange(mark, _targets.Count - mark)));
                _targets.RemoveRange(mark, _targets.Count - mark);
            }

            if (found.Count == 0) return default;
            if (found.Count > 1 && found.Select(f => f.Node).Distinct().Count() > 1)
                throw new ConflictException(phrase.Text, [.. found.Select(f => f.Family)]);
            // The winner is not read a second time: its node and the targets it declared are the reading.
            _targets.AddRange(found[0].Declared);
            return found[0].Node;
        }

        public int DeclareTarget(TargetSpec spec)
        {
            _targets.Add(spec);
            return _targets.Count - 1;
        }

        public string Render<TNode>(NodeKind kind, TNode node)
            where TNode : notnull, IEquatable<TNode>
        {
            var type = node.GetType();
            var families = _grammar._entries.Where(e => e.Family.Kind == kind && e.Family.NodeType == type).ToList();
            if (families.Count == 0)
                families = [.. _grammar._entries.Where(e => e.Family.Kind == kind && e.Family.NodeType.IsAssignableFrom(type))];
            if (families.Count != 1)
                throw new InvalidOperationException($"{type.Name} has {families.Count} families of kind {kind} to render it.");
            return families[0].Render(node, this);
        }

        public TargetSpec Target(int slot) => _targets[slot];

        public void UseTargets(IReadOnlyList<TargetSpec> targets)
        {
            _targets.Clear();
            _targets.AddRange(targets);
        }
    }
}
