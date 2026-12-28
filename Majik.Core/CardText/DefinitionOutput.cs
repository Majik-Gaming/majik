namespace Majik.Core.CardText;

internal enum DefinitionForm { CSharp, Data }

/// <summary>The generated directory and canonical formats understood by both definition commands.</summary>
internal static class DefinitionOutput
{
    internal const DefinitionForm ActiveForm = DefinitionForm.CSharp;
    internal const string DirectoryPath = "Majik.Core/CardData/Defined/Generated";
    internal const string DataSuffix = ".def.json";

    internal static string Suffix(DefinitionForm form) => form == DefinitionForm.Data ? DataSuffix : ".cs";

    internal static byte[] Bytes(GeneratedCard card, DefinitionForm form) => form == DefinitionForm.Data
        ? Definitions.Storage.DefinitionText.Write(card.ClassName, card.Definition)
        : DefinitionSource.WriteBytes(card);
}
