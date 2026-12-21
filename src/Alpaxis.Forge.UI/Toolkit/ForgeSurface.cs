using System;
using System.Collections.Generic;
using Avalonia.Platform.Storage;
using Alpaxis.Forge.Geometry;
using Alpaxis.Forge.Theme;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The control that runs an immediate-mode screen: every frame it reads the queued input and draws.</summary>
public class ForgeSurface : Control
{
	private readonly InputRouter _router = new();
	private readonly KeyInput _keys = new();
	private readonly PaintCache _cache = new();
	private bool _redrawQueued;
	private bool _animationQueued;
	private DateTime _frameStarted;
	private static readonly TimeSpan AnimationPace = TimeSpan.FromSeconds(1.0 / 60);

	/// <summary>Raised with the local paths of files dropped on the surface.</summary>
	public event Action<IReadOnlyList<string>>? FilesDropped;

	/// <summary>The latest press of a pointer button, for moving the window.</summary>
	public PointerPressedEventArgs? LastPointerPressed { get; private set; }

	/// <summary>The screen drawn each frame.</summary>
	public IForgeScreen? Screen { get; set; }

	/// <summary>The palette in force.</summary>
	public Palette Palette { get; set; } = Palette.Default;

	/// <summary>The sizes of the chrome.</summary>
	public Metrics Metrics { get; set; } = Metrics.Default;

	/// <summary>The translation of stock colours to the colour scheme.</summary>
	public ColorRemap Remap { get; set; } = ColorRemap.None;

	/// <summary>The context of the latest frame, for automation.</summary>
	public UiContext? LastContext { get; private set; }

	/// <summary>Asks for a frame.</summary>
	public void RequestFrame()
	{
		if (_redrawQueued)
			return;
		_redrawQueued = true;
		Dispatcher.UIThread.Post(() =>
		{
			_redrawQueued = false;
			InvalidateVisual();
		}, DispatcherPriority.Render);
	}

	/// <summary>Asks for the next frame of an animation, no sooner than the animation pace after the last frame began.</summary>
	private void RequestAnimationFrame()
	{
		var wait = _frameStarted + AnimationPace - DateTime.UtcNow;
		if (wait <= TimeSpan.Zero)
		{
			RequestFrame();
			return;
		}
		if (_animationQueued)
			return;
		_animationQueued = true;
		DispatcherTimer.RunOnce(() =>
		{
			_animationQueued = false;
			RequestFrame();
		}, wait, DispatcherPriority.Render);
	}

