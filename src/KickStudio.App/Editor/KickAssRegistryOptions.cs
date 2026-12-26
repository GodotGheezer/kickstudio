using System.Text;
using KickStudio.Core.Languages;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace KickStudio.App.Editor;

/// <summary>TextMate registry that serves the generated grammars of the project languages and the built-in themes.</summary>
public sealed class KickAssRegistryOptions : IRegistryOptions
{
    private readonly RegistryOptions _builtIn;
    private readonly Dictionary<string, IRawGrammar> _grammars = [];

    public KickAssRegistryOptions(ThemeName theme) => _builtIn = new RegistryOptions(theme);

    public IRawGrammar GetGrammar(string scopeName)
    {
        if (ProjectLanguage.All.FirstOrDefault(l => l.GrammarScope == scopeName) is not { } language)
        {
            return _builtIn.GetGrammar(scopeName);
        }

        if (!_grammars.TryGetValue(scopeName, out var grammar))
        {
            using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(language.GrammarJson())));
            grammar = GrammarReader.ReadGrammarSync(reader);
            _grammars[scopeName] = grammar;
        }

        return grammar;
    }

    public ICollection<string> GetInjections(string scopeName) => _builtIn.GetInjections(scopeName) ?? [];

    public IRawTheme GetTheme(string scopeName) => _builtIn.GetTheme(scopeName);

    public IRawTheme GetDefaultTheme() => _builtIn.GetDefaultTheme();
}
