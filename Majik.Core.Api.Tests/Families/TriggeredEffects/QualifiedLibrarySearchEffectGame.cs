using System.Runtime.CompilerServices;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class QualifiedLibrarySearchEffectGame : TriggeredEffectGame
{
    private const string May = "you may ";
    private sealed record Observation(QualifiedLibrarySearchObserver Search, Action<int> Watch);
    private readonly ConditionalWeakTable<TestGame, Observation> _watch = new();
    private readonly ConditionalWeakTable<ICard, object> _searchedAuras = new();

    internal override string Id => SearchInstructionRow.Name;
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "you may search your library for a basic land card, reveal it, put it into your hand, then shuffle");

    internal static bool PlaysLine(CardEntity card, PrintedLine line)
    {
        if (!line.Text.Contains("search your library for ", StringComparison.OrdinalIgnoreCase)) return true;
        var family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);
        if (family.Read(card, line) is not { } reading
            || !reading.Parameters.StartsWith(WatchedEventPartition.Name + ";", StringComparison.Ordinal)
            || TriggeredLineFamily.Frame(reading) is not { Effect: EffectDef.SearchForLands } frame) return true;
        return NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces.Any(face => face.Abilities.Contains(frame)) == true;
    }

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var optional = effect.StartsWith(May, StringComparison.Ordinal);
        var words = optional ? effect[May.Length..] : effect;
        return QualifiedLibrarySearchObserver.Reads(words) ? new(trigger, "~", 0, 0, [], null, 0, [])
        {
            Own = this, OwnWords = words, Optional = optional,
        } : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var observer = new QualifiedLibrarySearchObserver(words.OwnWords!);
        var witnesses = observer.Arrange(game, you);
        if (observer.FindsByName)
        {
            // CR 603.2: a found copy can have an entry trigger of its own. Isolate the selected line.
            game.Services.Triggers.AddAbilitySuppression(observer, ability =>
                ability is TriggeredAbility { Source: ICard copy } && witnesses.Contains(copy));
            foreach (var card in witnesses.Where(card => card.HasSubtype(CardSubtype.Aura)))
                _searchedAuras.Add(card, observer);
        }
        _watch.AddOrUpdate(game, new(observer, observer.Watch(game, you, includesEarlierEvents: true)));
    }

    // CR 303.4f: a searched Aura can enter attached and change its host's characteristics.
    internal override bool ChangesUnnamed(Permanent permanent) =>
        permanent.Attachments.Any(aura => _searchedAuras.TryGetValue(aura, out _));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var observation = _watch.GetValue(game,
            _ => throw new InvalidOperationException("The search witnesses were not arranged."));
        for (var i = 0; i < game.Players.Count; i++)
        {
            var found = observation.Search.Searchers(game, you).Contains(game.Players[i]) ? firings * observation.Search.Count : 0;
            Xunit.Assert.Equal(was[i].Library - (observation.Search.StaysInLibrary ? 0 : found), now[i].Library);
            Xunit.Assert.Equal(was[i].Hand.Count + (observation.Search.GoesToHand ? found : 0), now[i].Hand.Count);
        }
        observation.Watch(firings);
    }
}
