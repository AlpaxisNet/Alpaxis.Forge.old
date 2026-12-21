using System;
using System.Collections.Generic;

namespace Alpaxis.Forge.Engine.Level;

/// <summary>An editor Control-NPC: the chosen script runs in the editor, reading the mouse and laying tiles (original 0x5217B8).</summary>
public sealed class EditorControl
{
    private readonly OnlineWorld _world = new();
    private readonly NwLevel _level;
    private readonly Queue<Action> _events = new();

    public EditorControl(NwLevel level, string script)
    {
        _level = level;
        NwLevel own = new();
        level.Tiles.CopyTo(own.Tiles, 0);
        own.Npcs.Add(new NwNpc("-", 0, 0, script));
        _world.Enter(own);
    }

    /// <summary>One tick with the mouse at the level place and the buttons held; gives the cells the script changed and their new tiles.</summary>
    public List<(int Cell, ushort Tile)> Step(double x, double y, int buttons)
    {
        (_world.Pointer, _world.View) = ((x, y), (0, 0, 0, 0, buttons));
        _level.Tiles.CopyTo(_world.Tiles, 0);
        while (_events.TryDequeue(out Action? raise)) raise();
        _world.StepScripts();
        List<(int, ushort)> changed = new();
        for (int cell = 0; cell < _level.Tiles.Length; cell++)
            if (_world.Tiles[cell] != _level.Tiles[cell]) changed.Add((cell, _world.Tiles[cell]));
        return changed;
    }

    /// <summary>The mouse buttons, wheel and typed keys the control script hears (original 0x51A60F, 0x5219D3, 0x521D38).</summary>
    public void Pressed(string button) => _events.Enqueue(() => _world.MousePressed(button));

    public void Wheeled(int notch) => _events.Enqueue(() => _world.Wheeled(notch));

    public void Typed(int code, char character) => _events.Enqueue(() => _world.KeyTyped(code, character));

    /// <summary>The script hears "endedit" on being left.</summary>
    public void Leave()
    {
        foreach (OnlineNpc npc in _world.Npcs.Values) npc.Host.Raise("endedit");
    }
}
