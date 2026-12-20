using System;
using System.Collections.Generic;
using System.Globalization;
using Alpaxis.Forge.Gani;
using Alpaxis.Forge.UI.Toolkit;

namespace Alpaxis.Forge.UI.App;

public sealed partial class ForgeEditor
{
	/// <summary>Runs a named key binding of the animation editor; false when the action is not one of its own.</summary>
	/// <param name="action">The name of the action, as the key binding table lists it.</param>
	public bool DispatchGaniKeybind(string action)
	{
		var (animation, view, _) = ActiveGani();
		if (animation is null || view is null)
			return false;
		var dir = GaniEffectiveDir(animation, view.Dir);
		var pieces = view.Frame >= 0 && view.Frame < animation.Frames.Count ? animation.Frames[view.Frame].Dirs[dir] : [];
		switch (action)
		{
			case "Save":
				SaveActive();
				break;
			case "Open":
				OpenNativeFile();
				break;
			case "Undo":
				GaniUndoShortcut(animation, view);
				break;
			case "Redo":
				if (view.Redo.Count > 0)
				{
					view.Undo.Add(animation.Clone());
					animation = view.Redo[^1];
					view.Redo.RemoveAt(view.Redo.Count - 1);
					Docs[Active].Gani = animation;
				}
				break;
			case "Play / Pause":
				view.Playing = !view.Playing;
				if (view.Playing)
					view.PlayStart = DateTime.UtcNow;
				break;
			case "Zoom In":
				view.ZoomStep(1, default);
				break;
			case "Zoom Out":
				view.ZoomStep(-1, default);
				break;
			case "Deselect / Close":
				view.PieceSel = -1;
				view.PieceSelSet = [];
				break;
			case "Delete Piece":
				if (!animation.Movie && view.PieceSelSet.Count > 0)
					GaniDeleteSelectedPieces(animation, view);
				break;
			case "Select All Sprites":
				if (!animation.Movie)
					GaniSelectAllPieces(animation, view);
				break;
			case "Cycle Sprite (Shift = add)":
				if (animation.Order.Count == 0)
					break;
				var index = Math.Max(0, animation.Order.IndexOf(view.Selected));
				view.Selected = animation.Order[(index + 1) % animation.Order.Count];
				view.PieceSel = -1;
				view.PieceSelSet = [];
				break;
			case "Layer Up":
				if (view.PieceSel >= 0 && view.PieceSel < pieces.Count - 1 && !animation.Movie)
				{
					GaniSnapshot(animation, view);
					(pieces[view.PieceSel], pieces[view.PieceSel + 1]) = (pieces[view.PieceSel + 1], pieces[view.PieceSel]);
					view.PieceSel++;
					GaniDirtyNow();
				}
				break;
			case "Layer Down":
				if (view.PieceSel > 0 && view.PieceSel < pieces.Count && !animation.Movie)
				{
					GaniSnapshot(animation, view);
					(pieces[view.PieceSel], pieces[view.PieceSel - 1]) = (pieces[view.PieceSel - 1], pieces[view.PieceSel]);
					view.PieceSel--;
					GaniDirtyNow();
				}
				break;
			case "Previous Frame":
				view.Frame = Clamp(view.Frame - 1, 0, Math.Max(0, animation.Frames.Count - 1));
				break;
			case "Next Frame":
				view.Frame = Clamp(view.Frame + 1, 0, Math.Max(0, animation.Frames.Count - 1));
				break;
			case "Toggle Panels":
				view.PanelsHidden = !view.PanelsHidden;
				break;
			case "Reset Editor":
				ApplyDefaultSettings();
				view.Zoom = 1;
				view.PanX = 0;
				view.PanY = 0;
				view.Frame = 0;
				view.PieceSel = -1;
				view.PieceSelSet = [];
				break;
			case "About / Info":
				CloseModals();
				ShowAbout = true;
				break;
			case "Settings":
				CloseModals();
				ShowSettings = true;
				break;
			default:
				return false;
		}
		return true;
	}

	private void GaniUndoShortcut(Animation animation, GaniView view)
	{
		if (view.Undo.Count == 0)
			return;
		view.Redo.Add(animation.Clone());
		Docs[Active].Gani = view.Undo[^1];
		view.Undo.RemoveAt(view.Undo.Count - 1);
	}

	/// <summary>Selects every piece of the frame and direction being edited.</summary>
	public void GaniSelectAllPieces(Animation animation, GaniView view)
	{
		if (animation.Movie || view.Frame < 0 || view.Frame >= animation.Frames.Count)
			return;
		var dir = GaniEffectiveDir(animation, view.Dir);
		var pieces = animation.Frames[view.Frame].Dirs[dir];
		view.PieceSelSet = [];
		for (var i = 0; i < pieces.Count; i++)
			view.PieceSelSet.Add(i);
		if (pieces.Count > 0)
		{
			view.PieceSel = 0;
			view.Selected = pieces[0].SpriteIndex;
		}
		else
		{
			view.PieceSel = -1;
		}
		view.SelFrame = view.Frame;
		view.SelDir = dir;
		view.Inputs = [];
	}

