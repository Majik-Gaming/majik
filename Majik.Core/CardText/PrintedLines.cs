using Majik.Core.CardData;

namespace Majik.Core.CardText;

/// <summary>
/// The printed lines of a card of the card data (<see cref="PrintedLine"/>): line 0 for its characteristics, then each
/// line of its rules text (<see cref="LineSplitter"/>). The one place a card is cut into lines: the done records,
/// the ability catalog, the three-seat table, the families and the validation tables all number a card through it.
/// </summary>
public static class PrintedLines
{
    /// <summary>The printed lines of cards whose card data has no Oracle text (783 of the 784 multi-faced cards in the seed,
    /// #3537), one entry per line, from the printed card.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> PrintedFaces = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["Wear // Tear"] =
        [
            "Wear: Destroy target artifact.",
            "Tear: Destroy target enchantment.",
            "Fuse",
        ],
    };

    /// <summary>CR 722.2c: whether the text prints station. A station card has power and toughness only as the creature its
    /// symbol makes it, so none is read from its card data.</summary>
    internal static bool IsStation(string? oracleText) =>
        oracleText is not null && oracleText.Contains("Station", StringComparison.Ordinal)
        && oracleText.Split('\n').Any(static line => LineSplitter.WithoutReminderText(line) == "Station");

    /// <summary>Line 0, then the lines of the card's rules text (a multi-faced card whose row has none: those of each face
    /// in turn, each named by its face).</summary>
    public static IReadOnlyList<PrintedLine> Of(CardEntity card)
    {
        if (LineReadingCache.Current is not { } cache) return new Source(card).Lines;
        if (card is not null && cache.Lines.TryGetValue(card, out var held) && held.IsCurrent(card)) return held.Lines;
        var source = new Source(card!);
        cache.Lines[card!] = source;
        return source.Lines;
    }

    internal static bool Contains(CardEntity card, PrintedLine line) =>
        line.Source is { } source && source.Contains(card, line);

    // An occurrence belongs to one classification of one card's current text (CR 113.2c).
    // Check membership by identity so a record copy cannot change the wording, face or scope.
    internal sealed class Source
    {
        private readonly CardEntity _card;
        private readonly string _name;
        private readonly string _typeLine;
        private readonly string? _oracle;
        private readonly CardEntityFace[] _faces;
        private readonly string[]? _override;

        internal IReadOnlyList<PrintedLine> Lines { get; }

        internal Source(CardEntity card)
        {
            ArgumentNullException.ThrowIfNull(card);
            _card = card;
            _name = card.Name;
            _typeLine = card.TypeLine;
            _oracle = card.OracleText;
            _faces = [.. card.Faces];
            _override = PrintedFaces.TryGetValue(_name, out var printed) ? [.. printed] : null;

            var head = string.Join(" ", new[]
            {
                string.IsNullOrEmpty(card.ManaCost) ? "(no mana cost)" : card.ManaCost,
                _typeLine,
                card.Power is null ? null : $"{card.Power}/{card.Toughness}",
                card.Loyalty is null ? null : $"loyalty {card.Loyalty}",
            }.Where(s => s is not null));
            var lines = new List<PrintedLine> { new(0, head, LineSection.None, [new LinePart(head, LineSection.None)]) };

            if (_override is not null)
                lines.AddRange(_override.Select((text, i) => Printed(i + 1, text)));
            else if (string.IsNullOrWhiteSpace(_oracle) && _faces.Length > 0)
            {
                foreach (var face in _faces)
                    lines.AddRange(LineSplitter.Classify(face.OracleText, IsClass(face.TypeLine), face.Name, lines.Count, this));
            }
            else
                lines.AddRange(LineSplitter.Classify(_oracle, IsClass(_typeLine), null, 1, this));
            Lines = lines.AsReadOnly();
        }

        internal bool Contains(CardEntity card, PrintedLine line)
        {
            if (line.Number <= 0 || line.Number >= Lines.Count || !ReferenceEquals(Lines[line.Number], line)) return false;
            return IsCurrent(card);
        }

        // Whether the card still has the text these lines were cut from.
        internal bool IsCurrent(CardEntity card)
        {
            if (!ReferenceEquals(_card, card) || _name != card.Name || _typeLine != card.TypeLine || _oracle != card.OracleText
                || _faces.Length != card.Faces.Count) return false;

            for (var i = 0; i < _faces.Length; i++)
                if (!ReferenceEquals(_faces[i], card.Faces[i])) return false;

            return _override is null || _override.AsSpan().SequenceEqual(PrintedFaces[_name]);
        }

        // A line that begins with a face's name ("Wear: Destroy target artifact.") is that face's.
        private PrintedLine Printed(int number, string text)
        {
            var face = _faces.FirstOrDefault(f => text.StartsWith(f.Name + ": ", StringComparison.Ordinal))?.Name;
            var body = face is null ? text : text[(face.Length + 2)..];
            return new PrintedLine(number, body, LineSection.None, [new LinePart(body, LineSection.None)], face)
            { Source = this };
        }
    }

    internal static bool IsClass(string? typeLine) => typeLine?.Contains("Class", StringComparison.Ordinal) == true;
}
