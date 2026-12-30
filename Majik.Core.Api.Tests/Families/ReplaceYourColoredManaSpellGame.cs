using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ReplaceYourColoredManaSpellGame : BoardSpellGame
{
    internal override string Row => "replace-your-colored-mana";
    internal override string Words =>
        "until end of turn, spells and abilities you control that would add colored mana instead add that much white mana"
        + ". Until end of turn, you may spend white mana as though it were mana of any color";

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("colored mana", "mana", StringComparison.Ordinal),
        Words.Replace("spend white mana", "spend red mana", StringComparison.Ordinal),
        Words + " to cast creature spells",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var lands = casters.Select(caster => (Caster: caster, Forest: Put(game, caster, "Forest"),
            Wastes: Put(game, caster, "Wastes"))).ToArray();
        var other = game.Players.FirstOrDefault(seat => !casters.Contains(seat));
        var unmodified = other is null ? null : Put(game, other, "Forest");
        var color = words.Contains("that much blue mana", StringComparison.Ordinal) ? 1 : 0;
        var spendsAsAny = words.Contains("you may spend", StringComparison.Ordinal);
        var replacedWith = color == 0 ? ManaColor.White : ManaColor.Blue;
        var observation = new List<string>();
        return new(() => string.Join("|", observation),
            string.Join("|", lands.Select(_ => $"{(color == 0 ? 1 : 0)},{color},0,1,{spendsAsAny}")
                .Concat(unmodified is null ? [] : ["1"])))
        {
            CheckAtResolution = () => casters.All(caster => game.Services.Replacements.Registered<ManaAddition>()
                .OfType<ReplaceColoredMana>().Any(effect => effect.Controller == caster
                    && effect.Color == replacedWith && effect.SpendAsAny == spendsAsAny)),
            Then = async () =>
            {
                foreach (var (caster, forest, wastes) in lands)
                {
                    await Tap(game, caster, forest);
                    await Tap(game, caster, wastes);
                    var mana = caster.ManaPool;
                    var maySpendAsRed = ManaCost.Parse("R").ForPaymentBy(caster).HasSpendColors;
                    observation.Add($"{mana.White},{mana.Blue},{mana.Green},{mana.Colorless},{maySpendAsRed}");
                }
                if (other is not null && unmodified is not null)
                {
                    await Tap(game, other, unmodified);
                    observation.Add(other.ManaPool.Green.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            },
        };
    }

    internal static async Task Tap(TestGame game, Player caster, Card land) =>
        Assert.True(await game.ActAsync(caster, new PriorityAction.ActivateManaAbility(land, land.Abilities.OfType<IManaAbility>().Single())));
}

[Trait("Category", "Guard")]
public sealed class ReplaceYourColoredManaSpellProofTests
{
    private const string Family = "line.spell-instruction";
    private const string Row = "replace-your-colored-mana";
    private const string Dawn = "False Dawn";
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task ChangesOnlyColoredManaAndItsSpending() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task ThePermissionBelongsToTheCaster() => Game.PlayCard(Dawn, Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task TheOtherSeatsKeepTheirColors() => Game.PlayCard(Dawn, Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task ACopyMakesItsOwnReplacement() => Game.PlayCard(Dawn, Variant.Copy, 4);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task ACounteredDawnCanBeCastAgain() => Game.CounteredThenCastAgain(Dawn, Variant.Plain);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task TheReplacementWorksWhenItsSpellIsExiled() => Game.Play(Dawn, Variant.Plain, 2, restInPeace: true);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DawnDrawsAndLetsAlreadyFloatingWhitePayUntilCleanup(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, Dawn, ZoneType.Hand);
        var drawn = game.Place(you, "Llanowar Elves", ZoneType.Library);
        game.Place(you, "Forest", ZoneType.Library);
        game.AddMana(you, "1W");
        Assert.True(await game.CastAsync(you, card));
        game.AddMana(you, "WR");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, drawn.Zone);
        Assert.Equal((1, 1), (you.ManaPool.White, you.ManaPool.Red));
        Assert.True(await game.CastAsync(you, drawn));
        Assert.Equal((0, 1), (you.ManaPool.White, you.ManaPool.Red));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, drawn.Zone);

        await game.RunTurnAsync(you);
        var forest = game.Place(you, "Forest");
        await ReplaceYourColoredManaSpellGame.Tap(game, you, forest);
        Assert.Equal((0, 1), (you.ManaPool.White, you.ManaPool.Green));
    }
}
