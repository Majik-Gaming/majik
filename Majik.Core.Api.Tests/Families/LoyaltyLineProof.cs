using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="LoyaltyLineFamily"/> (line-shape proof design 4.5): a planeswalker whose only ability is the
/// reading activates it. Its loyalty changes by the printed number and it does what the line says: makes the printed token,
/// fights the two chosen creatures, or adds the chosen color and keeps a creature spell from being countered.
/// </summary>
public sealed class LoyaltyLineProof : WholeLineProof<LoyaltyLineFamily>
{
    private const string Fixture = "Loyalty Fixture";
    private const string Walker = "walker";
    private const int Start = 7;
    private const string Offered = "offered";
    private const string Pool = "pool";
    private const string Spell = "spell";
    private const string Theirs = "theirs";
    private const string Hits = "hits";

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self ?? Fixture, TypeLine = "Legendary Planeswalker — Fixture", Layout = "normal", ManaCost = "{0}",
        OracleText = Family.TryRender(node)?.Replace(SelfReference.Mark, node.Self ?? SelfReference.Mark, StringComparison.Ordinal) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) { }

    private LoyaltyAbilityDef Define(LineReading node) => (LoyaltyAbilityDef)Family.Define(node)!.Value.Single();

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var definition = CardDefinition.Planeswalker(Fixture, "{0}", Start);
        if (!omitLine) definition.WithAbility(Define(node));
        var walker = (Permanent)game.Place(you, DefinitionBuild.Build(definition.Build(), you));
        game.SetTurn(you);
        scene.Facts[Walker] = walker;
        if (omitLine) return;
        var effect = Define(node).Effect;
        if (LoyaltyAdditionalGame.Arrange(game, you, walker, effect) is { } additional)
            scene.Facts[nameof(LoyaltyAdditionalGame)] = additional;
        var opponent = game.Players.First(p => !ReferenceEquals(p, you));
        if (effect is EffectDef.Fight)
        {
            var mine = (Permanent)game.Place(you, "Craw Wurm");
            var theirs = (Permanent)game.Place(opponent, "Craw Wurm");
            game.Script(you).QueueTargets([mine]);
            game.Script(you).QueueTargets([theirs]);
            scene.Facts[Theirs] = theirs;
            scene.Facts[Hits] = game.Record<DamageDealtEvent>();
        }

        var offered = new List<object>();
        scene.Facts[Offered] = offered;
        if (effect is EffectDef.Sequence)
            game.Script(you).QueueChoice(candidates =>
            {
                offered.AddRange(candidates);
                return [candidates[^1]];
            });
        (await LoyaltyLineGame.Activate(game, you, walker, Define(node))).Should().BeTrue("the fixture walker activates it");
        await game.ResolveAsync();
        if (effect is not EffectDef.Sequence) return;

        scene.Facts[Pool] = you.ManaPool.Counts;
        var thopter = await ScenarioKit.Cast(game, you, "Ornithopter", "");
        await ScenarioKit.Cast(game, opponent, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        scene.Facts[Spell] = thopter;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var parts = node.Parameters.Split(';');
        var frame = Define(node);
        var walker = (Permanent)scene.Facts[Walker]!;
        var price = int.Parse(parts[0], CultureInfo.InvariantCulture);
        if (scene.Facts.TryGetValue(nameof(LoyaltyAdditionalGame), out var value)
            && value is ValueTuple<Action, int> additional)
        {
            walker.GetEffectiveLoyalty().Should().Be(Start + price + additional.Item2);
            additional.Item1();
            return;
        }
        walker.GetEffectiveLoyalty().Should().Be(Start + price);
        switch (frame.Effect)
        {
            case EffectDef.CreateCreatureTokens:
                LoyaltyLineGame.IsPrintedToken(LoyaltyLineGame.Tokens(scene.You, frame).Should().ContainSingle().Which, frame);
                break;
            case EffectDef.Fight:
                ((IReadOnlyList<DamageDealtEvent>)scene.Facts[Hits]!).Should().HaveCount(2);
                ((Permanent)scene.Facts[Theirs]!).Zone.Should().Be(ZoneType.Graveyard);
                break;
            case EffectDef.Sequence { Steps: [EffectDef.AddManaOfChosenColor mana, _] }:
                ((List<object>)scene.Facts[Offered]!).Should().Equal(mana.Colors.Select(c => (object)c));
                var pool = (ManaCounts)scene.Facts[Pool]!;
                pool.Total.Should().Be(1);
                pool[mana.Colors[^1]].Should().Be(1, "the last color was chosen");
                ((Card)scene.Facts[Spell]!).Zone.Should().Be(ZoneType.Battlefield);
                break;
            default:
                throw new InvalidOperationException($"{node.Parameters} has no game.");
        }
    }

    /// <summary>Another loyalty change and another effect, and the spellings the family does not write.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = node.Parameters.Split(';');
        var change = int.Parse(parts[0], CultureInfo.InvariantCulture);
        LineReading With(string loyalty, string words) => node with { Parameters = $"{loyalty};{words}" };
        string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

        yield return With(Number(change - 1), parts[1]);
        yield return With(Number(change + 1), parts[1]);
        yield return With("0" + parts[0], parts[1]);
        if (Define(node).Effect is EffectDef.Fight)
        {
            yield return With(parts[0], parts[1].Replace("fights target creature", "fights target artifact", StringComparison.Ordinal));
            yield return With(parts[0], parts[1].Replace("target creature you control", "Target creature you control", StringComparison.Ordinal));
            yield break;
        }

        if (Define(node).Effect is EffectDef.Sequence)
        {
            yield return With(parts[0], parts[1].Replace("{R}", "{W}", StringComparison.Ordinal));
            yield return With(parts[0], parts[1].Replace("{G}", "{U}", StringComparison.Ordinal));
            yield return With(parts[0], parts[1].Replace("Creature spells", "Artifact spells", StringComparison.Ordinal));
            yield return With(parts[0], parts[1].Replace("add ", "Add ", StringComparison.Ordinal));
            yield break;
        }

        if (Define(node).Effect is not EffectDef.CreateCreatureTokens token)
        {
            foreach (var (from, to) in new[]
            {
                ("milled this way", "revealed this way"),
                ("and repeat this process", "and you may repeat this process"),
                ("When you do", "If you do"),
                ("your graveyard", "your hand"),
                ("until your next turn", "until end of turn"),
                ("face-up", "face-down"),
            })
                if (parts[1].Contains(from, StringComparison.Ordinal))
                    yield return With(parts[0], parts[1].Replace(from, to, StringComparison.Ordinal));
            yield break;
        }
        string Words(int power, int toughness) =>
            parts[1].Replace($"{token.Power}/{token.Toughness}", $"{power}/{toughness}", StringComparison.Ordinal);
        yield return With(parts[0], Words(token.Power + 1, token.Toughness));
        yield return With(parts[0], Words(token.Power, token.Toughness + 1));
        yield return With(parts[0], parts[1].Replace(token.Colors[0].ToString().ToLowerInvariant(), "black", StringComparison.Ordinal));
        yield return With(parts[0], parts[1].Replace(token.Subtypes[0].ToString(), "Cat", StringComparison.Ordinal));
        yield return With(parts[0], parts[1].Replace("create a ", "create two ", StringComparison.Ordinal) + "s");
        yield return With(parts[0], parts[1].Replace("create ", "Create ", StringComparison.Ordinal));
    }
}
