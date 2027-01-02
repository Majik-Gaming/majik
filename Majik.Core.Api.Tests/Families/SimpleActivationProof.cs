using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every reading of <see cref="SimpleActivationFamily"/> on a fixture card: the costs its words ask for are
/// arranged, the ability is activated and resolved, and every seat is compared with what the words say.</summary>
public sealed partial class SimpleActivationProof : WholeLineProof<SimpleActivationFamily>
{
    private const string Original = "original";

    [GeneratedRegex(@"(?<verb>You gain|Scry|Surveil|Monstrosity|Earthbend|Bolster) (?<n>[0-9]+)")]
    private static partial Regex Numbered();

    [GeneratedRegex(@"(?<verb>Mill|mills) (?<n>a card|[a-z]+ cards)")]
    private static partial Regex Milled();

    [GeneratedRegex(@": (?<verb>Destroy|Exile) (?<group>(all|each) [^.]+)\.")]
    private static partial Regex Removed();

    public override string PartitionOf(LineReading node) => Family.PartitionOf(node);

    private static string Line(LineReading node) => node.Parameters[(node.Parameters.IndexOf(';') + 1)..];

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = node.Self ?? "Activation fixture",
        // Not a land for a surveil line: a land's "{mana}, {T}: Surveil N" is another family's.
        TypeLine = Family.PartitionOf(node) == SimpleInstructionRows.Surveil && !Line(node).Contains("this land", StringComparison.Ordinal)
            ? "Artifact Enchantment Creature — Aura Equipment" : "Artifact Enchantment Land Creature — Aura Equipment",
        OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Original] = node;

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var original = (LineReading)scene.Facts[Original]!;
        var definition = omitLine ? null : Family.From(node)!;
        if (CoinActivationGame.Reads(Line(original)))
        {
            await PlayCoinFixture(original, definition, scene, CoinFace.Heads);
            using var opposite = NewScene();
            await PlayCoinFixture(original, definition, opposite, CoinFace.Tails);
            return;
        }

        await PlayActivation(original, definition, scene);

        if (definition is not null && !DelayedCombatActivationGame.Reads(Line(original))
            && PrintedActivation.Of(Line(original)).SharedInstruction?.Keyword?.Game is SuspectOrCounterKeywordGame)
        {
            using var suspected = NewScene();
            var before = suspected.Snapshot();
            await PlayActivation(original, definition, suspected, alreadySuspected: true);
            Check(original, suspected, before, suspected.Snapshot());
        }
    }

    private async Task PlayCoinFixture(LineReading original, ActivatedAbilityDef? definition, Scene scene, CoinFace call)
    {
        var builder = CardDefinition.Creature(Host(original).Name, "{1}", 2, 3).WithType(CardType.Artifact);
        if (definition is not null) builder.WithAbility(definition);
        var game = scene.Game;
        var you = scene.You;
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(builder.Build(), you));
        game.SetTurn(game.Bob);
        await CoinActivationGame.Play(game, you, source, Line(original), call);
    }

    internal async Task PlayActivation(LineReading original, ActivatedAbilityDef? definition, Scene scene, bool alreadySuspected = false,
        bool replaceLife = false, bool removeSource = false)
    {
        var (game, you) = (scene.Game, scene.You);
        var line = Line(original);
        // The source is every kind of permanent the line may call itself.
        var name = Host(original).Name;
        var fixtureMana = PartitionOf(original) == "change-colors" ? "{G}" : "{1}";
        var delayed = DelayedCombatActivationGame.Reads(line);
        var attached = delayed ? null : PrintedActivation.Of(line).AttachedOperation;
        var builder = attached is { Equipment: true } || DelayedCombatActivationGame.ReadsEquipment(line)
            || line.Contains("Equipped creature phases out", StringComparison.Ordinal)
            ? CardDefinition.Artifact(name, "{1}").WithSubtype(CardSubtype.Equipment)
            : line.Contains(": Attach this Equipment ", StringComparison.Ordinal)
                ? CardDefinition.Artifact(name, "{1}").WithSubtype(CardSubtype.Equipment)
            : attached is { Equipment: false } || line.Contains(": Enchanted creature ", StringComparison.Ordinal)
                || line.Contains(": Attach this Aura ", StringComparison.Ordinal)
                ? CardDefinition.Enchantment(name, "{1}").WithSubtype(CardSubtype.Aura)
                    .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
                : line.Contains("you control no creatures", StringComparison.Ordinal)
                    ? CardDefinition.Enchantment(name, "{1}")
                    : line.Contains("gains control of this artifact", StringComparison.Ordinal)
                        ? CardDefinition.Artifact(name, "{1}")
                    // The fixture must survive the spare -1/-1 counters stocked to pay a counter-removal cost.
                    : CardDefinition.Creature(name, fixtureMana, 2, FixtureToughness());
        int FixtureToughness() => line.Contains("-1/-1 counter", StringComparison.Ordinal) ? 7
            : PartitionOf(original) == SwitchPowerAndToughnessRow.Partition ? 3 : 2;
        foreach (var (word, type) in new[] { ("this artifact", CardType.Artifact), ("this enchantment", CardType.Enchantment),
            ("this land", CardType.Land), ("other enchantments", CardType.Enchantment) })
            if (line.Contains(word, StringComparison.OrdinalIgnoreCase)) builder.WithType(type);
        if (definition is not null) builder.WithAbility(definition);
        var table = Table.Of(game);
        var source = game.Place(table.Owner, (Permanent)DefinitionBuild.Build(builder.Build(), table.Owner));
        if (table.Owner != you)
        {
            source = table.TakeNow(source);
            source.ClearSummoningSickness();
        }
        if (delayed)
        {
            await DelayedCombatActivationGame.Play(game, you, source, line,
                source.Abilities.OfType<Abilities.ActivatedAbility>().SingleOrDefault());
            return;
        }
        if (alreadySuspected) SuspectAction.Apply(source, source.Ref);

        if (line.Contains(SharedActivationTiming.Rider, StringComparison.Ordinal))
            scene.Facts["shared timing"] = SharedActivationTiming.Observe(game, you,
                source.Abilities.OfType<Abilities.ActivatedAbility>().SingleOrDefault(), line);

        var run = new SimpleActivationGame(game, you, source, line);
        run.Arrange();
        var color = run.Printed.SharedInstruction is { } printed ? ColorChangeWitness.Read(printed.Words) : null;
        var checkColors = color is null ? null : run.ArrangeColorProof(color);
        var copies = run.Printed.CopiesNextCast ? game.Record<SpellCopiedEvent>() : null;
        if (source.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>().SingleOrDefault() is { } ability
            && await run.ActivateAsync(ability))
        {
            if ((copies is not null || PartitionOf(original) == DamageShieldWords.Row)
                && run.Printed.Removes is { } cost)
            {
                var counter = ActivationCostGame.Removing().Match(cost).Groups["counter"].Value;
                source.Counters.Count(ActivationCostGame.CounterOf(counter)).Should().Be(1, cost);
            }
            if (copies is not null)
            {
                run.CheckPaid();
                game.Services.Triggers.WaitingOrDelayed.Should().BeEmpty("the ability has yet to resolve (CR 603.7a)");
                var instruction = ability.Definition.Should().BeOfType<ActivatedAbilityDef>().Which.Effect
                    .Should().BeOfType<EffectDef.CopyNextInstantOrSorcery>().Which;
                instruction.UsesIt.Should().Be(line.Contains(", copy it", StringComparison.Ordinal), line);
                instruction.Joined.Should().Be(line.Contains(" and you may choose new targets", StringComparison.Ordinal), line);
            }

            color?.QueueMutantChoices(game, you);
            if (removeSource && source.IsPresentOnBattlefield) game.Leave(source, ZoneType.Exile);
            if (replaceLife)
            {
                game.Services.Replacements.Register(new LambdaReplacement<LifeGainIntent>(
                    (_, _) => true, (intent, _) => intent with { Amount = 2 * intent.Amount }));
                game.Services.Replacements.Register(new LambdaReplacement<LifeLossIntent>(
                    (_, _) => true, (intent, _) => intent with { Amount = 2 * intent.Amount }));
            }
            await game.ResolveAsync();
            if (replaceLife)
            {
                run.Check(life: run.LifeGained > 0 ? 2 * run.LifeGained : null, lossMultiplier: 2);
                scene.Facts["checked activation"] = true;
            }
            if (checkColors is not null)
            {
                run.Check();
                await checkColors();
                scene.Facts["checked colors"] = true;
            }
        }
        scene.Facts["run"] = run;
        if (copies is not null)
        {
            run.Check();
            await ScenarioKit.Cast(game, you, "Shock", "R", game.Bob);
            game.Script(you).QueueTargets([you]);
            await game.ResolveAsync();
            scene.Facts["delayed copies"] = copies;
        }
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        if (CoinActivationGame.Reads(Line(node))) return;
        if (scene.Facts.GetValueOrDefault("shared timing") is ValueTuple<(bool, bool, bool, bool), (bool, bool, bool, bool)> timing)
            timing.Item1.Should().Be(timing.Item2, Line(node));
        if (DelayedCombatActivationGame.Reads(Line(node))) return;
        if (scene.Facts.TryGetValue("delayed copies", out var events))
        {
            var copy = ((IReadOnlyList<SpellCopiedEvent>)events!).Should().ContainSingle().Which.Spell
                .Should().BeOfType<Spell>().Which;
            copy.Controller.Should().BeSameAs(scene.You);
            copy.ChosenTargets.Should().ContainSingle().Which.Should().BeSameAs(scene.You);
        }
        else if (!scene.Facts.ContainsKey("checked colors") && !scene.Facts.ContainsKey("checked activation"))
            ((SimpleActivationGame)scene.Facts["run"]!).Check();
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var (partition, line) = (Family.PartitionOf(node), Line(node));
        LineReading With(string changed, string? part = null) => node with { Parameters = $"{part ?? partition};{changed}" };

        yield return With("{1}, " + line);
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        var (costs, effect) = (line[..colon], line[colon..]);
        var restriction = effect.IndexOf(" Activate only ", StringComparison.Ordinal);
        var shared = line.Contains(SharedActivationTiming.Rider, StringComparison.Ordinal);
        if (restriction < 0 && shared) restriction = effect.IndexOf(SharedActivationTiming.Rider, StringComparison.Ordinal);
        var instruction = restriction < 0 ? effect[2..] : effect[2..restriction];
        if (Regex.IsMatch(costs, @"Blight [0-9]+"))
            yield return With(Regex.Replace(costs, @"Blight ([0-9]+)", m => $"Blight {int.Parse(m.Groups[1].Value) + 1}") + effect);
        if (DelayedCombatActivationGame.Reads(line))
        {
            const string combat = " at end of combat.";
            const string end = " at the beginning of the next end step.";
            yield return With(DelayedCombatActivationGame.ReadsEquipment(line)
                ? line.Replace(end, combat, StringComparison.Ordinal)
                : line.Replace(combat, end, StringComparison.Ordinal));
            if (effect.Contains("target blocking creature", StringComparison.Ordinal))
                yield return With(line.Replace("target blocking creature", "target attacking creature", StringComparison.Ordinal));
            else
                yield return With(line.Replace("can't be blocked", "can't attack", StringComparison.Ordinal));
            if (effect.Contains(" and this creature", StringComparison.Ordinal))
                yield return With(line.Replace(" and this creature", "", StringComparison.Ordinal));
            yield break;
        }
        if (!costs.Contains("{T}", StringComparison.Ordinal)) yield return With("{T}, " + line);
        // A sorcery-speed counter cannot be played with a target on the stack (CR 307.5).
        if (partition != CounterInstructionRow.Partition && !shared)
            yield return With(line.Contains(" Activate only ", StringComparison.Ordinal)
                ? line[..line.IndexOf(" Activate only ", StringComparison.Ordinal)]
                : line + " Activate only as a sorcery.");
        if (shared)
            foreach (var changed in SharedActivationTiming.Mutations(line)) yield return With(changed);
        if (partition == GainControlRow.Partition)
        {
            var match = Regex.Match(effect, @"^: Gain control of (?<target>[^.]+?)(?<duration> until end of turn| for as long as [^.]+)?(?=\.)");
            if (match.Success)
            {
                var duration = match.Groups["duration"];
                var end = match.Length;
                var indefinite = costs + effect[..(end - duration.Length)];
                if (duration.Success) yield return With(indefinite + effect[end..]);
                if (duration.Value != " until end of turn")
                    yield return With(indefinite + " until end of turn" + effect[end..]);
                if (!duration.Success)
                    yield return With(indefinite + " for as long as you control this creature" + effect[end..]);
                var target = match.Groups["target"];
                var altered = target.Value.StartsWith("target artifact", StringComparison.Ordinal)
                    ? "target creature" : "target artifact";
                yield return With(costs + effect[..target.Index] + altered + effect[(target.Index + target.Length)..]);
            }
        }
        else if (partition == SwitchPowerAndToughnessRow.Partition)
        {
            var subject = instruction.Contains("each creature's", StringComparison.Ordinal) ? "this creature" : "each creature";
            var ending = restriction < 0 ? "" : effect[restriction..];
            yield return With($"{costs}: Switch {subject}'s power and toughness until end of turn.{ending}");
        }
        else if (instruction.TrimEnd('.') == PrintedActivation.ReturnForIndestructible)
        {
            yield return With(costs + ": This creature gains indestructible until end of turn.", TurnChangeActivationRow.Partition);
            yield return With(costs + ": Return this creature to its owner's hand.", SimpleInstructionRows.ReturnSelf);
        }
        else if (partition == CoinActivationGame.Partition)
        {
            yield return With(line.Replace("If you win the flip", "If they win the flip", StringComparison.Ordinal));
            yield return With(line.Replace("If you win the flip", "If you lose the flip", StringComparison.Ordinal));
            yield return With(line.Replace("Flip a coin", "Flip a coin twice", StringComparison.Ordinal));
            yield return With(costs + ": Flip a coin.");
        }
        else if (partition == CounterInstructionRow.Partition)
        {
            var otherKind = effect.StartsWith(": Counter target creature spell.", StringComparison.Ordinal)
                ? "enchantment spell" : "creature spell";
            yield return With(costs + ": Counter target " + otherKind + ".");
            if (!effect.Contains("activated ability", StringComparison.Ordinal))
                yield return With(costs + ": Counter target activated ability.");
        }
        else if (partition == SimpleInstructionRows.CountedGainLife || partition == "counted")
        {
            var end = restriction < 0 ? "" : effect[restriction..];
            var verbEnd = instruction.IndexOf(" life", StringComparison.Ordinal);
            var verb = instruction[..verbEnd].Split(" equal to", 2, StringSplitOptions.None)[0];
            if (char.IsDigit(verb[^1])) verb = verb[..verb.LastIndexOf(' ')];
            var fixedPartition = verb.Contains("gain", StringComparison.OrdinalIgnoreCase) ? SimpleInstructionRows.GainLife : "lose-life";
            yield return With($"{costs}: {verb} 17 life.{end}", fixedPartition);
        }
        else if (partition is PreventCombatDamageRow.Partition or "become-form")
            yield return With(costs + ": You gain 1 life.", SimpleInstructionRows.GainLife);
        else if (partition == "change-colors")
        {
            var ending = restriction < 0 ? "" : effect[restriction..];
            foreach (var mutation in ColorChangeWitness.Read(instruction)!.Mutations())
                yield return With(costs + ": " + mutation + ending);
        }
        else if (partition is DamageShieldWords.Row or DamageRedirectSpellGame.Id)
        {
            var ending = restriction < 0 ? "" : effect[restriction..];
            var mutations = partition == DamageShieldWords.Row ? DamageShieldWords.Mutations(instruction)
                : DamageRedirectSpellGame.Mutations(instruction);
            foreach (var mutation in mutations)
                yield return With(costs + ": " + mutation + ending);
        }
        else if (partition == "create-role")
        {
            yield return With(line.Replace("Young Hero", "Monster", StringComparison.Ordinal));
            yield return With(line.Replace("another target", "target", StringComparison.Ordinal));
        }
        else if (partition == AttachSourceRow.Partition)
        {
            var changed = line.Contains(" other than enchanted creature", StringComparison.Ordinal)
                ? line.Replace(" other than enchanted creature", "", StringComparison.Ordinal)
                : line.Contains(" an opponent controls", StringComparison.Ordinal)
                ? line.Replace(" an opponent controls", " you control", StringComparison.Ordinal)
                : line.Contains(" you control.", StringComparison.Ordinal)
                ? line.Replace(" you control.", ".", StringComparison.Ordinal)
                : line.Replace("target creature", "target creature you control", StringComparison.Ordinal);
            yield return With(changed);
        }
        else if (partition == SimpleInstructionRows.GraveyardReturn)
        {
            var destination = effect.Contains("to your hand", StringComparison.Ordinal)
                ? ": Put target card from your graveyard on top of your library."
                : ": Return target card from your graveyard to your hand.";
            yield return With(costs + destination);
            if (effect.Contains("on top of", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("on top of", "on the bottom of", StringComparison.Ordinal));
            if (effect.Contains("on the bottom of", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("on the bottom of", "on top of", StringComparison.Ordinal));
            if (effect.Contains("target artifact card", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("target artifact card", "target creature card", StringComparison.Ordinal));
            if (effect.Contains("target creature card", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("target creature card", "target artifact card", StringComparison.Ordinal));
        }
        else if (partition == "exile-top-choose-play")
        {
            var more = effect.Replace("top card", "top two cards", StringComparison.Ordinal)
                .Replace("top two cards", "top three cards", StringComparison.Ordinal)
                .Replace("play that card", "play those cards", StringComparison.Ordinal)
                .Replace("play it", "play them", StringComparison.Ordinal);
            if (effect.Contains("choose one of them", StringComparison.Ordinal))
                more = more.Replace("play those cards", "play that card", StringComparison.Ordinal)
                    .Replace("play them", "play it", StringComparison.Ordinal);
            if (more != effect) yield return With(costs + more);
        }
        else if (partition == "named-exile-search")
        {
            var capEnd = effect.IndexOf(" cards with that name", StringComparison.Ordinal);
            var capStart = effect.LastIndexOf(" for ", capEnd, StringComparison.Ordinal) + " for ".Length;
            var cap = effect[capStart..capEnd];
            yield return With(costs + effect[..capStart] + (cap == "up to two" ? "up to one" : "up to two") + effect[capEnd..]);
            var drawAt = effect.IndexOf(", then draws a card for each card exiled from their hand this way", StringComparison.Ordinal);
            if (drawAt >= 0)
                yield return With(costs + effect.Remove(drawAt, ", then draws a card for each card exiled from their hand this way".Length));
        }
        else if (partition == "reorder-library-top")
        {
            var changed = line.Contains("top three cards", StringComparison.Ordinal)
                ? line.Replace("top three cards", "top two cards", StringComparison.Ordinal)
                : line.Replace("top two cards", "top three cards", StringComparison.Ordinal);
            if (changed != line) yield return With(changed);
            else if (line.Contains("top card ", StringComparison.Ordinal))
                yield return With(line.Replace("top card ", "top two cards ", StringComparison.Ordinal));
            else if (line.Contains("top X cards", StringComparison.Ordinal))
                yield return With(line.Replace("top X cards", "top four cards", StringComparison.Ordinal)
                    .Replace(", where X is the number of cards in your hand", "", StringComparison.Ordinal)
                    .Replace(", where X is the number of Wizards on the battlefield", "", StringComparison.Ordinal));
        }
        else if (partition == LookAssignmentsSpellGame.Key)
        {
            foreach (var changed in LookAssignmentsObserver.Mutations(line)) yield return With(changed);
        }
        else if (partition == TopTakeSpellGame.Key)
        {
            foreach (var changed in TopTakeObserver.Mutations(line)) yield return With(changed);
        }
        else if (partition == SearchInstructionRow.Name
            && LandSearchEffectFamily.ReadLibrary(instruction.TrimEnd('.')) is { } search
            && QualifiedLibrarySearchObserver.Reads(instruction))
        {
            var observer = new QualifiedLibrarySearchObserver(instruction, announcedX: 3);
            // An artifact creature can satisfy either filter. Change the quality to a type the game witness lacks.
            var type = new[] { CardType.Artifact, CardType.Creature, CardType.Enchantment, CardType.Instant }
                .First(candidate => !observer.WitnessHasType(candidate));
            var elsewhere = search.To == FoundLandsGo.IntoYourHand ? FoundLandsGo.OntoTheBattlefield : FoundLandsGo.IntoYourHand;
            var suffix = restriction < 0 ? "" : effect[restriction..];
            var mutations = new[]
            {
                search with { Finds = ObjectFilter.Is(type), SecondArticle = false },
                search with { To = elsewhere, Reveal = null, TopInAnyOrder = false, TheCardOnTop = false },
                search with { Reveal = search.Reveal == false ? null : false, SaysCard = false },
            };
            foreach (var mutation in mutations)
            {
                if (LandSearchEffectFamily.Print(mutation) is { } words)
                    yield return With($"{costs}: {char.ToUpperInvariant(words[0])}{words[1..]}.{suffix}");
            }
        }
        else if (partition == PutIntoLibraryRow.Partition)
        {
            var move = effect.Contains("on top of ", StringComparison.Ordinal)
                ? effect.Replace("on top of ", "on the bottom of ", StringComparison.Ordinal)
                : effect.Replace("on the bottom of ", "on top of ", StringComparison.Ordinal);
            if (move != effect) yield return With(costs + move);
        }
        else if (partition == MillInstructionRow.Partition)
        {
            yield return With(costs + Milled().Replace(effect, m => m.Groups["verb"].Value
                + (m.Groups["n"].Value == "a card" ? " two cards" : " a card")));
            if (effect.Contains("Target player", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("Target player", "Target opponent", StringComparison.Ordinal));
        }
        else if (partition == SimpleInstructionRows.PutOwnedCommander)
        {
            yield return With(costs + (effect.Contains("into your hand", StringComparison.Ordinal)
                ? ": Put a commander you own from the command zone onto the battlefield."
                : ": Put your commander into your hand from the command zone."));
        }
        else if (partition == SimpleInstructionRows.NextCastCopy)
        {
            const string it = ", copy it";
            const string thatSpell = ", copy that spell";
            const string joined = " and you may choose";
            const string separate = ". You may choose";
            yield return With(costs + (effect.Contains(it, StringComparison.Ordinal)
                ? effect.Replace(it, thatSpell, StringComparison.Ordinal)
                : effect.Replace(thatSpell, it, StringComparison.Ordinal)));
            yield return With(costs + (effect.Contains(joined, StringComparison.Ordinal)
                ? effect.Replace(joined, separate, StringComparison.Ordinal)
                : effect.Replace(separate, joined, StringComparison.Ordinal)));
            yield return With(costs + effect.Replace("may choose", "choose", StringComparison.Ordinal));
            yield return With(costs + effect.Replace("spell this turn,", "spell next turn,", StringComparison.Ordinal));
            if (costs.Contains("Remove three ", StringComparison.Ordinal))
                yield return With(costs.Replace("Remove three ", "Remove two ", StringComparison.Ordinal) + effect);
            if (costs.StartsWith("{T}, ", StringComparison.Ordinal))
                yield return With(costs["{T}, ".Length..] + effect);
        }
        else if (partition == SimpleInstructionRows.CreatureToken)
        {
            // Flying added to or taken from the printed keywords.
            var sentence = effect[..(effect.IndexOf('.') + 1)];
            var with = sentence.IndexOf(" with ", StringComparison.Ordinal);
            var changed = with >= 0 ? sentence[..with] + "." : sentence[..^1] + " with flying.";
            yield return With(costs + effect.Replace(sentence, changed, StringComparison.Ordinal));
        }
        else if (effect.Contains(" becomes a copy of ", StringComparison.Ordinal))
        {
            // Another noun, and the exceptions dropped or one added.
            var noun = effect.Contains("target creature you control", StringComparison.Ordinal)
                    ? effect.Replace("target creature you control", "target creature", StringComparison.Ordinal)
                : effect.Contains("another target ", StringComparison.Ordinal)
                    ? effect.Replace("another target ", "target ", StringComparison.Ordinal)
                    : effect.Replace("target artifact, creature, enchantment, or land", "target creature", StringComparison.Ordinal)
                        .Replace("target artifact until", "target creature until", StringComparison.Ordinal);
            yield return With(costs + noun);
            var except = effect.IndexOf(", except ", StringComparison.Ordinal);
            yield return With(costs + (except < 0 ? effect.TrimEnd('.') + ", except it isn't legendary."
                : effect[..except] + "."));
        }
        else if (PrintedActivation.Of(line).AttachedOperation is { Action: var attached }
            && attached is AttachedHostObservation.Exile or AttachedHostObservation.Tap or AttachedHostObservation.Untap
                or AttachedHostObservation.Return or AttachedHostObservation.ReturnBoth)
        {
            var subject = effect.Contains("equipped ", StringComparison.Ordinal) ? "equipped creature"
                : effect.Contains("enchanted permanent", StringComparison.Ordinal) ? "enchanted permanent" : "enchanted creature";
            yield return attached == AttachedHostObservation.Exile
                ? With(costs + $": Tap {subject}.", TapHostRow.Partition)
                : With(costs + $": Exile {subject}.", ExileHostRow.Partition);
        }
        else if (partition == UntapSourceRow.Partition)
            yield return With(costs + ": Untap target creature.", SimpleInstructionRows.UntapTarget);
        else if (partition == TurnChangeActivationRow.Partition)
        {
            var power = Regex.Replace(effect, @"[+-]\d+(?=/)", number => $"+{Math.Abs(int.Parse(number.Value)) + 1}");
            if (power != effect) yield return With(costs + power);
            yield return With(costs + effect.Replace("until end of turn", "until your next turn", StringComparison.OrdinalIgnoreCase));
            if (effect.Contains("flying", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("flying", "reach", StringComparison.Ordinal));
        }
        else if (partition == DeclarationRequirementRow.Partition)
        {
            if (effect.Contains("Target artifact creature", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("Target artifact creature", "Target creature", StringComparison.Ordinal));
            if (effect.Contains("this creature this turn if able", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("blocks this creature this turn", "attacks this turn", StringComparison.Ordinal));
            if (effect.Contains("Creatures target player controls", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("Creatures target player controls", "Creatures you control", StringComparison.Ordinal));
            yield return With(costs + (effect.Contains(" this turn ", StringComparison.Ordinal)
                ? effect.Replace(" this turn ", " next turn ", StringComparison.Ordinal)
                : effect.Replace(" this combat ", " next combat ", StringComparison.Ordinal)));
        }
        else if (partition == "restrict-combat")
            yield return With(costs + effect.Replace("can't be blocked", "can't attack", StringComparison.Ordinal));
        else if (effect.StartsWith(": Tap ", StringComparison.Ordinal) || effect.StartsWith(": Untap ", StringComparison.Ordinal))
        {
            var taps = effect.StartsWith(": Tap ", StringComparison.Ordinal);
            yield return With(costs + (taps ? ": Untap " + effect[": Tap ".Length..] : ": Tap " + effect[": Untap ".Length..]),
                taps ? SimpleInstructionRows.UntapTarget : SimpleInstructionRows.TapTarget);
        }
        else if (partition == SimpleInstructionRows.Fight)
        {
            yield return With(costs + effect.Replace(": Target creature you control ", ": Target creature ", StringComparison.Ordinal));
            yield return With(costs + effect.Replace(" fights another target ", " fights up to one other target ", StringComparison.Ordinal)
                .Replace(" fights target ", " fights up to one target ", StringComparison.Ordinal));
        }
        else if (partition == SimpleInstructionRows.HoldTarget)
        {
            var target = effect[": Target ".Length..effect.IndexOf(" doesn't", StringComparison.Ordinal)];
            yield return With(costs + $": Tap target {target}.", SimpleInstructionRows.TapTarget);
        }
        else if (partition == SimpleInstructionRows.PhaseOut)
        {
            var subject = effect.StartsWith(": This ", StringComparison.Ordinal) ? "Enchanted creature" : "This permanent";
            yield return With(costs + $": {subject} phases out.");
        }
        else if (effect.StartsWith(": You may put ", StringComparison.Ordinal))
        {
            var sentence = effect[..(effect.IndexOf('.') + 1)];
            var changed = sentence.Contains(" tapped.", StringComparison.Ordinal)
                ? sentence.Replace(" tapped.", ".", StringComparison.Ordinal) : sentence[..^1] + " tapped.";
            yield return With(costs + effect.Replace(sentence, changed, StringComparison.Ordinal));
        }
        else if (partition == "damage" && CountDamageWords.Read(instruction) is { } damage)
        {
            var noun = damage.Count.Noun;
            yield return With(costs + effect.Replace(noun,
                noun == "creatures you control" ? "artifacts you control" : "creatures you control", StringComparison.Ordinal));
        }
        else if (partition == "damage" && FixedGroupDamageWords.Read(instruction) is { } fixedDamage)
        {
            var printedAmount = fixedDamage.Amount == 0 ? "X" : fixedDamage.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            yield return With(costs + effect.Replace($" {printedAmount} damage", $" {fixedDamage.Amount + 1} damage", StringComparison.Ordinal));
            var another = fixedDamage.Group == "each planeswalker" ? "each creature" : "each planeswalker";
            yield return With(costs + effect.Replace(fixedDamage.Group, another, StringComparison.Ordinal));
        }
        else if (partition is SimpleInstructionRows.GainLife or "lose-life" or "opponent-damage")
        {
            var changed = Regex.Replace(effect, @"\b([0-9]+) (life|damage)\b",
                match => $"{int.Parse(match.Groups[1].Value) + 1} {match.Groups[2].Value}");
            yield return With(costs + changed);
            if (effect.Contains("Target player", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("Target player", "Target opponent", StringComparison.Ordinal));
            if (effect.Contains("Target opponent", StringComparison.Ordinal))
                yield return With(costs + effect.Replace("Target opponent", "Target player", StringComparison.Ordinal));
        }
        else if (partition == "exile-graveyard-by-type")
            // The other type of card asked for (CR 608.2c).
            yield return With(costs + (effect.Contains("a creature card", StringComparison.Ordinal)
                ? effect.Replace("a creature card", "a land card", StringComparison.Ordinal)
                : Regex.Replace(effect, "an? (?:artifact|enchantment|land) card", "a creature card")));
        else if (partition == "exile-graveyard")
        {
            // Other cards than the ones said (CR 404.2).
            var sentence = effect[..(effect.IndexOf('.') + 1)];
            var other = sentence == ": Exile all graveyards."
                ? ": Exile each opponent's graveyard." : ": Exile all graveyards.";
            yield return With(costs + effect.Replace(sentence, other, StringComparison.Ordinal));
        }
        else if (partition == "regenerate")
            yield return With(costs + ": Regenerate all creatures.");
        else if (partition == "gain-type")
            yield return With(costs + (effect.Contains("becomes an artifact", StringComparison.Ordinal)
                ? effect.Replace("becomes an artifact", "becomes an enchantment", StringComparison.Ordinal)
                : effect.Replace("becomes an enchantment", "becomes an artifact", StringComparison.Ordinal)));
        else if (partition == "chosen-protection")
            // Another list to choose from (CR 702.16a).
            yield return With(costs + (effect.Contains(" or from the color", StringComparison.Ordinal)
                ? Regex.Replace(effect, "from (?:colorless|artifacts) or from the color", "from the color")
                : effect.Replace("from the color", "from colorless or from the color", StringComparison.Ordinal)));
        else if (partition == "animate-permanent")
            yield return With(costs + Regex.Replace(effect, @"\d+(?=/)", power => $"{int.Parse(power.Value) + 1}"));
        else if (partition == SimpleInstructionRows.AdditionalBlock)
            yield return With(costs + ": Regenerate this creature.", "regenerate");
        else if (partition == "players-discard")
            yield return With(costs + (effect.Contains(" a card", StringComparison.Ordinal)
                ? effect.Replace(" a card", " two cards", StringComparison.Ordinal)
                : Regex.Replace(effect, @"\b(?:two|three|four|five) cards\b", "a card")));
        else if (partition == "player-sacrifices")
            // Twice as many (CR 701.21a).
            yield return With(costs + Regex.Replace(effect, @"sacrifices a (creature|land)\b", "sacrifices two $1s"));
        else if (partition == "players-draw")
        {
            yield return With(costs + (effect.Contains(" a card", StringComparison.Ordinal)
                ? effect.Replace(" a card", " two cards", StringComparison.Ordinal)
                : effect.Replace(" two cards", " a card", StringComparison.Ordinal)));
            // Another reading of who draws (CR 109.5).
            yield return With(costs + effect.Replace("Each player draws", "Draw", StringComparison.Ordinal), SimpleInstructionRows.Draw);
        }
        else if (partition == "predefined-tokens")
        {
            var end = effect.IndexOf('.');
            var creation = effect[..end] == ": Create a Treasure token" ? ": Create a Food token" : ": Create a Treasure token";
            yield return With(costs + creation + effect[end..]);
        }
        else if (partition == "keyword-action" && instruction.StartsWith("Incubate ", StringComparison.Ordinal))
        {
            // Another number of counters (CR 701.53a), and each word that narrows or widens the sacrifice (CR 602.2b).
            yield return With(costs + Regex.Replace(effect, "Incubate ([0-9]+)", m => $"Incubate {int.Parse(m.Groups[1].Value) + 1}"));
            foreach (var (said, other) in new[] { ("Sacrifice another ", "Sacrifice a "), ("creature or artifact", "creature") })
                if (costs.Contains(said, StringComparison.Ordinal))
                    yield return With(costs.Replace(said, other, StringComparison.Ordinal) + effect);
        }
        else if (partition == "keyword-action" && effect.StartsWith(": Proliferate twice.", StringComparison.Ordinal))
            yield return With(costs + effect.Replace(": Proliferate twice.", ": Proliferate.", StringComparison.Ordinal));
        else if (partition == "keyword-action" && effect.StartsWith(": Venture into the dungeon.", StringComparison.Ordinal))
            yield return With(costs + effect.Replace(": Venture into the dungeon.", ": You take the initiative.", StringComparison.Ordinal));
        else if (partition == "keyword-action" && effect.StartsWith(": You take the initiative.", StringComparison.Ordinal))
            yield return With(costs + effect.Replace(": You take the initiative.", ": Venture into the dungeon.", StringComparison.Ordinal));
        else if (partition == "keyword-action" && effect == ": Detain target nonland permanent an opponent controls.")
            yield return With(costs + ": Detain target creature an opponent controls.");
        else if (partition == "keyword-action" && effect.StartsWith(": Proliferate.", StringComparison.Ordinal))
            yield return With(costs + effect.Replace(": Proliferate.", ": This creature explores.", StringComparison.Ordinal));
        else if (partition == "keyword-action" && effect.Contains(" connives X,", StringComparison.Ordinal))
            yield return With(costs + effect.Replace("connives X, where X is the number of creatures that died this turn",
                "connives 3", StringComparison.Ordinal));
        else if (partition == "keyword-action" && instruction == "Goad target creature.")
            yield return With(costs + effect.Replace("target creature", "target creature an opponent controls", StringComparison.Ordinal));
        else if (partition == "keyword-action"
            && instruction == "Until your next turn, target creature an opponent controls can't be blocked. Goad that creature.")
        {
            yield return With(costs + effect.Replace(instruction, "Goad target creature an opponent controls.", StringComparison.Ordinal));
            yield return With(costs + effect.Replace(" an opponent controls", "", StringComparison.Ordinal));
        }
        else if (partition == "keyword-action"
            && instruction == "If this creature is suspected, put a +1/+1 counter on it. Otherwise, suspect it.")
        {
            yield return With(costs + effect.Replace("a +1/+1 counter", "two +1/+1 counters", StringComparison.Ordinal));
            yield return With(costs + effect.Replace(instruction, "Suspect this creature.", StringComparison.Ordinal));
        }
        else if (partition == "keyword-action" && !Numbered().IsMatch(effect))
            yield return With(costs + (effect.Contains(" explores.", StringComparison.Ordinal)
                ? effect.Replace(" explores.", " connives.", StringComparison.Ordinal)
                : Regex.Replace(effect, @" connives(?: [0-9]+)?\.", " explores.")));
        else if (effect.Contains("Draw a card", StringComparison.Ordinal))
            yield return With(costs + effect.Replace("Draw a card", "Draw two cards", StringComparison.Ordinal));
        else if (effect.Contains("Draw ", StringComparison.Ordinal))
            yield return With(costs + Regex.Replace(effect, "Draw [a-z]+ cards", "Draw a card"));
        else if (effect.StartsWith(": Return this ", StringComparison.Ordinal))
            yield return With(costs + ": Return target creature to its owner's hand.", SimpleInstructionRows.ReturnTarget);
        else if (effect.StartsWith(": Return ", StringComparison.Ordinal))
            yield return With(costs + (effect.StartsWith(": Return target creature ", StringComparison.Ordinal)
                    ? ": Return target artifact to its owner's hand." : ": Return target creature to its owner's hand."),
                SimpleInstructionRows.ReturnTarget);
        else if (Numbered().IsMatch(effect))
            yield return With(costs + Numbered().Replace(effect, m => $"{m.Groups["verb"].Value} {int.Parse(m.Groups["n"].Value) + 1}"));
        else if (Removed().Match(effect) is { Success: true } removed)
        {
            var (verb, group) = (removed.Groups["verb"].Value, removed.Groups["group"].Value);
            var destroys = verb == "Destroy";
            yield return With(costs + effect.Replace(removed.Value, $": {(destroys ? "Exile" : "Destroy")} {group}.", StringComparison.Ordinal),
                destroys ? SimpleInstructionRows.ExileGroup : SimpleInstructionRows.DestroyGroup);
            yield return With(costs + effect.Replace(removed.Value, $": {verb} all lands.", StringComparison.Ordinal));
            // Each part of a narrower group left out or said another way.
            foreach (var (said, other) in new[]
            {
                (" whose controller was dealt combat damage by this creature this turn", ""),
                (" with mana value X or less", " with mana value X"), (" with mana value X", " with mana value X or less"),
                (" with mana value equal to the number of ", " with power equal to the number of "),
            })
                if (group.Contains(said, StringComparison.Ordinal))
                    yield return With(costs + effect.Replace(said, other, StringComparison.Ordinal));
        }
        else
        {
            yield return With(costs + Milled().Replace(effect,
                m => $"{m.Groups["verb"].Value} {(m.Groups["n"].Value == "a card" ? "two cards" : "a card")}"));
            // Another reading of who mills (CR 109.5).
            var everyone = partition == SimpleInstructionRows.EachPlayerMills;
            yield return With(costs + (everyone
                    ? effect.Replace("Each player mills", "Mill", StringComparison.Ordinal)
                    : effect.Replace("Mill", "Each player mills", StringComparison.Ordinal)),
                everyone ? SimpleInstructionRows.Mill : SimpleInstructionRows.EachPlayerMills);
        }

        yield return With(line, partition == SimpleInstructionRows.Draw ? SimpleInstructionRows.GainLife : SimpleInstructionRows.Draw);
    }
}
