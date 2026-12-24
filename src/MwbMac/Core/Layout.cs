namespace MwbMac.Core;

internal enum Direction
{
    Left,
    Right,
    Up,
    Down,
}

/// <summary>
/// The machine matrix: four slots, laid out either as one row (0 1 2 3) or as two rows
/// (0 1 / 2 3). Neighbour rules follow MachineStuff.MoveLeft/Right/Up/Down in PowerToys.
/// </summary>
internal sealed class Layout
{
    public const int Slots = Config.MaxMachines;

    private readonly object gate = new();
    private string[] slots = new string[Slots];

    public Layout(string[]? machines, bool oneRow, bool circle)
    {
        Set(machines ?? [], oneRow, circle);
    }

    public bool OneRow { get; private set; }

    public bool Circle { get; private set; }

    public string[] Machines
    {
        get
        {
            lock (gate)
            {
                return (string[])slots.Clone();
            }
        }
    }

    public bool IsEmpty => Machines.All(string.IsNullOrWhiteSpace);

    public void Set(string[] machines, bool oneRow, bool circle)
    {
        var copy = new string[Slots];
        for (int i = 0; i < Slots; i++)
        {
            copy[i] = i < machines.Length ? machines[i]?.Trim() ?? string.Empty : string.Empty;
        }

        lock (gate)
        {
            slots = copy;
            OneRow = oneRow;
            Circle = circle;
        }
    }

    public void SetSlot(int index, string name)
    {
        lock (gate)
        {
            slots[index] = name.Trim();
        }
    }

    public bool Contains(string name) =>
        Machines.Any(m => !string.IsNullOrWhiteSpace(m) && m.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Puts <paramref name="name"/> into the first empty slot if it is not in the layout yet.</summary>
    public bool EnsureContains(string name)
    {
        lock (gate)
        {
            if (slots.Any(m => m.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            int empty = Array.FindIndex(slots, string.IsNullOrWhiteSpace);
            if (empty < 0)
            {
                return false;
            }

            slots[empty] = name;
            return true;
        }
    }

    /// <summary>
    /// The machine next to <paramref name="current"/> in <paramref name="direction"/>, or null.
    /// <paramref name="isUsable"/> filters machines that are unknown or (in one-row mode) not connected.
    /// </summary>
    public string? Neighbour(string current, Direction direction, Func<string, bool> isUsable)
    {
        string[] mc = Machines;
        bool Is(int i) => mc[i].Equals(current, StringComparison.OrdinalIgnoreCase);
        bool Ok(int i) => mc[i].Length > 0 && isUsable(mc[i]);

        if (OneRow)
        {
            if (direction is Direction.Up or Direction.Down)
            {
                return null;
            }

            // In one-row mode machines that are not connected are skipped over.
            if (direction == Direction.Right)
            {
                int i = Array.FindIndex(mc, m => m.Equals(current, StringComparison.OrdinalIgnoreCase));
                if (i < 0)
                {
                    return null;
                }

                for (int j = i + 1; j < Slots; j++)
                {
                    if (Ok(j))
                    {
                        return mc[j];
                    }
                }

                if (Circle)
                {
                    for (int j = 0; j < i; j++)
                    {
                        if (Ok(j))
                        {
                            return mc[j];
                        }
                    }
                }
            }
            else
            {
                int i = Array.FindLastIndex(mc, m => m.Equals(current, StringComparison.OrdinalIgnoreCase));
                if (i < 0)
                {
                    return null;
                }

                for (int j = i - 1; j >= 0; j--)
                {
                    if (Ok(j))
                    {
                        return mc[j];
                    }
                }

                if (Circle)
                {
                    for (int j = Slots - 1; j > i; j--)
                    {
                        if (Ok(j))
                        {
                            return mc[j];
                        }
                    }
                }
            }

            return null;
        }

        // Two rows: 0 1 / 2 3
        (int From, int To, bool Wrap)[] moves = direction switch
        {
            Direction.Right => [(0, 1, false), (2, 3, false), (1, 0, true), (3, 2, true)],
            Direction.Left => [(1, 0, false), (3, 2, false), (0, 1, true), (2, 3, true)],
            Direction.Up => [(2, 0, false), (3, 1, false), (0, 2, true), (1, 3, true)],
            _ => [(0, 2, false), (1, 3, false), (2, 0, true), (3, 1, true)],
        };

        foreach ((int from, int to, bool wrap) in moves)
        {
            if ((!wrap || Circle) && Is(from) && mc[to].Length > 0)
            {
                return Ok(to) ? mc[to] : null;
            }
        }

        return null;
    }

    public override string ToString()
    {
        string[] mc = Machines.Select(m => m.Length == 0 ? "-" : m).ToArray();
        string grid = OneRow ? string.Join(" | ", mc) : $"{mc[0]} | {mc[1]} / {mc[2]} | {mc[3]}";
        return Circle ? grid + " (wrap around)" : grid;
    }
}
