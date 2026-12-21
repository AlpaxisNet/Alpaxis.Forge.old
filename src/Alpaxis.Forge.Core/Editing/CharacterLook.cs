using System.Collections.Generic;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;

namespace Alpaxis.Forge.Editing;

/// <summary>How an NPC script that shows a player character looks: its animation, direction, colours and texts.</summary>
public sealed class CharacterLook
{
	/// <summary>The animation with the script's image names applied; null when none could be loaded.</summary>
	public Animation? Ani { get; set; }

	/// <summary>The direction, 0 to 3.</summary>
	public int Dir { get; set; } = 2;

	/// <summary>The five body colours, or null when the script sets none; an alpha of 0 means unset.</summary>
	public Rgba[]? Colors { get; set; }

	/// <summary>The sprite types that are not drawn.</summary>
	public Dictionary<string, bool> Skip { get; set; } = [];

	/// <summary>The nickname.</summary>
	public string Nick { get; set; } = "";

	/// <summary>The chat text.</summary>
	public string Chat { get; set; } = "";

	/// <summary>The area the character covers in level pixels relative to its position.</summary>
	public RectI Bounds()
	{
		var body = default(RectI);
		var other = default(RectI);
		if (Ani is { Frames.Count: > 0 })
		{
			foreach (var piece in Ani.Frames[0].Dirs[System.Math.Min(Dir, 3)])
			{
				var sprite = Ani.ResolvePiece(piece);
				if (sprite is null || Skip.GetValueOrDefault(sprite.Type) || sprite.Type == "SPRITES")
					continue;
				var rect = RectI.From(piece.XOffset, piece.YOffset, piece.XOffset + sprite.Width, piece.YOffset + sprite.Height);
				if (sprite.Type is "BODY" or "HEAD" or "SHIELD")
					body = body.Union(rect);
				else
					other = other.Union(rect);
			}
		}
		if (body.IsEmpty)
			body = other;
		return body.IsEmpty ? RectI.From(0, 0, 32, 48) : body;
	}
}
