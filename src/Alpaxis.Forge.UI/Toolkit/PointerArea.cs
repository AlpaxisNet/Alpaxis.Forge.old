using System;
using System.Collections.Generic;
using Alpaxis.Forge.Geometry;

namespace Alpaxis.Forge.UI.Toolkit;

/// <summary>What a pointer area saw during a frame.</summary>
public struct ClickInfo
{
	/// <summary>The primary button was released over the area after a press.</summary>
	public bool Clicked;

	/// <summary>The secondary button was pressed.</summary>
	public bool RightClick;

	/// <summary>The press was a second press in quick succession.</summary>
	public bool Double;

	/// <summary>The primary button is down.</summary>
	public bool Pressed;

	/// <summary>The primary button went up.</summary>
	public bool Released;

	/// <summary>The primary button went down.</summary>
	public bool Started;

	/// <summary>The pointer is over the area.</summary>
	public bool Hover;

	/// <summary>The pointer is moving with the primary button down.</summary>
	public bool Dragging;

	/// <summary>The pointer is moving with another button down.</summary>
	public bool Panning;

	/// <summary>A button other than the primary one went down.</summary>
	public bool PanStarted;

	/// <summary>A button other than the primary one went up.</summary>
	public bool PanReleased;

	/// <summary>How far the pointer moved since the last frame.</summary>
	public PointI DragDelta;

	/// <summary>How far the wheel turned.</summary>
	public PointI Scroll;

	/// <summary>The pointer position relative to the area's top left corner.</summary>
	public PointI Position;

	/// <summary>Control is held.</summary>
	public bool Ctrl;

	/// <summary>Shift is held.</summary>
	public bool Shift;

	/// <summary>Alt is held.</summary>
	public bool Alt;

	/// <summary>The buttons of the latest press.</summary>
	public PointerButtons Button;

	/// <summary>Where the latest press happened, relative to the area's top left corner.</summary>
	public PointI Origin;

	/// <summary>The wheel steps: positive down, negative up.</summary>
	public int ScrollSteps;

	/// <summary>Where the wheel turned, relative to the area's top left corner.</summary>
	public PointI ScrollAt;
}

/// <summary>A region of the window that sees the pointer: hover, clicks, drags and the wheel.</summary>
public sealed class PointerArea
{
	private readonly Queue<AreaEvent> _inbox = new();
	private bool _hover;
	private bool _pressed;
	private bool _clicked;
	private bool _rightClick;
	private bool _released;
	private bool _dragging;
	private bool _panPressed;
	private bool _panDragging;
	private bool _panReleased;
	private bool _panStarted;
	private bool _double;
	private bool _ctrl;
	private bool _shift;
	private bool _alt;
	private bool _started;
	private DateTime _lastClick;
	private PointI _lastClickPos;
	private PointI _scroll;
	private PointI _moved;
	private PointI _lastPos;
	private PointI _dragStart;
	private PointerButtons _button;
	private int _scrollSteps;
	private PointI _scrollAt;

	/// <summary>The latest pointer position seen by the area, in the space the area was drawn in.</summary>
	public PointI LastPos => _lastPos;

	/// <summary>Forgets the transient state, for when a widget disappears.</summary>
	public void Reset()
	{
		_inbox.Clear();
		_hover = _pressed = _clicked = _rightClick = _released = _dragging = _panPressed = _panDragging = _panReleased = _panStarted = _double = _ctrl = _shift = _alt = _started = false;
		_lastClick = default;
		_lastClickPos = _scroll = _moved = _lastPos = _dragStart = _scrollAt = default;
		_button = PointerButtons.None;
		_scrollSteps = 0;
	}

	internal void Post(AreaEvent data) => _inbox.Enqueue(data);

