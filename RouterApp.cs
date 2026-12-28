using CushtyUI;
using CushtyUI.Hosting;
using System.Numerics;

internal sealed partial class RouterApp : App
{
    private readonly IRouterBackend _backend;
    private readonly TextEditor _labelEditor = new();
    private string[] _cachedInputs = [];
    private string[] _cachedOutputs = [];
    private string[,]? _routeLabels;
    private bool _editingInput;
    private int _editingPort = -1;
    private volatile string? _message;
    private Vector2 _matrixOffset;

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
        EnsureRouteLabels(state);
        using (Content("Videohub Router").Pad(20).Gap(12))
        {
            using (Row().Gap(12).ItemsCenter())
            {
                using (Column().Grow().Gap(3))
                {
                    Text("Videohub Router").Title().Bold();
                    if (_backend is VideohubClient client)
                    {
                        Text($"{state.Host}:{client.Port}").Small().Muted();
                    }
                    else
                    {
                        Text("Simulator").Small().Muted();
                    }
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
                _matrixOffset = Vector2.Zero;
                Text("Waiting for Videohub device status…").Muted();
            }
            else
            {
                Text($"{state.Model} · {state.NumInputs} inputs · {state.NumOutputs} outputs")
                    .Small().Muted();

                const int labelWidth = 180;
                const int headerHeight = 150;
                const int cellSize = 44;
                const int gap = 4;
                int matrixWidth = Math.Max(0, state.NumInputs * (cellSize + gap) - gap);
                using (Column().Grow().Gap(gap))
                {
                    using (Row().Height(headerHeight).Gap(gap).ItemsEnd())
                    {
                        Text("OUTPUT / INPUT").Width(labelWidth).Small().Bold();
                        using (Column().Grow().Height(headerHeight).Clip())
                        {
                            using (Row().Width(matrixWidth).Height(headerHeight).Gap(gap)
                                .Translate(-_matrixOffset.X, 0))
                            {
                                for (int input = 0; input < state.NumInputs; input++)
                                {
                                    int index = input;
                                    string inputLabel = string.IsNullOrEmpty(state.InputLabels[input])
                                        ? $"In {input + 1}"
                                        : state.InputLabels[input];
                                    using (Column(id: index).Width(cellSize).Height(headerHeight).KeepSize())
                                    {
                                        Button(inputLabel, EditInputLabelCommand(index), ButtonKind.Link,
                                            label: $"Rename input {inputLabel}", id: index)
                                            .Width(headerHeight).Height(cellSize).KeepSize()
                                            .TransformOrigin(0, 0).Rotate(-90).Translate(0, headerHeight)
                                            .TextAlign(TextAlign.Start).Ellipsis().Tooltip(inputLabel);
                                    }
                                }
                            }
                        }
                    }

                    using (Row().Grow().Gap(gap))
                    {
                        using (Column().Width(labelWidth).Clip())
                        {
                            using (Column().Gap(gap).Translate(0, -_matrixOffset.Y))
                            {
                                for (int output = 0; output < state.NumOutputs; output++)
                                {
                                    int outputIndex = output;
                                    string outputLabel = string.IsNullOrEmpty(state.OutputLabels[output])
                                        ? $"Out {output + 1}"
                                        : state.OutputLabels[output];
                                    using (Row(id: output).Width(labelWidth).Height(cellSize).Gap(gap).ItemsCenter())
                                    {
                                        Text($"{output + 1}").Small().Muted();
                                        Button(outputLabel,
                                            EditOutputLabelCommand(outputIndex), ButtonKind.Link,
                                            label: $"Rename output {outputLabel}", id: outputIndex).Grow();
                                        if (state.Mode == "simulator")
                                        {
                                            Button("×", DisconnectCommand(outputIndex), ButtonKind.Link,
                                                label: $"Disconnect {outputLabel}", id: "disconnect");
                                        }

                                        if (state.Locks[output] != "U")
                                        {
                                            Text(state.Locks[output] == "L" ? "LOCKED" : "LOCKED BY YOU")
                                                .Caption().TextColor(Colors.Warning);
                                        }
                                    }
                                }
                            }
                        }

                        using (Column(id: "matrix").Grow().ScrollBoth().Scrollbars().Gap(gap)
                            .OnScroll(MatrixScrolledCommand))
                        {
                            for (int output = 0; output < state.NumOutputs; output++)
                            {
                                int outputIndex = output;
                                string outputLabel = string.IsNullOrEmpty(state.OutputLabels[output])
                                    ? $"Out {output + 1}"
                                    : state.OutputLabels[output];
                                using (Row(id: output, role: Role.RadioGroup, label: $"Routes for {outputLabel}")
                                    .Width(matrixWidth).Height(cellSize).Gap(gap).ItemsCenter())
                                {
                                    for (int input = 0; input < state.NumInputs; input++)
                                    {
                                        int inputIndex = input;
                                        bool selected = state.Routes[output] == input;
                                        bool lockedByOther = state.Locks[output] == "L";
                                        Command routeCommand = lockedByOther
                                            ? LockedRouteCommand
                                            : RouteCommand(outputIndex, inputIndex);
                                        Button(selected ? "●" : "·",
                                            routeCommand,
                                            selected ? ButtonKind.Primary : ButtonKind.Standard,
                                            label: _routeLabels![output, input],
                                            id: inputIndex)
                                            .Size(cellSize).KeepSize().Role(Role.RadioButton, selected);
                                    }
                                }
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
    private void MatrixScrolled() => _matrixOffset = ScrollOffsetOf("matrix");

    [Command]
    private async void Route(int output, int input)
    {
        await RunBackendCommand(() => _backend.RouteAsync(output, input));
    }

    [Command]
    private async void Disconnect(int output)
    {
        await RunBackendCommand(() => _backend.RouteAsync(output, null));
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
    private async void Ping() => await RunBackendCommand(() => _backend.PingAsync());

    [Command]
    private void LockedRoute() => _message = "This output is locked by another client.";

    private void BeginLabelEdit(bool input, int index)
    {
        RouterSnapshot state = _backend.Snapshot;
        _editingInput = input;
        _editingPort = index;
        _labelEditor.Value = input ? state.InputLabels[index] : state.OutputLabels[index];
        _message = null;
    }

    private void EnsureRouteLabels(RouterSnapshot state)
    {
        if (_routeLabels is not null &&
            _cachedInputs.SequenceEqual(state.InputLabels) &&
            _cachedOutputs.SequenceEqual(state.OutputLabels))
        {
            return;
        }

        _cachedInputs = (string[])state.InputLabels.Clone();
        _cachedOutputs = (string[])state.OutputLabels.Clone();
        _routeLabels = new string[state.NumOutputs, state.NumInputs];
        for (int output = 0; output < state.NumOutputs; output++)
        {
            string outputLabel = string.IsNullOrEmpty(state.OutputLabels[output])
                ? $"Out {output + 1}"
                : state.OutputLabels[output];
            for (int input = 0; input < state.NumInputs; input++)
            {
                string inputLabel = string.IsNullOrEmpty(state.InputLabels[input])
                    ? $"In {input + 1}"
                    : state.InputLabels[input];
                _routeLabels[output, input] = string.Concat("Route ", inputLabel, " to ", outputLabel);
            }
        }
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
