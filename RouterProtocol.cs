using System.Text;

internal sealed record ProtocolBlock(string? Header, IReadOnlyList<string> Lines)
{
    public string? Signal => Header is null && Lines.Count > 0 ? Lines[0].Trim() : null;
}

internal sealed class BlockParser
{
    private readonly StringBuilder _buffer = new();
    private readonly List<string> _lines = [];

    public IReadOnlyList<ProtocolBlock> Feed(string text)
    {
        _buffer.Append(text);
        List<ProtocolBlock> blocks = [];
        while (true)
        {
            string pending = _buffer.ToString();
            int newline = pending.IndexOf('\n');
            if (newline < 0)
            {
                break;
            }

            string line = pending[..newline].TrimEnd('\r');
            _buffer.Remove(0, newline + 1);
            if (line.Length == 0)
            {
                if (_lines.Count > 0)
                {
                    blocks.Add(MakeBlock(_lines));
                    _lines.Clear();
                }
            }
            else
            {
                _lines.Add(line);
            }
        }

        return blocks;
    }

    public static byte[] Encode(string header, IEnumerable<string> lines)
    {
        StringBuilder message = new();
        message.Append(header).Append(":\n");
        foreach (string line in lines)
        {
            if (line.Contains('\n') || line.Contains('\r'))
            {
                throw new ArgumentException("Protocol block lines cannot contain newlines.", nameof(lines));
            }

            message.Append(line).Append('\n');
        }

        message.Append('\n');
        return Encoding.UTF8.GetBytes(message.ToString());
    }

    private static ProtocolBlock MakeBlock(IReadOnlyList<string> lines)
    {
        string head = lines[0];
        if (head.EndsWith(':'))
        {
            string title = head[..^1].Trim();
            if (title.Length > 0 && title.All(character => !char.IsLetter(character) || char.IsUpper(character)))
            {
                return new ProtocolBlock(title, lines.Skip(1).ToArray());
            }
        }

        return new ProtocolBlock(null, lines.ToArray());
    }
}

internal sealed class RouterState
{
    private readonly object _gate = new();
    private string? _protocolVersion;
    private bool _connected;
    private bool _devicePresent;
    private string _model = "";
    private int _numInputs;
    private int _numOutputs;
    private string[] _inputLabels = [];
    private string[] _outputLabels = [];
    private int?[] _routes = [];
    private string[] _locks = [];

    public RouterSnapshot Snapshot(string mode, string? host)
    {
        lock (_gate)
        {
            return new RouterSnapshot(
                mode, host, _connected, _protocolVersion, _devicePresent, _model,
                _numInputs, _numOutputs, (string[])_inputLabels.Clone(),
                (string[])_outputLabels.Clone(), (int?[])_routes.Clone(), (string[])_locks.Clone());
        }
    }

    public void SetConnected(bool connected)
    {
        lock (_gate)
        {
            _connected = connected;
        }
    }

    public void Apply(ProtocolBlock block)
    {
        lock (_gate)
        {
            switch (block.Header)
            {
                case "PROTOCOL PREAMBLE":
                    foreach (string line in block.Lines)
                    {
                        if (line.StartsWith("Version:", StringComparison.Ordinal))
                        {
                            _protocolVersion = line.Split(':', 2)[1].Trim();
                        }
                    }
                    break;
                case "VIDEOHUB DEVICE":
                    ApplyDevice(block.Lines);
                    break;
                case "INPUT LABELS":
                    ApplyLabels(block.Lines, _inputLabels);
                    break;
                case "OUTPUT LABELS":
                    ApplyLabels(block.Lines, _outputLabels);
                    break;
                case "VIDEO OUTPUT ROUTING":
                    ApplyRoutes(block.Lines);
                    break;
                case "VIDEO OUTPUT LOCKS":
                    ApplyLocks(block.Lines);
                    break;
            }
        }
    }

    public void SetRoute(int output, int? videoInput)
    {
        lock (_gate)
        {
            _routes[output] = videoInput;
        }
    }

    public void SetLabel(bool input, int index, string label)
    {
        lock (_gate)
        {
            (input ? _inputLabels : _outputLabels)[index] = label;
        }
    }

    public void SetLock(int index, string value)
    {
        lock (_gate)
        {
            _locks[index] = value == "F" ? "U" : value;
        }
    }

    public void ValidateOutput(int index)
    {
        lock (_gate)
        {
            if (index < 0 || index >= _numOutputs)
            {
                throw new InvalidOperationException($"Output index {index} is out of range.");
            }
        }
    }

    public void ValidateInput(int index)
    {
        lock (_gate)
        {
            if (index < 0 || index >= _numInputs)
            {
                throw new InvalidOperationException($"Input index {index} is out of range.");
            }
        }
    }

    public void ValidateLabel(bool input, int index)
    {
        lock (_gate)
        {
            int count = input ? _numInputs : _numOutputs;
            if (index < 0 || index >= count)
            {
                throw new InvalidOperationException($"Port index {index} is out of range.");
            }
        }
    }

    public void ValidateLock(int index) => ValidateOutput(index);

    private void ApplyDevice(IEnumerable<string> lines)
    {
        Dictionary<string, string> values = [];
        foreach (string line in lines)
        {
            string[] parts = line.Split(':', 2);
            if (parts.Length == 2)
            {
                values[parts[0].Trim()] = parts[1].Trim();
            }
        }

        _devicePresent = values.GetValueOrDefault("Device present") == "true";
        _model = values.GetValueOrDefault("Model name", "");
        _numInputs = ParseCount(values.GetValueOrDefault("Video inputs"));
        _numOutputs = ParseCount(values.GetValueOrDefault("Video outputs"));
        _inputLabels = Resize(_inputLabels, _numInputs, "");
        _outputLabels = Resize(_outputLabels, _numOutputs, "");
        _routes = Resize(_routes, _numOutputs, null);
        _locks = Resize(_locks, _numOutputs, "U");
    }

    private static void ApplyLabels(IEnumerable<string> lines, string[] labels)
    {
        foreach (string line in lines)
        {
            int space = line.IndexOf(' ');
            if (space <= 0 || !int.TryParse(line[..space], out int index) ||
                index < 0 || index >= labels.Length)
            {
                continue;
            }

            labels[index] = line[(space + 1)..];
        }
    }

    private void ApplyRoutes(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out int output) &&
                int.TryParse(parts[1], out int videoInput) && output >= 0 && output < _routes.Length)
            {
                _routes[output] = videoInput < 0 ? null : videoInput;
            }
        }
    }

    private void ApplyLocks(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out int output) &&
                output >= 0 && output < _locks.Length && parts[1] is "O" or "L" or "U")
            {
                _locks[output] = parts[1];
            }
        }
    }

    private static int ParseCount(string? value) => int.TryParse(value, out int count) ? Math.Max(0, count) : 0;

    private static T[] Resize<T>(T[] current, int count, T fill)
    {
        Array.Resize(ref current, count);
        for (int i = 0; i < current.Length; i++)
        {
            if (current[i] is null)
            {
                current[i] = fill;
            }
        }

        return current;
    }
}

internal sealed record RouterSnapshot(
    string Mode,
    string? Host,
    bool Connected,
    string? ProtocolVersion,
    bool DevicePresent,
    string Model,
    int NumInputs,
    int NumOutputs,
    string[] InputLabels,
    string[] OutputLabels,
    int?[] Routes,
    string[] Locks);
