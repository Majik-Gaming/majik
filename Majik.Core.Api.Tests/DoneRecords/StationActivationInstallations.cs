using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>CR 602.2, 722.2a. The constructed and unbuilt audits compare the same printed children to the same registrations.</summary>
internal sealed class StationActivationInstallations
{
    private static readonly StationSymbolFamily Wrapper = new();
    private readonly CardEntity _row;
    private readonly StationSections _sections;
    private readonly Dictionary<int, StationLine> _lines;
    private readonly Dictionary<ConstructedLines.ActivationSlot, Queue<ActivatedAbility>> _slots;
    private readonly int _registrations;
    private int _matched;

    private StationActivationInstallations(CardEntity row, Card card, StationSections sections)
    {
        _row = row;
        _sections = sections;
        _lines = sections.Lines.Where(line => Kind(line) is LineKind.Activated or LineKind.Mana)
            .ToDictionary(line => line.Line.Number);
        _slots = ConstructedLines.Index(card, station: sections);
        _registrations = card.AbilitiesOfEveryFace.Count(a =>
            a is ConditionalSelfGrant { IsUnderOwnSymbol: true, ChargeThreshold: not null, Ability: ActivatedAbility });
    }

    internal static StationActivationInstallations? Open(CardEntity row, Card card) =>
        StationSections.Of(row, out _) is { } sections ? new(row, card, sections) : null;

    internal IEnumerable<int> LineNumbers => _lines.Keys;

    internal int Check(int number, CardRecordLine? claim, ICollection<IAbility>? consumed, List<string> problems)
    {
        if (!_lines.TryGetValue(number, out var line)) return 0;
        var inner = StationSymbolFamily.ReadInner(_row, _sections, line);
        if (Kind(line) != LineKind.Activated || inner is not { } read
            || read.Abilities.Any(ability => ability is not ActivatedAbilityDef))
        {
            problems.Add($"{_row.Name} line {number}: station activation has no typed reading");
            return 0;
        }
        if (claim is not null && !claim.ProvedBy.Contains(Wrapper.Cite(Wrapper.UnderSymbol(_sections, line, read.Family, read.Reading))))
        {
            problems.Add($"{_row.Name} line {number}: the station activation citation does not match its printed symbol");
            return 0;
        }

        var matched = 0;
        foreach (var expected in read.Abilities.OfType<ActivatedAbilityDef>())
        {
            if (ConstructedLines.MatchStation(_slots, line.Counters, expected, consumed) is { } difference)
                problems.Add($"{_row.Name} line {number}: station activation at {line.Counters}+: {difference}; expected {line.Body}");
            else matched++;
        }
        _matched += matched;
        return matched;
    }

    internal void CheckUnmatched(List<string> problems)
    {
        if (_registrations > _matched)
            problems.Add($"{_row.Name}: {_registrations - _matched} unmatched station activation registrations");
    }

    private static LineKind Kind(StationLine line) => OracleLines.Classify(line.Body, isInstantOrSorcery: false)[0].Kind;
}
