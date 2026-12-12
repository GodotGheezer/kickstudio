using System.Text;
using KickStudio.Core.Language;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace KickStudio.App.Editor;

/// <summary>TextMate registry that serves the generated Kick Assembler grammar and the built-in themes.</summary>
public sealed class KickAssRegistryOptions : IRegistryOptions
{
    private readonly RegistryOptions _builtIn;
    private IRawGrammar? _grammar;

    public KickAssRegistryOptions(ThemeName theme) => _builtIn = new RegistryOptions(theme);

    public IRawGrammar GetGrammar(string scopeName)
    {
        if (scopeName != KickAssGrammar.ScopeName)
        {
            return _builtIn.GetGrammar(scopeName);
        }

        if (_grammar is null)
        {
            using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(KickAssGrammar.ToJson())));
            _grammar = GrammarReader.ReadGrammarSync(reader);
        }

        return _grammar;
    }

    public ICollection<string> GetInjections(string scopeName) => _builtIn.GetInjections(scopeName) ?? [];

    public IRawTheme GetTheme(string scopeName) => _builtIn.GetTheme(scopeName);

    public IRawTheme GetDefaultTheme() => _builtIn.GetDefaultTheme();
}
