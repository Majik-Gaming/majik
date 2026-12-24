using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of the exile-and-return row: each chosen permanent comes back as a new object without the counter it had,
/// at once or at the next end step and not before (CR 400.7, 603.7a), under its owner's control or the caster's as the
/// words say (CR 110.2a), with the counter or tapped where they say so (CR 122.6, 110.5b). Where the words reach one,
/// the chosen permanent is another player's, so owner and controller are two players.
/// </summary>
internal sealed class ExileReturnSpellGame : BoardSpellGame
{
    internal override string Row => "exile-return";
    internal override string Words =>
        "exile target creature you control, then return that card to the battlefield under its owner's control";
    internal override IEnumerable<string> OtherWords =>
    [
        "exile target creature you control, then return those cards to the battlefield under its owner's control",
        "exile target creature you control, then return it to the battlefield under its owner's control at the beginning of the next end step",
        "exile target creature you control. Return it to the battlefield under its owner's control",
        "exile target creature. Return it to the battlefield transformed under its owner's control at the beginning of the next end step",
        "exile target creature. Return it to the battlefield under its owner's control at the beginning of your next upkeep",
        "exile target creature you control, then return it to the battlefield under an opponent's control",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var me = casters[0];
        // A list of card types has commas of its own: the clause ends where the return begins.
        var clause = words["exile ".Length..Regex.Match(words, @", then |\. ").Index];
        var two = clause.StartsWith("two ", StringComparison.Ordinal) || clause.StartsWith("up to two ", StringComparison.Ordinal)
            || clause.StartsWith("any number of ", StringComparison.Ordinal);
        var mine = clause.EndsWith(" you control", StringComparison.Ordinal);
        var later = words.Contains("next end step", StringComparison.Ordinal);
        var yours = words.Contains("under your control", StringComparison.Ordinal);
        var with = words.Contains("+1/+1 counter", StringComparison.Ordinal);
        var tapped = words.Contains("the battlefield tapped", StringComparison.Ordinal);

        // The bystanders outlive a card's damage beside its exile (6/6 and 6/4).
        var big = Put(game, me, "Colossal Dreadmaw");
        var theirs = Put(game, foe, "Colossal Dreadmaw");
        var mineStolen = (Card)ScenarioKit.Steal(game, foe, me, "Grizzly Bears");
        var foeCreature = Put(game, foe, "Hill Giant");
        var mineRock = Put(game, me, "Mind Stone");
        var foeRock = Put(game, foe, "Mind Stone");

        List<Card> chosen;
        if (clause.Contains("permanents you control", StringComparison.Ordinal)) chosen = [mineRock, mineStolen];
        else if (mine) chosen = two ? [mineStolen, big] : [mineStolen];
        else if (clause.Contains("nontoken permanent", StringComparison.Ordinal)
            || clause.Contains("artifact or creature", StringComparison.Ordinal) && !later) chosen = [foeRock];
        else chosen = [foeCreature];

        foreach (var card in chosen) CountersService.Add((Permanent)card, CounterType.PlusOnePlusOne, 1);
        var before = chosen.Select(card => card.Ref).ToList();

        Card[] creatures = [big, theirs, mineStolen, foeCreature];
        Card[] all = [.. creatures, mineRock, foeRock];
        IEnumerable<Card> named = clause.Contains("permanent", StringComparison.Ordinal) ? all
            : clause.Contains("artifact", StringComparison.Ordinal) ? all : creatures;
        if (mine) named = named.Where(card => ReferenceEquals(card.Controller, me));

        var waited = !later;
        string Seen() => string.Join(" ", chosen.Select((card, i) => card is Permanent { Zone: ZoneType.Battlefield } back
            ? $"{card.Name}:{back.Controller!.Name}/{back.Counters.Count(CounterType.PlusOnePlusOne)}/{back.IsTapped}/{back.Ref != before[i]}"
            : $"{card.Name}:{card.Zone}")) + $" waited:{waited}";
        var expected = string.Join(" ", chosen.Select(card =>
            $"{card.Name}:{(yours ? me : card.Owner!).Name}/{(with ? 1 : 0)}/{tapped}/True")) + " waited:True";

        return new(Seen, expected)
        {
            Chosen = [.. chosen],
            Named = [.. named],
            Then = async () =>
            {
                if (!later) return;
                waited = chosen.All(card => card.Zone == ZoneType.Exile);
                await game.BeginStepAsync(StepStateType.End);
            },
        };
    }
}
