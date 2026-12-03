using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using VidiView.Api.Exceptions;
using VidiView.Api.Serialization;
using VidiView.Api.WSMessaging;

namespace VidiView.Api.Helpers;

/// <summary>
/// This is the Web Socket client that connects to VidiView server
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "<Pending>")]
public class WSClient
{
    public const string DefaultSubProtocol = "vidiview.com+json";

    private readonly byte[] _receiveBuffer = new byte[16 * 1024];
    private readonly SemaphoreSlim _receiveLock = new SemaphoreSlim(1);
    private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<IWSReply>> _messageAwaitingReply = new();
    private readonly ILogger _logger;

    ClientWebSocket? _socket;
    CancellationTokenSource? _cts;

    /// <summary>
    /// Event raised when new message arrives
    /// </summary>
    /// <remarks>Raised on a background thread</remarks>
    public event EventHandler<MessageReceivedEventArgs>? MessageReceived;

    /// <summary>
    /// Raised when the connection is closed
    /// </summary>
    /// <remarks>Raised on a background thread</remarks>
    public event EventHandler<ConnectionClosedEventArgs>? ConnectionClosed;

    public WSClient(ILogger? logger = null)
    {
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>
    /// The sub-protocol to use
    /// </summary>
    public string SubProtocol { get; init; } = DefaultSubProtocol;

    /// <summary>
    /// Max message size 
    /// </summary>
    public int MaxMessageSize { get; set; } = 2 * 1024 * 1024;

    /// <summary>
    /// Timeout for sending messages
    /// </summary>
    public TimeSpan SendMessageTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Returns true when connected to remote host
    /// </summary>
    public bool IsConnected => _socket != null;

    /// <summary>
    /// Set to true to accept legacy license certificate when connecting
    /// </summary>
    public bool AcceptLegacyLicenseCertificate { get; set; }

    /// <summary>
    /// Connect to VidiView Web Socket and authenticate connection
    /// </summary>
    /// <param name="uri">The Uri to call</param>
    /// <param name="apiKey">The application API key. This is the value of the ApiKey header to call the API</param>
    /// <param name="authorization">Authorization token. This is the value of the authorization bearer token to call the API</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public async Task<AuthenticateReplyMessage> ConnectAsync(Uri uri, string apiKey, string authorization, CancellationToken cancellationToken)
    {
        // Create a new web socket
        _logger.LogDebug("Open web socket to {uri}", uri);

        var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol(SubProtocol);
        socket.Options.UseDefaultCredentials = false;

        if (AcceptLegacyLicenseCertificate)
        {
            socket.Options.RemoteCertificateValidationCallback = RemoteCertificateValidationCallback;
        }

        try
        {
            // Negotiate web socket
            await socket.ConnectAsync(uri, cancellationToken);
            _logger.LogDebug("Web socket connected");

            // Now we are connected. The server requires us to
            // send an authentication message first of all
            var authMessage = WSMessage.Factory<AuthenticateMessage>();
            authMessage.ApiKey = apiKey;
            authMessage.Authorization = authorization;

            await SendMessageInternalAsync(authMessage, socket, cancellationToken);
            var message = await ReadMessageInternalAsync(socket, cancellationToken).ConfigureAwait(false);

            if (message is not AuthenticateReplyMessage response)
            {
                throw new E1431_AuthenticateWebSocketException($"Received message type: {message?.GetType().Name}");
            }

            if (response.InReplyTo != authMessage.MessageId)
            {
                throw new E1431_AuthenticateWebSocketException($"Unexpected message id in response to authenticate request");
            }

            // Successfully connected
            _logger.LogDebug("Web socket connection to {uri} connected and authenticated", uri);

            _socket = socket;
            StartMessageReader();

            return response;
        }
        catch (Exception)
        {
            _logger.LogDebug("Web socket connection to {uri} failed", uri);

            socket.Dispose();
            throw;
        }
    }

    bool RemoteCertificateValidationCallback(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors sslPolicyErrors)
    {
        if (sslPolicyErrors == SslPolicyErrors.None)
        {
            _logger.LogDebug("Certificate {Subject} is valid", certificate?.Subject);
            return true;
        }

        if (certificate is X509Certificate2 x2
            && x2.IsLegacyLicenseCertificate())
        {
            _logger.LogDebug("Certificate {Subject} is legacy license certificate", certificate?.Subject);
            return true;
        }

        string? message = null;
        if (chain?.ChainStatus.Length > 0)
        {
            message = chain.ChainStatus[0].StatusInformation;
        }
        if (string.IsNullOrEmpty(message))
        {
            message = sslPolicyErrors.ToString();
        }

        _logger.LogError("Certificate {Subject} is not valid: {Detail}", certificate?.Subject, message);
        return false;
    }

    /// <summary>
    /// Close connection
    /// </summary>
    /// <returns></returns>
    public async Task CloseAsync()
    {
        if (_socket == null)
            return;

        // Cancel the message loop
        try { _cts?.Cancel(); } catch { }
        await Task.Delay(150);

        try
        {
            switch (_socket?.State)
            {
                case null:
                case WebSocketState.Closed:
                    // Do nothing;
                    break;

                case WebSocketState.CloseSent:
                    _socket.Abort();
                    break;

                default:
                    _logger.LogDebug("Close web socket requested");

                    // Initiate Close Handshake
                    await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,
                        "Close requested",
                        new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token);

                    try
                    {
                        // The ReadMessageLoop will signal connection closed event
                        _logger.LogDebug("Web socket successfully closed");
                    }
                    catch (E1430_WebSocketClosedException)
                    {
                        // Expected
                        _logger.LogDebug("Web socket successfully closed");
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Unexpected response on Close()");
                    }
                    break;
            }
        }
        finally
        {
            _socket = null;
        }
    }

