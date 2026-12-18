using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Plays the reading in a Commander game. "You" have an Angel for a commander and the other seat a commander that no
/// card of the game shares a type with. The mana is made by the fixture, a permanent that prints exactly the line, and
/// spent on an Angel creature spell: the rider triggers once, the scry looks at the top <c>count</c> cards of the library
/// and, as the scripted seat bottoms what it looks at, the library is then those cards short from the top (CR 106.6a, 701.22).
/// A mutant that changes the number scried, drops the rider or gives the permanent another ability fails the check.
/// </summary>
public sealed class CommanderIdentityScryManaProof : WholeLineProof<CommanderIdentityScryManaFamily>
{
    private const string Fixture = "Mana Fixture";

    public override string PartitionOf(LineReading node) => "";

    protected override CardEntity Host(LineReading node) => new() { Name = Fixture, TypeLine = "Artifact" };

    public override Scene NewScene() => new([[CommanderIdentityScryManaGames.Angel], [CommanderIdentityManaGames.Kozilek]]);

    public override void Arrange(LineReading node, Scene scene) =>
        scene.Facts["library"] = scene.You.Zones.Library.GetCards().Select(c => c.Name).ToList();

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Artifact(Fixture, "{0}");
        if (!omitLine)
            definition.WithAbility(Family.Define(node)!.Value.Single());
        var artifact = (Permanent)scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        scene.Facts["abilities"] = artifact.Abilities.Select(a => a.GetType().Name).ToList();
        var spell = await CommanderIdentityScryManaGames.CastWith(scene.Game, scene.You, artifact, CommanderIdentityScryManaGames.AngelSpell);
        scene.Facts["triggers"] = spell.Triggers;
        await scene.Game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var abilities = (List<string>)scene.Facts["abilities"]!;
        abilities.Should().Equal(Enumerable.Repeat(nameof(ManaAbility), 6), "the five colors and the one that adds nothing, and nothing the line does not print");
        scene.Facts["triggers"].Should().Be(1, "one unit of the mana was spent on a creature spell that shares a type with the commander");
        var library = (List<string>)scene.Facts["library"]!;
        var looked = int.Parse(node.Parameters);
        scene.You.Zones.Library.GetCards().Select(c => c.Name).Should().Equal(library.Skip(looked).Concat(library.Take(looked)),
            "the scry looked at that many cards and bottomed them");
        scene.Game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = (int.Parse(node.Parameters) + 1).ToString() };
        yield return node with { Parameters = "0" };
        yield return node with { Parameters = "" };
    }
}

/// <summary>The games of the scry rider: the seats' commanders, the spell the mana pays for, and the casting.</summary>
internal static class CommanderIdentityScryManaGames
{
    /// <summary>{R}{W}, an Angel.</summary>
    public const string Angel = CommanderIdentityManaGames.Aurelia;

    /// <summary>A creature spell that is an Angel: {2}{W}.</summary>
    public const string AngelSpell = "Angel of Vitality";

    /// <summary>A creature spell that is a Human (and a Cleric): {1}{W}.</summary>
    public const string HumanSpell = "Cleric of the Forward Order";

    /// <summary>What the cast of a spell with the mana of one permanent did.</summary>
    public sealed record Cast(int Triggers, Card Spell);

    /// <summary>
    /// <paramref name="you"/> taps <paramref name="source"/> for mana of the first color it makes and spends it, with
    /// plain mana for the rest of the cost, on casting <paramref name="spell"/>. The triggers it left (CR 603.3b) are put
    /// on the stack and counted; nothing has resolved.
    /// </summary>
    public static async Task<Cast> CastWith(TestGame game, Player you, Permanent source, string spell)
    {
        if (!ReferenceEquals(game.Services.Effects.ActivePlayer, you)) game.SetTurn(you);
        var made = CouldProduceManaGames.Usable(game, source).FirstOrDefault(a => !a.ManaGenerated.IsZero);
        made.Should().NotBeNull("the permanent makes mana for its controller's identity");
        (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, made!))).Should().BeTrue();
        var card = game.Place(you, spell, ZoneType.Hand);
        game.AddMana(you, spell == AngelSpell ? "1W" : "W");
        (await game.CastAsync(you, card)).Should().BeTrue();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
            game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context());
        return new Cast(game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(), card);
    }
}
