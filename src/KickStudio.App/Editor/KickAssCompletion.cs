using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using KickStudio.Core.Assets;
using KickStudio.Core.Language;

namespace KickStudio.App.Editor;

/// <summary>A completion entry for a Kick Assembler keyword, directive, function or constant.</summary>
public sealed class KickAssCompletionData(string text, string description) : ICompletionData
{
    public IImage? Image => null;

    public string Text { get; } = text;

    public object Content => Text;

    public object Description { get; } = description;

    public double Priority => 0;

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) =>
        textArea.Document.Replace(completionSegment, Text);

    /// <summary>Entries whose text starts with the given prefix ('.' for directives, '#' for preprocessor).</summary>
    public static IEnumerable<KickAssCompletionData> For(string prefix)
    {
        IEnumerable<KickAssCompletionData> all = prefix.StartsWith('.')
            ? KickAssLanguage.Directives.Select(d => new KickAssCompletionData(d.Name, $"{d.Description}\n{d.Example}"))
            : prefix.StartsWith('#')
                ? KickAssLanguage.PreprocessorDirectives.Select(d => new KickAssCompletionData(d.Name, $"{d.Description}\n{d.Example}"))
                : KickAssLanguage.StandardMnemonics.Select(m => new KickAssCompletionData(m, "6502 instruction"))
                    .Concat(KickAssLanguage.IllegalMnemonics.Select(m => new KickAssCompletionData(m, "Illegal 6502 instruction")))
                    .Concat(KickAssLanguage.Functions.Select(f => new KickAssCompletionData(f, "Script function")))
                    .Concat(KickAssLanguage.ColorConstants.Select(c => new KickAssCompletionData(c, "Colour constant")))
                    .Concat(KickAssLanguage.Constants.Select(c => new KickAssCompletionData(c, "Constant")))
                    .Concat(KickAssLanguage.BuiltInMacros.Select(m => new KickAssCompletionData(m, "Built-in macro")))
                    .Concat(HardwareSource.All.Select(l => new KickAssCompletionData(l.Name, $"${l.Address:x4}  {l.Description}\n#import \"hardware.asm\"")));

        return all.Where(d => d.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .GroupBy(d => d.Text)
            .Select(g => g.First())
            .OrderBy(d => d.Text, StringComparer.OrdinalIgnoreCase);
    }
}
