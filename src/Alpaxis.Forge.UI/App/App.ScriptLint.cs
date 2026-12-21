using System.Collections.Generic;
using Alpaxis.Forge.Scripts;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Checks a script for mistakes and adds a line per problem.</summary>
	partial void LintScript(string code, List<(string Text, bool Warning)> problems)
	{
		foreach (var problem in ScriptLinter.Lint(code))
			problems.Add((problem.ToString(), problem.Warning));
	}
}