	/// <summary>Deletes the selected pieces of the frame and direction being edited.</summary>
	public void GaniDeleteSelectedPieces(Animation animation, GaniView view)
	{
		if (animation.Movie || view.PieceSelSet.Count == 0 || view.Frame < 0 || view.Frame >= animation.Frames.Count)
			return;
		var dir = GaniEffectiveDir(animation, view.Dir);
		var pieces = animation.Frames[view.Frame].Dirs[dir];
		GaniSnapshot(animation, view);
		var kept = new List<Piece>();
		for (var i = 0; i < pieces.Count; i++)
		{
			if (!view.PieceSelSet.Contains(i))
				kept.Add(pieces[i]);
		}
		animation.Frames[view.Frame].Dirs[dir] = kept;
		view.PieceSelSet = [];
		view.PieceSel = -1;
		GaniDirtyNow();
	}

	/// <summary>Moves the selected pieces by a distance; the arrow keys (or W, A, S, D when the keys are swapped) call it.</summary>
	public void MoveGaniSelection(Animation? animation, GaniView? view, int dx, int dy)
	{
		if (animation is null || view is null || view.PieceSelSet.Count == 0 || view.Frame < 0 || view.Frame >= animation.Frames.Count)
			return;
		var dir = GaniEffectiveDir(animation, view.Dir);
		var pieces = animation.Frames[view.Frame].Dirs[dir];
		GaniSnapshot(animation, view);
		foreach (var i in view.PieceSelSet)
		{
			if (i >= 0 && i < pieces.Count)
			{
				pieces[i].XOffset += dx;
				pieces[i].YOffset += dy;
			}
		}
		if (view.PieceSel >= 0 && view.PieceSel < pieces.Count)
		{
			var piece = pieces[view.PieceSel];
			GaniField(view, "itemPosX").SetText(piece.XOffset.ToString(CultureInfo.InvariantCulture));
			GaniField(view, "itemPosY").SetText(piece.YOffset.ToString(CultureInfo.InvariantCulture));
		}
		GaniDirtyNow();
	}

	/// <summary>Handles an arrow or W, A, S, D key press in the animation editor: it changes the direction or moves the selection, depending on the key swap setting; false when the key is not one of them.</summary>
	/// <param name="keyName">The name of the key as <see cref="KeyNames"/> and letter keys give it.</param>
	public bool GaniDirectionKey(string keyName)
	{
		var (animation, view, _) = ActiveGani();
		if (animation is null || view is null || PlayMode || animation.Movie || AnyModal())
			return false;
		var direction = keyName switch
		{
			KeyNames.UpArrow or "W" => 0,
			KeyNames.LeftArrow or "A" => 1,
			KeyNames.DownArrow or "S" => 2,
			KeyNames.RightArrow or "D" => 3,
			_ => -1,
		};
		if (direction < 0)
			return false;
		var arrow = keyName is KeyNames.UpArrow or KeyNames.LeftArrow or KeyNames.DownArrow or KeyNames.RightArrow;
		if ((SwapKeys && arrow) || (!SwapKeys && !arrow))
		{
			view.Dir = direction;
			return true;
		}
		MoveGaniSelection(animation, view, direction == 1 ? -1 : direction == 3 ? 1 : 0, direction == 0 ? -1 : direction == 2 ? 1 : 0);
		return true;
	}

	/// <summary>Handles a key press for the animation editor: its bound actions, then the direction and move keys; false when it is none of them.</summary>
	/// <param name="key">The key press.</param>
	private bool HandleGaniKey(KeyEventData key)
	{
		if (!key.Pressed || ActiveGani().Item1 is null)
			return false;
		if (!AnyModal())
		{
			var binding = KeybindString(key);
			foreach (var row in Keybinds)
			{
				if (!row.Section && row.Key == binding && DispatchGaniKeybind(row.Action))
					return true;
			}
			foreach (var row in Keybinds)
			{
				if (!row.Section && row.Default == binding && row.Key != binding)
					return true;
			}
		}
		return GaniDirectionKey(key.Name);
	}

	/// <summary>Reloads the animation of a document from its file.</summary>
	/// <param name="doc">The document.</param>
	private void ResetGani(Doc doc) => Fire(async () =>
	{
		var data = await Storage.ReadAsync(doc.GaniPath).ConfigureAwait(true);
		if (data is null)
			return;
		Animation fresh;
		try
		{
			fresh = Animation.Parse(data);
		}
		catch (FormatException)
		{
			return;
		}
		doc.Gani = fresh;
		doc.GaniDirty = false;
		if (doc.GaniView is { } view)
			view.Frame = 0;
		doc.Title = Alpaxis.Forge.Text.GoPath.Base(doc.GaniPath);
		_status = "Reloaded " + doc.Title;
	});
}
