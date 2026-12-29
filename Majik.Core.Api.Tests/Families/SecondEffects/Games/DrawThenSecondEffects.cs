using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class DrawThenSecondEffects : ISecondEffectGames
{
    private const string Card = "B'Elanna Torres, Scrapper";
    private const string Citation = "family:activated-optional-top-reveal(;{2}%2C {T}: Surveil 2%2C then you may reveal the top card of your library. "
        + "If an artifact card is revealed this way%2C draw a card. If you don't draw a card this way%2C put two +1/+1 counters on B'Elanna Torres.)";

    private static readonly EffectDef.DrawThen Draw = new(new EffectDef.Draw(QuantityDef.Of(1)), 1,
        Otherwise: new EffectDef.PutCounters(new Affected.ThisObject("B'Elanna Torres"), CounterType.PlusOnePlusOne, 2));

    public IEnumerable<SecondEffectGame> Games =>
    [
        Case(DrawThenReads.Replacement, "double", 2, 0),
        Case(DrawThenReads.Redirect, "redirect", 0, 1),
    ];

    private static SecondEffectGame Case(string property, string replacement, int own, int opponent) =>
        new(new(ActivatedOptionalTopRevealFamily.FamilyName, DrawThenReads.Role, property, ReadTime.Resolve),
            Card, Citation, "ability[0].Effect.Then", Draw, typeof(OptionalTopRevealInAGameTests),
            nameof(OptionalTopRevealInAGameTests.BranchUsesOnlyActualDrawsOfTheActivatingPlayer),
            [4, replacement, own, opponent], ["Sol Ring"]);
}
