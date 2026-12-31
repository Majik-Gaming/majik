using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AdditionalEntryCountersInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(AdditionalEntryCountersFamily.FamilyName);

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayPrintedRecipients);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task OnlyThePrintedGroupEntersWithTheAdditionalCounters(string name) => PlayPrintedRecipients(name);

    private static async Task PlayPrintedRecipients(string name)
    {
        var line = Assert.Single(Family.LinesOf(name));
        var frame = Assert.IsType<StaticAdditionalEntryCountersDef>(Assert.Single(Family.Define(line.Reading)!.Value));
        var words = line.Parameters.Split(';')[0];
        var match = words.Contains("Dragon", StringComparison.Ordinal) ? "Shivan Dragon"
            : words.Contains("Wolf", StringComparison.Ordinal) ? "Young Wolf"
            : words.Contains("Warrior", StringComparison.Ordinal) ? "Elvish Warrior"
            : words.Contains("Rogue", StringComparison.Ordinal) ? "Nightshade Stinger" : "Grizzly Bears";
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var owner = game.Alice;
        var opponent = game.Players[^1];
        var source = (Permanent)await game.EnterAsync(owner, name);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));

        // CR 122.6, 614.12: other objects entering under the source's controller already
        // have the printed number of counters, including a token copy (CR 707.2).
        var body = (Permanent)await game.EnterAsync(owner, match);
        Assert.Equal(frame.Count, CountersOn(body));
        Assert.Equal(0, CountersOn(await game.EnterAsync(opponent, match)));
        if (match != "Grizzly Bears") Assert.Equal(0, CountersOn(await game.EnterAsync(owner, "Grizzly Bears")));
        var copy = Assert.Single(await TokenFactory.CreateCopiesAsync(body, owner,
            ResolutionContext.For(owner, game.Script(owner), game.Context(owner), chosenTargets: null)));
        Assert.True(copy.IsToken);
        Assert.Equal(frame.Count, CountersOn(copy));
        game.Services.Effects.Register(ControlEffects.Gain(source, opponent));
        Assert.Equal(0, CountersOn(await game.EnterAsync(owner, match)));
        Assert.Equal(frame.Count, CountersOn(await game.EnterAsync(opponent, match)));
    }
}
