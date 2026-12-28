using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WholeHandRedrawEffectGame : TriggeredEffectGame
{
    private const string Fixed = "discard your hand, then draw three cards";
    private const string Discarded = "draw a card for each card discarded this way";
    private const string Attackers = "draw cards equal to the number of attacking creatures";
    private const string Artifacts = "draw a card for each artifact you control";

    internal override string Id => "whole-hand-redraw";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", Fixed);

    // A proof of the generated instruction says nothing about a factory's independent trigger.
    internal static bool PlaysLine(CardEntity card, PrintedLine line) =>
        !line.Text.Contains(WholeHandRedrawPhrase.Mandatory, StringComparison.OrdinalIgnoreCase)
        || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (!WholeHandRedrawPhrase.Starts(effect) || !effect.Contains("draw ", StringComparison.Ordinal)) return null;
        var draw = DrawWords(effect);
        return draw is Discarded or Artifacts or Attackers
            || (draw.StartsWith("draw ", StringComparison.Ordinal) && CardCount.Read(draw.AsSpan(5), extended: true) is not null)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        game.Place(you, "Mountain", ZoneType.Hand);
        if (DrawWords(words.OwnWords!) == Artifacts) game.Place(you, "Mind Stone");
        for (var i = 0; i < 48; i++) game.Place(you, "Forest", ZoneType.Library);
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => true;
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var mine = game.Players.ToList().IndexOf(you);
        var draw = DrawWords(words.OwnWords!);
        var amount = draw switch
        {
            Discarded => was[mine].Hand.Count,
            Attackers => named.Count,
            Artifacts => you.Zones.Battlefield.GetCards().OfType<Permanent>().Count(card => card.HasType(CardType.Artifact)),
            _ => CardCount.Read(draw.AsSpan(5), extended: true)!.Value,
        };

        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var drawn = seat == mine && firings > 0 ? amount : 0;
            Assert.Equal(was[seat].Library - drawn * firings, now[seat].Library);
            Assert.Equal(seat == mine && firings > 0 ? drawn : was[seat].Hand.Count, now[seat].Hand.Count);
            Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }

    private static string DrawWords(string effect) => effect[effect.IndexOf("draw ", StringComparison.Ordinal)..];
}
