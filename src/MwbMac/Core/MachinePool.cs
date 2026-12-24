namespace MwbMac.Core;

/// <summary>Machine name to id mapping learned from handshakes and heartbeats.</summary>
internal sealed class MachinePool
{
    private readonly object gate = new();
    private readonly List<(string Name, uint Id)> machines = [];

    public event Action? Changed;

    public IReadOnlyList<string> Names
    {
        get
        {
            lock (gate)
            {
                return machines.Select(m => m.Name).ToArray();
            }
        }
    }

    public void Learn(string name, uint id)
    {
        name = name.Trim();
        if (string.IsNullOrEmpty(name) || !MachineIds.IsReal(id))
        {
            return;
        }

        bool changed = false;
        lock (gate)
        {
            int i = machines.FindIndex(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (i < 0)
            {
                machines.Add((name, id));
                changed = true;
            }
            else if (machines[i].Id != id)
            {
                machines[i] = (machines[i].Name, id);
                changed = true;
            }
        }

        if (changed)
        {
            Log.Debug($"Machine pool: {name} = {id}");
            Changed?.Invoke();
        }
    }

    public uint IdFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return MachineIds.None;
        }

        lock (gate)
        {
            foreach ((string n, uint id) in machines)
            {
                if (n.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return id;
                }
            }
        }

        return MachineIds.None;
    }

    public string? NameFromId(uint id)
    {
        lock (gate)
        {
            foreach ((string n, uint i) in machines)
            {
                if (i == id)
                {
                    return n;
                }
            }
        }

        return null;
    }
}
