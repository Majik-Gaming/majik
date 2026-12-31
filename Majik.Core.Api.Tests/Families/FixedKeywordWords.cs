using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The action expected from the printed words, independent of the engine's reader.</summary>
internal sealed record FixedKeywordWords(FixedKeywordGame Game, int Count, string? Target, bool CountDeaths = false, int Repetitions = 1)
{
    internal bool AlsoUnblockable { get; init; }

    internal static FixedKeywordWords? Read(string words) => FixedKeywordGame.All
        .Where(game => game.Printed.IsMatch(words)).Select(game => game.Read(words)).SingleOrDefault();

    internal void Arrange(TestGame game, Player you)
    {
        if (CountDeaths)
            for (var i = 0; i < Count; i++)
                game.Leave(game.Place(you, "Memnite"), Core.Zones.ZoneType.Graveyard);
        Game.Arrange(game, you, Count);
    }
    internal Action<int> Watch(TestGame game, Player you, Permanent? source, object? chosen) =>
        Game.Watch(game, you, this, source, chosen as Permanent ?? (Target is null ? source : null));
}

internal abstract class FixedKeywordGame : ITriggeredPartition
{
    internal static IReadOnlyList<FixedKeywordGame> All { get; } = TriggeredLinePartition.Discover<FixedKeywordGame>();

    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;
    internal abstract Regex Printed { get; }
    internal virtual IReadOnlyList<string> TriggerWords => [];
    internal virtual string? ImplicitTarget => null;
    internal virtual bool NamesSubject => false;
    internal virtual bool UsesSubjectsController => false;
    internal virtual int RepetitionsIn(string words) => 1;

    internal FixedKeywordWords Read(string words)
    {
        var match = Printed.Match(words);
        var deaths = match.Groups["deaths"].Success;
        var count = match.Groups["count"].Success
            ? int.Parse(match.Groups["count"].ValueSpan, CultureInfo.InvariantCulture) : deaths ? 2 : 1;
        var subject = match.Groups["subject"].Value;
        return new(this, count, subject.StartsWith("target ", StringComparison.OrdinalIgnoreCase) ? subject[7..] : ImplicitTarget,
            deaths, RepetitionsIn(words)) { AlsoUnblockable = match.Groups["unblockable"].Success };
    }

    internal virtual void Arrange(TestGame game, Player you, int count) { }
    internal virtual string? Excludes(TriggerEventGame at, string head, string words) => null;
    internal virtual int LibraryCards(int count, IReadOnlyList<ICard> library) => 0;
    internal virtual int HandCards(int count, IReadOnlyList<ICard> library) => 0;
    internal virtual int Draws(int count) => 0;
    internal virtual void CheckObjects(KeywordActionEvent action) { }

    internal virtual Action<int> Watch(TestGame game, Player you, FixedKeywordWords words, Permanent? source, Permanent? subject)
    {
        var seen = game.Record<KeywordActionEvent>();
        var identity = NamesSubject && subject is { IsPresentOnBattlefield: true } ? subject.Ref : (ObjectRef?)null;
        return times =>
        {
            var completed = seen.Where(e => e.Action == Id).ToArray();
            Assert.Equal(words.Repetitions * Firings(times, source, identity), completed.Length);
            foreach (var action in completed)
            {
                Assert.Same(you, action.Player);
                Assert.Equal(words.Count, action.Amount);
                if (identity is not null) Assert.Equal(identity, action.Subject);
                CheckObjects(action);
            }
        };
    }

    protected virtual int Firings(int times, Permanent? source, ObjectRef? identity) => times;
}
