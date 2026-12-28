using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DrawDiscardReflexiveEffectGame : TriggeredEffectGame
{
    private const string Loot = "draw a card, then discard a card. When you discard ";
    private const string Counter = " this way, put a +1/+1 counter on target ";
    internal const string ExampleWords = Loot + "a nonland card" + Counter + "creature you control";

    private const string Recipient = "Discard reward target";

    internal override string Id => DrawDiscardReflexiveRow.Key;

    internal override (string Trigger, string Effect) Example => ("Whenever you attack", ExampleWords);

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (!effect.StartsWith(Loot, StringComparison.Ordinal)) return null;
        var counter = effect.IndexOf(Counter, Loot.Length, StringComparison.Ordinal);
        if (counter < 0 || effect[Loot.Length..counter] is not ("a card" or "a nonland card")
            || effect[(counter + Counter.Length)..] is not ("creature you control" or "Faerie you control"))
            return null;
        return new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect };
    }

    internal static Permanent Target(TestGame game, Player you) =>
        game.Players.SelectMany(p => p.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Single(card => card.Name == Recipient && card.Controller == you);

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        ArrangeRound(game, you);

    internal static void ArrangeRound(TestGame game, Player you)
    {
        var definition = CardDefinition.Creature(Recipient, "{2}", 2, 2).WithSubtype(CardSubtype.Faerie).Build();
        var picked = (Permanent)game.Place(you, DefinitionBuild.Build(definition, you));
        var script = game.Script(you);
        for (var i = 0; i < 3; i++)
        {
            game.Place(you, "Shock", ZoneType.Hand);
            script.QueueFromHand(options => options.First(c => c.Name == "Shock"));
        }
        var otherwise = script.OtherTargets;
        script.OtherTargets = request => request.Effect is EffectDef.PutCounters && request.LegalCandidates.Contains(picked)
            ? [picked] : otherwise?.Invoke(request) ?? request.LegalCandidates.Take(request.MinTargets).ToArray();
    }

    internal override bool ChangesUnnamed(Permanent permanent) => permanent.Name == Recipient;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var me = game.Players.ToList().IndexOf(you);
        Assert.Equal(was[me].Library - firings, now[me].Library);
        Assert.Equal(firings * (words.Doubler == you ? 2 : 1), Target(game, you).Counters.Count(CounterType.PlusOnePlusOne));
    }
}
