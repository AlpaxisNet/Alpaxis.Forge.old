using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>The kinds of pointer event.</summary>
[Flags]
public enum PointerKinds
{
	/// <summary>None.</summary>
	None = 0,

	/// <summary>The pointer came over an area.</summary>
	Enter = 1,

	/// <summary>The pointer left an area.</summary>
	Leave = 2,

	/// <summary>A button went down.</summary>
	Press = 4,

	/// <summary>A button went up.</summary>
	Release = 8,

	/// <summary>The gesture was cancelled.</summary>
	Cancel = 16,

	/// <summary>The pointer moved with no button down.</summary>
	Move = 32,

	/// <summary>The pointer moved with a button down.</summary>
	Drag = 64,

	/// <summary>The wheel turned.</summary>
	Scroll = 128,

	/// <summary>Every kind.</summary>
	All = 255,
}

/// <summary>One pointer event in window coordinates.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="X">Horizontal position.</param>
/// <param name="Y">Vertical position.</param>
/// <param name="Buttons">The buttons that went down for a press, or are held otherwise.</param>
/// <param name="Modifiers">The modifier keys held.</param>
/// <param name="ScrollX">Horizontal wheel movement.</param>
/// <param name="ScrollY">Vertical wheel movement.</param>
public readonly record struct PointerEventData(PointerKinds Kind, double X, double Y, PointerButtons Buttons, KeyModifiers Modifiers, double ScrollX, double ScrollY);

/// <summary>An event as one area sees it: positions are in the area's own space.</summary>
/// <param name="Data">The event.</param>
/// <param name="X">Horizontal position in the area's space.</param>
/// <param name="Y">Vertical position in the area's space.</param>
public readonly record struct AreaEvent(PointerEventData Data, double X, double Y);

/// <summary>Sends pointer events to the areas that were drawn under the pointer in the previous frame.</summary>
public sealed class InputRouter
{
	private readonly List<PointerEventData> _raw = [];
	private List<Registration> _previous = [];
	private List<Registration> _current = [];
	private List<(RectI Rect, PointerCursor Cursor)> _cursorsPrevious = [];
	private List<(RectI Rect, PointerCursor Cursor)> _cursorsCurrent = [];
	private Registration? _grab;
	private Registration? _hover;
	private PointerButtons _held;
	private double _lastX = -1;
	private double _lastY = -1;

	/// <summary>The cursor of the area under the pointer.</summary>
	public PointerCursor Cursor { get; private set; }

	/// <summary>Whether a button went down since the previous frame.</summary>
	public bool PressedThisFrame { get; private set; }

	/// <summary>The latest pointer position in window coordinates.</summary>
	public (double X, double Y) Position => (_lastX, _lastY);

	/// <summary>Queues an event from the window.</summary>
	public void Post(PointerEventData data) => _raw.Add(data);

	/// <summary>Records an area drawn in this frame; later areas lie on top of earlier ones.</summary>
	internal void Register(PointerArea area, RectI hit, PointI origin, bool pass, PointerKinds kinds, PointerCursor cursor) => _current.Add(new Registration(area, hit, origin, pass, kinds, cursor));

	/// <summary>Asks for a pointer shape over a rectangle, overriding the shape of the area below it.</summary>
	internal void RegisterCursor(RectI hit, PointerCursor cursor) => _cursorsCurrent.Add((hit, cursor));

	/// <summary>Starts a frame: hands the queued events to the areas of the frame before and starts the registry of this one.</summary>
	public void BeginFrame()
	{
		_previous = _current;
		_current = [];
		_cursorsPrevious = _cursorsCurrent;
		_cursorsCurrent = [];
		PressedThisFrame = _raw.Exists(data => data.Kind == PointerKinds.Press);
		foreach (var data in _raw)
			Dispatch(data);
		_raw.Clear();
		Cursor = PointerCursor.Default;
		if (_lastX >= 0)
		{
			var top = HitTop(_lastX, _lastY, PointerKinds.Move);
			Cursor = top?.Cursor ?? PointerCursor.Default;
			for (var index = _cursorsPrevious.Count - 1; index >= 0; index--)
			{
				var (rect, cursor) = _cursorsPrevious[index];
				if (_lastX >= rect.Min.X && _lastY >= rect.Min.Y && _lastX < rect.Max.X && _lastY < rect.Max.Y)
				{
					Cursor = cursor;
					break;
				}
			}
		}
	}

	/// <summary>Whether any event is waiting for the next frame.</summary>
	public bool HasPending => _raw.Count > 0;

	private void Dispatch(PointerEventData data)
	{
		var kind = data.Kind;
		if (kind == PointerKinds.Move && _held != PointerButtons.None)
			kind = PointerKinds.Drag;
		data = data with { Kind = kind };
		if (kind != PointerKinds.Scroll)
		{
			_lastX = data.X;
			_lastY = data.Y;
		}
		if (kind == PointerKinds.Leave)
		{
			if (_hover is not null)
				Deliver(_hover, data with { Kind = PointerKinds.Leave });
			_hover = null;
			_lastX = -1;
			_lastY = -1;
			return;
		}
		if (kind == PointerKinds.Press)
		{
			_held |= data.Buttons;
			var target = HitTop(data.X, data.Y, PointerKinds.Press);
			_grab ??= target;
			if (target is not null)
				Deliver(target, data);
			return;
		}
		if (kind is PointerKinds.Release or PointerKinds.Cancel)
		{
			var target = _grab ?? HitTop(data.X, data.Y, kind);
			if (target is not null)
				Deliver(target, data);
			_held = PointerButtons.None;
			_grab = null;
			return;
		}
		if (kind == PointerKinds.Scroll)
		{
			foreach (var registration in HitStack(data.X, data.Y, PointerKinds.Scroll))
				Deliver(registration, data);
			return;
		}
		if (kind == PointerKinds.Drag && _grab is not null)
		{
			Deliver(_grab, data);
			return;
		}
		var over = HitTop(data.X, data.Y, PointerKinds.Move);
		if (!ReferenceEquals(over, _hover) && !(over is not null && _hover is not null && ReferenceEquals(over.Area, _hover.Area)))
		{
			if (_hover is not null)
				Deliver(_hover, data with { Kind = PointerKinds.Leave });
			if (over is not null)
				Deliver(over, data with { Kind = PointerKinds.Enter });
			_hover = over;
		}
		if (over is not null)
			Deliver(over, data);
	}

	private void Deliver(Registration registration, PointerEventData data)
	{
		if ((registration.Kinds & data.Kind) == 0)
			return;
		registration.Area.Post(new AreaEvent(data, data.X - registration.Origin.X, data.Y - registration.Origin.Y));
	}

	private Registration? HitTop(double x, double y, PointerKinds kind)
	{
		foreach (var registration in HitStack(x, y, kind))
			if ((registration.Kinds & kind) != 0)
				return registration;
		return null;
	}

	private IEnumerable<Registration> HitStack(double x, double y, PointerKinds kind)
	{
		for (var index = _previous.Count - 1; index >= 0; index--)
		{
			var registration = _previous[index];
			var hit = registration.Hit;
			if (x < hit.Min.X || y < hit.Min.Y || x >= hit.Max.X || y >= hit.Max.Y)
				continue;
			yield return registration;
			if (!registration.Pass && (registration.Kinds & kind) != 0)
				yield break;
		}
	}

	private sealed record Registration(PointerArea Area, RectI Hit, PointI Origin, bool Pass, PointerKinds Kinds, PointerCursor Cursor);
}