	/// <summary>Reads what the area saw since the last frame and registers it for the next; the cursor is the pointer shape while over it.</summary>
	public ClickInfo Update(Frame frame, RectI area, PointerCursor cursor = PointerCursor.Default)
	{
		frame.RegisterArea(this, area, false, PointerKinds.All, cursor);
		while (_inbox.Count > 0)
		{
			var received = _inbox.Dequeue();
			var data = received.Data;
			var position = new PointI((int)received.X, (int)received.Y);
			_ctrl = (data.Modifiers & KeyModifiers.Ctrl) != 0;
			_shift = (data.Modifiers & KeyModifiers.Shift) != 0;
			_alt = (data.Modifiers & KeyModifiers.Alt) != 0;
			switch (data.Kind)
			{
				case PointerKinds.Enter:
					_hover = true;
					_lastPos = position;
					break;
				case PointerKinds.Leave:
					_hover = false;
					break;
				case PointerKinds.Press:
					_lastPos = position;
					_button = data.Buttons;
					if (data.Buttons == PointerButtons.Primary)
					{
						_started = true;
						if (_lastClick != default && frame.Now - _lastClick < TimeSpan.FromMilliseconds(450))
						{
							var distance = _lastPos - _lastClickPos;
							if (distance.X * distance.X + distance.Y * distance.Y < 64)
								_double = true;
						}
						_lastClick = frame.Now;
						_lastClickPos = _lastPos;
						_pressed = true;
						_dragStart = _lastPos;
					}
					else if (data.Buttons is PointerButtons.Secondary or PointerButtons.Tertiary)
					{
						_panPressed = true;
						_panStarted = true;
						_lastPos = position;
						_dragStart = _lastPos;
						if (data.Buttons == PointerButtons.Secondary)
							_rightClick = true;
					}
					else if (_pressed && (data.Buttons & PointerButtons.Secondary) != 0)
					{
						_rightClick = true;
					}
					break;
				case PointerKinds.Release:
					if (_pressed)
					{
						_released = true;
						_clicked = true;
						_pressed = false;
						_dragging = false;
					}
					if (_panPressed)
					{
						_panReleased = true;
						_panPressed = false;
						_panDragging = false;
					}
					break;
				case PointerKinds.Cancel:
					_pressed = false;
					_dragging = false;
					_panPressed = false;
					_panDragging = false;
					break;
				case PointerKinds.Move:
					_lastPos = position;
					break;
				case PointerKinds.Drag:
					if (_pressed)
						_dragging = true;
					if (_panPressed)
						_panDragging = true;
					_moved = position - _lastPos;
					_lastPos = position;
					break;
				case PointerKinds.Scroll:
					_scroll += new PointI((int)data.ScrollX, (int)data.ScrollY);
					_scrollAt = position;
					if (data.ScrollY > 0)
						_scrollSteps++;
					else if (data.ScrollY < 0)
						_scrollSteps--;
					break;
			}
		}
		var info = new ClickInfo
		{
			Origin = _dragStart - area.Min,
			ScrollSteps = _scrollSteps,
			ScrollAt = _scrollAt - area.Min,
			Clicked = _clicked,
			RightClick = _rightClick,
			Double = _double,
			Pressed = _pressed,
			Released = _released,
			Started = _started,
			Hover = _hover,
			Dragging = _dragging,
			Panning = _panDragging,
			PanStarted = _panStarted,
			PanReleased = _panReleased,
			DragDelta = _moved,
			Scroll = _scroll,
			Position = _lastPos - area.Min,
			Ctrl = _ctrl,
			Shift = _shift,
			Alt = _alt,
			Button = _button,
		};
		_clicked = false;
		_rightClick = false;
		_released = false;
		_double = false;
		_started = false;
		_panStarted = false;
		_panReleased = false;
		_moved = default;
		_scroll = default;
		_scrollSteps = 0;
		return info;
	}

	/// <summary>Reports a pointer release over an area without needing a matching press, for the targets of drag and drop; the position is in window space.</summary>
	public (PointI Position, bool Released) UpdateRelease(Frame frame, RectI area)
	{
		frame.RegisterArea(this, area, false, PointerKinds.Enter | PointerKinds.Leave | PointerKinds.Move | PointerKinds.Release | PointerKinds.Drag | PointerKinds.Cancel, PointerCursor.Default);
		var position = new PointI(-1, -1);
		var released = false;
		while (_inbox.Count > 0)
		{
			var received = _inbox.Dequeue();
			position = new PointI((int)received.X, (int)received.Y) + area.Min;
			if (received.Data.Kind == PointerKinds.Release)
				released = true;
		}
		return (position, released);
	}

	/// <summary>Reports the wheel turned over an area, with its position in window space.</summary>
	public (int Total, PointI Position) UpdateScrollAt(Frame frame, RectI area)
	{
		frame.RegisterArea(this, area, false, PointerKinds.Scroll, PointerCursor.Default);
		var total = 0;
		var position = new PointI(-1, -1);
		while (_inbox.Count > 0)
		{
			var received = _inbox.Dequeue();
			total += (int)received.Data.ScrollY;
			position = new PointI((int)received.X, (int)received.Y) + area.Min;
		}
		return (total, position);
	}

	/// <summary>Reports the wheel turned over an area; drawn above rows it still scrolls them.</summary>
	public int UpdateScroll(Frame frame, RectI area) => UpdateScrollAt(frame, area).Total;

	/// <summary>Reports the wheel turned over an area without taking presses from what lies below.</summary>
	public PointI UpdateWheel(Frame frame, RectI area)
	{
		frame.RegisterArea(this, area, true, PointerKinds.Scroll, PointerCursor.Default);
		var scroll = default(PointI);
		while (_inbox.Count > 0)
		{
			var received = _inbox.Dequeue();
			scroll += new PointI((int)received.Data.ScrollX, (int)received.Data.ScrollY);
		}
		return scroll;
	}
}
