internal interface IRouterBackend : IAsyncDisposable
{
    event Action? Changed;
    RouterSnapshot Snapshot { get; }
    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task RouteAsync(int output, int? videoInput, CancellationToken cancellationToken = default);
    Task SetLabelAsync(bool input, int index, string label, CancellationToken cancellationToken = default);
    Task SetLockAsync(int index, string value, CancellationToken cancellationToken = default);
    Task PingAsync(CancellationToken cancellationToken = default);
}

internal sealed class SimulatorRouter : IRouterBackend
{
    private readonly RouterState _state = new();

    public SimulatorRouter(int size)
    {
        if (size < 1 || size > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Simulator size must be between 1 and 64.");
        }

        _state.Apply(new ProtocolBlock("VIDEOHUB DEVICE",
        [
            "Device present: true",
            "Model name: Simulated Videohub",
            $"Video inputs: {size}",
            $"Video outputs: {size}",
        ]));
        _state.Apply(new ProtocolBlock("PROTOCOL PREAMBLE", ["Version: 2.3"]));
        _state.Apply(new ProtocolBlock("INPUT LABELS",
            Enumerable.Range(0, size).Select(i => $"{i} Input {i + 1}").ToArray()));
        _state.Apply(new ProtocolBlock("OUTPUT LABELS",
            Enumerable.Range(0, size).Select(i => $"{i} Output {i + 1}").ToArray()));
        _state.SetConnected(true);
    }

    public event Action? Changed;
    public RouterSnapshot Snapshot => _state.Snapshot("simulator", null);

    public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task RouteAsync(int output, int? videoInput, CancellationToken cancellationToken = default)
    {
        _state.ValidateOutput(output);
        if (videoInput is int input)
        {
            _state.ValidateInput(input);
        }

        _state.SetRoute(output, videoInput);
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task SetLabelAsync(bool input, int index, string label, CancellationToken cancellationToken = default)
    {
        _state.ValidateLabel(input, index);
        ValidateLabelText(label);
        _state.SetLabel(input, index, label);
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task SetLockAsync(int index, string value, CancellationToken cancellationToken = default)
    {
        _state.ValidateLock(index);
        ValidateLockValue(value);
        _state.SetLock(index, value);
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task PingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync()
    {
        _state.SetConnected(false);
        return ValueTask.CompletedTask;
    }

    internal static void ValidateLabelText(string label)
    {
        if (string.IsNullOrWhiteSpace(label) || label.Length > 64 ||
            label.Contains('\n') || label.Contains('\r'))
        {
            throw new ArgumentException("Labels must contain 1–64 characters and no newlines.");
        }
    }

    internal static void ValidateLockValue(string value)
    {
        if (value is not ("O" or "U" or "F"))
        {
            throw new ArgumentException("Lock must be O (lock), U (unlock), or F (force unlock).");
        }
    }
}
