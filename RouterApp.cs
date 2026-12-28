using CushtyUI;
using CushtyUI.Hosting;

internal sealed partial class RouterApp : App
{
    private readonly IRouterBackend _backend;
    private readonly TextEditor _labelEditor = new();
    private bool _editingInput;
    private int _editingPort = -1;
    private string? _message;

    public RouterApp(IRouterBackend backend)
    {
        _backend = backend;
        _backend.Changed += Invalidate;
    }

    protected override void Started(UiContext ui)
    {
        if (_backend.Snapshot.Mode == "hardware")
        {
            _ = Task.Run(ConnectionLoopAsync);
        }
    }

    protected override void Render()
    {
        RouterSnapshot state = _backend.Snapshot;
        using (Content("Videohub Router").Pad(20).Gap(12))
        {
            using (Row().Gap(12).ItemsCenter())
            {
                using (Column().Grow().Gap(3))
                {
                    Text("Videohub Router").Title().Bold();
                    Text(state.Mode == "hardware" ? $"{state.Host}:{(_backend is VideohubClient ? 9990 : 9990)}" : "Simulator")
                        .Small().Muted();
                }

                Badge(state.Connected ? "CONNECTED" : "DISCONNECTED",
                    state.Connected ? NoticeKind.Success : NoticeKind.Warning);
                if (state.ProtocolVersion is not null)
                {
                    Text($"Protocol {state.ProtocolVersion}").Small().Muted();
                }

                Button("Ping", PingCommand);
            }

            if (!string.IsNullOrEmpty(_message))
            {
                Text(_message).Small().TextColor(Colors.Warning);
            }

            if (!state.DevicePresent)
            {
                Text("Waiting for Videohub device status…").Muted();
            }
            else
            {
                Text($"{state.Model} · {state.NumInputs} inputs · {state.NumOutputs} outputs")
                    .Small().Muted();

                using (Column().Grow().ScrollBoth().Gap(4))
                {
                    using (Row().Gap(4).ItemsCenter())
                    {
                        Text("OUTPUT / INPUT").Width(180).Small().Bold();
                        for (int input = 0; input < state.NumInputs; input++)
                        {
                            int index = input;
                            Button($"{input + 1}", EditInputLabelCommand(index), ButtonKind.Link,
                                label: $"Rename input {state.InputLabels[input]}").Width(44);
                        }
                    }

                    for (int output = 0; output < state.NumOutputs; output++)
                    {
                        int outputIndex = output;
                        using (Row(id: output).Gap(4).ItemsCenter())
                        {
                            using (Row().Width(180).Gap(4).ItemsCenter())
                            {
                                Button($"{output + 1}: {state.OutputLabels[output]}",
                                    EditOutputLabelCommand(outputIndex), ButtonKind.Link,
                                    label: $"Rename output {state.OutputLabels[output]}").Grow();
                                Button(state.Locks[output], ToggleLockCommand(outputIndex),
                                    state.Locks[output] == "L" ? ButtonKind.Destructive : ButtonKind.Standard,
                                    label: state.Locks[output] switch
                                    {
                                        "L" => $"Force unlock output {state.OutputLabels[output]}",
                                        "O" => $"Unlock output {state.OutputLabels[output]}",
                                        _ => $"Lock output {state.OutputLabels[output]}",
                                    }).Width(40);
                            }

                            for (int input = 0; input < state.NumInputs; input++)
                            {
                                int inputIndex = input;
                                bool selected = state.Routes[output] == input;
                                bool lockedByOther = state.Locks[output] == "L";
                                Button(selected ? "●" : "·",
                                    lockedByOther ? null : RouteCommand(outputIndex, inputIndex),
                                    selected ? ButtonKind.Primary : ButtonKind.Standard,
                                    label: $"Route {state.InputLabels[input]} to {state.OutputLabels[output]}")
                                    .Width(44);
                            }
                        }
                    }
                }
            }

            if (_editingPort >= 0)
            {
                using (Dialog().Width(420).Pad(20).Gap(12).OnDismiss(CancelLabelCommand))
                {
                    DialogTitle($"Rename {(_editingInput ? "input" : "output")} {_editingPort + 1}");
                    using (Field("Port label"))
                    {
                        TextField(_labelEditor, "Enter a label").FillWidth();
                    }

                    using (Row().Gap(8).Justify(Justify.End))
                    {
                        Button("Cancel", CancelLabelCommand);
                        Button("Save", SaveLabelCommand, ButtonKind.Primary).Default();
                    }
                }
            }
        }
    }

    [Command]
    private async void Route(int output, int input)
    {
        await RunBackendCommand(() => _backend.RouteAsync(output, input));
    }

    [Command]
    private void EditInputLabel(int index) => BeginLabelEdit(true, index);

    [Command]
    private void EditOutputLabel(int index) => BeginLabelEdit(false, index);

    [Command]
    private async void SaveLabel()
    {
        try
        {
            await _backend.SetLabelAsync(_editingInput, _editingPort, _labelEditor.Value.Trim());
            _message = "Label updated.";
            _editingPort = -1;
        }
        catch (Exception exception)
        {
            _message = exception.Message;
        }
    }

    [Command]
    private void CancelLabel() => _editingPort = -1;

    [Command]
    private async void ToggleLock(int output)
    {
        RouterSnapshot state = _backend.Snapshot;
        string next = state.Locks[output] switch
        {
            "O" => "U",
            "L" => "F",
            _ => "O",
        };
        await RunBackendCommand(() => _backend.SetLockAsync(output, next));
    }

    [Command]
    private async void Ping() => await RunBackendCommand(_backend.PingAsync);

    [Command]
    private void ClearMessage() => _message = null;

    private void BeginLabelEdit(bool input, int index)
    {
        RouterSnapshot state = _backend.Snapshot;
        _editingInput = input;
        _editingPort = index;
        _labelEditor.Value = input ? state.InputLabels[index] : state.OutputLabels[index];
        _message = null;
    }

    private async Task RunBackendCommand(Func<Task> action)
    {
        try
        {
            await action();
            _message = null;
        }
        catch (Exception exception)
        {
            _message = exception.Message;
        }
    }

    private async Task ConnectionLoopAsync()
    {
        while (true)
        {
            try
            {
                await _backend.ConnectAsync();
                while (_backend.Snapshot.Connected)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1));
                }
            }
            catch (Exception exception)
            {
                _message = exception.Message;
                Invalidate();
            }

            await Task.Delay(TimeSpan.FromSeconds(5));
        }
    }
}
