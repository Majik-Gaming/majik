using FluentAssertions;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCoverage;

/// <summary>
/// #5786 - in a real game, a permanent's modal ability is one line judged by the one object that carries it; its modes are
/// not looked for as objects of their own (CR 700.2).
/// </summary>
[Trait("Category", "Guard")]
public sealed class ModeBulletCoverageTests
{
    [Fact]
    public async Task AModalTrigger_IsPresent_AndTheCardWorks()
    {
        var result = await DeckCoverage.JudgeAsync("Territorial Kavu");

        result.Lines.Select(l => (l.Line.Kind, l.Presence)).Should().Equal(
            (LineKind.Static, Presence.Present), (LineKind.Triggered, Presence.Present));
        result.Status.Should().Be(DeckCoverage.Works, result.Detail);
    }

    [Fact]
    public async Task AModalActivatedAbility_IsOnePresentActivatedLine()
    {
        var result = await DeckCoverage.JudgeAsync("Goblin Cratermaker");

        result.Lines.Should().ContainSingle();
        result.Lines[0].Line.Kind.Should().Be(LineKind.Activated);
        result.Lines[0].Presence.Should().Be(Presence.Present, result.Lines[0].Why);
        result.Status.Should().Be(DeckCoverage.Works, result.Detail);
    }
}
