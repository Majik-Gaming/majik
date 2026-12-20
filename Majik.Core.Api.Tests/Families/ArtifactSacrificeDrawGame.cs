using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of <see cref="ArtifactSacrificeDrawFamily"/> (#5996) pay any printed mana and tap costs and sacrifice the artifact.
/// The events show the costs paid and cards drawn
/// and the seats (CR 602.2b, 601.2h, 121.1, 608.2, 109.5).
/// </summary>
internal static partial class ArtifactSacrificeDrawGame
{
    [GeneratedRegex(@"\{(?<first>[^{}/]+)(?:/[^{}]+)?\}")]
    private static partial Regex Symbol();

    /// <summary>The mana that pays <paramref name="cost"/> exactly: each hybrid symbol with its first color, a number as
    /// colorless mana.</summary>
    internal static string Paying(string cost) => Symbol().Replace(cost, m => "{" + m.Groups["first"].Value + "}");

    /// <summary>The mana and the number of cards of the reading's parameters (<c>{1}{U};2</c>).</summary>
    internal static (string Mana, int Cards) Parse(string parameters)
    {
        var split = parameters.LastIndexOf(';');
        return (parameters[..split], int.Parse(parameters[(split + 1)..], CultureInfo.InvariantCulture));
    }

    /// <summary>The one ability of the artifact with this line's costs, in printed order (CR 602.1).</summary>
    internal static ActivatedAbility AbilityOf(Permanent artifact, string mana, bool? tap = null)
    {
        var taps = tap ?? (mana.Length > 0);
        return artifact.Abilities.OfType<ActivatedAbility>().Where(a => a.Costs switch
            {
                [var sacrifice] => mana.Length == 0 && !taps && IsSacrifice(sacrifice),
                [AdditionalCost { CostType: AdditionalCostType.Tap }, var sacrifice] =>
                    mana.Length == 0 && taps && IsSacrifice(sacrifice),
                [ManaCostCost paid, var sacrifice] =>
                    mana.Length > 0 && !taps && paid.Cost.Equals(ManaCost.Parse(mana)) && IsSacrifice(sacrifice),
                [ManaCostCost paid, AdditionalCost { CostType: AdditionalCostType.Tap }, var sacrifice] =>
                    mana.Length > 0 && taps && paid.Cost.Equals(ManaCost.Parse(mana)) && IsSacrifice(sacrifice),
                _ => false,
            })
            .Should().ContainSingle($"the printed line gives {artifact.Name} one ability with its printed costs").Which;
    }

    private static bool IsSacrifice(ICost cost) =>
        cost is AdditionalCost { CostType: AdditionalCostType.Sacrifice } or SacrificeSelfCost;

    /// <summary>What an activation left: its events and the seat that paid.</summary>
    internal sealed record Activation(
        TestGame Game, Player You, Permanent Artifact, ActivatedAbility Ability, int Cards, Snapshot Before, int Seat,
        List<PermanentSacrificedEvent> Sacrificed, List<CardDrawnEvent> Drawn, List<PermanentTappedEvent> Tapped);

    /// <summary>
    /// <paramref name="you"/> pays exactly the line's costs and activates it. CR 602.2b, 601.2h: all costs are paid as the
    /// activation is made, so by the time anyone has priority any printed mana and tap costs are paid, the artifact is sacrificed, one
    /// ability is on the stack, and nobody has drawn.
    /// </summary>
    internal static async Task<Activation> ActivateAsync(TestGame game, Player you, Permanent artifact, string mana, int cards, bool? tap = null)
    {
        var ability = AbilityOf(artifact, mana, tap);
        var before = Snapshot.Of(game);
        var seat = game.Players.ToList().IndexOf(you);
        var sacrificed = game.Record<PermanentSacrificedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var tapped = game.Record<PermanentTappedEvent>();
        var originalMana = you.ManaPool.Units.ToArray();
        if (mana.Length > 0) game.AddMana(you, Paying(mana));
        (await game.ActivateAsync(you, ability)).Should().BeTrue($"{artifact.Name} is activated with exactly {mana}");

        you.ManaPool.Units.Should().Equal(originalMana, "any printed mana is paid as the ability is activated (CR 602.2b)");
        tapped.Select(t => t.Permanent).Should().Equal((tap ?? (mana.Length > 0)) ? new[] { artifact } : []);
        sacrificed.Should().ContainSingle("the artifact is sacrificed once, as a cost (CR 701.21a, 118.3)").Which.Should().Match<PermanentSacrificedEvent>(
            e => e.SacrificingPlayer == you && e.SacrificedCard == artifact && e.Cause.IsCost);
        artifact.Zone.Should().NotBe(Majik.Core.Zones.ZoneType.Battlefield);
        game.Services.Stack.GetAll().Should().ContainSingle().Which.Should().BeAssignableTo<ActivatedAbility>();
        drawn.Should().BeEmpty("nothing is drawn until the ability resolves (CR 608.2)");
        Snapshot.Of(game)[seat].Hand.Should().Equal(before[seat].Hand);
        return new Activation(game, you, artifact, ability, cards, before, seat, sacrificed, drawn, tapped);
    }

    /// <summary>The ability resolves: its controller draws the top of their own library, in order, and no other seat changes
    /// (CR 121.1, 109.5).</summary>
    internal static async Task ResolveAsync(Activation a)
    {
        await a.Game.ResolveAsync();
        var after = Snapshot.Of(a.Game);
        after[a.Seat].Hand.Should().Equal([.. a.Before[a.Seat].Hand, .. ScenarioKit.Library.Take(a.Cards)],
            "the controller draws the top of their own library (CR 121.1)");
        after[a.Seat].Library.Should().Be(a.Before[a.Seat].Library - a.Cards);
        a.Drawn.Select(d => d.Player).Should().AllBeEquivalentTo(a.You).And.HaveCount(a.Cards);
        a.Sacrificed.Should().ContainSingle("nothing sacrifices the artifact again as the ability resolves (CR 400.7, 113.7a)");
        a.Game.Services.Stack.GetAll().Should().BeEmpty();
        foreach (var other in Enumerable.Range(0, after.Seats.Count).Where(s => s != a.Seat))
        {
            if (a.Game.Players[other] != a.Artifact.Owner)
                ScenarioKit.Unchanged(a.Before, after, other);
            after[other].Hand.Should().Equal(a.Before[other].Hand, $"seat {other} did not control the ability (CR 109.5)");
            after[other].Library.Should().Be(a.Before[other].Library);
            after[other].Life.Should().Be(a.Before[other].Life);
        }
    }
}