    /// <summary>
    /// Post message without waiting for reply
    /// </summary>
    /// <param name="message"></param>
    public async Task SendAsync(IWSMessage message)
    {
        AssertValid(message);
        await SendMessageInternalAsync(message, null, CancellationToken.None);
    }

    /// <summary>
    /// Send a message and wait for reply. Default timeout <see cref="SendMessageTimeout"/> is applied
    /// </summary>
    /// <param name="message"></param>
    /// <returns></returns>
    /// <exception cref="TimeoutException">Thrown if timeout</exception>
    /// <exception cref="E1430_WebSocketClosedException">Thrown if connection is closed</exception>
    /// <remarks>If the awaited reply is received, <see cref="MessageReceived"/> event will not be raised for the reply message</remarks>
    public async Task<IWSReply> SendAndAwaitReplyAsync(IWSMessage message)
    {
        try
        {
            return await SendAndAwaitReplyAsync(message,
                new CancellationTokenSource(SendMessageTimeout).Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException();
        }
    }

    /// <summary>
    /// Send a message and wait for response
    /// </summary>
    /// <param name="message"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="E1430_WebSocketClosedException">Thrown if connection is closed</exception>
    /// <remarks>If the awaited reply is received, <see cref="MessageReceived"/> event will not be raised for the reply message</remarks>
    public async Task<IWSReply> SendAndAwaitReplyAsync(IWSMessage message, CancellationToken cancellationToken)
    {
        AssertValid(message);
        var tcs = new TaskCompletionSource<IWSReply>();
        var success = _messageAwaitingReply.TryAdd(message.MessageId, tcs);
        if (!success)
            throw new InvalidOperationException("This message is already being awaited");

        try
        {
            await SendMessageInternalAsync(message, null, cancellationToken);

            // Now wait for reply to be received
            return await tcs.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            // Ensure we don't leave this lingering
            _messageAwaitingReply.TryRemove(message.MessageId, out _);
        }
    }

    /// <summary>
    /// Serialize message as Json and send to host
    /// </summary>
    /// <param name="message"></param>
    /// <param name="socket">Specific socket to use. Set to null to use connected socket</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    async Task SendMessageInternalAsync(IWSMessage message, ClientWebSocket? socket, CancellationToken cancellationToken)
    {
        var data = message.Serialize();

        _logger.LogDebug("Send {type} ({bytes} bytes)", message.MessageType, data.Length);
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            string rawMessage = Encoding.UTF8.GetString(data);
            _logger.LogDebug("Send IWSMessage: {body}", rawMessage);
        }

        if (data.Length > MaxMessageSize)
        {
            _logger.LogError("IWSMessage size too large. {type} size is {bytes}, max size is {bytes}", message.MessageType, data.Length, MaxMessageSize);
            throw new ArgumentOutOfRangeException(nameof(message), "Message too large");
        }

        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            socket ??= _socket ?? throw new InvalidOperationException("Not connected");

            await socket.SendAsync(data,
                WebSocketMessageType.Text,
                true,
                cancellationToken);
        }
        catch (WebSocketException ex)
        {
            if (_socket?.State != WebSocketState.Open)
            {
                _logger.LogWarning("Web socket closed: {Error}", ex.Message);

                var ex2 = new E1430_WebSocketClosedException(WebSocketCloseStatus.EndpointUnavailable, ex.Message, ex);
                _socket = null;
                ConnectionClosed?.Invoke(this, new ConnectionClosedEventArgs(ex));
                throw ex2;
            }

            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError("Send IWSMessage failed: {Error}", ex.Message);
            throw;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private static void AssertValid(IWSMessage message)
    {
        ArgumentNullException.ThrowIfNull(message, nameof(message));
        if (string.IsNullOrEmpty(message.MessageId))
            throw new ArgumentException("MessageId must be specified", nameof(message));
        if (string.IsNullOrEmpty(message.MessageType))
            throw new ArgumentException("MessageType must be specified", nameof(message));
    }

    /// <summary>
    /// This will read messages and fire events
    /// </summary>
    /// <param name="socket"></param>
    private async void StartMessageReader()
    {
        using var cts = _cts = new CancellationTokenSource();
        var cancellationToken = cts.Token;

        _logger.LogDebug("IWSMessage reader started");
        var socket = _socket ?? throw new InvalidOperationException("Not connected");

        // Move over to a background thread 
        await Task.Delay(10).ConfigureAwait(false);

        try
        {
            while (true)
            {
                // We should not revert back to the UI thread anymore
                var message = await ReadMessageInternalAsync(socket, cancellationToken);

                if (message is IWSReply reply && reply.InReplyTo != null)
                {
                    // Check if any message is waiting for reply
                    if (_messageAwaitingReply.TryRemove(reply.InReplyTo, out var tcs))
                    {
                        _logger.LogDebug("Received reply {type}", message.MessageType);
                        tcs.SetResult(reply);

                        // Response has been returned. Don't raise event
                        continue;
                    }
                }

                if (message != null)
                {
                    _logger.LogDebug("Received IWSMessage {type}", message.MessageType);
                    MessageReceived?.Invoke(this, new MessageReceivedEventArgs(message));
                }
            }
        }
        catch (Exception ex)
        {
            // Since we are here, we are no longer connected
            _socket = null;

            if (cancellationToken.IsCancellationRequested)
            {
                // This is a deliberate Close called from our side
                _logger.LogDebug("Web socket closed");
                ConnectionClosed?.Invoke(this, new ConnectionClosedEventArgs(null));
            }
            else
            {
                _logger.LogWarning("Web socket unexpectedly closed");
                ConnectionClosed?.Invoke(this, new ConnectionClosedEventArgs(ex));
            }

            // No use throwing here since this is declared async void
        }
        finally
        {
            _logger.LogInformation("IWSMessage reader exited");
        }
    }

    /// <summary>
    /// Read next message from the socket. This call will block until a message is received
    /// </summary>
    /// <param name="socket"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="Exception"></exception>
    async Task<IWSMessage?> ReadMessageInternalAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        if (!_receiveLock.Wait(0, CancellationToken.None))
        {
            _logger.LogError("Another receive operation is already outstanding for this web socket");
            return null;
        }

        try
        {
            MemoryStream? concatenatedStream = null;

            do
            {
                // Cancelling this call will abort the socket
                var result = await socket.ReceiveAsync(_receiveBuffer, CancellationToken.None).ConfigureAwait(false);
                switch (result.MessageType)
                {
                    case WebSocketMessageType.Text:
                        // Received message from remote client
                        if (result.EndOfMessage && concatenatedStream == null)
                        {
                            var buffer = new ArraySegment<byte>(_receiveBuffer, 0, result.Count);
                            return DeserializeMessage(buffer);
                        }
                        else
                        {
                            _logger.LogTrace("Partial IWSMessage received ({bytes} bytes)", result.Count);

                            // The entire message didn't fit in our local buffer
                            // Copy to temporary stream instead
                            concatenatedStream ??= new MemoryStream(_receiveBuffer.Length * 8);
                            concatenatedStream.Write(_receiveBuffer, 0, result.Count);
                            if (concatenatedStream.Length > MaxMessageSize)
                            {
                                _logger.LogError("Input message too large (> {bytes}). Closing connection", MaxMessageSize);

                                await socket.CloseAsync(WebSocketCloseStatus.MessageTooBig, "Input message too large", CancellationToken.None);
                                throw new E1430_WebSocketClosedException(WebSocketCloseStatus.MessageTooBig, $"Input message larger than {MaxMessageSize} bytes");
                            }

                            if (!result.EndOfMessage)
                                continue; // Read more data

                            concatenatedStream.Flush();

                            var buffer = new ArraySegment<byte>(concatenatedStream.GetBuffer(), 0, (int)concatenatedStream.Length);
                            return DeserializeMessage(buffer);
                        }

                    case WebSocketMessageType.Close:
                        _logger.LogInformation("Web socket closed. {status}: {reason}", result.CloseStatus, result.CloseStatusDescription);
                        throw new E1430_WebSocketClosedException(result.CloseStatus, result.CloseStatusDescription);

                    case WebSocketMessageType.Binary:
                        _logger.LogDebug("Binary frame ignored");
                        continue;

                    default:
                        _logger.LogDebug("Unsupported web socket message type {type}", result.MessageType);
                        continue;
                }

                throw new Exception("Unexpected");
            } while (true);
        }
        catch (WebSocketException ex)
        {
            switch (ex.WebSocketErrorCode)
            {
                case WebSocketError.Faulted:
                case WebSocketError.ConnectionClosedPrematurely:
                case WebSocketError.InvalidState:
                    throw new E1430_WebSocketClosedException(WebSocketCloseStatus.EndpointUnavailable, null, ex);
            }

            throw;
        }
        finally
        {
            _receiveLock.Release();
        }
    }

    private IWSMessage? DeserializeMessage(ArraySegment<byte> buffer)
    {
        if (_logger.IsEnabled(LogLevel.Debug) == true)
        {
            // Log the full message here
            string rawMessage = Encoding.UTF8.GetString(buffer);
            _logger.LogDebug("Received {bytes} bytes: {raw}", buffer.Count, rawMessage);
        }

        WSMessageSerializer.TryDeserialize(buffer, _logger, out var message);
        return message;
    }
}
