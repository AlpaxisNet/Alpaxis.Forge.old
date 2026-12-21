using System;
using System.Collections.Generic;
using Alpaxis.Forge.Assets;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.Imaging;
using Alpaxis.Forge.Numerics;
using Alpaxis.Forge.Theme;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.Drawing;

/// <summary>Draws animation frames on the screen.</summary>
/// <param name="renderer">The renderer that finds sprite images.</param>
public sealed class GaniDrawer(GaniRenderer renderer)
{
	private readonly Dictionary<(long Image, RectI Source, EffectKind Kind, double R, double G, double B, double A), PixelImage> _effects = [];

	/// <summary>Draws a frame centred in a rectangle at an integer zoom; sprite types in skip are left out.</summary>
	public void Render(UiContext c, RectI r, Animation animation, int frame, int direction, int zoom, IReadOnlyDictionary<string, bool>? skip = null)
	{
		if (animation.Frames.Count == 0)
			return;
		if (frame < 0 || frame >= animation.Frames.Count)
			frame = 0;
		if (direction < 0 || direction > 3)
			direction = 2;
		var pieces = animation.Frames[frame].Dirs[direction];
		var box = default(RectI);
		foreach (var piece in pieces)
		{
			var sprite = animation.ResolvePiece(piece);
			if (sprite is null || (skip is not null && skip.GetValueOrDefault(sprite.Type)))
				continue;
			var rect = RectI.From(piece.XOffset, piece.YOffset, piece.XOffset + sprite.Width, piece.YOffset + sprite.Height);
			box = box.IsEmpty ? rect : box.Union(rect);
		}
		if (box.IsEmpty)
			return;
		var z = Math.Max(1, zoom);
		var cx = r.Min.X + r.Dx / 2 - (box.Min.X + box.Dx / 2) * z;
		var cy = r.Min.Y + r.Dy / 2 - (box.Min.Y + box.Dy / 2) * z;
		foreach (var piece in pieces)
		{
			var sprite = animation.ResolvePiece(piece);
			if (sprite is null || (skip is not null && skip.GetValueOrDefault(sprite.Type)))
				continue;
			DrawSprite(c, animation, sprite, piece.XOffset, piece.YOffset, z, cx, cy);
		}
	}

	/// <summary>Draws a frame with its canvas anchored at a point.</summary>
	public void RenderAt(UiContext c, int x, int y, Animation animation, int frame, int direction, double zoom, IReadOnlyDictionary<string, bool>? skip)
	{
		if (animation.Frames.Count == 0)
			return;
		if (frame < 0 || frame >= animation.Frames.Count)
			frame = 0;
		if (direction < 0 || direction > 3)
			direction = 2;
		var z = zoom <= 0 ? 1 : zoom;
		foreach (var piece in animation.Frames[frame].Dirs[direction])
		{
			var sprite = animation.ResolvePiece(piece);
			if (sprite is null || (skip is not null && skip.GetValueOrDefault(sprite.Type)))
				continue;
			DrawSprite(c, animation, sprite, piece.XOffset, piece.YOffset, z, x, y);
		}
	}

	private void DrawSprite(UiContext c, Animation animation, Sprite sprite, int offsetX, int offsetY, double z, int cx, int cy)
	{
		var image = renderer.ImageFor(animation, sprite);
		if (image is null)
			return;
		var zoom = sprite.Zoom <= 0 ? 1 : sprite.Zoom;
		var scaleX = sprite.XScale == 0 ? 1 : sprite.XScale;
		var scaleY = sprite.YScale == 0 ? 1 : sprite.YScale;
		var w = Math.Max(1, (int)(sprite.Width * zoom * scaleX));
		var h = Math.Max(1, (int)(sprite.Height * zoom * scaleY));
		int Scaled(int value) => GoMath.RoundToInt(value * z);
		var baseWidth = (int)(sprite.Width * zoom * z);
		var baseHeight = (int)(sprite.Height * zoom * z);
		var sx = cx + Scaled(offsetX) + (baseWidth - Scaled(w)) / 2;
		var sy = cy + Scaled(offsetY) + (baseHeight - Scaled(h)) / 2;
		var source = RectI.From(sprite.Left, sprite.Top, sprite.Left + sprite.Width, sprite.Top + sprite.Height);
		var destination = RectI.From(sx, sy, sx + Scaled(w), sy + Scaled(h));
		void Body()
		{
			void Children(int from, int to, int step)
			{
				for (var index = from; index != to; index += step)
				{
					var attach = sprite.Attached[index];
					if (animation.Sprites.TryGetValue(attach.Index, out var child))
						DrawSprite(c, animation, child, offsetX + (int)(attach.Offset.X * scaleX), offsetY + (int)(attach.Offset.Y * scaleY), z, cx, cy);
				}
			}
			var behind = Math.Max(0, Math.Min(sprite.AttachBehind, sprite.Attached.Count));
			Children(behind - 1, -1, -1);
			var (kind, tint) = sprite.Effect();
			var picture = image;
			var part = source;
			if (kind != EffectKind.None)
			{
				picture = Effect(image, source, kind, tint);
				part = picture.Bounds;
			}
			c.DrawSubImage(picture, part, destination, true);
			Children(behind, sprite.Attached.Count, 1);
		}
		if (sprite.Rotation != 0)
			c.Frame.WithRotation(sx + destination.Dx / 2, sy + destination.Dy / 2, sprite.Rotation * Math.PI / 180, Body);
		else
			Body();
	}

	private PixelImage Effect(PixelImage image, RectI source, EffectKind kind, double[] tint)
	{
		var key = (image.Id, source, kind, tint[0], tint[1], tint[2], tint[3]);
		if (_effects.TryGetValue(key, out var cached))
			return cached;
		var made = GaniEffects.EffectImage(image, source, kind, tint);
		made.Retained = true;
		if (_effects.Count > 256)
			_effects.Clear();
		_effects[key] = made;
		return made;
	}
}
