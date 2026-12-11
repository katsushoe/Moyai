using System.IO.Pipes;
using System.Text.Json;
using Moyai.Configuration;

namespace Moyai.Mcp;

public sealed partial class UserHostControlService(IHostApplicationLifetime lifetime, string serverUrl, ILogger<UserHostControlService> logger, string? pipeName = null, LoadedConfigurationSnapshot? configuration = null, HostAdministration? administration = null) : BackgroundService
{
    private readonly DateTimeOffset _hostStartedAt = ReadProcessStart();

    private static DateTimeOffset ReadProcessStart()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return new(process.StartTime.ToUniversalTime());
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration registration = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await started.Task.WaitAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            await using var pipe = new NamedPipeServerStream(pipeName ?? UserHostControl.PipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync(stoppingToken);
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            requestTimeout.CancelAfter(TimeSpan.FromSeconds(10));
            try { await HandleAsync(pipe, requestTimeout); }
            catch (IOException exception) { LogDisconnectedClient(logger, exception); }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested) { }
        }
    }

    private async Task HandleAsync(NamedPipeServerStream pipe, CancellationTokenSource requestTimeout)
    {
        CancellationToken cancellationToken = requestTimeout.Token;
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        string? line = await reader.ReadLineAsync(cancellationToken);
        HostControlRequest? request;
        try { request = line is null ? null : JsonSerializer.Deserialize<HostControlRequest>(line); }
        catch (JsonException exception)
        {
            LogMalformedRequest(logger, exception);
            await writer.WriteLineAsync(JsonSerializer.Serialize(new HostControlResponse(false, "error", Environment.ProcessId, serverUrl, "invalid_request")));
            _ = await reader.ReadLineAsync(cancellationToken);
            return;
        }
        bool isAdministration = request is not null && UserHostControl.AdministrationCommands.Contains(request.Command);
        // 鍵の再暗号化などは10秒を超え得るため、管理コマンドだけ待ち時間をクライアント側の上限まで延ばします。
        if (isAdministration) requestTimeout.CancelAfter(AdministrationTimeout);
        HostControlResponse response = isAdministration
            ? await AdministerAsync(request!, cancellationToken)
            : request?.Command switch
            {
                "status" => new(true, "running", Environment.ProcessId, serverUrl, Configuration: configuration?.Read(), HostStartedAtUtc: _hostStartedAt),
                "stop" => new(true, "stopping", Environment.ProcessId, serverUrl),
                _ => new(false, "error", Environment.ProcessId, serverUrl, "unsupported_command"),
            };
        try
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(response));
            _ = await reader.ReadLineAsync(cancellationToken);
        }
        finally
        {
            if (request?.Command == "stop") lifetime.StopApplication();
        }
    }

    /// <summary>鍵・Token管理を実行します。結果の秘密値は応答だけに入り、ログへは出しません。</summary>
    private async Task<HostControlResponse> AdministerAsync(HostControlRequest request, CancellationToken cancellationToken)
    {
        if (administration is null)
            return new(false, "error", Environment.ProcessId, serverUrl, "administration_unavailable", Message: "This host does not provide key and token administration.");
        try
        {
            object result = await administration.ExecuteAsync(request.Command, request.Options ?? new Dictionary<string, string?>(), cancellationToken);
            return new(true, "completed", Environment.ProcessId, serverUrl, Result: JsonSerializer.SerializeToElement(result, ResultOptions));
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException)
        {
            return new(false, "error", Environment.ProcessId, serverUrl, "invalid_argument", Message: exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            return new(false, "error", Environment.ProcessId, serverUrl, "invalid_operation", Message: exception.Message);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogAdministrationFailed(logger, request.Command, exception);
            return new(false, "error", Environment.ProcessId, serverUrl, "administration_failed", Message: "The administration command failed. See the host log.");
        }
    }

    internal static readonly TimeSpan AdministrationTimeout = TimeSpan.FromMinutes(2);

    private static readonly JsonSerializerOptions ResultOptions = new(JsonSerializerDefaults.Web);

    [LoggerMessage(Level = LogLevel.Error, Message = "[HostControl] Administration command {Command} failed.")]
    private static partial void LogAdministrationFailed(ILogger logger, string command, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "[HostControl] Control client disconnected.")]
    private static partial void LogDisconnectedClient(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "[HostControl] Rejected malformed control request.")]
    private static partial void LogMalformedRequest(ILogger logger, Exception exception);
}
