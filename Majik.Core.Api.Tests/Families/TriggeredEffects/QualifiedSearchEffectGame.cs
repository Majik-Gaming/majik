using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class QualifiedSearchEffectGame : TriggeredEffectGame
{
    private const string May = "you may ";
    private const string RuneWitness = "Fixture Rune";
    internal override string Id => "qualified-search";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", QualifiedSearchInstructionGame.Example);

    private static EffectDef.SearchForLands? Search(string text) =>
        QualifiedSearchWords.Read(text.StartsWith(May, StringComparison.Ordinal) ? text[May.Length..] : text);

    internal override TriggeredWords? Read(string trigger, string effect) => Search(effect) is null ? null
        : new(trigger, "~", 0, 0, [], null, 0, [])
        {
            Own = this, OwnWords = effect, Optional = effect.StartsWith(May, StringComparison.Ordinal),
        };

    private static string FoundName(TriggeredWords words) => Search(words.OwnWords!)!.Finds switch
    {
        ObjectFilter.HasName name => name.Name,
        ObjectFilter.And(ObjectFilter.HasCardType, ObjectFilter.CardManaValue) => "Mind Stone",
        ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Rune } => RuneWitness,
        _ => "Plains",
    };

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var name = FoundName(words);
        for (var i = 0; i < 4; i++)
        {
            var card = name == RuneWitness
                ? game.Place(you, DefinitionBuild.Build(CardDefinition.Enchantment(name, "{1}")
                    .WithSubtype(CardSubtype.Rune).Build(), you), ZoneType.Library)
                : game.Place(you, name, ZoneType.Library);
            game.Script(you).QueueMode(1);
            game.Script(you).QueueLibraryPick(offered => offered.FirstOrDefault(candidate => candidate.Name == card.Name));
        }
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words,
        IReadOnlyCollection<Permanent> named, Snapshot was, Snapshot now, int firings)
    {
        var name = FoundName(words);
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var found = seat == mine ? firings : 0;
            Assert.Equal(was[seat].Hand.Concat(Enumerable.Repeat(name, found)).Order(), now[seat].Hand.Order());
            Assert.Equal(was[seat].Library - found, now[seat].Library);
        }
    }
}
