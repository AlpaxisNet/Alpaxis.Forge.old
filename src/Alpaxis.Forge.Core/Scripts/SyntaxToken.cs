namespace Alpaxis.Forge.Scripts;

/// <summary>A coloured stretch of source text.</summary>
/// <param name="Start">The first character.</param>
/// <param name="End">The character after the last.</param>
/// <param name="Scope">The kind of token, such as "keyword" or "string".</param>
public readonly record struct SyntaxToken(int Start, int End, string Scope);
