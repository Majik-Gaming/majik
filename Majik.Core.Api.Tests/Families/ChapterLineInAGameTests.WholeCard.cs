using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ChapterLineInAGameTests
{
    public static IPlaysLine LineGame => new CardLineGame(PlayChapters);

    private static async Task PlayChapters(string name, IReadOnlyList<FoundLine> lines)
    {
        foreach (var line in lines)
        {
            var frame = (ChapterDef)Family.Define(line.Reading)!.Value.Single();
            foreach (var number in frame.Chapters)
            {
                using var scene = new Scene();
                Table.Count();
                var game = scene.Game;
                game.SetTurn(scene.You);
                var saga = (Permanent)game.Game.CreateCard(scene.You, name);
                var effect = ChapterEffectProof.For(new ChapterDef(Seq.Of(number), frame.Effect!, frame.Targets), scene);
                saga.Counters.Add(CounterType.Lore, number - 1);
                game.Place(scene.You, saga, ZoneType.Battlefield);
                effect.BeforeChapter();
                var before = effect.Done();
                ChapterSagaGame.Change(game, saga, 1);
                await game.ResolveAsync();
                effect.Done().Should().Be(before + effect.EachTime(frame.Effect!),
                    "chapter {0} does what its printed line says", number);
                await effect.FinishChapter();
                effect.Check(frame.Effect!, turns: 0);
            }
        }
    }
}
