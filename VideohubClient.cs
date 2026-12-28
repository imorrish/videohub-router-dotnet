using System.Net.Sockets;
using System.Text;

internal sealed class VideohubClient(string host, int port = 9990) : IRouterBackend
{
    private readonly RouterState _state = new();
    private readonly SemaphoreSlim _commands = new(1, 1);
    private readonly object _connectionGate = new();
    private TcpClient? _client;
    private NetworkStream? _stream;
    private TaskCompletionSource<bool>? _pendingAck;
    private CancellationTokenSource? _readCancellation;

    public event Action? Changed;
    public RouterSnapshot Snapshot => _state.Snapshot("hardware", host);

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        lock (_connectionGate)
        {
            if (_client?.Connected == true)
            {
                return;
            }
        }

        TcpClient client = new();
        try
        {
            await client.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            client.Dispose();
            throw;
        }

        lock (_connectionGate)
        {
            _client = client;
            _stream = client.GetStream();
            _readCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _state.SetConnected(true);
        }

        Changed?.Invoke();
        _ = ReadLoopAsync(client, _readCancellation.Token);
    }

    public async Task RouteAsync(int output, int? videoInput, CancellationToken cancellationToken = default)
    {
        _state.ValidateOutput(output);
        if (videoInput is null)
        {
            throw new InvalidOperationException("Disconnecting an output is not defined by the Videohub protocol.");
        }

        _state.ValidateInput(videoInput.Value);
        await CommandAsync("VIDEO OUTPUT ROUTING", [$"{output} {videoInput.Value}"], cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task SetLabelAsync(bool input, int index, string label, CancellationToken cancellationToken = default)
    {
        _state.ValidateLabel(input, index);
        SimulatorRouter.ValidateLabelText(label);
        string header = input ? "INPUT LABELS" : "OUTPUT LABELS";
        await CommandAsync(header, [$"{index} {label}"], cancellationToken).ConfigureAwait(false);
    }

    public async Task SetLockAsync(int index, string value, CancellationToken cancellationToken = default)
    {
        _state.ValidateLock(index);
        SimulatorRouter.ValidateLockValue(value);
        await CommandAsync("VIDEO OUTPUT LOCKS", [$"{index} {value}"], cancellationToken).ConfigureAwait(false);
    }

    public async Task PingAsync(CancellationToken cancellationToken = default) =>
        await CommandAsync("PING", [], cancellationToken).ConfigureAwait(false);

    public ValueTask DisposeAsync()
    {
        lock (_connectionGate)
        {
            _readCancellation?.Cancel();
            _client?.Dispose();
            _client = null;
            _stream = null;
            _state.SetConnected(false);
        }

        Changed?.Invoke();
        return ValueTask.CompletedTask;
    }

    private async Task CommandAsync(string header, IEnumerable<string> lines, CancellationToken cancellationToken)
    {
        await _commands.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            NetworkStream stream;
            TaskCompletionSource<bool> acknowledgement = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_connectionGate)
            {
                stream = _stream ?? throw new InvalidOperationException("Not connected to a Videohub server.");
                _pendingAck = acknowledgement;
            }

            await stream.WriteAsync(BlockParser.Encode(header, lines), cancellationToken).ConfigureAwait(false);
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            bool acknowledged;
            try
            {
                acknowledged = await acknowledgement.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"No ACK for {header} within five seconds.");
            }

            if (!acknowledged)
            {
                throw new InvalidOperationException($"The Videohub rejected the {header} command (NAK).");
            }
        }
        finally
        {
            _commands.Release();
        }
    }

    private async Task ReadLoopAsync(TcpClient client, CancellationToken cancellationToken)
    {
        BlockParser parser = new();
        byte[] buffer = new byte[4096];
        try
        {
            NetworkStream stream = client.GetStream();
            while (true)
            {
                int length = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (length == 0)
                {
                    break;
                }

                string text = Encoding.UTF8.GetString(buffer, 0, length);
                foreach (ProtocolBlock block in parser.Feed(text))
                {
                    if (block.Signal is "ACK" or "NAK")
                    {
                        TaskCompletionSource<bool>? acknowledgement;
                        lock (_connectionGate)
                        {
                            acknowledgement = _pendingAck;
                            _pendingAck = null;
                        }

                        acknowledgement?.TrySetResult(block.Signal == "ACK");
                        continue;
                    }

                    _state.Apply(block);
                    Changed?.Invoke();
                }
            }
        }
        catch (IOException)
        {
        }
        catch (SocketException)
        {
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            lock (_connectionGate)
            {
                if (_client == client)
                {
                    _client.Dispose();
                    _client = null;
                    _stream = null;
                    _state.SetConnected(false);
                    _pendingAck?.TrySetException(new IOException("The Videohub connection was dropped."));
                    _pendingAck = null;
                }
            }

            Changed?.Invoke();
        }
    }
}