	/// <inheritdoc/>
	public override void Render(DrawingContext context)
	{
		base.Render(context);
		_frameStarted = DateTime.UtcNow;
		var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
		var window = RectI.From(0, 0, (int)Math.Ceiling(Bounds.Width * scale), (int)Math.Ceiling(Bounds.Height * scale));
		using (context.PushClip(new Rect(Bounds.Size)))
		using (context.PushTransform(Matrix.CreateScale(1 / scale, 1 / scale)))
		{
			_router.BeginFrame();
			_keys.BeginFrame();
			var painter = new AvaloniaPainter(context, _cache);
			var frame = new Frame(painter, _router, _keys, DateTime.UtcNow, scale, window);
			if (Screen is IThemedScreen themed)
				(Palette, Metrics, Remap) = (themed.Theme, themed.Metrics, themed.Remap);
			var ui = new UiContext(frame, Palette, Metrics, Remap);
			Screen?.Draw(ui);
			LastContext = ui;
			Cursor = new Cursor(Map(_router.Cursor));
			_cache.EndFrame();
			if (_keys.ClipboardOut is { } outgoing)
				{
				var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
				if (clipboard is not null)
					_ = Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, outgoing);
			}
			if (_router.HasPending || _keys.HasPending)
				RequestFrame();
			else if (frame.InvalidateRequested)
				RequestAnimationFrame();
		}
	}

	/// <summary>Makes the control take the keyboard.</summary>
	public ForgeSurface()
	{
		Focusable = true;
		DragDrop.SetAllowDrop(this, true);
		AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = DragDropEffects.Copy);
		AddHandler(DragDrop.DropEvent, (_, e) =>
		{
			var paths = new List<string>();
			foreach (var item in e.DataTransfer.TryGetFiles() ?? [])
			{
				if (item.TryGetLocalPath() is { } path)
					paths.Add(path);
			}
			if (paths.Count > 0)
				FilesDropped?.Invoke(paths);
		});
	}

	/// <inheritdoc/>
	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		var modifiers = Convert(e.KeyModifiers);
		if ((modifiers & KeyModifiers.Ctrl) != 0 && e.Key == Key.V)
		{
			_keys.PostKey(new KeyEventData("V", true, modifiers));
			_ = PasteAsync();
			RequestFrame();
			e.Handled = true;
			return;
		}
		if (KeyMap.Name(e.Key) is { } name)
		{
			_keys.PostKey(new KeyEventData(name, true, modifiers));
			RequestFrame();
			e.Handled = (modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) != 0 || !(name.Length == 1 || name == KeyNames.Space);
		}
	}

	/// <inheritdoc/>
	protected override void OnKeyUp(KeyEventArgs e)
	{
		base.OnKeyUp(e);
		if (KeyMap.Name(e.Key) is { } name)
		{
			_keys.PostKey(new KeyEventData(name, false, Convert(e.KeyModifiers)));
			RequestFrame();
		}
	}

	/// <inheritdoc/>
	protected override void OnTextInput(TextInputEventArgs e)
	{
		base.OnTextInput(e);
		if (!string.IsNullOrEmpty(e.Text))
		{
			_keys.PostText(e.Text);
			RequestFrame();
			e.Handled = true;
		}
	}

	private static KeyModifiers Convert(Avalonia.Input.KeyModifiers modifiers)
	{
		var result = KeyModifiers.None;
		if ((modifiers & (Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Meta)) != 0)
			result |= KeyModifiers.Ctrl;
		if ((modifiers & Avalonia.Input.KeyModifiers.Shift) != 0)
			result |= KeyModifiers.Shift;
		if ((modifiers & Avalonia.Input.KeyModifiers.Alt) != 0)
			result |= KeyModifiers.Alt;
		return result;
	}

	private async System.Threading.Tasks.Task PasteAsync()
	{
		var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
		if (clipboard is null)
			return;
		var text = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(clipboard).ConfigureAwait(true);
		if (!string.IsNullOrEmpty(text))
		{
			_keys.PostPaste(text);
			RequestFrame();
		}
	}

	/// <inheritdoc/>
	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		Post(PointerKinds.Move, e, PointerButtons.None, 0, 0);
	}

	/// <inheritdoc/>
	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		var update = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
		var button = update switch
		{
			PointerUpdateKind.RightButtonPressed => PointerButtons.Secondary,
			PointerUpdateKind.MiddleButtonPressed => PointerButtons.Tertiary,
			_ => PointerButtons.Primary,
		};
		LastPointerPressed = e;
		e.Pointer.Capture(this);
		Focus();
		Post(PointerKinds.Press, e, button, 0, 0);
	}

	/// <inheritdoc/>
	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		e.Pointer.Capture(null);
		Post(PointerKinds.Release, e, PointerButtons.None, 0, 0);
	}

	/// <inheritdoc/>
	protected override void OnPointerExited(PointerEventArgs e)
	{
		base.OnPointerExited(e);
		Post(PointerKinds.Leave, e, PointerButtons.None, 0, 0);
	}

	/// <inheritdoc/>
	protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
	{
		base.OnPointerWheelChanged(e);
		Post(PointerKinds.Scroll, e, PointerButtons.None, -e.Delta.X * 100, -e.Delta.Y * 100);
	}

	private static StandardCursorType Map(PointerCursor cursor) => cursor switch
	{
		PointerCursor.Pointer => StandardCursorType.Hand,
		PointerCursor.Text => StandardCursorType.Ibeam,
		PointerCursor.ColResize => StandardCursorType.SizeWestEast,
		PointerCursor.RowResize => StandardCursorType.SizeNorthSouth,
		PointerCursor.Crosshair => StandardCursorType.Cross,
		PointerCursor.Move => StandardCursorType.SizeAll,
		PointerCursor.Grab or PointerCursor.Grabbing => StandardCursorType.Hand,
		PointerCursor.ResizeNwse => StandardCursorType.TopLeftCorner,
		PointerCursor.ResizeNesw => StandardCursorType.TopRightCorner,
		_ => StandardCursorType.Arrow,
	};

	private void Post(PointerKinds kind, PointerEventArgs e, PointerButtons pressed, double scrollX, double scrollY)
	{
		var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
		var point = e.GetPosition(this);
		var modifiers = KeyModifiers.None;
		if ((e.KeyModifiers & (Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Meta)) != 0)
			modifiers |= KeyModifiers.Ctrl;
		if ((e.KeyModifiers & Avalonia.Input.KeyModifiers.Shift) != 0)
			modifiers |= KeyModifiers.Shift;
		if ((e.KeyModifiers & Avalonia.Input.KeyModifiers.Alt) != 0)
			modifiers |= KeyModifiers.Alt;
		var held = pressed;
		if (held == PointerButtons.None)
		{
			var properties = e.GetCurrentPoint(this).Properties;
			if (properties.IsLeftButtonPressed)
				held |= PointerButtons.Primary;
			if (properties.IsRightButtonPressed)
				held |= PointerButtons.Secondary;
			if (properties.IsMiddleButtonPressed)
				held |= PointerButtons.Tertiary;
		}
		_router.Post(new PointerEventData(kind, point.X * scale, point.Y * scale, held, modifiers, scrollX, scrollY));
		RequestFrame();
	}
}
